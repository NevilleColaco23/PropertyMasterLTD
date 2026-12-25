using Microsoft.AspNetCore.Identity;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;
using PropertyMaster.Application;
using PropertyMaster.Infrastructure.Models;

namespace PropertyMaster.Infrastructure.Authentication.TwoFactor;

/// <summary>A user's two-step login. Never send it to a client: it holds the encrypted key and the code hashes.</summary>
[BsonIgnoreExtraElements]
public class TwoFactorLogin
{
    [BsonId] public int UserId { get; set; }

    /// <summary>False while the user is still setting it up; the login doesn't ask for a code then.</summary>
    [BsonElement("enabled")] public bool Enabled { get; set; }
    [BsonElement("key")] public string Key { get; set; } = "";
    [BsonElement("setupUntil")] public DateTime? SetupUntil { get; set; }
    [BsonElement("enabledAt")] public DateTime? EnabledAt { get; set; }

    /// <summary>The time step of the last accepted app code: that code and older ones are refused.</summary>
    [BsonElement("lastStep")] public long LastStep { get; set; }
    [BsonElement("recoverySalt")] public string RecoverySalt { get; set; } = "";
    [BsonElement("recoveryHashes")] public List<string> RecoveryHashes { get; set; } = new();

    /// <summary>The latest login tickets that were used, so each works once.</summary>
    [BsonElement("usedTickets")] public List<string> UsedTickets { get; set; } = new();
}

/// <summary>One counted try of a code.</summary>
public sealed record CodeAttempt(int UserId, int FailedCount, DateTimeOffset? LockoutEnd);

public interface ITwoFactorStore
{
    Task<TwoFactorLogin?> GetAsync(int userId);
    Task<IReadOnlyCollection<int>> EnabledUserIdsAsync(CancellationToken ct = default);

    /// <summary>Stores a key that waits for its first code. False when two-step login is already on.</summary>
    Task<bool> SaveSetupAsync(TwoFactorLogin setup);

    /// <summary>Switches it on, if the setup is still the one with this key.</summary>
    Task<bool> EnableAsync(int userId, string key, long step, string salt, List<string> hashes, DateTime now);

    /// <summary>Uses up an app code, and the ticket if there is one. False when either was used already.</summary>
    Task<bool> UseStepAsync(int userId, string key, long step, string? ticketId);

    /// <summary>Uses up a recovery code, and the ticket if there is one. False when either was used already.</summary>
    Task<bool> UseRecoveryCodeAsync(int userId, string hash, string? ticketId);

    Task<bool> ReplaceRecoveryCodesAsync(int userId, string salt, List<string> hashes);

    /// <summary>False when it was not on.</summary>
    Task<bool> RemoveAsync(int userId);

    /// <summary>The stored key check, or null when there is none yet.</summary>
    Task<string?> KeyCheckAsync();

    /// <summary>Stores the key check if there is none, and returns the one that is stored.</summary>
    Task<string> AddKeyCheckAsync(string value);

    /// <summary>
    /// Counts a try BEFORE the code is looked at, in the same count as wrong passwords, so tries made at the same
    /// moment can't get past the limit. Null when the account is locked.
    /// </summary>
    Task<CodeAttempt?> StartAttemptAsync(int userId, LockoutOptions limits);

    /// <summary>True when this wrong code locked the account.</summary>
    Task<bool> FailAttemptAsync(CodeAttempt attempt, LockoutOptions limits);

    Task ClearAttemptsAsync(int userId);
}

public class MongoTwoFactorStore : ITwoFactorStore
{
    private const int KeptTickets = 50; // far more than can be used while a ticket is valid
    private const string KeyCheckId = "key-check";

    private readonly IMongoCollection<TwoFactorLogin> _logins;
    private readonly IMongoCollection<BsonDocument> _keyCheck;
    private readonly IMongoCollection<ApplicationUserIdentity> _users;

    private static FilterDefinitionBuilder<TwoFactorLogin> F => Builders<TwoFactorLogin>.Filter;
    private static UpdateDefinitionBuilder<TwoFactorLogin> U => Builders<TwoFactorLogin>.Update;

    public MongoTwoFactorStore(IMongoDatabase db)
    {
        _logins = db.GetCollection<TwoFactorLogin>(MongoCollections.TwoFactorLoginsCollection);
        _keyCheck = db.GetCollection<BsonDocument>(MongoCollections.TwoFactorKeyCheckCollection);
        _users = db.GetCollection<ApplicationUserIdentity>(MongoCollections.UsersCollection);
    }

    private static FilterDefinition<TwoFactorLogin> On(int userId) => F.Eq(l => l.UserId, userId) & F.Eq(l => l.Enabled, true);

    public async Task<TwoFactorLogin?> GetAsync(int userId) => await _logins.Find(F.Eq(l => l.UserId, userId)).FirstOrDefaultAsync();

