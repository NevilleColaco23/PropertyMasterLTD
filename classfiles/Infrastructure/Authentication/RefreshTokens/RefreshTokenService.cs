using Microsoft.Extensions.Logging;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Domain.UserActivity;
using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.Settings;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace PropertyMaster.Infrastructure.Authentication.RefreshTokens;

/// <summary>The value to hand to the browser. It is never stored or logged.</summary>
public sealed record IssuedRefreshToken(string Value, DateTime ExpiresAt);

public sealed record RefreshedSession(SignInData Data, IssuedRefreshToken RefreshToken);

public interface IRefreshTokenService
{
    /// <summary>Starts a new token family for a fresh login.</summary>
    Task<IssuedRefreshToken> IssueAsync(SignInData signIn, string? ip);

    /// <summary>
    /// Exchanges a token for a new one in the same family. Null means the caller must log in again.
    /// <paramref name="resolveUser"/> reloads the user, returning null when they may no longer sign in.
    /// </summary>
    Task<RefreshedSession?> RotateAsync(string token, string? ip, Func<RefreshToken, Task<SignInData?>> resolveUser);

    /// <summary>Revokes the family the token belongs to (logout).</summary>
    Task RevokeSessionAsync(string token);

    Task RevokeAllForUserAsync(string userId);
}

public class RefreshTokenService : IRefreshTokenService
{
    private const int TokenBytes = 64;

    private readonly IRefreshTokenStore _store;
    private readonly TokenLifetimeSettings _lifetimes;
    private readonly UserActivityService _activity;
    private readonly ILogger<RefreshTokenService> _logger;
    private readonly TimeProvider _clock;

    public RefreshTokenService(IRefreshTokenStore store, TokenLifetimeSettings lifetimes, UserActivityService activity,
        ILogger<RefreshTokenService> logger, TimeProvider clock)
        => (_store, _lifetimes, _activity, _logger, _clock) = (store, lifetimes, activity, logger, clock);

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public async Task<IssuedRefreshToken> IssueAsync(SignInData signIn, string? ip)
    {
        var (value, record) = NewToken(signIn.UserId, Guid.NewGuid().ToString("N"), Now, ip);
        record.SecurityStamp = signIn.SecurityStamp;
        record.Username = signIn.Username;
        await _store.InsertAsync(record);
        return new IssuedRefreshToken(value, record.ExpiresAt);
    }

    public async Task<RefreshedSession?> RotateAsync(string token, string? ip, Func<RefreshToken, Task<SignInData?>> resolveUser)
    {
        var hash = Hash(token);
        var current = await _store.FindByHashAsync(hash);
        if (current == null) return null;

        if (current.RevokedAt != null)
        {
            await _store.RevokeFamilyAsync(current.FamilyId, Now);
            // Only a rotated token is a theft signal. One revoked by logout or deactivation is just stale.
            if (current.ReplacedByHash != null) await ReportReuseAsync(current, ip);
            return null;
        }

        if (current.ExpiresAt <= Now || FamilyEnd(current.FamilyCreatedAt) <= Now) return null;

        var signIn = await resolveUser(current);
        if (signIn == null || signIn.SecurityStamp != current.SecurityStamp)
        {
            await _store.RevokeFamilyAsync(current.FamilyId, Now);
            return null;
        }

        var (value, next) = NewToken(current.UserId, current.FamilyId, current.FamilyCreatedAt, ip);
        next.SecurityStamp = current.SecurityStamp;
        next.Username = current.Username;

        // The new token is stored BEFORE the old one is claimed, so a family revocation that happens at the same
        // moment either catches the new token too or makes the claim fail. No token can slip through.
        await _store.InsertAsync(next);
        if (!await _store.TryRevokeAsync(hash, Now, next.TokenHash))
        {
            await _store.RevokeFamilyAsync(current.FamilyId, Now);
            await ReportReuseAsync(current, ip);
            return null;
        }

        return new RefreshedSession(signIn, new IssuedRefreshToken(value, next.ExpiresAt));
    }

    public async Task RevokeSessionAsync(string token)
    {
        var current = await _store.FindByHashAsync(Hash(token));
        if (current != null) await _store.RevokeFamilyAsync(current.FamilyId, Now);
    }

    public Task RevokeAllForUserAsync(string userId) => _store.RevokeAllForUserAsync(userId, Now);

    private DateTime FamilyEnd(DateTime familyCreatedAt) => familyCreatedAt.AddDays(_lifetimes.RefreshFamilyMaxDays);

    private (string Value, RefreshToken Record) NewToken(string userId, string familyId, DateTime familyCreatedAt, string? ip)
    {
        var value = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));
        var sliding = Now.AddDays(_lifetimes.RefreshTokenDays);
        var absolute = FamilyEnd(familyCreatedAt);

        return (value, new RefreshToken
        {
            UserId = userId,
            TokenHash = Hash(value),
            FamilyId = familyId,
            FamilyCreatedAt = familyCreatedAt,
            CreatedAt = Now,
            ExpiresAt = sliding < absolute ? sliding : absolute,
            CreatedByIp = ip
        });
    }

    private async Task ReportReuseAsync(RefreshToken token, string? ip)
    {
        _logger.LogWarning("SECURITY: a used refresh token was presented again for user {UserId} from {Ip}; session family {FamilyId} revoked",
            token.UserId, ip, token.FamilyId);

        await _activity.LogActivityAsync(
            userId: int.TryParse(token.UserId, out var id) ? id : 0,
            username: token.Username ?? "Unknown",
            activityType: ActivityType.Other,
            action: "Security: refresh token reuse detected, session revoked",
            entityType: "Security",
            metadata: new Dictionary<string, object> { ["familyId"] = token.FamilyId },
            isSuccess: false,
            errorMessage: "A refresh token that had already been used was presented again.",
            module: "Authentication",
            ipAddress: ip);
    }
}
