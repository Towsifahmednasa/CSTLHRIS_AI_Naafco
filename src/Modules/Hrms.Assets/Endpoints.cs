using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Assets;

public sealed record AssetChange(AssetData Data, DateOnly? NextService);

internal static class Endpoints
{
    private const int PageSize = 50;

    private static async Task<object> Done(Guid id, Task work)
    {
        await work;
        return new { Id = id };
    }

    private static IResult Created(object body) => Results.Json(body, statusCode: StatusCodes.Status201Created);

    public static void MapAll(this RouteGroupBuilder assets)
    {
        // ---- For everybody
        assets.MapGet("/mine", async (HrmsDbContext db, AssetService service, IWorkflowService workflow, ICurrentUser user, CancellationToken ct) =>
        {
            var categories = await service.CategoriesAsync(ct);
            var me = user.EmploymentId;
            var wishes = await db.Set<AssetWish>().AsNoTracking().Where(w => w.EmploymentId == me).OrderByDescending(w => w.Id).Take(50).ToListAsync(ct);
            var states = await workflow.StatusesAsync(wishes.Select(w => w.RequestId).ToList(), ct);
            return new
            {
                CanAsk = me is not null, Things = me is { } id ? await HeldAsync(id, db, service, ct) : [], Kinds = categories.Where(c => c.Value is { CanBeAsked: true, IsRetired: false }).Select(c => new { Id = c.Key, Name = c.Value.In(service.IsBangla) }).OrderBy(c => c.Name),
                Requests = wishes.Select(w => new { w.Id, w.CategoryId, Kind = categories[w.CategoryId].In(service.IsBangla), w.Reason, w.NeededBy, State = w.State.ToString(), Status = states.TryGetValue(w.RequestId, out var s) ? s.ToString() : null, w.RequestId }),
            };
        });
        assets.MapPost("/handovers/{id:guid}/confirm", (Guid id, AssetService service, CancellationToken ct) => Done(id, service.ConfirmAsync(id, ct)));
        assets.MapPost("/handovers/{id:guid}/report", async (Guid id, ReportBody body, AssetService service, CancellationToken ct) => Created(new { Id = await service.ReportAsync(id, body, ct) }));
        assets.MapPost("/requests", async (WishBody body, AssetService service, CancellationToken ct) =>
        {
            var (id, request) = await service.AskAsync(body, ct);
            return Results.Accepted(value: new { Id = id, RequestId = request });
        });
        assets.MapPut("/requests/{id:guid}", (Guid id, WishBody body, AssetService service, CancellationToken ct) => Done(id, service.AskAgainAsync(id, body, ct)));
        assets.MapDelete("/requests/{id:guid}", (Guid id, AssetService service, CancellationToken ct) => Done(id, service.CancelAsync(id, ct)));

        // For the page of one employee: the person, the manager, the keeper and HR.
        assets.MapGet("/employees/{id:guid}", async (Guid id, HrmsDbContext db, AssetService service, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
            id == user.EmploymentId || service.IsKeeper || (user.EmploymentId is { } me && (await employees.TeamAsync(me, ct)).Contains(id)) ? new { service.IsKeeper, Things = await HeldAsync(id, db, service, ct) } : throw new NotFoundException("Employee"));

        // ---- The register
        assets.MapGet("/", async (HrmsDbContext db, AssetService service, IEmployeeDirectory employees, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct,
            AssetState? state = null, Guid? categoryId = null, string? search = null, bool due = false, DateOnly? notSeenSince = null, int page = 1) =>
        {
            service.RequireKeeper();
            var found = await FoundAsync(state, categoryId, search, due, notSeenSince, db, employees, calendar, ct);
            var rows = await found.OrderBy(a => a.Tag).Skip((Math.Max(page, 1) - 1) * PageSize).Take(PageSize).ToListAsync(ct);
            var categories = await service.CategoriesAsync(ct);
            var names = await employees.NamesAsync(rows.Select(a => a.HolderId).OfType<Guid>().Distinct().ToList(), ct);
            return new
            {
                Total = await found.CountAsync(ct), PageSize, Items = rows.Select(a => new { a.Id, a.Tag, a.Name, a.Serial, Kind = categories[a.CategoryId].In(service.IsBangla), State = a.State.ToString(), a.HolderId, Holder = a.HolderId is { } h ? names.GetValueOrDefault(h) : null, a.Place, a.NextService, a.WarrantyUntil, a.SeenOn }),
                Kinds = categories.OrderBy(c => c.Value.Name).Select(c => new { Id = c.Key, Name = c.Value.In(service.IsBangla), c.Value.IsRetired }),
            };
        });
        assets.MapGet("/register.xlsx", async (HrmsDbContext db, AssetService service, IEmployeeDirectory employees, BusinessCalendar calendar, CancellationToken ct, AssetState? state = null, Guid? categoryId = null, string? search = null, bool due = false, DateOnly? notSeenSince = null) =>
        {
            service.RequireKeeper();
            var rows = await (await FoundAsync(state, categoryId, search, due, notSeenSince, db, employees, calendar, ct)).OrderBy(a => a.Tag).ToListAsync(ct);
            var (categories, people, today) = (await service.CategoriesAsync(ct), await employees.NamesAsync(rows.Select(a => a.HolderId).OfType<Guid>().Distinct().ToList(), ct), calendar.Today);
            return Excel.File("assets", ["Tag", "Category", "Name", "Serial", "Status", "Holder", "Place", "Bought on", "Price", "Book value", "Supplier", "Warranty until", "Next service", "Last seen", "Note"],
                rows.Select(a => new object?[] { a.Tag, categories[a.CategoryId].Name, a.Name, a.Serial, a.State.ToString(), a.HolderId is { } h ? people.GetValueOrDefault(h) : null, a.Place, a.BoughtOn, a.Price, a.BookValue(categories[a.CategoryId].LifeMonths, today), a.Supplier, a.WarrantyUntil, a.NextService, a.SeenOn, a.Note }));
        });
        // For stickers with a code that a phone can read.
        assets.MapGet("/labels", async (HrmsDbContext db, AssetService service, IEmployeeDirectory employees, TenantCatalog tenants, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct,
            AssetState? state = null, Guid? categoryId = null, string? search = null, bool due = false, DateOnly? notSeenSince = null) =>
        {
            service.RequireKeeper();
            var found = await FoundAsync(state, categoryId, search, due, notSeenSince, db, employees, calendar, ct);
            return new { Address = tenants.Get(user.TenantId).Link(""), Total = await found.CountAsync(ct), Items = await found.OrderBy(a => a.Tag).Take(1000).Select(a => new { a.Id, a.Tag, a.Name, a.Serial }).ToListAsync(ct) };
        });
        assets.MapGet("/template.xlsx", (AssetService service) =>
        {
            service.RequireKeeper();
            return Excel.Template("Assets", AssetImport.Columns);
        });
        assets.MapPost("/import", async (IFormFile file, bool save, AssetImport import, CancellationToken ct) =>
        {
            if (file.Length > 10 * 1024 * 1024)
                throw new DomainException("import.file", "Choose an Excel (.xlsx) file made from the template.");
            await using var stream = file.OpenReadStream();
            return await import.RunAsync(stream, save, ct);
        }).DisableAntiforgery(); // signed in by a header, which no other site can send
        assets.MapPost("/", async (AssetBody body, AssetService service, CancellationToken ct) => Created(new { Id = await service.AddAsync(body, ct) }));
        assets.MapPost("/seen", async (SeenBody body, AssetService service, CancellationToken ct) =>
        {
            var (seen, unknown) = await service.SeenAsync(body, ct);
            return new { Seen = seen, Unknown = unknown };
        });
        assets.MapGet("/{id:guid}", async (Guid id, HrmsDbContext db, AssetService service, IEmployeeDirectory employees, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct) =>
        {
            service.RequireKeeper();
            var a = await db.Set<Asset>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw new NotFoundException("Asset");
            var category = (await service.CategoriesAsync(ct))[a.CategoryId];
            var handovers = await db.Set<Handover>().AsNoTracking().Where(h => h.AssetId == id).OrderByDescending(h => h.GivenOn).ThenByDescending(h => h.Id).ToListAsync(ct);
            var reports = await db.Set<AssetReport>().AsNoTracking().Where(r => r.AssetId == id).OrderByDescending(r => r.Id).ToListAsync(ct);
            var visits = await db.Set<ServiceVisit>().AsNoTracking().Where(s => s.AssetId == id).OrderByDescending(s => s.From).ThenByDescending(s => s.Id).ToListAsync(ct);
            var names = await employees.NamesAsync(handovers.Select(h => h.EmploymentId).Concat(reports.Select(r => r.EmploymentId)).Distinct().ToList(), ct);
            return new
            {
                a.Id, a.Tag, a.CategoryId, Kind = category.In(service.IsBangla), State = a.State.ToString(), a.HolderId, Holder = a.HolderId is { } holder ? names.GetValueOrDefault(holder) : null, a.NextService, a.SeenOn, a.SeenBy, a.EndedOn, a.EndedWhy,
                Data = new AssetData(a.Name, a.Serial, a.BoughtOn, a.Price, a.Supplier, a.WarrantyUntil, a.Place, a.Note, a.More), BookValue = a.BookValue(category.LifeMonths, calendar.Today),
                Handovers = handovers.Select(h => new { h.Id, h.EmploymentId, Name = names.GetValueOrDefault(h.EmploymentId), h.GivenOn, h.GivenBy, GivenCondition = h.GivenCondition.ToString(), h.GivenNote, h.DueBack, ConfirmedAt = h.ConfirmedAt is { } at ? (DateTime?)calendar.Local(at) : null, h.ReturnedOn, h.ReturnedTo, ReturnedCondition = h.ReturnedCondition?.ToString(), h.ReturnedNote }),
                Reports = reports.Select(r => View(r, a, names.GetValueOrDefault(r.EmploymentId), user)), Visits = visits.Select(s => new { s.Id, Kind = s.Kind.ToString(), s.From, s.To, s.By, s.Text, s.Cost, s.Result }),
                Files = await db.Set<AssetFile>().Where(f => f.AssetId == id).OrderBy(f => f.Id).Select(f => new { f.Id, f.Name }).ToListAsync(ct), ServiceCost = visits.Sum(s => s.Cost ?? 0),
            };
        });
        assets.MapPut("/{id:guid}", (Guid id, AssetChange body, AssetService service, CancellationToken ct) => Done(id, service.ChangeAsync(id, body.Data, body.NextService, ct)));
        assets.MapPost("/{id:guid}/give", (Guid id, GiveBody body, AssetService service, CancellationToken ct) => Done(id, service.GiveAsync(id, body, ct)));
        assets.MapPost("/{id:guid}/take-back", (Guid id, TakeBackBody body, AssetService service, CancellationToken ct) => Done(id, service.TakeBackAsync(id, body, ct)));
        assets.MapPost("/{id:guid}/service", (Guid id, ServiceBody body, AssetService service, CancellationToken ct) => Done(id, service.SendToServiceAsync(id, body, ct)));
        assets.MapPost("/{id:guid}/service/done", (Guid id, ServiceDoneBody body, AssetService service, CancellationToken ct) => Done(id, service.ServiceDoneAsync(id, body, ct)));
        assets.MapPost("/{id:guid}/found", (Guid id, AssetService service, CancellationToken ct) => Done(id, service.FoundAsync(id, ct)));
        assets.MapPost("/{id:guid}/end", (Guid id, EndBody body, AssetService service, CancellationToken ct) => Done(id, service.EndAsync(id, body, ct)));
        assets.MapPost("/{id:guid}/files", async (Guid id, IFormFile file, HrmsDbContext db, AssetService service, CancellationToken ct) =>
        {
            service.RequireKeeper();
            if (!await db.Set<Asset>().AnyAsync(a => a.Id == id, ct))
                throw new NotFoundException("Asset");
            if (await db.Set<AssetFile>().CountAsync(f => f.AssetId == id, ct) >= 20)
                throw new DomainException("asset.files", "At most 20 files belong to one thing.");
            var upload = await Uploads.ReadAsync(file, ct);
            var added = new AssetFile(id, upload.Name, upload.ContentType, upload.Content);
            db.Add(added);
            await db.SaveChangesAsync(ct);
            return Created(new { added.Id });
        }).DisableAntiforgery(); // signed in by a header, which no other site can send
        assets.MapGet("/{id:guid}/files/{fileId:guid}", async (Guid id, Guid fileId, HrmsDbContext db, AssetService service, HttpContext http, CancellationToken ct) =>
        {
            service.RequireKeeper();
            var file = await db.Set<AssetFile>().AsNoTracking().SingleOrDefaultAsync(f => f.Id == fileId && f.AssetId == id, ct) ?? throw new NotFoundException("File");
            return Uploads.Send(http, file.Name, file.ContentType, file.Content);
        });
        assets.MapDelete("/{id:guid}/files/{fileId:guid}", async (Guid id, Guid fileId, HrmsDbContext db, AssetService service, CancellationToken ct) =>
        {
            service.RequireKeeper();
            db.Remove(await db.Set<AssetFile>().SingleOrDefaultAsync(f => f.Id == fileId && f.AssetId == id, ct) ?? throw new NotFoundException("File"));
            await db.SaveChangesAsync(ct);
            return new { Id = fileId };
        });

        // ---- What waits for the keeper
        assets.MapGet("/waiting", async (HrmsDbContext db, AssetService service, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            service.RequireKeeper();
            var categories = await service.CategoriesAsync(ct);
            var wishes = await db.Set<AssetWish>().AsNoTracking().Where(w => w.State == WishState.Approved).OrderBy(w => w.NeededBy ?? DateOnly.MaxValue).ThenBy(w => w.Id).ToListAsync(ct);
            var reports = await (from r in db.Set<AssetReport>().AsNoTracking() join a in db.Set<Asset>().AsNoTracking() on r.AssetId equals a.Id where r.SettledOn == null || (r.ToPay != null && r.PaidOn == null) orderby r.Id select new { Report = r, Asset = a }).ToListAsync(ct);
            var names = await employees.NamesAsync(wishes.Select(w => w.EmploymentId).Concat(reports.Select(r => r.Report.EmploymentId)).Distinct().ToList(), ct);
            var kinds = wishes.Select(w => w.CategoryId).Distinct().ToList();
            var stock = (await db.Set<Asset>().Where(a => a.State == AssetState.InStock && kinds.Contains(a.CategoryId)).OrderBy(a => a.Tag).Select(a => new { a.Id, a.Tag, a.Name, a.CategoryId }).ToListAsync(ct)).ToLookup(a => a.CategoryId);
            return new
            {
                Requests = wishes.Select(w => new { w.Id, w.EmploymentId, Name = names.GetValueOrDefault(w.EmploymentId), Kind = categories[w.CategoryId].In(service.IsBangla), w.Reason, w.NeededBy, InStock = stock[w.CategoryId].Take(100) }),
                Reports = reports.Select(r => View(r.Report, r.Asset, names.GetValueOrDefault(r.Report.EmploymentId), user)),
            };
        });
        assets.MapDelete("/waiting/requests/{id:guid}", (Guid id, AssetService service, CancellationToken ct) => Done(id, service.DropAsync(id, ct)));
        assets.MapPost("/reports/{id:guid}/settle", (Guid id, SettleBody body, AssetService service, CancellationToken ct) => Done(id, service.SettleAsync(id, body, ct)));
        assets.MapPost("/reports/{id:guid}/paid", (Guid id, AssetService service, CancellationToken ct) => Done(id, service.PaidAsync(id, ct)));

        assets.MapGet("/overview", async (HrmsDbContext db, AssetService service, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            if (!user.IsInRole(Roles.Management))
                service.RequireKeeper();
            var (categories, today) = (await service.CategoriesAsync(ct), calendar.Today);
            var all = await db.Set<Asset>().AsNoTracking().Where(a => a.State != AssetState.Retired).ToListAsync(ct);
            var yearAgo = today.AddYears(-1);
            return new
            {
                Count = all.Count, InStock = all.Count(a => a.State == AssetState.InStock), WithPeople = all.Count(a => a.State == AssetState.WithPerson), InRepair = all.Count(a => a.State == AssetState.InRepair), Lost = all.Count(a => a.State == AssetState.Lost),
                Price = all.Sum(a => a.Price ?? 0), BookValue = all.Sum(a => a.BookValue(categories[a.CategoryId].LifeMonths, today) ?? 0), ServiceDue = all.Count(a => a.NextService <= today && a.State != AssetState.Lost), WarrantyEnding = all.Count(a => a.WarrantyUntil >= today && a.WarrantyUntil <= today.AddDays(60)),
                Unconfirmed = await db.Set<Handover>().CountAsync(h => h.ReturnedOn == null && h.ConfirmedAt == null, ct), ServiceCost = await db.Set<ServiceVisit>().Where(s => s.To >= yearAgo).SumAsync(s => s.Cost ?? 0, ct),
                Kinds = all.GroupBy(a => a.CategoryId).OrderByDescending(g => g.Count()).Select(g => new { g.Key, Name = categories[g.Key].In(service.IsBangla), Count = g.Count(), InStock = g.Count(a => a.State == AssetState.InStock), Price = g.Sum(a => a.Price ?? 0), BookValue = g.Sum(a => a.BookValue(categories[g.Key].LifeMonths, today) ?? 0) }),
            };
        });

        assets.MapGet("/categories", async (AssetService service, CancellationToken ct) =>
        {
            service.RequireKeeper();
            return (await service.CategoriesAsync(ct)).OrderBy(c => c.Value.IsRetired).ThenBy(c => c.Value.Name).Select(c => new { Id = c.Key, Data = c.Value });
        });
        assets.MapPost("/categories", async (CategoryData body, HrmsDbContext db, AssetService service, CancellationToken ct) => Created(new { Id = await SaveAsync(null, body, db, service, ct) }));
        assets.MapPut("/categories/{id:guid}", async (Guid id, CategoryData body, HrmsDbContext db, AssetService service, CancellationToken ct) => new { Id = await SaveAsync(id, body, db, service, ct) });
    }

    private static async Task<Guid> SaveAsync(Guid? id, CategoryData body, HrmsDbContext db, AssetService service, CancellationToken ct)
    {
        service.RequireKeeper();
        var data = body.Checked();
        var all = await db.Set<AssetCategory>().ToListAsync(ct);
        if (all.Any(c => c.Id != id && c.Data.Prefix == data.Prefix))
            throw new DomainException("asset.prefix", "Another kind begins with these letters.");
        var category = id is null ? new AssetCategory(data) : all.SingleOrDefault(c => c.Id == id) ?? throw new NotFoundException("Category");
        category.Data = data;
        if (id is null)
            db.Add(category);
        await db.SaveChangesAsync(ct);
        return category.Id;
    }

    private static object View(AssetReport r, Asset a, string? name, ICurrentUser user) => new
    {
        r.Id, AssetId = a.Id, a.Tag, Asset = a.Name, r.EmploymentId, Name = name, Kind = r.Kind.ToString(), r.On, r.Text, Outcome = r.Outcome?.ToString(), r.Answer, r.SettledBy, r.SettledOn, r.ToPay, r.PaidOn, CanSettle = r.EmploymentId != user.EmploymentId,
    };

    private static async Task<List<object>> HeldAsync(Guid employmentId, HrmsDbContext db, AssetService service, CancellationToken ct)
    {
        var categories = await service.CategoriesAsync(ct);
        var rows = await (from h in db.Set<Handover>().AsNoTracking() join a in db.Set<Asset>().AsNoTracking() on h.AssetId equals a.Id where h.EmploymentId == employmentId orderby h.ReturnedOn != null, h.GivenOn descending select new { Handover = h, Asset = a }).Take(200).ToListAsync(ct);
        var ids = rows.Select(r => r.Asset.Id).Distinct().ToList();
        var reports = (await db.Set<AssetReport>().AsNoTracking().Where(r => r.EmploymentId == employmentId && ids.Contains(r.AssetId)).OrderByDescending(r => r.Id).ToListAsync(ct)).ToLookup(r => r.AssetId);
        return rows.Select(object (r) => new
        {
            r.Handover.Id, AssetId = r.Asset.Id, r.Asset.Tag, r.Asset.Name, r.Asset.Serial, Kind = categories[r.Asset.CategoryId].In(service.IsBangla), categories[r.Asset.CategoryId].IsReturned, State = r.Asset.State.ToString(), r.Handover.GivenOn, GivenCondition = r.Handover.GivenCondition.ToString(), r.Handover.GivenNote, r.Handover.DueBack, IsConfirmed = r.Handover.ConfirmedAt is not null, r.Handover.ReturnedOn,
            Reports = reports[r.Asset.Id].Select(x => new { x.Id, Kind = x.Kind.ToString(), x.On, x.Text, Outcome = x.Outcome?.ToString(), x.Answer, x.ToPay, x.PaidOn }),
        }).ToList();
    }

    private static async Task<IQueryable<Asset>> FoundAsync(AssetState? state, Guid? categoryId, string? search, bool due, DateOnly? notSeenSince, HrmsDbContext db, IEmployeeDirectory employees, BusinessCalendar calendar, CancellationToken ct)
    {
        var found = db.Set<Asset>().AsNoTracking().Where(a => state == null ? a.State != AssetState.Retired : a.State == state);
        if (categoryId is not null)
            found = found.Where(a => a.CategoryId == categoryId);
        if (due)
        {
            var today = calendar.Today;
            found = found.Where(a => a.NextService <= today && a.State != AssetState.Lost);
        }
        if (notSeenSince is not null)
            found = found.Where(a => a.SeenOn == null || a.SeenOn < notSeenSince);
        if (Words.Cut(search, 100) is { Length: > 0 } words)
        {
            var people = (await employees.EveryoneAsync(ct)).Where(p => p.FullName.Contains(words, StringComparison.OrdinalIgnoreCase) || p.EmployeeNo.Equals(words, StringComparison.OrdinalIgnoreCase)).Select(p => p.Id).Take(500).ToList();
            found = found.Where(a => a.Tag.Contains(words) || a.Name.Contains(words) || a.Serial!.Contains(words) || (a.HolderId != null && people.Contains(a.HolderId.Value)));
        }
        return found;
    }
}
