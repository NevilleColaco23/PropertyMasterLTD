using System.Buffers.Text;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using PropertyMaster.Application;
using PropertyMaster.Application.UserAccounts;
using PropertyMaster.Infrastructure.Authentication.ApiTokens;
using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.RefreshTokens;
using PropertyMaster.Infrastructure.Models;
using PropertyMaster.Infrastructure.Services;

namespace PropertyMaster.Infrastructure.Authentication.Core.Services;

/// <summary>
/// "Forgot password" (emails a link that works once and for one hour, and sets the new password) and changing the
/// password while signed in.
/// </summary>
public interface IPasswordResetService
{
    /// <summary>
    /// Emails a reset link if the address has an account that may be reset. Says nothing about the outcome, because
    /// anyone can ask: the real outcome is in the API log. The time it takes would tell too, so the API answers first
    /// and calls this afterwards (WebApi/Email/PasswordResetRequests).
    /// </summary>
    Task RequestAsync(string email);

    Task<(bool success, string message)> ResetAsync(int userId, string token, string newPassword);

    /// <summary>For a signed-in user. The current password is checked like a sign-in, including the lock-out.</summary>
    Task<(bool success, string message)> ChangeAsync(int userId, string username, string currentPassword, string newPassword);
}

public class PasswordResetService : IPasswordResetService
{
    public const int MaxEmailsPerWindow = 3;
    public static readonly TimeSpan EmailWindow = TimeSpan.FromHours(1);

    public const string InvalidLinkMessage = "This link is not valid any more. It works once, for one hour. Please request a new one.";
    public const string SuccessMessage = "Your password is changed. You can log in with it now.";
    public const string WrongPasswordMessage = "Your current password is not correct.";
    public const string LockedMessage = "Your account is locked for a few minutes after too many wrong passwords. Please try again later.";

    private readonly UserManager<ApplicationUserIdentity> _users;
    private readonly IMongoDatabase _db;
    private readonly IEmailQueueService _emails;
    private readonly IRefreshTokenService _refreshTokens;
    private readonly IApiTokenService _apiTokens;
    private readonly IUserService _signIn;
    private readonly IConfiguration _configuration;
    private readonly ILogger<PasswordResetService> _logger;

    public PasswordResetService(UserManager<ApplicationUserIdentity> users, IMongoDatabase db, IEmailQueueService emails,
        IRefreshTokenService refreshTokens, IApiTokenService apiTokens, IUserService signIn, IConfiguration configuration,
        ILogger<PasswordResetService> logger)
        => (_users, _db, _emails, _refreshTokens, _apiTokens, _signIn, _configuration, _logger)
            = (users, db, emails, refreshTokens, apiTokens, signIn, configuration, logger);

    private string FrontendBaseUrl =>
        _configuration["FrontendSettings:BaseUrl"]?.Trim('/') is { Length: > 0 } url ? url : "http://localhost:4200";

    public async Task RequestAsync(string email)
    {
        try
        {
            var user = await FindAsync(email.Trim());
            if (user == null || string.IsNullOrWhiteSpace(user.Email))
            {
                _logger.LogInformation("Password reset asked for an address without an account");
                return;
            }
            if (!MayReset(user)) return;

            // To the address on the account, not the typed one: it is what the limit counts
            var recent = await _emails.CountRecentAsync(user.Email, PasswordResetEmail.Type, EmailWindow);
            if (recent >= MaxEmailsPerWindow)
            {
                _logger.LogWarning("Password reset email for user {UserId} skipped: {Count} sent in the last hour", user.Id, recent);
                return;
            }

            user = await WithStampsAsync(user);
            if (user == null) return;

            var token = await _users.GeneratePasswordResetTokenAsync(user);
            var link = $"{FrontendBaseUrl}/reset-password?userId={user.Id}&token={Base64Url.EncodeToString(Encoding.UTF8.GetBytes(token))}";
            await _emails.QueueEmailAsync(user.Email!, PasswordResetEmail.Subject,
                PasswordResetEmail.BuildHtml(user.UserName, link), PasswordResetEmail.Type);
            _logger.LogInformation("Password reset email queued for user {UserId}", user.Id);
        }
        catch (Exception ex)
        {
            // Not passed on: an error for some addresses only would tell which ones have an account
            _logger.LogError(ex, "Could not send a password reset email");
        }
    }

