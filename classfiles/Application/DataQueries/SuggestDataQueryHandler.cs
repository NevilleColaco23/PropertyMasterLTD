using System.Diagnostics;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using PropertyMaster.Application.Assistant;

namespace PropertyMaster.Application.DataQueries
{
    /// <param name="Caller">Whose assistant messages are counted.</param>
    /// <param name="ViewablePages">From <see cref="IDataQueryAccess"/>.</param>
    /// <param name="PermittedPropertyIds">Every property the user may read, from the server: the choices of the Property field.</param>
    public sealed record SuggestDataQuery(
        SuggestDataQueryRequest Request, AssistantCaller Caller, IReadOnlyCollection<string> ViewablePages,
        IReadOnlyList<int> PermittedPropertyIds) : IRequest<DataQuerySuggestResult>;

    /// <summary>
    /// Turns a sentence into the choices of the Query Builder page. It never runs the query. One sentence counts as one
    /// assistant message. The sentence and the values are not logged: they can hold names.
    /// </summary>
    public class SuggestDataQueryHandler : IRequestHandler<SuggestDataQuery, DataQuerySuggestResult>
    {
        public static readonly string InvalidText = $"Please type what you want to see (up to {SuggestDataQueryRequest.MaxTextLength} characters).";
        public const string NoDataSets = "You do not have access to any data the Query Builder can show.";

        private readonly IMongoDatabase _database;
        private readonly IQuerySuggester _suggester;
        private readonly AssistantMessageCounter _counter;
        private readonly TimeProvider _clock;
        private readonly ILogger<SuggestDataQueryHandler> _log;

        public SuggestDataQueryHandler(IMongoDatabase database, IQuerySuggester suggester, IAssistantAccessPolicy policy,
            IAssistantUsageStore usage, TimeProvider clock, ILogger<SuggestDataQueryHandler> log)
        {
            _database = database;
            _suggester = suggester;
            _counter = new AssistantMessageCounter(policy, usage, clock);
            _clock = clock;
            _log = log;
        }

        public async Task<DataQuerySuggestResult> Handle(SuggestDataQuery query, CancellationToken ct)
        {
            var started = Stopwatch.GetTimestamp();
            var result = await Suggest(query, ct);
            _log.LogInformation("Query suggestion: {Outcome} in {Milliseconds} ms, {Conditions} conditions",
                result.Outcome, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, result.Suggestion?.Query.Conditions.Count ?? 0);
            return result;
        }

        private async Task<DataQuerySuggestResult> Suggest(SuggestDataQuery query, CancellationToken ct)
        {
            var text = query.Request.Text?.Trim() ?? "";
            if (text.Length is 0 or > SuggestDataQueryRequest.MaxTextLength) return new(DataQuerySuggestOutcome.Invalid, Message: InvalidText, Reason: "invalid");
            var today = DataQueryValidator.Today(query.Request.LocalDate, _clock.GetUtcNow().UtcDateTime);

            var allowed = DataQueryCatalog.DataSets.Where(s => query.ViewablePages.Contains(s.Page)).ToList();
            if (allowed.Count == 0) return new(DataQuerySuggestOutcome.Forbidden, Message: NoDataSets);

            var hotels = await DataQueryHandlers.HotelNames(_database, query.PermittedPropertyIds, ct);
            var lists = await DataQueryHandlers.StaffLists(_database, query.ViewablePages, ct);
            // The AI gets no name of a user or a menu, and only the user's own hotels, also for the data of system admins
            var forAi = new AdminLists { Hotels = hotels };
            var catalog = DataQueryCatalog.Describe(query.ViewablePages, hotels, lists, forAi);

            var counted = await _counter.CallAsync(query.Caller, () => _suggester.SuggestAsync(new QuerySuggesterRequest(text, today, catalog), ct), ct);

            if (counted.Refused is { } refused)
                return new(refused.IsLimit ? DataQuerySuggestOutcome.LimitReached : DataQuerySuggestOutcome.Forbidden,
                    Message: AssistantMessages.For(refused.Status), Reason: AssistantMessages.ReasonOf(refused.Status), RemainingToday: refused.IsLimit ? 0 : null);
            if (counted.Failure is { } failure)
                return new(DataQuerySuggestOutcome.ProviderUnavailable, Message: failure.Message, Reason: failure.Reason, RemainingToday: counted.Remaining);

            var reading = QuerySuggestionReader.Read(counted.Answer!, allowed.Select(s => DataQueryCatalog.ForUser(s, query.ViewablePages, hotels, lists, forAi)).ToList());
            return reading.Query is { } suggested
                ? new(DataQuerySuggestOutcome.Suggested, new DataQuerySuggestion(suggested with { LocalDate = query.Request.LocalDate }, reading.NotUnderstood, counted.Remaining))
                : new(DataQuerySuggestOutcome.Unusable, Message: reading.Problem, Reason: "unusable", RemainingToday: counted.Remaining);
        }
    }
}
