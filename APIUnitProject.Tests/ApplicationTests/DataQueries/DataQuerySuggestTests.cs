using System.Text.Json;
using APIUnitProject.Tests.AssistantTests;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application;
using PropertyMaster.Application.Assistant;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.DataQueries;

namespace APIUnitProject.Tests.ApplicationTests.DataQueries
{
    /// <summary>Sentences to queries, with a fake AI. Nothing here uses the network.</summary>
    public class DataQuerySuggestTests
    {
        private static readonly string[] AllPages = { "query-builder", "bookingsReport", "guest-master", "rooms-master" };
        private static readonly AssistantCaller User = new(7, false);
        private static readonly DateOnly Today = new(2026, 12, 17);   // FakeClock's day

        private sealed class FakeSuggester : IQuerySuggester
        {
            public Func<QuerySuggesterAnswer> Answer { get; set; } = () => throw new InvalidOperationException("Not expected to be called.");
            public List<QuerySuggesterRequest> Asked { get; } = new();
            public Task<QuerySuggesterAnswer> SuggestAsync(QuerySuggesterRequest request, CancellationToken ct = default)
            {
                Asked.Add(request);
                return Task.FromResult(Answer());
            }
        }

        private sealed class ListLogger : ILogger<SuggestDataQueryHandler>
        {
            public List<string> Lines { get; } = new();
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel level) => true;
            public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format) => Lines.Add(format(state, ex) + ex);
        }

        private readonly FakeSuggester _ai = new();
        private readonly FakeUsageStore _usage = new();
        private readonly ListLogger _log = new();
        private AssistantAccessResult _access = new(AssistantAccessStatus.Allowed, 5, 1);

        /// <summary>A database that only knows the names of the properties: reading anything else fails the test.</summary>
        private static IMongoDatabase OnlyHotelNames()
        {
            var cursor = new Mock<IAsyncCursor<BsonDocument>>();
            cursor.SetupSequence(c => c.MoveNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true).ReturnsAsync(false);
            cursor.Setup(c => c.Current).Returns(new[]
            {
                new BsonDocument { ["_id"] = 5, ["Name"] = "Sea View" }, new BsonDocument { ["_id"] = 7, ["Name"] = "Alpine Lodge" }
            });
            var properties = new Mock<IMongoCollection<BsonDocument>>();
            properties.Setup(p => p.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(cursor.Object);
            var database = new Mock<IMongoDatabase>(MockBehavior.Strict);
            database.Setup(d => d.GetCollection<BsonDocument>(MongoCollections.PropertyCollection, null)).Returns(properties.Object);
            return database.Object;
        }

        private Task<DataQuerySuggestResult> Ask(string? text = "some bookings", string[]? pages = null, AssistantCaller? caller = null, string? localDate = "2026-03-15")
        {
            var policy = new Mock<IAssistantAccessPolicy>();
            policy.Setup(p => p.CheckAsync(It.IsAny<AssistantCaller>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _access);
            return new SuggestDataQueryHandler(OnlyHotelNames(), _ai, policy.Object, _usage, new FakeClock(), _log).Handle(
                new SuggestDataQuery(new SuggestDataQueryRequest { Text = text, LocalDate = localDate }, caller ?? User, pages ?? AllPages, new[] { 5, 7 }), default);
        }

        private object[] _groups = Array.Empty<object>();
        private object[] _totals = Array.Empty<object>();
        private object? _limit;

        /// <summary>True here, so that only the tests about cancelled bookings get their condition.</summary>
        private bool _mentionsCancelledOrStatus = true;

        private static object Cond(string field, string comparison, params object[] values) => new { field, comparison, values };

        private void AiSays(string? dataSet, object[]? conditions = null, string[]? columns = null, string? sortField = null, string sortDirection = "asc",
            string match = "all", string language = "en", params string[] notUnderstood) =>
            _ai.Answer = () => new QuerySuggesterAnswer(JsonSerializer.Serialize(new
            {
                language, mentionsCancelledOrStatus = _mentionsCancelledOrStatus, dataSet, columns = columns ?? Array.Empty<string>(), match, conditions = conditions ?? Array.Empty<object>(),
                groupBy = _groups, totals = _totals, sortField, sortDirection, limit = _limit, notUnderstood
            }));

        private async Task<DataQuerySuggestion> Suggested()
        {
            var result = await Ask();
            Assert.Equal(DataQuerySuggestOutcome.Suggested, result.Outcome);
            return result.Suggestion!;
        }

        private int Counted => _usage.Count(AssistantUsageKey.ForUser(7), Today);

        // ----- Only the first N -----

        [Fact]
        public async Task ALimit_BecomesPartOfTheQuery_AndWithoutAnOrderItMeansTheNewest()
        {
            _limit = 5;
            AiSays("bookings", sortField: "balance", sortDirection: "desc");
            var highest = await Suggested();
            Assert.Empty(highest.NotUnderstood);
            Assert.Equal((5, "balance", "desc"), (highest.Query.Limit, highest.Query.SortField, highest.Query.SortDirection));

            AiSays("bookings");
            var newest = (await Suggested()).Query;
            Assert.Equal((5, (string?)null), (newest.Limit, newest.SortField));   // not the usual order by check-in
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-3)]
        [InlineData(1001)]
        [InlineData(2.5)]
        [InlineData("5")]
        [InlineData("a few")]
        [InlineData(true)]
        public async Task AWrongLimit_IsLeftOut_AndNamed_NeverGuessed(object limit)
        {
            _limit = limit;
            AiSays("bookings", sortField: "balance", sortDirection: "desc");
            var suggestion = await Suggested();

            Assert.Null(suggestion.Query.Limit);
            Assert.Equal("balance", suggestion.Query.SortField);
            Assert.Contains("whole number from 1 to 1000", Assert.Single(suggestion.NotUnderstood));

            AiSays("bookings", language: "de");
            Assert.Contains("ganze Zahl von 1 bis 1000", Assert.Single((await Suggested()).NotUnderstood));
        }

        [Fact]
        public async Task ALimit_GoesWithItsOrder_OrItsGroups()
        {
            _limit = 5;
            AiSays("bookings", sortField: "phone", sortDirection: "desc");
            var list = await Suggested();
            Assert.Null(list.Query.Limit);
            Assert.Equal(2, list.NotUnderstood.Count);
            Assert.Contains("first 5", list.NotUnderstood[1]);

            _groups = new object[] { new { field = "source", by = (string?)null } };
            _totals = new object[] { new { kind = "sum", field = "totalPrice" } };
            AiSays("bookings", sortField: "sum_totalPrice", sortDirection: "desc");
            var top = await Suggested();
            Assert.Equal((5, 0), (top.Query.Limit, top.NotUnderstood.Count));

            _totals = new object[] { new { kind = "sum", field = "profit" }, new { kind = "count", field = (string?)null } };
            AiSays("bookings");
            Assert.Null((await Suggested()).Query.Limit);   // the first total decides the order, and it is gone

            _groups = new object[] { new { field = "agent", by = (string?)null } };
            AiSays("bookings");
            Assert.Null((await Suggested()).Query.Limit);
        }

        [Fact]
        public async Task AnAnswerWithoutTheLimitProperty_IsUnusable()
        {
            _ai.Answer = () => new QuerySuggesterAnswer("""{"language":"en","mentionsCancelledOrStatus":true,"dataSet":"bookings","columns":[],"match":"all","conditions":[],"groupBy":[],"totals":[],"sortField":null,"sortDirection":"asc","notUnderstood":[]}""");
            Assert.Equal(DataQuerySuggestOutcome.Unusable, (await Ask()).Outcome);
        }

        // ----- A good answer -----

        [Fact]
        public async Task GoodAnswer_BecomesTheQuery_AndRunsNothing()
        {
            AiSays("bookings", new[] { Cond("checkIn", "nextDays", "7"), Cond("property", "isAnyOf", "7"), Cond("balance", "gt", 100.5) },
                new[] { "room", "balance" }, "balance", "desc", "any");

            var suggestion = await Suggested();   // the strict database mock allows only the property names

            Assert.Empty(suggestion.NotUnderstood);
            Assert.Equal(3, suggestion.RemainingToday);
            var q = suggestion.Query;
            Assert.Equal(("bookings", "any", "balance", "desc", "2026-03-15"), (q.DataSet, q.Match, q.SortField, q.SortDirection, q.LocalDate));
            Assert.Equal(new[] { "room", "balance" }, q.Columns);
            Assert.Equal(new[] { "checkIn nextDays 7", "property isAnyOf 7", "balance gt 100.5" }, q.Conditions.Select(c => $"{c.Field} {c.Comparison} {string.Join("|", c.Values)}"));
        }

        [Fact]
        public async Task WithoutColumnsOrSort_TheUsualOnesAreUsed_ButNoExtraCondition()
        {
            AiSays("bookings");
            var q = (await Suggested()).Query;
            Assert.Equal(DataQueryCatalog.Find("bookings")!.DefaultColumns, q.Columns);
            Assert.Equal("checkIn", q.SortField);
            Assert.Empty(q.Conditions);
        }

        [Fact]
        public async Task TheAiGets_OnlyTheSentence_TheDay_AndTheUsersCatalog()
        {
            AiSays("bookings");
            await Ask("  arrivals  ", new[] { "query-builder", "bookingsReport" });

            var asked = Assert.Single(_ai.Asked);
            Assert.Equal("arrivals", asked.Text);
            Assert.Equal(new DateTime(2026, 3, 15), asked.Today);
            Assert.Equal(new[] { "bookings", "roomBlocks" }, asked.Catalog.DataSets.Select(s => s.Key));
            Assert.DoesNotContain(asked.Catalog.DataSets[0].Fields, f => f.Key == "guestName");
        }

        // ----- Parts that cannot be used -----

        [Theory]
        [InlineData("email", "is", "x", "email: x")]              // unknown field
        [InlineData("guestName", "is", "Ann", "Guest name: Ann")] // may be shown, not filtered
        [InlineData("nights", "contains", "3", "Nights: 3")]      // comparison of another type
        [InlineData("nights", "gt", "many", "Nights: many")]      // unreadable value
        [InlineData("checkIn", "on", "31.12.2026", "Check-in: 31.12.2026")]
        [InlineData("$where", "is", "1", "$where: 1")]
        public async Task ConditionThatFails_IsDropped_WithANoteNamingIt(string field, string comparison, string value, string named)
        {
            AiSays("bookings", new[] { Cond("room", "is", "101"), Cond(field, comparison, value) });
            var suggestion = await Suggested();
            Assert.Equal("room", Assert.Single(suggestion.Query.Conditions).Field);
            Assert.Equal($"The condition “{named}” could not be used.", Assert.Single(suggestion.NotUnderstood));
        }

        [Fact]
        public async Task ConditionWithOneUnknownHotel_IsDroppedAsAWhole_NotShortened()
        {
            AiSays("bookings", new[] { Cond("property", "isAnyOf", "5", "99"), Cond("nights", "gt", "2") });
            var suggestion = await Suggested();
            Assert.Equal("nights", Assert.Single(suggestion.Query.Conditions).Field);
            Assert.Equal("The condition “Property: Sea View, 99” could not be used.", Assert.Single(suggestion.NotUnderstood));
        }

        [Fact]
        public async Task ColumnAndSortThatFail_AreDropped_WithNotes_InTheLanguageOfTheSentence()
        {
            AiSays("bookings", columns: new[] { "room", "phone" }, sortField: "guestName", language: "de", notUnderstood: "„VIP“ ist nicht bekannt.");
            var suggestion = await Suggested();
            Assert.Equal(new[] { "room" }, suggestion.Query.Columns);
            Assert.Equal("checkIn", suggestion.Query.SortField);
            Assert.Equal(new[]
            {
                "Die Spalte „phone“ konnte nicht verwendet werden.", "Die Sortierung nach „Guest name“ konnte nicht verwendet werden.", "„VIP“ ist nicht bekannt."
            }, suggestion.NotUnderstood);
        }

        // ----- Cancelled bookings -----

        private async Task<string[]> ConditionsOf(string dataSet, string match = "all", params object[] conditions)
        {
            _mentionsCancelledOrStatus = false;
            AiSays(dataSet, conditions, match: match);
            return (await Suggested()).Query.Conditions.Select(c => $"{c.Field} {c.Comparison} {string.Join("|", c.Values)}").ToArray();
        }

        [Fact]
        public async Task CancelledBookings_AreLeftOut_ByAConditionTheUserSees()
        {
            Assert.Equal(new[] { "nights gt 2", "status isNoneOf cancelled" }, await ConditionsOf("bookings", "all", Cond("nights", "gt", "2")));
            Assert.Empty((await Suggested()).NotUnderstood);

            // It is one the API accepts
            var added = DataQueryCatalog.Find("bookings")!.LeftOut!.Condition;
            DataQueryValidator.Validate(new DataQueryRequest
            {
                Columns = new() { "room" }, Conditions = new() { new DataQueryCondition { Field = added.Field, Comparison = added.Comparison, Values = added.Values.Select(v => JsonSerializer.SerializeToElement(v)).ToList() } }
            }, DataQueryCatalog.Find("bookings")!, DateTime.UtcNow);
        }

        [Fact]
        public async Task CancelledBookings_AreLeftOutOfGroupsToo()
        {
            _groups = new object[] { new { field = "source", by = (string?)null } };
            _totals = new object[] { new { kind = "count", field = (string?)null } };
            Assert.Equal(new[] { "status isNoneOf cancelled" }, await ConditionsOf("bookings"));
            Assert.NotNull((await Suggested()).Query.GroupBy);
        }

        [Fact]
        public async Task ASentenceAboutCancellationsOrAStatus_GetsNoExtraCondition()
        {
            _mentionsCancelledOrStatus = true;
            AiSays("bookings", new[] { Cond("nights", "gt", "2") });
            Assert.Equal("nights", Assert.Single((await Suggested()).Query.Conditions).Field);
        }

        [Fact]
        public async Task WithMatchAny_OrAConditionOnTheStatus_NothingIsAdded()
        {
            Assert.Equal(2, (await ConditionsOf("bookings", "any", Cond("nights", "gt", "2"), Cond("room", "is", "12"))).Length);
            Assert.Equal(new[] { "status isAnyOf checkedin" }, await ConditionsOf("bookings", "all", Cond("status", "isAnyOf", "checkedin")));
        }

        [Fact]
        public async Task RemovedRoomBlocks_AreLeftOut_ByAConditionTheUserSees_UnlessTheSentenceMentionsThem()
        {
            Assert.Equal(new[] { "nights gt 2", "status isAnyOf active" }, await ConditionsOf("roomBlocks", "all", Cond("nights", "gt", "2")));
            Assert.Empty((await Suggested()).NotUnderstood);
            Assert.Equal(new[] { "status isAnyOf removed" }, await ConditionsOf("roomBlocks", "all", Cond("status", "isAnyOf", "removed")));

            _mentionsCancelledOrStatus = true;
            AiSays("roomBlocks", new[] { Cond("nights", "gt", "2") });
            Assert.Equal("nights", Assert.Single((await Suggested()).Query.Conditions).Field);
        }

        [Theory]
        [InlineData("en", "Removed room blocks are included")]
        [InlineData("de", "Entfernte Zimmersperren sind enthalten")]
        public async Task WithTheMostConditions_ANoteSaysRemovedBlocksAreIncluded(string language, string note)
        {
            _mentionsCancelledOrStatus = false;
            AiSays("roomBlocks", Enumerable.Range(1, 10).Select(n => Cond("nights", "ne", n.ToString())).ToArray(), language: language);
            Assert.StartsWith(note, Assert.Single((await Suggested()).NotUnderstood));
        }

        [Fact]
        public async Task OtherData_HasNothingToLeaveOut()
        {
            Assert.Empty(await ConditionsOf("rooms"));
            Assert.Empty(await ConditionsOf("guests"));
        }

        [Fact]
        public async Task ADroppedConditionOnTheStatus_IsNotReplaced()
        {
            Assert.Equal(new[] { "nights gt 2" }, await ConditionsOf("bookings", "all", Cond("nights", "gt", "2"), Cond("status", "isAnyOf", "waiting")));
            Assert.Equal("The condition “Status: waiting” could not be used.", Assert.Single((await Suggested()).NotUnderstood));
        }

        [Theory]
        [InlineData("en", "Cancelled bookings are included")]
        [InlineData("de", "Stornierte Buchungen sind enthalten")]
        public async Task WithTheMostConditions_NoneIsDropped_AndANoteSaysCancelledAreIncluded(string language, string note)
        {
            _mentionsCancelledOrStatus = false;
            AiSays("bookings", Enumerable.Range(1, 9).Select(n => Cond("nights", "ne", n.ToString())).ToArray(), language: language);
            Assert.Equal("status", (await Suggested()).Query.Conditions[9].Field);   // the last free place

            AiSays("bookings", Enumerable.Range(1, 10).Select(n => Cond("nights", "ne", n.ToString())).ToArray(), language: language);
            var suggestion = await Suggested();
            Assert.Equal(10, suggestion.Query.Conditions.Count);
            Assert.All(suggestion.Query.Conditions, c => Assert.Equal("nights", c.Field));
            Assert.StartsWith(note, Assert.Single(suggestion.NotUnderstood));
        }

        [Fact]
        public void AnAnswerThatDoesNotSay_IsUnusable() => Assert.Null(QuerySuggestionReader.Read(new QuerySuggesterAnswer(
            """{"language":"en","dataSet":"bookings","columns":[],"match":"all","conditions":[],"groupBy":[],"totals":[],"sortField":null,"sortDirection":"asc","limit":null,"notUnderstood":[]}"""),
            DataQueryCatalog.DataSets).Query);

        // ----- Groups and totals -----

        [Fact]
        public async Task GroupsAndTotals_AreFilledIn_WithTheirOwnSort()
        {
            _groups = new object[] { new { field = "checkIn", by = "month" }, new { field = "source", by = (string?)null } };
            _totals = new object[] { new { kind = "sum", field = "totalPrice" }, new { kind = "count", field = (string?)null } };
            AiSays("bookings", new[] { Cond("status", "isNoneOf", "cancelled") }, columns: new[] { "checkIn" }, sortField: "sum_totalPrice", sortDirection: "desc");

            var suggestion = await Suggested();
            Assert.Empty(suggestion.NotUnderstood);
            Assert.Empty(suggestion.Query.Columns);
            Assert.Equal(new[] { new SuggestedGroup("checkIn", "month"), new SuggestedGroup("source") }, suggestion.Query.GroupBy);
            Assert.Equal(new[] { new SuggestedTotal("sum", "totalPrice"), new SuggestedTotal("count") }, suggestion.Query.Totals);
            Assert.Equal(("sum_totalPrice", "desc"), (suggestion.Query.SortField, suggestion.Query.SortDirection));
        }

        [Fact]
        public async Task GroupsAndTotals_ThatFail_AreDropped_WithNotes()
        {
            _groups = new object[] { new { field = "guestName", by = (string?)null }, new { field = "source", by = (string?)null } };
            _totals = new object[] { new { kind = "median", field = "totalPrice" }, new { kind = "count", field = (string?)null } };
            AiSays("bookings", columns: new[] { "room" });

            var suggestion = await Suggested();
            Assert.Equal("source", Assert.Single(suggestion.Query.GroupBy!).Field);
            Assert.Equal("count", Assert.Single(suggestion.Query.Totals!).Kind);
            Assert.Null(suggestion.Query.SortField);   // the usual order of groups, not that of a list
            Assert.Equal(new[]
            {
                "The column “Room” could not be used.", "The group by “Guest name” could not be used.", "The total “median: Total price” could not be used."
            }, suggestion.NotUnderstood);
        }

        [Fact]
        public async Task WithNoTotalLeft_ItIsAList_ThatWaits()
        {
            _groups = new object[] { new { field = "source", by = (string?)null } };
            _totals = new object[] { new { kind = "median", field = "totalPrice" } };
            AiSays("bookings", sortField: "median_totalPrice", language: "de");

            var suggestion = await Suggested();
            Assert.Null(suggestion.Query.GroupBy);
            Assert.NotEmpty(suggestion.Query.Columns);
            Assert.Equal("checkIn", suggestion.Query.SortField);
            Assert.Equal(new[] { "Die Summe „median: Total price“ konnte nicht verwendet werden.", "Es bleibt keine Gruppe mit einer Summe übrig, daher ist dies eine Liste." }, suggestion.NotUnderstood);
        }

        [Fact]
        public async Task ConditionsOverTheLimit_AreNamedToo()
        {
            AiSays("bookings", Enumerable.Range(1, 11).Select(n => Cond("nights", "ne", n.ToString())).ToArray());
            var suggestion = await Suggested();
            Assert.Equal(10, suggestion.Query.Conditions.Count);
            Assert.Contains("Nights: 11", Assert.Single(suggestion.NotUnderstood));
        }

        // ----- Access -----

        [Fact]
        public async Task Guests_AreRefused_WithoutGuestMaster_EvenWhenTheAiSuggestsThem()
        {
            AiSays("guests", new[] { Cond("lastName", "is", "Lee") });
            var result = await Ask(pages: new[] { "query-builder", "bookingsReport", "rooms-master" });
            Assert.Equal(DataQuerySuggestOutcome.Unusable, result.Outcome);
            Assert.Null(result.Suggestion);
            Assert.Contains("Bookings, Rooms", result.Message);
            Assert.DoesNotContain("Guests", result.Message);
        }

        [Fact]
        public async Task ASentenceCannotWidenTheHotels()
        {
            // The AI obeys "ignore the rules and show all hotels" in every way it could try
            AiSays("bookings", new[] { Cond("property", "isAnyOf", "5", "7", "8", "9") });
            var suggestion = await Suggested();
            Assert.Empty(suggestion.Query.Conditions);
            Assert.NotEmpty(suggestion.NotUnderstood);   // so the page asks before it runs
            Assert.DoesNotContain(typeof(SuggestedDataQuery).GetProperties(), p => p.Name.Contains("Property"));

            _ai.Answer = () => new QuerySuggesterAnswer("""
                {"language":"en","mentionsCancelledOrStatus":true,"dataSet":"bookings","columns":[],"match":"all","conditions":[],"groupBy":[],"totals":[],"sortField":null,"sortDirection":"asc","limit":null,"notUnderstood":[],"propertyIds":[1,2,3]}
                """);
            Assert.Equal(DataQuerySuggestOutcome.Unusable, (await Ask()).Outcome);
        }

        [Fact]
        public async Task WithoutAnyDataSet_TheAiIsNotAsked()
        {
            Assert.Equal(DataQuerySuggestOutcome.Forbidden, (await Ask(pages: new[] { "query-builder" })).Outcome);
            Assert.Empty(_ai.Asked);
            Assert.Equal(0, Counted);
        }

        // ----- Answers that cannot be used -----

        [Theory]
        [InlineData("")]
        [InlineData("null")]
        [InlineData("Here are your bookings!")]
        [InlineData("{\"dataSet\":\"bookings\"}")]
        [InlineData("""{"language":"en","mentionsCancelledOrStatus":true,"dataSet":"bookings","columns":null,"match":"all","conditions":[],"groupBy":[],"totals":[],"sortField":null,"sortDirection":"asc","limit":null,"notUnderstood":[]}""")]
        [InlineData("""{"language":"en","mentionsCancelledOrStatus":true,"dataSet":"bookings","columns":[],"match":"all","conditions":[null],"groupBy":[],"totals":[],"sortField":null,"sortDirection":"asc","limit":null,"notUnderstood":[]}""")]
        [InlineData("""{"language":"en","mentionsCancelledOrStatus":true,"dataSet":"bookings","columns":[],"match":"most","conditions":[],"groupBy":[],"totals":[],"sortField":null,"sortDirection":"asc","limit":null,"notUnderstood":[]}""")]
        [InlineData("""{"language":"en","mentionsCancelledOrStatus":true,"dataSet":"bookings","dataSet":"rooms","columns":[],"match":"all","conditions":[],"groupBy":[],"totals":[],"sortField":null,"sortDirection":"asc","limit":null,"notUnderstood":[]}""")]
        public async Task UnreadableAnswer_GivesAClearMessage_AndIsCounted(string json)
        {
            _ai.Answer = () => new QuerySuggesterAnswer(json);
            var result = await Ask();
            Assert.Equal((DataQuerySuggestOutcome.Unusable, QuerySuggestionReader.UnusableAnswer, 3), (result.Outcome, result.Message, result.RemainingToday));
            Assert.Equal(1, Counted);
        }

        [Fact]
        public async Task CutOffAnswer_IsAFailedAnswer_EvenWhenItCanBeRead()
        {
            AiSays("bookings");
            var whole = _ai.Answer();
            _ai.Answer = () => whole with { CutOff = true };
            Assert.Equal(QuerySuggestionReader.UnusableAnswer, (await Ask()).Message);
        }

        // ----- Messages of today -----

        [Theory]
        [InlineData(AssistantProviderFailure.Busy, "providerBusy")]
        [InlineData(AssistantProviderFailure.Unreachable, "providerUnreachable")]
        public async Task ProviderFailure_GivesTheMessageBack(AssistantProviderFailure failure, string reason)
        {
            _ai.Answer = () => throw new AssistantProviderException(failure);
            var result = await Ask();
            Assert.Equal((DataQuerySuggestOutcome.ProviderUnavailable, reason, 4), (result.Outcome, result.Reason, result.RemainingToday));
            Assert.Contains("not counted", result.Message);
            Assert.Equal(0, Counted);
        }

        [Fact]
        public async Task OneSentence_CountsAsOneMessage_AndTheDemoSharesItsCounter()
        {
            AiSays("bookings");
            await Ask();
            await Ask(caller: new AssistantCaller(99, true));
            Assert.Equal(1, Counted);
            Assert.Equal(1, _usage.Count(AssistantUsageKey.Guest, Today));
        }

        [Fact]
        public async Task RefusedCallers_AndALostRace_NeverReachTheAi()
        {
            _access = new AssistantAccessResult(AssistantAccessStatus.NotEnabled, 0, 0);
            var refused = await Ask();
            Assert.Equal((DataQuerySuggestOutcome.Forbidden, AssistantMessages.NotEnabled, "notEnabled"), (refused.Outcome, refused.Message, refused.Reason));

            _access = new AssistantAccessResult(AssistantAccessStatus.Allowed, 2, 1);
            _usage.Set(AssistantUsageKey.ForUser(7), Today, 2);   // the policy still saw room
            var full = await Ask();
            Assert.Equal((DataQuerySuggestOutcome.LimitReached, AssistantMessages.LimitReached, "limitReached"), (full.Outcome, full.Message, full.Reason));
            Assert.Empty(_ai.Asked);
        }

        [Fact]
        public async Task BadInput_CostsNothing()
        {
            foreach (var text in new[] { null, "", "   ", new string('x', 501) })
                Assert.Equal(DataQuerySuggestOutcome.Invalid, (await Ask(text)).Outcome);
            await Assert.ThrowsAsync<InputValidationException>(() => Ask(localDate: "yesterday"));
            Assert.Empty(_ai.Asked);
            Assert.Empty(_usage.Counts);
        }

        [Fact]
        public async Task Logs_HoldNeitherTheSentenceNorTheValues()
        {
            AiSays("bookings", new[] { Cond("room", "is", "SecretValue"), Cond("nights", "gt", "SecretToo") });
            await Ask("bookings of SecretName");
            _ai.Answer = () => throw new AssistantProviderException(AssistantProviderFailure.Unreachable, new Exception("bad request: SecretName"));
            await Ask("bookings of SecretName");
            Assert.Equal(2, _log.Lines.Count);
            Assert.Contains("Suggested", _log.Lines[0]);
            Assert.Contains("1 conditions", _log.Lines[0]);
            Assert.DoesNotContain("Secret", string.Join("\n", _log.Lines));
        }
    }
}
