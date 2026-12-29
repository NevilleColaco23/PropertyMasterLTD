using Microsoft.Extensions.Logging;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.StaffMaster;
using PropertyMaster.Application.UserAccounts;

namespace PropertyMaster.Application.DataQueries
{
    public interface IDataQueryAccess
    {
        /// <summary>Which of the pages the user may view, read from the database on each call.</summary>
        Task<IReadOnlyCollection<string>> ViewablePages(int userId, bool isDemoGuest, IEnumerable<string> pages, CancellationToken ct = default);
    }

    /// <summary>
    /// Menu Access Mapping decides, with no bypass for system admins (as Guest Master). The demo guest login may use
    /// every data set about hotels; the caller limits it to the demo property, and it never gets
    /// <see cref="DataQueryCatalog.NotTheDemoGuest"/>. Staff follow the rule of Staff Master itself.
    /// <see cref="DataQueryCatalog.SystemAdminsOnly"/> follows the check of the admin pages (UserAccountsController,
    /// AccessReportController): in the SystemAdmins collection, and never the demo guest.
    /// </summary>
    public class DataQueryAccess : IDataQueryAccess
    {
        private readonly IMenuPageAccess _pages;
        private readonly IStaffMasterAccess _staff;
        private readonly ISystemAdminStore _admins;
        private readonly ILogger<DataQueryAccess> _log;

        public DataQueryAccess(IMenuPageAccess pages, IStaffMasterAccess staff, ISystemAdminStore admins, ILogger<DataQueryAccess> log)
            => (_pages, _staff, _admins, _log) = (pages, staff, admins, log);

        public async Task<IReadOnlyCollection<string>> ViewablePages(int userId, bool isDemoGuest, IEnumerable<string> pages, CancellationToken ct = default)
        {
            var viewable = new HashSet<string>();
            foreach (var page in pages.Distinct())
                if (await CanView(userId, isDemoGuest, page, ct)) viewable.Add(page);
            return viewable;
        }

        private async Task<bool> CanView(int userId, bool isDemoGuest, string page, CancellationToken ct) => page switch
        {
            // Before the demo guest's general right
            DataQueryCatalog.SystemAdminsOnly => !isDemoGuest && await IsSystemAdmin(userId, ct),
            DataQueryCatalog.NotTheDemoGuest => !isDemoGuest,
            _ when isDemoGuest => true,
            DataQueryCatalog.StaffPage => (await _staff.ForUser(userId, ct)).CanView,
            _ => (await _pages.ForUser(userId, page, ct)).CanView
        };

        /// <summary>An error of the check means no: the data is refused, and the rest of the page still works.</summary>
        private async Task<bool> IsSystemAdmin(int userId, CancellationToken ct)
        {
            try
            {
                return await _admins.IsSystemAdminAsync(userId, ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                _log.LogWarning(e, "The system admin right of user {UserId} could not be checked, so the data of system admins is refused", userId);
                return false;
            }
        }
    }
}
