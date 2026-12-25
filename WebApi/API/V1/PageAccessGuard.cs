using System.Security.Claims;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.UserAccounts;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>The routes of the admin pages whose APIs check page access.</summary>
    public static class AppPages
    {
        /// <summary>Settings &gt; Menu Access Mapping (/propertyLanding/MenuAccessmapping).</summary>
        public const string MenuAccessMapping = "MenuAccessmapping";

        /// <summary>Property Master (/propertyLanding/property-master).</summary>
        public const string PropertyMaster = "property-master";

        /// <summary>Group Master (/propertyLanding/group-master).</summary>
        public const string GroupMaster = "group-master";
    }

    /// <summary>
    /// Who may use an admin page's API, decided on the server for every request:
    /// - never the guest demo login (the app hides these pages from it too),
    /// - always a system admin (the SystemAdmins store),
    /// - otherwise whatever Menu Access Mapping gives the signed-in user for the page's menu: "read" to view, "write" to change.
    /// </summary>
    public interface IPageAccessGuard
    {
        Task<PageAccess> ForAsync(ClaimsPrincipal user, int userId, string route, CancellationToken ct);
    }

    public class PageAccessGuard : IPageAccessGuard
    {
        private readonly IMenuPageAccess _menus;
        private readonly ISystemAdminStore _admins;

        public PageAccessGuard(IMenuPageAccess menus, ISystemAdminStore admins)
        {
            _menus = menus;
            _admins = admins;
        }

        public async Task<PageAccess> ForAsync(ClaimsPrincipal user, int userId, string route, CancellationToken ct)
        {
            if (user.IsDemoGuest() || userId <= 0)
                return PageAccess.None;
            if (await _admins.IsSystemAdminAsync(userId, ct))
                return PageAccess.Full;
            return await _menus.ForUser(userId, route, ct);
        }
    }
}
