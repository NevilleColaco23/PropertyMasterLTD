using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>A document of the SavedDataQueries collection.</summary>
    public sealed class SavedDataQuery
    {
        [BsonId] public ObjectId Id { get; set; }
        [BsonElement("userId")] public int UserId { get; set; }
        [BsonElement("name")] public string Name { get; set; } = "";

        /// <summary>The name in small letters: unique for each user.</summary>
        [BsonElement("nameKey")] public string NameKey { get; set; } = "";

        [BsonElement("query")] public SavedQueryDocument Query { get; set; } = new();
        [BsonElement("createdAt")] public DateTime CreatedAt { get; set; }
        [BsonElement("updatedAt")] public DateTime UpdatedAt { get; set; }
    }

    /// <summary>Catalog keys and typed values only, without the selected hotels. Checked again whenever it is opened or run.</summary>
    public sealed class SavedQueryDocument
    {
        [BsonElement("dataSet")] public string DataSet { get; set; } = "";
        [BsonElement("columns")] public List<string> Columns { get; set; } = new();
        [BsonElement("match")] public string Match { get; set; } = "all";
        [BsonElement("conditions")] public List<SavedQueryCondition> Conditions { get; set; } = new();
        [BsonElement("sortField")] public string? SortField { get; set; }
        [BsonElement("sortDirection")] public string SortDirection { get; set; } = "asc";

        /// <summary>Null for a list, also in every query saved before there were groups.</summary>
        [BsonElement("groupBy"), BsonIgnoreIfNull] public List<SavedQueryGroup>? GroupBy { get; set; }
        [BsonElement("totals"), BsonIgnoreIfNull] public List<SavedQueryTotal>? Totals { get; set; }

        /// <summary>Null for all rows, also in every query saved before there was a limit.</summary>
        [BsonElement("limit"), BsonIgnoreIfNull] public int? Limit { get; set; }
    }

    public sealed class SavedQueryGroup
    {
        [BsonElement("field")] public string Field { get; set; } = "";
        [BsonElement("by"), BsonIgnoreIfNull] public string? By { get; set; }
    }

    public sealed class SavedQueryTotal
    {
        [BsonElement("kind")] public string Kind { get; set; } = "";
        [BsonElement("field"), BsonIgnoreIfNull] public string? Field { get; set; }
    }

    public sealed class SavedQueryCondition
    {
        [BsonElement("field")] public string Field { get; set; } = "";
        [BsonElement("comparison")] public string Comparison { get; set; } = "";
        [BsonElement("values")] public List<string> Values { get; set; } = new();
    }

    /// <summary>Every method works on the given user's queries only.</summary>
    public interface ISavedDataQueryStore
    {
        Task<IReadOnlyList<SavedDataQuery>> ListAsync(int userId, CancellationToken ct);

        /// <summary>False when the user already has a query with this name.</summary>
        Task<bool> InsertAsync(SavedDataQuery query, CancellationToken ct);

        /// <summary>Changes what is not null. Gives Saved, NotFound or NameTaken.</summary>
        Task<SaveDataQueryOutcome> UpdateAsync(int userId, ObjectId id, string? name, SavedQueryDocument? query, DateTime updatedAt, CancellationToken ct);

        Task<bool> DeleteAsync(int userId, ObjectId id, CancellationToken ct);
    }

    public sealed class MongoSavedDataQueryStore : ISavedDataQueryStore
    {
        private static readonly FilterDefinitionBuilder<SavedDataQuery> Filter = Builders<SavedDataQuery>.Filter;
        private readonly IMongoCollection<SavedDataQuery> _queries;

        public MongoSavedDataQueryStore(IMongoDatabase database)
            => _queries = database.GetCollection<SavedDataQuery>(MongoCollections.SavedDataQueriesCollection);

        public static CreateIndexModel<SavedDataQuery> UniqueName { get; } = new(
            Builders<SavedDataQuery>.IndexKeys.Ascending(q => q.UserId).Ascending(q => q.NameKey),
            new CreateIndexOptions { Name = "ux_userId_nameKey", Unique = true });

        public Task<IReadOnlyList<SavedDataQuery>> ListAsync(int userId, CancellationToken ct) => Guarded<IReadOnlyList<SavedDataQuery>>(async () =>
        {
            using var cursor = await _queries.FindAsync(Filter.Eq(q => q.UserId, userId), cancellationToken: ct);
            return await cursor.ToListAsync(ct);
        });

        public Task<bool> InsertAsync(SavedDataQuery query, CancellationToken ct) => Guarded(async () =>
        {
            try
            {
                await _queries.InsertOneAsync(query, cancellationToken: ct);
                return true;
            }
            catch (MongoWriteException e) when (IsDuplicate(e)) { return false; }
        });

        public Task<SaveDataQueryOutcome> UpdateAsync(int userId, ObjectId id, string? name, SavedQueryDocument? query, DateTime updatedAt, CancellationToken ct) =>
            Guarded(async () =>
            {
                var change = Builders<SavedDataQuery>.Update.Set(q => q.UpdatedAt, updatedAt);
                if (name != null) change = change.Set(q => q.Name, name).Set(q => q.NameKey, SavedDataQueryRules.NameKey(name));
                if (query != null) change = change.Set(q => q.Query, query);
                try
                {
                    var result = await _queries.UpdateOneAsync(Own(userId, id), change, cancellationToken: ct);
                    return result.MatchedCount == 1 ? SaveDataQueryOutcome.Saved : SaveDataQueryOutcome.NotFound;
                }
                catch (MongoWriteException e) when (IsDuplicate(e)) { return SaveDataQueryOutcome.NameTaken; }
            });

        public Task<bool> DeleteAsync(int userId, ObjectId id, CancellationToken ct) => Guarded(async () =>
            (await _queries.DeleteOneAsync(Own(userId, id), ct)).DeletedCount == 1);

        private static FilterDefinition<SavedDataQuery> Own(int userId, ObjectId id) => Filter.Eq(q => q.Id, id) & Filter.Eq(q => q.UserId, userId);

        private static bool IsDuplicate(MongoWriteException e) => e.WriteError?.Category == ServerErrorCategory.DuplicateKey;

        /// <summary>The original error is left out on purpose: its text can hold the name and the values, and gets logged.</summary>
        private static async Task<T> Guarded<T>(Func<Task<T>> work)
        {
            try { return await work(); }
            catch (MongoException e) { throw new InvalidOperationException($"The saved queries failed in the database ({CodeOf(e)})."); }
        }

        /// <summary>What can be logged of a database error: its number or kind, without its text.</summary>
        public static string CodeOf(Exception e) => e switch
        {
            MongoCommandException command => command.Code.ToString(),
            MongoWriteException { WriteError: { } write } => write.Code.ToString(),
            _ => e.GetType().Name
        };
    }
}