    public async Task<(bool success, string message)> ResetAsync(int userId, string token, string newPassword)
    {
        // Every reason to refuse the link gives the same answer, so user ids can't be probed
        var user = await _users.FindByIdAsync(userId.ToString());
        if (user == null || !MayReset(user) || string.IsNullOrEmpty(user.SecurityStamp) || Decode(token) is not { } identityToken)
            return (false, InvalidLinkMessage);

        // Stored together with the new password, and only if the token is right. Only a lock after wrong passwords gets
        // here: a deactivated login, or one that was never activated, is refused above
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;

        // Also changes the security stamp, which makes this and any other reset link useless
        var result = await _users.ResetPasswordAsync(user, identityToken, newPassword);
        if (!result.Succeeded)
        {
            _logger.LogWarning("Password reset for user {UserId} failed: {Errors}", userId, string.Join(", ", result.Errors.Select(e => e.Code)));
            var passwordErrors = result.Errors.Where(e => e.Code.StartsWith("Password", StringComparison.Ordinal)).Select(e => e.Description).ToList();
            if (passwordErrors.Count > 0) return (false, string.Join(" ", passwordErrors));
            return (false, result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken))
                ? InvalidLinkMessage
                : "Could not change the password. Please request a new link, or contact your administrator.");
        }

        _logger.LogInformation("Password of user {UserId} was reset", userId);
        await EndAccessAsync(user);
        return (true, SuccessMessage);
    }

    public async Task<(bool success, string message)> ChangeAsync(int userId, string username, string currentPassword, string newPassword)
    {
        // First, so a new password that can't be used never costs a try of the current one
        var errors = new List<string>();
        foreach (var rule in _users.PasswordValidators)
            errors.AddRange((await rule.ValidateAsync(_users, new ApplicationUserIdentity(), newPassword)).Errors.Select(e => e.Description));
        if (errors.Count > 0) return (false, string.Join(" ", errors));

        var (signIn, signedInId) = await _signIn.CheckPasswordAsync(username, currentPassword);
        if (signIn == MySignInResult.LockedOut) return (false, LockedMessage);

        // The name in the token could be someone else's address: the password must be that of the user who is asking
        var user = signIn == MySignInResult.Success && signedInId == userId ? await _users.FindByIdAsync(userId.ToString()) : null;
        if (user != null) user = await WithStampsAsync(user);
        if (user == null || IsGuest(user)) return (false, WrongPasswordMessage);

        // Also changes the security stamp, so a session that is being refreshed right now ends too
        var result = await _users.ChangePasswordAsync(user, currentPassword, newPassword);
        if (!result.Succeeded)
        {
            _logger.LogWarning("Password change of user {UserId} failed: {Errors}", userId, string.Join(", ", result.Errors.Select(e => e.Code)));
            return (false, "Could not change the password. Please try again, or contact your administrator.");
        }

        _logger.LogInformation("User {UserId} changed their password", userId);
        await EndAccessAsync(user);
        return (true, SuccessMessage);
    }

    /// <summary>Signs the user out everywhere: whoever knew the old password must not stay in.</summary>
    private async Task EndAccessAsync(ApplicationUserIdentity user)
    {
        try
        {
            await _refreshTokens.RevokeAllForUserAsync(user.Id.ToString());
            foreach (var token in (await _apiTokens.ListAsync(user.Id)).Where(t => t.Active))
                await _apiTokens.RevokeAsync(user.Id, user.UserName ?? "", token.Id);
        }
        catch (Exception ex)
        {
            // The password is changed already, so the user must not be told that it failed
            _logger.LogError(ex, "The password of user {UserId} was reset, but not all sessions and API tokens could be ended", user.Id);
        }
    }

    /// <summary>
    /// Not the shared demo guest (its password is a setting), not a login that an admin deactivated, and not one that was
    /// never activated (that takes the activation link).
    /// </summary>
    private bool MayReset(ApplicationUserIdentity user)
    {
        var refused = IsGuest(user) ? "demo guest"
            : user.LockoutEnd > DateTimeOffset.UtcNow + UserAccountHandlers.DeactivatedAfter ? "deactivated"
            : !user.EmailConfirmed ? "not activated"
            : null;
        if (refused != null) _logger.LogWarning("Password reset refused for user {UserId}: {Reason}", user.Id, refused);
        return refused == null;
    }

    private bool IsGuest(ApplicationUserIdentity user) =>
        _configuration["GuestSettings:Username"] is { } guest && !string.IsNullOrWhiteSpace(guest)
        && string.Equals(user.Email, guest, StringComparison.OrdinalIgnoreCase);

    private IMongoCollection<BsonDocument> Documents => _db.GetCollection<BsonDocument>(MongoCollections.UsersCollection);

    private async Task<ApplicationUserIdentity?> FindAsync(string email)
    {
        var user = await _users.FindByEmailAsync(email);
        if (user != null) return user;

        // Old accounts have no normalized email, so Identity can't find them by address (see UserService.SignIn)
        using var found = await Documents.FindAsync(Builders<BsonDocument>.Filter.Eq("Email", email),
            new FindOptions<BsonDocument> { Limit = 1, Projection = Builders<BsonDocument>.Projection.Include("_id") });
        var document = await found.FirstOrDefaultAsync();
        return document == null ? null : await _users.FindByIdAsync(document["_id"].ToString()!);
    }

    /// <summary>
    /// Old accounts can also miss the stamps that Identity needs to make a token and to save the user. They are added
    /// to the document itself, because Identity refuses to save a user without them.
    /// </summary>
    private async Task<ApplicationUserIdentity?> WithStampsAsync(ApplicationUserIdentity user)
    {
        var added = false;
        foreach (var stamp in new[] { "SecurityStamp", "ConcurrencyStamp" })
        {
            var f = Builders<BsonDocument>.Filter;
            var result = await Documents.UpdateOneAsync(f.Eq("_id", user.Id) & f.Eq(stamp, BsonNull.Value), // also when it is missing
                Builders<BsonDocument>.Update.Set(stamp, Guid.NewGuid().ToString()));
            added |= result.ModifiedCount > 0;
        }
        return added ? await _users.FindByIdAsync(user.Id.ToString()) : user;
    }

    private static string? Decode(string token)
    {
        try { return Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token)); }
        catch (FormatException) { return null; }
    }
}
