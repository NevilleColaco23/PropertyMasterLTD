using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.UserActivity;

namespace PropertyMaster.Application.AccessReport;

// ----- What the screen shows -----

/// <summary>
/// One activity-log record as the Access Report shows it. No stack trace and no session id: an admin needs who, what,
/// when, from where and whether it worked, not debugging data.
/// </summary>
public sealed record AccessReportRowDto(
    int Id, DateTime Timestamp, int UserId, string Username, int? PropertyId, string? PropertyName, string? Module,
    string ActivityType, string? Action, string? DisplayMessage, string? EntityType, string? EntityRef, bool IsSuccess,
    string? ErrorMessage, string? Changes, string? IpAddress, string? Device, string? UserAgent, long? DurationMs);

/// <summary>Counts over everything the filters match, not just the page shown.</summary>
public sealed record AccessReportTotalsDto(long Actions, int Users, long Failed, long Changes);

public sealed record AccessReportPageDto(
    List<AccessReportRowDto> Rows, long Total, int Page, int PageSize, DateTime From, DateTime To, AccessReportTotalsDto Totals);

public sealed record AccessReportUserOptionDto(int Id, string Name);

/// <summary>The choices for the report's filters.</summary>
public sealed record AccessReportOptionsDto(
    List<AccessReportUserOptionDto> Users, List<PropertyOptionDto> Properties, List<string> Modules, List<string> ActivityTypes);

// ----- Requests. Only system admins may send them: the controller checks that first. -----

/// <param name="From">Start of the period (inclusive). Default: 7 days before To.</param>
/// <param name="To">End of the period (exclusive). Default: now.</param>
/// <param name="Outcome">"success", "failed", or empty for both.</param>
/// <param name="Search">Text looked for in the action, message, user name, record type and IP address.</param>
public sealed record AccessReportQuery(
    DateTime? From = null, DateTime? To = null, int? UserId = null, int? PropertyId = null, string? Module = null,
    string? ActivityType = null, string? Outcome = null, string? Search = null, int Page = 1, int PageSize = 50)
    : IRequest<AccessReportPageDto>;

public sealed record AccessReportOptionsQuery : IRequest<AccessReportOptionsDto>;

// ----- Filters -----

public static class AccessReportFilter
{
    public const int DefaultDays = 7;
    public const int MinPageSize = 10;
    public const int MaxPageSize = 200;
    public const int MaxPage = 100_000;
    public const int MaxSearchLength = 100;

    /// <summary>Activity types counted as "changes" in the totals.</summary>
    public static readonly IReadOnlyList<ActivityType> ChangeTypes = new[]
    {
        ActivityType.Create, ActivityType.Update, ActivityType.Delete, ActivityType.StatusChange,
        ActivityType.Approve, ActivityType.Reject, ActivityType.BulkCreate, ActivityType.BulkUpdate,
        ActivityType.BulkDelete, ActivityType.ConfigChange, ActivityType.PermissionChange
    };

    /// <summary>The period in UTC. A missing end is now, a missing start is 7 days before the end; a reversed pair is swapped.</summary>
    public static (DateTime From, DateTime To) Range(DateTime? from, DateTime? to, DateTime nowUtc)
    {
        var end = to.HasValue ? Utc(to.Value) : nowUtc;
        var start = from.HasValue ? Utc(from.Value) : end.AddDays(-DefaultDays);
        return start <= end ? (start, end) : (end, start);
    }

    public static FilterDefinition<UserActivityLog> Build(AccessReportQuery q, DateTime from, DateTime to)
    {
        var f = Builders<UserActivityLog>.Filter;
        var filter = f.Gte(x => x.Timestamp, from) & f.Lt(x => x.Timestamp, to);

        if (q.UserId is int userId && userId > 0)
            filter &= f.Eq(x => x.UserId, userId);

        if (q.PropertyId is int propertyId && propertyId > 0)
            filter &= f.Eq(x => x.PropertyId, propertyId);

        if (!string.IsNullOrWhiteSpace(q.Module))
            filter &= f.Eq(x => x.Module, q.Module.Trim());

        if (!string.IsNullOrWhiteSpace(q.ActivityType)
            && Enum.TryParse<ActivityType>(q.ActivityType.Trim(), true, out var type) && Enum.IsDefined(type))
            filter &= f.Eq(x => x.ActivityType, type);

        switch (q.Outcome?.Trim().ToLowerInvariant())
        {
            case "success": filter &= f.Eq(x => x.IsSuccess, true); break;
            case "failed": filter &= f.Eq(x => x.IsSuccess, false); break;
        }

        var search = q.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            if (search.Length > MaxSearchLength) search = search[..MaxSearchLength];
            // Escaped, so the text is matched as typed and can't be used as a pattern
            var rx = new BsonRegularExpression(Regex.Escape(search), "i");
            filter &= f.Or(
                f.Regex(x => x.Action, rx),
                f.Regex(x => x.DisplayMessage, rx),
                f.Regex(x => x.Username, rx),
                f.Regex(x => x.EntityType, rx),
                f.Regex(x => x.IPAddress, rx));
        }

