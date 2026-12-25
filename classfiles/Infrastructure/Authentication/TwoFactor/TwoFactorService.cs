using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PropertyMaster.Infrastructure.Models;

namespace PropertyMaster.Infrastructure.Authentication.TwoFactor;

public enum TwoFactorCheck
{
    Accepted,
    Wrong,
    LockedOut,

    /// <summary>An app code can't be checked, because TwoFactor:EncryptionKey is missing or wrong. Recovery codes still work.</summary>
    AppCodesUnavailable,

    /// <summary>The ticket was used already, or two-step login (or its setup) is not there any more: start again.</summary>
    StartAgain
}

/// <param name="Available">Whether it can be switched on: false without the right TwoFactor:EncryptionKey</param>
public sealed record TwoFactorStatus(bool Enabled, bool Available, int RecoveryCodesLeft);

/// <param name="Uri">What the QR code holds</param>
public sealed record TwoFactorSetup(string Key, string Uri);

/// <summary>Proof of a correct password, for the code step. Good for nothing else.</summary>
public sealed record TwoFactorTicket(int UserId, string Stamp, string Id, DateTimeOffset Expires);

public interface ITwoFactorService
{
    Task<bool> IsEnabledAsync(int userId);
    Task<TwoFactorStatus> StatusAsync(int userId);
    Task<IReadOnlyCollection<int>> EnabledUserIdsAsync(CancellationToken ct = default);

    string CreateTicket(ApplicationUserIdentity user);

    /// <summary>Null when it is not a ticket of ours or is older than five minutes.</summary>
    TwoFactorTicket? ReadTicket(string? ticket);

    /// <summary>Checks an app or recovery code and uses it up. Wrong codes count towards the account lock-out.</summary>
    Task<TwoFactorCheck> CheckAsync(ApplicationUserIdentity user, string? code, string? ticketId = null);

    /// <summary>A new key, which does nothing until its first code. Null when it can't be switched on or is on already.</summary>
    Task<TwoFactorSetup?> StartSetupAsync(ApplicationUserIdentity user);

    /// <summary>Switches it on with the first code. The recovery codes are returned only here.</summary>
    Task<(TwoFactorCheck result, IReadOnlyList<string> recoveryCodes)> FinishSetupAsync(ApplicationUserIdentity user, string? code);

    /// <summary>New recovery codes; the old ones stop working. Null when two-step login is not on.</summary>
    Task<IReadOnlyList<string>?> NewRecoveryCodesAsync(int userId);

    /// <summary>False when it was not on. Whether the caller may do this is checked before.</summary>
    Task<bool> TurnOffAsync(int userId);
}

public class TwoFactorService : ITwoFactorService
{
    public static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan SetupLifetime = TimeSpan.FromMinutes(15);
    private const string Issuer = "Property Master";
    private const string KeyCheckText = "property-master-two-step";

    private readonly ITwoFactorStore _store;
    private readonly TwoFactorKeyProtector _keys;
    private readonly IDataProtector _tickets;
    private readonly LockoutOptions _limits;
    private readonly TimeProvider _clock;
    private readonly ILogger<TwoFactorService> _logger;

    public TwoFactorService(ITwoFactorStore store, TwoFactorKeyProtector keys, IDataProtectionProvider protection,
        IOptions<IdentityOptions> identity, TimeProvider clock, ILogger<TwoFactorService> logger)
    {
        _store = store;
        _keys = keys;
        _tickets = protection.CreateProtector("PropertyMaster.TwoFactorTicket.v1");
        _limits = identity.Value.Lockout;
        _clock = clock;
        _logger = logger;
    }

    public async Task<bool> IsEnabledAsync(int userId) => await _store.GetAsync(userId) is { Enabled: true };

    public Task<IReadOnlyCollection<int>> EnabledUserIdsAsync(CancellationToken ct = default) => _store.EnabledUserIdsAsync(ct);

    public async Task<TwoFactorStatus> StatusAsync(int userId)
    {
        var login = await _store.GetAsync(userId);
        var on = login is { Enabled: true };
        return new TwoFactorStatus(on, _keys.IsConfigured && IsRightSecret(await _store.KeyCheckAsync()), on ? login!.RecoveryHashes.Count : 0);
    }

    // ----- The secret. The first setup stores a text encrypted with it; an API with another secret can't read that -----

    private bool IsRightSecret(string? check) =>
        check == null || (_keys.Unprotect(0, check) is { } text && Encoding.UTF8.GetString(text) == KeyCheckText);

    private async Task<bool> CanSetUpAsync()
    {
        if (!_keys.IsConfigured) return false;
        var check = await _store.KeyCheckAsync() ?? await _store.AddKeyCheckAsync(_keys.Protect(0, Encoding.UTF8.GetBytes(KeyCheckText)));
        if (IsRightSecret(check)) return true;

        _logger.LogError("{Setting} is not the secret that this database's two-step logins were made with", TwoFactorKeyProtector.SettingName);
        return false;
    }

    // ----- The ticket between the password and the code -----

