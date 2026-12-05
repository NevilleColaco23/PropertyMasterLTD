using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.Bookings
{
    /// <summary>
    /// The booking's "log" column: a plain array of readable lines, one per action on the booking, oldest first.
    /// e.g. "2026-11-29 22:19:33 UTC | Check-in | by neville@example.com (user 19) | Price: (none) → 3000".
    /// </summary>
    public static class BookingLog
    {
        /// <summary>Name of the field on the booking document.</summary>
        public const string Field = "log";

        /// <summary>What is written when the user can't be worked out.</summary>
        public const string Unknown = "NA";

        /// <summary>
        /// userLabel is who did it, already formatted (see UserLabelAsync); null leaves the "by ..." part out.
        /// </summary>
        public static string Entry(string action, string? userLabel, string? detail = null, DateTime? at = null)
        {
            var line = $"{(at ?? DateTime.UtcNow):yyyy-MM-dd HH:mm:ss} UTC | {action}";
            if (!string.IsNullOrWhiteSpace(userLabel)) line += $" | by {userLabel.Trim()}";
            if (!string.IsNullOrWhiteSpace(detail)) line += $" | {detail.Trim()}";
            return line;
        }

        /// <summary>
        /// "Name (user 1)". When the name isn't known it reads "NA (user 1)", and when the user itself can't be
        /// worked out (no id) it is just "NA".
        /// </summary>
        public static string UserLabel(int userId, string? userName)
        {
            if (userId <= 0) return Unknown;
            return string.IsNullOrWhiteSpace(userName) ? $"{Unknown} (user {userId})" : $"{userName.Trim()} (user {userId})";
        }

        public static async Task<string> UserLabelAsync(IMongoDatabase database, string? userId, CancellationToken cancellationToken)
            => int.TryParse(userId, out var id) ? await UserLabelAsync(database, id, cancellationToken) : Unknown;

        /// <summary>Looks the user's name up in the Users collection; never fails the action it is logging.</summary>
        public static async Task<string> UserLabelAsync(IMongoDatabase database, int userId, CancellationToken cancellationToken)
        {
            if (userId <= 0) return Unknown;
            return UserLabel(userId, await UserNameAsync(database, userId, cancellationToken));
        }

        /// <summary>
        /// The user's UserName from the Users collection, or null when there is no such user (or the lookup fails:
        /// it never fails the action it is logging).
        /// </summary>
        public static async Task<string?> UserNameAsync(IMongoDatabase database, int userId, CancellationToken cancellationToken)
        {
            if (userId <= 0) return null;
            try
            {
                var user = await database.GetCollection<BsonDocument>(MongoCollections.UsersCollection)
                    .Find(Builders<BsonDocument>.Filter.Eq("_id", userId))
                    .Project(Builders<BsonDocument>.Projection.Include("UserName"))
                    .FirstOrDefaultAsync(cancellationToken);
                return user != null && user.TryGetValue("UserName", out var n) && n.IsString && !string.IsNullOrWhiteSpace(n.AsString)
                    ? n.AsString.Trim()
                    : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
