using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Administration;

public sealed record TestEmailBody(string To);

/// <summary>What waits, what was sent and what went wrong. The host adds how the program itself is doing.</summary>
internal static class StatusEndpoints
{
    public static void MapStatus(this IEndpointRouteBuilder api)
    {
        var system = api.MapGroup("/system").WithTags("System");

        system.MapGet("/queues", async (HrmsDbContext db, ICurrentUser user, TenantCatalog tenants, TimeProvider clock, IEmail email, IDrafting drafting, ITextEmbedding embedding, IVirusScanner scanner, IVectorDatabase vectors, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var since = clock.GetUtcNow().AddDays(-7);
            var (mails, hooks, tenant) = (db.Set<OutgoingEmail>(), db.Set<WebhookDelivery>(), tenants.Get(user.TenantId));
            return new
            {
                Email = new
                {
                    email.IsOn, Server = tenant.Email?.Host, tenant.Email?.From,
                    Waiting = await mails.CountAsync(e => e.NextAt != null, ct), Sent = await mails.CountAsync(e => e.SentAt >= since, ct), Failed = await mails.CountAsync(e => e.SentAt == null && e.NextAt == null && e.At >= since, ct),
                    // Without the address: whoever keeps the system need not know who gets mail.
                    Problems = await mails.Where(e => e.SentAt == null && e.Problem != null).OrderByDescending(e => e.At).Take(5).Select(e => new { e.At, e.Tries, e.Problem }).ToListAsync(ct),
                },
                Webhooks = new
                {
                    Waiting = await hooks.CountAsync(d => d.NextAt != null, ct), Sent = await hooks.CountAsync(d => d.DeliveredAt >= since, ct), Failed = await hooks.CountAsync(d => d.DeliveredAt == null && d.NextAt == null && d.At >= since, ct),
                },
                HasVirusScan = scanner.IsOn, HasMailbox = tenant.Mailbox is { Host.Length: > 0 },
                Assistant = new { IsOn = drafting.IsAvailable, HasSearch = embedding.Model is not null, HasVectors = vectors.IsOn, VectorsAnswer = vectors.IsOn && await vectors.AnswersAsync(ct) },
            };
        });

        // Straight to the server and not through the queue, so that the administrator sees at once what it says.
        system.MapPost("/test-email", async (TestEmailBody body, ICurrentUser user, TenantCatalog tenants, IPostOffice post, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var tenant = tenants.Get(user.TenantId);
            if (tenant.Email is not { Host.Length: > 0, From.Length: > 0 } server)
                throw new DomainException("email.off", "No mail server is set up for this company.");
            var to = Words.Text(body.To, 320);
            if (!System.Net.Mail.MailAddress.TryCreate(to, out _))
                throw new DomainException("email.invalid", "This is not an email address.");
            try
            {
                await post.SendAsync(server, to, $"{tenant.Name}: test / পরীক্ষা", "The mail server of the HR system works.\n\nএইচআর সিস্টেমের মেইল সার্ভার কাজ করছে।", null, ct);
                return new { Sent = true, Problem = (string?)null };
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                return new { Sent = false, Problem = (string?)Words.Cut(e.Message, 300) };
            }
        });
    }
}
