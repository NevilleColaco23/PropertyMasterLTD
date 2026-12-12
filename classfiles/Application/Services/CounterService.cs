using MongoDB.Driver;
using PropertyMaster.Domain.Other_Entities;

namespace PropertyMaster.Application.Services
{
    public class CounterService : ICounterService
    {
        private readonly IMongoCollection<KeyCounter> _counterCollection;

        public CounterService(IMongoDatabase database)
        {
            _counterCollection = database.GetCollection<KeyCounter>(MongoCollections.KeyCounterCollection);
        }

        public async Task<int> GetNextSequenceValue(string entityName)
        {
            var filter = Builders<KeyCounter>.Filter.Eq(c => c.EntityName, entityName);
            var update = Builders<KeyCounter>.Update.Inc(c => c.Sequence, 1);
            var options = new FindOneAndUpdateOptions<KeyCounter>
            {
                ReturnDocument = ReturnDocument.After,
                IsUpsert = true
            };

            var counter = await _counterCollection.FindOneAndUpdateAsync(filter, update, options);
            return counter.Sequence;
        }

        public async Task<int> ReserveAsync(string entityName, int count)
        {
            if (count < 1) throw new ArgumentOutOfRangeException(nameof(count), "Reserve at least one value.");

            var counter = await _counterCollection.FindOneAndUpdateAsync(
                Builders<KeyCounter>.Filter.Eq(c => c.EntityName, entityName),
                Builders<KeyCounter>.Update.Inc(c => c.Sequence, count),
                new FindOneAndUpdateOptions<KeyCounter> { ReturnDocument = ReturnDocument.After, IsUpsert = true });
            return counter.Sequence;
        }

        public async Task EnsureAtLeastAsync(string entityName, int value)
        {
            // $max is atomic and only ever raises the value, so racing callers can't move the counter back
            await _counterCollection.UpdateOneAsync(
                Builders<KeyCounter>.Filter.Eq(c => c.EntityName, entityName),
                Builders<KeyCounter>.Update.Max(c => c.Sequence, value),
                new UpdateOptions { IsUpsert = true });
        }
    }
}
