using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

public sealed record InputBody(Guid EmploymentId, DateOnly Month, Guid ComponentId, decimal Amount, string? Note);
public sealed record InputImport(string? Text, DateOnly Month, string? Note);
public sealed record BonusBody(DateOnly Month, Guid ComponentId, decimal PercentOfBasic, int MinServiceMonths, string? Note);

internal static class SalaryEndpoints
{
    private const int PageSize = 50;

    public static void MapSalaries(this RouteGroupBuilder payroll)
    {
        payroll.MapGet("/people", async (HrmsDbContext db, IEmployeeDirectory employees, SalaryService salaries, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, string? search = null, int page = 1) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            var (total, people) = await employees.VisibleAsync(calendar.Today, search, (Math.Max(page, 1) - 1) * PageSize, PageSize, ct);
            var ids = people.Select(p => p.Id).ToList();
            var latest = await salaries.LatestAsync(ids, ct);
            var profiles = await db.Set<PayProfile>().AsNoTracking().Where(p => ids.Contains(p.EmploymentId)).ToDictionaryAsync(p => p.EmploymentId, ct);
            return new
            {
                Total = total, PageSize,
                Items = people.Select(p => new
                {
                    p.Id, p.EmployeeNo, p.FullName, p.Position, p.Department, p.Grade, latest.GetValueOrDefault(p.Id)?.Gross, latest.GetValueOrDefault(p.Id)?.From,
                    Method = profiles.GetValueOrDefault(p.Id)?.Data.Method.ToString(),
                }),
            };
        });

        payroll.MapGet("/people/{id:guid}", async (Guid id, HrmsDbContext db, SalaryService salaries, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            if (id != user.EmploymentId)
                user.RequireRole(Roles.Payroll, Roles.HrHead);
            var person = await salaries.PersonAsync(id, calendar.Today, ct);
            return new
            {
                person.Id, person.EmployeeNo, person.FullName, person.Position, person.Department, person.Grade, person.HireDate,
                Salaries = await HistoryAsync(id, db, user, ct), Profile = (await db.Set<PayProfile>().AsNoTracking().SingleOrDefaultAsync(p => p.EmploymentId == id, ct))?.Data,
                CanEdit = user.IsInRole(Roles.Payroll) && id != user.EmploymentId,
            };
        });