        return filter;
    }

    /// <summary>A short "Chrome on Windows" from a user agent; anything unrecognised is shown cut short.</summary>
    public static string? DeviceLabel(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return null;
        var ua = userAgent;

        string? browser =
            ua.Contains("Edg/") ? "Edge" :
            ua.Contains("OPR/") || ua.Contains("Opera") ? "Opera" :
            ua.Contains("Firefox/") ? "Firefox" :
            ua.Contains("Chrome/") || ua.Contains("CriOS/") ? "Chrome" :
            ua.Contains("Safari/") ? "Safari" : null;

        // iPhone and Android agents also name Mac OS X and Linux, so they are checked first
        string? os =
            ua.Contains("iPhone") || ua.Contains("iPad") ? "iOS" :
            ua.Contains("Android") ? "Android" :
            ua.Contains("Windows") ? "Windows" :
            ua.Contains("Mac OS X") || ua.Contains("Macintosh") ? "macOS" :
            ua.Contains("Linux") ? "Linux" : null;

        if (browser != null && os != null) return $"{browser} on {os}";
        if (browser != null || os != null) return browser ?? os;
        var trimmed = ua.Trim();
        return trimmed.Length <= 40 ? trimmed : trimmed[..40] + "…";
    }

    private static DateTime Utc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}

// ----- Data access -----

public interface IAccessReportStore
{
    /// <summary>One page of matching records, newest first.</summary>
    Task<List<UserActivityLog>> PageAsync(FilterDefinition<UserActivityLog> filter, int skip, int take, CancellationToken ct = default);

    Task<long> CountAsync(FilterDefinition<UserActivityLog> filter, CancellationToken ct = default);

    Task<int> DistinctUserCountAsync(FilterDefinition<UserActivityLog> filter, CancellationToken ct = default);

    /// <summary>Every module name found in the log.</summary>
    Task<List<string>> ModulesAsync(CancellationToken ct = default);

    Task<Dictionary<int, string>> UserNamesAsync(CancellationToken ct = default);

    Task<Dictionary<int, string>> PropertyNamesAsync(CancellationToken ct = default);
}

public class MongoAccessReportStore : IAccessReportStore
{
    private readonly IMongoDatabase _db;
    private readonly IMongoCollection<UserActivityLog> _logs;

    public MongoAccessReportStore(IMongoDatabase db)
    {
        _db = db;
        _logs = db.GetCollection<UserActivityLog>(MongoCollections.UserActivityLogsCollection);
    }

    public Task<List<UserActivityLog>> PageAsync(FilterDefinition<UserActivityLog> filter, int skip, int take, CancellationToken ct = default) =>
        _logs.Find(filter)
            .Project<UserActivityLog>(Builders<UserActivityLog>.Projection.Exclude(x => x.StackTrace))
            .SortByDescending(x => x.Timestamp).ThenByDescending(x => x.Id)
            .Skip(skip).Limit(take)
            .ToListAsync(ct);

    public Task<long> CountAsync(FilterDefinition<UserActivityLog> filter, CancellationToken ct = default) =>
        _logs.CountDocumentsAsync(filter, cancellationToken: ct);

    public async Task<int> DistinctUserCountAsync(FilterDefinition<UserActivityLog> filter, CancellationToken ct = default) =>
        (await (await _logs.DistinctAsync(x => x.UserId, filter, cancellationToken: ct)).ToListAsync(ct)).Count;

    public async Task<List<string>> ModulesAsync(CancellationToken ct = default) =>
        (await (await _logs.DistinctAsync(x => x.Module, FilterDefinition<UserActivityLog>.Empty, cancellationToken: ct)).ToListAsync(ct))
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => m!)
            .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public Task<Dictionary<int, string>> UserNamesAsync(CancellationToken ct = default) =>
        NamesAsync(MongoCollections.UsersCollection, "UserName", "User", ct);

    public Task<Dictionary<int, string>> PropertyNamesAsync(CancellationToken ct = default) =>
        NamesAsync(MongoCollections.PropertyCollection, "Name", "Property", ct);

    private async Task<Dictionary<int, string>> NamesAsync(string collection, string field, string fallback, CancellationToken ct)
    {
        var docs = await _db.GetCollection<BsonDocument>(collection)
            .Find(FilterDefinition<BsonDocument>.Empty)
            .Project(Builders<BsonDocument>.Projection.Include(field))
            .ToListAsync(ct);

        var names = new Dictionary<int, string>();
        foreach (var d in docs.Where(d => d["_id"].IsNumeric))
        {
            var id = d["_id"].ToInt32();
            names[id] = d.TryGetValue(field, out var v) && v.IsString && !string.IsNullOrWhiteSpace(v.AsString)
                ? v.AsString
                : $"{fallback} {id}";
        }
        return names;
    }
}

