using System.Globalization;
using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

public enum ExtraState { Draft, Submitted, Approved, Paid }

/// <param name="To">The account at the time when the payment was put together.</param>
public sealed record ExtraLine(Guid EmploymentId, PaidPerson To, decimal Amount);

/// <summary>
/// Money outside of the monthly salary, such as a festival bonus a week before the feast. It is approved and paid at once.
/// The payslip of that month then shows it as earned and as paid already, so tax and the sums of the year stay right.
/// </summary>
[Confidential(Roles.Payroll, Roles.HrHead)]
public sealed class ExtraPayment(string name, DateOnly month, Guid componentId) : TenantEntity
{
    public string Name { get; internal set; } = name;
    public DateOnly Month { get; internal set; } = month;
    public Guid ComponentId { get; internal set; } = componentId;
    public ExtraState State { get; internal set; }
    [Sensitive] public List<ExtraLine> Lines { get; internal set; } = [];
    public decimal Total { get; internal set; }
    public Guid? RequestId { get; internal set; }
    public DateOnly? PaidOn { get; internal set; }
    public byte[] RowVersion { get; private set; } = [];
}

/// <param name="Percent">Of the basic or the gross salary, for everybody who has been here long enough. Or else a list.</param>
/// <param name="Text">Lines of "employee number, amount".</param>
public sealed record ExtraBody(string Name, DateOnly Month, Guid ComponentId, DayBase Base, decimal? Percent, int MinServiceMonths, string? Text);

public sealed record ExtraPayload(string Name, DateOnly Month, string Component, string? ComponentBn, int People, decimal Total, string Currency, List<ExtraPart> Parts);
public sealed record ExtraPart(string Department, int People, decimal Amount);

public sealed class ExtraService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, IWorkflowService workflow, PayrollService payroll, INotifications notifications) : IApprovedChangeHandler
{
    public const string RequestType = "payroll.extra";

    public bool Handles(string transactionType) => transactionType == RequestType;
    public bool ShowsSalaries(string transactionType) => true;
    public IReadOnlyList<WorkflowFact> Facts(string transactionType) => [new("net", true), new("people", true)];

    public async Task<ExtraPayment> LoadAsync(Guid id, CancellationToken ct) => await db.Set<ExtraPayment>().SingleOrDefaultAsync(e => e.Id == id, ct) ?? throw new NotFoundException("Payment");

