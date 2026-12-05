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
        public MenuRepositoryMongo(IMongoDatabase database, IMapper mapper, ICounterService counterService)
            : base(database, mapper, MongoCollections.MenuCollection, counterService)
        {
        }
    }
}