// ----- Handlers -----

public class AccessReportHandlers :
    IRequestHandler<AccessReportQuery, AccessReportPageDto>,
    IRequestHandler<AccessReportOptionsQuery, AccessReportOptionsDto>
{
    private const int MaxErrorLength = 300;

    private readonly IAccessReportStore _store;
    private readonly TimeProvider _clock;

    public AccessReportHandlers(IAccessReportStore store, TimeProvider? clock = null)
    {
        _store = store;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<AccessReportPageDto> Handle(AccessReportQuery request, CancellationToken ct)
    {
        var (from, to) = AccessReportFilter.Range(request.From, request.To, _clock.GetUtcNow().UtcDateTime);
        var page = Math.Clamp(request.Page, 1, AccessReportFilter.MaxPage);
        var pageSize = Math.Clamp(request.PageSize, AccessReportFilter.MinPageSize, AccessReportFilter.MaxPageSize);

        var filter = AccessReportFilter.Build(request, from, to);
        var f = Builders<UserActivityLog>.Filter;

        var total = await _store.CountAsync(filter, ct);
        var records = total == 0 ? new List<UserActivityLog>() : await _store.PageAsync(filter, (page - 1) * pageSize, pageSize, ct);
        var failed = total == 0 ? 0 : await _store.CountAsync(filter & f.Eq(x => x.IsSuccess, false), ct);
        var changes = total == 0 ? 0 : await _store.CountAsync(filter & f.In(x => x.ActivityType, AccessReportFilter.ChangeTypes), ct);
        var users = total == 0 ? 0 : await _store.DistinctUserCountAsync(filter, ct);

        var propertyNames = records.Any(r => r.PropertyId.HasValue)
            ? await _store.PropertyNamesAsync(ct)
            : new Dictionary<int, string>();

        var rows = records.Select(r => new AccessReportRowDto(
            r.Id,
            r.Timestamp,
            r.UserId,
            string.IsNullOrWhiteSpace(r.Username) ? $"User {r.UserId}" : r.Username,
            r.PropertyId,
            r.PropertyId is int pid ? (propertyNames.TryGetValue(pid, out var name) ? name : $"Property {pid}") : null,
            r.Module,
            r.ActivityType.ToString(),
            r.Action,
            r.DisplayMessage,
            r.EntityType,
            MetadataText(r, ActivityDetails.EntityRefKey) ?? MetadataText(r, "BookingId") ?? r.EntityId?.ToString(),
            r.IsSuccess,
            r.IsSuccess ? null : Shorten(r.ErrorMessage, MaxErrorLength),
            MetadataText(r, ActivityDetails.ChangesKey),
            r.IPAddress,
            AccessReportFilter.DeviceLabel(r.UserAgent),
            r.UserAgent,
            r.DurationMs)).ToList();

        return new AccessReportPageDto(rows, total, page, pageSize, from, to,
            new AccessReportTotalsDto(total, users, failed, changes));
    }

    public async Task<AccessReportOptionsDto> Handle(AccessReportOptionsQuery request, CancellationToken ct)
    {
        var users = (await _store.UserNamesAsync(ct))
            .Select(u => new AccessReportUserOptionDto(u.Key, u.Value))
            .OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var properties = (await _store.PropertyNamesAsync(ct))
            .Select(p => new PropertyOptionDto(p.Key, p.Value))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var activityTypes = Enum.GetNames<ActivityType>().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

        return new AccessReportOptionsDto(users, properties, await _store.ModulesAsync(ct), activityTypes);
    }

    private static string? Shorten(string? text, int max)
        => string.IsNullOrWhiteSpace(text) ? null : text.Length <= max ? text.Trim() : text[..max].TrimEnd() + "…";

    private static string? MetadataText(UserActivityLog activity, string key)
        => activity.Metadata != null && activity.Metadata.TryGetValue(key, out var value)
           && value?.ToString() is { Length: > 0 } text
            ? text
            : null;
}