    /// <returns>The payment, or what is wrong with the list.</returns>
    public async Task<(Guid? Id, List<LineProblem> Problems)> SaveAsync(Guid? id, ExtraBody body, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        var month = PayrollModule.MonthOf(body.Month);
        await payroll.RequireOpenMonthAsync(month, ct);
        if (month > PayrollModule.MonthOf(calendar.Today).AddMonths(1) || body.MinServiceMonths is < 0 or > 240 || !Enum.IsDefined(body.Base) || (body.Percent is null) == string.IsNullOrWhiteSpace(body.Text) || body.Percent is <= 0 or > 1000)
            throw new DomainException("extra.body", "Choose this month or the next, and either a percentage up to 1000 or a list.");
        if (await db.Set<PayComponent>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == body.ComponentId, ct) is not { Use: ComponentUse.None, Rules: { Kind: ComponentKind.Earning, IsActive: true } })
            throw new NotFoundException("Component");
        var (lines, problems) = await LinesAsync(body, month, ct);
        if (problems.Count > 0)
            return (null, problems);
        if (lines.Count == 0)
            throw new DomainException("extra.empty", "Nobody gets this payment.");
        var extra = id is { } old ? await LoadAsync(old, ct) : db.Add(new ExtraPayment(PayrollModule.Text(body.Name), month, body.ComponentId)).Entity;
        await RequireOpenAsync(extra, ct);
        (extra.Name, extra.Month, extra.ComponentId, extra.Lines, extra.Total) = (PayrollModule.Text(body.Name), month, body.ComponentId, lines, lines.Sum(l => l.Amount));
        await db.SaveChangesAsync(ct);
        return (extra.Id, []);
    }

    private async Task<(List<ExtraLine>, List<LineProblem>)> LinesAsync(ExtraBody body, DateOnly month, CancellationToken ct)
    {
        var end = month.AddMonths(1).AddDays(-1);
        var people = (await employees.VisibleBetweenAsync(month, end, null, 0, int.MaxValue, ct)).Items.ToDictionary(p => p.Id);
        var salaries = (await db.Set<Salary>().AsNoTracking().Where(s => s.From <= end).ToListAsync(ct)).GroupBy(s => s.EmploymentId).ToDictionary(g => g.Key, g => g.MaxBy(s => s.From)!);
        var profiles = await db.Set<PayProfile>().AsNoTracking().ToDictionaryAsync(p => p.EmploymentId, p => p.Data, ct);
        var amounts = new Dictionary<Guid, decimal>();
        var problems = new List<LineProblem>();
        if (body.Percent is { } percent)
        {
            var basic = (await db.Set<PayComponent>().AsNoTracking().SingleAsync(c => c.Use == ComponentUse.Basic, ct)).Id;
            foreach (var p in people.Values.Where(p => p.HireDate.AddMonths(body.MinServiceMonths) <= end && salaries.ContainsKey(p.Id)))
                amounts[p.Id] = Money.Round((body.Base == DayBase.Gross ? salaries[p.Id].Gross : salaries[p.Id].Lines.Where(l => l.ComponentId == basic).Sum(l => l.Amount)) * percent / 100);
        }
        else
        {
            var given = TextLines.Read(body.Text!, 2);
            var ids = await employees.IdsByNumberAsync(given.Select(l => l.Cells[0]).Distinct().ToList(), ct);
            foreach (var line in given)
            {
                var id = ids.GetValueOrDefault(line.Cells[0]);
                var amount = line.Cells.Length < 2 ? null : TextLines.Amount(line.Cells[1]);
                // Without a salary there is no payslip in this month that could show the payment.
                var problem = amount is null or <= 0 or > 100_000_000 ? "format" : !people.ContainsKey(id) ? "employee" : !salaries.ContainsKey(id) ? "noSalary" : amounts.ContainsKey(id) ? "twice" : null;
                if (problem is null)
                    amounts[id] = Money.Round(amount!.Value);
                else
                    problems.Add(new(line.Number, line.Text, problem));
            }
        }
        return (amounts.Where(a => a.Value > 0).Select(a => new ExtraLine(a.Key, PaidPerson.Of(people[a.Key], profiles.GetValueOrDefault(a.Key)), a.Value)).OrderBy(l => l.To.EmployeeNo, StringComparer.Ordinal).ToList(), problems);
    }

    public async Task RemoveAsync(Guid id, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        var extra = await LoadAsync(id, ct);
        await RequireOpenAsync(extra, ct);
        if (await StatusAsync(extra, ct) == RequestStatus.Returned)
            throw new DomainException("payroll.returned", "Withdraw the returned request first.");
        db.Remove(extra);
        await db.SaveChangesAsync(ct);
    }

    public async Task<Guid> SubmitAsync(Guid id, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("payroll", ct);
        var extra = await LoadAsync(id, ct);
        await RequireOpenAsync(extra, ct);
        await payroll.RequireOpenMonthAsync(extra.Month, ct);
        var component = await db.Set<PayComponent>().AsNoTracking().SingleAsync(c => c.Id == extra.ComponentId, ct);
        var payload = new ExtraPayload(extra.Name, extra.Month, component.Rules.Name, component.Rules.NameBn, extra.Lines.Count, extra.Total, await payroll.CurrencyAsync(ct),
            extra.Lines.GroupBy(l => l.To.Department).Select(g => new ExtraPart(g.Key, g.Count(), g.Sum(l => l.Amount))).OrderByDescending(p => p.Amount).ToList());
        var submission = new WorkflowSubmission(RequestType, extra.Name, extra.Id, null, JsonSerializer.Serialize(payload, JsonSerializerOptions.Web), null, null,
            Facts: new Dictionary<string, string> { ["net"] = extra.Total.ToString(CultureInfo.InvariantCulture), ["people"] = extra.Lines.Count.ToString(CultureInfo.InvariantCulture) });
        var back = await StatusAsync(extra, ct) == RequestStatus.Returned;
        extra.State = ExtraState.Submitted;
        await db.SaveChangesAsync(ct);
        if (back)
            await workflow.ResubmitAsync(extra.RequestId!.Value, submission, ct);
        else
            extra.RequestId = await workflow.SubmitAsync(submission, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return extra.RequestId!.Value;
    }

    public async Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        await db.HoldAsync("payroll", ct);
        var extra = await LoadAsync(request.SubjectId, ct);
        var payload = JsonSerializer.Deserialize<ExtraPayload>(request.PayloadJson, JsonSerializerOptions.Web)!;
        if (extra.State != ExtraState.Submitted || payload.Total != extra.Total || payload.Month != extra.Month || payload.People != extra.Lines.Count)
            throw new DomainException("payroll.stale", "The salaries are not the ones that were sent for approval. Send the payroll back.");
        await payroll.RequireOpenMonthAsync(extra.Month, ct);
        var before = await db.Set<PayComponent>().SingleAsync(c => c.Use == ComponentUse.PaidBefore, ct);
        // Both together change nothing in what the salary of the month pays out, except for the tax on it.
        db.AddRange(extra.Lines.SelectMany(l => new[] { extra.ComponentId, before.Id }.Select(c => new PayInput(l.EmploymentId, extra.Month, c, l.Amount, extra.Name, InputOrigin.Extra, request.RequestedBy, extra.Id))));
        extra.State = ExtraState.Approved;
    }

    public async Task WithdrawnAsync(WorkflowRequestInfo request, CancellationToken ct) => (await LoadAsync(request.SubjectId, ct)).State = ExtraState.Draft;

    /// <summary>Takes an approved payment back before anybody was paid. The payslips of the month forget it.</summary>
    public async Task TakeBackAsync(Guid id, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("payroll", ct);
        var extra = await LoadAsync(id, ct);
        if (extra.State != ExtraState.Approved)
            throw new ConflictException("Only an approved payment that was not paid can be taken back.");
        await payroll.RequireOpenMonthAsync(extra.Month, ct);
        db.RemoveRange(await db.Set<PayInput>().Where(i => i.SourceId == id).ToListAsync(ct));
        (extra.State, extra.RequestId) = (ExtraState.Draft, null);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task PayAsync(Guid id, DateOnly on, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        var extra = await LoadAsync(id, ct);
        if (extra.State != ExtraState.Approved)
            throw new ConflictException("Only an approved payment can be paid.");
        if (on > calendar.Today || on < extra.Month.AddMonths(-1))
            throw new DomainException("payroll.paid_on", "Choose the day on which it was paid.");
        (extra.State, extra.PaidOn) = (ExtraState.Paid, on);
        foreach (var some in extra.Lines.Select(l => l.EmploymentId).Chunk(1000))
            await notifications.SendAsync(new("ExtraPaid", "", extra.Name, "/pay"), some, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task<RequestStatus?> StatusAsync(ExtraPayment extra, CancellationToken ct) =>
        extra.RequestId is { } request && (await workflow.StatusesAsync([request], ct)).TryGetValue(request, out var status) ? status : null;

    private async Task RequireOpenAsync(ExtraPayment extra, CancellationToken ct)
    {
        if (extra.State != ExtraState.Draft && !(extra.State == ExtraState.Submitted && await StatusAsync(extra, ct) is RequestStatus.Returned or RequestStatus.Rejected))
            throw new ConflictException("This payment is waiting for approval or finished, so it cannot change.");
    }
}

internal static class ExtraEndpoints
{
    public static void MapExtras(this RouteGroupBuilder extras)
    {
        extras.MapGet("/", async (HrmsDbContext db, ICurrentUser user, ExtraService service, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            var components = await NamesAsync(db, user, ct);
            var list = new List<object>();
            foreach (var e in await db.Set<ExtraPayment>().AsNoTracking().OrderByDescending(e => e.Month).ThenByDescending(e => e.Id).Take(100).ToListAsync(ct))
                list.Add(new { e.Id, e.Name, e.Month, Component = components[e.ComponentId], e.State, People = e.Lines.Count, e.Total, e.RequestId, e.PaidOn, Request = await service.StatusAsync(e, ct) });
            return list;
        });
        extras.MapGet("/{id:guid}", async (Guid id, HrmsDbContext db, ICurrentUser user, ExtraService service, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            var e = await service.LoadAsync(id, ct);
            return new
            {
                e.Id, e.Name, e.Month, e.ComponentId, Component = (await NamesAsync(db, user, ct))[e.ComponentId], e.State, e.Total, e.RequestId, e.PaidOn, Request = await service.StatusAsync(e, ct),
                Lines = e.Lines.Select(l => new { l.EmploymentId, l.To.EmployeeNo, l.To.Name, l.To.Department, l.To.Method, l.To.AccountNo, l.Amount }),
            };
        });
        extras.MapPost("/", async (ExtraBody body, ExtraService service, CancellationToken ct) => Answer(await service.SaveAsync(null, body, ct)));
        extras.MapPut("/{id:guid}", async (Guid id, ExtraBody body, ExtraService service, CancellationToken ct) => Answer(await service.SaveAsync(id, body, ct)));
        extras.MapDelete("/{id:guid}", async (Guid id, ExtraService service, CancellationToken ct) =>
        {
            await service.RemoveAsync(id, ct);
            return new { Id = id };
        });
        extras.MapPost("/{id:guid}/submit", async (Guid id, ExtraService service, CancellationToken ct) => Results.Accepted(value: new { RequestId = await service.SubmitAsync(id, ct) }));
        extras.MapPost("/{id:guid}/pay", async (Guid id, PayBody body, ExtraService service, CancellationToken ct) =>
        {
            await service.PayAsync(id, body.PaidOn, ct);
            return new { Id = id };
        });
        extras.MapPost("/{id:guid}/take-back", async (Guid id, ExtraService service, CancellationToken ct) =>
        {
            await service.TakeBackAsync(id, ct);
            return new { Id = id };
        });
        extras.MapGet("/{id:guid}/bank", async (Guid id, HrmsDbContext db, ICurrentUser user, ExtraService service, PayrollService payroll, BusinessCalendar calendar, CancellationToken ct, PayMethod method = PayMethod.Bank) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            var e = await service.LoadAsync(id, ct);
            if (e.State is not (ExtraState.Approved or ExtraState.Paid))
                throw new DomainException("payroll.not_approved", "This is possible once the payroll is approved.");
            // One payment goes to the first account. Sharing out is for the salary.
            return BankFile.Write($"{method}-{e.Month:yyyy-MM}-extra", method == PayMethod.Bank ? await payroll.BankFormatAsync(ct) : new(), e.Lines.Where(l => l.To.Method == method).SelectMany(l => BankFile.Of(l.To with { Second = null }, l.Amount)),
                await payroll.SettingsAsync(ct), e.Name, e.PaidOn ?? calendar.Today);
        });
    }

    private static IResult Answer((Guid? Id, List<LineProblem> Problems) saved) => Results.Ok(new { saved.Id, Problems = saved.Problems.Take(100) });

    private static async Task<Dictionary<Guid, string>> NamesAsync(HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        await db.Set<PayComponent>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Rules.NameIn(user.Language == "bn"), ct);
}
