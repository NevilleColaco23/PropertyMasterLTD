using System.Collections.Concurrent;
using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.Application.AdminSettings;

public static class AppSettingKinds
{
    public const string Bool = "bool";
    public const string Int = "int";
}

/// <summary>One setting the master admin can change. The catalog (<see cref="AppSettingKeys.All"/>) is the only list of them.</summary>
/// <remarks>
/// Kind is "bool" (an on/off switch, the default) or "int" (a whole number between Min and Max, default IntDefault).
/// Both kinds are stored the same way, one document per key in AppFeatureSettings.
/// </remarks>
public sealed record AppSettingDefinition(string Key, string Group, string Label, string Description, bool DefaultValue,
    string Kind = AppSettingKinds.Bool, int IntDefault = 0, int Min = 0, int Max = 0);

/// <summary>Keys of the settings the app reads. Add a setting here and it shows on the Admin Settings page by itself.</summary>
public static class AppSettingKeys
{
    public const string SignUpEnabled = "access.signUpEnabled";
    public const string GuestLoginEnabled = "access.guestLoginEnabled";
    public const string EmailSendingEnabled = "email.sendingEnabled";
    public const string ActivityLoggingEnabled = "logging.activityEnabled";

    // AI assistant. Everything is off by default: nobody can use it until the master admin turns it on.
    public const string AssistantEnabled = "assistant.enabled";
    public const string AssistantGuestEnabled = "assistant.guestEnabled";
    public const string AssistantGuestDailyLimit = "assistant.guestDailyLimit";
    public const string AssistantUserDailyLimit = "assistant.userDailyLimit";

    public static readonly IReadOnlyList<AppSettingDefinition> All = new[]
    {
        new AppSettingDefinition(SignUpEnabled, "Access", "New sign-ups",
            "Lets people create their own account from the sign-up page. Off: sign-up is refused; existing logins are not affected.", true),
        new AppSettingDefinition(GuestLoginEnabled, "Access", "Demo guest login",
            "Lets anyone try the app with the demo guest login. Off: the guest login is refused.", true),
        new AppSettingDefinition(EmailSendingEnabled, "Email", "Send emails",
            "Off: emails (activation, booking confirmations) stay queued and are sent when this is turned back on.", true),
        new AppSettingDefinition(ActivityLoggingEnabled, "Logging", "Activity logging",
            "Records who did what (the activity feed and audit trail). Off: nothing new is recorded.", true),
        new AppSettingDefinition(AssistantEnabled, "AI assistant", "AI assistant",
            "Master switch. Off: nobody can use the assistant, whatever their own settings say.", false),
        new AppSettingDefinition(AssistantGuestEnabled, "AI assistant", "AI assistant for demo guest login",
            "Lets visitors of the demo guest login use the assistant (needs the master switch on too).", false),
        new AppSettingDefinition(AssistantGuestDailyLimit, "AI assistant", "Demo guest messages per day",
            "The total for ALL demo guest visitors together, per day (UTC). When it is used up the assistant says so until tomorrow.",
            false, AppSettingKinds.Int, IntDefault: 5, Min: 0, Max: 1000),
        new AppSettingDefinition(AssistantUserDailyLimit, "AI assistant", "Messages per day for each user",
            "The default daily limit for every user who has the assistant enabled. A user can have their own limit in User Account Master.",
            false, AppSettingKinds.Int, IntDefault: 20, Min: 0, Max: 10000),
    };

    public static AppSettingDefinition? Find(string? key) =>
        All.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A setting with its current value, for the Admin Settings page. For an "int" setting read IntValue; for a "bool" one read Value.</summary>
public sealed record AppSettingValue(
    string Key, string Group, string Label, string Description, bool DefaultValue, bool Value,
    DateTime? UpdatedAt, int? UpdatedBy,
    string Kind = AppSettingKinds.Bool, int IntValue = 0, int IntDefault = 0, int Min = 0, int Max = 0);

/// <summary>
/// Reads and writes the settings. Values live in the AppFeatureSettings collection (one document per key, _id = key);
/// a key with no document uses its default. Reads are cached for a few seconds because the activity filter and the
/// email processor ask on every request or pass; a change made here shows at once on this server.
/// </summary>
public interface IAppSettings
{
    Task<bool> IsEnabledAsync(string key, CancellationToken ct = default);

    Task<IReadOnlyList<AppSettingValue>> AllAsync(CancellationToken ct = default);

    /// <summary>Returns false if the key is not an on/off setting in the catalog.</summary>
    Task<bool> SetAsync(string key, bool value, int updatedBy, CancellationToken ct = default);

    /// <summary>The current value of a whole-number setting (its default when none is stored or the store can't be read).</summary>
    Task<int> GetIntAsync(string key, CancellationToken ct = default);

    /// <summary>Returns false if the key is not a number setting in the catalog, or the value is outside its range.</summary>
    Task<bool> SetIntAsync(string key, int value, int updatedBy, CancellationToken ct = default);
}

public class MongoAppSettings : IAppSettings
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(10);
    private static readonly ConcurrentDictionary<string, (bool Value, DateTime At)> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, (int Value, DateTime At)> IntCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly IMongoCollection<BsonDocument> _settings;

    public MongoAppSettings(IMongoDatabase db) =>
        _settings = db.GetCollection<BsonDocument>(MongoCollections.AppFeatureSettingsCollection);

