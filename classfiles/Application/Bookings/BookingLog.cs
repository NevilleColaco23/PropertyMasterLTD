namespace MyWarehouse.Application.Bookings
{
    /// <summary>
    /// The booking's "log" column: a plain array of readable lines, one per action on the booking, oldest first.
    /// e.g. "2026-11-29 22:19:33 UTC | Check-in | by user 19 | early, payment 3000".
    /// </summary>
    public static class BookingLog
    {
        /// <summary>Name of the field on the booking document.</summary>
        public const string Field = "log";

        public static string Entry(string action, int userId, string? detail = null, DateTime? at = null)
            => Entry(action, userId.ToString(), detail, at);

        public static string Entry(string action, string? user, string? detail = null, DateTime? at = null)
        {
            var line = $"{(at ?? DateTime.UtcNow):yyyy-MM-dd HH:mm:ss} UTC | {action}";
            if (!string.IsNullOrWhiteSpace(user)) line += $" | by user {user.Trim()}";
            if (!string.IsNullOrWhiteSpace(detail)) line += $" | {detail.Trim()}";
            return line;
        }
    }
}
