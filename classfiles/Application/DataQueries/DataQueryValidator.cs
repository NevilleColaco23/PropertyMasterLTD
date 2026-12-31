using System.Globalization;
using System.Text.Json;
using MongoDB.Bson;
using PropertyMaster.Application.Common.Exceptions;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>A condition whose field and comparison are in the catalog and whose values have been read.</summary>
    public sealed record PlannedCondition(DataField Field, string Comparison, IReadOnlyList<BsonValue> Values)
    {
        /// <summary>For the availability: the rooms it is true for. Null until <see cref="DataQueryAvailability"/> has read them.</summary>
        public IReadOnlyList<BsonValue>? RoomIds { get; init; }
    }

    /// <summary>Whole UTC days. From and Before are the same when no day is left.</summary>
    /// <param name="Before">The day after the last one.</param>
    /// <param name="Added">The condition the server added, because there was none.</param>
    public sealed record PlannedPeriod(DateTime From, DateTime Before, DataDefaultConditionDto? Added);

    /// <summary>A checked request: made only of catalog entries and typed values.</summary>
    public sealed record DataQueryPlan(
        DataSetDefinition DataSet, IReadOnlyList<DataField> Columns, bool MatchAny, IReadOnlyList<PlannedCondition> Conditions,
        DataField? Sort, bool Descending, int Page, int PageSize, DateTime Today)
    {
        /// <summary>Set in the "Group and total" mode. The columns are then the groups and totals, and Sort is one of them.</summary>
        public DataGrouping? Grouping { get; init; }

        /// <summary>The days that are read, for data with a <see cref="PeriodRule"/>. The conditions on that field are in here and not in Conditions.</summary>
        public PlannedPeriod? Period { get; init; }

        /// <summary>Only the first rows or groups. Null: all of them.</summary>
        public int? Limit { get; init; }

        /// <summary>
        /// The field the limit counts for each value of, because amounts of different currencies are never ranked against
        /// each other: when the order is by an amount, or when money totals put a group in one row for each currency.
        /// Null: the limit counts for all together.
        /// </summary>
        public DataField? LimitSplit { get; init; }

        /// <summary>
        /// The currency of the rows, when a money column was asked for. Read along with the columns and put in every
        /// row, but not a column: it does not count for the limit and is not in the result's columns.
        /// </summary>
        public DataField? RowCurrency => Columns.Any(c => c.Type == DataFieldType.Currency)
            ? DataSet.Fields.FirstOrDefault(f => f.Key == DataSet.CurrencyField) : null;
    }

    /// <summary>
    /// Checks a request against the data set as the user may use it. Messages name the condition by its number and the
    /// field's label, and never repeat what was typed (it can be a guest's name).
    /// </summary>
    public static class DataQueryValidator
    {
        public const int MaxColumns = 20;
        public const int MaxConditions = 10;
        public const int MaxListValues = 50;
        public const int MaxTextLength = 200;
        public const int MaxPageSize = 100;
        public const int MaxPage = 1_000_000;
        public const int MaxDays = 3660;
        public const int MaxLimit = 1000;

        /// <param name="dataSet">From <see cref="DataQueryCatalog.ForUser"/>: a field the user may not see is not in it, so it is unknown here.</param>
        /// <param name="utcNow">Used for "today" only when the browser sent no date.</param>
        public static DataQueryPlan Validate(DataQueryRequest request, DataSetDefinition dataSet, DateTime utcNow)
        {
            var grouping = Grouping(request, dataSet);
            var columns = grouping?.Columns ?? Columns(request.Columns, dataSet);

            var matchAny = request.Match switch
            {
                null or "" or "all" => false,
                "any" => true,
                _ => throw Refuse("match", "Match must be \"all\" or \"any\".")
            };

            var sent = request.Conditions ?? new List<DataQueryCondition?>();
            // The period the server adds does not take the place of another condition
            var most = MaxConditions + (dataSet.Period is { } rule && sent.Any(c => c?.Field == rule.Field) ? 1 : 0);
            if (sent.Count > most) throw Refuse("conditions", $"Use at most {MaxConditions} conditions.");
            var conditions = sent.Select((c, i) => Condition(c, i + 1, dataSet)).ToList();
            var availability = conditions.FindAll(c => c.Field.Type == DataFieldType.Availability);
            if (availability.Count > 1)
            {
                var second = conditions.FindLastIndex(c => c.Field.Type == DataFieldType.Availability) + 1;
                throw Refuse($"conditions[{second}]", $"Condition {second} ({availability[0].Field.Label}): use this field only once.");
            }
            var today = Today(request.LocalDate, utcNow);
            PlannedPeriod? period = null;
            if (dataSet.Period != null)
            {
                // Its days are UTC days. Shortly after midnight in Germany the browser is a day ahead of the data
                today = Today(null, utcNow);
                period = Period(dataSet.Period, conditions, today);
                conditions = conditions.Where(c => c.Field.Key != dataSet.Period.Field).ToList();
            }

            DataField? sort = null;
            if (!string.IsNullOrEmpty(request.SortField))
            {
                sort = (grouping == null ? Field(dataSet, request.SortField) : columns.FirstOrDefault(c => c.Key == request.SortField)) ?? throw Refuse("sort", "The sort field is not available.");
                if (!sort.CanSort) throw Refuse("sort", $"{sort.Label} cannot be sorted.");
            }

            var descending = request.SortDirection switch
            {
                null or "" or "asc" => false,
                "desc" => true,
                _ => throw Refuse("sort", "Sort direction must be \"asc\" or \"desc\".")
            };

            if (request.Page is < 1 or > MaxPage) throw Refuse("page", $"Page must be between 1 and {MaxPage}.");
            if (request.PageSize is < 1 or > MaxPageSize) throw Refuse("pageSize", $"Page size must be between 1 and {MaxPageSize}.");

            var limit = Limit(request.Limit);
            return new DataQueryPlan(dataSet, columns, matchAny, conditions, sort, descending, request.Page, request.PageSize, today)
                { Grouping = grouping, Period = period, Limit = limit, LimitSplit = limit == null ? null : LimitSplit(dataSet, grouping, sort) };
        }

        /// <summary>
        /// The days all conditions on the period's field allow together. They always apply, also with "match any": the
        /// rest of the conditions can never widen them. Too many days, or no first day, is refused.
        /// </summary>
        private static PlannedPeriod Period(PeriodRule rule, IReadOnlyList<PlannedCondition> conditions, DateTime today)
        {
            var own = conditions.Select((c, i) => (Condition: c, At: $"conditions[{i + 1}]", Name: $"Condition {i + 1} ({c.Field.Label})")).Where(c => c.Condition.Field.Key == rule.Field).ToList();
            var tomorrow = today.AddDays(1);
            if (own.Count == 0)
                return new(tomorrow.AddDays(-rule.DefaultDays), tomorrow, new DataDefaultConditionDto(rule.Field, "lastDays", new[] { rule.DefaultDays.ToString(CultureInfo.InvariantCulture) }));

            DateTime? from = null, before = null;
            foreach (var (condition, at, name) in own)
            {
                if (condition.Comparison == "isEmpty") throw Refuse(at, $"{name}: choose a period. Every record has a time.");
                var (first, end) = DataQueryPipeline.DaysOf(condition, today);
                if (first != null && (from == null || first > from)) from = first;
                if (end != null && (before == null || end < before)) before = end;
            }
            if (from is not { } start) throw Refuse(own[0].At, $"{own[0].Name}: also choose the first day. At most {rule.MaxDays} days can be read at a time.");

            // Without a last day, up to today. A first day after that is no error: no day is left
            var stop = before ?? tomorrow;
            if (stop < start) stop = start;
            if ((stop - start).TotalDays > rule.MaxDays) throw Refuse(own[0].At, $"{own[0].Name}: choose a period of at most {rule.MaxDays} days.");
            return new(start, stop, null);
        }

        private static int? Limit(JsonElement? sent)
        {
            if (sent is not { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } value) return null;
            return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var limit) && limit is >= 1 and <= MaxLimit
                ? limit : throw Refuse("limit", $"Show only the first: enter a whole number from 1 to {MaxLimit}.");
        }

        private static DataField? LimitSplit(DataSetDefinition dataSet, DataGrouping? grouping, DataField? sort)
        {
            if (grouping != null)
                return grouping.Split is { } split && ((sort ?? grouping.DefaultSort.Column).Type == DataFieldType.Currency || grouping.By.All(f => f.Key != split.Key)) ? split : null;
            if (sort?.Type != DataFieldType.Currency) return null;
            return Field(dataSet, dataSet.SplitField) ?? throw Refuse("limit", "The first rows by an amount are not available here.");
        }

        /// <summary>The browser's date, or the UTC day when it sent none.</summary>
        public static DateTime Today(string? localDate, DateTime utcNow)
        {
            if (string.IsNullOrEmpty(localDate)) return DateTime.SpecifyKind(utcNow.Date, DateTimeKind.Utc);
            return TryDay(localDate, out var day) ? day : throw Refuse("localDate", "The local date must look like 2026-01-31.");
        }

        /// <summary>The groups and totals, or null for a list.</summary>
        private static DataGrouping? Grouping(DataQueryRequest request, DataSetDefinition dataSet)
        {
            var groups = request.GroupBy ?? new List<DataQueryGroup?>();
            var totals = request.Totals ?? new List<DataQueryTotal?>();
            if (groups.Count == 0 && totals.Count == 0) return null;
            if (groups.Count is 0 or > DataGrouping.MaxFields) throw Refuse("groupBy", $"Group by 1 to {DataGrouping.MaxFields} fields.");
            if (totals.Count is 0 or > DataGrouping.MaxTotals) throw Refuse("totals", $"Choose 1 to {DataGrouping.MaxTotals} totals.");
            if (request.Columns is { Count: > 0 }) throw Refuse("columns", "Columns cannot be chosen together with groups.");

            var by = groups.Select(g => Group(g, dataSet)).ToList();
            if (by.DistinctBy(f => f.Key).Count() < by.Count) throw Refuse("groupBy", "Group by two different fields.");
            var planned = totals.Select(t => Total(t, dataSet)).ToList();
            if (planned.DistinctBy(t => t.Key).Count() < planned.Count) throw Refuse("totals", "The same total is chosen twice.");

            // Never left to the client, and never added up when the field is missing
            var split = planned.Any(t => t.Field?.Type == DataFieldType.Currency)
                ? Field(dataSet, dataSet.SplitField) ?? throw Refuse("totals", "Totals of money are not available here.") : null;
            return new DataGrouping(by, split, planned);
        }

        private static DataField Group(DataQueryGroup? sent, DataSetDefinition dataSet)
        {
            var field = Field(dataSet, sent?.Field) ?? throw Refuse("groupBy", "A field to group by is not available.");
            if (!field.CanGroup) throw Refuse("groupBy", $"{field.Label} cannot be used to group by.");
            if (field.Type != DataFieldType.Date)
                // A group has one hotel, so it can be sorted by it also where a row has a list of them
                return string.IsNullOrEmpty(sent!.By) ? field with { CanSort = true, Label = field.GroupLabel ?? field.Label } : throw Refuse("groupBy", $"{field.Label} is not a date, so it has no day, week or month.");
            return DataGrouping.In(field, DataGrouping.FindPeriod(sent!.By) ?? throw Refuse("groupBy", $"{field.Label}: choose day, week or month."));
        }

        private static PlannedTotal Total(DataQueryTotal? sent, DataSetDefinition dataSet)
        {
            var kind = DataGrouping.FindKind(sent?.Kind) ?? throw Refuse("totals", "One of the totals is not available.");
            if (kind == DataTotalKind.Count)
                return string.IsNullOrEmpty(sent!.Field) ? new PlannedTotal(kind, null) : throw Refuse("totals", "A count has no field.");
            var field = Field(dataSet, sent!.Field) ?? throw Refuse("totals", "The field of a total is not available.");
            return field.CanTotal ? new PlannedTotal(kind, field) : throw Refuse("totals", $"{field.Label} cannot be added up.");
        }

        private static List<DataField> Columns(List<string?>? sent, DataSetDefinition dataSet)
        {
            if (sent == null || sent.Count == 0) throw Refuse("columns", "Choose at least one column.");
            if (sent.Count > MaxColumns) throw Refuse("columns", $"Choose at most {MaxColumns} columns.");
            return sent.Distinct()
                .Select(key => Field(dataSet, key) is { CanShow: true } field ? field : throw Refuse("columns", "One of the columns is not available."))
                .ToList();
        }

        private static PlannedCondition Condition(DataQueryCondition? sent, int number, DataSetDefinition dataSet)
        {
            var at = $"conditions[{number}]";
            var field = Field(dataSet, sent?.Field) ?? throw Refuse(at, $"Condition {number}: the field is not available.");
            var name = $"Condition {number} ({field.Label})";
            if (!field.CanFilter) throw Refuse(at, $"{name}: this field cannot be used in a condition.");

            var comparison = DataQueryCatalog.Comparisons[field.Type].FirstOrDefault(c => c.Key == sent!.Comparison)
                ?? throw Refuse(at, $"{name}: this comparison does not fit the field.");

            var values = sent!.Values ?? new List<JsonElement>();
            var expected = comparison.Input switch { ComparisonInput.None => 0, ComparisonInput.Two => 2, _ => 1 };
            if (comparison.Input == ComparisonInput.List)
            {
                if (values.Count == 0) throw Refuse(at, $"{name}: choose at least one value.");
                if (values.Count > MaxListValues) throw Refuse(at, $"{name}: choose at most {MaxListValues} values.");
            }
            else if (values.Count != expected)
            {
                throw Refuse(at, expected == 0 ? $"{name}: \"{comparison.Label}\" takes no value."
                    : expected == 1 ? $"{name}: enter one value." : $"{name}: enter two values.");
            }

            var read = values.Select(v => comparison.Input == ComparisonInput.Days ? WholeNumber(v, field, at, name) : Value(v, field, at, name)).ToList();
            if (comparison.Input == ComparisonInput.Two && read[0].CompareTo(read[1]) > 0)
                throw Refuse(at, $"{name}: the first value must not be after the second.");

            if (field.Type == DataFieldType.Availability && comparison.Input == ComparisonInput.Two)
            {
                var nights = (read[1].ToUniversalTime() - read[0].ToUniversalTime()).TotalDays;
                if (nights < 1) throw Refuse(at, $"{name}: the last day must be after the first. It is the day of check-out.");
                if (nights > DataQueryAvailability.MaxNights) throw Refuse(at, $"{name}: choose at most {DataQueryAvailability.MaxNights} nights.");
            }

            return new PlannedCondition(field, comparison.Key, read);
        }

        private static BsonValue Value(JsonElement sent, DataField field, string at, string name)
        {
            switch (field.Type)
            {
                case DataFieldType.Text:
                    var text = String(sent)?.Trim();
                    if (string.IsNullOrEmpty(text)) throw Refuse(at, $"{name}: enter some text.");
                    if (text.Length > MaxTextLength) throw Refuse(at, $"{name}: use at most {MaxTextLength} characters.");
                    if (text.Contains('\0')) throw Refuse(at, $"{name}: the text could not be read.");
                    return text;

                case DataFieldType.Number or DataFieldType.Currency:
                    return TryNumber(sent, out var number) ? number : throw Refuse(at, $"{name}: enter a number.");

                case DataFieldType.Date or DataFieldType.Availability:
                    return TryDay(String(sent), out var day) ? day : throw Refuse(at, $"{name}: enter a date like 2026-01-31.");

                case DataFieldType.Choice:
                    var key = String(sent);
                    return field.Choices.FirstOrDefault(c => c.Key == key)?.Value
                        ?? throw Refuse(at, $"{name}: one of the values is not in the list.");

                default:
                    throw Refuse(at, $"{name}: the value could not be read.");
            }
        }

        /// <summary>A number of days, or of nights for the availability.</summary>
        private static BsonValue WholeNumber(JsonElement sent, DataField field, string at, string name)
        {
            var (most, unit) = field.Type == DataFieldType.Availability ? (DataQueryAvailability.MaxNights, "nights") : (MaxDays, "days");
            return TryNumber(sent, out var n) && n >= 1 && n <= most && n == Math.Floor(n)
                ? (int)n : throw Refuse(at, $"{name}: enter a whole number of {unit} from 1 to {most}.");
        }

        private static string? String(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private static bool TryNumber(JsonElement value, out double number)
        {
            number = 0;
            var read = value.ValueKind == JsonValueKind.Number
                ? value.TryGetDouble(out number)
                : double.TryParse(String(value), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number);
            return read && double.IsFinite(number);
        }

        /// <summary>A whole day as UTC midnight, the way stay dates are stored.</summary>
        private static bool TryDay(string? value, out DateTime day) =>
            DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out day)
            && day.Year is >= 1900 and <= 2200;

        private static DataField? Field(DataSetDefinition dataSet, string? key) => dataSet.Fields.FirstOrDefault(f => f.Key == key);

        private static InputValidationException Refuse(string at, string message) => new((at, message));
    }
}
