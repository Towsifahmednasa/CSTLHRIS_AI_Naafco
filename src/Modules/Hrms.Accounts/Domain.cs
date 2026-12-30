using System.Security.Cryptography;
using System.Text;
using Hrms.Platform;
using Microsoft.AspNetCore.Identity;

namespace Hrms.Accounts;

/// <summary>Somebody who can sign in. Accounts are closed, never deleted, so the history keeps its names.</summary>
public sealed class Account : TenantEntity
{
    private const int AllowedFailures = 5;
    private static readonly TimeSpan LockTime = TimeSpan.FromMinutes(15);
    private static readonly PasswordHasher<Account> Hasher = new();

    private Account() { }

    public Account(string userName, string displayName, Guid? employmentId, IReadOnlyCollection<string> roles, string password, bool temporary)
    {
        UserName = Normalize(userName);
        if (UserName.Length is 0 or > 100 || UserName.Any(char.IsWhiteSpace))
            throw new DomainException("account.name", "A user name has 1 to 100 characters and no spaces.");
        Update(displayName, employmentId, roles, true);
        SetPassword(password, temporary);
    }

    /// <summary>Lower case, and never changes: requests and the audit log refer to it.</summary>
    public string UserName { get; private set; } = "";
    public string DisplayName { get; private set; } = "";
    public Guid? EmploymentId { get; private set; }
    [AuditedList]
    public List<string> Roles { get; private set; } = [];

    /// <summary>The roles that the company has made up.</summary>
    [AuditedList]
    public List<Guid> CustomRoleIds { get; private set; } = [];
    public bool IsActive { get; private set; } = true;

    /// <summary>Someone else knows this password, so the owner must replace it at the next sign-in.</summary>
    public bool IsTemporary { get; private set; }

    [Sensitive]
    public string PasswordHash { get; private set; } = "";

    /// <summary>Part of every token. A new stamp ends every session of this account.</summary>
    [Sensitive]
    public Guid Stamp { get; private set; }
    public int Failures { get; private set; }
    public DateTimeOffset? LockedUntil { get; private set; }
    public DateTimeOffset? LastSignInAt { get; private set; }

    /// <summary>What the authenticator app knows too, locked. It counts only once a code has proved that the app has it.</summary>
    [Sensitive]
    public string? AppSecret { get; private set; }
    public bool HasSecondStep { get; private set; }

    /// <summary>The last code used, so that nobody who saw it can use it again.</summary>
    [Sensitive]
    public long LastStep { get; private set; }

    /// <summary>Fingerprints of the codes for the day on which the phone is lost. Each works once.</summary>
    [Sensitive]
    public List<string> RecoveryCodes { get; private set; } = [];

    /// <summary>Who this is at the company's own sign-in provider. Known from the first sign-in through it.</summary>
    [Sensitive]
    public string? SsoSubject { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public static string Normalize(string? userName) => (userName ?? "").Trim().ToLowerInvariant();

    /// <param name="customRoleIds">Left out: they stay as they are.</param>
    public void Update(string displayName, Guid? employmentId, IReadOnlyCollection<string> roles, bool isActive, IReadOnlyCollection<Guid>? customRoleIds = null)
    {
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Trim().Length > 200)
            throw new DomainException("text.invalid", "A name is required and may hold 200 characters.");
        if (roles.Any(r => !Platform.Roles.All.Contains(r)))
            throw new DomainException("account.role", "This role is not known.");
        (DisplayName, EmploymentId, Roles, IsActive) = (displayName.Trim(), employmentId, roles.Distinct().Order().ToList(), isActive);
        CustomRoleIds = customRoleIds?.Distinct().ToList() ?? CustomRoleIds;
        Stamp = Guid.NewGuid();
    }

    public void SetPassword(string password, bool temporary)
    {
        if (password is not { Length: >= 12 and <= 128 })
            throw new DomainException("account.password", "A password has 12 to 128 characters.");
        if (PasswordHash != "" && Matches(password))
            throw new DomainException("account.password_same", "Choose a password you do not use now.");
        PasswordHash = Hasher.HashPassword(this, password);
        (IsTemporary, Failures, LockedUntil, Stamp) = (temporary, 0, null, Guid.NewGuid());
    }

