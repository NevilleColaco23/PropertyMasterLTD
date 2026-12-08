using MongoDB.Driver;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Domain.UserActivity;
using PropertyMaster.Application.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Mongo
{
    /// <summary>
    /// MongoDB implementation of user activity repository
    /// </summary>
    public class UserActivityRepositoryMongo : IUserActivityRepository
    {
        private readonly IMongoCollection<UserActivityLog> _collection;
        private readonly ICounterService _counterService;
        private readonly ILogger<UserActivityRepositoryMongo>? _logger;

        public UserActivityRepositoryMongo(IMongoDatabase database, ICounterService counterService,
            ILogger<UserActivityRepositoryMongo>? logger = null)
        {
            _collection = database.GetCollection<UserActivityLog>(Application.MongoCollections.UserActivityLogsCollection);
            _counterService = counterService;
            _logger = logger;

            // Index creation is best-effort — a failure here must never crash the application.
            // Indexes are a performance optimization; their absence only affects query speed.
            TryCreateIndexes();
        }

        private void TryCreateIndexes()
        {
            try
            {
                CreateIndexes();
            }
            catch (Exception ex)
            {
                // Log and continue — the app is fully functional without indexes.
                _logger?.LogWarning(ex,
                    "UserActivityRepositoryMongo: index creation failed (MongoDB may be temporarily unreachable). " +
                    "Indexes will be created on the next successful startup.");
            }
        }

        private void CreateIndexes()
        {
            // Index for recent activities query
            var timestampIndex = Builders<UserActivityLog>.IndexKeys.Descending(x => x.Timestamp);
            _collection.Indexes.CreateOne(new CreateIndexModel<UserActivityLog>(timestampIndex));

            // Index for user activities
            var userTimestampIndex = Builders<UserActivityLog>.IndexKeys
                .Ascending(x => x.UserId)
                .Descending(x => x.Timestamp);
            _collection.Indexes.CreateOne(new CreateIndexModel<UserActivityLog>(userTimestampIndex));

            // Index for entity activities
            var entityIndex = Builders<UserActivityLog>.IndexKeys
                .Ascending(x => x.EntityType)
                .Ascending(x => x.EntityId)
                .Descending(x => x.Timestamp);
            _collection.Indexes.CreateOne(new CreateIndexModel<UserActivityLog>(entityIndex));

            // Index for activity type filtering
            var activityTypeIndex = Builders<UserActivityLog>.IndexKeys
                .Ascending(x => x.ActivityType)
                .Descending(x => x.Timestamp);
            _collection.Indexes.CreateOne(new CreateIndexModel<UserActivityLog>(activityTypeIndex));
        }

        /// <summary>How often an insert is retried after its id turned out to be taken.</summary>
        public const int MaxInsertAttempts = 3;

        public async Task<int> LogActivityAsync(UserActivityLog activity)
        {
            const string counterName = Application.MongoCollections.UserActivityLogsCollection;

            for (var attempt = 1; ; attempt++)
            {
                activity.Id = await _counterService.GetNextSequenceValue(counterName);
                try
                {
                    await _collection.InsertOneAsync(activity);
                    return activity.Id;
                }
                catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey && attempt < MaxInsertAttempts)
                {
                    // The counter is behind the collection (records added by a script, a restore, an older build):
                    // move it past the highest id in use and try again. Existing records are never touched.
                    var highestId = await HighestIdAsync();
                    _logger?.LogWarning("Activity log id {Id} was already taken; moving the counter to {HighestId} and retrying",
                        activity.Id, highestId);
                    await _counterService.EnsureAtLeastAsync(counterName, highestId);
                }
            }
        }

        private async Task<int> HighestIdAsync()
        {
            // Only the _id is read, so an old record with an unexpected shape can't break this
            return await _collection.Find(FilterDefinition<UserActivityLog>.Empty)
                .SortByDescending(x => x.Id)
                .Limit(1)
                .Project(x => x.Id)
                .FirstOrDefaultAsync(); // 0 for an empty collection
        }

        public async Task<List<UserActivityLog>> GetRecentActivitiesAsync(int count = 50, int skip = 0)
        {
            return await _collection
                .Find(_ => true)
                .SortByDescending(x => x.Timestamp)
                .Skip(skip)
                .Limit(count)
                .ToListAsync();
        }

        public async Task<List<UserActivityLog>> GetUserActivitiesAsync(
            int userId,
            DateTime? from = null,
            DateTime? to = null,
            int? limit = null)
        {
            var filterBuilder = Builders<UserActivityLog>.Filter;
            var filter = filterBuilder.Eq(x => x.UserId, userId);

            if (from.HasValue)
                filter &= filterBuilder.Gte(x => x.Timestamp, from.Value);

            if (to.HasValue)
                filter &= filterBuilder.Lte(x => x.Timestamp, to.Value);

            var query = _collection
                .Find(filter)
                .SortByDescending(x => x.Timestamp);

            if (limit.HasValue)
                return await query.Limit(limit.Value).ToListAsync();

            return await query.ToListAsync();
        }

        public async Task<List<UserActivityLog>> GetActivitiesByTypeAsync(
            ActivityType activityType,
            DateTime? from = null,
            DateTime? to = null,
            int? limit = null)
        {
            var filterBuilder = Builders<UserActivityLog>.Filter;
            var filter = filterBuilder.Eq(x => x.ActivityType, activityType);

            if (from.HasValue)
                filter &= filterBuilder.Gte(x => x.Timestamp, from.Value);

            if (to.HasValue)
                filter &= filterBuilder.Lte(x => x.Timestamp, to.Value);

            var query = _collection
                .Find(filter)
                .SortByDescending(x => x.Timestamp);

            if (limit.HasValue)
                return await query.Limit(limit.Value).ToListAsync();

            return await query.ToListAsync();
        }

        public async Task<List<UserActivityLog>> GetEntityActivitiesAsync(
            string entityType,
            int entityId,
            DateTime? from = null,
            DateTime? to = null)
        {
            var filterBuilder = Builders<UserActivityLog>.Filter;
            var filter = filterBuilder.Eq(x => x.EntityType, entityType) &
                        filterBuilder.Eq(x => x.EntityId, entityId);

            if (from.HasValue)
                filter &= filterBuilder.Gte(x => x.Timestamp, from.Value);

            if (to.HasValue)
                filter &= filterBuilder.Lte(x => x.Timestamp, to.Value);

            return await _collection
                .Find(filter)
                .SortByDescending(x => x.Timestamp)
                .ToListAsync();
        }

        public async Task<Dictionary<string, object>> GetActivityStatisticsAsync(
            DateTime? from = null,
            DateTime? to = null)
        {
            var filterBuilder = Builders<UserActivityLog>.Filter;
            var filter = filterBuilder.Empty;

            if (from.HasValue)
                filter &= filterBuilder.Gte(x => x.Timestamp, from.Value);

            if (to.HasValue)
                filter &= filterBuilder.Lte(x => x.Timestamp, to.Value);

            var totalActivities = await _collection.CountDocumentsAsync(filter);
            var uniqueUsers = await _collection.DistinctAsync(x => x.UserId, filter);
            var uniqueUserCount = (await uniqueUsers.ToListAsync()).Count;

            var activities = await _collection.Find(filter).ToListAsync();
            var activityTypes = activities
                .GroupBy(x => x.ActivityType)
                .ToDictionary(g => g.Key.ToString(), g => (object)g.Count());

            return new Dictionary<string, object>
            {
                { "TotalActivities", totalActivities },
                { "UniqueUsers", uniqueUserCount },
                { "ActivityTypes", activityTypes },
                { "From", from?.ToString("yyyy-MM-dd HH:mm:ss") ?? "All time" },
                { "To", to?.ToString("yyyy-MM-dd HH:mm:ss") ?? "Now" }
            };
        }

        public async Task<List<(string Username, int ActivityCount)>> GetMostActiveUsersAsync(
            int count = 10,
            DateTime? from = null,
            DateTime? to = null)
        {
            var filterBuilder = Builders<UserActivityLog>.Filter;
            var filter = filterBuilder.Empty;

            if (from.HasValue)
                filter &= filterBuilder.Gte(x => x.Timestamp, from.Value);

            if (to.HasValue)
                filter &= filterBuilder.Lte(x => x.Timestamp, to.Value);

            var activities = await _collection.Find(filter).ToListAsync();
            
            return activities
                .GroupBy(x => x.Username)
                .Select(g => (g.Key, g.Count()))
                .OrderByDescending(x => x.Item2)
                .Take(count)
                .ToList();
        }

        public async Task<Dictionary<ActivityType, int>> GetActivityCountByTypeAsync(
            DateTime? from = null,
            DateTime? to = null)
        {
            var filterBuilder = Builders<UserActivityLog>.Filter;
            var filter = filterBuilder.Empty;

            if (from.HasValue)
                filter &= filterBuilder.Gte(x => x.Timestamp, from.Value);

            if (to.HasValue)
                filter &= filterBuilder.Lte(x => x.Timestamp, to.Value);

            var activities = await _collection.Find(filter).ToListAsync();

            return activities
                .GroupBy(x => x.ActivityType)
                .ToDictionary(g => g.Key, g => g.Count());
        }

        public async Task<long> DeleteOldActivitiesAsync(DateTime olderThan)
        {
            var filter = Builders<UserActivityLog>.Filter.Lt(x => x.Timestamp, olderThan);
            var result = await _collection.DeleteManyAsync(filter);
            return result.DeletedCount;
        }

        public async Task<(List<UserActivityLog> Activities, long TotalCount)> GetActivitiesPagedAsync(
            int? userId = null,
            ActivityType? activityType = null,
            string? entityType = null,
            DateTime? from = null,
            DateTime? to = null,
            int page = 1,
            int pageSize = 50,
            string sortBy = "Timestamp",
            bool sortDescending = true)
        {
            var filterBuilder = Builders<UserActivityLog>.Filter;
            var filter = filterBuilder.Empty;

            if (userId.HasValue)
                filter &= filterBuilder.Eq(x => x.UserId, userId.Value);

            if (activityType.HasValue)
                filter &= filterBuilder.Eq(x => x.ActivityType, activityType.Value);

            if (!string.IsNullOrEmpty(entityType))
                filter &= filterBuilder.Eq(x => x.EntityType, entityType);

            if (from.HasValue)
                filter &= filterBuilder.Gte(x => x.Timestamp, from.Value);

            if (to.HasValue)
                filter &= filterBuilder.Lte(x => x.Timestamp, to.Value);

            var totalCount = await _collection.CountDocumentsAsync(filter);

            var query = _collection.Find(filter);

            // Apply sorting
            query = sortDescending
                ? query.SortByDescending(x => x.Timestamp)
                : query.SortBy(x => x.Timestamp);

            // Apply pagination
            var skip = (page - 1) * pageSize;
            var activities = await query.Skip(skip).Limit(pageSize).ToListAsync();

            return (activities, totalCount);
        }

        /// <summary>
        /// Finds activities matching the provided filter (for analytics queries)
        /// </summary>
        public async Task<IEnumerable<UserActivityLog>> FindAsync(FilterDefinition<UserActivityLog> filter)
        {
            var cursor = await _collection.FindAsync(filter);
            return await cursor.ToListAsync();
        }

        /// <summary>
        /// Counts activities matching the provided filter
        /// </summary>
        public async Task<long> CountAsync(FilterDefinition<UserActivityLog> filter)
        {
            return await _collection.CountDocumentsAsync(filter);
        }
    }
}
