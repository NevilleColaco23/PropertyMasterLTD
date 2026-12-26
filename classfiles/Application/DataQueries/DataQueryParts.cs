using System.Globalization;
using System.Text.Json;
using PropertyMaster.Application.Common.Exceptions;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>What is left of a query that was not made on the page just now, and what had to be left out.</summary>
    /// <param name="Query">SortField is null when there was none or it was left out.</param>
    public sealed record KeptQueryParts(
        SuggestedDataQuery Query, IReadOnlyList<string> DroppedColumns, IReadOnlyList<DataQueryCondition> DroppedConditions, string? DroppedSort);

    /// <summary>
    /// Checks a query part by part with the validator of the run endpoint: the AI's answer, and a saved query whose
    /// fields may no longer be available. What fails is left out as a whole. A condition is never repaired or shortened.
    /// </summary>
    public static class DataQueryParts
    {
        /// <param name="dataSet">From <see cref="DataQueryCatalog.ForUser"/>.</param>
        public static KeptQueryParts Keep(DataSetDefinition dataSet, IEnumerable<string> columns, string match,
            IEnumerable<DataQueryCondition> conditions, string? sortField, string sortDirection)
        {
            var anyColumn = new List<string?> { dataSet.Fields[0].Key };
            bool Passes(DataQueryRequest request)
            {
                try { DataQueryValidator.Validate(request, dataSet, DateTime.UtcNow); return true; }
                catch (InputValidationException) { return false; }
            }

            var keptColumns = new List<string>();
            var droppedColumns = new List<string>();
            foreach (var key in columns.Distinct())
                (keptColumns.Count < DataQueryValidator.MaxColumns && Passes(new() { Columns = new() { key } }) ? keptColumns : droppedColumns).Add(key);
            if (keptColumns.Count == 0) keptColumns = dataSet.DefaultColumns.Where(key => dataSet.Fields.Any(f => f.Key == key)).ToList();

            var keptConditions = new List<SuggestedCondition>();
            var droppedConditions = new List<DataQueryCondition>();
            foreach (var c in conditions)
            {
                if (keptConditions.Count < DataQueryValidator.MaxConditions && Passes(new() { Columns = anyColumn, Conditions = new() { c } }))
                    keptConditions.Add(new SuggestedCondition(c.Field!, c.Comparison!, (c.Values ?? new()).Select(Text).ToList()));
                else
                    droppedConditions.Add(c);
            }

            var sorted = !string.IsNullOrEmpty(sortField);
            var sortPasses = sorted && Passes(new() { Columns = anyColumn, SortField = sortField, SortDirection = sortDirection });
            return new KeptQueryParts(
                new SuggestedDataQuery(dataSet.Key, keptColumns, match, keptConditions, sortPasses ? sortField : null, sortPasses && sortDirection == "desc" ? "desc" : "asc"),
                droppedColumns, droppedConditions, sorted && !sortPasses ? sortField : null);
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
