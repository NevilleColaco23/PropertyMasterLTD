using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.UserAccounts;

namespace PropertyMaster.Application.UserAccessReport;

// ----- What the screen shows -----

/// <summary>
/// What a user can do on a screen, after every rule the app applies:
/// "write" (view and change), "read" (view only), "hidden" (the menu is deliberately hidden from them) or "none".
/// </summary>
public static class AccessLevels
{
    public const string Write = "write";
    public const string Read = "read";
    public const string Hidden = "hidden";
    public const string None = "none";

    /// <summary>Higher wins when a user has more than one permission for the same menu.</summary>
    public static int Rank(string level) => level switch { Write => 3, Read => 2, Hidden => 1, _ => 0 };
}

/// <param name="WriteCount">Screens the user can change.</param>
/// <param name="ReadCount">Screens the user can only view.</param>
public sealed record UserAccessUserDto(
    int Id, string UserName, string? DisplayName, string? Email, bool IsActive, bool IsSystemAdmin, int WriteCount, int ReadCount);

/// <summary>
/// One menu in the app. Permissions are given per menu; a menu with a dropdown opens several screens (SubScreens),
/// which all follow its permission.
/// </summary>
/// <param name="Section">The menu it is shown under, e.g. "Admin Reports"; null for a top-level menu.</param>
/// <param name="AdminOnly">Only system admins can open it, whatever their permission says.</param>
/// <param name="IsVisible">False when the menu is switched off for everyone.</param>
public sealed record UserAccessScreenDto(
    int MenuId, string Label, string? Path, string? Section, bool AdminOnly, bool IsVisible, List<string> SubScreens);

/// <summary>One user's access to one menu. Only users with a permission for the menu have a cell; no cell means "none".</summary>
/// <param name="Granted">What the permission itself says ("write", "read" or "hidden").</param>
/// <param name="Note">Why Level differs from Granted, e.g. "Permission is switched off".</param>
public sealed record UserAccessCellDto(int UserId, int MenuId, string Level, string Granted, string? Note);

public sealed record UserAccessReportDto(List<UserAccessUserDto> Users, List<UserAccessScreenDto> Screens, List<UserAccessCellDto> Access);

/// <summary>Only system admins may send it: the controller checks that first.</summary>
public sealed record GetUserAccessReportQuery : IRequest<UserAccessReportDto>;

// ----- Raw data -----

public sealed record MenuRecord(
    int Id, string Label, string? Path, int? ParentMenuId, int Order, bool IsVisible, List<(string Label, int Order)> SubItems);

public sealed record PermissionRecord(int UserId, int MenuId, string AccessLevel, bool IsActive, DateTime? From = null, DateTime? To = null);

public interface IUserAccessReportStore
{
    Task<List<MenuRecord>> MenusAsync(CancellationToken ct = default);

    Task<List<PermissionRecord>> PermissionsAsync(CancellationToken ct = default);
}

public class MongoUserAccessReportStore : IUserAccessReportStore
{
    private readonly IMongoDatabase _db;

    public MongoUserAccessReportStore(IMongoDatabase db) => _db = db;

    public async Task<List<MenuRecord>> MenusAsync(CancellationToken ct = default)
    {
        var docs = await _db.GetCollection<BsonDocument>(MongoCollections.MenuCollection)
            .Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(ct);

        return docs.Where(d => d.Contains("_id") && d["_id"].IsNumeric).Select(d => new MenuRecord(
            d["_id"].ToInt32(),
            Text(d, "label", "MenuName") ?? $"Menu {d["_id"].ToInt32()}",
            Text(d, "path"),
            Int(d, "parentMenuId", "ParentMenuId") is int p && p > 0 ? p : null,
            Int(d, "Priority", "order") ?? 0,
            !(d.TryGetValue("isVisible", out var v) && v.IsBoolean && !v.AsBoolean),
            d.TryGetValue("subItems", out var subs) && subs.IsBsonArray
                ? subs.AsBsonArray.Where(s => s.IsBsonDocument).Select(s => s.AsBsonDocument)
                    .Select(s => (Text(s, "subLabel") ?? Text(s, "subPath") ?? "", Int(s, "subOrder") ?? 0))
                    .Where(s => s.Item1.Length > 0).ToList()
                : new List<(string, int)>())).ToList();
    }

