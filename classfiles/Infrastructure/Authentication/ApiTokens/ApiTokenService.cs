using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.UserActivity;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.Settings;

namespace PropertyMaster.Infrastructure.Authentication.ApiTokens;

/// <summary>A request that cannot be met (bad name, bad lifetime, too many tokens). The message is safe to show the user.</summary>
public class ApiTokenRefusedException : Exception
{
    public ApiTokenRefusedException(string message) : base(message) { }
}

/// <summary>What the user sees once, when a token is issued. <see cref="AccessToken"/> is never available again.</summary>
public sealed record IssuedApiToken(string Id, string Name, string AccessToken, DateTime ExpiresAt);

public sealed record ApiTokenInfo(string Id, string Name, DateTime CreatedAt, DateTime ExpiresAt, DateTime? RevokedAt, bool Active);

/// <summary>
/// Long-lived tokens that can only read (GET). They exist so a tool that cannot refresh a 15-minute sign-in token,
/// such as an MCP server, can still be given access. Each one is listed, expires, and can be revoked at any time.
/// </summary>
public interface IApiTokenService
{
    Task<IssuedApiToken> IssueAsync(int userId, string uniqueName, string? name, int? days, string? ip);
    Task<IReadOnlyList<ApiTokenInfo>> ListAsync(int userId);

    /// <summary>False when the user has no such token, or it was already revoked.</summary>
    Task<bool> RevokeAsync(int userId, string uniqueName, string id);

    /// <summary>Whether a presented API token is still valid: known, the user's own, not revoked and not expired.</summary>
    Task<bool> IsActiveAsync(string tokenId, string userId);
}

public class ApiTokenService : IApiTokenService
{
    public const int DefaultDays = 30;
    public const int MaxActivePerUser = 10;
    public const int MaxNameLength = 60;

    private readonly IApiTokenStore _store;
    private readonly ITokenService _tokens;
    private readonly TokenLifetimeSettings _lifetimes;
    private readonly UserActivityService _activity;
    private readonly ILogger<ApiTokenService> _logger;
    private readonly TimeProvider _clock;

    public ApiTokenService(IApiTokenStore store, ITokenService tokens, TokenLifetimeSettings lifetimes,
        UserActivityService activity, ILogger<ApiTokenService> logger, TimeProvider clock)
        => (_store, _tokens, _lifetimes, _activity, _logger, _clock) = (store, tokens, lifetimes, activity, logger, clock);

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    public async Task<IssuedApiToken> IssueAsync(int userId, string uniqueName, string? name, int? days, string? ip)
    {
        var label = (name ?? "").Trim();
        if (label.Length == 0) throw new ApiTokenRefusedException("Give the token a name, for example the tool that will use it.");
        if (label.Length > MaxNameLength) throw new ApiTokenRefusedException($"The name can be at most {MaxNameLength} characters.");
        if (label.Any(char.IsControl)) throw new ApiTokenRefusedException("The name cannot contain control characters.");

        var lifetime = days ?? DefaultDays;
        if (lifetime < 1 || lifetime > _lifetimes.ApiTokenMaxDays)
            throw new ApiTokenRefusedException($"The token can last from 1 to {_lifetimes.ApiTokenMaxDays} days.");

        var userKey = userId.ToString();
        var now = Now;
        if (await _store.CountActiveAsync(userKey, now) >= MaxActivePerUser)
            throw new ApiTokenRefusedException($"You already have {MaxActivePerUser} active API tokens. Revoke one first.");

        var expiresAt = now.AddDays(lifetime);
        var record = new ApiToken
        {
            Id = ObjectId.GenerateNewId(),
            UserId = userKey,
            Name = label,
            TokenId = Guid.NewGuid().ToString("N"),
            CreatedAt = now,
            ExpiresAt = expiresAt,
            CreatedByIp = ip
        };
        var token = _tokens.CreateApiToken(userKey, uniqueName, record.TokenId, expiresAt);
        await _store.InsertAsync(record);

        await WriteActivityAsync(userId, uniqueName, ActivityType.Create, "Created a read-only API token", label, record.ExpiresAt, ip);
        _logger.LogInformation("User {UserId} created read-only API token {TokenRecord} ({Days} days)", userId, record.Id, lifetime);
        return new IssuedApiToken(record.Id.ToString(), label, token.AccessToken, expiresAt);
    }

    public async Task<IReadOnlyList<ApiTokenInfo>> ListAsync(int userId)
    {
        var now = Now;
        return (await _store.ListForUserAsync(userId.ToString()))
            .Select(t => new ApiTokenInfo(t.Id.ToString(), t.Name, t.CreatedAt, t.ExpiresAt, t.RevokedAt,
                Active: t.RevokedAt == null && t.ExpiresAt > now))
            .ToList();
    }

    public async Task<bool> RevokeAsync(int userId, string uniqueName, string id)
    {
        var revoked = await _store.TryRevokeAsync(userId.ToString(), id, Now);
        if (revoked)
        {
            await WriteActivityAsync(userId, uniqueName, ActivityType.Delete, "Revoked a read-only API token", id, null, null);
            _logger.LogInformation("User {UserId} revoked read-only API token {TokenRecord}", userId, id);
        }
        return revoked;
    }

    public async Task<bool> IsActiveAsync(string tokenId, string userId)
    {
        var record = await _store.FindByTokenIdAsync(tokenId);
        return record != null && record.UserId == userId && record.RevokedAt == null && record.ExpiresAt > Now;
    }

    /// <summary>The audit trail records who and which token, never the token itself.</summary>
    private Task WriteActivityAsync(int userId, string username, ActivityType type, string action, string tokenLabel, DateTime? expiresAt, string? ip)
        => _activity.LogActivityAsync(
            userId: userId,
            username: username,
            activityType: type,
            action: action,
            entityType: "ApiToken",
            metadata: new Dictionary<string, object>
            {
                ["token"] = tokenLabel,
                ["expiresAt"] = expiresAt?.ToString("O") ?? ""
            },
            module: "Authentication",
            ipAddress: ip);
}
