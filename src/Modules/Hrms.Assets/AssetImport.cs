using System.Globalization;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Assets;

public sealed record ImportResult(int Rows, bool IsSaved, IReadOnlyList<RowProblem> Problems);

/// <summary>Brings the register from an Excel file, with who has what. Either every row is saved or none.</summary>
public sealed class AssetImport(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, AssetService service, IEmployeeDirectory employees)
{
    private const int MaxRows = 5000;

    public static readonly (string Name, string Example)[] Columns =
    [
        ("Tag", "LAP-0001"), ("Category", "LAP"), ("Name", "Dell Latitude 5450"), ("Serial", "ABC123"), ("BoughtOn", "2025-03-15"), ("Price", "95000"), ("Supplier", ""), ("WarrantyUntil", "2028-03-15"), ("Place", "Head office"), ("Note", ""), ("HolderNo", ""), ("GivenOn", ""),
    ];

    public async Task<ImportResult> RunAsync(Stream file, bool save, CancellationToken ct)
    {
        service.RequireKeeper();
        var rows = Excel.Read(file, ["Category", "Name"], MaxRows);
        var problems = new List<RowProblem>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("asset-tag", ct);
        var categories = (await service.CategoriesAsync(ct)).Where(c => !c.Value.IsRetired).GroupBy(c => c.Value.Prefix).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var people = (await employees.EveryoneAsync(ct)).ToDictionary(p => p.EmployeeNo, StringComparer.OrdinalIgnoreCase);
        var taken = (await db.Set<Asset>().Select(a => a.Tag).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var last = await service.LastNumbersAsync(ct);
        // Numbers in the file count too, so that a new number never meets one further down.
        foreach (var tag in rows.Select(r => r.Cells.GetValueOrDefault("Tag")).OfType<string>().Select(t => t.ToUpperInvariant()))
        {
            if (tag.LastIndexOf('-') is > 0 and var dash && int.TryParse(tag[(dash + 1)..], out var number))
                last[tag[..dash]] = Math.Max(last.GetValueOrDefault(tag[..dash]), number);
        }
        foreach (var (number, cells) in rows)
        {
            var before = problems.Count;
            void Bad(string? column, string code, string message) => problems.Add(new(number, column, code, message));
            DateOnly? Day(string column)
            {
                if (cells.GetValueOrDefault(column) is not { } text)
                    return null;
                if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                    return day;
                Bad(column, "import.value", "Write the day as 2026-01-31.");
                return null;
            }
            decimal? price = null;
            if (cells.GetValueOrDefault("Price") is { } priceText)
            {
                if (decimal.TryParse(priceText, NumberStyles.Number, CultureInfo.InvariantCulture, out var p))
                    price = p;
                else
                    Bad("Price", "import.value", "Write the price as a number.");
            }
            var tag = cells.GetValueOrDefault("Tag");
            if (tag is not null && !taken.Add(tag))
                Bad("Tag", "duplicate", $"{tag} exists already.");
            if (!categories.TryGetValue(cells.GetValueOrDefault("Category") ?? "", out var category))
                Bad("Category", "import.value", "There is no kind with these letters.");
            EmployeeInfo? holder = null;
            if (cells.GetValueOrDefault("HolderNo") is { } no && !people.TryGetValue(no, out holder))
                Bad("HolderNo", "import.value", $"Nobody with the number {no} works here today.");
            var (bought, warranty, given) = (Day("BoughtOn"), Day("WarrantyUntil"), Day("GivenOn"));
            if (given > calendar.Today)
                Bad("GivenOn", "import.value", "Check the day.");
            if (problems.Count > before)
                continue;
            try
            {
                var id = await service.AddOneAsync(new(category.Key, tag, new(cells.GetValueOrDefault("Name")!, cells.GetValueOrDefault("Serial"), bought, price, cells.GetValueOrDefault("Supplier"), warranty, cells.GetValueOrDefault("Place"), cells.GetValueOrDefault("Note"))), category.Value, last, ct);
                if (holder is not null)
                {
                    var asset = db.Set<Asset>().Local.Single(a => a.Id == id);
                    (asset.State, asset.HolderId) = (AssetState.WithPerson, holder.Id);
                    db.Add(new Handover(id, holder.Id, given ?? calendar.Today, user.DisplayName, Condition.Good, null, null));
                }
            }
            catch (DomainException problem)
            {
                Bad(null, problem.Code, problem.Message);
            }
        }
        var isSaved = save && problems.Count == 0 && rows.Count > 0;
        if (isSaved)
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        return new(rows.Count, isSaved, problems.OrderBy(p => p.Row).Take(200).ToList());
    }
}