    public async Task<bool> IsEnabledAsync(string key, CancellationToken ct = default)
    {
        var def = AppSettingKeys.Find(key);
        if (def == null || def.Kind != AppSettingKinds.Bool) return false;
        if (Cache.TryGetValue(def.Key, out var hit) && DateTime.UtcNow - hit.At < CacheFor) return hit.Value;

        var value = def.DefaultValue;
        try
        {
            var doc = await _settings.Find(Builders<BsonDocument>.Filter.Eq("_id", def.Key)).FirstOrDefaultAsync(ct);
            if (doc != null && doc.TryGetValue("value", out var v) && v.IsBoolean) value = v.AsBoolean;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // If the store can't be read, fall back to the default rather than break sign-in or email.
            return def.DefaultValue;
        }
        Cache[def.Key] = (value, DateTime.UtcNow);
        return value;
    }

    public async Task<IReadOnlyList<AppSettingValue>> AllAsync(CancellationToken ct = default)
    {
        var docs = (await _settings.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(ct))
            .Where(d => d["_id"].IsString)
            .ToDictionary(d => d["_id"].AsString, StringComparer.OrdinalIgnoreCase);

        return AppSettingKeys.All.Select(def =>
        {
            docs.TryGetValue(def.Key, out var doc);
            var value = doc != null && doc.TryGetValue("value", out var v) && v.IsBoolean ? v.AsBoolean : def.DefaultValue;
            var intValue = def.Kind == AppSettingKinds.Int
                ? (doc != null && doc.TryGetValue("intValue", out var iv) && iv.IsNumeric ? Math.Clamp(iv.ToInt32(), def.Min, def.Max) : def.IntDefault)
                : 0;
            DateTime? at = doc != null && doc.TryGetValue("updatedAt", out var u) && u.IsValidDateTime ? u.ToUniversalTime() : null;
            int? by = doc != null && doc.TryGetValue("updatedBy", out var b) && b.IsNumeric ? b.ToInt32() : null;
            return new AppSettingValue(def.Key, def.Group, def.Label, def.Description, def.DefaultValue, value, at, by,
                def.Kind, intValue, def.IntDefault, def.Min, def.Max);
        }).ToList();
    }

    public async Task<bool> SetAsync(string key, bool value, int updatedBy, CancellationToken ct = default)
    {
        var def = AppSettingKeys.Find(key);
        if (def == null || def.Kind != AppSettingKinds.Bool) return false;

        await _settings.UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", def.Key),
            Builders<BsonDocument>.Update
                .Set("value", value)
                .Set("updatedAt", DateTime.UtcNow)
                .Set("updatedBy", updatedBy),
            new UpdateOptions { IsUpsert = true }, ct);

        Cache[def.Key] = (value, DateTime.UtcNow);
        return true;
    }

    public async Task<int> GetIntAsync(string key, CancellationToken ct = default)
    {
        var def = AppSettingKeys.Find(key);
        if (def == null || def.Kind != AppSettingKinds.Int) return 0;
        if (IntCache.TryGetValue(def.Key, out var hit) && DateTime.UtcNow - hit.At < CacheFor) return hit.Value;

        var value = def.IntDefault;
        try
        {
            var doc = await _settings.Find(Builders<BsonDocument>.Filter.Eq("_id", def.Key)).FirstOrDefaultAsync(ct);
            if (doc != null && doc.TryGetValue("intValue", out var v) && v.IsNumeric) value = Math.Clamp(v.ToInt32(), def.Min, def.Max);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return def.IntDefault;
        }
        IntCache[def.Key] = (value, DateTime.UtcNow);
        return value;
    }

    public async Task<bool> SetIntAsync(string key, int value, int updatedBy, CancellationToken ct = default)
    {
        var def = AppSettingKeys.Find(key);
        if (def == null || def.Kind != AppSettingKinds.Int || value < def.Min || value > def.Max) return false;

        await _settings.UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", def.Key),
            Builders<BsonDocument>.Update
                .Set("intValue", value)
                .Set("updatedAt", DateTime.UtcNow)
                .Set("updatedBy", updatedBy),
            new UpdateOptions { IsUpsert = true }, ct);

        IntCache[def.Key] = (value, DateTime.UtcNow);
        return true;
    }
}

public sealed record GetAppSettingsQuery : IRequest<IReadOnlyList<AppSettingValue>>;

public sealed record SetAppSettingCommand(int ActingUserId, string Key, bool Value) : IRequest<bool>;

/// <summary>Sets a whole-number setting. False when the key is unknown, not a number setting, or the value is out of range.</summary>
public sealed record SetAppIntSettingCommand(int ActingUserId, string Key, int Value) : IRequest<bool>;

public class AppSettingsHandlers :
    IRequestHandler<GetAppSettingsQuery, IReadOnlyList<AppSettingValue>>,
    IRequestHandler<SetAppSettingCommand, bool>,
    IRequestHandler<SetAppIntSettingCommand, bool>
{
    private readonly IAppSettings _settings;

    public AppSettingsHandlers(IAppSettings settings) => _settings = settings;

    public Task<IReadOnlyList<AppSettingValue>> Handle(GetAppSettingsQuery request, CancellationToken ct) =>
        _settings.AllAsync(ct);

    public Task<bool> Handle(SetAppSettingCommand request, CancellationToken ct) =>
        _settings.SetAsync(request.Key, request.Value, request.ActingUserId, ct);

    public Task<bool> Handle(SetAppIntSettingCommand request, CancellationToken ct) =>
        _settings.SetIntAsync(request.Key, request.Value, request.ActingUserId, ct);
}
