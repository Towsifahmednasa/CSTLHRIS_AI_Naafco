using System.Globalization;
using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

public sealed record ExtraPay(Guid ComponentId, decimal Amount);
public sealed record SalaryWish(Guid EmploymentId, Guid StructureId, decimal Gross, DateOnly From, List<ExtraPay>? Extras);
public sealed record SalaryBody(List<SalaryWish>? Changes, string? Reason);
public sealed record ImportBody(string? Text, DateOnly From, string? Reason);

public sealed record SalaryPart(Guid ComponentId, string Name, string? NameBn, decimal Amount, bool IsExtra);

/// <summary>One new salary, as the approver sees it.</summary>
/// <param name="Lowest">The usual range of the grade, when one is set.</param>
public sealed record SalaryChange(
    Guid EmploymentId, string EmployeeNo, string Name, string Position, string Grade, DateOnly From, Guid StructureId, string Structure, decimal Gross, List<SalaryPart> Parts, decimal? OldGross,
    DateOnly? OldFrom, decimal? Lowest, decimal? Highest);

public sealed record SalaryPayload(string Reason, List<SalaryChange> Changes);

/// <summary>Salaries change only through an approval: one at a time, or a whole list after a yearly raise.</summary>
public sealed class SalaryService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, IWorkflowService workflow) : IApprovedChangeHandler
{
    public const string ChangeType = "pay.salary";

    public bool Handles(string transactionType) => transactionType == ChangeType;
    public bool ShowsSalaries(string transactionType) => true;
    public IReadOnlyList<WorkflowFact> Facts(string transactionType) => [new("raisePercent", true), new("gross", true), new("people", true), new("outsideBand", false)];

    public async Task<IReadOnlyList<SalaryChange>> PreviewAsync(IReadOnlyList<SalaryWish> wishes, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        if (wishes.Count is 0 or > 2000 || wishes.Select(w => w.EmploymentId).Distinct().Count() != wishes.Count)
            throw new DomainException("salary.list", "Give 1 to 2000 salaries, and each employee only once.");
        if (wishes.Any(w => w.EmploymentId == user.EmploymentId))
            throw new ForbiddenException("Somebody else has to enter your own salary.");
        var components = new Components(await db.Set<PayComponent>().AsNoTracking().ToListAsync(ct));
        var structures = await db.Set<PayStructure>().AsNoTracking().Where(s => s.IsActive).ToDictionaryAsync(s => s.Id, ct);
        var bands = await db.Set<PayBand>().AsNoTracking().ToDictionaryAsync(b => b.GradeId, ct);
        var ids = wishes.Select(w => w.EmploymentId).ToList();
        var latest = await LatestAsync(ids, ct);
        // Whoever has not begun yet can get a salary too.
        var (from, to) = (wishes.Min(w => w.From), wishes.Max(w => w.From));
        if (to.DayNumber - from.DayNumber > 800 || to > calendar.Today.AddYears(1))
            throw new DomainException("salary.from", "Choose a day within a year from now.");
        var people = wishes.Count == 1
            ? [await PersonAsync(wishes[0].EmploymentId, from, ct)]
            : (await employees.VisibleBetweenAsync(from, to, null, 0, int.MaxValue, ct)).Items.ToDictionary(p => p.Id) is var all && ids.All(all.ContainsKey)
                ? ids.Select(id => all[id]).ToList() : throw new NotFoundException("Employee");
        return wishes.Zip(people, (w, p) =>
        {
            if (!structures.TryGetValue(w.StructureId, out var structure))
                throw new NotFoundException("Structure");
            if (w.Gross <= 0 || w.Gross != Money.Round(w.Gross) || w.Gross > 100_000_000)
                throw new DomainException("salary.gross", "Enter the gross salary of a month.");
            var old = latest.GetValueOrDefault(p.Id);
            if (w.From < p.HireDate || w.From < old?.From)
                throw new DomainException("salary.order", $"{p.FullName}: the salary cannot begin before the hire date or before the salary that is recorded now.");
            if (old is not null && w.From < PayrollModule.MonthOf(calendar.Today).AddMonths(-11))
                throw new DomainException("salary.too_old", "A new salary can go back at most eleven months.");
            var parts = structure.Split(w.Gross, components.ById).Concat((w.Extras ?? []).Select(e => new SalaryLine(e.ComponentId, e.Amount, true))).ToList();
            if ((w.Extras ?? []).Any(e => e.Amount <= 0 || e.Amount != Money.Round(e.Amount) || components.ById.GetValueOrDefault(e.ComponentId) is not { Use: ComponentUse.None, Rules: { Kind: ComponentKind.Earning, IsActive: true } })
                || parts.Select(x => x.ComponentId).Distinct().Count() != parts.Count)
                throw new DomainException("salary.extras", "An extra must be an active earning that the structure does not hold already, with an amount.");
            var band = bands.GetValueOrDefault(p.GradeId);
            return new SalaryChange(p.Id, p.EmployeeNo, p.FullName, p.Position, p.Grade, w.From, structure.Id, structure.Name, w.Gross,
                parts.Where(x => x.Amount != 0).Select(x => new SalaryPart(x.ComponentId, components.ById[x.ComponentId].Rules.Name, components.ById[x.ComponentId].Rules.NameBn, x.Amount, x.IsExtra)).ToList(),
                old?.Gross, old?.From, band?.Lowest, band?.Highest);
        }).ToList();
    }

