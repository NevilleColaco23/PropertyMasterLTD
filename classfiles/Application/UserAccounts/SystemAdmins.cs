using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.UserAccounts;

/// <summary>One system admin: who, and who made them one and when.</summary>
public sealed record SystemAdminEntry(int UserId, DateTime GrantedAt, int GrantedBy, string? Note);

/// <summary>
/// Who is a system admin. Kept in its own collection (SystemAdmins, one document per admin, _id = user id) rather than
/// as a flag on the user: Identity rewrites the whole Users document on every save and would drop a field it does not
/// know, and nothing but this store (the User Account Master screen, or a mongo script for the first admin) writes
/// here. Menu Access Mapping cannot make anyone a system admin.
/// </summary>
public interface ISystemAdminStore
{
    Task<bool> IsSystemAdminAsync(int userId, CancellationToken ct = default);

    Task<IReadOnlyList<SystemAdminEntry>> AllAsync(CancellationToken ct = default);

    /// <summary>Makes the user a system admin. Does nothing if they already are.</summary>
    Task GrantAsync(int userId, int grantedBy, string? note = null, CancellationToken ct = default);

    Task RevokeAsync(int userId, CancellationToken ct = default);
}

public class MongoSystemAdminStore : ISystemAdminStore
{
    private readonly IMongoCollection<BsonDocument> _admins;

    public MongoSystemAdminStore(IMongoDatabase db) =>
        _admins = db.GetCollection<BsonDocument>(MongoCollections.SystemAdminsCollection);

    public async Task<bool> IsSystemAdminAsync(int userId, CancellationToken ct = default) =>
        userId > 0 && await _admins.Find(Builders<BsonDocument>.Filter.Eq("_id", userId)).Limit(1).CountDocumentsAsync(ct) > 0;

    public async Task<IReadOnlyList<SystemAdminEntry>> AllAsync(CancellationToken ct = default) =>
        (await _admins.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(ct))
            .Where(d => d["_id"].IsNumeric)
            .Select(d => new SystemAdminEntry(
                d["_id"].ToInt32(),
                d.TryGetValue("grantedAt", out var at) && at.IsValidDateTime ? at.ToUniversalTime() : DateTime.MinValue,
                d.TryGetValue("grantedBy", out var by) && by.IsNumeric ? by.ToInt32() : 0,
                d.TryGetValue("note", out var n) && n.IsString ? n.AsString : null))
            .ToList();

    public Task GrantAsync(int userId, int grantedBy, string? note = null, CancellationToken ct = default) =>
        _admins.UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", userId),
            Builders<BsonDocument>.Update
                .SetOnInsert("grantedAt", DateTime.UtcNow)
                .SetOnInsert("grantedBy", grantedBy)
                .SetOnInsert("note", note == null ? BsonNull.Value : (BsonValue)note),
            new UpdateOptions { IsUpsert = true }, ct);

    public Task RevokeAsync(int userId, CancellationToken ct = default) =>
        _admins.DeleteOneAsync(Builders<BsonDocument>.Filter.Eq("_id", userId), ct);
}

/// <summary>Menus only system admins see, whatever Menu Access Mapping says (matched on the menu's path).</summary>
public static class SystemAdminMenus
{
    public const string UserAccountMasterPath = "/propertyLanding/user-accounts";

    public const string AdminSettingsPath = "/propertyLanding/admin-settings";

    public const string AccessReportPath = "/propertyLanding/access-report";

    public const string UserAccessReportPath = "/propertyLanding/user-access-report";

    public static readonly IReadOnlySet<string> Paths =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            UserAccountMasterPath, UserAccountMasterPath.TrimStart('/'),
            AdminSettingsPath, AdminSettingsPath.TrimStart('/'),
            AccessReportPath, AccessReportPath.TrimStart('/'),
            UserAccessReportPath, UserAccessReportPath.TrimStart('/')
        };

    public static bool IsAdminOnly(string? path) => !string.IsNullOrWhiteSpace(path) && Paths.Contains(path.Trim());
}
