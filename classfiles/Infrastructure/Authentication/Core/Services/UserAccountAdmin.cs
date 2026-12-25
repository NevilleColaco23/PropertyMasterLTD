using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Infrastructure.Authentication.RefreshTokens;
using PropertyMaster.Infrastructure.Authentication.TwoFactor;
using PropertyMaster.Infrastructure.Models;

namespace PropertyMaster.Infrastructure.Authentication.Core.Services;

/// <summary>
/// The User Account Master's changes to a login, made through Identity's UserManager so the user's stamps stay right.
/// Who may call it (system admins only) is checked by the API before this runs.
/// </summary>
public class UserAccountAdmin : IUserAccountAdmin
{
    private readonly UserManager<ApplicationUserIdentity> _userManager;
    private readonly IUserService _userService;
    private readonly IDeactivatedAccountCheck _deactivated;
    private readonly ILogger<UserAccountAdmin> _logger;
    private readonly IRefreshTokenService _refreshTokens;
    private readonly ITwoFactorService _twoFactor;
    private readonly ActivityDetails? _activity;

    public UserAccountAdmin(UserManager<ApplicationUserIdentity> userManager, IUserService userService,
        IDeactivatedAccountCheck deactivated, ILogger<UserAccountAdmin> logger, IRefreshTokenService refreshTokens,
        ITwoFactorService twoFactor, ActivityDetails? activity = null)
    {
        _userManager = userManager;
        _userService = userService;
        _deactivated = deactivated;
        _logger = logger;
        _refreshTokens = refreshTokens;
        _twoFactor = twoFactor;
        _activity = activity;
    }

    private async Task<ApplicationUserIdentity?> Find(int userId)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        // Old accounts have no security stamp, and Identity refuses to save a user without one. It is stored with the
        // change being made
        if (user != null && string.IsNullOrEmpty(user.SecurityStamp)) user.SecurityStamp = Guid.NewGuid().ToString();
        return user;
    }

    public async Task<bool> ExistsAsync(int userId, CancellationToken ct = default) => await Find(userId) != null;

    public async Task<UserAccountResult> SetActiveAsync(int userId, bool active, CancellationToken ct = default)
    {
        var user = await Find(userId);
        if (user == null) return UserAccountResult.NotFound();

        IdentityResult result;
        if (active)
        {
            result = await _userManager.SetLockoutEndDateAsync(user, null);
            if (result.Succeeded) result = await _userManager.ResetAccessFailedCountAsync(user);
        }
        else
        {
            // Lockout with no end date: Identity's own sign-in check then refuses the login
            result = await _userManager.SetLockoutEnabledAsync(user, true);
            if (result.Succeeded) result = await _userManager.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue);
        }

        _deactivated.Forget(userId);
        if (!result.Succeeded) return Failed(result, userId, active ? "activate" : "deactivate");
        if (!active) await _refreshTokens.RevokeAllForUserAsync(userId.ToString());

        _logger.LogInformation("User {UserId} was {Change} in User Account Master", userId, active ? "activated" : "deactivated");
        return UserAccountResult.Ok(active
            ? $"{user.UserName} can sign in again."
            : $"{user.UserName} is deactivated: they cannot sign in, and any open session stops within a minute.");
    }

    public async Task<UserAccountResult> SetPropertyAccessAsync(int userId, IReadOnlyList<PropertyAccessChange> access, int changedBy,
        CancellationToken ct = default)
    {
        var user = await Find(userId);
        if (user == null) return UserAccountResult.NotFound();

        var existing = (user.PropertyAccessList ?? new List<PropertyAccess>())
            .GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        var now = DateTime.UtcNow;

        // Entries kept keep their dates and creator; new ones are open for ten years, like sign-up's
        user.PropertyAccessList = access.Select(change =>
        {
            if (existing.TryGetValue(change.PropertyId, out var entry))
            {
                entry.IsActive = change.IsActive;
                if (change.IsActive && entry.To <= now) entry.To = now.AddYears(10);
                return entry;
            }
            return new PropertyAccess
            {
                Id = change.PropertyId, IsActive = change.IsActive, From = now, To = now.AddYears(10),
                CreatedDate = now, CreatedBy = changedBy
            };
        }).ToList();

        var result = await _userManager.UpdateAsync(user);
        if (!result.Succeeded) return Failed(result, userId, "change the property access of");

        _logger.LogInformation("Property access of user {UserId} set to [{Access}] by {ChangedBy}", userId,
            string.Join(", ", access.Select(a => $"{a.PropertyId}:{(a.IsActive ? "on" : "off")}")), changedBy);
        return UserAccountResult.Ok($"Saved the property access of {user.UserName}.");
    }

    public async Task<UserAccountResult> ResendActivationAsync(int userId, CancellationToken ct = default)
    {
        var user = await Find(userId);
        if (user == null) return UserAccountResult.NotFound();
        if (user.EmailConfirmed) return UserAccountResult.Refused($"{user.UserName} has already activated their account.");
        if (string.IsNullOrWhiteSpace(user.Email)) return UserAccountResult.Refused($"{user.UserName} has no email address to send it to.");

        var (success, message) = await _userService.ResendActivationEmail(user.Email);
        return success
            ? UserAccountResult.Ok($"A new activation link was sent to {user.Email}.")
            : UserAccountResult.Refused(message);
    }

    public async Task<UserAccountResult> TurnOffTwoFactorAsync(int userId, CancellationToken ct = default)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user == null) return UserAccountResult.NotFound();
        if (!await _twoFactor.TurnOffAsync(userId)) return UserAccountResult.Refused($"{user.UserName} does not have two-step login on.");

        _logger.LogWarning("Two-step login of user {UserId} was switched off in User Account Master", userId);
        _activity?.Describe("switched off", "switch off", "User Account", userId.ToString(), $"two-step login of {user.UserName} (user {userId})");
        try
        {
            await _refreshTokens.RevokeAllForUserAsync(userId.ToString());
        }
        catch (Exception ex)
        {
            // It is off already, so this must not read as a failure
            _logger.LogError(ex, "Two-step login of user {UserId} is off, but their sessions could not be ended", userId);
            return UserAccountResult.Ok($"Two-step login of {user.UserName} is off, but their open sessions could not be ended. "
                + "If the phone was stolen, deactivate the login and activate it again.");
        }
        return UserAccountResult.Ok($"Two-step login of {user.UserName} is off. They are signed out everywhere within 15 minutes and log in with only their password.");
    }

    public Task<IReadOnlyCollection<int>> TwoFactorUserIdsAsync(CancellationToken ct = default) => _twoFactor.EnabledUserIdsAsync(ct);

    private UserAccountResult Failed(IdentityResult result, int userId, string what)
    {
        var errors = string.Join(" ", result.Errors.Select(e => e.Description));
        _logger.LogWarning("Could not {What} user {UserId}: {Errors}", what, userId, errors);
        return UserAccountResult.Refused($"Could not {what} the user. {errors}".Trim());
    }
}

