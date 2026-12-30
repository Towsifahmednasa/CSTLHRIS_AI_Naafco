using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace Hrms.Platform;

/// <summary>
/// Locks what the program must be able to read again, such as the key of a webhook. The key is not in the database, so a stolen
/// copy of the database opens nothing.
/// </summary>
public sealed class SecretBox(IConfiguration configuration)
{
    private const int NonceSize = 12, TagSize = 16;

    private readonly Lazy<byte[]> _key = new(() =>
        (configuration["Secrets:Key"] ?? configuration["SignIn:Key"]) is { Length: > 0 } text
            ? HKDF.DeriveKey(HashAlgorithmName.SHA256, Convert.FromBase64String(text), 32, info: "hrms secrets"u8.ToArray())
            : throw new InvalidOperationException("Set Secrets:Key or SignIn:Key to 32 random bytes in base64."));

    /// <param name="purpose">What was locked for one purpose does not open for another.</param>
    public string Seal(string text, string purpose)
    {
        var plain = Encoding.UTF8.GetBytes(text);
        var box = new byte[NonceSize + TagSize + plain.Length];
        RandomNumberGenerator.Fill(box.AsSpan(0, NonceSize));
        using var aes = new AesGcm(_key.Value, TagSize);
        aes.Encrypt(box.AsSpan(0, NonceSize), plain, box.AsSpan(NonceSize + TagSize), box.AsSpan(NonceSize, TagSize), Encoding.UTF8.GetBytes(purpose));
        return Convert.ToBase64String(box);
    }

    /// <summary>Null when it was locked with another key, or was changed.</summary>
    public string? Open(string? sealedText, string purpose)
    {
        var box = new byte[(sealedText?.Length ?? 0) * 3 / 4 + 3];
        if (string.IsNullOrEmpty(sealedText) || !Convert.TryFromBase64String(sealedText, box, out var length) || length < NonceSize + TagSize)
            return null;
        var plain = new byte[length - NonceSize - TagSize];
        try
        {
            using var aes = new AesGcm(_key.Value, TagSize);
            aes.Decrypt(box.AsSpan(0, NonceSize), box.AsSpan(NonceSize + TagSize, plain.Length), box.AsSpan(NonceSize, TagSize), plain, Encoding.UTF8.GetBytes(purpose));
            return Encoding.UTF8.GetString(plain);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
