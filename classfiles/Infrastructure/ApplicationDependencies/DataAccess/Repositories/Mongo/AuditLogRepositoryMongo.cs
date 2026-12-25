using MongoDB.Driver;
using PropertyMaster.Application;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Services;
using PropertyMaster.Domain.Common.Audit;
using PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Common;

namespace PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Mongo
{
    internal class AuditLogRepositoryMongo : RepositoryBaseMongo<AuditLog, int>, IAuditLogRepository
    {
        public AuditLogRepositoryMongo(IMongoDatabase database, ICounterService counterService)
            : base(database, MongoCollections.AuditLogsCollection, counterService)
        {
        }
    }
}
