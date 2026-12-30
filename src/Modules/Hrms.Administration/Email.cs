using Hrms.Contracts;
using Hrms.Platform;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace Hrms.Administration;

/// <summary>An email that waits, or that was sent some days ago. The text is taken away once it has gone out.</summary>
public sealed class OutgoingEmail(string to, string subject, string body, Guid? about, DateTimeOffset at, string? calendar = null) : TenantEntity, INotAudited
{
    public const int MostTries = 6;

    public string To { get; private set; } = to;
    public string Subject { get; private set; } = subject;
    public string Body { get; private set; } = body;
    public string? Calendar { get; private set; } = calendar;
    public Guid? About { get; private set; } = about;
    public DateTimeOffset At { get; private set; } = at;
    /// <summary>Not before. Empty: nothing more is tried.</summary>
    public DateTimeOffset? NextAt { get; private set; } = at;
    public int Tries { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    public string? Problem { get; private set; }

    public EmailState State => SentAt is not null ? EmailState.Sent : NextAt is null ? EmailState.Failed : EmailState.Waiting;

    internal void Sent(DateTimeOffset now) => (SentAt, NextAt, Problem, Body, Calendar, Tries) = (now, null, null, "", null, Tries + 1);

    /// <summary>Tries again after 1, 5, 25 minutes and so on, unless the server said that it never will take it.</summary>
    internal void Failed(string problem, bool forGood, DateTimeOffset now)
    {
        (Tries, Problem) = (Tries + 1, Words.Cut(problem, 200));
        NextAt = forGood || Tries >= MostTries ? null : now.AddMinutes(Math.Pow(5, Tries - 1));
        if (NextAt is null)
            (Body, Calendar) = ("", null);
    }
}

/// <summary>Hands one email to a server. Tests put their own here.</summary>
public interface IPostOffice
{
    Task SendAsync(EmailOptions server, string to, string subject, string body, string? calendar, CancellationToken ct);
}

/// <summary>The server refuses this email and will refuse it again.</summary>
public sealed class RefusedForGood(string why) : Exception(why);

internal sealed class SmtpPostOffice : IPostOffice
{
    public async Task SendAsync(EmailOptions server, string to, string subject, string body, string? calendar, CancellationToken ct)
    {
        using var message = new MimeMessage();
        message.From.Add(new MailboxAddress(server.FromName ?? "", server.From));
        if (!MailboxAddress.TryParse(to, out var address))
            throw new RefusedForGood("The address is not valid.");
        message.To.Add(address);
        message.Subject = subject;
        // Mail programs must not answer it with "I am on holiday".
        message.Headers.Add("Auto-Submitted", "auto-generated");
        var text = new BodyBuilder { TextBody = body };
        if (calendar is not null)
            text.Attachments.Add("interview.ics", System.Text.Encoding.UTF8.GetBytes(calendar), new ContentType("text", "calendar"));
        message.Body = text.ToMessageBody();
        using var client = new SmtpClient { Timeout = 20_000 };
        try
        {
            await client.ConnectAsync(server.Host, server.Port, server.Unencrypted ? SecureSocketOptions.None : server.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, ct);
            if (!string.IsNullOrEmpty(server.UserName))
                await client.AuthenticateAsync(server.UserName, server.Password ?? "", ct);
            await client.SendAsync(message, ct);
        }
        catch (SmtpCommandException e) when ((int)e.StatusCode is >= 500 and < 600 && e.ErrorCode == SmtpErrorCode.RecipientNotAccepted)
        {
            throw new RefusedForGood(e.Message);
        }
        await client.DisconnectAsync(true, ct);
    }
}

internal sealed class Emails(HrmsDbContext db, ICurrentUser user, TimeProvider clock, TenantCatalog tenants, IPostOffice post, ILogger<Emails> logger) : IEmail, IPromptWork
{
    private const int KeepDays = 30;

    private EmailOptions? Server => tenants.Get(user.TenantId).Email is { Host.Length: > 0, From.Length: > 0 } server ? server : null;

    public bool IsOn => Server is not null;

    public void Send(string? to, string subject, string body, Guid? about = null, string? calendar = null)
    {
        if (IsOn && !string.IsNullOrWhiteSpace(to))
            db.Add(new OutgoingEmail(to.Trim(), Words.Cut(subject.ReplaceLineEndings(" "), 200), body, about, clock.GetUtcNow(), calendar));
    }

    public async Task<IReadOnlyList<EmailInfo>> AboutAsync(Guid about, CancellationToken ct) =>
        (await db.Set<OutgoingEmail>().AsNoTracking().Where(e => e.About == about).OrderByDescending(e => e.At).Take(50).ToListAsync(ct)).Select(e => new EmailInfo(e.Subject, e.At, e.State)).ToList();

    public async Task ForgetAsync(IReadOnlyCollection<Guid> about, CancellationToken ct) =>
        db.RemoveRange(await db.Set<OutgoingEmail>().Where(e => e.About != null && about.Contains(e.About.Value)).ToListAsync(ct));

    public async Task RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db.Set<OutgoingEmail>().Where(e => e.At < now.AddDays(-KeepDays)).ExecuteDeleteAsync(ct);
        if (Server is not { } server)
            return;
        foreach (var email in await db.Set<OutgoingEmail>().Where(e => e.NextAt != null && e.NextAt <= now).OrderBy(e => e.NextAt).Take(100).ToListAsync(ct))
        {
            try
            {
                await post.SendAsync(server, email.To, email.Subject, email.Body, email.Calendar, ct);
                email.Sent(clock.GetUtcNow());
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                // Without the address: logs are read by more people than this table.
                logger.LogWarning(e, "Email {Id} of customer {Tenant} could not be sent.", email.Id, user.TenantId);
                email.Failed(e.Message, e is RefusedForGood, clock.GetUtcNow());
            }
            await db.SaveChangesAsync(CancellationToken.None); // one by one, so that none goes out twice
        }
    }
}
