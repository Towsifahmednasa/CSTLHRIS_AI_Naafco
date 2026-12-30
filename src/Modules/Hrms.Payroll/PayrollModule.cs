using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Payroll;

internal sealed class PayrollModel : IModuleModel
{
    public void Configure(ModelBuilder model)
    {
        model.Entity<PayComponent>(c =>
        {
            c.ToTable("Component", "pay");
            c.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            c.HasIndex(x => new { x.TenantId, x.Use }).IsUnique().HasFilter("[Use] <> 'None'");
            c.Property(x => x.Rules).IsJson();
        });
        model.Entity<PayStructure>(s =>
        {
            s.ToTable("SalaryStructure", "pay");
            s.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            s.Property(x => x.Lines).IsJson();
        });
        model.Entity<PayBand>(b =>
        {
            b.ToTable("PayBand", "pay");
            b.HasIndex(x => new { x.TenantId, x.GradeId }).IsUnique();
            b.Property(x => x.Lowest).HasPrecision(18, 2);
            b.Property(x => x.Highest).HasPrecision(18, 2);
        });
        model.Entity<Salary>(s =>
        {
            s.ToTable("EmployeeCompensation", "pay");
            s.HasIndex(x => new { x.TenantId, x.EmploymentId, x.From }).IsUnique();
            s.Property(x => x.Gross).HasPrecision(18, 2);
            s.Property(x => x.Lines).IsJson();
            s.HasOne<PayStructure>().WithMany().HasForeignKey(x => x.StructureId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<PayProfile>(p =>
        {
            p.ToTable("PayProfile", "pay");
            p.HasIndex(x => new { x.TenantId, x.EmploymentId }).IsUnique();
            p.Property(x => x.Data).IsJson();
        });
        model.Entity<PayInput>(i =>
        {
            i.ToTable("PayInput", "pay");
            i.HasIndex(x => new { x.TenantId, x.Month, x.EmploymentId });
            i.Property(x => x.Amount).HasPrecision(18, 2);
            i.HasOne<PayComponent>().WithMany().HasForeignKey(x => x.ComponentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<PaySettings>(s =>
        {
            s.ToTable("Settings", "pay");
            s.HasIndex(x => x.TenantId).IsUnique();
            s.Property(x => x.Data).IsJson();
            s.Property(x => x.Bank).IsJson();
        });
        model.Entity<TaxTable>(t =>
        {
            t.ToTable("TaxTable", "pay");
            t.HasIndex(x => new { x.TenantId, x.Year }).IsUnique();
            t.Property(x => x.Rules).IsJson();
        });
        model.Entity<PayrollRun>(r =>
        {
            r.ToTable("PayrollRun", "pay");
            r.HasIndex(x => new { x.TenantId, x.Month }).IsUnique().HasFilter("[State] <> 'Reversed'");
            r.Property(x => x.RowVersion).IsRowVersion();
            r.Property(x => x.Totals).IsJson();
            r.Property(x => x.LeftOut).IsJson(-1);
        });
        model.Entity<PayResult>(r =>
        {
            r.ToTable("PayrollResult", "pay");
            r.HasIndex(x => new { x.TenantId, x.RunId, x.EmploymentId }).IsUnique();
            r.HasIndex(x => new { x.TenantId, x.EmploymentId, x.Month });
            r.HasOne<PayrollRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict);
            r.Property(x => x.Person).IsJson();
            r.Property(x => x.Lines).IsJson(-1);
            r.Property(x => x.Figures).IsJson();
            r.Property(x => x.Issues).IsJson();
            foreach (var amount in new[] { nameof(PayResult.Gross), nameof(PayResult.Deductions), nameof(PayResult.Net), nameof(PayResult.EmployerCost) })
                r.Property<decimal>(amount).HasPrecision(18, 2);
        });
        model.Entity<PaidItem>(p =>
        {
            p.ToTable("PaidItem", "pay");
            p.HasIndex(x => new { x.TenantId, x.ItemId }).IsUnique();
            p.HasIndex(x => new { x.TenantId, x.RunId });
        });
        model.Entity<FundEntry>(e =>
        {
            e.ToTable("FundEntry", "pay");
            e.HasIndex(x => new { x.TenantId, x.EmploymentId, x.On });
            e.HasIndex(x => new { x.TenantId, x.SourceId });
            e.Property(x => x.Own).HasPrecision(18, 2);
            e.Property(x => x.Employer).HasPrecision(18, 2);
        });
        model.Entity<FundInterest>(i =>
        {
            i.ToTable("FundInterest", "pay");
            i.HasIndex(x => new { x.TenantId, x.Until }).IsUnique();
            i.Property(x => x.Percent).HasPrecision(5, 2);
            i.Property(x => x.Total).HasPrecision(18, 2);
        });
        model.Entity<ExtraPayment>(e =>
        {
            e.ToTable("ExtraPayment", "pay");
            e.HasIndex(x => new { x.TenantId, x.Month });
            e.Property(x => x.Lines).IsJson(-1);
            e.Property(x => x.Total).HasPrecision(18, 2);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne<PayComponent>().WithMany().HasForeignKey(x => x.ComponentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RaiseRound>(r =>
        {
            r.ToTable("RaiseRound", "pay");
            r.Property(x => x.BudgetPercent).HasPrecision(5, 2);
            r.Property(x => x.Guide).IsJson();
        });
        model.Entity<RaiseWish>(w =>
        {
            w.ToTable("RaiseWish", "pay");
            w.HasIndex(x => new { x.TenantId, x.RoundId, x.EmploymentId }).IsUnique();
            w.Property(x => x.Percent).HasPrecision(5, 2);
            w.HasOne<RaiseRound>().WithMany().HasForeignKey(x => x.RoundId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<BenefitPlan>(p =>
        {
            p.ToTable("BenefitPlan", "pay");
            p.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            p.Property(x => x.Rules).IsJson();
        });
        model.Entity<BenefitMember>(m =>
        {
            m.ToTable("BenefitMember", "pay");
            m.HasIndex(x => new { x.TenantId, x.EmploymentId });
            m.Property(x => x.Relatives).IsJson();
            m.HasOne<BenefitPlan>().WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<SettlementSettings>(s =>
        {
            s.ToTable("SettlementSettings", "pay");
            s.HasIndex(x => x.TenantId).IsUnique();
            s.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<Settlement>(s =>
        {
            s.ToTable("Settlement", "pay");
            s.HasIndex(x => new { x.TenantId, x.EmploymentId }).IsUnique();
            s.Property(x => x.Entry).IsJson(-1);
            s.Property(x => x.Sheet).IsJson(-1);
            s.Property(x => x.Net).HasPrecision(18, 2);
            s.Property(x => x.RowVersion).IsRowVersion();
        });
        model.Entity<LoanProduct>(p =>
        {
            p.ToTable("LoanProduct", "pay");
            p.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            p.Property(x => x.Rules).IsJson();
        });
        model.Entity<Loan>(l =>
        {
            l.ToTable("Loan", "pay");
            l.HasIndex(x => new { x.TenantId, x.EmploymentId });
            l.Property(x => x.Amount).HasPrecision(18, 2);
            l.Property(x => x.Interest).HasPrecision(18, 2);
            l.Property(x => x.Installment).HasPrecision(18, 2);
            l.Property(x => x.Reason).HasMaxLength(1000);
            l.Property(x => x.RowVersion).IsRowVersion();
            l.HasOne<LoanProduct>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<LoanEntry>(e =>
        {
            e.ToTable("LoanEntry", "pay");
            e.HasIndex(x => new { x.TenantId, x.LoanId });
            e.HasIndex(x => new { x.TenantId, x.RunId });
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.HasOne<Loan>().WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public static class PayrollModule
{
    public static IServiceCollection AddPayroll(this IServiceCollection services) => services
        .AddSingleton<IModuleModel, PayrollModel>()
        .AddScoped<SalaryService>()
        .AddScoped<ICostFigures, CostFigures>()
        .AddScoped<LoanService>()
        .AddScoped<FundService>()
        .AddScoped<ExtraService>()
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<FundService>())
        .AddScoped<PayrollService>()
        .AddScoped<SettlementService>()
        .AddScoped<BenefitService>()
        .AddScoped<RaiseService>()
        .AddScoped<ISalaryFacts, SalaryFacts>()
        .AddScoped<IClearance>(p => p.GetRequiredService<LoanService>())
        .AddScoped<IApprovedChangeHandler>(p => new LazyHandler<SalaryService>(p, SalaryService.ChangeType))
        .AddScoped<IApprovedChangeHandler>(p => new LazyHandler<LoanService>(p, LoanService.RequestType))
        .AddScoped<IApprovedChangeHandler>(p => new LazyHandler<PayrollService>(p, PayrollService.RunType, PayrollService.ReversalType))
        .AddScoped<IApprovedChangeHandler>(p => new LazyHandler<SettlementService>(p, SettlementService.RequestType))
        .AddScoped<IApprovedChangeHandler>(p => new LazyHandler<ExtraService>(p, ExtraService.RequestType))
        .AddScoped<ITimesheetUse>(p => p.GetRequiredService<PayrollService>())
        .AddScoped<IPaidItems>(p => p.GetRequiredService<PayrollService>())
        .AddScoped<IOpenMatters, DuePayroll>()
        .AddScoped<IOpenMatters, DueSettlements>()
        .AddScoped<IOpenMatters, AskedBenefits>()
        .AddScoped<ISetupSteps, PayrollChecks>()
        .AddScoped<IDataCheck, PayrollChecks>()
        .AddScoped<IOpenMatters, DueRaises>()
        .AddScoped<IAssistantTools, PayrollTools>();

    public static void MapPayroll(this IEndpointRouteBuilder api)
    {
        api.MapGroup("/payroll").WithTags("Payroll").MapRuns();
        api.MapGroup("/payroll").WithTags("Payroll setup").MapPayrollSetup();
        api.MapGroup("/payroll").WithTags("Salaries").MapSalaries();
        api.MapGroup("/payroll/fund").WithTags("Provident fund").MapFund();
        api.MapGroup("/payroll/extras").WithTags("Payments outside of the salary").MapExtras();
        api.MapGroup("/payroll/settlements").WithTags("Final settlement").MapSettlements();
        api.MapGroup("/raises").WithTags("Raises").MapRaises();
        api.MapGroup("/benefits").WithTags("Benefits").MapBenefits();
        api.MapGroup("/loans").WithTags("Loans").MapLoans();
    }

    public static DateOnly MonthOf(DateOnly day) => new(day.Year, day.Month, 1);

    internal static string Text(string? value) => value?.Trim() is { Length: > 0 and <= 200 } text ? text
        : throw new DomainException("text.invalid", "Enter a name and a code, up to 200 characters.");

    internal static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : Text(value);

    internal static async Task<IResult> AddAsync<T>(T item, HrmsDbContext db, ICurrentUser user, CancellationToken ct) where T : TenantEntity
    {
        user.RequireRole(Roles.Payroll);
        db.Add(item);
        await db.SaveChangesAsync(ct);
        return Results.Json(new { item.Id }, statusCode: StatusCodes.Status201Created);
    }

    internal static async Task<object> ChangeAsync<T>(Guid id, Action<T> change, HrmsDbContext db, ICurrentUser user, CancellationToken ct) where T : TenantEntity
    {
        user.RequireRole(Roles.Payroll);
        change(await db.Set<T>().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Record"));
        await db.SaveChangesAsync(ct);
        return new { Id = id };
    }
}