    public async Task<List<PermissionRecord>> PermissionsAsync(CancellationToken ct = default)
    {
        var docs = await _db.GetCollection<BsonDocument>(MongoCollections.MenuPermissionsCollection)
            .Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(ct);

        return docs
            .Select(d => (User: Int(d, "UserId", "userId"), Menu: Int(d, "MenuID", "MenuId", "menuId"), Doc: d))
            .Where(x => x.User is > 0 && x.Menu is > 0)
            .Select(x => new PermissionRecord(
                x.User!.Value,
                x.Menu!.Value,
                (Text(x.Doc, "AccessLevel", "accessLevel") ?? "").Trim().ToLowerInvariant(),
                // The app's menu query needs isActive: true, so a missing or non-true value means switched off
                Bool(x.Doc, "isActive", "IsActive"),
                MenuPermissionRule.Date(x.Doc, "From", "from"),
                MenuPermissionRule.Date(x.Doc, "To", "to")))
            .ToList();
    }

    private static string? Text(BsonDocument d, params string[] names)
    {
        foreach (var n in names)
            if (d.TryGetValue(n, out var v) && v.IsString && !string.IsNullOrWhiteSpace(v.AsString)) return v.AsString;
        return null;
    }

    private static int? Int(BsonDocument d, params string[] names)
    {
        foreach (var n in names)
            if (d.TryGetValue(n, out var v) && v.IsNumeric) return v.ToInt32();
        return null;
    }

    private static bool Bool(BsonDocument d, params string[] names)
    {
        foreach (var n in names)
            if (d.TryGetValue(n, out var v) && v.IsBoolean) return v.AsBoolean;
        return false;
    }
}

// ----- The rules -----

public static class UserAccessRules
{
    /// <summary>
    /// Builds the report the way the app decides what a user sees (GetMenuListQueryByUserId and
    /// GetInitialDataForLandingPageQuery): a permission that counts today (MenuPermissionRule) and is not "hidden", on a
    /// visible menu, and for system-admin-only menus, a system admin. With several permissions for one menu, the
    /// strongest that counts is used.
    /// </summary>
    public static UserAccessReportDto Build(IReadOnlyList<UserAccountDto> users, IReadOnlyList<MenuRecord> menus,
        IReadOnlyList<PermissionRecord> permissions, DateTime nowUtc)
    {
        var menuById = menus.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First());
        var parentIds = menus.Where(m => m.ParentMenuId.HasValue).Select(m => m.ParentMenuId!.Value).ToHashSet();

        // A menu with no link of its own and no dropdown items, that only groups other menus ("Admin Reports"), is not a screen
        bool IsScreen(MenuRecord m) => !string.IsNullOrWhiteSpace(m.Path) || m.SubItems.Count > 0 || !parentIds.Contains(m.Id);

        string? SectionOf(MenuRecord m) =>
            m.ParentMenuId is int p && p != m.Id && menuById.TryGetValue(p, out var parent) ? parent.Label : null;

        int SectionOrder(MenuRecord m) =>
            m.ParentMenuId is int p && p != m.Id && menuById.TryGetValue(p, out var parent) ? parent.Order : m.Order;

