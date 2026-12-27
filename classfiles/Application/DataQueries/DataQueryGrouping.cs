using MongoDB.Bson;

namespace PropertyMaster.Application.DataQueries
{
    public enum DataTotalKind { Count, Sum, Average, Minimum, Maximum }

    public enum DataPeriod { Day, Week, Month }

    /// <summary>One total of a checked query. Its key is the name of its column.</summary>
    /// <param name="Field">Null for a count.</param>
    public sealed record PlannedTotal(DataTotalKind Kind, DataField? Field)
    {
        public string Key => Field == null ? DataGrouping.Key(Kind) : $"{DataGrouping.Key(Kind)}_{Field.Key}";

        /// <summary>The total as a column: money stays money, everything else is a number.</summary>
        public DataField Column => new(Key,
            Field == null ? DataGrouping.Label(Kind) : $"{DataGrouping.Label(Kind)} of {DataGrouping.InSentence(Field.Label)}",
            Field?.Type == DataFieldType.Currency ? DataFieldType.Currency : DataFieldType.Number, BsonNull.Value);
    }

    /// <summary>The "Group and total" part of a checked query.</summary>
    /// <param name="By">The chosen fields; a date has its period.</param>
    /// <param name="Split">What money totals are kept apart by. Null when no total is money.</param>
    public sealed record DataGrouping(IReadOnlyList<DataField> By, DataField? Split, IReadOnlyList<PlannedTotal> Totals)
    {
        public const int MaxFields = 2;
        public const int MaxTotals = 5;

        /// <summary>The most groups that are read, on the page and in a file. A group with two currencies counts twice.</summary>
        public const int MaxGroups = 1000;

        /// <summary>The fields that make a group, always with the one that keeps money apart.</summary>
        public IReadOnlyList<DataField> Keys { get; } = (Split == null ? By : By.Append(Split).DistinctBy(f => f.Key)).ToList();

        public IReadOnlyList<DataField> Columns => Keys.Concat(Totals.Select(t => t.Column)).ToList();

        /// <summary>The order when none was chosen: dates as they come, anything else by the first total, highest first.</summary>
        public (DataField Column, bool Descending) DefaultSort =>
            By[0].Type == DataFieldType.Date ? (By[0], false) : (Totals[0].Column, true);

        public static string Key(DataTotalKind kind) => kind.ToString().ToLowerInvariant();
        public static string Key(DataPeriod period) => period.ToString().ToLowerInvariant();
        public static string Label(DataTotalKind kind) => kind.ToString();
        public static string InSentence(string label) => char.ToLowerInvariant(label[0]) + label[1..];

        public static DataTotalKind? FindKind(string? key) => Enum.GetValues<DataTotalKind>().Where(k => Key(k) == key).Cast<DataTotalKind?>().FirstOrDefault();
        public static DataPeriod? FindPeriod(string? key) => Enum.GetValues<DataPeriod>().Where(p => Key(p) == key).Cast<DataPeriod?>().FirstOrDefault();

        /// <summary>A date field in a period. Its value is the first day of the period.</summary>
        public static DataField In(DataField date, DataPeriod period) => date with
        {
            Period = period,
            Label = period switch { DataPeriod.Month => $"{date.Label} (month)", DataPeriod.Week => $"{date.Label} (week from)", _ => date.Label }
        };
    }
}
