using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.AdminSettings;

namespace PropertyMaster.Application.Assistant;

/// <summary>Who is talking to the assistant. The demo guest login is ONE shared account (UserId is that account's id).</summary>
public sealed record AssistantCaller(int UserId, bool IsDemoGuest);

/// <summary>
/// The signed-in caller and the properties they may work with, decided on the server. Implemented in the API
/// (it knows the token and the property scope); the assistant's code never reads either from the client.
/// </summary>
public interface IAssistantCallerContext
{
    AssistantCaller Caller { get; }

    /// <summary>The properties the caller may read and change: their own, or only the demo property for the demo guest.</summary>
    Task<IReadOnlyList<int>> AllowedPropertyIdsAsync(CancellationToken ct = default);
}

public enum AssistantAccessStatus
{
    Allowed,
    /// <summary>The master switch is off.</summary>
    Disabled,
    /// <summary>The demo guest may not use the assistant (its switch is off).</summary>
    GuestDisabled,
    /// <summary>The user has no assistant access (flag off or never set).</summary>
    NotEnabled,
    /// <summary>The user's AssistantEnabledUntil date has passed.</summary>
    Expired,
    /// <summary>The user used today's messages.</summary>
    LimitReached,
    /// <summary>The demo guest's shared messages for today (all visitors together) are used up.</summary>
    GuestLimitReached
}

public sealed record AssistantAccessResult(AssistantAccessStatus Status, int Limit, int Used)
{
    public bool IsAllowed => Status == AssistantAccessStatus.Allowed;
    public int Remaining => Math.Max(0, Limit - Used);
    public bool IsLimit => Status is AssistantAccessStatus.LimitReached or AssistantAccessStatus.GuestLimitReached;
}

/// <summary>
/// Decides whether a caller may send the assistant a message right now. Only reads; counting a message is
/// <see cref="IAssistantUsageStore.TryConsumeAsync"/>.
/// </summary>
public interface IAssistantAccessPolicy
{
    Task<AssistantAccessResult> CheckAsync(AssistantCaller caller, CancellationToken ct = default);
}

public class AssistantAccessPolicy : IAssistantAccessPolicy
{
    private readonly IAppSettings _settings;
    private readonly IAssistantAccessStore _access;
    private readonly IAssistantUsageStore _usage;
    private readonly TimeProvider _clock;

    public AssistantAccessPolicy(IAppSettings settings, IAssistantAccessStore access, IAssistantUsageStore usage, TimeProvider clock)
    {
        _settings = settings;
        _access = access;
        _usage = usage;
        _clock = clock;
    }

    public async Task<AssistantAccessResult> CheckAsync(AssistantCaller caller, CancellationToken ct = default)
    {
        // 1. Master switch: when off, nobody can use the assistant.
        if (!await _settings.IsEnabledAsync(AppSettingKeys.AssistantEnabled, ct))
            return new AssistantAccessResult(AssistantAccessStatus.Disabled, 0, 0);

        var now = _clock.GetUtcNow().UtcDateTime;
        var day = DateOnly.FromDateTime(now);

        // 2. The demo guest login is one shared account: its own switch, and ONE daily total for all visitors.
        if (caller.IsDemoGuest)
        {
            if (!await _settings.IsEnabledAsync(AppSettingKeys.AssistantGuestEnabled, ct))
                return new AssistantAccessResult(AssistantAccessStatus.GuestDisabled, 0, 0);

            var guestLimit = await _settings.GetIntAsync(AppSettingKeys.AssistantGuestDailyLimit, ct);
            var guestUsed = await _usage.GetAsync(AssistantUsageKey.Guest, day, ct);
            return new AssistantAccessResult(guestUsed >= guestLimit ? AssistantAccessStatus.GuestLimitReached : AssistantAccessStatus.Allowed, guestLimit, guestUsed);
        }

        // 3. A real user: an admin must have enabled them, and not for ever if an end date is set.
        var access = caller.UserId > 0 ? await _access.GetAsync(caller.UserId, ct) : null;
        if (access is not { Enabled: true })
            return new AssistantAccessResult(AssistantAccessStatus.NotEnabled, 0, 0);
        // The end date is the last day the user may use the assistant (the whole of that day, UTC)
        if (access.EnabledUntil is DateTime until && now >= until.Date.AddDays(1))
            return new AssistantAccessResult(AssistantAccessStatus.Expired, 0, 0);

        var limit = access.DailyLimit ?? await _settings.GetIntAsync(AppSettingKeys.AssistantUserDailyLimit, ct);
        var used = await _usage.GetAsync(AssistantUsageKey.ForUser(caller.UserId), day, ct);
        return new AssistantAccessResult(used >= limit ? AssistantAccessStatus.LimitReached : AssistantAccessStatus.Allowed, limit, used);
    }
}

