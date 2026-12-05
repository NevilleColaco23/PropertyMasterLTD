using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Common;
using MongoDB.Driver;
using PropertyMaster.Application;
using PropertyMaster.Domain.Property;
using PropertyMaster.Application.Services;

namespace PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Mongo;

public class PropertyAuditRepositoryMongo : RepositoryBaseMongo<PropertyAudit, int>, IPropertyAuditRepository
{
    public PropertyAuditRepositoryMongo(IMongoDatabase database, IMapper mapper, ICounterService counterService)
        : base(database, mapper, MongoCollections.PropertyAuditCollection, counterService)
    {
    }
}
