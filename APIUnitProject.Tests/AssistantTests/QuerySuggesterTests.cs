using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PropertyMaster.Application.Assistant;
using PropertyMaster.Application.DataQueries;
using PropertyMaster.Infrastructure.Assistant;

namespace APIUnitProject.Tests.AssistantTests
{
    /// <summary>The exact request the real connectors send for a sentence, and how their answers are read. The HTTP layer is fake.</summary>
    public class QuerySuggesterTests
    {
        private sealed class FakeHttp : HttpMessageHandler
        {
            public string Body = "";
            public int Calls;
            public Func<CancellationToken, Task<HttpResponseMessage>> Answer = _ => Task.FromResult(Completion("{}"));

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                Calls++;
                Body = await request.Content!.ReadAsStringAsync(ct);
                return await Answer(ct);
            }
        }

        private static HttpResponseMessage Completion(string content, string finish = "stop") => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                id = "x", @object = "chat.completion", created = 1, model = "m",
                choices = new[] { new { index = 0, finish_reason = finish, message = new { role = "assistant", content } } },
                usage = new { prompt_tokens = 900, completion_tokens = 321, total_tokens = 1221 }
            }), Encoding.UTF8, "application/json")
        };

        private readonly FakeHttp _http = new();

        private static AssistantOptions Options(AssistantProvider provider) => new()
        {
            Provider = provider, Endpoint = provider == AssistantProvider.AzureOpenAI ? "https://example.openai.azure.com/" : null, DeploymentName = "pm", ApiKey = "k"
        };

        private SemanticKernelQuerySuggester Suggester(AssistantProvider provider, TimeSpan? limit = null)
        {
            var options = Options(provider);
            var chat = AssistantProviderFactory.Create(options, new HttpClient(_http));
            var wrapped = Microsoft.Extensions.Options.Options.Create(options);
            return limit is { } t ? new SemanticKernelQuerySuggester(chat, wrapped) { TimeLimit = t } : new SemanticKernelQuerySuggester(chat, wrapped);
        }

        private static readonly QuerySuggesterRequest Ask = new("Anreisen für Müller", new DateTime(2026, 3, 15),
            DataQueryCatalog.Describe(new[] { "query-builder", "bookingsReport", "rooms-master" }, new Dictionary<int, string> { [5] = "Sea View", [7] = "Alpine Lodge" }));

        [Fact]
        public async Task Azure_GetsTheSchema_LowReasoning_AndItsOwnOutputLimit()
        {
            var answer = await Suggester(AssistantProvider.AzureOpenAI).SuggestAsync(Ask);

            var body = JsonDocument.Parse(_http.Body).RootElement;
            Assert.Equal(3000, body.GetProperty("max_completion_tokens").GetInt32());
            Assert.Equal("low", body.GetProperty("reasoning_effort").GetString());
            var format = body.GetProperty("response_format");
            Assert.Equal("json_schema", format.GetProperty("type").GetString());
            Assert.True(format.GetProperty("json_schema").GetProperty("strict").GetBoolean());
            Assert.Equal(12, format.GetProperty("json_schema").GetProperty("schema").GetProperty("required").GetArrayLength());
            foreach (var absent in new[] { "max_tokens", "tools", "tool_choice", "temperature" }) Assert.False(body.TryGetProperty(absent, out _), absent);
            Assert.Equal(321, answer.OutputTokens);
            Assert.False(answer.CutOff);
        }

        [Theory]
        [InlineData(AssistantProvider.Ollama)]
        [InlineData(AssistantProvider.Gemini)]
        public async Task OtherProviders_GetTheSchemaInThePromptOnly(AssistantProvider provider)
        {
            _http.Answer = _ => Task.FromResult(Completion("```json\n{\"a\":1}\n```"));
            var answer = await Suggester(provider).SuggestAsync(Ask);

            var body = JsonDocument.Parse(_http.Body).RootElement;
            Assert.Equal(3000, body.GetProperty("max_completion_tokens").GetInt32());   // the name this connector always uses
            foreach (var absent in new[] { "reasoning_effort", "response_format", "tools" }) Assert.False(body.TryGetProperty(absent, out _), absent);
            Assert.Contains("additionalProperties", Messages(body)[0].Text);
            Assert.Equal("{\"a\":1}", answer.Json);
        }

        private static List<(string Role, string Text)> Messages(JsonElement body) => body.GetProperty("messages").EnumerateArray().Select(m =>
        {
            var content = m.GetProperty("content");
            return (m.GetProperty("role").GetString()!, content.ValueKind == JsonValueKind.String ? content.GetString()! : content[0].GetProperty("text").GetString()!);
        }).ToList();

        [Fact]
        public async Task TheSentence_IsItsOwnMessage_AndTheCatalogHoldsNothingAboutTheDatabase()
        {
            await Suggester(AssistantProvider.AzureOpenAI).SuggestAsync(Ask);
            var messages = Messages(JsonDocument.Parse(_http.Body).RootElement);

            Assert.Equal(2, messages.Count);
            Assert.Equal("Anreisen für Müller", messages[1].Text);
            var system = messages[0].Text;
            Assert.DoesNotContain("Müller", system);
            Assert.Contains("2026-03-15 (Sunday)", system);
            Assert.Contains("Alpine Lodge", system);
            Assert.Equal(system.IndexOf("Alpine Lodge", StringComparison.Ordinal), system.LastIndexOf("Alpine Lodge", StringComparison.Ordinal));
            foreach (var hidden in new[] { "firstName", "$propertyId", "RoomCode", "bookingSourceId", "ListingDB" }) Assert.DoesNotContain(hidden, system);
        }

        [Fact]
        public async Task TheModelIsTold_ThatOrWithinOneField_DoesNotChangeMatch()
        {
            await Suggester(AssistantProvider.AzureOpenAI).SuggestAsync(Ask);
            var system = Messages(JsonDocument.Parse(_http.Body).RootElement)[0].Text;
            Assert.Contains("one condition with a list (\"isAnyOf\") and does not change match", system);
            Assert.Contains("match is \"any\" only when \"or\" stands between conditions on different fields", system);
        }

        [Fact]
        public async Task TheModelIsTold_WhatCanBeGrouped_AndWhatRevenueIs()
        {
            await Suggester(AssistantProvider.AzureOpenAI).SuggestAsync(Ask);
            var system = Messages(JsonDocument.Parse(_http.Body).RootElement)[0].Text;
            foreach (var told in new[] { "\"canGroup\":true", "\"canTotal\":true", "\"totals\":[\"count\",\"sum\",\"average\",\"minimum\",\"maximum\"]", "\"periods\":[\"day\",\"week\",\"month\"]" })
                Assert.Contains(told, system);
            Assert.Contains("means groupBy checkIn", system);
            Assert.Contains("Details of single records", system);
            Assert.Contains("is the order of a list: use sortField", system);
            Assert.Contains("\"by\" with a period (by day, by week, by month)", system);

            await Suggester(AssistantProvider.AzureOpenAI).SuggestAsync(Ask with { Catalog = DataQueryCatalog.Describe(new[] { "query-builder", "rooms-master" }, new Dictionary<int, string>()) });
            Assert.DoesNotContain("Revenue", Messages(JsonDocument.Parse(_http.Body).RootElement)[0].Text);
        }

        [Fact]
        public async Task TheModelIsTold_WhatFreeRoomsAre_OnlyForUsersWhoHaveThem()
        {
            await Suggester(AssistantProvider.AzureOpenAI).SuggestAsync(Ask);
            var system = Messages(JsonDocument.Parse(_http.Body).RootElement)[0].Text;
            foreach (var told in new[] { "freeTonight", "\"heute Nacht\"", "\"verfügbar\"", "This needs no note", "\"canShow\":false" }) Assert.Contains(told, system);

            foreach (var page in new[] { "rooms-master", "bookingsReport" })
            {
                var less = await SystemFor(1, "query-builder", page);
                foreach (var hidden in new[] { "freeTonight", "vailability", "verfügbar" }) Assert.DoesNotContain(hidden, less);
            }
        }

        [Fact]
        public async Task TheModelIsAsked_WhetherCancelledOrAStatusIsMentioned_AndWhichDateAPeriodMeans()
        {
            await Suggester(AssistantProvider.AzureOpenAI).SuggestAsync(Ask);
            var system = Messages(JsonDocument.Parse(_http.Body).RootElement)[0].Text;
            Assert.Contains("- mentionsCancelledOrStatus: true when", system);
            Assert.DoesNotContain("isNoneOf\",\"values\":[\"cancelled\"]", system);   // the server adds the condition
            Assert.Contains("without saying which date means checkIn", system);
            Assert.Contains("When bookings were made means bookingDate", system);

            await Suggester(AssistantProvider.AzureOpenAI).SuggestAsync(Ask with { Catalog = DataQueryCatalog.Describe(new[] { "query-builder", "rooms-master" }, new Dictionary<int, string>()) });
            Assert.DoesNotContain("bookingDate", Messages(JsonDocument.Parse(_http.Body).RootElement)[0].Text);
        }

        /// <summary>The system message for a user of these pages, with this many departments and positions in the lists.</summary>
        private async Task<string> SystemFor(int names, params string[] pages)
        {
            Dictionary<int, string> List(string name) => Enumerable.Range(1, names).ToDictionary(n => n, n => $"{name} {n:000}");
            var catalog = DataQueryCatalog.Describe(pages, new Dictionary<int, string> { [5] = "Sea View" }, new StaffListNames(List("Department"), List("Position")));
            await Suggester(AssistantProvider.AzureOpenAI).SuggestAsync(Ask with { Catalog = catalog });
            return Messages(JsonDocument.Parse(_http.Body).RootElement)[0].Text;
        }

        [Fact]
        public async Task DepartmentsAndPositions_GoToTheModelOnlyWithTheStaffData_AndAtMost50OfEach()
        {
            var system = await SystemFor(60, "query-builder", "staff-master");
            foreach (var name in new[] { "Department", "Position" })
            {
                Assert.Equal(50, System.Text.RegularExpressions.Regex.Matches(system, $"\"{name} \\d{{3}}\"").Count);
                Assert.Contains($"{name} 050", system);
                Assert.DoesNotContain($"{name} 051", system);
            }
            var without = await SystemFor(60, "query-builder", "bookingsReport", "guest-master", "rooms-master", "property-master");
            Assert.DoesNotContain("Department 0", without);
            Assert.DoesNotContain("Position 0", without);

            // The page still offers all of them
            Assert.Equal(60, DataQueryCatalog.Describe(new[] { "staff-master" }, new Dictionary<int, string>(),
                new StaffListNames(Enumerable.Range(1, 60).ToDictionary(n => n, n => $"D{n}"), new Dictionary<int, string>()))
                .DataSets.Single().Fields.Single(f => f.Key == "department").Choices.Count);
        }

        [Fact]
        public async Task TheModelIsTold_WhatTheNewDataIs()
        {
            var system = await SystemFor(1, "query-builder", "bookingsReport", "staff-master", "property-master");
            Assert.Contains("\"about\":\"People who work in the hotels", system);
            Assert.Contains("removed room blocks in any way", system);
            foreach (var hidden in new[] { "phoneNumber", "propertyIds", "PropertyCode", "departmentId", "leftOutRows" }) Assert.DoesNotContain(hidden, system);
        }

        [Fact]
        public async Task AnAnswerAtTheLimit_IsMarkedAsCutOff()
        {
            _http.Answer = _ => Task.FromResult(Completion("{\"langu", "length"));
            Assert.True((await Suggester(AssistantProvider.AzureOpenAI).SuggestAsync(Ask)).CutOff);
        }

        [Fact]
        public async Task OurTimeLimit_IsAnUnreachableProvider_ButTheUserLeavingIsNot()
        {
            _http.Answer = async ct => { await Task.Delay(Timeout.Infinite, ct); throw new InvalidOperationException(); };
            Assert.Equal(TimeSpan.FromSeconds(30), Suggester(AssistantProvider.AzureOpenAI).TimeLimit);

            var slow = await Assert.ThrowsAsync<AssistantProviderException>(() =>
                Suggester(AssistantProvider.AzureOpenAI, TimeSpan.FromMilliseconds(100)).SuggestAsync(Ask));
            Assert.Equal(AssistantProviderFailure.Unreachable, slow.Failure);

            using var left = new CancellationTokenSource(100);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Suggester(AssistantProvider.AzureOpenAI).SuggestAsync(Ask, left.Token));
        }

        [Fact]
        public async Task ABusyProvider_IsReportedAsBusy()
        {
            _http.Answer = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{}") });
            var busy = await Assert.ThrowsAsync<AssistantProviderException>(() => Suggester(AssistantProvider.AzureOpenAI).SuggestAsync(Ask));
            Assert.Equal(AssistantProviderFailure.Busy, busy.Failure);
        }
    }
}
