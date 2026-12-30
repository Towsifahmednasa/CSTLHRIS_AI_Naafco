using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Engagement;

public sealed record CaseKeyBody(string? Key);
public sealed record CaseMessageBody(string? Text, bool IsNote = false, string? Key = null);
public sealed record CaseDecisionBody(CaseState To, string? Why, string? Key = null);

internal static class CaseEndpoints
{
    public static void MapCases(this RouteGroupBuilder engagement)
    {
        var cases = engagement.MapGroup("/cases");

        cases.MapGet("", async (HrmsDbContext db, CaseService service, People people, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var (settings, today) = (await people.SettingsAsync(ct), calendar.Today);
            var kinds = settings.CaseKinds.ToDictionary(k => k.Code, k => k.In(people.IsBangla));
            var toHandle = await service.ToHandleAsync(ct);
            var mine = await db.Set<Case>().AsNoTracking().Where(c => c.RaisedById != null && c.RaisedById == user.EmploymentId).OrderByDescending(c => c.Number).ToListAsync(ct);
            var names = await people.NamesAsync(toHandle.Select(c => c.RaisedById), ct);
            object Row(Case c, bool asHandler) => new
            {
                c.Id, c.Number, Kind = kinds.GetValueOrDefault(c.KindCode), Severity = c.Severity.ToString(), c.Subject, State = c.State.ToString(), c.On, c.DueOn, c.IsAnonymous, c.HandlerName, IsLate = c.DueOn < today && c.State is CaseState.Received or CaseState.Investigating,
                RaisedBy = asHandler && c.RaisedById is { } who ? names.GetValueOrDefault(who) : null, IsForMe = asHandler && c.HandlerUserId == user.UserId,
            };
            return new { service.MayHandle, settings.CaseDays, settings.AnonymousCases, Kinds = settings.CaseKinds.Where(k => !k.IsRetired).Select(k => new { k.Code, Name = k.In(people.IsBangla) }), Mine = mine.Select(c => Row(c, false)), ToHandle = toHandle.Select(c => Row(c, true)) };
        });
        cases.MapPost("", async (CaseBody body, CaseService service, CancellationToken ct) =>
        {
            var (id, number, key) = await service.RaiseAsync(body, ct);
            return Results.Json(new { Id = key is null ? id : (Guid?)null, Number = number, Key = key }, statusCode: StatusCodes.Status201Created);
        });

        // One address for both sides. Whoever raised it sees what is meant for them.
        cases.MapGet("/{id:guid}", async (Guid id, HrmsDbContext db, CaseService service, People people, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            if (await db.Set<Case>().AnyAsync(c => c.Id == id && c.RaisedById != null && c.RaisedById == user.EmploymentId, ct))
                return await ShowAsync(await service.MineAsync(id, ct), true, db, service, people, calendar, ct);
            var c = await service.OpenAsync(id, ct);
            await service.NoteOpeningAsync(c, ct);
            return await ShowAsync(c, false, db, service, people, calendar, ct);
        });
        cases.MapPost("/by-key", async (CaseKeyBody body, HrmsDbContext db, CaseService service, People people, BusinessCalendar calendar, CancellationToken ct) =>
            await ShowAsync(await service.ByKeyAsync(body.Key, ct), true, db, service, people, calendar, ct));

        cases.MapPost("/{id:guid}/messages", async (Guid id, CaseMessageBody body, HrmsDbContext db, CaseService service, ICurrentUser user, CancellationToken ct) =>
        {
            var (c, isRaiser) = await SideAsync(id, body.Key, db, service, user, ct);
            await service.WriteAsync(c, isRaiser, body.Text, body.IsNote, null, ct);
            return new { c.Number };
        });
        cases.MapPost("/{id:guid}/files", async (Guid id, IFormFile file, [FromForm] string? key, [FromForm] bool? isNote, HrmsDbContext db, CaseService service, ICurrentUser user, CancellationToken ct) =>
        {
            var (c, isRaiser) = await SideAsync(id, key, db, service, user, ct);
            using var memory = new MemoryStream();
            if (file.Length <= CaseFile.MaxBytes)
                await file.CopyToAsync(memory, ct);
            await service.WriteAsync(c, isRaiser, null, isNote == true, (Path.GetFileName(file.FileName), memory.ToArray()), ct);
            return new { c.Number };
        }).DisableAntiforgery(); // signed in by a header, which no other site can send
        // A POST, so that the key never stands in an address.
        cases.MapPost("/{id:guid}/files/{fileId:guid}", async (Guid id, Guid fileId, CaseKeyBody body, HrmsDbContext db, CaseService service, ICurrentUser user, HttpContext http, CancellationToken ct) =>
        {
            var (c, isRaiser) = await SideAsync(id, body.Key, db, service, user, ct);
            var file = await db.Set<CaseFile>().AsNoTracking().SingleOrDefaultAsync(f => f.Id == fileId && f.CaseId == c.Id, ct);
            if (file is null || (isRaiser && await db.Set<CaseEntry>().AnyAsync(e => e.FileId == fileId && e.Kind == CaseEntryKind.Note, ct)))
                throw new NotFoundException("File");
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(file.Content, file.ContentType, file.Name);
        });
        cases.MapPost("/{id:guid}/decide", async (Guid id, CaseDecisionBody body, HrmsDbContext db, CaseService service, ICurrentUser user, CancellationToken ct) =>
        {
            var (c, isRaiser) = await SideAsync(id, body.Key, db, service, user, ct);
            if (!isRaiser)
                throw new ForbiddenException("Only the person who raised the case can do this.");
            await service.DecideAsync(c, body.To, body.Why, ct);
            return new { c.Number };
        });
        cases.MapPut("/{id:guid}", (Guid id, CaseWorkBody body, CaseService service, CancellationToken ct) => EngagementModule.Done(id, service.WorkAsync(id, body, ct)));
    }

