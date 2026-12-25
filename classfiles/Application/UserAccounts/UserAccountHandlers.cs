using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.StaffMaster;

namespace PropertyMaster.Application.UserAccounts;

// ----- What the screen shows -----

/// <summary>One property in a user's PropertyAccessList.</summary>
public sealed record UserPropertyAccessDto(int PropertyId, string PropertyName, bool IsActive);

/// <summary>
/// One login. IsActive is false when a system admin deactivated it; IsLockedOut is the short lock after too many failed
/// sign-ins (LockedUntil), which clears by itself.
/// </summary>
public sealed record UserAccountDto(
    int Id, string UserName, string? Email, string? PhoneNumber, bool EmailConfirmed, bool IsActive, bool IsLockedOut,
    DateTime? LockedUntil, DateTime? CreatedOn, bool IsSystemAdmin, string? StaffName, string? StaffPosition,
    List<UserPropertyAccessDto> Properties,
    bool AssistantEnabled = false, DateTime? AssistantEnabledUntil = null, int? AssistantDailyLimit = null,
    bool TwoFactorEnabled = false);

public sealed record PropertyOptionDto(int Id, string Name);

/// <summary>Every user in the system, and every property (for the property picker).</summary>
public sealed record UserAccountsDto(List<UserAccountDto> Users, List<PropertyOptionDto> Properties);

public enum UserAccountOutcome { Ok, NotFound, Refused }

public sealed record UserAccountResult(UserAccountOutcome Outcome, string Message)
{
    public static UserAccountResult Ok(string message) => new(UserAccountOutcome.Ok, message);
    public static UserAccountResult NotFound() => new(UserAccountOutcome.NotFound, "No user with that id.");
    public static UserAccountResult Refused(string message) => new(UserAccountOutcome.Refused, message);
}

public sealed record PropertyAccessChange(int PropertyId, bool IsActive);

// ----- Requests. Only system admins may send them: the controller checks that first. -----

public sealed record GetUserAccountsQuery : IRequest<UserAccountsDto>;

/// <param name="ActingUserId">The system admin doing it (no one can deactivate their own login)</param>
public sealed record SetUserActiveCommand(int ActingUserId, int UserId, bool Active) : IRequest<UserAccountResult>;

/// <summary>The user's whole property list: properties left out are removed, new ones are added.</summary>
public sealed record SetUserPropertiesCommand(int ActingUserId, int UserId, List<PropertyAccessChange> Properties) : IRequest<UserAccountResult>;

public sealed record ResendActivationCommand(int UserId) : IRequest<UserAccountResult>;

/// <param name="ActingUserId">The system admin doing it (for their own login they use the Profile page, which asks for a code)</param>
public sealed record TurnOffTwoFactorCommand(int ActingUserId, int UserId) : IRequest<UserAccountResult>;

/// <param name="ActingUserId">The system admin doing it (no one can remove their own admin rights)</param>
public sealed record SetSystemAdminCommand(int ActingUserId, int UserId, bool IsAdmin) : IRequest<UserAccountResult>;

/// <summary>
/// Changes to a login that must go through ASP.NET Identity (so its security and concurrency stamps stay right).
/// Implemented in Infrastructure, which owns Identity.
/// </summary>
public interface IUserAccountAdmin
{
    Task<bool> ExistsAsync(int userId, CancellationToken ct = default);

    /// <summary>Deactivating locks the login with no end date; it cannot sign in, and its open sessions stop working.</summary>
    Task<UserAccountResult> SetActiveAsync(int userId, bool active, CancellationToken ct = default);

    Task<UserAccountResult> SetPropertyAccessAsync(int userId, IReadOnlyList<PropertyAccessChange> access, int changedBy, CancellationToken ct = default);

    Task<UserAccountResult> ResendActivationAsync(int userId, CancellationToken ct = default);

    /// <summary>Switches two-step login off for someone who lost their phone, and ends their sessions. API tokens stay.</summary>
    Task<UserAccountResult> TurnOffTwoFactorAsync(int userId, CancellationToken ct = default);

    /// <summary>The users who have two-step login on.</summary>
    Task<IReadOnlyCollection<int>> TwoFactorUserIdsAsync(CancellationToken ct = default);
}

