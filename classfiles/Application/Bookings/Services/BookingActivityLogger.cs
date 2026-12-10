using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.UserActivity;

namespace PropertyMaster.Application.Bookings.Services
{
    /// <summary>
    /// Logs booking create, move, date change and cancel (and their failures) with booking-specific messages.
    /// These are the only activity-log records for those four actions: their endpoints carry no activity-log
    /// attribute, so the action filter doesn't log them a second time. Records are written through
    /// <see cref="IActivityLogWriter"/>, which adds the IP address, user agent and session.
    /// </summary>
    public class BookingActivityLogger
    {
        /// <summary>Written when the user can't be worked out.</summary>
        public const string UnknownUser = "Unknown User";

        /// <summary>The module the records are filed under (what the action filter used for these endpoints).</summary>
        public const string Module = "Bookings";

        private readonly IMongoDatabase _database;
        private readonly IActivityLogWriter _writer;

        public BookingActivityLogger(IMongoDatabase database, IActivityLogWriter writer)
        {
            _database = database;
            _writer = writer;
        }

        /// <summary>
        /// Logs a booking move operation
        /// </summary>
        public async Task LogBookingMove(
            string bookingId,
            string oldRoomNumber,
            string newRoomNumber,
            int userId,
            string? username = null,
            bool isSuccess = true,
            string? errorMessage = null,
            int? propertyId = null,
            long? durationMs = null)
        {
            await SaveActivityLog(userId, username, bookingId, (name, booking) => new UserActivityLog
            {
                UserId = userId,
                Username = name,
                ActivityType = ActivityType.Update,
                EntityType = "Booking",
                EntityId = null, // BookingId is string, not int
                Action = $"Moved booking {bookingId}",
                DisplayMessage = $"{name} moved {booking} from Room {oldRoomNumber} to Room {newRoomNumber}",
                Metadata = new Dictionary<string, object>
                {
                    { "BookingId", bookingId },
                    { "OldRoomNumber", oldRoomNumber },
                    { "NewRoomNumber", newRoomNumber },
                    { "OperationType", "BookingMove" },
                    { ActivityDetails.ChangesKey, $"Room: {oldRoomNumber} → {newRoomNumber}" }
                },
                IsSuccess = isSuccess,
                ErrorMessage = errorMessage,
                PropertyId = propertyId,
                DurationMs = durationMs
            });
        }

        /// <summary>
        /// Logs a booking creation operation
        /// </summary>
        public async Task LogBookingCreation(
            string bookingId,
            string roomNumber,
            DateTime checkInDate,
            DateTime checkOutDate,
            int userId,
            string? username = null,
            bool isSuccess = true,
            string? errorMessage = null,
            int? propertyId = null,
            long? durationMs = null)
        {
            await SaveActivityLog(userId, username, bookingId, (name, booking) => new UserActivityLog
            {
                UserId = userId,
                Username = name,
                ActivityType = ActivityType.Create,
                EntityType = "Booking",
                EntityId = null,
                Action = $"Created booking {bookingId}",
                DisplayMessage = $"{name} created {booking} for Room {roomNumber} ({checkInDate:MMM dd} - {checkOutDate:MMM dd})",
                Metadata = new Dictionary<string, object>
                {
                    { "BookingId", bookingId },
                    { "RoomNumber", roomNumber },
                    { "OperationType", "BookingCreate" }
                },
                IsSuccess = isSuccess,
                ErrorMessage = errorMessage,
                PropertyId = propertyId,
                DurationMs = durationMs
            });
        }

        /// <summary>
        /// Logs booking date update operation
        /// </summary>
        public async Task LogBookingDateUpdate(
            string bookingId,
            DateTime oldCheckIn,
            DateTime oldCheckOut,
            DateTime newCheckIn,
            DateTime newCheckOut,
            decimal oldPrice,
            decimal newPrice,
            int userId,
            string? username = null,
            bool isSuccess = true,
            string? errorMessage = null,
            int? propertyId = null,
            long? durationMs = null)
        {
            await SaveActivityLog(userId, username, bookingId, (name, booking) => new UserActivityLog
            {
                UserId = userId,
                Username = name,
                ActivityType = ActivityType.Update,
                EntityType = "Booking",
                EntityId = null,
                Action = $"Updated dates for booking {bookingId}",
                DisplayMessage = $"{name} changed {booking} dates from {oldCheckIn:MMM dd} - {oldCheckOut:MMM dd} to {newCheckIn:MMM dd} - {newCheckOut:MMM dd}",
                Metadata = new Dictionary<string, object>
                {
                    { "BookingId", bookingId },
                    { "OldCheckInDate", oldCheckIn.ToString("yyyy-MM-dd") },
                    { "OldCheckOutDate", oldCheckOut.ToString("yyyy-MM-dd") },
                    { "NewCheckInDate", newCheckIn.ToString("yyyy-MM-dd") },
                    { "NewCheckOutDate", newCheckOut.ToString("yyyy-MM-dd") },
                    { "OldPrice", oldPrice },
                    { "NewPrice", newPrice },
                    { "PriceDifference", newPrice - oldPrice },
                    { "OperationType", "BookingDateUpdate" },
                    { ActivityDetails.ChangesKey, BookingChanges.Describe(
                        new Dictionary<string, object?> { ["checkInDate"] = Day(oldCheckIn), ["checkOutDate"] = Day(oldCheckOut), ["totalPrice"] = oldPrice },
                        new Dictionary<string, object?> { ["checkInDate"] = Day(newCheckIn), ["checkOutDate"] = Day(newCheckOut), ["totalPrice"] = newPrice }) }
                },
                IsSuccess = isSuccess,
                ErrorMessage = errorMessage,
                PropertyId = propertyId,
                DurationMs = durationMs
            });
        }

