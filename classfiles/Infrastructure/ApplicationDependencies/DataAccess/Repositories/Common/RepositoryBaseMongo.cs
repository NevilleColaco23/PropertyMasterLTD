using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using PropertyMaster.Application.Common.Bookings.BookingsQuery;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Application.Services;
using PropertyMaster.Domain.Common;
using static PropertyMaster.Application.Models.PagingMongoModel;

namespace PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Common;

/// <summary>
/// Generic base repository for MongoDB with implementations of basic operations.
/// Concrete derived repositories should extend it with custom querying requirements for the given document type.
/// </summary>
public abstract class RepositoryBaseMongo<TDocument, TId> : IRepository<TDocument, TId> where TDocument : class, IEntity<TId>
{
    protected IMongoCollection<TDocument> Collection;
    private readonly ICounterService _counterService;
    protected IMongoCollection<BsonDocument> BsonCollection;

    protected RepositoryBaseMongo(IMongoDatabase database, string collectionName, ICounterService counterService)
    {
        Collection = database.GetCollection<TDocument>(collectionName);
        BsonCollection = database.GetCollection<BsonDocument>(collectionName);
        _counterService = counterService;
    }

    // Implement other IRepository<TDocument> methods specifically for MongoDB...
    public async Task<TDocument?> GetByIdAsync(TId id)
    {
        var filter = Builders<TDocument>.Filter.Eq(x => x.Id, id);
        return await Collection.Find(filter).FirstOrDefaultAsync();
    }

    /// <summary>The documents matching the filter. readOnly has no meaning for MongoDB (nothing is tracked).</summary>
    public async Task<IEnumerable<TDocument>> GetFiltered(Expression<Func<TDocument, bool>> filter, bool readOnly = false)
        => await Collection.Find(filter).ToListAsync();

    public async Task<TDocument> Add(TDocument entity, CancellationToken ct = default)
    {
        if (entity == null)
        {
            throw new ArgumentNullException(nameof(entity));
        }

        var nextId = await _counterService.GetNextSequenceValue(typeof(TDocument).Name);
        if (typeof(TId) == typeof(int))
        {
            entity.Id = (TId)(object)nextId;
        }
        else
        {
            throw new InvalidOperationException("Unsupported Id type");
        }

        try
        {
            await Collection.InsertOneAsync(entity, cancellationToken: ct);
            return entity;
        }
        catch (Exception ex)
        {
            throw new Exception("An error occurred while adding the document to the collection.", ex);
        }
    }

    public async Task<TDocument> Update(TDocument entity, CancellationToken ct = default)
    {
        if (entity == null)
        {
            throw new ArgumentNullException(nameof(entity));
        }

        try
        {
            var filter = Builders<TDocument>.Filter.Eq(x => x.Id, entity.Id);

            var result = await Collection.ReplaceOneAsync(
                filter,
                entity,
                new ReplaceOptions { IsUpsert = false },
                ct);

            if (result.MatchedCount == 0)
                throw new KeyNotFoundException($"Document with Id={entity.Id} not found.");


            return entity;
        }
        catch (Exception ex)
        {
            throw new Exception("An error occurred while adding the document to the collection.", ex);
        }
    }

    public void AddRange(IEnumerable<TDocument> entities)
    {
        throw new NotImplementedException();
    }

    public void Remove(TDocument entity)
    {
        if (entity == null)
        {
            throw new ArgumentNullException(nameof(entity));
        }

        // Synchronous on purpose: this was async void, so callers returned before the delete finished
        // and any error was lost. IRepository.Remove is void, so the delete has to complete here.
        var filter = Builders<TDocument>.Filter.Eq(x => x.Id, entity.Id);
        Collection.DeleteOne(filter);
    }

    public void RemoveRange(IEnumerable<TDocument> entities)
    {
        throw new NotImplementedException();
    }

    public void StartTracking(TDocument entity)
    {
        throw new NotImplementedException();
    }

    public IList<T> GetListBy<T>(string tableName, INamedQuery filterQuery = null)
    {
        List<BsonDocument> stages;

        if (filterQuery?.BsonPipeline != null)
        {
            stages = filterQuery.BsonPipeline.Select(p => p.AsBsonDocument).ToList();
        }
        else
        {
            var json = filterQuery?.QueryStr ?? "[ { \"$match\": { } } ]";
            var bsonArray = BsonSerializer.Deserialize<BsonArray>(json);
            stages = bsonArray.Select(p => p.AsBsonDocument).ToList();
        }

        var pipeline = PipelineDefinition<BsonDocument, T>.Create(stages);

        var data = BsonCollection
            .Aggregate(pipeline, new AggregateOptions { AllowDiskUse = true })
            .ToList();

        return data;
    }

    public PagedResult<T> GetPagedListBy<T>(string tableName, INamedQuery filterQuery)
    {
        List<BsonDocument> stages;
        if (filterQuery?.BsonPipeline != null)
        {
            stages = filterQuery.BsonPipeline.Select(p => p.AsBsonDocument).ToList();
        }
        else
        {
            var json = filterQuery?.QueryStr ?? "[ { \"$match\": { } } ]";
            var bsonArray = BsonSerializer.Deserialize<BsonArray>(json);
            stages = bsonArray.Select(p => p.AsBsonDocument).ToList();
        }

        var pipeline = PipelineDefinition<BsonDocument, PagedResult<T>>.Create(stages);

        var data = BsonCollection
            .Aggregate(pipeline, new AggregateOptions { AllowDiskUse = true })
            .FirstOrDefault();

        return data;
    }

    //public T GetItemByIdDelete<T>(string tableName, INamedQuery filterQuery)
    //{
    //    var stages = BsonSerializer.Deserialize<BsonArray>(filterQuery?.QueryStr ?? "[ {\"$match\": { }} ]")
    //    .Select(p => p.AsBsonDocument)
    //    .ToList(); // Add Empty Filter if no Query String is given

    //    var data = BsonCollection
    //        .Aggregate(PipelineDefinition<BsonDocument, T>.Create(stages), new AggregateOptions { AllowDiskUse = true })
    //        .FirstOrDefault();

    //    return data;
    //}

    
}