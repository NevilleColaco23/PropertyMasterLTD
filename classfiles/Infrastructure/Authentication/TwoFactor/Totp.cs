using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace PropertyMaster.Infrastructure.Authentication.TwoFactor;

/// <summary>
/// The codes of an authenticator app (RFC 6238: SHA-1, 6 digits, 30 seconds). Not Identity's own check, because that
/// one accepts two steps either way and doesn't tell which step matched, which is needed to refuse a used code.
/// </summary>
public static class Totp
{
    public const int KeyBytes = 20;
    public const int StepSeconds = 30;

    /// <summary>How many steps a code may be early or late.</summary>
    public const int AllowedSteps = 1;

    public static long StepAt(DateTimeOffset time) => time.ToUnixTimeSeconds() / StepSeconds;

    public static string Code(byte[] key, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> hash = stackalloc byte[HMACSHA1.HashSizeInBytes];
        HMACSHA1.HashData(key, counter, hash);

        var number = BinaryPrimitives.ReadInt32BigEndian(hash[(hash[^1] & 0x0F)..]) & 0x7FFFFFFF;
        return (number % 1_000_000).ToString("D6");
    }

    /// <summary>The step this code belongs to, if it is close enough to now and later than the last one used.</summary>
    public static long? Match(byte[] key, string code, DateTimeOffset now, long lastUsedStep)
    {
        long? match = null;
        var typed = Encoding.ASCII.GetBytes(code);
        for (var step = StepAt(now) - AllowedSteps; step <= StepAt(now) + AllowedSteps; step++)
        {
            if (CryptographicOperations.FixedTimeEquals(typed, Encoding.ASCII.GetBytes(Code(key, step))) && step > lastUsedStep)
                match ??= step;
        }
        return match;
    }

    /// <summary>The key as authenticator apps expect it when it is typed in.</summary>
    public static string Base32(byte[] data)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var text = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            for (bits += 8; bits >= 5; bits -= 5) text.Append(alphabet[(buffer >> (bits - 5)) & 31]);
            buffer &= (1 << bits) - 1;
        }
        if (bits > 0) text.Append(alphabet[(buffer << (5 - bits)) & 31]);
        return text.ToString();
    }
}
