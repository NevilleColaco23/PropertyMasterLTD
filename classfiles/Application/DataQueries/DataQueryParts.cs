using System.Globalization;
using System.Text.Json;
using PropertyMaster.Application.Common.Exceptions;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>What is left of a query that was not made on the page just now, and what had to be left out.</summary>
    /// <param name="Query">SortField is null when there was none or it was left out.</param>
    /// <param name="GroupingLost">It asked for groups, but no group or no total is left: it is a list now.</param>
    /// <param name="DroppedLimit">Null when there was none or it was kept.</param>
    public sealed record KeptQueryParts(
        SuggestedDataQuery Query, IReadOnlyList<string> DroppedColumns, IReadOnlyList<DataQueryCondition> DroppedConditions, string? DroppedSort,
        IReadOnlyList<SuggestedGroup> DroppedGroups, IReadOnlyList<SuggestedTotal> DroppedTotals, bool GroupingLost, DroppedLimit? DroppedLimit);

    /// <param name="IsValid">The number is fine, but the order or the groups it counts are gone: the first of another order are other rows.</param>
    public sealed record DroppedLimit(string Value, bool IsValid);

    /// <summary>
    /// Checks a query part by part with the validator of the run endpoint: the AI's answer, and a saved query whose
    /// fields may no longer be available. What fails is left out as a whole. A condition is never repaired or shortened.
    /// </summary>
    public static class DataQueryParts
    {
        /// <param name="dataSet">From <see cref="DataQueryCatalog.ForUser"/>.</param>
        public static KeptQueryParts Keep(DataSetDefinition dataSet, IEnumerable<string> columns, string match,
            IEnumerable<DataQueryCondition> conditions, string? sortField, string sortDirection,
            IReadOnlyCollection<SuggestedGroup>? groupBy = null, IReadOnlyCollection<SuggestedTotal>? totals = null,
            JsonElement? limit = null)
        {
            var anyColumn = new List<string?> { dataSet.Fields[0].Key };
            bool Passes(DataQueryRequest request)
            {
                try { DataQueryValidator.Validate(request, dataSet, DateTime.UtcNow); return true; }
                catch (InputValidationException) { return false; }
            }

            var (groups, droppedGroups) = Split(groupBy, DataGrouping.MaxFields, g => g.Field,
                g => Passes(new() { GroupBy = new() { Sent(g) }, Totals = new() { new() { Kind = "count" } } }));
            var anyGroup = dataSet.Fields.Where(f => f.CanGroup && f.Type != DataFieldType.Date).Take(1).Select(f => (DataQueryGroup?)new DataQueryGroup { Field = f.Key }).ToList();
            var (keptTotals, droppedTotals) = Split(totals, DataGrouping.MaxTotals, t => (t.Kind, t.Field ?? ""),
                t => Passes(new() { GroupBy = anyGroup, Totals = new() { Sent(t) } }));
            var grouped = groups.Count > 0 && keptTotals.Count > 0;
            var groupingLost = !grouped && (groupBy is { Count: > 0 } || totals is { Count: > 0 });

            var keptColumns = new List<string>();
            var droppedColumns = new List<string>();
            // A field that is grouped by has its column anyway
            foreach (var key in columns.Distinct().Where(key => !grouped || groups.All(g => g.Field != key)))
                (!grouped && keptColumns.Count < DataQueryValidator.MaxColumns && Passes(new() { Columns = new() { key } }) ? keptColumns : droppedColumns).Add(key);
            if (keptColumns.Count == 0 && !grouped) keptColumns = dataSet.DefaultColumns.Where(key => dataSet.Fields.Any(f => f.Key == key)).ToList();

            var keptConditions = new List<SuggestedCondition>();
            var droppedConditions = new List<DataQueryCondition>();
            var sent = conditions.ToList();
            // "After the 1st" and "before the 9th" are a period only together
            var period = dataSet.Period is { } rule ? sent.Where(c => c.Field == rule.Field).ToList() : new();
            var periodPasses = period.Count is > 1 and <= DataQueryValidator.MaxConditions && Passes(new() { Columns = anyColumn, Conditions = period.ToList<DataQueryCondition?>() });
            var most = DataQueryValidator.MaxConditions + (period.Count > 0 ? 1 : 0);
            foreach (var c in sent)
            {
                // Only one condition can be about the availability
                var again = dataSet.Fields.Any(f => f.Key == c.Field && f.Type == DataFieldType.Availability) && keptConditions.Any(k => k.Field == c.Field);
                if (!again && keptConditions.Count < most && ((periodPasses && period.Contains(c)) || Passes(new() { Columns = anyColumn, Conditions = new() { c } })))
                    keptConditions.Add(new SuggestedCondition(c.Field!, c.Comparison!, (c.Values ?? new()).Select(Text).ToList()));
                else
                    droppedConditions.Add(c);
            }

            var sorted = !string.IsNullOrEmpty(sortField);
            var sortPasses = sorted && Passes(grouped
                ? new() { GroupBy = groups.Select(Sent).ToList(), Totals = keptTotals.Select(Sent).ToList(), SortField = sortField, SortDirection = sortDirection }
                : new() { Columns = anyColumn, SortField = sortField, SortDirection = sortDirection });
            var limitPasses = Passes(new() { Columns = anyColumn, Limit = limit });
            var limitKept = limitPasses && (!sorted || sortPasses) && !groupingLost && droppedGroups.Count == 0
                // Without a chosen order the first total decides
                && (sorted || totals?.FirstOrDefault() is not { } first || !droppedTotals.Contains(first));
            var hasLimit = limit is { ValueKind: not JsonValueKind.Null };
            return new KeptQueryParts(
                new SuggestedDataQuery(dataSet.Key, keptColumns, match, keptConditions, sortPasses ? sortField : null, sortPasses && sortDirection == "desc" ? "desc" : "asc",
                    GroupBy: grouped ? groups : null, Totals: grouped ? keptTotals : null,
                    Limit: hasLimit && limitKept ? limit!.Value.GetInt32() : null),
                // The order of groups that are gone needs no word of its own
                droppedColumns, droppedConditions, sorted && !sortPasses && !groupingLost ? sortField : null, droppedGroups, droppedTotals, groupingLost,
                hasLimit && !limitKept ? new DroppedLimit(Text(limit!.Value), limitPasses) : null);
        }

        private static DataQueryGroup? Sent(SuggestedGroup g) => new() { Field = g.Field, By = g.By };
        private static DataQueryTotal? Sent(SuggestedTotal t) => new() { Kind = t.Kind, Field = t.Field };

        /// <summary>What passes, up to the limit, and what does not. The same thing twice counts once.</summary>
        private static (List<T> Kept, List<T> Dropped) Split<T, TKey>(IEnumerable<T>? all, int max, Func<T, TKey> key, Func<T, bool> passes)
        {
            var (kept, dropped) = (new List<T>(), new List<T>());
            foreach (var part in (all ?? Array.Empty<T>()).DistinctBy(key)) (kept.Count < max && passes(part) ? kept : dropped).Add(part);
            return (kept, dropped);
        }

        /// <summary>A value as the run endpoint takes it: text, or a number written out.</summary>
        public static string Text(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()!,
            JsonValueKind.Number when value.TryGetDecimal(out var number) => number.ToString(CultureInfo.InvariantCulture),
            _ => value.GetRawText()
        };
    }
}
