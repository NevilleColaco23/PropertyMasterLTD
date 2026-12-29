using System.Text.Json;
using System.Text.Json.Serialization;
using MongoDB.Bson;
using PropertyMaster.Application.Common.Exceptions;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>
    /// A name, a query, or both. There is nowhere to put property ids, a page or a date: the hotel selection and the
    /// day of the moment apply when the query runs. A class, not a record, so its text never shows what is in it.
    /// </summary>
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class SaveDataQueryRequest
    {
        public string? Name { get; init; }
        public SavedQueryChoices? Query { get; init; }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class SavedQueryChoices
    {
        public string? DataSet { get; init; }
        public List<string?>? Columns { get; init; }
        public List<DataQueryGroup?>? GroupBy { get; init; }
        public List<DataQueryTotal?>? Totals { get; init; }
        public string? Match { get; init; }
        public List<DataQueryCondition?>? Conditions { get; init; }
        public string? SortField { get; init; }
        public string? SortDirection { get; init; }
        public JsonElement? Limit { get; init; }
    }

    /// <param name="Query">What this user can open today. Null when they no longer have access to its data.</param>
    /// <param name="Removed">What had to be left out of it. Names fields, never values or hotels.</param>
    public sealed record SavedDataQueryDto(
        string Id, string Name, SuggestedDataQuery? Query, IReadOnlyList<string> Removed, DateTime CreatedAt, DateTime UpdatedAt);

    /// <summary>Whose queries, and what this user may see today. All of it comes from the server.</summary>
    public sealed record SavedQueryUser(int UserId, IReadOnlyCollection<string> ViewablePages, IReadOnlyList<int> PermittedPropertyIds);

    public enum SaveDataQueryOutcome { Saved, NotFound, NameTaken, LimitReached }

    public sealed record SaveDataQueryResult(SaveDataQueryOutcome Outcome, SavedDataQueryDto? Saved = null);

    public static class SavedDataQueryRules
    {
        public const int MaxNameLength = 80;
        public const int MaxPerUser = 50;

        public const string NotFound = "This saved query does not exist any more.";
        public const string NameTaken = "You already have a saved query with this name.";
        public static readonly string LimitReached = $"You can save up to {MaxPerUser} queries. Delete one you no longer need.";
        public const string HiddenHotel = "a hotel you no longer have access to";

        /// <summary>The name as it is stored.</summary>
        public static string Name(string? sent)
        {
            var name = sent?.Trim() ?? "";
            return name.Length is >= 1 and <= MaxNameLength ? name
                : throw new InputValidationException(("name", $"Enter a name of 1 to {MaxNameLength} characters."));
        }

        /// <summary>Two names with the same key are the same name.</summary>
        public static string NameKey(string name) => name.ToLowerInvariant();

        /// <summary>The choices to store. They must be a query this user could run now.</summary>
        public static SavedQueryDocument Query(SavedQueryChoices sent, IReadOnlyCollection<string> viewablePages, IReadOnlyDictionary<int, string> hotels,
            StaffListNames? staffLists = null, AdminLists? adminLists = null)
        {
            var dataSet = DataQueryCatalog.Find(sent.DataSet) is { } found && viewablePages.Contains(found.Page)
                ? found : throw new InputValidationException(("dataSet", "The data set is not available."));

            var plan = DataQueryValidator.Validate(new DataQueryRequest
            {
                DataSet = sent.DataSet, Columns = sent.Columns, Match = sent.Match, Conditions = sent.Conditions,
                GroupBy = sent.GroupBy, Totals = sent.Totals,
                SortField = sent.SortField, SortDirection = sent.SortDirection, Limit = sent.Limit
            }, DataQueryCatalog.ForUser(dataSet, viewablePages, hotels, staffLists, adminLists), DateTime.UtcNow);
            // Saved too, so the opened query says the same as the one that was run
            var added = plan.Period?.Added is { } period
                ? new[] { new SavedQueryCondition { Field = period.Field, Comparison = period.Comparison, Values = period.Values.ToList() } } : Array.Empty<SavedQueryCondition>();

            return new SavedQueryDocument
            {
                DataSet = dataSet.Key,
                Columns = plan.Grouping == null ? plan.Columns.Select(c => c.Key).ToList() : new(),
                GroupBy = plan.Grouping?.By.Select(f => new SavedQueryGroup { Field = f.Key, By = f.Period is { } period ? DataGrouping.Key(period) : null }).ToList(),
                Totals = plan.Grouping?.Totals.Select(t => new SavedQueryTotal { Kind = DataGrouping.Key(t.Kind), Field = t.Field?.Key }).ToList(),
                Match = plan.MatchAny ? "any" : "all",
                Conditions = (sent.Conditions ?? new()).Select((c, i) => new SavedQueryCondition
                {
                    Field = c!.Field!, Comparison = c.Comparison!, Values = (c.Values ?? new()).Select(v => Value(v, i + 1)).ToList()
                }).Concat(added).ToList(),
                SortField = plan.Sort?.Key,
                SortDirection = plan.Descending ? "desc" : "asc",
                Limit = plan.Limit
            };
        }

        /// <summary>As sent, not as planned: "next 7 days" stays 7 days and does not become a date.</summary>
        private static string Value(JsonElement sent, int number)
        {
            var text = DataQueryParts.Text(sent).Trim();
            return text.Length <= DataQueryValidator.MaxTextLength ? text
                : throw new InputValidationException(($"conditions[{number}]", $"Condition {number}: a value is too long."));
        }

        /// <summary>The saved query as this user can open it today.</summary>
        public static SavedDataQueryDto Describe(SavedDataQuery saved, IReadOnlyCollection<string> viewablePages, IReadOnlyDictionary<int, string> hotels,
            StaffListNames? staffLists = null, AdminLists? adminLists = null)
        {
            SavedDataQueryDto Dto(SuggestedDataQuery? query, params string[] removed) =>
                new(saved.Id.ToString(), saved.Name, query, removed, saved.CreatedAt, saved.UpdatedAt);

            var full = DataQueryCatalog.Find(saved.Query.DataSet);
            if (full == null || !viewablePages.Contains(full.Page)) return Dto(null, full?.Label ?? "data that is no longer offered");

            var parts = DataQueryParts.Keep(DataQueryCatalog.ForUser(full, viewablePages, hotels, staffLists, adminLists), saved.Query.Columns, saved.Query.Match,
                saved.Query.Conditions.Select(c => new DataQueryCondition
                {
                    Field = c.Field, Comparison = c.Comparison, Values = c.Values.Select(v => JsonSerializer.SerializeToElement(v)).ToList()
                }), saved.Query.SortField, saved.Query.SortDirection,
                saved.Query.GroupBy?.Select(g => new SuggestedGroup(g.Field, g.By)).ToList(), saved.Query.Totals?.Select(t => new SuggestedTotal(t.Kind, t.Field)).ToList(),
                saved.Query.Limit is { } limit ? JsonSerializer.SerializeToElement(limit) : null);

            string Named(string what, string? key) => full.Fields.FirstOrDefault(f => f.Key == key) is { } field
                ? $"{what} “{field.Label}”" : $"{what} a field that is no longer offered";

            return Dto(parts.Query, parts.DroppedColumns.Select(key => Named("the column", key))
                .Concat(parts.DroppedGroups.Select(g => Named("the group by", g.Field)))
                .Concat(parts.DroppedTotals.Select(t => Named("the total of", t.Field)))
                .Concat(parts.GroupingLost ? new[] { "the groups and totals: it opens as a list" } : Array.Empty<string>())
                // The condition of a hotel holds only its id, and even that is not repeated
                .Concat(parts.DroppedConditions.Select(c => full.Fields.Any(f => f.IsProperty && f.Key == c.Field) ? HiddenHotel : Named("the condition on", c.Field)))
                .Concat(parts.DroppedSort is { } sort ? new[] { Named("the sorting by", sort) } : Array.Empty<string>())
                .Concat(parts.DroppedLimit is { } first ? new[] { $"the limit to the first {first.Value}" } : Array.Empty<string>())
                .Distinct().ToArray());
        }
    }

    public sealed record ListSavedDataQueries(SavedQueryUser User) : IRequest<IReadOnlyList<SavedDataQueryDto>>;
    public sealed record CreateSavedDataQuery(SavedQueryUser User, SaveDataQueryRequest Request) : IRequest<SaveDataQueryResult>;

    /// <summary>What the request leaves out stays as it is, so a rename does not touch a query with fields that are gone.</summary>
    public sealed record UpdateSavedDataQuery(SavedQueryUser User, string Id, SaveDataQueryRequest Request) : IRequest<SaveDataQueryResult>;

    /// <summary>False when the user has no such query.</summary>
    public sealed record DeleteSavedDataQuery(int UserId, string Id) : IRequest<bool>;

    /// <summary>
    /// The saved queries of the Query Builder. They give no rights: opening one only fills in the page, and running it
    /// goes through the run endpoint. Nothing here logs a name or a value.
    /// </summary>
    public class SavedDataQueryHandlers : IRequestHandler<ListSavedDataQueries, IReadOnlyList<SavedDataQueryDto>>,
        IRequestHandler<CreateSavedDataQuery, SaveDataQueryResult>, IRequestHandler<UpdateSavedDataQuery, SaveDataQueryResult>,
        IRequestHandler<DeleteSavedDataQuery, bool>
    {
        private readonly ISavedDataQueryStore _store;
        private readonly MongoDB.Driver.IMongoDatabase _database;
        private readonly TimeProvider _clock;

        private readonly IAdminQueryData? _adminData;

        public SavedDataQueryHandlers(ISavedDataQueryStore store, MongoDB.Driver.IMongoDatabase database, TimeProvider clock, IAdminQueryData? adminData = null)
            => (_store, _database, _clock, _adminData) = (store, database, clock, adminData);

        public async Task<IReadOnlyList<SavedDataQueryDto>> Handle(ListSavedDataQueries query, CancellationToken ct)
        {
            var saved = await _store.ListAsync(query.User.UserId, ct);
            if (saved.Count == 0) return Array.Empty<SavedDataQueryDto>();
            var (hotels, lists, admin) = await Names(query.User, ct);
            return saved.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .Select(s => SavedDataQueryRules.Describe(s, query.User.ViewablePages, hotels, lists, admin)).ToList();
        }

        public async Task<SaveDataQueryResult> Handle(CreateSavedDataQuery command, CancellationToken ct)
        {
            var (user, request) = (command.User, command.Request);
            var name = SavedDataQueryRules.Name(request.Name);
            var (hotels, lists, admin) = await Names(user, ct);
            var query = SavedDataQueryRules.Query(request.Query ?? new SavedQueryChoices(), user.ViewablePages, hotels, lists, admin);

            // The names are compared here too: the unique index may be missing
            var own = await _store.ListAsync(user.UserId, ct);
            if (own.Any(s => s.NameKey == SavedDataQueryRules.NameKey(name))) return new(SaveDataQueryOutcome.NameTaken);
            if (own.Count >= SavedDataQueryRules.MaxPerUser) return new(SaveDataQueryOutcome.LimitReached);

            var now = Now();
            var saved = new SavedDataQuery
            {
                Id = ObjectId.GenerateNewId(), UserId = user.UserId, Name = name, NameKey = SavedDataQueryRules.NameKey(name),
                Query = query, CreatedAt = now, UpdatedAt = now
            };
            return await _store.InsertAsync(saved, ct)
                ? new(SaveDataQueryOutcome.Saved, SavedDataQueryRules.Describe(saved, user.ViewablePages, hotels, lists, admin))
                : new(SaveDataQueryOutcome.NameTaken);
        }

        public async Task<SaveDataQueryResult> Handle(UpdateSavedDataQuery command, CancellationToken ct)
        {
            var (user, request) = (command.User, command.Request);
            if (request.Name == null && request.Query == null) throw new InputValidationException(("name", "There is nothing to change."));
            var name = request.Name == null ? null : SavedDataQueryRules.Name(request.Name);
            var (hotels, lists, admin) = await Names(user, ct);
            var query = request.Query == null ? null : SavedDataQueryRules.Query(request.Query, user.ViewablePages, hotels, lists, admin);

            var own = await _store.ListAsync(user.UserId, ct);
            if (own.FirstOrDefault(s => s.Id.ToString() == command.Id) is not { } saved) return new(SaveDataQueryOutcome.NotFound);
            if (name != null && own.Any(s => s.Id != saved.Id && s.NameKey == SavedDataQueryRules.NameKey(name))) return new(SaveDataQueryOutcome.NameTaken);

            var outcome = await _store.UpdateAsync(user.UserId, saved.Id, name, query, Now(), ct);
            if (outcome != SaveDataQueryOutcome.Saved) return new(outcome);

            var now = (await _store.ListAsync(user.UserId, ct)).FirstOrDefault(s => s.Id == saved.Id);
            return now == null ? new(SaveDataQueryOutcome.NotFound)
                : new(SaveDataQueryOutcome.Saved, SavedDataQueryRules.Describe(now, user.ViewablePages, hotels, lists, admin));
        }

        public async Task<bool> Handle(DeleteSavedDataQuery command, CancellationToken ct) =>
            ObjectId.TryParse(command.Id, out var id) && await _store.DeleteAsync(command.UserId, id, ct);

        private DateTime Now() => _clock.GetUtcNow().UtcDateTime;

        private async Task<(Dictionary<int, string> Hotels, StaffListNames Lists, AdminLists Admin)> Names(SavedQueryUser user, CancellationToken ct) =>
            (await DataQueryHandlers.HotelNames(_database, user.PermittedPropertyIds, ct), await DataQueryHandlers.StaffLists(_database, user.ViewablePages, ct),
                await DataQueryHandlers.AdminLists(_adminData, user.ViewablePages, AdminNeeds.Hotels, ct));
    }
}