        payroll.MapPut("/people/{id:guid}/profile", async (Guid id, ProfileData body, HrmsDbContext db, SalaryService salaries, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll);
            if (id == user.EmploymentId)
                throw new ForbiddenException("Somebody else has to enter your own details.");
            await salaries.PersonAsync(id, calendar.Today, ct);
            var profile = await db.Set<PayProfile>().SingleOrDefaultAsync(p => p.EmploymentId == id, ct);
            if (profile is null)
                db.Add(profile = new PayProfile(id));
            profile.Set(body with
            {
                AccountName = PayrollModule.Optional(body.AccountName), SwiftCode = PayrollModule.Optional(body.SwiftCode), FundNo = PayrollModule.Optional(body.FundNo), InsuranceNo = PayrollModule.Optional(body.InsuranceNo),
                BankName = PayrollModule.Optional(body.BankName), Branch = PayrollModule.Optional(body.Branch), RoutingNo = PayrollModule.Optional(body.RoutingNo),
                AccountNo = PayrollModule.Optional(body.AccountNo), TaxNo = PayrollModule.Optional(body.TaxNo),
                Second = body.Second is not { } s ? null : s with { BankName = PayrollModule.Text(s.BankName), Branch = PayrollModule.Optional(s.Branch), RoutingNo = PayrollModule.Optional(s.RoutingNo), AccountNo = PayrollModule.Text(s.AccountNo), AccountName = PayrollModule.Optional(s.AccountName) },
            });
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        payroll.MapPost("/salaries/check", (List<SalaryWish> body, SalaryService service, CancellationToken ct) => service.PreviewAsync(body, ct));
        payroll.MapPost("/salaries", async (SalaryBody body, SalaryService service, CancellationToken ct) => Results.Accepted(value: new { RequestId = await service.SubmitAsync(body, null, ct) }));
        payroll.MapPut("/salaries/{requestId:guid}", async (Guid requestId, SalaryBody body, SalaryService service, CancellationToken ct) =>
            new { RequestId = await service.SubmitAsync(body, requestId, ct) });

        // Reads the lines only. The person looks at the result, and then sends it like any other list.
        payroll.MapPost("/salaries/read", async (ImportBody body, SalaryService service, CancellationToken ct) =>
        {
            var (wishes, problems) = await service.ReadAsync(body, ct);
            return new { Wishes = wishes, Problems = problems.Take(100), Changes = problems.Count == 0 ? await service.PreviewAsync(wishes, ct) : [] };
        });

        payroll.MapGet("/inputs", async (DateOnly month, HrmsDbContext db, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            var of = PayrollModule.MonthOf(month);
            var bangla = user.Language == "bn";
            var components = await db.Set<PayComponent>().AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
            var rows = await db.Set<PayInput>().AsNoTracking().Where(i => i.Month == of).OrderByDescending(i => i.Id).Take(5000).ToListAsync(ct);
            var names = await employees.NamesAsync(rows.Select(r => r.EmploymentId).Distinct().ToList(), ct);
            return rows.Select(r => new
            {
                r.Id, r.EmploymentId, Name = names.GetValueOrDefault(r.EmploymentId), Component = components[r.ComponentId].Rules.NameIn(bangla), components[r.ComponentId].Rules.Kind, r.Amount, r.Note, r.Origin, r.ByName,
            });
        });

        payroll.MapPost("/inputs", async (InputBody body, HrmsDbContext db, SalaryService salaries, PayrollService service, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll);
            var month = PayrollModule.MonthOf(body.Month);
            await service.RequireOpenMonthAsync(month, ct);
            var person = await salaries.PersonAsync(body.EmploymentId, month, ct);
            RequireOther(person.Id, user);
            await RequireComponent(body.ComponentId, db, ct);
            if (body.Amount == 0 || body.Amount != Money.Round(body.Amount) || Math.Abs(body.Amount) > 100_000_000)
                throw new DomainException("payroll.amount", "Enter an amount.");
            return await PayrollModule.AddAsync(new PayInput(person.Id, month, body.ComponentId, body.Amount, PayrollModule.Optional(body.Note), InputOrigin.Entered, user.DisplayName), db, user, ct);
        });

