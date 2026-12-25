using MongoDB.Driver;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Services;
using PropertyMaster.Application;
using PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Common;
using PropertyMaster.Domain.System_Related.System_Messages;
using MongoDB.Bson;

namespace PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Mongo
{
    public class SystemMessagesRepositoryMongo : RepositoryBaseMongo<SystemMessages, ObjectId>, ISystemMessagesRepository
    {
        public SystemMessagesRepositoryMongo(IMongoDatabase database, ICounterService counterService)
            : base(database, MongoCollections.SystemMessagesCollection, counterService)
        {
        }
    }
}
