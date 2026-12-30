using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Records;

internal static class Endpoints
{
    private const int PageSize = 50;

    private static async Task<object> Done(Guid id, Task work)
    {
        await work;
        return new { Id = id };
    }

    private static IResult Created(object body) => Results.Json(body, statusCode: StatusCodes.Status201Created);

    public static void MapDocuments(this RouteGroupBuilder documents)
    {
        documents.MapGet("/", async (HrmsDbContext db, DocumentService service, IEmployeePapers papers, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var (all, hr) = (await service.ReadableAsync(ct), user.IsHr());
            var current = await db.Set<DocumentVersion>().Where(v => v.ReplacedAt == null).Select(v => new { v.DocumentId, v.Number, v.FileName, v.AddedAt }).ToDictionaryAsync(v => v.DocumentId, ct);
            return new
            {
                CanEdit = hr, IsEmployee = user.EmploymentId is not null,
                Items = all.Where(d => hr || current.ContainsKey(d.Id)).OrderBy(d => d.Data.Folder ?? "").ThenBy(d => d.Data.In(service.IsBangla)).Select(d => new
                {
                    d.Id, Title = d.Data.In(service.IsBangla), d.Data.Folder, d.Data.About, d.Data.IsRetired, ReviewOn = hr ? d.Data.ReviewOn : null,
                    Current = current.TryGetValue(d.Id, out var v) ? new { v.Number, v.FileName, Since = DateOnly.FromDateTime(calendar.Local(v.AddedAt)) } : null,
                }),
                Ending = hr ? await papers.EndingAsync(calendar.Today.AddDays(90), ct) : [],
            };
        });
        documents.MapGet("/{id:guid}", async (Guid id, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var document = await db.Set<CompanyDocument>().AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, ct) ?? throw new NotFoundException("Document");
            var versions = await db.Set<DocumentVersion>().Where(v => v.DocumentId == id).OrderByDescending(v => v.Number).Select(v => new { v.Number, v.FileName, v.Note, v.AddedBy, v.AddedAt }).ToListAsync(ct);
            return new { document.Id, document.Data, Versions = versions.Select(v => new { v.Number, v.FileName, v.Note, v.AddedBy, At = calendar.Local(v.AddedAt) }), Opened = await db.Set<DocumentAccess>().Where(a => a.DocumentId == id).Select(a => a.UserId).Distinct().CountAsync(ct) };
        });
        documents.MapPost("/", async (DocumentData body, DocumentService service, CancellationToken ct) => Created(new { Id = await service.SaveAsync(null, body, ct) }));
        documents.MapPut("/{id:guid}", (Guid id, DocumentData body, DocumentService service, CancellationToken ct) => Done(id, service.SaveAsync(id, body, ct)));
        documents.MapPost("/{id:guid}/versions", async (Guid id, IFormFile file, [FromForm] string? note, [FromForm] bool? tell, DocumentService service, CancellationToken ct) =>
            Created(new { Number = await service.AddVersionAsync(id, await Uploads.ReadAsync(file, ct, 20 * 1024 * 1024, workbooks: true), note, tell == true, ct) })).DisableAntiforgery(); // signed in by a header, which no other site can send
        documents.MapGet("/{id:guid}/file", async (Guid id, DocumentService service, HttpContext http, CancellationToken ct, int? version = null) =>
        {
            var file = await service.OpenAsync(id, version, ct);
            return Uploads.Send(http, file.FileName, file.ContentType, file.Content);
        });
        documents.MapGet("/log", async (HrmsDbContext db, IEmployeeDirectory employees, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, string? search = null, Guid? employmentId = null, int page = 1) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var found = db.Set<DocumentAccess>().AsNoTracking().Where(a => employmentId == null || a.EmploymentId == employmentId);
            if (Words.Cut(search, 100) is { Length: > 0 } words)
                found = found.Where(a => a.Name.Contains(words) || a.UserName.Contains(words) || a.UserId == words);
            var rows = await found.OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Skip((Math.Max(page, 1) - 1) * PageSize).Take(PageSize).ToListAsync(ct);
            var names = await employees.NamesAsync(rows.Select(a => a.EmploymentId).OfType<Guid>().Distinct().ToList(), ct);
            return new { Total = await found.CountAsync(ct), PageSize, Items = rows.Select(a => new { a.Id, a.Kind, a.Name, a.UserId, a.UserName, At = calendar.Local(a.At), Owner = a.EmploymentId is { } e ? names.GetValueOrDefault(e) : null }) };
        });
    }

    public static void MapLetters(this RouteGroupBuilder letters)
    {
        letters.MapGet("/mine", async (HrmsDbContext db, LetterService service, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var templates = await service.TemplatesAsync(ct);
            var mine = await db.Set<Letter>().AsNoTracking().Where(l => l.EmploymentId == user.EmploymentId).OrderByDescending(l => l.Id).Take(200).ToListAsync(ct);
            return new
            {
                CanAsk = user.EmploymentId is not null, Templates = templates.Where(t => t.Value is { CanBeAsked: true, IsRetired: false }).Select(t => new { Id = t.Key, Name = t.Value.In(service.IsBangla) }).OrderBy(t => t.Name),
                Items = mine.Select(l => Row(l, templates, service.IsBangla, null, calendar)),
            };
        });
        letters.MapGet("/", async (HrmsDbContext db, LetterService service, IEmployeeDirectory employees, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, LetterState? state = null, SignatureState? signature = null, Guid? employmentId = null, string? search = null, int page = 1) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var found = db.Set<Letter>().AsNoTracking().Where(l => (state == null || l.State == state) && (signature == null || l.Signature == signature) && (employmentId == null || l.EmploymentId == employmentId));
            if (Words.Cut(search, 100) is { Length: > 0 } words)
            {
                var people = (await employees.EveryoneAsync(ct)).Where(p => p.FullName.Contains(words, StringComparison.OrdinalIgnoreCase) || p.EmployeeNo.Equals(words, StringComparison.OrdinalIgnoreCase)).Select(p => p.Id).Take(500).ToList();
                found = found.Where(l => l.Number == words || people.Contains(l.EmploymentId));
            }
            var rows = await found.OrderByDescending(l => l.Id).Skip((Math.Max(page, 1) - 1) * PageSize).Take(PageSize).ToListAsync(ct);
            var (templates, names) = (await service.TemplatesAsync(ct), await employees.NamesAsync(rows.Select(l => l.EmploymentId).Distinct().ToList(), ct));
            return new { Total = await found.CountAsync(ct), PageSize, Waiting = await db.Set<Letter>().CountAsync(l => l.State == LetterState.Asked, ct), Items = rows.Select(l => Row(l, templates, service.IsBangla, names.GetValueOrDefault(l.EmploymentId), calendar)) };
        });
        letters.MapPost("/", async (AskLetterBody body, LetterService service, CancellationToken ct) => Created(new { Id = await service.AskAsync(body, ct) }));
        letters.MapPost("/send", async (SendLettersBody body, LetterService service, CancellationToken ct) =>
        {
            var ids = await service.SendAsync(body, ct);
            return Created(new { Sent = ids.Count, Ids = ids });
        });
        letters.MapGet("/{id:guid}", async (Guid id, LetterService service, DocumentService log, TenantCatalog tenants, IEmployeeDirectory employees, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var l = await service.OpenAsync(id, ct);
            if (l.Number is null)
                throw new NotFoundException("Letter");
            await log.NoteAsync("letter", id, $"{l.Number} {l.Title}", l.EmploymentId, ct);
            return new
            {
                l.Id, l.Number, l.Title, l.Text, l.IsBangla, State = l.State.ToString(), l.Answer, l.IssuedOn, l.IssuedBy, l.Signer, l.SignerTitle, l.Code, Company = tenants.Get(user.TenantId).Name, CompanyCode = user.TenantId, l.EmploymentId, Name = (await employees.NamesAsync([l.EmploymentId], ct)).GetValueOrDefault(l.EmploymentId),
                Signature = l.Signature.ToString(), SignedAt = l.SignedAt is { } at ? (DateTime?)calendar.Local(at) : null, l.SignedBy, l.Seal, l.IsSealIntact, l.DeclinedWhy, IsMine = l.EmploymentId == user.EmploymentId, CanRevoke = user.IsInRole(Roles.HrHead) && l.State == LetterState.Issued && l.EmploymentId != user.EmploymentId,
            };
        });
        letters.MapGet("/{id:guid}/draft", async (Guid id, LetterService service, CancellationToken ct) => new { Text = await service.DraftAsync(id, ct) });
        letters.MapPost("/{id:guid}/issue", (Guid id, IssueBody body, LetterService service, CancellationToken ct) => Done(id, service.IssueAsync(id, body, ct)));
        letters.MapPost("/{id:guid}/refuse", (Guid id, WhyBody body, LetterService service, CancellationToken ct) => Done(id, service.RefuseAsync(id, body, ct)));
        letters.MapPost("/{id:guid}/revoke", (Guid id, WhyBody body, LetterService service, CancellationToken ct) => Done(id, service.RevokeAsync(id, body, ct)));
        letters.MapPost("/{id:guid}/sign", (Guid id, SignBody body, LetterService service, CancellationToken ct) => Done(id, service.SignAsync(id, body, ct)));
        letters.MapPost("/{id:guid}/decline", (Guid id, WhyBody body, LetterService service, CancellationToken ct) => Done(id, service.DeclineAsync(id, body, ct)));
        letters.MapDelete("/{id:guid}", (Guid id, LetterService service, CancellationToken ct) => Done(id, service.CancelAsync(id, ct)));

        letters.MapGet("/templates", async (LetterService service, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            return new { Items = (await service.TemplatesAsync(ct)).OrderBy(t => t.Value.IsRetired).ThenBy(t => t.Value.Name).Select(t => new { Id = t.Key, Data = t.Value, t.Value.HasSalary }), TemplateData.Places };
        });
        letters.MapPost("/templates", async (TemplateData body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => Created(new { Id = await SaveAsync(null, body, db, user, ct) }));
        letters.MapPut("/templates/{id:guid}", async (Guid id, TemplateData body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => new { Id = await SaveAsync(id, body, db, user, ct) });
    }

    private static object Row(Letter l, Dictionary<Guid, TemplateData> templates, bool bangla, string? name, BusinessCalendar calendar) => new
    {
        l.Id, l.EmploymentId, Name = name, Title = templates[l.TemplateId].In(bangla), HasSalary = l.HasSalary || templates[l.TemplateId].HasSalary, l.Purpose, l.IsBangla, AskedOn = DateOnly.FromDateTime(calendar.Local(l.AskedAt)), State = l.State.ToString(), l.Answer, l.Number, l.IssuedOn, Signature = l.Signature.ToString(),
    };

    private static async Task<Guid> SaveAsync(Guid? id, TemplateData body, HrmsDbContext db, ICurrentUser user, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        var data = body.Checked();
        var template = id is null ? new LetterTemplate(data) : await db.Set<LetterTemplate>().SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw new NotFoundException("Template");
        template.Data = data;
        if (id is null)
            db.Add(template);
        await db.SaveChangesAsync(ct);
        return template.Id;
    }

    public static void MapRetention(this RouteGroupBuilder retention)
    {
        retention.MapGet("/", (RetentionService service, CancellationToken ct) => service.StateAsync(ct));
        retention.MapPut("/{kind}", async (string kind, RuleBody body, RetentionService service, CancellationToken ct) =>
        {
            await service.SetAsync(kind, body.Months, ct);
            return new { Kind = kind };
        });
        retention.MapPost("/{kind}/delete", async (string kind, DeleteBody body, RetentionService service, CancellationToken ct) => new { Deleted = await service.DeleteAsync(kind, body.Expected, ct) });
        retention.MapGet("/holds", async (HrmsDbContext db, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrHead);
            var rows = await db.Set<LegalHold>().AsNoTracking().OrderBy(h => h.LiftedOn != null).ThenByDescending(h => h.From).ToListAsync(ct);
            var names = await employees.NamesAsync(rows.Select(h => h.EmploymentId).Distinct().ToList(), ct);
            return rows.Select(h => new { h.Id, h.EmploymentId, Name = names.GetValueOrDefault(h.EmploymentId), h.Reason, h.From, h.By, h.LiftedOn, h.LiftedBy });
        });
        retention.MapPost("/holds", async (HoldBody body, HrmsDbContext db, IEmployeeDirectory employees, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrHead);
            if (!(await employees.NamesAsync([body.EmploymentId], ct)).ContainsKey(body.EmploymentId))
                throw new NotFoundException("Employee");
            if (await db.Set<LegalHold>().AnyAsync(h => h.EmploymentId == body.EmploymentId && h.LiftedOn == null, ct))
                throw new ConflictException("The records of this person are held already.");
            var hold = new LegalHold(body.EmploymentId, Words.Text(body.Reason, 1000), calendar.Today, user.DisplayName);
            db.Add(hold);
            await db.SaveChangesAsync(ct);
            return Created(new { hold.Id });
        });
        retention.MapPost("/holds/{id:guid}/lift", async (Guid id, HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrHead);
            var hold = await db.Set<LegalHold>().SingleOrDefaultAsync(h => h.Id == id && h.LiftedOn == null, ct) ?? throw new NotFoundException("Hold");
            (hold.LiftedOn, hold.LiftedBy) = (calendar.Today, user.DisplayName);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });
    }

    /// <summary>Whoever holds the paper types its code. They learn no more than what they need to compare.</summary>
    public static void MapPublic(this RouteGroupBuilder open) => open.MapGet("/{code}", async (string code, HrmsDbContext db, TenantCatalog tenants, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
    {
        var clean = code.Replace("-", "").Trim().ToUpperInvariant();
        var l = await db.Set<Letter>().AsNoTracking().SingleOrDefaultAsync(l => l.Code == clean, ct) ?? throw new NotFoundException("Letter");
        return new { Company = tenants.Get(user.TenantId).Name, l.Number, l.Title, l.IssuedOn, State = l.State.ToString(), Name = (await employees.NamesAsync([l.EmploymentId], ct)).GetValueOrDefault(l.EmploymentId), IsSigned = l.Signature == SignatureState.Signed };
    });
}
