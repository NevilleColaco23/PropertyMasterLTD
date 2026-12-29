using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.UserAccessReport;
using PropertyMaster.Application.UserAccounts;

namespace PropertyMaster.Application.DataQueries
{
    /// <summary>The lists that the fields of the system admins' data are worked out with.</summary>
    [Flags]
    public enum AdminNeeds { None = 0, Hotels = 1, Accounts = 2, Menus = 4, SystemAdmins = 8, TwoStepLogins = 16 }

    /// <summary>One login: its name, and the address people can also sign in with.</summary>
    public sealed record AdminAccount(int Id, string UserName, string? Email);

    /// <summary>What was read for one request of a system admin. A list that was not needed is empty.</summary>
    public sealed record AdminLists
    {
        public static readonly AdminLists None = new();

        /// <summary>Every hotel in the system, by id, also deleted ones: old activity and old access can still point to them.</summary>
        public IReadOnlyDictionary<int, string> Hotels { get; init; } = new Dictionary<int, string>();
        public IReadOnlyList<AdminAccount> Accounts { get; init; } = Array.Empty<AdminAccount>();
        public IReadOnlyDictionary<int, string> Menus { get; init; } = new Dictionary<int, string>();
        public IReadOnlyCollection<int> SystemAdmins { get; init; } = Array.Empty<int>();
        public IReadOnlyCollection<int> TwoStepLogins { get; init; } = Array.Empty<int>();

        /// <summary>The moment "counts today" is about.</summary>
        public DateTime Now { get; init; } = DateTime.UnixEpoch;
    }

    public interface IAdminQueryData
    {
        /// <summary>Reads only what is asked for. Call it only for a user with <see cref="DataQueryCatalog.SystemAdminsOnly"/>.</summary>
        Task<AdminLists> ReadAsync(AdminNeeds needs, CancellationToken ct = default);
    }

    /// <summary>
    /// The lists come from the same places as the admin pages', so both say the same. The two-step logins are only the
    /// ids of the users who have it on: no query ever reads the collection with the keys.
    /// </summary>
    public class AdminQueryData : IAdminQueryData
    {
        private readonly IMongoDatabase _database;
        private readonly IUserAccessReportStore _access;
        private readonly ISystemAdminStore _admins;
        private readonly IUserAccountAdmin _accounts;
        private readonly TimeProvider _clock;

        public AdminQueryData(IMongoDatabase database, IUserAccessReportStore access, ISystemAdminStore admins, IUserAccountAdmin accounts, TimeProvider? clock = null)
            => (_database, _access, _admins, _accounts, _clock) = (database, access, admins, accounts, clock ?? TimeProvider.System);

        public async Task<AdminLists> ReadAsync(AdminNeeds needs, CancellationToken ct = default) => new()
        {
            Hotels = needs.HasFlag(AdminNeeds.Hotels) ? await Hotels(ct) : AdminLists.None.Hotels,
            Accounts = needs.HasFlag(AdminNeeds.Accounts) ? await Accounts(ct) : AdminLists.None.Accounts,
            Menus = needs.HasFlag(AdminNeeds.Menus)
                ? (await _access.MenusAsync(ct)).DistinctBy(m => m.Id).ToDictionary(m => m.Id, m => m.Label) : AdminLists.None.Menus,
            SystemAdmins = needs.HasFlag(AdminNeeds.SystemAdmins) ? (await _admins.AllAsync(ct)).Select(a => a.UserId).ToList() : AdminLists.None.SystemAdmins,
            TwoStepLogins = needs.HasFlag(AdminNeeds.TwoStepLogins) ? await _accounts.TwoFactorUserIdsAsync(ct) : AdminLists.None.TwoStepLogins,
            Now = _clock.GetUtcNow().UtcDateTime
        };

        private async Task<Dictionary<int, string>> Hotels(CancellationToken ct) =>
            (await All(MongoCollections.PropertyCollection, ct, "Name", "IsDeleted")).ToDictionary(d => d["_id"].ToInt32(), d =>
                (Text(d, "Name") ?? $"Property {d["_id"].ToInt32()}") + (d.TryGetValue("IsDeleted", out var gone) && gone == true ? " (deleted)" : ""));

        private async Task<List<AdminAccount>> Accounts(CancellationToken ct) =>
            (await All(MongoCollections.UsersCollection, ct, "UserName", "Email"))
                .Select(d => new AdminAccount(d["_id"].ToInt32(), Text(d, "UserName") ?? $"User {d["_id"].ToInt32()}", Text(d, "Email"))).ToList();

        private async Task<List<BsonDocument>> All(string collection, CancellationToken ct, params string[] fields)
        {
            var only = new BsonDocument(fields.Select(f => new BsonElement(f, 1)));
            using var cursor = await _database.GetCollection<BsonDocument>(collection).FindAsync(
                Builders<BsonDocument>.Filter.Empty, new FindOptions<BsonDocument> { Projection = only, MaxTime = DataQueryHandlers.MaxTime }, ct);
            return (await cursor.ToListAsync(ct)).Where(d => d["_id"].IsNumeric).ToList();
        }

        private static string? Text(BsonDocument d, string name) =>
            d.TryGetValue(name, out var v) && v.IsString && !string.IsNullOrWhiteSpace(v.AsString) ? v.AsString : null;
    }
}