/// <summary>Which daily counter a caller's messages are added to.</summary>
public static class AssistantUsageKey
{
    /// <summary>The one counter shared by every visitor of the demo guest login.</summary>
    public const string Guest = "guest";

    public static string ForUser(int userId) => $"user:{userId}";

    public static string For(AssistantCaller caller) => caller.IsDemoGuest ? Guest : ForUser(caller.UserId);
}

// ----- Stores -----

/// <summary>One user's assistant access, set by an admin. DailyLimit null = use the Admin Settings default.</summary>
public sealed record AssistantUserAccess(int UserId, bool Enabled, DateTime? EnabledUntil, int? DailyLimit);

/// <summary>
/// Per-user assistant access. Kept in its own collection (AssistantAccess, _id = user id) and not on the Identity user,
/// because Identity rewrites the whole user document on every save and would drop a field it does not know.
/// </summary>
public interface IAssistantAccessStore
{
    Task<AssistantUserAccess?> GetAsync(int userId, CancellationToken ct = default);

    Task<IReadOnlyList<AssistantUserAccess>> AllAsync(CancellationToken ct = default);

    Task SetAsync(AssistantUserAccess access, int changedBy, CancellationToken ct = default);
}

public class MongoAssistantAccessStore : IAssistantAccessStore
{
    private readonly IMongoCollection<BsonDocument> _col;

    public MongoAssistantAccessStore(IMongoDatabase db) =>
        _col = db.GetCollection<BsonDocument>(MongoCollections.AssistantAccessCollection);

    public async Task<AssistantUserAccess?> GetAsync(int userId, CancellationToken ct = default)
    {
        var doc = await _col.Find(Builders<BsonDocument>.Filter.Eq("_id", userId)).FirstOrDefaultAsync(ct);
        return doc == null ? null : From(doc);
    }

    public async Task<IReadOnlyList<AssistantUserAccess>> AllAsync(CancellationToken ct = default) =>
        (await _col.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(ct))
            .Where(d => d["_id"].IsNumeric).Select(From).ToList();

    public Task SetAsync(AssistantUserAccess access, int changedBy, CancellationToken ct = default)
    {
        var u = Builders<BsonDocument>.Update;
        var update = u.Set("enabled", access.Enabled)
            .Set("updatedAt", DateTime.UtcNow)
            .Set("updatedBy", changedBy);
        update = access.EnabledUntil is DateTime until
            ? update.Set("enabledUntil", DateTime.SpecifyKind(until.Date, DateTimeKind.Utc))
            : update.Unset("enabledUntil");
        update = access.DailyLimit is int limit ? update.Set("dailyLimit", limit) : update.Unset("dailyLimit");
        return _col.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", access.UserId), update,
            new UpdateOptions { IsUpsert = true }, ct);
    }

    private static AssistantUserAccess From(BsonDocument d) => new(
        d["_id"].ToInt32(),
        d.TryGetValue("enabled", out var e) && e.IsBoolean && e.AsBoolean,
        d.TryGetValue("enabledUntil", out var t) && t.IsValidDateTime ? t.ToUniversalTime() : null,
        d.TryGetValue("dailyLimit", out var l) && l.IsNumeric ? l.ToInt32() : null);
}

/// <summary>
/// Messages sent today, counted in the database (so they survive restarts and are shared by every instance).
/// The day is UTC. The demo guest has ONE counter for all its visitors.
/// </summary>
public interface IAssistantUsageStore
{
    Task<int> GetAsync(string subject, DateOnly day, CancellationToken ct = default);

    /// <summary>Adds one message if the count is still under the limit. Atomic: two requests can't both take the last one.</summary>
    Task<bool> TryConsumeAsync(string subject, DateOnly day, int limit, CancellationToken ct = default);