    public bool IsLocked(DateTimeOffset now) => LockedUntil > now;

    /// <summary>Counts wrong passwords, and refuses even the right one while the account is locked.</summary>
    public bool TrySignIn(string password, DateTimeOffset now)
    {
        var matches = Matches(password);
        if (!IsActive || IsLocked(now))
            return false;
        if (!matches)
            Wrong(now);
        else if (!HasSecondStep)
            Failures = 0;
        return matches;
    }

    /// <summary>A wrong code counts like a wrong password, or somebody who knows the password could try all codes.</summary>
    private void Wrong(DateTimeOffset now)
    {
        if (++Failures >= AllowedFailures)
            (Failures, LockedUntil) = (0, now + LockTime);
    }

    public void SignedIn(DateTimeOffset now) => (Failures, LockedUntil, LastSignInAt) = (0, null, now);

    public void EndSessions() => Stamp = Guid.NewGuid();

    /// <summary>A secret for the app. Nothing changes at the sign-in until <see cref="ConfirmApp"/>.</summary>
    public string OfferApp(SecretBox box)
    {
        if (HasSecondStep)
            throw new DomainException("security.has_app", "An app is connected already. Remove it first.");
        // The same one while it was not confirmed: somebody who opens the page twice has scanned the first.
        var secret = box.Open(AppSecret, AppPurpose);
        if (secret is null)
            AppSecret = box.Seal(secret = OneTimeCode.NewSecret(), AppPurpose);
        return secret;
    }

    /// <summary>The codes for a lost phone, for this one time.</summary>
    public IReadOnlyList<string>? ConfirmApp(string code, SecretBox box, DateTimeOffset now)
    {
        if (HasSecondStep || !MatchesApp(code, box, now))
            return null;
        HasSecondStep = true;
        return NewRecoveryCodes();
    }

    public IReadOnlyList<string> NewRecoveryCodes()
    {
        var codes = Enumerable.Range(0, 10).Select(_ => RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 10)).ToList();
        RecoveryCodes = codes.Select(Hash).ToList();
        return codes.Select(c => $"{c[..5]}-{c[5..]}").ToList();
    }

    public void RemoveApp() => (HasSecondStep, AppSecret, LastStep, RecoveryCodes) = (false, null, 0, []);

    /// <summary>Null: the code is wrong. True: it was one of the codes for a lost phone.</summary>
    public bool? CheckCode(string code, SecretBox box, DateTimeOffset now)
    {
        if (!IsActive || IsLocked(now))
            return null;
        if (MatchesApp(code, box, now))
            return false;
        var hash = Hash(code.Replace("-", "", StringComparison.Ordinal).Trim().ToLowerInvariant());
        if (RecoveryCodes.Contains(hash))
        {
            RecoveryCodes = RecoveryCodes.Where(c => c != hash).ToList();
            return true;
        }
        Wrong(now);
        return null;
    }

    public void Bind(string ssoSubject) => SsoSubject = ssoSubject;

    /// <summary>For somebody who has a new identity at the provider.</summary>
    public void Unbind() => SsoSubject = null;

    private const string AppPurpose = "authenticator";

    private bool MatchesApp(string code, SecretBox box, DateTimeOffset now)
    {
        if (box.Open(AppSecret, AppPurpose) is not { } secret || OneTimeCode.Match(secret, code.Replace(" ", "", StringComparison.Ordinal), now, LastStep) is not { } step)
            return false;
        LastStep = step;
        return true;
    }

    // Fifty random bits that work once and lock the account after five wrong ones need no slow hash.
    private static string Hash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));

    /// <summary>Takes as long as a real check, so that the answer time does not tell which user names exist.</summary>
    public static void PretendToCheck(string password) => Hasher.VerifyHashedPassword(null!, Decoy, password);

    private static readonly string Decoy = Hasher.HashPassword(null!, Guid.NewGuid().ToString());

    private bool Matches(string password) =>
        Hasher.VerifyHashedPassword(this, PasswordHash, password) != PasswordVerificationResult.Failed;
}
