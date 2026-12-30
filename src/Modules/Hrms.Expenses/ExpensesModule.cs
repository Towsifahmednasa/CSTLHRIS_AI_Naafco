using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Expenses;

public sealed record NewExpenseType(string Code, ExpenseTypeRules Rules);
public sealed record NewRate(string Code, RateRules Rules);
public sealed record PaidBody(DateOnly On);

internal sealed class ExpensesModel : IModuleModel
{
    public void Configure(ModelBuilder model)
    {
        model.Entity<ExpenseSettings>(s =>
        {
            s.ToTable("Settings", "exp");
            s.HasIndex(x => x.TenantId).IsUnique();
            s.Property(x => x.Data).IsJson();
        });
        model.Entity<ExpenseType>(t =>
        {
            t.ToTable("ExpenseType", "exp");
            t.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            t.Property(x => x.Rules).IsJson();
        });
        model.Entity<DailyRate>(r =>
        {
            r.ToTable("DailyRate", "exp");
            r.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            r.Property(x => x.Rules).IsJson();
        });
        model.Entity<Trip>(t =>
        {
            t.ToTable("Trip", "exp");
            t.HasIndex(x => new { x.TenantId, x.EmploymentId, x.From });
            t.Property(x => x.Legs).IsJson(-1);
            t.Property(x => x.More).IsJson();
            t.Property(x => x.PerDay).HasPrecision(18, 2);
            t.Property(x => x.Estimate).HasPrecision(18, 2);
            t.Property(x => x.Advance).HasPrecision(18, 2);
            t.Property(x => x.RowVersion).IsRowVersion();
            t.Ignore(x => x.Days);
            t.HasOne<DailyRate>().WithMany().HasForeignKey(x => x.RateId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Claim>(c =>
        {
            c.ToTable("Claim", "exp");
            c.HasIndex(x => new { x.TenantId, x.EmploymentId });
            c.HasIndex(x => new { x.TenantId, x.TripId });
            c.Property(x => x.Lines).IsJson(-1);
            c.Property(x => x.ReceiptIds).HasMaxLength(-1);
            c.Property(x => x.AllowanceDays).HasPrecision(5, 1);
            c.Property(x => x.Allowance).HasPrecision(18, 2);
            c.Property(x => x.Advance).HasPrecision(18, 2);
            c.Property(x => x.OnCard).HasPrecision(18, 2);
            c.Property(x => x.Payable).HasPrecision(18, 2);
            c.Property(x => x.RowVersion).IsRowVersion();
            c.Ignore(x => x.Total);
            c.HasOne<Trip>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<CardCharge>(c =>
        {
            c.ToTable("CardCharge", "exp");
            c.HasIndex(x => new { x.TenantId, x.Reference }).IsUnique();
            c.HasIndex(x => new { x.TenantId, x.EmploymentId });
            c.Property(x => x.Amount).HasPrecision(18, 2);
        });
        model.Entity<Receipt>(r =>
        {
            r.ToTable("Receipt", "exp");
            r.HasIndex(x => new { x.TenantId, x.Hash });
        });
    }
}

public static class ExpensesModule
{
    public static IServiceCollection AddExpenses(this IServiceCollection services) => services
        .AddSingleton<IModuleModel, ExpensesModel>()
        .AddScoped<ExpenseService>()
        .AddScoped<CardService>()
        .AddScoped<IOpenMatters, CardsToExplain>()
        .AddScoped<IApprovedChangeHandler>(p => new LazyHandler<ExpenseService>(p, ExpenseService.TripType, ExpenseService.ClaimType))
        .AddScoped<IClearance, AdvancesToSettle>()
        .AddScoped<IPayrollSource, ClaimsToPay>();

    /// <summary>Its own class, because payroll asks the claims what to pay and the claims ask payroll what was paid.</summary>
    private sealed class ClaimsToPay(IServiceProvider services) : IPayrollSource
    {
        public Task<IReadOnlyList<PayrollItem>> ApprovedAsync(CancellationToken ct) => services.GetRequiredService<ExpenseService>().ApprovedAsync(ct);
    }

    /// <summary>Advances for trips that no approved claim has settled.</summary>
    private sealed class AdvancesToSettle(HrmsDbContext db) : IClearance
    {
        public async Task<IReadOnlyList<OpenPoint>> OpenAsync(Guid employmentId, CancellationToken ct) =>
            await db.Set<Trip>().Where(t => t.EmploymentId == employmentId && t.AdvancePaidOn != null && !db.Set<Claim>().Any(c => c.TripId == t.Id && c.State == ExpenseState.Approved))
                .OrderBy(t => t.From).Select(t => new OpenPoint("advance", t.Destination, "/expenses")).ToListAsync(ct);
    }

    public static void MapExpenses(this IEndpointRouteBuilder api)
    {
        MapSetup(api.MapGroup("/expenses").WithTags("Expense setup"));
        MapTrips(api.MapGroup("/trips").WithTags("Travel"));
        MapClaims(api.MapGroup("/expenses").WithTags("Expenses"));
        api.MapGroup("/expenses").WithTags("Company cards").MapCards();
    }

    private static void MapSetup(RouteGroupBuilder expenses)
    {
        expenses.MapGet("/setup", async (HrmsDbContext db, ExpenseService service, IDrafting drafting, ICurrentUser user, CancellationToken ct) =>
        {
            var (bangla, all) = (user.Language == "bn", user.IsInRole(Roles.Payroll));
            return new
            {
                Settings = await service.SettingsAsync(ct), CanReadReceipts = drafting.IsAvailable,
                Types = (await db.Set<ExpenseType>().AsNoTracking().OrderBy(t => t.Code).ToListAsync(ct)).Where(t => all || t.Rules.IsActive)
                    .Select(t => new { t.Id, t.Code, Name = bangla ? t.Rules.NameBn ?? t.Rules.Name : t.Rules.Name, t.Rules }),
                Rates = (await db.Set<DailyRate>().AsNoTracking().OrderBy(r => r.Code).ToListAsync(ct)).Where(r => all || r.Rules.IsActive)
                    .Select(r => new { r.Id, r.Code, Name = bangla ? r.Rules.NameBn ?? r.Rules.Name : r.Rules.Name, r.Rules }),
            };
        });
        expenses.MapPut("/settings", async (ExpenseSettingsData body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll);
            (await db.Set<ExpenseSettings>().SingleAsync(ct)).Set(body);
            await db.SaveChangesAsync(ct);
            return body;
        });
        expenses.MapPost("/types", (NewExpenseType body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => AddAsync(new ExpenseType(Text(body.Code), Clean(body.Rules)), db, user, ct));
        expenses.MapPut("/types/{id:guid}", (Guid id, ExpenseTypeRules body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => ChangeAsync<ExpenseType>(id, t => t.Set(Clean(body)), db, user, ct));
        expenses.MapPost("/rates", (NewRate body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => AddAsync(new DailyRate(Text(body.Code), Clean(body.Rules)), db, user, ct));
        expenses.MapPut("/rates/{id:guid}", (Guid id, RateRules body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => ChangeAsync<DailyRate>(id, r => r.Set(Clean(body)), db, user, ct));
    }

    private static void MapTrips(RouteGroupBuilder trips)
    {
        // The own trips, or everybody's for those who pay.
        trips.MapGet("/", async (HrmsDbContext db, IWorkflowService workflow, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct, bool all = false) =>
        {
            if (all)
                user.RequireRole(Roles.Payroll, Roles.HrHead);
            var me = user.EmploymentId;
            var rows = await db.Set<Trip>().AsNoTracking().Where(t => all || t.EmploymentId == me).OrderByDescending(t => t.From).ThenByDescending(t => t.Id).Take(1000).ToListAsync(ct);
            var ids = rows.Select(t => t.Id).ToList();
            var claims = await db.Set<Claim>().Where(c => c.TripId != null && ids.Contains(c.TripId.Value) && c.State != ExpenseState.Cancelled).Select(c => c.TripId!.Value).ToListAsync(ct);
            var (names, statuses) = (await employees.NamesAsync(rows.Select(t => t.EmploymentId).Distinct().ToList(), ct), await workflow.StatusesAsync(rows.Select(t => t.RequestId).ToList(), ct));
            return rows.Select(t => new
            {
                t.Id, t.EmploymentId, Employee = names.GetValueOrDefault(t.EmploymentId), t.Purpose, t.Destination, t.From, t.To, t.Days, t.Legs, t.RateId, t.PerDay, t.Estimate, t.Advance, t.More, t.AdvancePaidOn, t.RequestId,
                Status = t.State == ExpenseState.Cancelled ? "Cancelled" : statuses[t.RequestId].ToString(), IsClaimed = claims.Contains(t.Id),
            });
        });
        trips.MapPost("/", async (TripBody body, ExpenseService service, CancellationToken ct) =>
        {
            var (id, requestId) = await service.PlanTripAsync(body, ct);
            return Results.Accepted(value: new { Id = id, RequestId = requestId });
        });
        trips.MapPut("/{id:guid}", (Guid id, TripBody body, ExpenseService service, CancellationToken ct) => Done(id, service.ReplanTripAsync(id, body, ct)));
        trips.MapPost("/{id:guid}/cancel", (Guid id, ExpenseService service, CancellationToken ct) => Done(id, service.CancelTripAsync(id, ct)));
        trips.MapPost("/{id:guid}/advance", (Guid id, PaidBody body, ExpenseService service, CancellationToken ct) => Done(id, service.PayAdvanceAsync(id, body.On, ct)));
    }

    private static void MapClaims(RouteGroupBuilder expenses)
    {
        expenses.MapGet("/claims", async (HrmsDbContext db, IWorkflowService workflow, IEmployeeDirectory employees, IPaidItems paid, ICurrentUser user, CancellationToken ct, bool all = false) =>
        {
            if (all)
                user.RequireRole(Roles.Payroll, Roles.HrHead);
            var me = user.EmploymentId;
            var rows = await db.Set<Claim>().AsNoTracking().Where(c => all || c.EmploymentId == me).OrderByDescending(c => c.Id).Take(1000).ToListAsync(ct);
            var (names, statuses) = (await employees.NamesAsync(rows.Select(c => c.EmploymentId).Distinct().ToList(), ct), await workflow.StatusesAsync(rows.Select(c => c.RequestId).ToList(), ct));
            var months = await paid.MonthsAsync(rows.Where(c => c.State == ExpenseState.Approved).Select(c => c.Id).ToList(), ct);
            return rows.Select(c => new
            {
                c.Id, c.EmploymentId, Employee = names.GetValueOrDefault(c.EmploymentId), c.Title, c.TripId, c.Lines, c.AllowanceDays, c.Allowance, c.Advance, c.OnCard, c.Total, c.Payable, c.RequestId, c.PaidOn,
                PaidMonth = months.TryGetValue(c.Id, out var month) ? month : (DateOnly?)null, Status = c.State == ExpenseState.Cancelled ? "Cancelled" : statuses[c.RequestId].ToString(),
            });
        });
        expenses.MapPost("/claims/check", (ClaimBody body, ExpenseService service, CancellationToken ct, Guid? except = null) => service.PreviewAsync(body, except ?? default, ct));
        expenses.MapPost("/claims", async (ClaimBody body, ExpenseService service, CancellationToken ct) =>
        {
            var (id, requestId) = await service.ClaimAsync(body, ct);
            return Results.Accepted(value: new { Id = id, RequestId = requestId });
        });
        expenses.MapPut("/claims/{id:guid}", (Guid id, ClaimBody body, ExpenseService service, CancellationToken ct) => Done(id, service.ReclaimAsync(id, body, ct)));
        expenses.MapPost("/claims/{id:guid}/pay", (Guid id, PaidBody body, ExpenseService service, CancellationToken ct) => Done(id, service.PayClaimAsync(id, body.On, ct)));

        expenses.MapPost("/receipts", async (IFormFile file, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            using var memory = new MemoryStream();
            if (file.Length <= Receipt.MaxBytes)
                await file.CopyToAsync(memory, ct);
            var (content, name) = (memory.ToArray(), Path.GetFileName(file.FileName));
            var type = DocumentText.PictureTypeOf(name, content) ?? DocumentText.TypeOf(name, content);
            if (content.Length == 0 || name.Length > 200 || type is null or DocumentText.Plain or DocumentText.Word)
                throw new DomainException("expense.file", "Choose a PDF, JPG or PNG file of up to 5 MB.");
            var receipt = new Receipt(user.EmploymentId, user.UserId, name, type, content, calendar.Now);
            db.Add(receipt);
            await db.SaveChangesAsync(ct);
            return Results.Json(new { receipt.Id }, statusCode: StatusCodes.Status201Created);
        }).DisableAntiforgery(); // signed in by a header, which no other site can send
        expenses.MapGet("/receipts/{id:guid}", async (Guid id, ExpenseService service, HttpContext http, CancellationToken ct) =>
        {
            var receipt = await service.OpenReceiptAsync(id, ct);
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(receipt.Content, receipt.ContentType, receipt.FileName);
        });
        expenses.MapPost("/receipts/{id:guid}/read", (Guid id, ExpenseService service, CancellationToken ct) => service.ReadReceiptAsync(id, ct));

        // The entries for the general ledger. What the salary pays is cleared by the payroll entry on the same account.
        expenses.MapGet("/journal.xlsx", async (DateOnly from, DateOnly to, HrmsDbContext db, ExpenseService service, IEmployeeDirectory employees, IWorkflowService workflow, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Payroll, Roles.HrHead);
            if (to < from || to.DayNumber - from.DayNumber > 400)
                throw new DomainException("leave.dates", "The last day cannot be before the first day.");
            var settings = await service.SettingsAsync(ct);
            var types = await db.Set<ExpenseType>().AsNoTracking().ToDictionaryAsync(t => t.Id, ct);
            var claims = (await db.Set<Claim>().AsNoTracking().Where(c => c.State == ExpenseState.Approved).OrderBy(c => c.Id).ToListAsync(ct))
                .Where(c => (c.Lines.Count > 0 ? c.Lines.Max(l => l.Date) : (DateOnly?)null) is not { } last || (last >= from && last <= to)).ToList();
            var names = await employees.NamesAsync(claims.Select(c => c.EmploymentId).Distinct().ToList(), ct);
            var rows = claims.SelectMany(c => c.Lines.Where(l => !l.IsPrivate).Select(l => new object?[] { l.Date.ToString("yyyy-MM-dd"), types[l.TypeId].Rules.Account, types[l.TypeId].Rules.Name, names.GetValueOrDefault(c.EmploymentId), c.Title, l.Amount, null })
                .Append(["", settings.AllowanceAccount, "Daily allowance", names.GetValueOrDefault(c.EmploymentId), c.Title, c.Allowance, null])
                .Append(["", settings.AdvanceAccount, "Advance settled", names.GetValueOrDefault(c.EmploymentId), c.Title, null, c.Advance])
                .Append(["", settings.CardAccount, "Paid by company card", names.GetValueOrDefault(c.EmploymentId), c.Title, null, c.OnCard])
                .Append(["", settings.PayableAccount, "Owed to employee", names.GetValueOrDefault(c.EmploymentId), c.Title, c.Payable < 0 ? -c.Payable : null, c.Payable > 0 ? c.Payable : null])
                .Where(r => r[5] is decimal and not 0 || r[6] is decimal and not 0));
            return Excel.File($"expenses-{from:yyyy-MM-dd}", ["Date", "Account", "Text", "Employee", "Claim", "Debit", "Credit"], rows);
        });
    }

    internal static string Text(string? value) => value?.Trim() is { Length: > 0 and <= 200 } text ? text
        : throw new DomainException("text.invalid", "Enter a name and a code, up to 200 characters.");

    internal static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : Text(value);

    private static ExpenseTypeRules Clean(ExpenseTypeRules r) => r with { Name = Text(r.Name), NameBn = Optional(r.NameBn), Account = Optional(r.Account) };
    private static RateRules Clean(RateRules r) => r with { Name = Text(r.Name), NameBn = Optional(r.NameBn) };

    private static async Task<object> Done(Guid id, Task work)
    {
        await work;
        return new { Id = id };
    }

    private static async Task<IResult> AddAsync<T>(T item, HrmsDbContext db, ICurrentUser user, CancellationToken ct) where T : TenantEntity
    {
        user.RequireRole(Roles.Payroll);
        db.Add(item);
        await db.SaveChangesAsync(ct);
        return Results.Json(new { item.Id }, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<object> ChangeAsync<T>(Guid id, Action<T> change, HrmsDbContext db, ICurrentUser user, CancellationToken ct) where T : TenantEntity
    {
        user.RequireRole(Roles.Payroll);
        change(await db.Set<T>().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Record"));
        await db.SaveChangesAsync(ct);
        return new { Id = id };
    }
}
