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
        public MenuPermissionRepositoryMongo(IMongoDatabase database, ICounterService counterService)
            : base(database, MongoCollections.MenuPermissionsCollection, counterService)
        {
        }
    }
}