        payroll.MapDelete("/inputs/{id:guid}", async (Guid id, HrmsDbContext db, PayrollService service, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll);
            var input = await db.Set<PayInput>().SingleOrDefaultAsync(i => i.Id == id, ct) ?? throw new NotFoundException("Entry");
            if (input.Origin == InputOrigin.Extra)
                throw new DomainException("extra.input", "This belongs to a payment outside of the salary. Take that payment back instead.");
            await service.RequireOpenMonthAsync(input.Month, ct);
            db.Remove(input);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        // Lines of "employee number, component, amount". All of them or none.
        payroll.MapPost("/inputs/import", async (InputImport body, HrmsDbContext db, IEmployeeDirectory employees, PayrollService service, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll);
            var month = PayrollModule.MonthOf(body.Month);
            await service.RequireOpenMonthAsync(month, ct);
            var components = (await Usable(db, ct)).ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);
            var lines = TextLines.Read(body.Text, 3);
            var ids = await employees.IdsByNumberAsync(lines.Select(l => l.Cells[0]).Distinct().ToList(), ct);
            var (inputs, problems) = (new List<PayInput>(), new List<LineProblem>());
            foreach (var line in lines)
            {
                var id = ids.GetValueOrDefault(line.Cells[0]);
                var amount = line.Cells.Length < 3 ? null : TextLines.Amount(line.Cells[2]);
                var problem = amount is null or 0 ? "format" : id == default ? "employee" : id == user.EmploymentId ? "own" : !components.ContainsKey(line.Cells[1]) ? "component" : null;
                if (problem is null)
                    inputs.Add(new(id, month, components[line.Cells[1]].Id, amount!.Value, PayrollModule.Optional(body.Note), InputOrigin.Imported, user.DisplayName));
                else
                    problems.Add(new(line.Number, line.Text, problem));
            }
            if (problems.Count == 0)
            {
                db.AddRange(inputs);
                await db.SaveChangesAsync(ct);
            }
            return new { Added = problems.Count == 0 ? inputs.Count : 0, Problems = problems.Take(100) };
        });

        // A festival bonus for everybody who has been here long enough.
        payroll.MapPost("/inputs/bonus", async (BonusBody body, HrmsDbContext db, IEmployeeDirectory employees, PayrollService service, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll);
            var month = PayrollModule.MonthOf(body.Month);
            await service.RequireOpenMonthAsync(month, ct);
            await RequireComponent(body.ComponentId, db, ct);
            if (body.PercentOfBasic is <= 0 or > 1000 || body.MinServiceMonths is < 0 or > 240)
                throw new DomainException("payroll.bonus", "Enter a percentage up to 1000 and the months of service.");
            if (await db.Set<PayInput>().AnyAsync(i => i.Month == month && i.ComponentId == body.ComponentId && i.Origin == InputOrigin.Bonus, ct))
                throw new DomainException("payroll.bonus_twice", "This bonus was already given in this month. Remove it first.");
            var end = month.AddMonths(1).AddDays(-1);
            var (_, people) = await employees.VisibleBetweenAsync(end, end, null, 0, int.MaxValue, ct);
            var basic = (await db.Set<PayComponent>().AsNoTracking().SingleAsync(c => c.Use == ComponentUse.Basic, ct)).Id;
            var salaries = (await db.Set<Salary>().AsNoTracking().Where(s => s.From <= end).ToListAsync(ct)).GroupBy(s => s.EmploymentId).ToDictionary(g => g.Key, g => g.MaxBy(s => s.From)!);
            var added = people.Where(p => p.HireDate.AddMonths(body.MinServiceMonths) <= end && salaries.ContainsKey(p.Id)).Select(p => new PayInput(p.Id, month, body.ComponentId,
                Money.Round(salaries[p.Id].Lines.Where(l => l.ComponentId == basic).Sum(l => l.Amount) * body.PercentOfBasic / 100), PayrollModule.Optional(body.Note), InputOrigin.Bonus, user.DisplayName))
                .Where(i => i.Amount > 0).ToList();
            db.AddRange(added);
            await db.SaveChangesAsync(ct);
            return new { Added = added.Count, Total = added.Sum(i => i.Amount) };
        });

        payroll.MapDelete("/inputs/bonus", async (DateOnly month, Guid componentId, HrmsDbContext db, PayrollService service, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll);
            var of = PayrollModule.MonthOf(month);
            await service.RequireOpenMonthAsync(of, ct);
            var rows = await db.Set<PayInput>().Where(i => i.Month == of && i.ComponentId == componentId && i.Origin == InputOrigin.Bonus).ToListAsync(ct);
            db.RemoveRange(rows);
            await db.SaveChangesAsync(ct);
            return new { Removed = rows.Count };
        });
    }

    private static async Task<object> HistoryAsync(Guid id, HrmsDbContext db, ICurrentUser user, CancellationToken ct)
    {
        var bangla = user.Language == "bn";
        var components = await db.Set<PayComponent>().AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        var structures = await db.Set<PayStructure>().AsNoTracking().ToDictionaryAsync(s => s.Id, ct);
        return (await db.Set<Salary>().AsNoTracking().Where(s => s.EmploymentId == id).OrderByDescending(s => s.From).ToListAsync(ct)).Select(s => new
        {
            s.Id, s.From, s.StructureId, Structure = bangla ? structures[s.StructureId].NameBn ?? structures[s.StructureId].Name : structures[s.StructureId].Name, s.Gross,
            Parts = s.Lines.Select(l => new { l.ComponentId, Name = components[l.ComponentId].Rules.NameIn(bangla), l.Amount, l.IsExtra }),
        });
    }

    private static async Task<List<PayComponent>> Usable(HrmsDbContext db, CancellationToken ct) =>
        (await db.Set<PayComponent>().AsNoTracking().Where(c => c.Use == ComponentUse.None).ToListAsync(ct)).Where(c => c.Rules.IsActive && c.Rules.Kind != ComponentKind.EmployerCost).ToList();

    private static async Task RequireComponent(Guid id, HrmsDbContext db, CancellationToken ct)
    {
        if ((await Usable(db, ct)).All(c => c.Id != id))
            throw new DomainException("payroll.input_component", "Choose an earning or a deduction that the calculation does not fill by itself.");
    }

    private static void RequireOther(Guid id, ICurrentUser user)
    {
        if (id == user.EmploymentId)
            throw new ForbiddenException("Somebody else has to enter this for you.");
    }
}