    private static async Task<(Case Case, bool IsRaiser)> SideAsync(Guid id, string? key, HrmsDbContext db, CaseService service, ICurrentUser user, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(key))
            return await service.ByKeyAsync(key, ct) is { } c && c.Id == id ? (c, true) : throw new NotFoundException("Case");
        return await db.Set<Case>().AnyAsync(c => c.Id == id && c.RaisedById != null && c.RaisedById == user.EmploymentId, ct) ? (await service.MineAsync(id, ct), true) : (await service.OpenAsync(id, ct), false);
    }

    private static async Task<object> ShowAsync(Case c, bool isRaiser, HrmsDbContext db, CaseService service, People people, BusinessCalendar calendar, CancellationToken ct)
    {
        var settings = await people.SettingsAsync(ct);
        var entries = await db.Set<CaseEntry>().AsNoTracking().Where(e => e.CaseId == c.Id && (!isRaiser || e.Kind == CaseEntryKind.Message || e.Kind == CaseEntryKind.Step)).OrderBy(e => e.Order).ToListAsync(ct);
        var files = await db.Set<CaseFile>().Where(f => f.CaseId == c.Id).Select(f => new { f.Id, f.Name }).ToDictionaryAsync(f => f.Id, f => f.Name, ct);
        var names = await people.NamesAsync([c.RaisedById, .. c.Excluded], ct);
        return new
        {
            c.Id, c.Number, c.KindCode, Kind = settings.CaseKinds.FirstOrDefault(k => k.Code == c.KindCode)?.In(people.IsBangla), Severity = c.Severity.ToString(), c.Subject, c.Text, State = c.State.ToString(), c.On, c.DueOn, c.IsAnonymous, c.HandlerUserId, c.HandlerName,
            IsLate = c.DueOn < calendar.Today && c.State is CaseState.Received or CaseState.Investigating, RaisedBy = c.RaisedById is { } who ? names.GetValueOrDefault(who) : null, About = c.Excluded.Select(e => names.GetValueOrDefault(e)),
            Finding = c.Finding?.ToString(), c.Outcome, c.ResolvedOn, c.Reopened, IsRaiser = isRaiser, CanReopen = service.CanReopen(c, settings), ReopenUntil = c.ResolvedOn?.AddDays(settings.ReopenDays),
            Handlers = isRaiser ? [] : await service.HandlersAsync(c, ct), Kinds = isRaiser ? [] : settings.CaseKinds.Where(k => !k.IsRetired || k.Code == c.KindCode).Select(k => new { k.Code, Name = k.In(people.IsBangla) }),
            Entries = entries.Select(e => new { e.Order, Kind = e.Kind.ToString(), e.IsFromRaiser, e.ByName, At = calendar.Local(e.At), HasHour = !(e.IsFromRaiser && c.IsAnonymous), e.Text, e.FileId, FileName = e.FileId is { } f ? files.GetValueOrDefault(f) : null }),
        };
    }
}
