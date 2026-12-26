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
        public List<string?>? Columns { get; init; }

        /// <summary>all (default) or any.</summary>
        public string? Match { get; init; }

        public List<DataQueryCondition?>? Conditions { get; init; }

        /// <summary>Empty: newest records first.</summary>
        public string? SortField { get; init; }

        /// <summary>asc (default) or desc.</summary>
        public string? SortDirection { get; init; }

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

    public sealed record DataQueryResult(
        IReadOnlyList<ReportColumn> Columns, IReadOnlyList<Dictionary<string, object?>> Rows, long Total, int Page, int PageSize);

    // ----- The catalog as the client sees it: no collection, field or stored id -----

    public sealed record DataCatalogDto(
        IReadOnlyList<DataSetDto> DataSets, IReadOnlyDictionary<string, IReadOnlyList<DataComparisonDto>> Comparisons, DataQueryLimitsDto Limits);

    /// <param name="CurrencyField">Rows hold their currency under this key whenever a money column was asked for, also when it is not a column itself. Null: the data has no currency.</param>
    /// <param name="Defaults">What the page starts with, only with fields this user may see.</param>
    /// <param name="Examples">Sentences to offer for the plain English box.</param>
    public sealed record DataSetDto(string Key, string Label, IReadOnlyList<DataFieldDto> Fields, string? CurrencyField, DataSetDefaultsDto Defaults,
        IReadOnlyList<string> Examples);

    public sealed record DataSetDefaultsDto(
        IReadOnlyList<string> Columns, IReadOnlyList<DataDefaultConditionDto> Conditions, string? SortField, string SortDirection);

    public sealed record DataDefaultConditionDto(string Field, string Comparison, IReadOnlyList<string> Values);

    /// <param name="IsProperty">The choices are the user's hotels, with the property id as key.</param>
    public sealed record DataFieldDto(
        string Key, string Label, string Type, bool CanFilter, bool CanSort, bool IsProperty, IReadOnlyList<DataChoiceDto> Choices);

    public sealed record DataChoiceDto(string Key, string Label);

    /// <param name="Values">none, one, two, days or list: what the comparison needs in a condition's values.</param>
    /// <param name="Sentence">How it reads in a sentence after the field's label; {0} and {1} are the values.</param>
    /// <param name="Excludes">The chosen values are left out, not asked for ("is none of").</param>
    public sealed record DataComparisonDto(string Key, string Label, string Values, string Sentence, bool Excludes);

    public sealed record DataQueryLimitsDto(int MaxColumns, int MaxConditions, int MaxListValues, int MaxTextLength, int MaxPageSize);
}
