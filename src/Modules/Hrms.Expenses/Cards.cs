using System.Globalization;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Expenses;

/// <summary>One line of the statement of a company card. The company has paid it already, so its claim says what it was for and pays nothing out.</summary>
/// <param name="reference">The bank's own number of the payment. It keeps the same statement from coming in twice.</param>
public sealed class CardCharge(Guid employmentId, DateOnly on, string seller, decimal amount, string reference, string addedBy, DateTimeOffset addedAt) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public DateOnly On { get; private set; } = on;
    public string Seller { get; private set; } = seller;
    public decimal Amount { get; private set; } = amount;
    public string Reference { get; private set; } = reference;
    public string AddedBy { get; private set; } = addedBy;
    public DateTimeOffset AddedAt { get; private set; } = addedAt;
}

/// <param name="Known">Lines that an earlier statement brought already. They are left out.</param>
public sealed record StatementResult(int Rows, int Known, bool IsSaved, IReadOnlyList<RowProblem> Problems);

public sealed class CardService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, INotifications notifications)
{
    /// <summary>So many days after a payment its claim is late.</summary>
    internal const int DaysToClaim = 30;
    private const int MaxRows = 5000;

    public static readonly (string Name, string Example)[] Columns = [("EmployeeNo", "E-1001"), ("Date", "2026-01-31"), ("Seller", "Hotel Agrabad"), ("Amount", "4500"), ("Reference", "7741002931")];

