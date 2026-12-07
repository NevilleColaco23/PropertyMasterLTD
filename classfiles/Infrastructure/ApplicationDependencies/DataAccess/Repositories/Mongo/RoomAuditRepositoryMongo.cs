using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Common;
using MongoDB.Driver;
using PropertyMaster.Application;
using PropertyMaster.Domain.Property;
using PropertyMaster.Application.Services;

namespace PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Mongo;

public class RoomAuditRepositoryMongo : RepositoryBaseMongo<RoomAudit, int>, IRoomAuditRepository
{
    public RoomAuditRepositoryMongo(IMongoDatabase database, IMapper mapper, ICounterService counterService)
        : base(database, mapper, MongoCollections.RoomAuditCollection, counterService)
    {
    }

    public async Task<List<RoomAudit>> GetAuditedRoomsByPropertyIdAsync(int propertyId)
    {
        var filter = Builders<RoomAudit>.Filter.Eq(r => r.PropertyId, propertyId);
        return await Collection.Find(filter).ToListAsync();
    }
}
