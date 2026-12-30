using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Workflow;

/// <summary>Whether somebody hears by email that news is waiting, and until when they have heard.</summary>
public sealed class NoticeEmailChoice(string userId) : TenantEntity, INotAudited
{
    public string UserId { get; private set; } = userId;
    public bool IsOn { get; internal set; } = true;
    public DateTimeOffset? ToldUntil { get; internal set; }
}

/// <summary>
/// Tells people by email that news is waiting for them, at most once an hour. It says how many and not what: an email is read on many screens,
/// and the news may name a person or a case.
/// </summary>
internal sealed class NoticeEmails(HrmsDbContext db, ICurrentUser user, TimeProvider clock, TenantCatalog tenants, IEmail email, IAccountDirectory accounts, IEmployeeDirectory employees, ICompany company) : IBackgroundWork
{
    public async Task RunAsync(CancellationToken ct)
    {
        if (!email.IsOn)
            return;
        // Whoever is working on the screen sees it there within ten minutes.
        var (until, from) = (clock.GetUtcNow().AddMinutes(-10), clock.GetUtcNow().AddDays(-2));
        var waiting = await db.Set<Notification>().Where(n => n.ReadAt == null && n.At > from && n.At <= until).ThatOpen(await company.OffAsync(ct)).Select(n => new { n.UserId, n.At }).ToListAsync(ct);
        if (waiting.Count == 0)
            return;
        var users = waiting.Select(n => n.UserId).Distinct().ToList();
        var choices = await db.Set<NoticeEmailChoice>().Where(c => users.Contains(c.UserId)).ToDictionaryAsync(c => c.UserId, StringComparer.OrdinalIgnoreCase, ct);
        var people = (await accounts.ByUserIdsAsync(users, ct)).Where(a => a.EmploymentId is not null).ToList();
        var addresses = await employees.EmailsAsync(people.Select(a => a.EmploymentId!.Value).ToList(), ct);
        var (sender, page) = (tenants.Get(user.TenantId).Name, tenants.Get(user.TenantId).Link("/"));
        foreach (var person in people)
        {
            if (!addresses.TryGetValue(person.EmploymentId!.Value, out var address))
                continue;
            if (!choices.TryGetValue(person.UserId, out var choice))
                db.Add(choice = new NoticeEmailChoice(person.UserId));
            var count = waiting.Count(n => string.Equals(n.UserId, person.UserId, StringComparison.OrdinalIgnoreCase) && !(n.At <= choice.ToldUntil));
            if (!choice.IsOn || count == 0 || choice.ToldUntil > until.AddHours(-1))
                continue;
            choice.ToldUntil = until;
            email.Send(address, $"{sender}: {count} new in the HR system / এইচআর সিস্টেমে নতুন খবর", $"""
                Hello {person.Name},

                {(count == 1 ? "One new item is" : $"{count} new items are")} waiting for you in the HR system.
                {page}
                You can switch these emails off under the bell in the system.

                এইচআর সিস্টেমে আপনার জন্য নতুন খবর আছে: {count}টি।
                সিস্টেমে ঘণ্টা চিহ্নে গিয়ে এই ইমেইল বন্ধ করা যায়।
                """);
        }
        await db.SaveChangesAsync(ct);
    }
}