    public async Task<IReadOnlyCollection<int>> EnabledUserIdsAsync(CancellationToken ct = default) =>
        await _logins.Find(F.Eq(l => l.Enabled, true)).Project(l => l.UserId).ToListAsync(ct);

    public async Task<bool> SaveSetupAsync(TwoFactorLogin setup)
    {
        try
        {
            await _logins.ReplaceOneAsync(F.Eq(l => l.UserId, setup.UserId) & F.Eq(l => l.Enabled, false), setup,
                new ReplaceOptions { IsUpsert = true });
            return true;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey) { return false; } // it is on
    }

    public async Task<bool> EnableAsync(int userId, string key, long step, string salt, List<string> hashes, DateTime now) =>
        (await _logins.UpdateOneAsync(F.Eq(l => l.UserId, userId) & F.Eq(l => l.Enabled, false) & F.Eq(l => l.Key, key),
            U.Set(l => l.Enabled, true).Set(l => l.EnabledAt, now).Set(l => l.SetupUntil, null).Set(l => l.LastStep, step)
                .Set(l => l.RecoverySalt, salt).Set(l => l.RecoveryHashes, hashes))).ModifiedCount == 1;

    private async Task<bool> UseAsync(FilterDefinition<TwoFactorLogin> code, UpdateDefinition<TwoFactorLogin> change, string? ticketId)
    {
        if (ticketId != null)
        {
            code &= F.Not(F.AnyEq(l => l.UsedTickets, ticketId));
            change = change.PushEach(l => l.UsedTickets, new[] { ticketId }, slice: -KeptTickets);
        }
        return (await _logins.UpdateOneAsync(code, change)).ModifiedCount == 1;
    }

    public Task<bool> UseStepAsync(int userId, string key, long step, string? ticketId) =>
        UseAsync(On(userId) & F.Eq(l => l.Key, key) & F.Lt(l => l.LastStep, step), U.Set(l => l.LastStep, step), ticketId);

    public Task<bool> UseRecoveryCodeAsync(int userId, string hash, string? ticketId) =>
        UseAsync(On(userId) & F.AnyEq(l => l.RecoveryHashes, hash), U.Pull(l => l.RecoveryHashes, hash), ticketId);

    public async Task<bool> ReplaceRecoveryCodesAsync(int userId, string salt, List<string> hashes) =>
        (await _logins.UpdateOneAsync(On(userId), U.Set(l => l.RecoverySalt, salt).Set(l => l.RecoveryHashes, hashes))).ModifiedCount == 1;

    public async Task<bool> RemoveAsync(int userId) => (await _logins.DeleteOneAsync(On(userId))).DeletedCount == 1;

    public async Task<string?> KeyCheckAsync() =>
        (await _keyCheck.Find(Builders<BsonDocument>.Filter.Eq("_id", KeyCheckId)).FirstOrDefaultAsync())?["value"].AsString;

    public async Task<string> AddKeyCheckAsync(string value)
    {
        try
        {
            await _keyCheck.InsertOneAsync(new BsonDocument { { "_id", KeyCheckId }, { "value", value } });
            return value;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return await KeyCheckAsync() ?? "";
        }
    }

    public async Task<CodeAttempt?> StartAttemptAsync(int userId, LockoutOptions limits)
    {
        var user = await _users.FindOneAndUpdateAsync<ApplicationUserIdentity>(u => u.Id == userId,
            Builders<ApplicationUserIdentity>.Update.Inc(u => u.AccessFailedCount, 1),
            new FindOneAndUpdateOptions<ApplicationUserIdentity> { ReturnDocument = ReturnDocument.After });
        if (user == null || user.LockoutEnd > DateTimeOffset.UtcNow) return null;

        var attempt = new CodeAttempt(userId, user.AccessFailedCount, user.LockoutEnd);
        if (attempt.FailedCount <= limits.MaxFailedAccessAttempts) return attempt;

        await FailAttemptAsync(attempt, limits);
        return null;
    }

    public async Task<bool> FailAttemptAsync(CodeAttempt attempt, LockoutOptions limits)
    {
        if (attempt.FailedCount < limits.MaxFailedAccessAttempts) return false;

        // Only over the lock that was read: never shortens a deactivation made at the same moment
        await _users.UpdateOneAsync(
            Builders<ApplicationUserIdentity>.Filter.Eq(u => u.Id, attempt.UserId)
                & Builders<ApplicationUserIdentity>.Filter.Eq(u => u.LockoutEnd, attempt.LockoutEnd),
            Builders<ApplicationUserIdentity>.Update
                .Set(u => u.LockoutEnabled, true)
                .Set(u => u.LockoutEnd, DateTimeOffset.UtcNow.Add(limits.DefaultLockoutTimeSpan))
                .Set(u => u.AccessFailedCount, 0));
        return true;
    }

    public Task ClearAttemptsAsync(int userId) => _users.UpdateOneAsync(u => u.Id == userId,
        Builders<ApplicationUserIdentity>.Update.Set(u => u.AccessFailedCount, 0));
}
