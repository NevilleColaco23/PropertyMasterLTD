using System.Globalization;
using System.Text;
using MongoDB.Bson;
using PropertyMaster.Application.Common;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>Writes the rows of a query as CSV, with the values the table shows.</summary>
    public static class DataQueryCsv
    {
        /// <summary>The name of the group of rows without a value.</summary>
        private const string Blank = "(blank)";

        public static string Build(DataQueryPlan plan, IEnumerable<BsonDocument> documents, IReadOnlyDictionary<long, string> guestNames)
        {
            // Amounts are plain numbers here, so their currency gets a column of its own when it is not one already
            var columns = (plan.RowCurrency is { } currency ? plan.Columns.Append(currency) : plan.Columns).DistinctBy(f => f.Key).ToList();

            var csv = new StringBuilder();
            csv.Append(string.Join(",", columns.Select(c => Csv.Cell(c.Label)))).Append("\r\n");
            foreach (var document in documents)
            {
                var row = DataQueryRows.Row(plan, document, guestNames);
                csv.Append(string.Join(",", columns.Select(c => plan.Grouping != null && row[c.Key] == null && plan.Grouping.Keys.Any(k => k.Key == c.Key) ? Blank : Cell(c, row[c.Key])))).Append("\r\n");
            }
            return csv.ToString();
        }

        /// <summary>Numbers and dates as they are; everything else can hold typed text and is protected.</summary>
        private static string Cell(DataField field, object? value) => (field.Type, value) switch
        {
            (_, null) => "",
            // + 0.0 turns "-0" into "0"
            (DataFieldType.Currency, double amount) => (amount + 0.0).ToString("0.00", CultureInfo.InvariantCulture),
            (DataFieldType.Number, double number) => (number + 0.0).ToString("0.##########", CultureInfo.InvariantCulture),
            // A month as in the Revenue report: 2026-01
            (DataFieldType.Date, string date) => field.Period == DataPeriod.Month ? date[..7] : date,
            // "+49 30 1234" and "+49301234": a phone number keeps every digit and its plus, and is never a sum or a rounded number
            _ when field.Private == PrivateData.Contact => Csv.TextCell(value.ToString()),
            _ => Csv.Cell(value.ToString())
        };
    }
}
