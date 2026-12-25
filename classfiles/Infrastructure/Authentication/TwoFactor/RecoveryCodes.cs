using System.Security.Cryptography;
using System.Text;

namespace PropertyMaster.Infrastructure.Authentication.TwoFactor;

/// <summary>One-time codes for when the phone is not there. Shown once; only slow, salted hashes are stored.</summary>
public static class RecoveryCodes
{
    public const int Count = 10;
    public const int Length = 10;
    private const int Rounds = 100_000;
    private const string Alphabet = "23456789BCDFGHJKMNPQRTVWXY"; // no letters or digits that look alike

    public static (List<string> Codes, string Salt, List<string> Hashes) Create()
    {
        var salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        var codes = new HashSet<string>();
        while (codes.Count < Count) codes.Add(RandomNumberGenerator.GetString(Alphabet, Length));
        return (codes.Select(c => $"{c[..5]}-{c[5..]}").ToList(), salt, codes.Select(c => Hash(c, salt)).ToList());
    }

    /// <summary><paramref name="code"/> without the dash, in capitals.</summary>
    public static string Hash(string code, string salt) => Convert.ToBase64String(
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(code), Convert.FromBase64String(salt), Rounds, HashAlgorithmName.SHA256, 32));
}
