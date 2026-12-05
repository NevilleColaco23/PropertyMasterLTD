using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.StaffMaster
{
    /// <summary>The staff record linked to an app user: their real name and job, for showing people in the Team Feed.</summary>
    public sealed record StaffProfile(long StaffId, string FullName, string Position, string Department);

    public interface IStaffDirectory
    {
        /// <summary>The staff linked to the given users (users without a staff record are left out).</summary>
        Task<IReadOnlyDictionary<int, StaffProfile>> ForUsersAsync(IEnumerable<int> userIds, CancellationToken cancellationToken = default);
    }

    public class StaffDirectory : IStaffDirectory
    {
        private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;
        private readonly IMongoDatabase _db;

        public StaffDirectory(IMongoDatabase db) => _db = db;

        public async Task<IReadOnlyDictionary<int, StaffProfile>> ForUsersAsync(IEnumerable<int> userIds, CancellationToken cancellationToken = default)
        {
            var ids = userIds.Where(id => id > 0).Distinct().ToList();
            if (ids.Count == 0) return new Dictionary<int, StaffProfile>();

            var staff = await _db.GetCollection<BsonDocument>(MongoCollections.StaffCollection)
                .Find(F.In("userId", ids)).ToListAsync(cancellationToken);
            if (staff.Count == 0) return new Dictionary<int, StaffProfile>();

            async Task<Dictionary<int, string>> Names(StaffListKind kind, string field)
            {
                var wanted = staff.Select(s => StaffDoc.Int(s, field)).OfType<int>().Distinct().ToList();
                if (wanted.Count == 0) return new Dictionary<int, string>();
                return (await _db.GetCollection<BsonDocument>(StaffLists.Collection(kind)).Find(F.In("_id", wanted)).ToListAsync(cancellationToken))
                    .ToDictionary(d => d["_id"].ToInt32(), d => StaffDoc.Text(d, "name"));
            }
            var departments = await Names(StaffListKind.Departments, "departmentId");
            var positions = await Names(StaffListKind.Positions, "positionId");

            var result = new Dictionary<int, StaffProfile>();
            // An active record wins if a user was ever linked twice
            foreach (var s in staff.OrderBy(s => StaffDoc.IsActive(s) ? 1 : 0))
            {
                if (StaffDoc.Int(s, "userId") is not int userId) continue;
                result[userId] = new StaffProfile(StaffDoc.Id(s), StaffDoc.FullName(s),
                    StaffDoc.Int(s, "positionId") is int p ? positions.GetValueOrDefault(p, "") : "",
                    StaffDoc.Int(s, "departmentId") is int d ? departments.GetValueOrDefault(d, "") : "");
            }
            return result;
        }
    }
}
