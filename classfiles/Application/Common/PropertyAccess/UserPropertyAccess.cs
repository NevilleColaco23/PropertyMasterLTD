using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.Common.PropertyAccess
{
    /// <summary>
    /// The properties a user may work with: the active entries of their PropertyAccessList (Users collection).
    /// Always read from the database, never taken from what the client sends.
    /// </summary>
    public static class UserPropertyAccess
    {
        public static IReadOnlyList<int> PropertyIdsOf(BsonDocument? user) =>
            user != null && user.TryGetValue("PropertyAccessList", out var list) && list.IsBsonArray
                ? list.AsBsonArray.OfType<BsonDocument>()
                    .Where(p => p.TryGetValue("IsActive", out var on) && on.IsBoolean && on.AsBoolean
                                && p.TryGetValue("Id", out var id) && id.IsNumeric)
                    .Select(p => p["Id"].ToInt32()).Distinct().ToList()
                : new List<int>();

        public static async Task<IReadOnlyList<int>> ForUserAsync(IMongoDatabase db, int userId, CancellationToken ct)
        {
            if (userId == 0) return Array.Empty<int>();
            var user = await db.GetCollection<BsonDocument>(MongoCollections.UsersCollection)
                .Find(Builders<BsonDocument>.Filter.Eq("_id", userId)).FirstOrDefaultAsync(ct);
            return PropertyIdsOf(user);
        }
    }
}