    public async Task<StatementResult> ImportAsync(Stream file, bool save, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        var rows = Excel.Read(file, [.. Columns.Select(c => c.Name)], MaxRows);
        var problems = new List<RowProblem>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("card-statement", ct);
        var people = (await employees.EveryoneAsync(ct)).ToDictionary(p => p.EmployeeNo, StringComparer.OrdinalIgnoreCase);
        var known = (await db.Set<CardCharge>().Select(c => c.Reference).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var inFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var (added, skipped) = (new List<CardCharge>(), 0);
        foreach (var (number, cells) in rows)
        {
            var before = problems.Count;
            void Bad(string column, string code, string message) => problems.Add(new(number, column, code, message));
            string Cell(string column)
            {
                if (cells.GetValueOrDefault(column)?.Trim() is { Length: > 0 and <= 200 } text)
                    return text;
                Bad(column, "import.value", "Fill this in, with up to 200 characters.");
                return "";
            }
            var (no, seller, reference) = (Cell("EmployeeNo"), Cell("Seller"), Cell("Reference"));
            if (reference != "" && !inFile.Add(reference))
                Bad("Reference", "duplicate", $"{reference} is in this file twice.");
            if (no != "" && !people.ContainsKey(no))
                Bad("EmployeeNo", "import.value", $"Nobody with the number {no} works here today.");
            if (!DateOnly.TryParseExact(cells.GetValueOrDefault("Date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var on) || on > calendar.Today)
                Bad("Date", "import.value", "Write the day as 2026-01-31, not in the future.");
            if (!decimal.TryParse(cells.GetValueOrDefault("Amount"), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount is <= 0 or > 100_000_000 || amount != Math.Round(amount, 2))
                Bad("Amount", "import.value", "Write the amount as a number above zero, in the currency of the company.");
            if (problems.Count > before)
                continue;
            if (known.Contains(reference))
                skipped++;
            else
                added.Add(new(people[no].Id, on, seller, amount, reference, user.DisplayName, calendar.Now));
        }
        var isSaved = save && problems.Count == 0 && added.Count > 0;
        if (isSaved)
        {
            db.AddRange(added);
            await notifications.SendAsync(new("CardCharges", "", "", "/expenses"), added.Select(c => c.EmploymentId).Distinct().ToList(), ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        return new(added.Count, skipped, isSaved, problems.OrderBy(p => p.Row).Take(200).ToList());
    }

    /// <summary>The claims that name these payments, by payment.</summary>
    public async Task<Dictionary<Guid, Claim>> ClaimsAsync(IReadOnlyCollection<Guid> people, CancellationToken ct) =>
        (await db.Set<Claim>().AsNoTracking().Where(c => people.Contains(c.EmploymentId) && c.OnCard > 0 && c.State != ExpenseState.Cancelled).ToListAsync(ct))
            .SelectMany(c => c.Lines.Where(l => l.ChargeId != null).Select(l => (Id: l.ChargeId!.Value, Claim: c))).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().Claim);

    public async Task RemoveAsync(Guid id, CancellationToken ct)
    {
        user.RequireRole(Roles.Payroll);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var charge = await db.Set<CardCharge>().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Payment");
        await db.HoldAsync($"cards:{charge.EmploymentId}", ct);
        if ((await ClaimsAsync([charge.EmploymentId], ct)).ContainsKey(id))
            throw new ConflictException("A claim names this payment already.");
        db.Remove(charge);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}

/// <summary>Payments by company card that nobody has explained yet, one entry for each person.</summary>
internal sealed class CardsToExplain(HrmsDbContext db, CardService cards, ICurrentUser user, IEmployeeDirectory employees) : IOpenMatters
{
    public async Task<IReadOnlyList<Matter>> MattersAsync(DateOnly until, CancellationToken ct)
    {
        var (all, me, last) = (user.IsInRole(Roles.Payroll), user.EmploymentId, until.AddDays(-CardService.DaysToClaim));
        var charges = await db.Set<CardCharge>().AsNoTracking().Where(c => c.On <= last && (all || (me != null && c.EmploymentId == me))).ToListAsync(ct);
        var people = charges.Select(c => c.EmploymentId).Distinct().ToList();
        var (claimed, names) = (await cards.ClaimsAsync(people, ct), await employees.NamesAsync(people, ct));
        return charges.Where(c => !claimed.ContainsKey(c.Id)).GroupBy(c => c.EmploymentId).Select(g =>
        {
            var first = g.MinBy(c => c.On)!;
            return new Matter("CardCharges", first.Seller, names.GetValueOrDefault(g.Key), g.Key == me ? null : names.GetValueOrDefault(g.Key), first.On.AddDays(CardService.DaysToClaim), g.Key == me ? "/expenses" : "/expenses?tab=cards", g.Count());
        }).ToList();
    }
}

internal static class CardEndpoints
{
    public static void MapCards(this RouteGroupBuilder expenses)
    {
        // The own payments, or everybody's for those who pay.
        expenses.MapGet("/cards", async (HrmsDbContext db, CardService cards, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct, bool all = false) =>
        {
            if (all)
                user.RequireRole(Roles.Payroll, Roles.HrHead);
            var me = user.EmploymentId;
            var rows = await db.Set<CardCharge>().AsNoTracking().Where(c => all || c.EmploymentId == me).OrderByDescending(c => c.On).ThenByDescending(c => c.Id).Take(2000).ToListAsync(ct);
            var people = rows.Select(c => c.EmploymentId).Distinct().ToList();
            var (claimed, names) = (await cards.ClaimsAsync(people, ct), await employees.NamesAsync(people, ct));
            return rows.Select(c => new { c.Id, c.EmploymentId, Employee = names.GetValueOrDefault(c.EmploymentId), c.On, c.Seller, c.Amount, c.Reference, ClaimId = claimed.GetValueOrDefault(c.Id)?.Id, Claim = claimed.GetValueOrDefault(c.Id)?.Title });
        });
        expenses.MapGet("/cards/template.xlsx", (ICurrentUser user) =>
        {
            user.RequireRole(Roles.Payroll);
            return Excel.Template("Card statement", CardService.Columns);
        });
        expenses.MapPost("/cards/import", async (IFormFile file, bool save, CardService cards, CancellationToken ct) =>
        {
            if (file.Length is 0 or > 5 * 1024 * 1024 || !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
                throw new DomainException("import.file", "Choose an Excel (.xlsx) file made from the template.");
            await using var stream = file.OpenReadStream();
            return await cards.ImportAsync(stream, save, ct);
        }).DisableAntiforgery(); // signed in by a header, which no other site can send
        expenses.MapDelete("/cards/{id:guid}", async (Guid id, CardService cards, CancellationToken ct) =>
        {
            await cards.RemoveAsync(id, ct);
            return Results.NoContent();
        });
    }
}
