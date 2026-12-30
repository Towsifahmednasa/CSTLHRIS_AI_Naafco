using Hrms.Platform;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Accounts;

public enum SecondStep { Nobody, Privileged, Everybody }

/// <param name="Claim">What the provider calls the name that is compared with the user name here, such as "email".</param>
public sealed record SsoData(bool IsOn, string Authority, string ClientId, string Claim, string ButtonText)
{
    public SsoData Checked() => !IsOn && string.IsNullOrWhiteSpace(Authority) ? new(false, "", "", "email", "")
        : new(IsOn, Outside.Address(Authority).TrimEnd('/'), Words.Text(ClientId), Words.Text(Claim, 50), Words.Text(ButtonText, 60));
}

/// <param name="SecondStep">Who needs a code from a phone beside the password. Privileged: everybody with a role.</param>
/// <param name="OnlySso">Passwords are for administrators only, for the day on which the provider does not answer.</param>
public sealed record SecurityData(int LeastPassword, int SessionHours, SecondStep SecondStep, bool OnlySso, SsoData Sso)
{
    public static readonly SecurityData Default = new(12, 10, SecondStep.Nobody, false, new(false, "", "", "email", ""));

    public SecurityData Checked() => LeastPassword is < 12 or > 64 || SessionHours is < 1 or > 24 || !Enum.IsDefined(SecondStep) || Sso is null
        ? throw new DomainException("security.invalid", "A password has at least 12 to 64 characters, and a session lasts 1 to 24 hours.")
        : this with { Sso = Sso.Checked(), OnlySso = OnlySso && Sso.IsOn };
}

public sealed class SecuritySettings : TenantEntity
{
    public SecurityData Data { get; private set; } = SecurityData.Default;

    /// <summary>What the provider gave this program to prove itself, locked.</summary>
    [Sensitive]
    public string? SsoSecret { get; private set; }

    public void Set(SecurityData data, string? ssoSecret)
    {
        // A key belongs to one provider. It must not be sent to the next one that somebody types in.
        if (data.Sso.Authority != Data.Sso.Authority || data.Sso.ClientId != Data.Sso.ClientId)
            SsoSecret = null;
        SsoSecret = ssoSecret ?? SsoSecret;
        if (data.Sso.IsOn && SsoSecret is null)
            throw new DomainException("security.sso_secret", "Enter the secret that the provider gave for this program.");
        Data = data;
    }
}

public enum SecurityEventKind
{
    SignedIn, WrongPassword, WrongCode, Locked, Refused, PasswordChanged, PasswordReset, SecondStepOn, SecondStepOff, SecondStepReset, RecoveryCodeUsed, SignedOutEverywhere,
    ProgramSignedIn, ProgramRefused,
}

/// <summary>Who came in, who was turned away, and who changed how they come in.</summary>
public sealed class SecurityEvent(SecurityEventKind kind, string userId, string? address, string? detail, DateTimeOffset at) : TenantEntity, INotAudited
{
    public SecurityEventKind Kind { get; private set; } = kind;
    public string UserId { get; private set; } = userId;
    public string? Address { get; private set; } = address;
    public string? Detail { get; private set; } = detail;
    public DateTimeOffset At { get; private set; } = at;
}

/// <summary>Writes security events, and forgets them after a year. The caller saves.</summary>
public sealed class SecurityLog(HrmsDbContext db, TimeProvider clock, IHttpContextAccessor http) : IBackgroundWork
{
    private const int KeepDays = 365;

    public void Note(SecurityEventKind kind, string userId, string? detail = null) =>
        db.Add(new SecurityEvent(kind, userId, http.HttpContext?.Connection.RemoteIpAddress?.ToString(), detail is null ? null : Words.Cut(detail, 200), clock.GetUtcNow()));

    public Task RunAsync(CancellationToken ct)
    {
        var before = clock.GetUtcNow().AddDays(-KeepDays);
        return db.Set<SecurityEvent>().Where(e => e.At < before).ExecuteDeleteAsync(ct);
    }
}
