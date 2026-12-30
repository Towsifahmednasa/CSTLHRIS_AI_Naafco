using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Records;

/// <summary>The papers of the company, and the log of who opened which paper.</summary>
public sealed class DocumentService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, IPositionDirectory positions, INotifications notifications, IAccountDirectory accounts) : IAccessLog, IBackgroundWork
{
    public bool IsBangla => user.Language == "bn";

    /// <summary>HR sees everything, others what is meant for them.</summary>
    public async Task<List<CompanyDocument>> ReadableAsync(CancellationToken ct)
    {
        var all = await db.Set<CompanyDocument>().AsNoTracking().ToListAsync(ct);
        if (user.IsHr())
            return all;
        var me = user.EmploymentId is { } id ? (await employees.EveryoneAsync(ct)).FirstOrDefault(p => p.Id == id) : null;
        if (me is null)
            return [];
        var units = (await positions.ChoicesAsync(ct)).Units.ToDictionary(u => u.Id);
        return all.Where(d => !d.Data.IsRetired && d.Data.Audience.Includes(me, units)).ToList();
    }

    public async Task<Guid> SaveAsync(Guid? id, DocumentData data, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        var checkedData = data.Checked();
        var document = id is null ? new CompanyDocument(checkedData) : await db.Set<CompanyDocument>().SingleOrDefaultAsync(d => d.Id == id, ct) ?? throw new NotFoundException("Document");
        document.Data = checkedData;
        if (id is null)
            db.Add(document);
        await db.SaveChangesAsync(ct);
        return document.Id;
    }

    public async Task<int> AddVersionAsync(Guid id, Upload file, string? note, bool tell, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"document:{id}", ct);
        var document = await db.Set<CompanyDocument>().AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, ct) ?? throw new NotFoundException("Document");
        var last = await db.Set<DocumentVersion>().Where(v => v.DocumentId == id).MaxAsync(v => (int?)v.Number, ct) ?? 0;
        var now = calendar.Now;
        await db.Set<DocumentVersion>().Where(v => v.DocumentId == id && v.ReplacedAt == null).ExecuteUpdateAsync(s => s.SetProperty(v => v.ReplacedAt, now), ct);
        db.Add(new DocumentVersion(id, last + 1, file.Name, file.ContentType, file.Content, Words.Optional(note, 500), user.DisplayName, now));
        if (tell)
        {
            var units = (await positions.ChoicesAsync(ct)).Units.ToDictionary(u => u.Id);
            await notifications.SendAsync(new("DocumentNew", document.Data.Title, "", "/documents"), (await employees.EveryoneAsync(ct)).Where(p => document.Data.Audience.Includes(p, units)).Select(p => p.Id).ToList(), ct);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return last + 1;
    }

    public async Task<DocumentVersion> OpenAsync(Guid id, int? number, CancellationToken ct)
    {
        var document = (await ReadableAsync(ct)).SingleOrDefault(d => d.Id == id) ?? throw new NotFoundException("Document");
        // Old versions are for HR.
        var hr = user.IsHr();
        var version = await db.Set<DocumentVersion>().AsNoTracking().Where(v => v.DocumentId == id && (number == null || v.Number == number) && ((number != null && hr) || v.ReplacedAt == null)).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("File");
        await NoteAsync("document", id, $"{document.Data.Title}, {version.Number}", null, ct);
        return version;
    }

    public async Task NoteAsync(string kind, Guid id, string name, Guid? employmentId, CancellationToken ct)
    {
        db.Add(new DocumentAccess(kind, id, Words.Cut(name, 200), employmentId, user.UserId, user.DisplayName, calendar.Now));
        await db.SaveChangesAsync(ct);
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var soon = calendar.Today.AddDays(14);
        var due = (await db.Set<CompanyDocument>().ToListAsync(ct)).Where(d => !d.Data.IsRetired && d.Data.ReviewOn <= soon && d.ToldReview != d.Data.ReviewOn).ToList();
        if (due.Count == 0)
            return;
        var hr = (await accounts.FindAsync([], [Roles.HrAdmin], ct)).Select(a => a.UserId).ToList();
        foreach (var d in due)
        {
            notifications.Send(new("DocumentReview", d.Data.Title, "", "/documents"), hr);
            d.ToldReview = d.Data.ReviewOn;
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }
}