public class UserAccountHandlers :
    IRequestHandler<GetUserAccountsQuery, UserAccountsDto>,
    IRequestHandler<SetUserActiveCommand, UserAccountResult>,
    IRequestHandler<SetUserPropertiesCommand, UserAccountResult>,
    IRequestHandler<ResendActivationCommand, UserAccountResult>,
    IRequestHandler<TurnOffTwoFactorCommand, UserAccountResult>,
    IRequestHandler<SetSystemAdminCommand, UserAccountResult>
{
    /// <summary>A lockout ending later than this from now is a deactivation, not a failed-sign-in lock.</summary>
    public static readonly TimeSpan DeactivatedAfter = TimeSpan.FromDays(365 * 50);

    private readonly IMongoDatabase _db;
    private readonly ISystemAdminStore _admins;
    private readonly IUserAccountAdmin _accounts;
    private readonly IStaffDirectory? _staff;
    private readonly PropertyMaster.Application.Assistant.IAssistantAccessStore? _assistant;

    public UserAccountHandlers(IMongoDatabase db, ISystemAdminStore admins, IUserAccountAdmin accounts, IStaffDirectory? staff = null,
        PropertyMaster.Application.Assistant.IAssistantAccessStore? assistant = null)
    {
        _db = db;
        _admins = admins;
        _accounts = accounts;
        _staff = staff;
        _assistant = assistant;
    }

    public async Task<UserAccountsDto> Handle(GetUserAccountsQuery request, CancellationToken ct)
    {
        var users = await _db.GetCollection<BsonDocument>(MongoCollections.UsersCollection)
            .Find(FilterDefinition<BsonDocument>.Empty)
            .Project(Builders<BsonDocument>.Projection
                .Include("UserName").Include("Email").Include("PhoneNumber").Include("EmailConfirmed")
                .Include("LockoutEnabled").Include("LockoutEnd").Include("CreatedOn").Include("PropertyAccessList"))
            .ToListAsync(ct);

        var properties = (await _db.GetCollection<BsonDocument>(MongoCollections.PropertyCollection)
                .Find(FilterDefinition<BsonDocument>.Empty)
                .Project(Builders<BsonDocument>.Projection.Include("Name").Include("IsDeleted")).ToListAsync(ct))
            .Where(p => p["_id"].IsNumeric)
            .ToList();
        var propertyNames = properties.ToDictionary(p => p["_id"].ToInt32(), p => Text(p, "Name") ?? $"Property {p["_id"].ToInt32()}");

        var adminIds = (await _admins.AllAsync(ct)).Select(a => a.UserId).ToHashSet();
        var userIds = users.Where(u => u["_id"].IsNumeric).Select(u => u["_id"].ToInt32()).ToList();
        var staff = _staff == null ? new Dictionary<int, StaffProfile>() : await _staff.ForUsersAsync(userIds, ct);

        var assistantAccess = _assistant == null ? new Dictionary<int, PropertyMaster.Application.Assistant.AssistantUserAccess>()
            : (await _assistant.AllAsync(ct)).ToDictionary(a => a.UserId);

        var twoFactor = (await _accounts.TwoFactorUserIdsAsync(ct))?.ToHashSet() ?? new HashSet<int>();

        var now = DateTime.UtcNow;
        var list = users.Where(u => u["_id"].IsNumeric).Select(u =>
        {
            var id = u["_id"].ToInt32();
            var lockoutEnd = LockoutEnd(u);
            var lockoutOn = !u.TryGetValue("LockoutEnabled", out var le) || !le.IsBoolean || le.AsBoolean;
            var locked = lockoutOn && lockoutEnd is DateTime end && end > now;
            var deactivated = locked && lockoutEnd!.Value > now + DeactivatedAfter;
            staff.TryGetValue(id, out var profile);

            return new UserAccountDto(
                id,
                Text(u, "UserName") ?? "",
                Text(u, "Email"),
                Text(u, "PhoneNumber"),
                u.TryGetValue("EmailConfirmed", out var ec) && ec.IsBoolean && ec.AsBoolean,
                IsActive: !deactivated,
                IsLockedOut: locked && !deactivated,
                LockedUntil: locked && !deactivated ? lockoutEnd : null,
                CreatedOn: u.TryGetValue("CreatedOn", out var c) && c.IsValidDateTime ? c.ToUniversalTime() : null,
                IsSystemAdmin: adminIds.Contains(id),
                StaffName: profile?.FullName,
                StaffPosition: profile?.Position,
                Properties: AccessList(u, propertyNames),
                AssistantEnabled: assistantAccess.TryGetValue(id, out var assistant) && assistant.Enabled,
                AssistantEnabledUntil: assistant?.EnabledUntil,
                AssistantDailyLimit: assistant?.DailyLimit,
                TwoFactorEnabled: twoFactor.Contains(id));
        })
        .OrderBy(u => u.UserName, StringComparer.OrdinalIgnoreCase)
        .ToList();

        var options = properties
            .Where(p => !(p.TryGetValue("IsDeleted", out var d) && d.IsBoolean && d.AsBoolean))
            .Select(p => new PropertyOptionDto(p["_id"].ToInt32(), propertyNames[p["_id"].ToInt32()]))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new UserAccountsDto(list, options);
    }

    public Task<UserAccountResult> Handle(SetUserActiveCommand request, CancellationToken ct)
    {
        if (!request.Active && request.UserId == request.ActingUserId)
            return Task.FromResult(UserAccountResult.Refused("You cannot deactivate your own login."));
        return _accounts.SetActiveAsync(request.UserId, request.Active, ct);
    }

    public async Task<UserAccountResult> Handle(SetUserPropertiesCommand request, CancellationToken ct)
    {
        var changes = (request.Properties ?? new List<PropertyAccessChange>())
            .Where(p => p.PropertyId > 0)
            .GroupBy(p => p.PropertyId).Select(g => g.Last())
            .ToList();

        var unknown = await UnknownPropertyIds(changes.Select(c => c.PropertyId), ct);
        if (unknown.Count > 0)
            return UserAccountResult.Refused($"Unknown property id(s): {string.Join(", ", unknown)}.");

        return await _accounts.SetPropertyAccessAsync(request.UserId, changes, request.ActingUserId, ct);
    }

    public Task<UserAccountResult> Handle(ResendActivationCommand request, CancellationToken ct) =>
        _accounts.ResendActivationAsync(request.UserId, ct);

    public Task<UserAccountResult> Handle(TurnOffTwoFactorCommand request, CancellationToken ct) =>
        request.UserId == request.ActingUserId
            ? Task.FromResult(UserAccountResult.Refused("Switch off your own two-step login on your Profile page."))
            : _accounts.TurnOffTwoFactorAsync(request.UserId, ct);

    public async Task<UserAccountResult> Handle(SetSystemAdminCommand request, CancellationToken ct)
    {
        if (!request.IsAdmin && request.UserId == request.ActingUserId)
            return UserAccountResult.Refused("You cannot remove your own system admin rights. Ask another system admin.");
        if (!await _accounts.ExistsAsync(request.UserId, ct))
            return UserAccountResult.NotFound();

        if (request.IsAdmin)
        {
            await _admins.GrantAsync(request.UserId, request.ActingUserId, null, ct);
            return UserAccountResult.Ok("The user is now a system admin.");
        }

        await _admins.RevokeAsync(request.UserId, ct);
        return UserAccountResult.Ok("The user is no longer a system admin.");
    }

    private async Task<List<int>> UnknownPropertyIds(IEnumerable<int> ids, CancellationToken ct)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0) return wanted;
        var found = (await _db.GetCollection<BsonDocument>(MongoCollections.PropertyCollection)
                .Find(Builders<BsonDocument>.Filter.In("_id", wanted))
                .Project(Builders<BsonDocument>.Projection.Include("_id")).ToListAsync(ct))
            .Where(d => d["_id"].IsNumeric).Select(d => d["_id"].ToInt32()).ToHashSet();
        return wanted.Where(id => !found.Contains(id)).ToList();
    }

    private static List<UserPropertyAccessDto> AccessList(BsonDocument user, IReadOnlyDictionary<int, string> names) =>
        user.TryGetValue("PropertyAccessList", out var list) && list.IsBsonArray
            ? list.AsBsonArray.OfType<BsonDocument>()
                .Where(p => p.TryGetValue("Id", out var id) && id.IsNumeric && id.ToInt32() > 0)
                .GroupBy(p => p["Id"].ToInt32())
                .Select(g => new UserPropertyAccessDto(
                    g.Key,
                    names.TryGetValue(g.Key, out var n) ? n : $"Property {g.Key} (not found)",
                    g.Any(p => p.TryGetValue("IsActive", out var on) && on.IsBoolean && on.AsBoolean)))
                .OrderBy(p => p.PropertyName, StringComparer.OrdinalIgnoreCase)
                .ToList()
            : new List<UserPropertyAccessDto>();

    /// <summary>
    /// Identity stores LockoutEnd (a DateTimeOffset) as [UTC ticks, offset minutes]; a plain date is read too.
    /// </summary>
    public static DateTime? LockoutEnd(BsonDocument user)
    {
        if (!user.TryGetValue("LockoutEnd", out var v) || v.IsBsonNull) return null;
        if (v.IsValidDateTime) return v.ToUniversalTime();
        if (v.IsBsonArray && v.AsBsonArray.Count > 0 && v.AsBsonArray[0].IsNumeric)
        {
            var ticks = v.AsBsonArray[0].ToInt64();
            return ticks is >= 0 and <= 3155378975999999999 ? new DateTime(ticks, DateTimeKind.Utc) : null;
        }
        return null;
    }

    private static string? Text(BsonDocument d, string name) =>
        d.TryGetValue(name, out var v) && v.IsString && !string.IsNullOrWhiteSpace(v.AsString) ? v.AsString : null;
}
