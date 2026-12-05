using MongoDB.Driver;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Services;
using PropertyMaster.Application;
using PropertyMaster.Domain.Common.Menus;
using PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Common;

namespace PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Mongo
{
    internal class MenuPermissionRepositoryMongo : RepositoryBaseMongo<MenusPermissions, int>, IMenuPermissionRepository
    {
        public MenuPermissionRepositoryMongo(IMongoDatabase database, IMapper mapper, ICounterService counterService)
            : base(database, mapper, MongoCollections.MenuPermissionsCollection, counterService)
        {
        }
    }
}
