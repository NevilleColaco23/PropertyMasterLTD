using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace PropertyMaster.Infrastructure.Authentication.TwoFactor;

/// <summary>
/// Encrypts authenticator keys with the secret TwoFactor:EncryptionKey (32 random bytes, base64). Every API that uses
/// the same database needs the same secret. Without a usable one the API still runs: see TwoFactorService.
/// </summary>
public class TwoFactorKeyProtector
{
    public const string SettingName = "TwoFactor:EncryptionKey";
    private const int NonceSize = 12, TagSize = 16;
    private readonly byte[]? _secret;

    public TwoFactorKeyProtector(IConfiguration configuration, ILogger<TwoFactorKeyProtector> logger)
    {
        _secret = Read(configuration[SettingName]);
        if (_secret == null)
            logger.LogWarning("{Setting} is missing or is not 32 bytes in base64: two-step login can't be switched on, and only recovery codes work", SettingName);
    }

    public bool IsConfigured => _secret != null;

    private static byte[]? Read(string? value)
    {
        try { return Convert.FromBase64String(value ?? "") is { Length: 32 } secret ? secret : null; }
        catch (FormatException) { return null; }
    }

    // The owner is part of the encryption, so a key copied to another user's record can't be read
    private static byte[] Owner(int userId) => Encoding.UTF8.GetBytes($"two-step-key|{userId}");

    public string Protect(int userId, byte[] key)
    {
        if (_secret == null) throw new InvalidOperationException($"{SettingName} is not set.");
        var data = new byte[NonceSize + TagSize + key.Length];
        RandomNumberGenerator.Fill(data.AsSpan(0, NonceSize));
        using var aes = new AesGcm(_secret, TagSize);
        aes.Encrypt(data.AsSpan(0, NonceSize), key, data.AsSpan(NonceSize + TagSize), data.AsSpan(NonceSize, TagSize), Owner(userId));
        return Convert.ToBase64String(data);
    }

    /// <summary>Null when the secret is missing or not the one it was encrypted with.</summary>
    public byte[]? Unprotect(int userId, string? value)
    {
        if (_secret == null || string.IsNullOrEmpty(value)) return null;
        try
        {
            var data = Convert.FromBase64String(value);
            if (data.Length <= NonceSize + TagSize) return null;
            var key = new byte[data.Length - NonceSize - TagSize];
            using var aes = new AesGcm(_secret, TagSize);
            aes.Decrypt(data.AsSpan(0, NonceSize), data.AsSpan(NonceSize + TagSize), data.AsSpan(NonceSize, TagSize), key, Owner(userId));
            return key;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException) { return null; }
    }
}
