using System.Globalization;
using MongoDB.Bson;
using PropertyMaster.Application.Reports;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>Turns the documents of a page into table rows, with labels in place of stored values.</summary>
    public static class DataQueryRows
    {
        public static List<ReportColumn> Columns(DataQueryPlan plan) =>
            plan.Columns.Select(f => new ReportColumn(f.Key, f.Label, f.Type switch
            {
                DataFieldType.Number => "number",
                DataFieldType.Currency => "currency",
                DataFieldType.Date => f.Period == DataPeriod.Month ? "month" : HasTime(f) ? "datetime" : "date",
                _ => "text"
            })).ToList();

        /// <summary>The chosen columns, and the currency when there is money in the row.</summary>
        public static Dictionary<string, object?> Row(DataQueryPlan plan, BsonDocument document, IReadOnlyDictionary<long, string> guestNames) =>
            (plan.RowCurrency is { } currency ? plan.Columns.Append(currency) : plan.Columns).DistinctBy(f => f.Key).ToDictionary(f => f.Key, f => Cell(f, document.GetValue(f.Key, BsonNull.Value), guestNames));

        /// <summary>A group is a day, a week or a month, so it has no time.</summary>
        private static bool HasTime(DataField field) => field.HasTime && field.Period == null;

        private static object? Cell(DataField field, BsonValue value, IReadOnlyDictionary<long, string> guestNames)
        {
            if (value.IsBsonNull) return null;
            if (field.IsGuestName) return guestNames.GetValueOrDefault(value.ToInt64());

            // A person's hotels, by name. In groups it is one of them
            if (value.IsBsonArray)
                return string.Join(", ", field.Choices.Where(c => value.AsBsonArray.Any(v => v == c.Value)).Select(c => c.Label));

            return field.Type switch
            {
                DataFieldType.Number => value.ToDouble(),
                DataFieldType.Currency => Math.Round(value.ToDouble(), 2),
                DataFieldType.Date => value.ToUniversalTime().ToString(HasTime(field) ? "yyyy-MM-dd HH:mm" : "yyyy-MM-dd", CultureInfo.InvariantCulture),
                DataFieldType.Boolean => value.AsBoolean ? "Yes" : "No",
                // A status that is not in the list shows as stored
                DataFieldType.Choice => field.Choices.FirstOrDefault(c => c.Value == value)?.Label ?? value.ToString(),
                _ => value.ToString()
            };
        }
    }
}
