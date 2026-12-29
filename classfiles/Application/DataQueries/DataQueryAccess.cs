using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.StaffMaster;

namespace PropertyMaster.Application.DataQueries
{
    public interface IDataQueryAccess
    {
        /// <summary>Which of the pages the user may view, read from the database on each call.</summary>
        Task<IReadOnlyCollection<string>> ViewablePages(int userId, bool isDemoGuest, IEnumerable<string> pages, CancellationToken ct = default);
    }

    /// <summary>
    /// Menu Access Mapping decides, with no bypass for system admins (as Guest Master). The demo guest login may use
    /// every data set; the caller limits it to the demo property, and it never gets <see cref="DataQueryCatalog.NotTheDemoGuest"/>.
    /// Staff follow the rule of Staff Master itself.
    /// </summary>
    public class DataQueryAccess : IDataQueryAccess
    {
        private readonly IMenuPageAccess _pages;

        private readonly IStaffMasterAccess _staff;

        public DataQueryAccess(IMenuPageAccess pages, IStaffMasterAccess staff) => (_pages, _staff) = (pages, staff);

        public async Task<IReadOnlyCollection<string>> ViewablePages(int userId, bool isDemoGuest, IEnumerable<string> pages, CancellationToken ct = default)
        {
            var viewable = new HashSet<string>();
            foreach (var page in pages.Distinct())
                if (await CanView(userId, isDemoGuest, page, ct)) viewable.Add(page);
            return viewable;
        }

        private async Task<bool> CanView(int userId, bool isDemoGuest, string page, CancellationToken ct) => page switch
        {
            DataQueryCatalog.NotTheDemoGuest => !isDemoGuest,
            _ when isDemoGuest => true,
            DataQueryCatalog.StaffPage => (await _staff.ForUser(userId, ct)).CanView,
            _ => (await _pages.ForUser(userId, page, ct)).CanView
        };
    }
}
