using MongoDB.Driver;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Services;
using PropertyMaster.Application;
using PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Common;
using PropertyMaster.Domain.Common.Menus;

namespace PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Mongo
{
    internal class MenuRepositoryMongo : RepositoryBaseMongo<Menus, int>, IMenuRepository
    {
        public MenuRepositoryMongo(IMongoDatabase database, ICounterService counterService)
            : base(database, MongoCollections.MenuCollection, counterService)
        {
        }
    }
}