    /// <summary>Gives a message back (the provider never answered).</summary>
    Task ReleaseAsync(string subject, DateOnly day, CancellationToken ct = default);
}

public class MongoAssistantUsageStore : IAssistantUsageStore
{
    private readonly IMongoCollection<BsonDocument> _col;

    public MongoAssistantUsageStore(IMongoDatabase db) =>
        _col = db.GetCollection<BsonDocument>(MongoCollections.AssistantUsageCollection);

    private static string IdOf(string subject, DateOnly day) => $"{subject}|{day:yyyy-MM-dd}";

    public async Task<int> GetAsync(string subject, DateOnly day, CancellationToken ct = default)
    {
        var doc = await _col.Find(Builders<BsonDocument>.Filter.Eq("_id", IdOf(subject, day))).FirstOrDefaultAsync(ct);
        return doc != null && doc.TryGetValue("count", out var c) && c.IsNumeric ? c.ToInt32() : 0;
    }

    public async Task<bool> TryConsumeAsync(string subject, DateOnly day, int limit, CancellationToken ct = default)
    {
        if (limit <= 0) return false;
        var f = Builders<BsonDocument>.Filter;
        try
        {
            // Matches only while count < limit. With no document yet, the upsert creates it. When the limit is
            // reached the filter matches nothing, the upsert tries to insert the same _id, and the duplicate-key error says "full".
            await _col.FindOneAndUpdateAsync(
                f.And(f.Eq("_id", IdOf(subject, day)), f.Lt("count", limit)),
                Builders<BsonDocument>.Update.Inc("count", 1).Set("subject", subject).Set("day", day.ToString("yyyy-MM-dd")).Set("updatedAt", DateTime.UtcNow),
                new FindOneAndUpdateOptions<BsonDocument> { IsUpsert = true }, ct);
            return true;
        }
        catch (MongoCommandException ex) when (ex.Code == 11000)
        {
            return false;
        }
        catch (MongoWriteException ex) when (ex.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public Task ReleaseAsync(string subject, DateOnly day, CancellationToken ct = default)
    {
        var f = Builders<BsonDocument>.Filter;
        return _col.UpdateOneAsync(f.And(f.Eq("_id", IdOf(subject, day)), f.Gt("count", 0)),
            Builders<BsonDocument>.Update.Inc("count", -1), cancellationToken: ct);
    }
}

// ----- Admin: set one user's access (User Account Master) -----

/// <summary>Sets a user's assistant access. Only system admins may send it: the controller checks that first.</summary>
public sealed record SetUserAssistantAccessCommand(int ActingUserId, int UserId, bool Enabled, DateTime? EnabledUntil, int? DailyLimit)
    : IRequest<PropertyMaster.Application.UserAccounts.UserAccountResult>;

public class SetUserAssistantAccessHandler
    : IRequestHandler<SetUserAssistantAccessCommand, PropertyMaster.Application.UserAccounts.UserAccountResult>
{
    public const int MaxDailyLimit = 10000;

    private readonly IAssistantAccessStore _store;
    private readonly PropertyMaster.Application.UserAccounts.IUserAccountAdmin _accounts;

    public SetUserAssistantAccessHandler(IAssistantAccessStore store, PropertyMaster.Application.UserAccounts.IUserAccountAdmin accounts)
    {
        _store = store;
        _accounts = accounts;
    }

    public async Task<PropertyMaster.Application.UserAccounts.UserAccountResult> Handle(SetUserAssistantAccessCommand r, CancellationToken ct)
    {
        if (r.DailyLimit is < 0 or > MaxDailyLimit)
            return PropertyMaster.Application.UserAccounts.UserAccountResult.Refused($"The daily limit must be from 0 to {MaxDailyLimit}, or empty to use the default.");
        if (!await _accounts.ExistsAsync(r.UserId, ct))
            return PropertyMaster.Application.UserAccounts.UserAccountResult.NotFound();

        await _store.SetAsync(new AssistantUserAccess(r.UserId, r.Enabled, r.EnabledUntil?.Date, r.DailyLimit), r.ActingUserId, ct);
        return PropertyMaster.Application.UserAccounts.UserAccountResult.Ok(r.Enabled ? "The assistant is enabled for this user." : "The assistant is turned off for this user.");
    }
}