        /// <summary>
        /// Logs booking cancellation
        /// </summary>
        public async Task LogBookingCancellation(
            string bookingId,
            string roomNumber,
            DateTime checkInDate,
            DateTime checkOutDate,
            string? cancellationReason,
            int userId,
            string? username = null,
            bool isSuccess = true,
            string? errorMessage = null,
            int? propertyId = null,
            long? durationMs = null)
        {
            await SaveActivityLog(userId, username, bookingId, (name, booking) => new UserActivityLog
            {
                UserId = userId,
                Username = name,
                ActivityType = ActivityType.Delete, // Cancellation is a soft delete
                EntityType = "Booking",
                EntityId = null,
                Action = $"Cancelled booking {bookingId}",
                DisplayMessage = $"{name} cancelled {booking} for Room {roomNumber} ({checkInDate:MMM dd} - {checkOutDate:MMM dd})",
                Metadata = new Dictionary<string, object>
                {
                    { "BookingId", bookingId },
                    { "RoomNumber", roomNumber },
                    { "CheckInDate", checkInDate.ToString("yyyy-MM-dd") },
                    { "CheckOutDate", checkOutDate.ToString("yyyy-MM-dd") },
                    { "CancellationReason", cancellationReason ?? "No reason provided" },
                    { "OperationType", "BookingCancellation" },
                    { ActivityDetails.ChangesKey, string.IsNullOrWhiteSpace(cancellationReason)
                        ? "Status: cancelled"
                        : $"Status: cancelled; Reason: {cancellationReason.Trim()}" }
                },
                IsSuccess = isSuccess,
                ErrorMessage = errorMessage,
                PropertyId = propertyId,
                DurationMs = durationMs
            });
        }

        /// <summary>
        /// Logs a failed booking operation (for error tracking)
        /// </summary>
        public async Task LogFailedOperation(
            string operationType,
            string bookingId,
            string errorMessage,
            string? stackTrace,
            int userId,
            string? username = null,
            int? propertyId = null,
            long? durationMs = null)
        {
            await SaveActivityLog(userId, username, bookingId, (name, booking) => new UserActivityLog
            {
                UserId = userId,
                Username = name,
                ActivityType = ActivityType.Update,
                EntityType = "Booking",
                EntityId = null,
                Action = $"Failed {operationType}",
                DisplayMessage = $"{name} attempted {operationType} on {booking} but it failed",
                Metadata = new Dictionary<string, object>
                {
                    { "BookingId", bookingId },
                    { "OperationType", operationType },
                    { "FailureReason", errorMessage }
                },
                IsSuccess = false,
                ErrorMessage = errorMessage,
                StackTrace = stackTrace,
                PropertyId = propertyId,
                DurationMs = durationMs
            });
        }

        /// <summary>
        /// Saves the activity log through the shared writer. Never throws: a log that can't be written must not
        /// fail the booking (the handlers call this inside their try block).
        /// </summary>
        private async Task SaveActivityLog(int userId, string? username, string bookingId, Func<string, string, UserActivityLog> build)
        {
            try
            {
                // Callers pass the user id; the name is looked up the same way as for the booking's log column,
                // before the message is built, so the message starts with it
                var name = string.IsNullOrWhiteSpace(username)
                    ? await UserNameOrUnknownAsync(userId)
                    : username;

                // "booking K7Q2M9XP4A (John Smith)": the id alone means nothing to staff
                var booking = BookingActivity.Target(bookingId, await GuestNameOrNullAsync(bookingId), roomNumber: null);

                var activityLog = build(name, booking);
                activityLog.Metadata ??= new Dictionary<string, object>();
                activityLog.Metadata[ActivityDetails.EntityRefKey] = bookingId;
                activityLog.Module = Module;
                activityLog.Origin = "Server";
                activityLog.Timestamp = DateTime.UtcNow;

                await _writer.WriteAsync(activityLog);
            }
            catch (Exception ex)
            {
                // Don't throw - logging failures should not break the main operation
                Console.Error.WriteLine($"BookingActivityLogger: failed to log activity: {ex}");
            }
        }

        /// <summary>
        /// A booking date as the calendar day it names. Dates from a request have no time zone, and
        /// BookingChanges would otherwise read them as server-local time and could show the day before.
        /// </summary>
        private static DateTime Day(DateTime date)
            => date.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(date, DateTimeKind.Utc) : date;

        /// <summary>The booking's guest's name, or null (no booking, no guest, or the lookup failed).</summary>
        private async Task<string?> GuestNameOrNullAsync(string bookingId)
        {
            try
            {
                var booking = await _database.GetCollection<BsonDocument>(MongoCollections.BookingsCollection)
                    .Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId))
                    .FirstOrDefaultAsync();
                return booking == null ? null : await BookingActivity.GuestNameAsync(_database, booking, CancellationToken.None);
            }
            catch
            {
                return null; // the record is still written, just without the guest's name
            }
        }

        private async Task<string> UserNameOrUnknownAsync(int userId)
        {
            try
            {
                return await BookingLog.UserNameAsync(_database, userId, CancellationToken.None) ?? UnknownUser;
            }
            catch
            {
                return UnknownUser; // a failed name lookup still leaves a record
            }
        }
    }
}
