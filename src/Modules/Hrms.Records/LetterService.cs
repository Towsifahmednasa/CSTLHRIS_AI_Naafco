using System.Globalization;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Records;

public sealed record AskLetterBody(Guid TemplateId, bool IsBangla, string? Purpose);
public sealed record SendLettersBody(Guid TemplateId, bool IsBangla, string? Purpose, List<Guid>? EmploymentIds, Audience? Audience = null);
public sealed record IssueBody(string? Text);
public sealed record WhyBody(string? Why);
public sealed record SignBody(string? Password);

public sealed class LetterService(
    HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, TenantCatalog tenants, IEmployeeDirectory employees, INotifications notifications, IAccountDirectory accounts, IPasswordCheck passwords, ISalaryFacts salaries, IPositionDirectory positions)
    : IBackgroundWork
{
    private static readonly CultureInfo Bangla = CultureInfo.GetCultureInfo("bn-BD");

    public bool IsBangla => user.Language == "bn";

    /// <summary>A letter with a salary is seen by the employee and by those who may see salaries.</summary>
    private bool MayRead(Letter letter, bool hasSalary) => letter.EmploymentId == user.EmploymentId || (user.IsHr() && (!hasSalary || user.SeesSalaries()));

    public async Task<Dictionary<Guid, TemplateData>> TemplatesAsync(CancellationToken ct) => await db.Set<LetterTemplate>().AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Data, ct);

    public async Task<Letter> OpenAsync(Guid id, CancellationToken ct)
    {
        var letter = await db.Set<Letter>().SingleOrDefaultAsync(l => l.Id == id, ct);
        return letter is not null && MayRead(letter, letter.HasSalary) ? letter : throw new NotFoundException("Letter");
    }

    public async Task<Guid> AskAsync(AskLetterBody body, CancellationToken ct)
    {
        var me = user.EmploymentId ?? throw new DomainException("time.no_employee", "This account is not linked to an employee.");
        if ((await TemplatesAsync(ct)).GetValueOrDefault(body.TemplateId) is not { IsRetired: false, CanBeAsked: true } template)
            throw new DomainException("letter.template", "Choose a letter.");
        if (await db.Set<Letter>().CountAsync(l => l.EmploymentId == me && l.State == LetterState.Asked, ct) >= 10)
            throw new DomainException("letter.many", "Ten of your requests wait already.");
        var letter = new Letter(me, body.TemplateId, body.IsBangla, Words.Optional(body.Purpose, 500), calendar.Now);
        db.Add(letter);
        // Whoever may not see a salary could not write the letter.
        var hr = await accounts.FindAsync([], template.HasSalary ? [Roles.Payroll, Roles.HrHead] : [Roles.HrAdmin], ct);
        notifications.Send(new("LetterAsked", template.Name, user.DisplayName, "/documents-admin?tab=letters"), hr.Where(a => !template.HasSalary || a.Roles.Contains(Roles.HrAdmin) || a.Roles.Contains(Roles.HrHead)).Select(a => a.UserId).ToList());
        await db.SaveChangesAsync(ct);
        return letter.Id;
    }

    public Task CancelAsync(Guid id, CancellationToken ct) => ChangeAsync(id, letter =>
    {
        if (letter.EmploymentId != user.EmploymentId || letter.State != LetterState.Asked)
            throw new ConflictException("This request is over.");
        letter.State = LetterState.Cancelled;
        return Task.CompletedTask;
    }, ct);

    /// <summary>The words as they would be sent, for HR to read and to change.</summary>
    public async Task<string> DraftAsync(Guid id, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        var letter = await db.Set<Letter>().AsNoTracking().SingleOrDefaultAsync(l => l.Id == id && l.State == LetterState.Asked, ct) ?? throw new NotFoundException("Letter");
        var template = (await TemplatesAsync(ct))[letter.TemplateId];
        RequireSalary(template);
        return await FillAsync(template, letter.IsBangla, letter.Purpose, await PersonAsync(letter.EmploymentId, ct), ct);
    }

    public Task IssueAsync(Guid id, IssueBody body, CancellationToken ct) => ChangeAsync(id, async letter =>
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        if (letter.State != LetterState.Asked)
            throw new ConflictException("This request is over.");
        if (letter.EmploymentId == user.EmploymentId)
            throw new ForbiddenException("Somebody else has to write your letter.");
        var template = (await TemplatesAsync(ct))[letter.TemplateId];
        RequireSalary(template);
        letter.Issue((await NumbersAsync(1, ct))[0], template.In(letter.IsBangla), Words.Optional(body.Text, 20_000) ?? await FillAsync(template, letter.IsBangla, letter.Purpose, await PersonAsync(letter.EmploymentId, ct), ct), template, calendar.Today, user.DisplayName);
        await TellAsync(letter, ct);
    }, ct);

    public Task RefuseAsync(Guid id, WhyBody body, CancellationToken ct) => ChangeAsync(id, async letter =>
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        if (letter.State != LetterState.Asked)
            throw new ConflictException("This request is over.");
        (letter.State, letter.Answer) = (LetterState.Refused, Words.Text(body.Why, 1000));
        await notifications.SendAsync(new("LetterRefused", (await TemplatesAsync(ct))[letter.TemplateId].Name, "", "/documents?tab=letters"), [letter.EmploymentId], ct);
    }, ct);

    /// <summary>It was wrong, so whoever checks it learns that it no longer holds.</summary>
    public Task RevokeAsync(Guid id, WhyBody body, CancellationToken ct) => ChangeAsync(id, async letter =>
    {
        user.RequireRole(Roles.HrHead);
        if (letter.State != LetterState.Issued)
            throw new ConflictException("This letter was not issued.");
        (letter.State, letter.Answer) = (LetterState.Revoked, Words.Text(body.Why, 1000));
        await notifications.SendAsync(new("LetterRevoked", letter.Title, letter.Number!, "/documents?tab=letters"), [letter.EmploymentId], ct);
    }, ct);

    /// <summary>One letter for each of these people, filled in for each.</summary>
    public async Task<IReadOnlyList<Guid>> SendAsync(SendLettersBody body, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        var ids = (body.EmploymentIds ?? []).Distinct().ToList();
        if (body.Audience?.Checked() is { } audience)
        {
            var units = (await positions.ChoicesAsync(ct)).Units.ToDictionary(u => u.Id);
            // Whoever sends it is left out, as somebody else has to write their letter.
            ids = [.. ids.Union((await employees.EveryoneAsync(ct)).Where(p => audience.Includes(p, units) && p.Id != user.EmploymentId).Select(p => p.Id))];
        }
        if (ids.Count is 0 or > 1000)
            throw new DomainException("letter.people", "Choose 1 to 1,000 people.");
        if (user.EmploymentId is { } me && ids.Contains(me))
            throw new ForbiddenException("Somebody else has to write your letter.");
        if ((await TemplatesAsync(ct)).GetValueOrDefault(body.TemplateId) is not { IsRetired: false } template)
            throw new DomainException("letter.template", "Choose a letter.");
        RequireSalary(template);
        var people = (await employees.EveryoneAsync(ct)).Where(p => ids.Contains(p.Id)).ToList();
        foreach (var left in ids.Except(people.Select(p => p.Id)).ToList())
            people.Add(await PersonAsync(left, ct));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var numbers = await NumbersAsync(people.Count, ct);
        var sent = new List<Guid>();
        foreach (var (person, number) in people.OrderBy(p => p.EmployeeNo).Zip(numbers))
        {
            var letter = new Letter(person.Id, body.TemplateId, body.IsBangla, Words.Optional(body.Purpose, 500), calendar.Now);
            letter.Issue(number, template.In(body.IsBangla), await FillAsync(template, body.IsBangla, letter.Purpose, person, ct), template, calendar.Today, user.DisplayName);
            db.Add(letter);
            sent.Add(letter.Id);
            await TellAsync(letter, ct);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return sent;
    }

    public async Task SignAsync(Guid id, SignBody body, CancellationToken ct)
    {
        await passwords.RequireAsync(body.Password, ct);
        await ChangeAsync(id, letter =>
        {
            RequireMyTurn(letter);
            letter.Sign(user.DisplayName, calendar.Now);
            return Task.CompletedTask;
        }, ct);
    }

    public Task DeclineAsync(Guid id, WhyBody body, CancellationToken ct) => ChangeAsync(id, async letter =>
    {
        RequireMyTurn(letter);
        letter.Decline(body.Why ?? "");
        notifications.Send(new("LetterDeclined", letter.Title, user.DisplayName, $"/letters/{letter.Id}"), (await accounts.FindAsync([], [Roles.HrAdmin], ct)).Select(a => a.UserId).ToList());
    }, ct);

    private void RequireMyTurn(Letter letter)
    {
        if (letter.EmploymentId != user.EmploymentId || letter.State != LetterState.Issued || letter.Signature != SignatureState.Waiting)
            throw new ConflictException("This letter does not wait for your signature.");
    }

    private Task TellAsync(Letter letter, CancellationToken ct) =>
        notifications.SendAsync(new(letter.Signature == SignatureState.Waiting ? "LetterToSign" : "LetterReady", letter.Title, letter.Number!, $"/letters/{letter.Id}"), [letter.EmploymentId], ct);

    private void RequireSalary(TemplateData template)
    {
        if (template.HasSalary && !user.SeesSalaries())
            throw new ForbiddenException("This letter holds a salary. Somebody who may see salaries has to write it.");
    }

    private async Task<EmployeeInfo> PersonAsync(Guid id, CancellationToken ct) => await employees.GetLastKnownAsync(id, ct);

    private async Task<string> FillAsync(TemplateData template, bool bangla, string? purpose, EmployeeInfo p, CancellationToken ct)
    {
        var text = bangla ? template.TextBn ?? template.Text : template.Text;
        string Day(DateOnly? day) => day is not { } d ? "" : bangla && template.TextBn is not null ? Digits(d.ToString("d MMMM yyyy", Bangla)) : d.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        var values = new Dictionary<string, string>
        {
            ["name"] = p.FullName, ["number"] = p.EmployeeNo, ["position"] = p.Position, ["department"] = p.Department, ["grade"] = p.Grade, ["joined"] = Day(p.HireDate), ["lastDay"] = Day(p.LastDay), ["today"] = Day(calendar.Today),
            ["company"] = tenants.Get(user.TenantId).Name, ["purpose"] = purpose ?? (bangla && template.TextBn is not null ? "সাধারণ ব্যবহার" : "general use"),
        };
        if (text.Contains("{salary}", StringComparison.Ordinal))
            values["salary"] = await salaries.GrossAsync(p.Id, ct) ?? throw new DomainException("letter.salary", "No salary was entered for this person.");
        // In one pass, so that a purpose with braces in it fills in nothing.
        return System.Text.RegularExpressions.Regex.Replace(text, @"\{([a-zA-Z]+)\}", m => values.GetValueOrDefault(m.Groups[1].Value, m.Value));
    }

    private static string Digits(string text) => string.Concat(text.Select(c => c is >= '0' and <= '9' ? (char)('০' + (c - '0')) : c));

    private async Task<List<string>> NumbersAsync(int count, CancellationToken ct)
    {
        await db.HoldAsync("letter-number", ct);
        var prefix = $"L-{calendar.Today.Year}-";
        var last = await db.Set<Letter>().Where(l => l.Number!.StartsWith(prefix)).OrderByDescending(l => l.Number!.Length).ThenByDescending(l => l.Number).Select(l => l.Number).FirstOrDefaultAsync(ct);
        var start = last is null ? 0 : int.Parse(last[prefix.Length..], CultureInfo.InvariantCulture);
        return Enumerable.Range(start + 1, count).Select(n => $"{prefix}{n:0000}").ToList();
    }

    private async Task ChangeAsync(Guid id, Func<Letter, Task> change, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"letter:{id}", ct);
        var letter = await db.Set<Letter>().SingleOrDefaultAsync(l => l.Id == id, ct);
        if (letter is null || (letter.EmploymentId != user.EmploymentId && !user.IsHr()))
            throw new NotFoundException("Letter");
        await change(letter);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Reminds once of a signature that is still missing after three days.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var before = calendar.Today.AddDays(-3);
        foreach (var letter in await db.Set<Letter>().Where(l => l.State == LetterState.Issued && l.Signature == SignatureState.Waiting && !l.ToldUnsigned && l.IssuedOn <= before).OrderBy(x => x.Id).Take(500).ToListAsync(ct))
        {
            letter.ToldUnsigned = true;
            await TellAsync(letter, ct);
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }
}
