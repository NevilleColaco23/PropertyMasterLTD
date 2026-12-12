using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Services;
using PropertyMaster.Domain.UserActivity;

namespace PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Mongo
{
    /// <summary>
    /// Bulk insert of activity-log records for AccessLogFunction: one unordered InsertMany per batch, ids reserved
    /// from the counter in one step. Duplicate MessageIds (the unique index) count as already stored.
    /// </summary>
    public class ActivityLogBatchStoreMongo : IActivityLogBatchStore
    {
        /// <summary>The unique index on MessageId, created by scripts/mongo/fixes/Create-ActivityLog-MessageId-Index.js.</summary>
        public const string MessageIdIndexName = "ux_MessageId";

        /// <summary>How often records whose id was taken (counter behind the collection) are given new ids.</summary>
        public const int MaxInsertAttempts = 3;

        private const string CounterName = Application.MongoCollections.UserActivityLogsCollection;

        private readonly IMongoCollection<UserActivityLog> _collection;
        private readonly ICounterService _counter;
        private readonly ILogger<ActivityLogBatchStoreMongo> _logger;

        public ActivityLogBatchStoreMongo(IMongoDatabase database, ICounterService counter, ILogger<ActivityLogBatchStoreMongo> logger)
        {
            _collection = database.GetCollection<UserActivityLog>(Application.MongoCollections.UserActivityLogsCollection);
            _counter = counter;
            _logger = logger;
        }

        public async Task<IReadOnlyList<BatchInsertOutcome>> InsertAsync(IReadOnlyList<UserActivityLog> logs, CancellationToken cancellationToken = default)
        {
            var outcomes = Enumerable.Repeat(BatchInsertOutcome.Failed, logs.Count).ToArray();
            var pending = Enumerable.Range(0, logs.Count).ToList();   // indexes into logs still to be saved

            for (var attempt = 1; pending.Count > 0 && attempt <= MaxInsertAttempts; attempt++)
            {
                try
                {
                    var last = await _counter.ReserveAsync(CounterName, pending.Count);
                    for (var i = 0; i < pending.Count; i++)
                        logs[pending[i]].Id = last - pending.Count + 1 + i;

                    var batch = pending.Select(i => logs[i]).ToList();
                    try
                    {
                        await _collection.InsertManyAsync(batch, new InsertManyOptions { IsOrdered = false }, cancellationToken);
                        foreach (var i in pending) outcomes[i] = BatchInsertOutcome.Stored;
                        pending.Clear();
                    }
                    catch (MongoBulkWriteException<UserActivityLog> ex)
                    {
                        pending = await ClassifyAsync(ex, logs, pending, outcomes);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // MongoDB unreachable, timeout, ...: whatever is still pending stays Failed and is retried later
                    _logger.LogError(ex, "Bulk insert of {Count} activity log(s) failed", pending.Count);
                    break;
                }
            }

            return outcomes;
        }

        /// <summary>Sets the outcome of each record of a partly failed InsertMany; returns those to try again.</summary>
        private async Task<List<int>> ClassifyAsync(MongoBulkWriteException<UserActivityLog> ex, IReadOnlyList<UserActivityLog> logs,
            List<int> pending, BatchInsertOutcome[] outcomes)
        {
            var errors = ex.WriteErrors.ToDictionary(e => e.Index);   // e.Index is the position within this InsertMany
            var retry = new List<int>();

            for (var position = 0; position < pending.Count; position++)
            {
                var index = pending[position];
                if (!errors.TryGetValue(position, out var error))
                {
                    // Not reported as failed. With a write concern error the write may not be durable: leave it
                    // Failed so it is retried, and the MessageId index turns a second copy into a Duplicate.
                    outcomes[index] = ex.WriteConcernError == null ? BatchInsertOutcome.Stored : BatchInsertOutcome.Failed;
                }
                else if (error.Category == ServerErrorCategory.DuplicateKey && IsIdClash(error.Message))
                {
                    retry.Add(index);   // the id was taken: give it a new one
                }
                else if (error.Category == ServerErrorCategory.DuplicateKey)
                {
                    outcomes[index] = BatchInsertOutcome.Duplicate;
                }
                else
                {
                    _logger.LogWarning("Activity log {MessageId} was not saved: error {Code} ({Category})", logs[index].MessageId, error.Code, error.Category);
                    outcomes[index] = BatchInsertOutcome.Failed;
                }
            }

            if (retry.Count > 0)
            {
                // The counter is behind the collection (records added by a script, a restore, an older build)
                var highestId = await _collection.Find(FilterDefinition<UserActivityLog>.Empty)
                    .SortByDescending(x => x.Id).Limit(1).Project(x => x.Id).FirstOrDefaultAsync();
                _logger.LogWarning("{Count} activity log id(s) were already taken; moving the counter to {HighestId}", retry.Count, highestId);
                await _counter.EnsureAtLeastAsync(CounterName, highestId);
            }

            return retry;
        }

        /// <summary>
        /// Whether a duplicate-key error is on the _id (a counter problem, fixed by a new id) rather than on the
        /// MessageId (the record is already saved). MongoDB names the index in the message: "index: _id_ dup key".
        /// </summary>
        public static bool IsIdClash(string? errorMessage) =>
            errorMessage != null && errorMessage.Contains("index: _id_ ", StringComparison.Ordinal);

        public async Task<bool> HasMessageIdIndexAsync(CancellationToken cancellationToken = default)
        {
            using var cursor = await _collection.Indexes.ListAsync(cancellationToken);
            var indexes = await cursor.ToListAsync(cancellationToken);
            return indexes.Any(i => i.TryGetValue("name", out var name) && name == MessageIdIndexName
                                    && i.TryGetValue("unique", out var unique) && unique.ToBoolean());
        }
    }
}
