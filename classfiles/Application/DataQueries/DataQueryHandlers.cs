using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Common.Exceptions;

namespace PropertyMaster.Application.DataQueries
{
    /// <param name="ViewablePages">From <see cref="IDataQueryAccess"/>.</param>
    /// <param name="PermittedPropertyIds">Every property the user may read, from the server.</param>
    public sealed record GetDataCatalogQuery(IReadOnlyCollection<string> ViewablePages, IReadOnlyList<int> PermittedPropertyIds) : IRequest<DataCatalogDto>;

    /// <param name="PermittedPropertyIds">Every property the user may read, from the server: the choices of the Property field.</param>
    /// <param name="ScopePropertyIds">The permitted ones this query is about. Empty means no data, never every property.</param>
    public sealed record RunDataQuery(
        DataQueryRequest Request, IReadOnlyCollection<string> ViewablePages, IReadOnlyList<int> PermittedPropertyIds,
        IReadOnlyList<int> ScopePropertyIds) : IRequest<DataQueryResult>;

    public class DataQueryHandlers : IRequestHandler<GetDataCatalogQuery, DataCatalogDto>, IRequestHandler<RunDataQuery, DataQueryResult>
    {
        public const string TimeoutMessage = "This query took too long. Add a condition to narrow it.";
        public static readonly TimeSpan MaxTime = TimeSpan.FromSeconds(10);

        // Sorts "2" before "10" and ignores case, like Rooms Master
        private static readonly Collation Collation = new("en", strength: CollationStrength.Secondary, numericOrdering: true);

        private readonly IMongoDatabase _database;

        public DataQueryHandlers(IMongoDatabase database) => _database = database;

        public async Task<DataCatalogDto> Handle(GetDataCatalogQuery request, CancellationToken ct) =>
            DataQueryCatalog.Describe(request.ViewablePages, await HotelNames(_database, request.PermittedPropertyIds, ct));

        public async Task<DataQueryResult> Handle(RunDataQuery query, CancellationToken ct)
        {
            var dataSet = DataQueryCatalog.Find(query.Request.DataSet) is { } found && query.ViewablePages.Contains(found.Page)
                ? found : throw new InputValidationException(("dataSet", "The data set is not available."));

            // The controller already narrowed the scope; a property outside the permitted ones never gets through here either
            var scope = query.ScopePropertyIds.Where(query.PermittedPropertyIds.Contains).Distinct().ToList();

            // With no property the request is still checked, but the database is not asked for anything
            var hotels = scope.Count == 0
                ? query.PermittedPropertyIds.Distinct().ToDictionary(id => id, NameOf)
                : await HotelNames(_database, query.PermittedPropertyIds, ct);
            var plan = DataQueryValidator.Validate(query.Request, DataQueryCatalog.ForUser(dataSet, query.ViewablePages, hotels), DateTime.UtcNow);
            if (scope.Count == 0) return Result(plan, new List<Dictionary<string, object?>>(), 0);

            try
            {
                return await Run(plan, scope, ct);
            }
            catch (MongoExecutionTimeoutException)
            {
                throw new InputValidationException(("query", TimeoutMessage));
            }
            catch (MongoException e)
            {
                // The original is left out on purpose: its text can hold the whole command, with the typed values, and gets logged
                var code = e is MongoCommandException command ? command.Code.ToString() : e.GetType().Name;
                throw new InvalidOperationException($"The data query on '{plan.DataSet.Key}' failed in the database ({code}).");
            }
        }

        private async Task<DataQueryResult> Run(DataQueryPlan plan, List<int> scope, CancellationToken ct)
        {
            using var cursor = await _database.GetCollection<BsonDocument>(plan.DataSet.Collection).AggregateAsync(
                PipelineDefinition<BsonDocument, BsonDocument>.Create(DataQueryPipeline.Build(plan, scope)),
                new AggregateOptions { MaxTime = MaxTime, Collation = Collation }, ct);
            var answer = (await cursor.ToListAsync(ct)).Single();   // $facet always gives one document

            var documents = answer[DataQueryPipeline.RowsKey].AsBsonArray.Select(d => d.AsBsonDocument).ToList();
            var total = answer[DataQueryPipeline.TotalKey].AsBsonArray.FirstOrDefault()?["n"].ToInt64() ?? 0;

            var names = await GuestNames(plan, documents, scope, ct);
            return Result(plan, documents.Select(d => DataQueryRows.Row(plan, d, names)).ToList(), total);
        }

        private static DataQueryResult Result(DataQueryPlan plan, List<Dictionary<string, object?>> rows, long total) =>
            new(DataQueryRows.Columns(plan), rows, total, plan.Page, plan.PageSize);

        /// <summary>Names of the guests on this page, only of guests that belong to the same permitted properties.</summary>
        private async Task<Dictionary<long, string>> GuestNames(DataQueryPlan plan, List<BsonDocument> documents, List<int> scope, CancellationToken ct)
        {
            var names = new Dictionary<long, string>();
            if (plan.Columns.FirstOrDefault(c => c.IsGuestName) is not { } column) return names;

            var ids = documents.Select(d => d.GetValue(column.Key, BsonNull.Value)).Where(v => v.IsNumeric).Select(v => v.ToInt64()).Distinct().ToList();
            if (ids.Count == 0) return names;

            var filter = GuestNamesFilter(ids, scope);
            using var cursor = await _database.GetCollection<BsonDocument>(MongoCollections.GuestsCollection)
                .FindAsync(filter, new FindOptions<BsonDocument> { MaxTime = MaxTime }, ct);
            foreach (var guest in await cursor.ToListAsync(ct))
                names[guest["guestId"].ToInt64()] = $"{Text(guest, "firstName", "FirstName")} {Text(guest, "lastName", "LastName")}".Trim();
            return names;
        }

        public static FilterDefinition<BsonDocument> GuestNamesFilter(IEnumerable<long> guestIds, IReadOnlyList<int> propertyIds)
        {
            var f = Builders<BsonDocument>.Filter;
            return f.And(Guests.GuestScope.Filter(propertyIds), f.In("guestId", guestIds));
        }

        /// <summary>Names of exactly the given properties, by id.</summary>
        internal static async Task<Dictionary<int, string>> HotelNames(IMongoDatabase database, IReadOnlyList<int> propertyIds, CancellationToken ct)
        {
            var hotels = propertyIds.Distinct().ToDictionary(id => id, NameOf);
            if (hotels.Count == 0) return hotels;

            using var cursor = await database.GetCollection<BsonDocument>(MongoCollections.PropertyCollection)
                .FindAsync(Builders<BsonDocument>.Filter.In("_id", hotels.Keys), cancellationToken: ct);
            foreach (var property in await cursor.ToListAsync(ct))
                if (Text(property, "Name") is { Length: > 0 } name && hotels.ContainsKey(property["_id"].ToInt32()))
                    hotels[property["_id"].ToInt32()] = name;
            return hotels;
        }

        private static string NameOf(int propertyId) => $"Property {propertyId}";

        private static string Text(BsonDocument d, params string[] names)
        {
            foreach (var n in names)
                if (d.TryGetValue(n, out var v) && !v.IsBsonNull) return v.ToString() ?? "";
            return "";
        }
    }
}
