using System.Text.Json.Serialization;
using PropertyMaster.Application.Assistant;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>A sentence to turn into a query.</summary>
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class SuggestDataQueryRequest
    {
        public const int MaxTextLength = 500;

        public string? Text { get; init; }

        /// <summary>The hotel's date as the browser sees it (yyyy-MM-dd).</summary>
        public string? LocalDate { get; init; }
    }

    /// <summary>The run request without its page and property ids: which hotels are read is never up to a sentence.</summary>
    /// <param name="GroupBy">Null for a list. With groups, Columns is empty.</param>
    /// <param name="Limit">Only the first rows or groups. Null: all of them.</param>
    public sealed record SuggestedDataQuery(
        string DataSet, IReadOnlyList<string> Columns, string Match, IReadOnlyList<SuggestedCondition> Conditions,
        string? SortField, string SortDirection, string? LocalDate = null,
        IReadOnlyList<SuggestedGroup>? GroupBy = null, IReadOnlyList<SuggestedTotal>? Totals = null, int? Limit = null);

    /// <param name="By">day, week or month for a date, otherwise null.</param>
    public sealed record SuggestedGroup(string Field, string? By = null);

    /// <param name="Field">Null for a count.</param>
    public sealed record SuggestedTotal(string Kind, string? Field = null);

    public sealed record SuggestedCondition(string Field, string Comparison, IReadOnlyList<string> Values);

    /// <param name="NotUnderstood">Notes about parts of the sentence that are not in the query. Not empty: do not run it without asking.</param>
    public sealed record DataQuerySuggestion(SuggestedDataQuery Query, IReadOnlyList<string> NotUnderstood, int RemainingToday);

    public enum DataQuerySuggestOutcome
    {
        Suggested,
        /// <summary>No text, or too much: HTTP 400.</summary>
        Invalid,
        /// <summary>The assistant is not available for the caller, or they may read no data set: HTTP 403.</summary>
        Forbidden,
        /// <summary>Today's messages are used up: HTTP 429.</summary>
        LimitReached,
        /// <summary>The AI answered, but nothing usable (cut off, unreadable, or no data set): HTTP 422. The message was counted.</summary>
        Unusable,
        /// <summary>The AI provider is busy or cannot be reached: HTTP 503. The message was not counted.</summary>
        ProviderUnavailable
    }

    public sealed record DataQuerySuggestResult(
        DataQuerySuggestOutcome Outcome, DataQuerySuggestion? Suggestion = null, string? Message = null, string? Reason = null, int? RemainingToday = null);

    // ----- The AI call (implemented with Semantic Kernel in Infrastructure) -----

    /// <summary>All the AI gets: the sentence, the day, and the catalog of this user. No rows and no results.</summary>
    public sealed record QuerySuggesterRequest(string Text, DateTime Today, DataCatalogDto Catalog);

    /// <param name="Json">What the model wrote. Untrusted: <see cref="QuerySuggestionReader"/> checks it.</param>
    /// <param name="CutOff">The output limit was reached, so the answer is not complete.</param>
    public sealed record QuerySuggesterAnswer(string Json, bool CutOff = false, int? OutputTokens = null);

    /// <summary>Asks the AI to turn a sentence into catalog choices. It has no tools and cannot read or run anything.</summary>
    public interface IQuerySuggester
    {
        /// <exception cref="AssistantProviderException">The provider is busy, unreachable or took too long.</exception>
        Task<QuerySuggesterAnswer> SuggestAsync(QuerySuggesterRequest request, CancellationToken ct = default);
    }
}
