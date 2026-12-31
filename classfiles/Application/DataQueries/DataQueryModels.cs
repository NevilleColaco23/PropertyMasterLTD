using System.Text.Json;
using System.Text.Json.Serialization;
using PropertyMaster.Application.Reports;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>
    /// What the Query Builder page sends: only keys and values offered by the catalog. There is nowhere to put a
    /// database field, an operator or a pipeline, and any other property in the JSON is refused.
    /// </summary>
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class DataQueryRequest
    {
        public string? DataSet { get; init; }
        /// <summary>The columns of a list. Not together with GroupBy and Totals.</summary>
        public List<string?>? Columns { get; init; }

        /// <summary>One or two fields. With Totals: one row for each group in place of the rows themselves.</summary>
        public List<DataQueryGroup?>? GroupBy { get; init; }

        /// <summary>One to five totals of each group.</summary>
        public List<DataQueryTotal?>? Totals { get; init; }

        /// <summary>all (default) or any.</summary>
        public string? Match { get; init; }

        public List<DataQueryCondition?>? Conditions { get; init; }

        /// <summary>
        /// Empty: newest records first. With groups: the field of a group, "count", or a total such as "sum_totalPrice";
        /// empty: dates in order, anything else by the first total, highest first.
        /// </summary>
        public string? SortField { get; init; }

        /// <summary>asc (default) or desc.</summary>
        public string? SortDirection { get; init; }

        /// <summary>
        /// Only the first rows or groups in this order: a whole number from 1 to 1000. Empty: all of them. Not an int, so
        /// that anything else gets our own message. When amounts decide, it counts for each currency (rooms: hotel).
        /// </summary>
        public JsonElement? Limit { get; init; }

        /// <summary>Starts at 1.</summary>
        public int Page { get; init; } = 1;

        public int PageSize { get; init; } = 25;

        /// <summary>Narrows the user's own properties, never widens them. Empty: all of them.</summary>
        public List<int>? PropertyIds { get; init; }

        /// <summary>The hotel's date as the browser sees it (yyyy-MM-dd), for "today" and similar comparisons.</summary>
        public string? LocalDate { get; init; }
    }

    /// <summary>
    /// One condition. Values holds what the comparison needs: nothing (is empty, today, is yes), one value, two for
    /// "between", a number of days, or the choice keys of a list. Dates are yyyy-MM-dd.
    /// </summary>
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class DataQueryCondition
    {
        public string? Field { get; init; }
        public string? Comparison { get; init; }
        public List<JsonElement>? Values { get; init; }
    }

    /// <summary>A field to put rows together by.</summary>
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class DataQueryGroup
    {
        public string? Field { get; init; }

        /// <summary>day, week (from Monday) or month: needed for a date, and only for a date.</summary>
        public string? By { get; init; }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class DataQueryTotal
    {
        /// <summary>count, sum, average, minimum or maximum.</summary>
        public string? Kind { get; init; }

        /// <summary>A number or money field; empty for a count.</summary>
        public string? Field { get; init; }
    }

    /// <param name="HasMore">Only with groups: there are more than the `Total` groups in this answer, which are the first in the chosen order.</param>
    /// <param name="Matching">Only with a limit: how many there are without it.</param>
    /// <param name="LimitedPer">The field the limit counts for each value of, when the result has more than one of them. Null: it counts for all together.</param>
    public sealed record DataQueryResult(
        IReadOnlyList<ReportColumn> Columns, IReadOnlyList<Dictionary<string, object?>> Rows, long Total, int Page, int PageSize, bool HasMore = false,
        long? Matching = null, string? LimitedPer = null)
    {
        /// <summary>The UTC days that were read, for data that needs a period. Null for other data.</summary>
        public DataQueryDays? Days { get; init; }

        /// <summary>The condition the server added because the question had no period. Null when it added none.</summary>
        public DataDefaultConditionDto? AddedCondition { get; init; }
    }

    /// <summary>The first and the last day, as yyyy-MM-dd.</summary>
    public sealed record DataQueryDays(string From, string To);

    // ----- The catalog as the client sees it: no collection, field or stored id -----

    public sealed record DataCatalogDto(
        IReadOnlyList<DataSetDto> DataSets, IReadOnlyDictionary<string, IReadOnlyList<DataComparisonDto>> Comparisons,
        IReadOnlyList<DataChoiceDto> Totals, IReadOnlyList<DataChoiceDto> Periods, DataQueryLimitsDto Limits);

    /// <param name="CurrencyField">Rows hold their currency under this key whenever a money column was asked for, also when it is not a column itself. Null: the data has no currency.</param>
    /// <param name="SplitField">The field that totals of money are always kept apart by. The API adds it by itself.</param>
    /// <param name="SplitNote">What to tell the user about that; null when it needs no explanation.</param>
    /// <param name="WithoutCancelled">The condition that leaves out cancelled or removed rows; null when there are none.</param>
    /// <param name="Defaults">What the page starts with, only with fields this user may see.</param>
    /// <param name="Examples">Sentences to offer for the plain English box.</param>
    /// <param name="LeftOutRows">What WithoutCancelled leaves out: "Cancelled bookings", "Removed room blocks".</param>
    /// <param name="About">A short description, for the AI.</param>
    /// <param name="ScopeNote">What to tell the user when the selected hotels do not narrow the data. Null: they do.</param>
    /// <param name="PeriodField">The date that always has a condition: the server adds one when there is none. Null: not needed.</param>
    public sealed record DataSetDto(string Key, string Label, IReadOnlyList<DataFieldDto> Fields, string? CurrencyField, string? SplitField, string? SplitNote,
        DataDefaultConditionDto? WithoutCancelled, DataSetDefaultsDto Defaults, IReadOnlyList<string> Examples,
        string? LeftOutRows = null, string? About = null, string? ScopeNote = null, string? PeriodField = null);

    public sealed record DataSetDefaultsDto(
        IReadOnlyList<string> Columns, IReadOnlyList<DataDefaultConditionDto> Conditions, string? SortField, string SortDirection);

    public sealed record DataDefaultConditionDto(string Field, string Comparison, IReadOnlyList<string> Values);

    /// <param name="IsProperty">The choices are the user's hotels, with the property id as key.</param>
    /// <param name="GroupNote">What to tell the user about groups by this field: a row counts in more than one of them. Null when each row is in one group.</param>
    /// <param name="GroupLabel">How the field is called in a group, where that is not its label.</param>
    /// <param name="CanShow">It can be a column. False: it is only for conditions.</param>
    public sealed record DataFieldDto(
        string Key, string Label, string Type, bool CanFilter, bool CanSort, bool CanGroup, bool CanTotal, bool IsProperty, IReadOnlyList<DataChoiceDto> Choices,
        string? GroupNote = null, string? GroupLabel = null, bool CanShow = true);

    public sealed record DataChoiceDto(string Key, string Label);

    /// <param name="Values">none, one, two, days or list: what the comparison needs in a condition's values.</param>
    /// <param name="Sentence">How it reads in a sentence after the field's label; {0} and {1} are the values.</param>
    /// <param name="Excludes">The chosen values are left out, not asked for ("is none of").</param>
    /// <param name="Finds">What the rows are that it finds: "free rooms". Null where that has no name.</param>
    public sealed record DataComparisonDto(string Key, string Label, string Values, string Sentence, bool Excludes, string? Finds = null);

    public sealed record DataQueryLimitsDto(int MaxColumns, int MaxConditions, int MaxListValues, int MaxTextLength, int MaxPageSize,
        int MaxGroupFields, int MaxTotals, int MaxGroups, int MaxLimit);
}
