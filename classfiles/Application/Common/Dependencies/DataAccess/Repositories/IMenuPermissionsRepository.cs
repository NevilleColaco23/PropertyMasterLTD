using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;

namespace PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories
{
    public interface IMenuPermissionRepository : IRepository<PropertyMaster.Domain.Common.Menus.MenusPermissions, int>
    {
    }
}