/// <summary>
/// Whether a signed-in user's login has been deactivated, checked on every authenticated request so deactivating
/// someone ends their open sessions too (a sign-in token is otherwise valid for a day). Cached for a minute per user.
/// </summary>
public interface IDeactivatedAccountCheck
{
    Task<bool> IsDeactivatedAsync(int userId);

    /// <summary>Drops the cached answer, after the user was activated or deactivated.</summary>
    void Forget(int userId);
}

public class DeactivatedAccountCheck : IDeactivatedAccountCheck
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(1);
    private readonly IMemoryCache _cache;
    private readonly IMongoDatabase _db;

    public DeactivatedAccountCheck(IMemoryCache cache, IMongoDatabase db)
    {
        _cache = cache;
        _db = db;
    }

    private static string Key(int userId) => $"account-deactivated:{userId}";

    public async Task<bool> IsDeactivatedAsync(int userId)
    {
        if (_cache.TryGetValue(Key(userId), out bool cached)) return cached;

        var user = await _db.GetCollection<BsonDocument>(MongoCollections.UsersCollection)
            .Find(Builders<BsonDocument>.Filter.Eq("_id", userId)).FirstOrDefaultAsync();

        var end = user == null ? null : UserAccountHandlers.LockoutEnd(user);
        var lockoutOn = user != null && (!user.TryGetValue("LockoutEnabled", out var le) || !le.IsBoolean || le.AsBoolean);
        var deactivated = lockoutOn && end is DateTime e && e > DateTime.UtcNow + UserAccountHandlers.DeactivatedAfter;

        _cache.Set(Key(userId), deactivated, CacheFor);
        return deactivated;
    }

    public void Forget(int userId) => _cache.Remove(Key(userId));
}
