using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.UserAccounts;

namespace PropertyMaster.Application.Bookings
{
    /// <summary>
    /// Who may change bookings, room blocks and quick guests: "write" on the Bookings Report menu (Menu Access Mapping),
    /// or a system admin. Which property they may change is checked separately. The demo guest is let through here: its
    /// menus are read-only, and it is limited to the demo property by its own checks.
    /// </summary>
    public interface IBookingWriteAccess
    {
        Task<bool> CanChangeAsync(int userId, bool isDemoGuest, CancellationToken ct = default);
    }

    public class BookingWriteAccess : IBookingWriteAccess
    {
        /// <summary>The Bookings Report's page (/propertyLanding/bookingsReport).</summary>
        public const string PageRoute = "bookingsReport";

        public const string RefusalMessage =
            "You can view bookings but not change them. Ask an administrator for write access to the Bookings Report.";

        private readonly IMenuPageAccess _pages;
        private readonly ISystemAdminStore _admins;

        public BookingWriteAccess(IMenuPageAccess pages, ISystemAdminStore admins)
        {
            _pages = pages;
            _admins = admins;
        }

        public async Task<bool> CanChangeAsync(int userId, bool isDemoGuest, CancellationToken ct = default)
        {
            if (isDemoGuest) return true;
            if (userId <= 0) return false;
            return await _admins.IsSystemAdminAsync(userId, ct) || (await _pages.ForUser(userId, PageRoute, ct)).CanEdit;
        }
    }
}
