using System.Globalization;
using System.Text;
using MongoDB.Bson;
using PropertyMaster.Application.Common;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>Writes the rows of a query as CSV, with the values the table shows.</summary>
    public static class DataQueryCsv
    {
        public static string Build(DataQueryPlan plan, IEnumerable<BsonDocument> documents, IReadOnlyDictionary<long, string> guestNames)
        {
            // Amounts are plain numbers here, so their currency gets a column of its own when it is not one already
            var columns = (plan.RowCurrency is { } currency ? plan.Columns.Append(currency) : plan.Columns).DistinctBy(f => f.Key).ToList();

            var csv = new StringBuilder();
            csv.Append(string.Join(",", columns.Select(c => Csv.Cell(c.Label)))).Append("\r\n");
            foreach (var document in documents)
            {
                var row = DataQueryRows.Row(plan, document, guestNames);
                csv.Append(string.Join(",", columns.Select(c => Cell(c, row[c.Key])))).Append("\r\n");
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
            (DataFieldType.Date, string date) => date,
            _ => Csv.Cell(value.ToString())
        };
    }
}
