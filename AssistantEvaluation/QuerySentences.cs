using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PropertyMaster.Application.Assistant;
using PropertyMaster.Application.DataQueries;

namespace PropertyMaster.AssistantEvaluation;

/// <param name="Accepted">The queries that are right; more than one where the sentence can be read in more ways. Empty: no data set fits.</param>
/// <param name="NotUnderstood">Whether the sentence asks for something the catalog does not have, so a note is expected.</param>
public sealed record QuerySentence(string Id, string Language, string Text, List<ExpectedQuery> Accepted, bool NotUnderstood = false);

/// <param name="GroupBy">With Totals: the groups that are expected. None: the answer must be a list.</param>
/// <param name="Limit">Always compared: none means the answer must not have one.</param>
/// <summary>Columns and sort are compared only when they are given here: then the sentence asks for them.</summary>
public sealed record ExpectedQuery(string DataSet, List<SuggestedCondition> Conditions, string Match = "all",
    List<string>? Columns = null, string? SortField = null, string SortDirection = "asc",
    List<SuggestedGroup>? GroupBy = null, List<SuggestedTotal>? Totals = null, int? Limit = null);

public sealed record SentenceOutcome(QuerySentence Sentence, bool Matches, string Got, int? OutputTokens, bool CutOff, double Seconds, string? Error = null);

/// <summary>How well sentences become Query Builder queries. The catalog and the date are fixed, so the expected answers stay right.</summary>
public static class QuerySentences
{
    /// <summary>A Wednesday.</summary>
    public static readonly DateTime Today = new(2026, 3, 18, 0, 0, 0, DateTimeKind.Utc);

    private static readonly string[] Pages =
    {
        DataQueryCatalog.QueryBuilderPage, DataQueryCatalog.BookingsPage, DataQueryCatalog.GuestsPage, DataQueryCatalog.RoomsPage,
        DataQueryCatalog.StaffPage, DataQueryCatalog.PropertiesPage, DataQueryCatalog.NotTheDemoGuest,
        DataQueryCatalog.SystemAdminsOnly
    };
    private static readonly Dictionary<int, string> Hotels = new() { [1] = "Sea View", [2] = "Alpine Lodge" };
    private static readonly StaffListNames StaffLists = new(
        new Dictionary<int, string> { [1] = "Front Office", [2] = "Housekeeping", [3] = "Kitchen" },
        new Dictionary<int, string> { [1] = "Receptionist", [2] = "Cook", [3] = "Room Attendant" });
    private static readonly AdminLists AdminLists = new() { Hotels = Hotels };   // the AI gets no more than this
    private static readonly List<DataSetDefinition> DataSets = DataQueryCatalog.DataSets.Select(s => DataQueryCatalog.ForUser(s, Pages, Hotels, StaffLists, AdminLists)).ToList();

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    /// <summary>Reads the file and checks that every expected query is one the API accepts.</summary>
    public static List<QuerySentence> Load(string json)
    {
        var sentences = JsonSerializer.Deserialize<List<QuerySentence>>(json, Json) ?? throw new InvalidDataException("the file is empty.");
        foreach (var s in sentences)
        {
            if (string.IsNullOrWhiteSpace(s.Id) || string.IsNullOrWhiteSpace(s.Text) || s.Accepted == null || s.Language is not ("en" or "de"))
                throw new InvalidDataException($"{s.Id}: every sentence needs an id, a text, \"en\" or \"de\", and \"accepted\".");
            foreach (var e in s.Accepted)
            {
                var dataSet = DataSets.FirstOrDefault(d => d.Key == e.DataSet) ?? throw new InvalidDataException($"{s.Id}: unknown data set.");
                try
                {
                    DataQueryValidator.Validate(new DataQueryRequest
                    {
                        Limit = e.Limit is { } limit ? JsonSerializer.SerializeToElement(limit) : null,
                        GroupBy = e.GroupBy?.Select(g => (DataQueryGroup?)new DataQueryGroup { Field = g.Field, By = g.By }).ToList(),
                        Totals = e.Totals?.Select(t => (DataQueryTotal?)new DataQueryTotal { Kind = t.Kind, Field = t.Field }).ToList(),
                        Columns = e.GroupBy != null ? null : (e.Columns ?? new List<string> { dataSet.Fields[0].Key }).ToList<string?>(), Match = e.Match, SortField = e.SortField, SortDirection = e.SortDirection,
                        Conditions = e.Conditions.Select(c => (DataQueryCondition?)new DataQueryCondition
                        {
                            Field = c.Field, Comparison = c.Comparison, Values = c.Values.Select(v => JsonSerializer.SerializeToElement(v)).ToList()
                        }).ToList()
                    }, dataSet, Today);
                }
                catch (Application.Common.Exceptions.InputValidationException ex)
                {
                    throw new InvalidDataException($"{s.Id}: {string.Join(" ", ex.Errors.SelectMany(x => x.Value))}");
                }
            }
        }
        if (sentences.GroupBy(s => s.Id).FirstOrDefault(g => g.Count() > 1) is { } twice) throw new InvalidDataException($"the id {twice.Key} is used twice.");
        return sentences;
    }

