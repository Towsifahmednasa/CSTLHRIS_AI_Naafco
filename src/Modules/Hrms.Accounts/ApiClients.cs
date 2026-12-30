using System.Security.Cryptography;
using System.Text;
using Hrms.Platform;

namespace Hrms.Accounts;

/// <summary>
/// Another program that may use the API, such as an accounting system. It signs in with a name and a secret and may do what one own
/// role allows, never more. The secret is shown once and kept only as a fingerprint.
/// </summary>
public sealed class ApiClient : TenantEntity
{
    /// <summary>How long the old secret still works, so that the other program can change over without a break.</summary>
    public const int OverlapDays = 7;

    private ApiClient() { }

    public ApiClient(string tenant, string name, Guid roleId, DateOnly? expiresOn, DateOnly today)
    {
        ClientId = $"{tenant}.{RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 16)}";
        Update(name, roleId, true, expiresOn, today);
    }

    public string ClientId { get; private set; } = "";
    public string Name { get; private set; } = "";
    public Guid RoleId { get; private set; }
    public bool IsActive { get; private set; } = true;

    /// <summary>The last day on which it may sign in.</summary>
    public DateOnly? ExpiresOn { get; private set; }

    [Sensitive]
    public string SecretHash { get; private set; } = "";
    [Sensitive]
    public string? OldSecretHash { get; private set; }
    public DateTimeOffset? OldSecretUntil { get; private set; }

    /// <summary>Part of every token. A new stamp ends every session of this program.</summary>
    [Sensitive]
    public Guid Stamp { get; private set; } = Guid.NewGuid();
    public DateTimeOffset? LastUsedAt { get; internal set; }

    /// <summary>What it is called in the history of a record.</summary>
    public string UserId => "api:" + ClientId;

    public void Update(string name, Guid roleId, bool isActive, DateOnly? expiresOn, DateOnly today)
    {
        if (expiresOn != ExpiresOn && expiresOn < today)
            throw new DomainException("api.expired", "The last day must not be in the past.");
        (Name, RoleId, IsActive, ExpiresOn, Stamp) = (Words.Text(name, 100), roleId, isActive, expiresOn, Guid.NewGuid());
    }

    /// <summary>The new secret, for this one time.</summary>
    /// <param name="endOldNow">When somebody else may have seen the old one.</param>
    public string NewSecret(bool endOldNow, DateTimeOffset now)
    {
        var secret = "hrms_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var keepsOld = !endOldNow && SecretHash != "";
        (OldSecretHash, OldSecretUntil) = (keepsOld ? SecretHash : null, keepsOld ? now.AddDays(OverlapDays) : null);
        SecretHash = Hash(secret);
        if (endOldNow)
            Stamp = Guid.NewGuid();
        return secret;
    }

    public bool MayEnter(string secret, DateTimeOffset now, DateOnly today)
    {
        var hash = Hash(secret);
        return IsActive && !(ExpiresOn < today) && (Same(hash, SecretHash) || (OldSecretUntil > now && Same(hash, OldSecretHash!)));
    }

    // It is random and long, so that a slow hash as for a password would protect nothing more.
    private static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
    private static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));
}
