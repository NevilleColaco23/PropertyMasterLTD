using MongoDB.Driver;
using PropertyMaster.Application.Common.MenuPermissions;
using PropertyMaster.Application.Common.PropertyAccess;
using PropertyMaster.Application.UserAccounts;

namespace PropertyMaster.Application.Assistant;

public enum DocumentAccessResult
{
    Allowed,
    /// <summary>The shared demo guest login. Never.</summary>
    DemoGuest,
    /// <summary>No "write" on the Property Master page (a system admin always has it).</summary>
    NoWritePermission,
    /// <summary>The property is not in the caller's active PropertyAccessList (a system admin needs no entry).</summary>
    NoPropertyAccess,
    /// <summary>The demo property takes a system admin.</summary>
    DemoPropertyNeedsAdmin
}

public interface IUserPropertyIds
{
    /// <summary>The active entries of the user's PropertyAccessList, read from the database.</summary>
    Task<IReadOnlyList<int>> ActiveAsync(int userId, CancellationToken ct = default);
}

public sealed class MongoUserPropertyIds : IUserPropertyIds
{
    private readonly IMongoDatabase _db;
    public MongoUserPropertyIds(IMongoDatabase db) => _db = db;
    public Task<IReadOnlyList<int>> ActiveAsync(int userId, CancellationToken ct = default) => UserPropertyAccess.ForUserAsync(_db, userId, ct);
}

/// <summary>Who may import or delete documents of a property.</summary>
public interface IDocumentWriteAccess
{
    Task<DocumentAccessResult> CheckAsync(AssistantCaller caller, int propertyId, CancellationToken ct = default);
}

/// <summary>
/// The rule, in this order:
/// 1. Never the demo guest login (or a missing user).
/// 2. "write" on the Property Master page: Menu Access Mapping, or always for a system admin.
/// 3. The property must be in the caller's active PropertyAccessList, except for a system admin, who may use every property.
/// 4. The demo property additionally takes a system admin.
/// Everything is read from the database, never from the request.
/// </summary>
public sealed class DocumentWriteAccess : IDocumentWriteAccess
{
    /// <summary>The menu the write permission is read from (same as Property Master's API).</summary>
    public const string PageRoute = "property-master";

    private readonly ISystemAdminStore _admins;
    private readonly IMenuPageAccess _pages;
    private readonly IUserPropertyIds _properties;
    private readonly DocumentOptions _options;

    public DocumentWriteAccess(ISystemAdminStore admins, IMenuPageAccess pages, IUserPropertyIds properties, DocumentOptions options)
    {
        _admins = admins;
        _pages = pages;
        _properties = properties;
        _options = options;
    }

    public async Task<DocumentAccessResult> CheckAsync(AssistantCaller caller, int propertyId, CancellationToken ct = default)
    {
        if (caller.IsDemoGuest) return DocumentAccessResult.DemoGuest;
        if (caller.UserId <= 0) return DocumentAccessResult.NoWritePermission;

        var admin = await _admins.IsSystemAdminAsync(caller.UserId, ct);
        if (!admin && !(await _pages.ForUser(caller.UserId, PageRoute, ct)).CanEdit)
            return DocumentAccessResult.NoWritePermission;

        if (!admin && !(await _properties.ActiveAsync(caller.UserId, ct)).Contains(propertyId))
            return DocumentAccessResult.NoPropertyAccess;

        if (propertyId == _options.DemoPropertyId && !admin)
            return DocumentAccessResult.DemoPropertyNeedsAdmin;

        return DocumentAccessResult.Allowed;
    }
}