    public async Task<Guid> SubmitAsync(SalaryBody body, Guid? requestId, CancellationToken ct)
    {
        var changes = await PreviewAsync(body.Changes ?? [], ct);
        if (PayrollModule.Optional(body.Reason) is not { } reason)
            throw new DomainException("salary.reason", "Say why the salary is set or changed.");
        var one = changes.Count == 1 ? changes[0] : null;
        var raises = changes.Where(c => c.OldGross > 0).Select(c => (c.Gross - c.OldGross!.Value) / c.OldGross.Value * 100).ToList();
        var subject = one?.EmploymentId ?? SortableId.Next();
        if (requestId is { } sent)
            subject = await workflow.SubjectAsync(sent, ct) ?? throw new NotFoundException("Request");
        var submission = new WorkflowSubmission(ChangeType, one?.Name ?? $"{changes[0].Name} + {changes.Count - 1}", subject, one?.EmploymentId,
            JsonSerializer.Serialize(new SalaryPayload(reason, [.. changes]), JsonSerializerOptions.Web), null, null, Facts: new Dictionary<string, string>
            {
                ["raisePercent"] = Number(raises.Count == 0 ? 0 : Math.Round(raises.Max(), 1)), ["gross"] = Number(changes.Max(c => c.Gross)), ["people"] = Number(changes.Count),
                ["outsideBand"] = changes.Any(c => c.Gross < c.Lowest || c.Gross > c.Highest) ? "yes" : "no",
            });
        if (requestId is not { } again)
            return await workflow.SubmitAsync(submission, ct);
        await workflow.ResubmitAsync(again, submission, ct);
        return again;
    }

    /// <summary>Lines of "employee number, structure, gross salary" from a spreadsheet.</summary>
    public async Task<(IReadOnlyList<SalaryWish> Wishes, IReadOnlyList<LineProblem> Problems)> ReadAsync(ImportBody body, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        var structures = await db.Set<PayStructure>().Where(s => s.IsActive).ToDictionaryAsync(s => s.Code, s => s.Id, StringComparer.OrdinalIgnoreCase, ct);
        var lines = TextLines.Read(body.Text, 3);
        var ids = await employees.IdsByNumberAsync(lines.Select(l => l.Cells[0]).Distinct().ToList(), ct);
        var (wishes, problems) = (new List<SalaryWish>(), new List<LineProblem>());
        foreach (var line in lines)
        {
            var id = ids.GetValueOrDefault(line.Cells[0]);
            var problem = line.Cells.Length < 3 || TextLines.Amount(line.Cells[2]) is not > 0 ? "format" : id == default ? "employee" : !structures.ContainsKey(line.Cells[1]) ? "structure"
                : wishes.Any(w => w.EmploymentId == id) ? "repeated" : null;
            if (problem is null)
                wishes.Add(new(id, structures[line.Cells[1]], TextLines.Amount(line.Cells[2])!.Value, body.From, null));
            else
                problems.Add(new(line.Number, line.Text, problem));
        }
        return (wishes, problems);
    }

