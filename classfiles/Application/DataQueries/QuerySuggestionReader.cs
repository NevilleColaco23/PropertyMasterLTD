using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>What is left of the model's answer after checking. Query is null when nothing can be used; Problem then says why.</summary>
    public sealed record QuerySuggestionReading(SuggestedDataQuery? Query, IReadOnlyList<string> NotUnderstood, string? Problem = null);

    /// <summary>
    /// Reads the model's answer as untrusted input. Every column, condition and sort goes through the validator of the
    /// run endpoint; what fails is left out as a whole and named in a note, because the query can then show more than
    /// was asked for. A condition is never repaired or shortened.
    /// </summary>
    public static class QuerySuggestionReader
    {
        public const string UnusableAnswer = "The answer could not be used. Please try again or change by hand.";
        private const int MaxNotes = 10;
        private const int MaxNoteLength = 200;

        private static readonly JsonSerializerOptions Strict = new(JsonSerializerDefaults.General)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectNullableAnnotations = true,
            AllowDuplicateProperties = false
        };

        // The shape the model is asked for. Every property must be there, and nothing else.
        private sealed class Answer
        {
            public required string Language { get; init; }
            public required bool MentionsCancelledOrStatus { get; init; }
            public required string? DataSet { get; init; }
            public required List<string> Columns { get; init; }
            public required string Match { get; init; }
            public required List<Condition> Conditions { get; init; }
            public required List<Group> GroupBy { get; init; }
            public required List<Total> Totals { get; init; }
            public required string? SortField { get; init; }
            public required string SortDirection { get; init; }
            public required JsonElement? Limit { get; init; }
            public required List<string> NotUnderstood { get; init; }
        }

        private sealed class Group
        {
            public required string Field { get; init; }
            public required string? By { get; init; }
        }

        private sealed class Total
        {
            public required string Kind { get; init; }
            public required string? Field { get; init; }
        }

        private sealed class Condition
        {
            public required string Field { get; init; }
            public required string Comparison { get; init; }
            public required List<JsonElement> Values { get; init; }
        }

        /// <param name="dataSets">The data sets as this user may use them, from <see cref="DataQueryCatalog.ForUser"/>.</param>
        public static QuerySuggestionReading Read(QuerySuggesterAnswer sent, IReadOnlyList<DataSetDefinition> dataSets)
        {
            Answer? answer = null;
            try
            {
                if (!sent.CutOff) answer = JsonSerializer.Deserialize<Answer>(sent.Json, Strict);
            }
            catch (JsonException)
            {
                // Not kept or logged: the text of the error can quote the answer
            }
            // A null inside a list gets past the serializer
            if (answer == null || answer.Match is not ("all" or "any") || answer.Columns.Contains(null!)
                || answer.Conditions.Contains(null!) || answer.GroupBy.Contains(null!) || answer.Totals.Contains(null!) || answer.NotUnderstood.Contains(null!))
                return new(null, Array.Empty<string>(), UnusableAnswer);

            var german = answer.Language == "de";
            string Say(string en, string de) => german ? de : en;

            if (dataSets.FirstOrDefault(s => s.Key == answer.DataSet) is not { } dataSet)
            {
                var offered = string.Join(", ", dataSets.Select(s => s.Label));
                return new(null, Array.Empty<string>(), Say(
                    $"This does not match the data you can ask for: {offered}. Please say it differently or change by hand.",
                    $"Das passt nicht zu den Daten, die Sie abfragen können: {offered}. Bitte formulieren Sie es anders oder ändern Sie die Auswahl von Hand."));
            }

            var parts = DataQueryParts.Keep(dataSet, answer.Columns, answer.Match,
                answer.Conditions.Select(c => new DataQueryCondition { Field = c.Field, Comparison = c.Comparison, Values = c.Values }),
                answer.SortField, answer.SortDirection,
                answer.GroupBy.Select(g => new SuggestedGroup(g.Field, g.By)).ToList(), answer.Totals.Select(t => new SuggestedTotal(t.Kind, t.Field)).ToList(), answer.Limit);

            var dropped = new List<string>();
            foreach (var key in parts.DroppedColumns)
                dropped.Add(Say($"The column “{Name(key)}” could not be used.", $"Die Spalte „{Name(key)}“ konnte nicht verwendet werden."));
            foreach (var g in parts.DroppedGroups)
                dropped.Add(Say($"The group by “{Name(g.Field)}” could not be used.", $"Die Gruppierung nach „{Name(g.Field)}“ konnte nicht verwendet werden."));
            foreach (var t in parts.DroppedTotals)
            {
                var what = Cut(t.Field == null ? t.Kind : $"{t.Kind}: {Name(t.Field)}");
                dropped.Add(Say($"The total “{what}” could not be used.", $"Die Summe „{what}“ konnte nicht verwendet werden."));
            }
            if (parts.GroupingLost)
                dropped.Add(Say("There is no group with a total left, so this is a list.", "Es bleibt keine Gruppe mit einer Summe übrig, daher ist dies eine Liste."));
            foreach (var c in parts.DroppedConditions)
            {
                var what = Name(c.Field!);
                if (c.Values!.Count > 0) what += ": " + string.Join(", ", c.Values.Select(v => Shown(c.Field!, DataQueryParts.Text(v))));
                what = Cut(what);
                dropped.Add(Say($"The condition “{what}” could not be used.", $"Die Bedingung „{what}“ konnte nicht verwendet werden."));
            }
            if (parts.DroppedSort is { } by)
                dropped.Add(Say($"The sorting by “{Name(by)}” could not be used.", $"Die Sortierung nach „{Name(by)}“ konnte nicht verwendet werden."));
            if (parts.DroppedLimit is { } limit)
                dropped.Add(limit.IsValid
                    ? Say($"The limit to the first {limit.Value} could not be used without its order or groups.", $"Die Begrenzung auf die ersten {limit.Value} konnte ohne ihre Sortierung oder Gruppen nicht verwendet werden.")
                    : Say($"The limit “{Cut(limit.Value)}” could not be used. It must be a whole number from 1 to {DataQueryValidator.MaxLimit}.",
                        $"Die Begrenzung „{Cut(limit.Value)}“ konnte nicht verwendet werden. Sie muss eine ganze Zahl von 1 bis {DataQueryValidator.MaxLimit} sein."));

            var query = parts.Query;
            // The first ones without an order are the newest records
            if (query.SortField == null && query.GroupBy == null && query.Limit == null)
                query = query with { SortField = dataSet.Fields.FirstOrDefault(f => f.Key == dataSet.DefaultSort && f.CanSort)?.Key, SortDirection = dataSet.DefaultDirection };

            // The server would add it anyway; here the user sees it before the query runs. It applies with "any" too
            if (dataSet.Period is { } period && query.Conditions.All(c => c.Field != period.Field))
                query = query with { Conditions = query.Conditions.Append(new SuggestedCondition(period.Field, "lastDays", new[] { period.DefaultDays.ToString(CultureInfo.InvariantCulture) })).ToList() };

            // A normal condition that the user sees and can remove. With "any" it would add rows, and a condition on the
            // status, also one that was dropped, means the sentence was about it after all.
            if (dataSet.LeftOut is { } leftOut && leftOut.Condition is var without && !answer.MentionsCancelledOrStatus && query.Match == "all"
                && !query.Conditions.Select(c => c.Field).Concat(parts.DroppedConditions.Select(c => c.Field)).Contains(without.Field))
            {
                if (query.Conditions.Count < DataQueryValidator.MaxConditions)
                    query = query with { Conditions = query.Conditions.Append(new SuggestedCondition(without.Field, without.Comparison, without.Values)).ToList() };
                else
                    dropped.Add(Say($"{leftOut.Rows} are included: there are too many conditions to leave them out.",
                        $"{leftOut.RowsInGerman} sind enthalten: Es gibt zu viele Bedingungen, um sie auszuschließen."));
            }

            // Ours come first: they must not be lost behind a long list from the model
            var notes = dropped.Concat(answer.NotUnderstood.Where(n => !string.IsNullOrWhiteSpace(n)).Take(MaxNotes).Select(n => Cut(n.Trim()))).ToList();

            return new(query, notes);

            // A field or value of the catalog by its label, anything else as the model wrote it
            string Name(string key) => Cut(dataSet.Fields.FirstOrDefault(f => f.Key == key)?.Label ?? key);
            string Shown(string field, string value) =>
                dataSet.Fields.FirstOrDefault(f => f.Key == field)?.Choices.FirstOrDefault(c => c.Key == value)?.Label ?? value;
        }

        private static string Cut(string text) => text.Length <= MaxNoteLength ? text : text[..MaxNoteLength] + "…";
    }
}
