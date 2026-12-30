using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Payroll;

public sealed record NewComponent(string Code, ComponentRules Rules);
public sealed record StructureBody(string? Code, string Name, string? NameBn, List<StructureLine>? Lines, bool IsActive = true);
public sealed record BandBody(Guid GradeId, decimal Lowest, decimal Highest);

internal static class SetupEndpoints
{
    public static void MapPayrollSetup(this RouteGroupBuilder payroll)
    {
        payroll.MapGet("/setup", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            var bangla = user.Language == "bn";
            return new
            {
                Settings = (await db.Set<PaySettings>().AsNoTracking().SingleAsync(ct)).Data,
                (await db.Set<PaySettings>().AsNoTracking().SingleAsync(ct)).Bank,
                Components = (await db.Set<PayComponent>().AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct)).OrderBy(c => c.Rules.Kind)
                    .Select(c => new { c.Id, c.Code, c.Use, Name = c.Rules.NameIn(bangla), c.Rules }),
                Structures = (await db.Set<PayStructure>().AsNoTracking().OrderBy(s => s.Code).ToListAsync(ct))
                    .Select(s => new { s.Id, s.Code, Name = bangla ? s.NameBn ?? s.Name : s.Name, NameEn = s.Name, s.NameBn, s.Lines, s.IsActive }),
                Bands = await db.Set<PayBand>().Select(b => new BandBody(b.GradeId, b.Lowest, b.Highest)).ToListAsync(ct),
                TaxTables = await db.Set<TaxTable>().AsNoTracking().OrderByDescending(t => t.Year).Select(t => new { t.Year, t.Rules }).ToListAsync(ct),
            };
        });

        payroll.MapPut("/settings", async (SettingsData body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll);
            (await db.Set<PaySettings>().SingleAsync(ct)).Set(body with { NetAccount = PayrollModule.Optional(body.NetAccount), CompanyBankAccount = PayrollModule.Optional(body.CompanyBankAccount) });
            await db.SaveChangesAsync(ct);
            return body;
        });

        payroll.MapPut("/bank-format", async (BankFormat body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll);
            (await db.Set<PaySettings>().SingleAsync(ct)).SetBank(body);
            await db.SaveChangesAsync(ct);
            return body;
        });

        payroll.MapPost("/components", (NewComponent body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            PayrollModule.AddAsync(new PayComponent(PayrollModule.Text(body.Code), ComponentUse.None, Clean(body.Rules)), db, user, ct));
        payroll.MapPut("/components/{id:guid}", (Guid id, ComponentRules body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            PayrollModule.ChangeAsync<PayComponent>(id, c => c.Set(Clean(body)), db, user, ct));

        payroll.MapPost("/structures", async (StructureBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
            await PayrollModule.AddAsync(new PayStructure(PayrollModule.Text(body.Code), PayrollModule.Text(body.Name), PayrollModule.Optional(body.NameBn), body.Lines ?? [], await Components(db, ct)), db, user, ct));
        payroll.MapPut("/structures/{id:guid}", async (Guid id, StructureBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var components = await Components(db, ct);
            return await PayrollModule.ChangeAsync<PayStructure>(id, s => s.Set(PayrollModule.Text(body.Name), PayrollModule.Optional(body.NameBn), body.Lines ?? [], components, body.IsActive), db, user, ct);
        });

        payroll.MapPut("/bands", async (List<BandBody> body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll);
            if (body.Any(b => b.Lowest < 0 || b.Highest < b.Lowest) || body.Select(b => b.GradeId).Distinct().Count() != body.Count)
                throw new DomainException("payroll.bands", "The highest salary of a grade cannot be below the lowest.");
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            db.RemoveRange(await db.Set<PayBand>().ToListAsync(ct));
            await db.SaveChangesAsync(ct);
            db.AddRange(body.Select(b => new PayBand(b.GradeId, b.Lowest, b.Highest)));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return body;
        });

        payroll.MapPut("/tax/{year:int}", async (int year, TaxRules body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll);
            body.Check();
            if (year is < 2000 or > 2100)
                throw new DomainException("payroll.tax", "Choose a tax year.");
            var table = await db.Set<TaxTable>().SingleOrDefaultAsync(t => t.Year == year, ct);
            if (table is null)
                db.Add(new TaxTable(year, body));
            else
                table.Set(body);
            await db.SaveChangesAsync(ct);
            return body;
        });
    }

    public static string NameIn(this ComponentRules rules, bool bangla) => bangla ? rules.NameBn ?? rules.Name : rules.Name;

    private static Task<Dictionary<Guid, PayComponent>> Components(HrmsDbContext db, CancellationToken ct) => db.Set<PayComponent>().AsNoTracking().ToDictionaryAsync(c => c.Id, ct);

    private static ComponentRules Clean(ComponentRules r) => r with
    {
        Name = PayrollModule.Text(r.Name), NameBn = PayrollModule.Optional(r.NameBn), Account = PayrollModule.Optional(r.Account), CreditAccount = PayrollModule.Optional(r.CreditAccount),
    };
}