    public async Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<SalaryPayload>(request.PayloadJson, JsonSerializerOptions.Web)!;
        if (payload.Changes.Any(c => c.EmploymentId == user.EmploymentId))
            throw new ForbiddenException("Your own salary is in this list, so somebody else has to approve it.");
        await db.HoldAsync("salaries", ct);
        var latest = await LatestAsync(payload.Changes.Select(c => c.EmploymentId).ToList(), ct);
        foreach (var change in payload.Changes)
        {
            var old = latest.GetValueOrDefault(change.EmploymentId);
            if ((old?.Gross, old?.From) != (change.OldGross, change.OldFrom))
                throw new DomainException("salary.changed", $"The salary of {change.Name} changed since this was asked for. Send the request back.");
            if (old?.From == change.From)
                db.Remove(old); // corrected: payroll settles the difference for months already paid
            db.Add(new Salary(change.EmploymentId, change.From, change.StructureId, change.Gross, change.Parts.Select(p => new SalaryLine(p.ComponentId, p.Amount, p.IsExtra)).ToList(), request.Id, calendar.Now));
        }
    }

    public async Task<Dictionary<Guid, Salary>> LatestAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        (await db.Set<Salary>().Where(s => ids.Contains(s.EmploymentId)).ToListAsync(ct)).GroupBy(s => s.EmploymentId).ToDictionary(g => g.Key, g => g.MaxBy(s => s.From)!);

    public async Task<EmployeeInfo> PersonAsync(Guid id, DateOnly on, CancellationToken ct)
    {
        try
        {
            return await employees.GetVisibleAsync(id, on, ct);
        }
        catch (NotFoundException)
        {
            return await employees.GetVisibleAsync(id, calendar.Today, ct);
        }
    }

    private static string Number(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}

public sealed record LineProblem(int Line, string Text, string Code);

/// <summary>Lines copied from a spreadsheet: with tabs, semicolons or commas between the cells.</summary>
public static class TextLines
{
    public sealed record Line(int Number, string Text, string[] Cells);

    public static List<Line> Read(string? text, int cells)
    {
        var lines = (text ?? "").Split('\n').Select((l, i) => (Text: l.Trim(), Number: i + 1)).Where(l => l.Text != "")
            .Select(l => new Line(l.Number, l.Text.Length > 200 ? l.Text[..200] : l.Text, l.Text.Split(l.Text.Contains('\t') ? '\t' : l.Text.Contains(';') ? ';' : ',', cells, StringSplitOptions.TrimEntries))).ToList();
        return lines.Count is > 0 and <= 5000 ? lines : throw new DomainException("payroll.import_size", "Paste 1 to 5000 lines.");
    }

    /// <summary>Takes 45000, 45,000.50 and 45000.5.</summary>
    public static decimal? Amount(string text) =>
        decimal.TryParse(text, NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var amount) && amount == Money.Round(amount) ? amount : null;
}

internal sealed class SalaryFacts(HrmsDbContext db, BusinessCalendar calendar, IPaidItems pay) : ISalaryFacts
{
    public async Task<string?> GrossAsync(Guid employmentId, CancellationToken ct)
    {
        var today = calendar.Today;
        return await db.Set<Salary>().Where(s => s.EmploymentId == employmentId && s.From <= today).OrderByDescending(s => s.From).ThenByDescending(s => s.ApprovedAt).Select(s => (decimal?)s.Gross).FirstOrDefaultAsync(ct) is { } gross
            ? $"{await pay.CurrencyAsync(ct)} {gross.ToString("#,##0.##", System.Globalization.CultureInfo.InvariantCulture)}" : null;
    }
}