    public static async Task<List<SentenceOutcome>> RunAsync(IEnumerable<QuerySentence> sentences, IQuerySuggester suggester, Action<string> log, CancellationToken ct = default)
    {
        var catalog = DataQueryCatalog.Describe(Pages, Hotels, StaffLists, AdminLists);
        var outcomes = new List<SentenceOutcome>();
        foreach (var s in sentences)
        {
            var started = Stopwatch.GetTimestamp();
            SentenceOutcome outcome;
            try
            {
                var answer = await suggester.SuggestAsync(new QuerySuggesterRequest(s.Text, Today, catalog), ct);
                var reading = QuerySuggestionReader.Read(answer, DataSets);
                outcome = new(s, Matches(s, answer, reading), answer.CutOff ? "cut off" : Describe(reading), answer.OutputTokens, answer.CutOff,
                    Stopwatch.GetElapsedTime(started).TotalSeconds);
            }
            catch (AssistantProviderException ex)
            {
                outcome = new(s, false, "", null, false, Stopwatch.GetElapsedTime(started).TotalSeconds, ex.Failure.ToString());
            }
            outcomes.Add(outcome);
            log($"  {s.Id}: {(outcome.Error ?? (outcome.Matches ? "match" : "NO MATCH"))}");
        }
        return outcomes;
    }

    public static bool Matches(QuerySentence s, QuerySuggesterAnswer answer, QuerySuggestionReading reading)
    {
        if (answer.CutOff || reading.Problem == QuerySuggestionReader.UnusableAnswer) return false;
        if (reading.Query is not { } q) return s.Accepted.Count == 0;
        return reading.NotUnderstood.Count > 0 == s.NotUnderstood && s.Accepted.Any(e =>
            e.DataSet == q.DataSet
            && e.Limit == q.Limit
            // The first ones of the newest records have no sort field, so an unexpected one gives other rows
            && (e.Limit == null || e.SortField == q.SortField || (e.SortField == null && e.GroupBy != null))
            && (q.Conditions.Count < 2 || e.Match == q.Match)
            && e.Conditions.Select(Key).Order(StringComparer.Ordinal).SequenceEqual(q.Conditions.Select(Key).Order(StringComparer.Ordinal))
            && (e.GroupBy ?? new()).ToHashSet().SetEquals(q.GroupBy ?? Array.Empty<SuggestedGroup>())
            && (e.Totals ?? new()).ToHashSet().SetEquals(q.Totals ?? Array.Empty<SuggestedTotal>())
            && (e.Columns == null || e.Columns.SequenceEqual(q.Columns))
            && (e.SortField == null || (e.SortField == q.SortField && e.SortDirection == q.SortDirection)));
    }

