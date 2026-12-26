using PropertyMaster.Application.Common.MenuPermissions;

namespace PropertyMaster.Application.DataQueries
{
    public interface IDataQueryAccess
    {
        /// <summary>Which of the pages the user may view, read from the database on each call.</summary>
        Task<IReadOnlyCollection<string>> ViewablePages(int userId, bool isDemoGuest, IEnumerable<string> pages, CancellationToken ct = default);
    }

    /// <summary>
    /// Menu Access Mapping decides, with no bypass for system admins (as Guest Master). The demo guest login may use
    /// every data set; the caller limits it to the demo property.
    /// </summary>
    public class DataQueryAccess : IDataQueryAccess
    {
        private readonly IMenuPageAccess _pages;

        public DataQueryAccess(IMenuPageAccess pages) => _pages = pages;

        public async Task<IReadOnlyCollection<string>> ViewablePages(int userId, bool isDemoGuest, IEnumerable<string> pages, CancellationToken ct = default)
        {
            var viewable = new HashSet<string>();
            foreach (var page in pages.Distinct())
                if (isDemoGuest || (await _pages.ForUser(userId, page, ct)).CanView) viewable.Add(page);
            return viewable;
        }
    }
}