        var screenMenus = menus.Where(IsScreen)
            .OrderBy(SectionOrder).ThenBy(m => SectionOf(m) == null ? 0 : 1).ThenBy(m => m.Order).ThenBy(m => m.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var screens = screenMenus.Select(m => new UserAccessScreenDto(
            m.Id, m.Label, m.Path, SectionOf(m), SystemAdminMenus.IsAdminOnly(m.Path), m.IsVisible,
            m.SubItems.OrderBy(s => s.Order).Select(s => s.Label).Distinct().ToList())).ToList();
        var screenById = screens.ToDictionary(s => s.MenuId);

        var userById = users.ToDictionary(u => u.Id);
        var cells = new List<UserAccessCellDto>();

        foreach (var group in permissions.Where(p => userById.ContainsKey(p.UserId) && screenById.ContainsKey(p.MenuId))
                     .GroupBy(p => (p.UserId, p.MenuId)))
        {
            var user = userById[group.Key.UserId];
            var screen = screenById[group.Key.MenuId];

            // As in the app, a system admin's access doesn't end with the dates
            var states = group.Select(p => (Level: Normalise(p.AccessLevel),
                State: MenuPermissionRule.StateOf(p.IsActive, p.From, p.To, user.IsSystemAdmin ? null : nowUtc))).ToList();
            var active = states.Where(p => p.State == MenuPermissionState.Counts).Select(p => p.Level).ToList();
            var granted = (active.Count > 0 ? active : group.Select(p => Normalise(p.AccessLevel)))
                .OrderByDescending(AccessLevels.Rank).First();

            string level;
            string? note = null;
            if (active.Count == 0)
            {
                level = AccessLevels.None;
                note = states.Any(p => p.State == MenuPermissionState.NotStarted) ? "Not started yet"
                    : states.Any(p => p.State == MenuPermissionState.Expired) ? "Expired"
                    : "Permission is switched off";
            }
            else if (!screen.IsVisible)
            {
                level = AccessLevels.None;
                note = "This menu is switched off for everyone";
            }
            else if (granted == AccessLevels.Hidden)
            {
                level = AccessLevels.Hidden;
                note = "Hidden from this user";
            }
            else if (screen.AdminOnly && !user.IsSystemAdmin)
            {
                level = AccessLevels.None;
                note = "System admins only";
            }
            else
            {
                level = granted;
            }

            if ((level is AccessLevels.Write or AccessLevels.Read) && !user.IsActive)
                note = "Login is deactivated";

            cells.Add(new UserAccessCellDto(user.Id, screen.MenuId, level, granted, note));
        }

        var usersOut = users.Select(u => new UserAccessUserDto(
                u.Id, u.UserName, u.StaffName, u.Email, u.IsActive, u.IsSystemAdmin,
                cells.Count(c => c.UserId == u.Id && c.Level == AccessLevels.Write),
                cells.Count(c => c.UserId == u.Id && c.Level == AccessLevels.Read)))
            .OrderBy(u => u.DisplayName ?? u.UserName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new UserAccessReportDto(usersOut, screens, cells);
    }

    /// <summary>Anything other than write or hidden opens the menu read-only, as the app's menu query does.</summary>
    private static string Normalise(string level) => level switch
    {
        AccessLevels.Write => AccessLevels.Write,
        AccessLevels.Hidden => AccessLevels.Hidden,
        _ => AccessLevels.Read
    };
}

// ----- Handler -----

public class UserAccessReportHandler : IRequestHandler<GetUserAccessReportQuery, UserAccessReportDto>
{
    private readonly IMediator _mediator;
    private readonly IUserAccessReportStore _store;

    private readonly TimeProvider _clock;

    public UserAccessReportHandler(IMediator mediator, IUserAccessReportStore store, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _mediator = mediator;
        _store = store;
    }

    public async Task<UserAccessReportDto> Handle(GetUserAccessReportQuery request, CancellationToken ct)
    {
        // Users come from User Account Master, so "deactivated" and "system admin" mean the same on both screens
        var accounts = await _mediator.Send(new GetUserAccountsQuery(), ct);
        var menus = await _store.MenusAsync(ct);
        var permissions = await _store.PermissionsAsync(ct);
        return UserAccessRules.Build(accounts.Users, menus, permissions, _clock.GetUtcNow().UtcDateTime);
    }
}
