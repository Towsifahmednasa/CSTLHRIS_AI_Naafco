using System.Text.Json;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Assets;

public sealed record AssetBody(Guid CategoryId, string? Tag, AssetData Data);
public sealed record GiveBody(Guid EmploymentId, DateOnly On, Condition Condition, string? Note, DateOnly? DueBack, Guid? WishId = null);
public sealed record TakeBackBody(DateOnly On, Condition Condition, string? Note, string? Place);
public sealed record ServiceBody(ServiceKind Kind, DateOnly From, string? By, string Text);
public sealed record ServiceDoneBody(DateOnly To, decimal? Cost, string? Result);
public sealed record EndBody(string Why);
public sealed record ReportBody(ReportKind Kind, string Text);
public sealed record SettleBody(ReportOutcome Outcome, string? Answer, decimal? ToPay);
public sealed record SeenBody(string Tags, string? Place);
public sealed record WishBody(Guid CategoryId, string? Reason, DateOnly? NeededBy);

/// <summary>What the approver sees.</summary>
public sealed record WishPayload(string Category, string? CategoryBn, string Reason, DateOnly? NeededBy, int InStock, List<string> HasNow);

public sealed class AssetService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, IWorkflowService workflow, INotifications notifications, IAccountDirectory accounts)
    : IApprovedChangeHandler, IBackgroundWork, IClearance
{
    public const string WishType = "asset.request";

    public bool IsKeeper => user.IsHr() || user.IsInRole(Roles.Assets);
    public bool IsBangla => user.Language == "bn";

    public void RequireKeeper()
    {
        if (!IsKeeper)
            throw new ForbiddenException("You do not have permission for this action.");
    }

    public Task<Dictionary<Guid, CategoryData>> CategoriesAsync(CancellationToken ct) => db.Set<AssetCategory>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Data, ct);

    public async Task<Guid> AddAsync(AssetBody body, CancellationToken ct)
    {
        RequireKeeper();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync("asset-tag", ct);
        var category = (await CategoriesAsync(ct)).GetValueOrDefault(body.CategoryId) is { IsRetired: false } c ? c : throw new DomainException("asset.kind", "Choose what kind of thing it is.");
        var id = await AddOneAsync(body, category, await LastNumbersAsync(ct), ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return id;
    }

    /// <summary>The caller holds "asset-tag" and saves.</summary>
    internal async Task<Guid> AddOneAsync(AssetBody body, CategoryData category, Dictionary<string, int> last, CancellationToken ct)
    {
        var tag = Words.Optional(body.Tag, 40)?.ToUpperInvariant();
        if (tag is null)
            tag = $"{category.Prefix}-{last[category.Prefix] = last.GetValueOrDefault(category.Prefix) + 1:0000}";
        else if (await db.Set<Asset>().AnyAsync(a => a.Tag == tag, ct))
            throw new DomainException("asset.tag", $"The number {tag} is taken.");
        var asset = new Asset(tag, body.CategoryId);
        asset.Set(body.Data);
        asset.NextService = category.ServiceMonths is { } months ? (body.Data.BoughtOn is { } bought && bought.AddMonths(months) > calendar.Today ? bought : calendar.Today).AddMonths(months) : null;
        db.Add(asset);
        return asset.Id;
    }

    internal async Task<Dictionary<string, int>> LastNumbersAsync(CancellationToken ct) =>
        (await db.Set<Asset>().Select(a => a.Tag).ToListAsync(ct)).Select(t => (Dash: t.LastIndexOf('-'), Tag: t)).Where(t => t.Dash > 0 && int.TryParse(t.Tag[(t.Dash + 1)..], out _))
            .GroupBy(t => t.Tag[..t.Dash]).ToDictionary(g => g.Key, g => g.Max(t => int.Parse(t.Tag[(t.Dash + 1)..])));

    public Task ChangeAsync(Guid id, AssetData data, DateOnly? nextService, CancellationToken ct) => WithAsync(id, asset =>
    {
        asset.Set(data);
        asset.NextService = nextService;
        return Task.CompletedTask;
    }, ct);

    public Task GiveAsync(Guid id, GiveBody body, CancellationToken ct) => WithAsync(id, async asset =>
    {
        if (asset.State != AssetState.InStock)
            throw new ConflictException("This is not in stock.");
        RequirePast(body.On);
        if (body.DueBack < body.On)
            throw new DomainException("asset.day", "Check the day.");
        var person = (await employees.EveryoneAsync(ct)).FirstOrDefault(p => p.Id == body.EmploymentId) ?? throw new DomainException("asset.person", "Choose somebody who works here today.");
        if (await db.Set<Handover>().AnyAsync(h => h.AssetId == id && h.ReturnedOn > body.On, ct))
            throw new DomainException("asset.day", "Check the day.");
        db.Add(new Handover(id, person.Id, body.On, user.DisplayName, body.Condition, Words.Optional(body.Note, 1000), body.DueBack));
        (asset.State, asset.HolderId, asset.SeenOn, asset.SeenBy) = (AssetState.WithPerson, person.Id, calendar.Today, user.DisplayName);
        if (body.WishId is { } wishId)
        {
            var wish = await db.Set<AssetWish>().SingleOrDefaultAsync(w => w.Id == wishId && w.EmploymentId == person.Id && w.State == WishState.Approved && w.CategoryId == asset.CategoryId, ct)
                ?? throw new ConflictException("This request is not waiting for such a thing.");
            (wish.State, wish.AssetId) = (WishState.Given, id);
        }
        await notifications.SendAsync(new("AssetGiven", asset.Name, asset.Tag, "/assets"), [person.Id], ct);
    }, ct);

    public Task TakeBackAsync(Guid id, TakeBackBody body, CancellationToken ct) => WithAsync(id, async asset =>
    {
        var open = await OpenHandoverAsync(id, ct) ?? throw new ConflictException("Nobody has this.");
        RequirePast(body.On);
        if (body.On < open.GivenOn)
            throw new DomainException("asset.day", "Check the day.");
        await EndHandoverAsync(asset, open, body.On, body.Condition, body.Note, ct);
        asset.Place = Words.Optional(body.Place) ?? asset.Place;
        // Something that was lost came back, and what is being repaired stays there.
        if (asset.State is AssetState.WithPerson or AssetState.Lost)
            asset.State = AssetState.InStock;
    }, ct);

    private async Task EndHandoverAsync(Asset asset, Handover open, DateOnly on, Condition? condition, string? note, CancellationToken ct)
    {
        (open.ReturnedOn, open.ReturnedTo, open.ReturnedCondition, open.ReturnedNote) = (on, user.DisplayName, condition, Words.Optional(note, 1000));
        (asset.HolderId, asset.SeenOn, asset.SeenBy) = (null, condition is null ? asset.SeenOn : calendar.Today, condition is null ? asset.SeenBy : user.DisplayName);
        if (condition is not null)
            await notifications.SendAsync(new("AssetReturned", asset.Name, asset.Tag, "/assets"), [open.EmploymentId], ct);
    }

    public Task SendToServiceAsync(Guid id, ServiceBody body, CancellationToken ct) => WithAsync(id, asset =>
    {
        if (asset.State is not (AssetState.InStock or AssetState.WithPerson) || !Enum.IsDefined(body.Kind))
            throw new ConflictException("This cannot be repaired now.");
        RequirePast(body.From);
        db.Add(new ServiceVisit(id, body.Kind, body.From, Words.Optional(body.By), Words.Text(body.Text, 1000)));
        asset.State = AssetState.InRepair;
        return Task.CompletedTask;
    }, ct);

    public Task ServiceDoneAsync(Guid id, ServiceDoneBody body, CancellationToken ct) => WithAsync(id, async asset =>
    {
        var visit = await db.Set<ServiceVisit>().SingleOrDefaultAsync(s => s.AssetId == id && s.To == null, ct) ?? throw new ConflictException("This is not being repaired.");
        RequirePast(body.To);
        if (body.To < visit.From || body.Cost is < 0 or > 1_000_000_000)
            throw new DomainException("asset.day", "Check the day.");
        (visit.To, visit.Cost, visit.Result) = (body.To, body.Cost is { } cost ? Math.Round(cost, 2) : null, Words.Optional(body.Result, 1000));
        asset.State = asset.HolderId is null ? AssetState.InStock : AssetState.WithPerson;
        if ((await CategoriesAsync(ct))[asset.CategoryId].ServiceMonths is { } months)
            asset.NextService = body.To.AddMonths(months);
        if (asset.HolderId is { } holder)
            await notifications.SendAsync(new("AssetRepaired", asset.Name, asset.Tag, "/assets"), [holder], ct);
    }, ct);

    /// <summary>Sold, given away or thrown away.</summary>
    public Task EndAsync(Guid id, EndBody body, CancellationToken ct) => WithAsync(id, asset =>
    {
        if (asset.State is not (AssetState.InStock or AssetState.Lost) || asset.HolderId is not null)
            throw new ConflictException("Take it back first.");
        (asset.State, asset.EndedOn, asset.EndedWhy, asset.NextService) = (AssetState.Retired, calendar.Today, Words.Text(body.Why, 500), null);
        return Task.CompletedTask;
    }, ct);

    public Task FoundAsync(Guid id, CancellationToken ct) => WithAsync(id, asset =>
    {
        if (asset.State != AssetState.Lost)
            throw new ConflictException("This is not lost.");
        (asset.State, asset.SeenOn, asset.SeenBy) = (asset.HolderId is null ? AssetState.InStock : AssetState.WithPerson, calendar.Today, user.DisplayName);
        return Task.CompletedTask;
    }, ct);

    /// <summary>While counting: the numbers from the stickers, one after the other. Tells which of them nobody knows.</summary>
    public async Task<(int Seen, List<string> Unknown)> SeenAsync(SeenBody body, CancellationToken ct)
    {
        RequireKeeper();
        var tags = (body.Tags ?? "").Split([' ', ',', ';', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(t => t.ToUpperInvariant()).Distinct().ToList();
        if (tags.Count is 0 or > 1000)
            throw new DomainException("asset.tags", "Enter 1 to 1,000 numbers.");
        var found = await db.Set<Asset>().Where(a => tags.Contains(a.Tag)).ToListAsync(ct);
        var place = Words.Optional(body.Place);
        foreach (var asset in found)
        {
            (asset.SeenOn, asset.SeenBy) = (calendar.Today, user.DisplayName);
            if (place is not null && asset.HolderId is null)
                asset.Place = place;
        }
        await db.SaveChangesAsync(ct);
        return (found.Count, tags.Except(found.Select(a => a.Tag)).ToList());
    }

    public async Task ConfirmAsync(Guid handoverId, CancellationToken ct)
    {
        var handover = await db.Set<Handover>().SingleOrDefaultAsync(h => h.Id == handoverId && h.EmploymentId == user.EmploymentId, ct) ?? throw new NotFoundException("Handover");
        handover.ConfirmedAt ??= calendar.Now;
        await db.SaveChangesAsync(ct);
    }

    public async Task<Guid> ReportAsync(Guid handoverId, ReportBody body, CancellationToken ct)
    {
        var handover = await db.Set<Handover>().AsNoTracking().SingleOrDefaultAsync(h => h.Id == handoverId && h.EmploymentId == user.EmploymentId && h.ReturnedOn == null, ct) ?? throw new NotFoundException("Handover");
        if (!Enum.IsDefined(body.Kind))
            throw new DomainException("asset.kind", "Choose what kind of thing it is.");
        AssetReport? report = null;
        await HoldAsync(handover.AssetId, async asset =>
        {
            if (await db.Set<AssetReport>().AnyAsync(r => r.AssetId == asset.Id && r.SettledOn == null, ct))
                throw new ConflictException("This was reported already.");
            db.Add(report = new AssetReport(asset.Id, handover.EmploymentId, body.Kind, calendar.Today, Words.Text(body.Text, 2000)));
            if (body.Kind == ReportKind.Loss)
                asset.State = AssetState.Lost;
            notifications.Send(new(body.Kind == ReportKind.Loss ? "AssetLost" : "AssetBroken", asset.Name, asset.Tag, $"/assets-admin/{asset.Id}"), await KeepersAsync(ct));
        }, ct);
        return report!.Id;
    }

    public async Task SettleAsync(Guid reportId, SettleBody body, CancellationToken ct)
    {
        RequireKeeper();
        var about = await db.Set<AssetReport>().AsNoTracking().SingleOrDefaultAsync(r => r.Id == reportId, ct) ?? throw new NotFoundException("Report");
        if (about.EmploymentId == user.EmploymentId)
            throw new ForbiddenException("Somebody else has to decide about your report.");
        await HoldAsync(about.AssetId, async asset =>
        {
            var report = await db.Set<AssetReport>().SingleAsync(r => r.Id == reportId, ct);
            if (report.SettledOn is not null)
                throw new ConflictException("This was settled already.");
            var isLoss = report.Kind == ReportKind.Loss;
            if (!Enum.IsDefined(body.Outcome) || (body.Outcome == ReportOutcome.Found && !isLoss) || (isLoss && body.Outcome is ReportOutcome.Repair or ReportOutcome.NothingToDo) || body.ToPay is <= 0 or > 1_000_000_000)
                throw new DomainException("asset.outcome", "Choose what happens, and check the amount.");
            (report.Outcome, report.Answer, report.SettledBy, report.SettledOn, report.ToPay) = (body.Outcome, Words.Optional(body.Answer, 1000), user.DisplayName, calendar.Today, body.ToPay is { } pay ? Math.Round(pay, 2) : null);
            switch (body.Outcome)
            {
                case ReportOutcome.Found when asset.State == AssetState.Lost:
                    asset.State = asset.HolderId is null ? AssetState.InStock : AssetState.WithPerson;
                    break;
                case ReportOutcome.Repair when asset.State is AssetState.WithPerson or AssetState.InStock:
                    db.Add(new ServiceVisit(asset.Id, ServiceKind.Repair, calendar.Today, null, Words.Cut(report.Text, 1000)));
                    asset.State = AssetState.InRepair;
                    break;
                case ReportOutcome.WrittenOff:
                    if (await db.Set<ServiceVisit>().SingleOrDefaultAsync(s => s.AssetId == asset.Id && s.To == null, ct) is { } visit)
                        visit.To = calendar.Today;
                    if (await OpenHandoverAsync(asset.Id, ct) is { } open)
                        await EndHandoverAsync(asset, open, calendar.Today, null, null, ct);
                    (asset.State, asset.EndedOn, asset.EndedWhy, asset.NextService) = (AssetState.Retired, calendar.Today, isLoss ? "Lost" : "Damaged", null);
                    break;
            }
            await notifications.SendAsync(new("AssetSettled", asset.Name, asset.Tag, "/assets"), [report.EmploymentId], ct);
        }, ct);
    }

    public async Task PaidAsync(Guid reportId, CancellationToken ct)
    {
        RequireKeeper();
        var report = await db.Set<AssetReport>().SingleOrDefaultAsync(r => r.Id == reportId, ct) ?? throw new NotFoundException("Report");
        if (report.EmploymentId == user.EmploymentId)
            throw new ForbiddenException("Somebody else has to decide about your report.");
        if (report.ToPay is null || report.PaidOn is not null)
            throw new ConflictException("Nothing is to be paid.");
        report.PaidOn = calendar.Today;
        await db.SaveChangesAsync(ct);
    }

    // ---- Requests

    public async Task<(Guid Id, Guid RequestId)> AskAsync(WishBody body, CancellationToken ct)
    {
        var me = await MeAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var wish = new AssetWish(me.Id);
        var submission = await PrepareAsync(wish, body, me, ct);
        db.Add(wish);
        wish.RequestId = await workflow.SubmitAsync(submission, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (wish.Id, wish.RequestId);
    }

    public async Task AskAgainAsync(Guid id, WishBody body, CancellationToken ct)
    {
        var wish = await MyWishAsync(id, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await workflow.ResubmitAsync(wish.RequestId, await PrepareAsync(wish, body, await MeAsync(ct), ct), ct);
        await transaction.CommitAsync(ct);
    }

    public async Task CancelAsync(Guid id, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"wish:{id}", ct);
        var wish = await MyWishAsync(id, ct);
        if (wish.State == WishState.Submitted)
            await workflow.WithdrawAsync(wish.RequestId, null, ct);
        else if (wish.State == WishState.Approved)
            wish.State = WishState.Cancelled;
        else
            throw new ConflictException("This request is over.");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>The keeper cannot give such a thing after all.</summary>
    public async Task DropAsync(Guid id, CancellationToken ct)
    {
        RequireKeeper();
        var wish = await db.Set<AssetWish>().SingleOrDefaultAsync(w => w.Id == id, ct) ?? throw new NotFoundException("Request");
        if (wish.State != WishState.Approved)
            throw new ConflictException("This request is over.");
        wish.State = WishState.Cancelled;
        await notifications.SendAsync(new("AssetWishDropped", (await CategoriesAsync(ct))[wish.CategoryId].Name, "", "/assets"), [wish.EmploymentId], ct);
        await db.SaveChangesAsync(ct);
    }

    public bool IsShort(string transactionType) => true;
    public bool Handles(string transactionType) => transactionType == WishType;
    public IReadOnlyList<WorkflowFact> Facts(string transactionType) => [new("category", false), new("inStock", true)];

    public async Task ApplyAsync(WorkflowRequestInfo request, CancellationToken ct)
    {
        var wish = await db.Set<AssetWish>().SingleAsync(w => w.Id == request.SubjectId, ct);
        wish.State = WishState.Approved;
        var name = (await employees.NamesAsync([wish.EmploymentId], ct)).GetValueOrDefault(wish.EmploymentId) ?? "";
        notifications.Send(new("AssetToGive", (await CategoriesAsync(ct))[wish.CategoryId].Name, name, "/assets-admin?tab=requests"), await KeepersAsync(ct));
    }

    public async Task WithdrawnAsync(WorkflowRequestInfo request, CancellationToken ct) => (await db.Set<AssetWish>().SingleAsync(w => w.Id == request.SubjectId, ct)).State = WishState.Cancelled;

    private async Task<WorkflowSubmission> PrepareAsync(AssetWish wish, WishBody body, EmployeeInfo me, CancellationToken ct)
    {
        var categories = await CategoriesAsync(ct);
        if (categories.GetValueOrDefault(body.CategoryId) is not { IsRetired: false, CanBeAsked: true } category)
            throw new DomainException("asset.kind", "Choose what kind of thing it is.");
        if (body.NeededBy < calendar.Today)
            throw new DomainException("asset.day", "Check the day.");
        wish.Set(body.CategoryId, body.Reason, body.NeededBy);
        var inStock = await db.Set<Asset>().CountAsync(a => a.CategoryId == body.CategoryId && a.State == AssetState.InStock, ct);
        var has = await db.Set<Asset>().Where(a => a.HolderId == me.Id && a.CategoryId == body.CategoryId).Select(a => a.Tag + " " + a.Name).Take(20).ToListAsync(ct);
        return new(WishType, me.FullName, wish.Id, me.Id, JsonSerializer.Serialize(new WishPayload(category.Name, category.NameBn, wish.Reason, wish.NeededBy, inStock, has), JsonSerializerOptions.Web), me.ManagerId, null, DepartmentId: me.DepartmentId,
            Facts: new Dictionary<string, string> { ["category"] = category.Prefix, ["inStock"] = inStock.ToString(System.Globalization.CultureInfo.InvariantCulture) });
    }

    private async Task<EmployeeInfo> MeAsync(CancellationToken ct) =>
        await employees.GetVisibleAsync(user.EmploymentId ?? throw new DomainException("time.no_employee", "This account is not linked to an employee."), calendar.Today, ct);

    private async Task<AssetWish> MyWishAsync(Guid id, CancellationToken ct) => await db.Set<AssetWish>().SingleOrDefaultAsync(w => w.Id == id && w.EmploymentId == user.EmploymentId, ct) ?? throw new NotFoundException("Request");

    // ---- Clearance and reminders

    public async Task<IReadOnlyList<OpenPoint>> OpenAsync(Guid employmentId, CancellationToken ct)
    {
        var categories = await CategoriesAsync(ct);
        var held = await db.Set<Asset>().AsNoTracking().Where(a => a.HolderId == employmentId).ToListAsync(ct);
        var owed = await (from r in db.Set<AssetReport>() join a in db.Set<Asset>() on r.AssetId equals a.Id where r.EmploymentId == employmentId && r.ToPay != null && r.PaidOn == null select new { a.Id, a.Name }).ToListAsync(ct);
        return [.. held.Where(a => categories[a.CategoryId].IsReturned).OrderBy(a => a.Tag).Select(a => new OpenPoint("asset", $"{a.Tag} {a.Name}", $"/assets-admin/{a.Id}")), .. owed.Select(o => new OpenPoint("assetPayment", o.Name, $"/assets-admin/{o.Id}"))];
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var (today, soon) = (calendar.Today, calendar.Today.AddDays(14));
        var keepers = await KeepersAsync(ct);
        foreach (var a in await db.Set<Asset>().Where(a => a.State != AssetState.Retired && a.State != AssetState.Lost && ((a.NextService <= today && (a.ToldService == null || a.ToldService < a.NextService)) || (a.WarrantyUntil >= today && a.WarrantyUntil <= soon && (a.ToldWarranty == null || a.ToldWarranty < a.WarrantyUntil)))).OrderBy(x => x.Id).Take(500).ToListAsync(ct))
        {
            if (a.NextService <= today && (a.ToldService is null || a.ToldService < a.NextService))
            {
                notifications.Send(new("AssetServiceDue", a.Name, a.Tag, $"/assets-admin/{a.Id}"), keepers);
                a.ToldService = a.NextService;
            }
            if (a.WarrantyUntil >= today && a.WarrantyUntil <= soon && (a.ToldWarranty is null || a.ToldWarranty < a.WarrantyUntil))
            {
                notifications.Send(new("AssetWarranty", a.Name, a.Tag, $"/assets-admin/{a.Id}"), keepers);
                a.ToldWarranty = a.WarrantyUntil;
            }
        }
        var leaving = (await employees.EveryoneAsync(ct)).Where(p => p.LastDay <= soon).ToDictionary(p => p.Id);
        var ids = leaving.Keys.ToList();
        var categories = await CategoriesAsync(ct);
        foreach (var x in await (from h in db.Set<Handover>() join a in db.Set<Asset>() on h.AssetId equals a.Id
                                 where h.ReturnedOn == null && ((h.DueBack <= today && !h.ToldDue) || (!h.ToldLeaving && ids.Contains(h.EmploymentId))) select new { Handover = h, Asset = a }).Take(500).ToListAsync(ct))
        {
            if (x.Handover.DueBack <= today && !x.Handover.ToldDue)
            {
                x.Handover.ToldDue = true;
                await notifications.SendAsync(new("AssetDueBack", x.Asset.Name, x.Asset.Tag, "/assets"), [x.Handover.EmploymentId], ct);
            }
            if (!x.Handover.ToldLeaving && leaving.TryGetValue(x.Handover.EmploymentId, out var person))
            {
                x.Handover.ToldLeaving = true;
                if (!categories[x.Asset.CategoryId].IsReturned)
                    continue;
                await notifications.SendAsync(new("AssetDueBack", x.Asset.Name, x.Asset.Tag, "/assets"), [x.Handover.EmploymentId], ct);
                notifications.Send(new("AssetLeaver", $"{x.Asset.Tag} {x.Asset.Name}", person.FullName, $"/assets-admin/{x.Asset.Id}"), keepers);
            }
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    /// <summary>Whoever keeps the things, or HR when nobody has that role.</summary>
    private async Task<List<string>> KeepersAsync(CancellationToken ct)
    {
        var keepers = await accounts.FindAsync([], [Roles.Assets], ct);
        return (keepers.Count > 0 ? keepers : await accounts.FindAsync([], [Roles.HrAdmin], ct)).Select(a => a.UserId).ToList();
    }

    private Task<Handover?> OpenHandoverAsync(Guid assetId, CancellationToken ct) => db.Set<Handover>().SingleOrDefaultAsync(h => h.AssetId == assetId && h.ReturnedOn == null, ct);

    private void RequirePast(DateOnly day)
    {
        if (day > calendar.Today || day < calendar.Today.AddYears(-30))
            throw new DomainException("asset.day", "Check the day.");
    }

    private Task WithAsync(Guid id, Func<Asset, Task> change, CancellationToken ct)
    {
        RequireKeeper();
        return HoldAsync(id, asset => asset.State == AssetState.Retired ? throw new ConflictException("This is not in use any more.") : change(asset), ct);
    }

    private async Task HoldAsync(Guid id, Func<Asset, Task> change, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"asset:{id}", ct);
        await change(await db.Set<Asset>().SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw new NotFoundException("Asset"));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