    /// <summary>A condition as text. Capitals, the order of a list and "100" or "100.0" make no difference.</summary>
    private static string Key(SuggestedCondition c)
    {
        var values = c.Values.Select(v => decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var n)
            ? n.ToString("0.############", CultureInfo.InvariantCulture) : v.ToLowerInvariant());
        if (c.Comparison is "isAnyOf" or "isNoneOf") values = values.Order(StringComparer.Ordinal);
        return $"{c.Field} {c.Comparison} {string.Join("|", values)}".Trim();
    }

    private static string Describe(QuerySuggestionReading r) => r.Query is not { } q ? "no query: " + r.Problem
        : $"{q.DataSet} [{string.Join(q.Match == "any" ? " or " : " and ", q.Conditions.Select(Key))}]"
          + (q.GroupBy == null ? "" : $" by {string.Join(", ", q.GroupBy.Select(g => $"{g.Field} {g.By}".Trim()))} with {string.Join(", ", q.Totals!.Select(t => $"{t.Kind} {t.Field}".Trim()))}")
          + $" sort {q.SortField} {q.SortDirection}" + (q.Limit == null ? "" : $" first {q.Limit}")
          + (r.NotUnderstood.Count == 0 ? "" : " notes: " + string.Join("; ", r.NotUnderstood));

    public static string Summary(IReadOnlyList<SentenceOutcome> outcomes)
    {
        string Share(string name, IEnumerable<SentenceOutcome> some) { var l = some.ToList(); return $"{name}: {l.Count(o => o.Matches)}/{l.Count}"; }
        var tokens = outcomes.Where(o => o.OutputTokens != null).Select(o => o.OutputTokens!.Value).ToList();
        var answered = outcomes.Where(o => o.Error == null).ToList();
        return string.Join(Environment.NewLine, new[]
        {
            Share("Matches", outcomes) + ", " + Share("English", outcomes.Where(o => o.Sentence.Language == "en")) + ", " + Share("German", outcomes.Where(o => o.Sentence.Language == "de")),
            Share("Sentences that ask for something the catalog lacks", outcomes.Where(o => o.Sentence.NotUnderstood || o.Sentence.Accepted.Count == 0)),
            tokens.Count == 0 ? "Output tokens: not reported" : $"Output tokens: average {tokens.Average().ToString("0", CultureInfo.InvariantCulture)}, highest {tokens.Max()}",
            $"Cut off: {outcomes.Count(o => o.CutOff)}, errors: {outcomes.Count(o => o.Error != null)}",
            answered.Count == 0 ? "Seconds: none" : $"Seconds: average {answered.Average(o => o.Seconds).ToString("0.0", CultureInfo.InvariantCulture)}, highest {answered.Max(o => o.Seconds).ToString("0.0", CultureInfo.InvariantCulture)}"
        });
    }

    public static string Report(IReadOnlyList<SentenceOutcome> outcomes, string deployment, int requests, DateTime utcNow)
    {
        static string Cell(string text) => text.Replace("|", "\\|").Replace("\n", " ");
        var md = new StringBuilder($"# Sentences to queries, {utcNow:yyyy-MM-dd HH:mm} UTC\n\nDeployment `{deployment}`, {requests} Azure requests.\n\n");
        foreach (var line in Summary(outcomes).Split(Environment.NewLine)) md.Append("- ").Append(line).Append('\n');
        md.Append("\n| Id | Sentence | Result | Tokens | What came back |\n|---|---|---|---:|---|\n");
        foreach (var o in outcomes)
            md.Append($"| {o.Sentence.Id} | {Cell(o.Sentence.Text)} | {o.Error ?? (o.Matches ? "match" : "**no match**")} | {o.OutputTokens} | {Cell(o.Got)} |\n");
        return md.ToString();
    }
}
