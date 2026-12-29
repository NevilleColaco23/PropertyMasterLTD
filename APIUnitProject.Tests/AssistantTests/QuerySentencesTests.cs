using System.Text.Json;
using PropertyMaster.Application.Assistant;
using PropertyMaster.Application.DataQueries;
using PropertyMaster.AssistantEvaluation;

namespace APIUnitProject.Tests.AssistantTests
{
    /// <summary>The evaluation of sentences, without Azure: the sentence file, the comparison and the figures.</summary>
    public class QuerySentencesTests
    {
        private static List<QuerySentence> File() => QuerySentences.Load(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "query-sentences.json")));

        [Fact]
        public void TheFile_HoldsOnlyQueriesTheApiAccepts_InBothLanguages()
        {
            var sentences = File();
            Assert.InRange(sentences.Count, 18, 65);
            foreach (var set in DataQueryCatalog.DataSets)
                foreach (var language in new[] { "en", "de" })
                    Assert.Contains(sentences, s => s.Language == language && s.Accepted.Any(e => e.DataSet == set.Key));
            foreach (var language in new[] { "en", "de" })
            {
                Assert.True(sentences.Count(s => s.Language == language && s.Accepted.Any(e => e.Limit != null)) >= 4);
                Assert.Contains(sentences, s => s.Language == language && s.Text.Contains(language == "en" ? "room 2" : "Zimmer 2") && s.Accepted.All(e => e.Limit == null));
            }
            Assert.True(sentences.Count(s => s.Language == "de") >= 8);
            Assert.True(sentences.Count(s => s.NotUnderstood || s.Accepted.Count == 0) >= 4);
        }

        [Fact]
        public void AnExpectedQueryTheApiRefuses_IsReported() => Assert.Throws<InvalidDataException>(() => QuerySentences.Load(
            """[{"id":"x","language":"en","text":"t","accepted":[{"dataSet":"rooms","conditions":[{"field":"sleeps","comparison":"gt","values":["many"]}]}]}]"""));

        private sealed class Scripted : IQuerySuggester
        {
            private readonly Queue<Func<QuerySuggesterAnswer>> _answers;
            public Scripted(params Func<QuerySuggesterAnswer>[] answers) => _answers = new(answers);
            public Task<QuerySuggesterAnswer> SuggestAsync(QuerySuggesterRequest request, CancellationToken ct = default) => Task.FromResult(_answers.Dequeue()());
        }

        private static QuerySuggesterAnswer Says(int tokens, string field, string comparison, string[] values, params string[] notes) => Limited(null, tokens, field, comparison, values, notes);

        private static QuerySuggesterAnswer Limited(int? limit, int tokens, string field, string comparison, string[] values, params string[] notes) => new(JsonSerializer.Serialize(new
        {
            language = "en", mentionsCancelledOrStatus = true, dataSet = "bookings", columns = Array.Empty<string>(), match = "all", conditions = new[] { new { field, comparison, values } },
            groupBy = Array.Empty<object>(), totals = Array.Empty<object>(), sortField = (string?)null, sortDirection = "asc", limit, notUnderstood = notes
        }), OutputTokens: tokens);

        [Fact]
        public async Task CountsMatches_Tokens_CutOffAnswers_AndErrors()
        {
            var sentence = new QuerySentence("s", "en", "t", new()
            {
                new ExpectedQuery("bookings", new() { new SuggestedCondition("source", "isAnyOf", new[] { "ota", "phone" }) })
            });
            var outcomes = await QuerySentences.RunAsync(Enumerable.Repeat(sentence, 5), new Scripted(
                () => Says(100, "source", "isAnyOf", new[] { "phone", "ota" }),              // another order is the same
                () => Says(200, "source", "isAnyOf", new[] { "phone" }),
                () => Says(300, "source", "isAnyOf", new[] { "ota", "phone" }, "a note"),   // a note nobody expected
                () => new QuerySuggesterAnswer("{", CutOff: true, OutputTokens: 3000),
                () => throw new AssistantProviderException(AssistantProviderFailure.Busy)), _ => { });

            Assert.Equal(new[] { true, false, false, false, false }, outcomes.Select(o => o.Matches));
            var summary = QuerySentences.Summary(outcomes);
            Assert.Contains("Matches: 1/5", summary);
            Assert.Contains("average 900, highest 3000", summary);
            Assert.Contains("Cut off: 1, errors: 1", summary);
            Assert.Contains("| s |", QuerySentences.Report(outcomes, "pm", 5, DateTime.UtcNow));
        }

        [Fact]
        public async Task TheLimit_MustBeTheExpectedOne_AlsoWhenNoneIsExpected()
        {
            QuerySentence Expecting(int? limit) => new("s", "en", "t", new() { new ExpectedQuery("bookings", new() { new SuggestedCondition("room", "is", new[] { "2" }) }, Limit: limit) });
            Func<QuerySuggesterAnswer> Answer(int? limit) => () => Limited(limit, 1, "room", "is", new[] { "2" });

            var outcomes = await QuerySentences.RunAsync(new[] { Expecting(3), Expecting(3), Expecting(3), Expecting(null), Expecting(null) },
                new Scripted(Answer(3), Answer(2), Answer(null), Answer(null), Answer(2)), _ => { });

            Assert.Equal(new[] { true, false, false, true, false }, outcomes.Select(o => o.Matches));
            Assert.Contains("first 2", outcomes[4].Got);
        }

        [Fact]
        public async Task ASentenceAboutSomethingElse_MatchesWhenNoDataSetIsGiven_ButNotWhenTheAnswerIsUnreadable()
        {
            var other = new QuerySentence("s", "en", "weather", new());
            var outcomes = await QuerySentences.RunAsync(new[] { other, other }, new Scripted(
                () => new("""{"language":"en","mentionsCancelledOrStatus":true,"dataSet":null,"columns":[],"match":"all","conditions":[],"groupBy":[],"totals":[],"sortField":null,"sortDirection":"asc","limit":null,"notUnderstood":["weather"]}"""),
                () => new("no JSON")), _ => { });
            Assert.Equal(new[] { true, false }, outcomes.Select(o => o.Matches));
        }
    }
}
