using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace Hrms.Accounts;

/// <summary>The six digits that an authenticator app shows (RFC 6238).</summary>
public static class OneTimeCode
{
    private const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const int Seconds = 30;

    public static string NewSecret() => RandomNumberGenerator.GetString(Letters, 32);

    public static string Address(string secret, string company, string userName) =>
        $"otpauth://totp/{Uri.EscapeDataString($"{company}:{userName}")}?secret={secret}&issuer={Uri.EscapeDataString(company)}&algorithm=SHA1&digits=6&period={Seconds}";

    /// <summary>The step that the code belongs to, or null. A clock may be half a minute wrong, and no code counts twice.</summary>
    public static long? Match(string secret, string code, DateTimeOffset now, long lastStep)
    {
        var step = now.ToUnixTimeSeconds() / Seconds;
        for (var candidate = step - 1; candidate <= step + 1; candidate++)
        {
            if (candidate > lastStep && CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(At(secret, candidate)), System.Text.Encoding.UTF8.GetBytes(code)))
                return candidate;
        }
        return null;
    }

    public static string At(string secret, DateTimeOffset moment) => At(secret, moment.ToUnixTimeSeconds() / Seconds);

    private static string At(string secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
#pragma warning disable CA5350 // Authenticator apps know only SHA-1 for certain, and here it is not used for a signature.
        var hash = HMACSHA1.HashData(Decode(secret), counter);
#pragma warning restore CA5350
        var number = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 0xF)) & 0x7FFFFFFF;
        return (number % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    private static byte[] Decode(string secret)
    {
        var bytes = new List<byte>();
        var (buffer, bits) = (0, 0);
        foreach (var letter in secret)
        {
            buffer = ((buffer << 5) | Letters.IndexOf(letter)) & 0xFFFF;
            if ((bits += 5) >= 8)
                bytes.Add((byte)(buffer >> (bits -= 8)));
        }
        return [.. bytes];
    }
}
