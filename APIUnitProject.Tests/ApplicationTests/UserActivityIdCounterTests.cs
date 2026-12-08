using System.Net;
using System.Reflection;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;
using MongoDB.Driver.Core.Connections;
using MongoDB.Driver.Core.Servers;
using Moq;
using PropertyMaster.Application;
using PropertyMaster.Application.Services;
using PropertyMaster.Domain.UserActivity;
using PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Mongo;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>
    /// If the UserActivityLogs counter is behind the collection, an insert hits an id that is already taken: the
    /// repository then moves the counter past the highest id in use and tries again, without touching any record.
    /// </summary>
    public class UserActivityIdCounterTests
    {
        private const string CounterName = MongoCollections.UserActivityLogsCollection;

        private readonly Mock<IMongoCollection<UserActivityLog>> _collection = new();
        private readonly Mock<ICounterService> _counter = new();
        private readonly List<int> _insertedIds = new();

        private UserActivityRepositoryMongo Repository()
        {
            var database = new Mock<IMongoDatabase>();
            database.Setup(d => d.GetCollection<UserActivityLog>(CounterName, It.IsAny<MongoCollectionSettings>()))
                .Returns(_collection.Object);
            return new UserActivityRepositoryMongo(database.Object, _counter.Object);
        }

        private void HighestIdInCollectionIs(int id)
        {
            var cursor = new Mock<IAsyncCursor<int>>();
            cursor.SetupSequence(c => c.MoveNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true).ReturnsAsync(false);
            cursor.Setup(c => c.Current).Returns(new[] { id });
            _collection.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<UserActivityLog>>(), It.IsAny<FindOptions<UserActivityLog, int>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(cursor.Object);
        }

        /// <summary>Ids already in the collection: inserting one of them fails the way MongoDB does.</summary>
        private void TakenIds(params int[] taken)
        {
            _collection.Setup(c => c.InsertOneAsync(It.IsAny<UserActivityLog>(), It.IsAny<InsertOneOptions>(), It.IsAny<CancellationToken>()))
                .Returns<UserActivityLog, InsertOneOptions, CancellationToken>((log, _, _) =>
                {
                    if (taken.Contains(log.Id)) throw DuplicateKey(log.Id);
                    _insertedIds.Add(log.Id);
                    return Task.CompletedTask;
                });
        }

        [Fact]
        public async Task CounterInStep_InsertsOnceWithoutLookingAtTheCollection()
        {
            _counter.Setup(c => c.GetNextSequenceValue(CounterName)).ReturnsAsync(10389);
            TakenIds();

            var id = await Repository().LogActivityAsync(new UserActivityLog { Action = "x" });

            Assert.Equal(10389, id);
            Assert.Equal(new[] { 10389 }, _insertedIds);
            _counter.Verify(c => c.EnsureAtLeastAsync(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
        }

        [Fact]
        public async Task CounterBehind_MovesTheCounterPastTheHighestIdAndRetries()
        {
            // The counter says 26 while the collection already goes up to 10388
            var next = 26;
            _counter.Setup(c => c.GetNextSequenceValue(CounterName)).ReturnsAsync(() => ++next);
            _counter.Setup(c => c.EnsureAtLeastAsync(CounterName, It.IsAny<int>()))
                .Callback<string, int>((_, value) => next = Math.Max(next, value))
                .Returns(Task.CompletedTask);
            HighestIdInCollectionIs(10388);
            TakenIds(27);

            var log = new UserActivityLog { Action = "Moved booking" };
            var id = await Repository().LogActivityAsync(log);

            Assert.Equal(10389, id);
            Assert.Equal(10389, log.Id);
            Assert.Equal(new[] { 10389 }, _insertedIds);
            _counter.Verify(c => c.EnsureAtLeastAsync(CounterName, 10388), Times.Once);
            // Nothing already stored is changed or removed
            _collection.Verify(c => c.ReplaceOneAsync(It.IsAny<FilterDefinition<UserActivityLog>>(), It.IsAny<UserActivityLog>(), It.IsAny<ReplaceOptions>(), It.IsAny<CancellationToken>()), Times.Never);
            _collection.Verify(c => c.UpdateOneAsync(It.IsAny<FilterDefinition<UserActivityLog>>(), It.IsAny<UpdateDefinition<UserActivityLog>>(), It.IsAny<UpdateOptions>(), It.IsAny<CancellationToken>()), Times.Never);
            _collection.Verify(c => c.DeleteOneAsync(It.IsAny<FilterDefinition<UserActivityLog>>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task IdStillTaken_GivesUpAfterTheLastAttempt()
        {
            _counter.Setup(c => c.GetNextSequenceValue(CounterName)).ReturnsAsync(5); // a counter that never moves
            HighestIdInCollectionIs(5);
            TakenIds(5);

            await Assert.ThrowsAsync<MongoWriteException>(() => Repository().LogActivityAsync(new UserActivityLog { Action = "x" }));

            _counter.Verify(c => c.GetNextSequenceValue(CounterName), Times.Exactly(UserActivityRepositoryMongo.MaxInsertAttempts));
            Assert.Empty(_insertedIds);
        }

        [Fact]
        public async Task OtherWriteErrors_AreNotRetried()
        {
            _counter.Setup(c => c.GetNextSequenceValue(CounterName)).ReturnsAsync(1);
            _collection.Setup(c => c.InsertOneAsync(It.IsAny<UserActivityLog>(), It.IsAny<InsertOneOptions>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new TimeoutException("database unreachable"));

            await Assert.ThrowsAsync<TimeoutException>(() => Repository().LogActivityAsync(new UserActivityLog { Action = "x" }));

            _counter.Verify(c => c.GetNextSequenceValue(CounterName), Times.Once);
            _counter.Verify(c => c.EnsureAtLeastAsync(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
        }

        /// <summary>The exception MongoDB gives for an _id that is already in use (E11000).</summary>
        private static MongoWriteException DuplicateKey(int id)
        {
            var writeError = (WriteError)Activator.CreateInstance(typeof(WriteError),
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null,
                new object?[] { ServerErrorCategory.DuplicateKey, 11000, $"E11000 duplicate key error collection: ListingDB.UserActivityLogs index: _id_ dup key: {{ _id: {id} }}", new BsonDocument() },
                null)!;
            var connectionId = new ConnectionId(new ServerId(new ClusterId(), new DnsEndPoint("localhost", 27017)));
            return new MongoWriteException(connectionId, writeError, null, null);
        }
    }
}