    public string CreateTicket(ApplicationUserIdentity user) => _tickets.Protect(JsonSerializer.Serialize(
        new TwoFactorTicket(user.Id, user.SecurityStamp ?? "", Guid.NewGuid().ToString("N"), _clock.GetUtcNow() + TicketLifetime)));

    public TwoFactorTicket? ReadTicket(string? ticket)
    {
        if (string.IsNullOrEmpty(ticket)) return null;
        try
        {
            var read = JsonSerializer.Deserialize<TwoFactorTicket>(_tickets.Unprotect(ticket));
            return read != null && read.Expires > _clock.GetUtcNow() ? read : null;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException) { return null; }
    }

    // ----- Codes -----

    private static string Clean(string? code) =>
        new((code ?? "").Where(c => !char.IsWhiteSpace(c) && c != '-').Select(char.ToUpperInvariant).ToArray());

    private static bool IsAppCode(string code) => code.Length == 6 && code.All(char.IsAsciiDigit);

    public async Task<TwoFactorCheck> CheckAsync(ApplicationUserIdentity user, string? code, string? ticketId = null)
    {
        var login = await _store.GetAsync(user.Id);
        if (login is not { Enabled: true } || (ticketId != null && login.UsedTickets.Contains(ticketId))) return TwoFactorCheck.StartAgain;

        var typed = Clean(code);
        byte[]? key = null;
        if (IsAppCode(typed) && (key = _keys.Unprotect(user.Id, login.Key)) == null)
        {
            _logger.LogError("The authenticator key of user {UserId} can't be read: is {Setting} right?", user.Id, TwoFactorKeyProtector.SettingName);
            return TwoFactorCheck.AppCodesUnavailable;
        }

        return await CountedAsync(user.Id, async () => key != null
            ? Totp.Match(key, typed, _clock.GetUtcNow(), login.LastStep) is { } step && await _store.UseStepAsync(user.Id, login.Key, step, ticketId)
            : typed.Length == RecoveryCodes.Length
                && await _store.UseRecoveryCodeAsync(user.Id, RecoveryCodes.Hash(typed, login.RecoverySalt), ticketId));
    }

    private async Task<TwoFactorCheck> CountedAsync(int userId, Func<Task<bool>> check)
    {
        var attempt = await _store.StartAttemptAsync(userId, _limits);
        if (attempt == null) return TwoFactorCheck.LockedOut;

        if (await check())
        {
            await _store.ClearAttemptsAsync(userId);
            return TwoFactorCheck.Accepted;
        }

        var locked = await _store.FailAttemptAsync(attempt, _limits);
        _logger.LogWarning("Wrong two-step code for user {UserId}{Locked}", userId, locked ? "; the account is locked now" : "");
        return locked ? TwoFactorCheck.LockedOut : TwoFactorCheck.Wrong;
    }

    // ----- Switching on and off -----

    public async Task<TwoFactorSetup?> StartSetupAsync(ApplicationUserIdentity user)
    {
        if (!await CanSetUpAsync()) return null;

        var key = RandomNumberGenerator.GetBytes(Totp.KeyBytes);
        var saved = await _store.SaveSetupAsync(new TwoFactorLogin
        {
            UserId = user.Id, Key = _keys.Protect(user.Id, key), SetupUntil = (_clock.GetUtcNow() + SetupLifetime).UtcDateTime
        });
        if (!saved) return null;

        var text = Totp.Base32(key);
        var account = Uri.EscapeDataString($"{Issuer}:{user.Email ?? user.UserName}");
        return new TwoFactorSetup(text, $"otpauth://totp/{account}?secret={text}&issuer={Uri.EscapeDataString(Issuer)}&algorithm=SHA1&digits=6&period=30");
    }

    public async Task<(TwoFactorCheck result, IReadOnlyList<string> recoveryCodes)> FinishSetupAsync(ApplicationUserIdentity user, string? code)
    {
        var none = Array.Empty<string>();
        var now = _clock.GetUtcNow();
        var setup = await _store.GetAsync(user.Id);
        if (setup is not { Enabled: false } || !(setup.SetupUntil > now.UtcDateTime)) return (TwoFactorCheck.StartAgain, none);
        if (_keys.Unprotect(user.Id, setup.Key) is not { } key) return (TwoFactorCheck.AppCodesUnavailable, none);

        var typed = Clean(code);
        var (codes, salt, hashes) = RecoveryCodes.Create();
        var result = await CountedAsync(user.Id, async () => IsAppCode(typed) && Totp.Match(key, typed, now, 0) is { } step
            && await _store.EnableAsync(user.Id, setup.Key, step, salt, hashes, now.UtcDateTime));
        if (result != TwoFactorCheck.Accepted) return (result, none);

        _logger.LogInformation("User {UserId} switched two-step login on", user.Id);
        return (result, codes);
    }

    public async Task<IReadOnlyList<string>?> NewRecoveryCodesAsync(int userId)
    {
        var (codes, salt, hashes) = RecoveryCodes.Create();
        return await _store.ReplaceRecoveryCodesAsync(userId, salt, hashes) ? codes : null;
    }

    public Task<bool> TurnOffAsync(int userId) => _store.RemoveAsync(userId);
}
