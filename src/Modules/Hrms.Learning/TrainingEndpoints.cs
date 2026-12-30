using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Learning;

public sealed record NewCourse(string Code, CourseData Data);
public sealed record EndBody(bool TakeBack);
public sealed record ChangeBody(DateOnly? Due, bool Cancel);
public sealed record ReasonBody(string? Reason);

internal static class TrainingEndpoints
{
    private const int PageSize = 50;

    public static void MapCourses(this RouteGroupBuilder training)
    {
        // What the forms of a trainer choose from.
        training.MapGet("/setup", async (HrmsDbContext db, CourseService courses, AssignmentService assignments, IPositionDirectory positions, ISkillCatalogue skills, IDrafting drafting, ICurrentUser user, CancellationToken ct) =>
        {
            courses.RequireTrainer();
            var bangla = user.Language == "bn";
            var choices = await positions.ChoicesAsync(ct);
            return new
            {
                Settings = await assignments.SettingsAsync(ct), CanDraft = drafting.IsAvailable, choices.Units, choices.Positions, choices.Grades, choices.Locations, Skills = await skills.SkillsAsync(ct),
                Courses = (await db.Set<Course>().AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct)).Select(c => new { c.Id, c.Code, Title = c.Title(bangla), c.Data.IsRetired }),
                Banks = await db.Set<QuestionBank>().OrderBy(b => b.Name).Select(b => new { b.Id, b.Name, b.About, Questions = db.Set<Question>().Count(q => q.BankId == b.Id) }).ToListAsync(ct),
            };
        });
        training.MapPut("/settings", async (TrainingSettingsData body, HrmsDbContext db, CourseService courses, CancellationToken ct) =>
        {
            courses.RequireTrainer();
            var settings = await db.Set<TrainingSettings>().SingleAsync(ct);
            settings.Set(body);
            await db.SaveChangesAsync(ct);
            return settings.Data;
        });
        // The directory shows a trainer only their own team, and rules name anybody.
        training.MapGet("/people-to-choose", async (CourseService courses, IEmployeeDirectory employees, CancellationToken ct, string? search = null, string? ids = null) =>
        {
            courses.RequireTrainer();
            var wanted = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(i => Guid.TryParse(i, out var id) ? id : default).ToHashSet();
            return (await employees.EveryoneAsync(ct)).Where(p => wanted.Count > 0 ? wanted.Contains(p.Id)
                    : string.IsNullOrWhiteSpace(search) || p.FullName.Contains(search, StringComparison.OrdinalIgnoreCase) || p.EmployeeNo.Contains(search, StringComparison.OrdinalIgnoreCase))
                .Take(wanted.Count > 0 ? 5000 : 10).Select(p => new { p.Id, p.EmployeeNo, p.FullName, p.Position, p.Department });
        });

        training.MapGet("/courses", async (HrmsDbContext db, CourseService courses, ICurrentUser user, CancellationToken ct) =>
        {
            courses.RequireTrainer();
            var bangla = user.Language == "bn";
            var versions = (await db.Set<CourseVersion>().Select(v => new { v.CourseId, v.Number, v.State, v.EffectiveFrom, v.IsInForce }).ToListAsync(ct)).ToLookup(v => v.CourseId);
            var counts = (await db.Set<Enrolment>().GroupBy(e => new { e.CourseId, e.State }).Select(g => new { g.Key.CourseId, g.Key.State, Count = g.Count() }).ToListAsync(ct)).ToDictionary(x => (x.CourseId, x.State), x => x.Count);
            return (await db.Set<Course>().AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct)).Select(c => new
            {
                c.Id, c.Code, Title = c.Title(bangla), Category = c.Category(bangla), c.Data.IsMandatory, c.Data.IsOpen, c.Data.Minutes, c.Data.IsRetired,
                Version = versions[c.Id].Where(v => v.IsInForce).Select(v => (int?)v.Number).Max(), HasDraft = versions[c.Id].Any(v => v.State != VersionState.Published),
                Open = counts.GetValueOrDefault((c.Id, EnrolmentState.Open)), Done = counts.GetValueOrDefault((c.Id, EnrolmentState.Done)),
            });
        });
        training.MapPost("/courses", (NewCourse body, CourseService courses, CancellationToken ct) => LearningModule.Added(courses.SaveAsync(null, body.Code, body.Data, ct)));
        training.MapPut("/courses/{id:guid}", async (Guid id, CourseData body, CourseService courses, CancellationToken ct) => new { Id = await courses.SaveAsync(id, null, body, ct) });
        training.MapGet("/courses/{id:guid}", async (Guid id, HrmsDbContext db, CourseService courses, IEmployeeDirectory employees, IWorkflowService workflow, ICurrentUser user, CancellationToken ct) =>
        {
            courses.RequireTrainer();
            var course = await courses.GetAsync(id, ct);
            var versions = await db.Set<CourseVersion>().AsNoTracking().Where(v => v.CourseId == id).OrderByDescending(v => v.Number).ToListAsync(ct);
            var statuses = await workflow.StatusesAsync(versions.Select(v => v.RequestId).OfType<Guid>().ToList(), ct);
            return new
            {
                course.Id, course.Code, course.Data, Title = course.Title(user.Language == "bn"), Owner = course.Data.OwnerId is { } o ? (await employees.NamesAsync([o], ct)).GetValueOrDefault(o) : null,
                Versions = versions.Select(v => new
                {
                    v.Id, v.Number, State = v.State.ToString(), v.EffectiveFrom, v.MustRepeat, v.Note, v.PublishedAt, v.IsInForce, v.RequestId, RequestStatus = v.RequestId is { } r ? statuses.GetValueOrDefault(r).ToString() : null,
                    Items = v.Items.Count(),
                }),
                Exams = (await db.Set<Exam>().AsNoTracking().Where(x => x.CourseId == id).OrderBy(x => x.Code).ToListAsync(ct)).Select(x => new { x.Id, x.Code, Title = x.TitleIn(user.Language == "bn"), x.IsRequired, x.IsRetired }),
            };
        });
        training.MapPost("/courses/{id:guid}/versions", (Guid id, CourseService courses, CancellationToken ct) => LearningModule.Added(courses.NewVersionAsync(id, ct)));

        training.MapGet("/versions/{id:guid}", async (Guid id, HrmsDbContext db, CourseService courses, IWorkflowService workflow, ICurrentUser user, CancellationToken ct) =>
        {
            var v = await courses.VersionAsync(id, ct);
            if (!user.IsTrainer() && !(v.RequestId is { } asked && await workflow.CanOpenAsync(asked, ct)))
                throw new NotFoundException("Version");
            var course = await courses.GetAsync(v.CourseId, ct);
            var status = v.RequestId is { } r ? (await workflow.StatusesAsync([r], ct)).GetValueOrDefault(r) : (RequestStatus?)null;
            return new
            {
                v.Id, v.CourseId, Course = course.Title(user.Language == "bn"), v.Number, v.Sections, v.EffectiveFrom, v.MustRepeat, v.Note, State = v.State.ToString(), v.RequestId, RequestStatus = status?.ToString(), v.PublishedAt,
                CanEdit = user.IsTrainer() && (v.State == VersionState.Draft || (v.State == VersionState.Submitted && status != RequestStatus.Pending)), Files = await FilesAsync(v, db, ct),
            };
        });
        training.MapPut("/versions/{id:guid}", (Guid id, VersionBody body, CourseService courses, CancellationToken ct) => LearningModule.Done(id, courses.SaveVersionAsync(id, body, ct)));
        training.MapDelete("/versions/{id:guid}", (Guid id, CourseService courses, CancellationToken ct) => LearningModule.Done(id, courses.DeleteVersionAsync(id, ct)));
        training.MapPost("/versions/{id:guid}/submit", (Guid id, VersionBody body, CourseService courses, CancellationToken ct) => LearningModule.Sent(courses.SubmitVersionAsync(id, body, ct)));
        training.MapPost("/versions/{id:guid}/summary", (Guid id, CourseService courses, CancellationToken ct) => courses.SummaryAsync(id, ct));

        training.MapPost("/files", async (IFormFile file, CourseService courses, FileStore files, CancellationToken ct) =>
        {
            courses.RequireTrainer();
            var stored = await files.SaveAsync(file, null, ct);
            return Results.Json(new { stored.Id, stored.Name, stored.ContentType, stored.Length }, statusCode: StatusCodes.Status201Created);
        }).DisableAntiforgery() // signed in by a header, which no other site can send
            .WithMetadata(new RequestSizeLimitAttribute(FileStore.MaxContent + 1024 * 1024)).WithFormOptions(multipartBodyLengthLimit: FileStore.MaxContent + 1024 * 1024);
        training.MapPost("/packages", async (IFormFile file, CourseService courses, PackageService packages, CancellationToken ct) =>
        {
            courses.RequireTrainer();
            var stored = await packages.AddAsync(file, ct);
            return Results.Json(new { stored.Id, stored.Name, stored.ContentType, stored.Length }, statusCode: StatusCodes.Status201Created);
        }).DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(FileStore.MaxContent + 1024 * 1024)).WithFormOptions(multipartBodyLengthLimit: FileStore.MaxContent + 1024 * 1024);
        training.MapGet("/packages/{fileId:guid}", async (Guid fileId, CourseService courses, PackageService packages, CancellationToken ct) =>
            await packages.PlayAsync((await courses.FileForAsync(fileId, ct)).Id, null, null, ct));
        training.MapGet("/files/{id:guid}", async (Guid id, CourseService courses, FileStore files, HttpContext http, CancellationToken ct) => Send(await courses.FileForAsync(id, ct), files, http, true));
        training.MapGet("/files/{id:guid}/preview", async (Guid id, CourseService courses, FileStore files, CancellationToken ct) =>
        {
            var preview = await files.PreviewAsync(await courses.FileForAsync(id, ct), ct);
            return new { CanShow = preview is not null, Pages = preview?.Pages ?? [], Sheets = preview?.Sheets ?? [] };
        });
        training.MapPost("/files/{id:guid}/ticket", async (Guid id, CourseService courses, FileStore files, ICurrentUser user, CancellationToken ct) =>
            FileStore.IsMedia((await courses.FileForAsync(id, ct)).ContentType) ? new { Url = $"/api/v1/public-training/{user.TenantId}/media/{files.Ticket(id)}" } : throw new NotFoundException("File"));

        training.MapGet("/paths", async (HrmsDbContext db, CourseService courses, CancellationToken ct) =>
        {
            courses.RequireTrainer();
            return (await db.Set<LearningPath>().AsNoTracking().OrderBy(p => p.Id).ToListAsync(ct)).Select(p => new { p.Id, p.Data });
        });
        training.MapPost("/paths", (PathData body, CourseService courses, CancellationToken ct) => LearningModule.Added(courses.SavePathAsync(null, body, ct)));
        training.MapPut("/paths/{id:guid}", async (Guid id, PathData body, CourseService courses, CancellationToken ct) => new { Id = await courses.SavePathAsync(id, body, ct) });

        training.MapGet("/assignments", async (HrmsDbContext db, CourseService courses, IPositionDirectory positions, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            courses.RequireTrainer();
            var bangla = user.Language == "bn";
            var rules = await db.Set<CourseAssignment>().AsNoTracking().OrderByDescending(a => a.Id).Take(500).ToListAsync(ct);
            var titles = (await db.Set<Course>().AsNoTracking().ToListAsync(ct)).ToDictionary(c => c.Id, c => c.Title(bangla));
            var paths = (await db.Set<LearningPath>().AsNoTracking().ToListAsync(ct)).ToDictionary(p => p.Id, p => bangla ? p.Data.TitleBn ?? p.Data.Title : p.Data.Title);
            var counts = (await db.Set<Enrolment>().Where(e => e.AssignmentId != null).GroupBy(e => new { e.AssignmentId, e.State }).Select(g => new { g.Key.AssignmentId, g.Key.State, Count = g.Count() }).ToListAsync(ct))
                .ToDictionary(x => (x.AssignmentId!.Value, x.State), x => x.Count);
            var choices = await positions.ChoicesAsync(ct);
            var known = choices.Units.Select(u => (u.Id, u.Name)).Concat(choices.Positions.Concat(choices.Grades).Concat(choices.Locations).Select(c => (c.Id, c.Name))).DistinctBy(x => x.Id).ToDictionary(x => x.Id, x => x.Name);
            // A long list of people would hide the rest.
            var people = await employees.NamesAsync(rules.SelectMany(r => r.Audience.EmploymentIds.Take(3)).Distinct().ToList(), ct);
            return rules.Select(r => new
            {
                r.Id, r.CourseId, r.PathId, Title = r.CourseId is { } c ? titles[c] : paths[r.PathId!.Value], IsPath = r.PathId is not null, r.DueOn, r.DueDays, r.From, r.ByName, r.IsEnded, r.Audience.Everyone, r.Audience.HiredFrom, r.Audience.HiredTo,
                Who = r.Audience.UnitIds.Concat(r.Audience.PositionIds).Concat(r.Audience.GradeIds).Concat(r.Audience.LocationIds).Select(i => known.GetValueOrDefault(i)).OfType<string>()
                    .Concat(r.Audience.EmploymentIds.Take(3).Select(i => people.GetValueOrDefault(i)).OfType<string>()), MorePeople = Math.Max(0, r.Audience.EmploymentIds.Count - 3),
                Open = counts.GetValueOrDefault((r.Id, EnrolmentState.Open)), Done = counts.GetValueOrDefault((r.Id, EnrolmentState.Done)),
            });
        });
        training.MapPost("/assignments", async (AssignmentBody body, AssignmentService assignments, CancellationToken ct) =>
        {
            var (id, people) = await assignments.AssignAsync(body, ct);
            return Results.Json(new { Id = id, People = people }, statusCode: StatusCodes.Status201Created);
        });
        training.MapPost("/assignments/count", async (Audience body, CourseService courses, AssignmentService assignments, CancellationToken ct) =>
        {
            courses.RequireTrainer();
            var people = await assignments.PeopleAsync(body.Checked(), ct);
            return new { People = people.Count, Names = people.Take(5).Select(p => p.FullName) };
        });
        training.MapPost("/assignments/{id:guid}/end", (Guid id, EndBody body, AssignmentService assignments, CancellationToken ct) => LearningModule.Done(id, assignments.EndAsync(id, body.TakeBack, ct)));
    }

    public static void MapLearn(this RouteGroupBuilder training)
    {
        training.MapGet("/mine", async (HrmsDbContext db, LearnService learning, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var (me, bangla, today) = (user.EmploymentId ?? default, user.Language == "bn", calendar.Today);
            var enrolments = await db.Set<Enrolment>().AsNoTracking().Where(e => e.EmploymentId == me && e.State != EnrolmentState.Cancelled).OrderBy(e => e.Id).ToListAsync(ct);
            var (courses, items, progress) = await PartsAsync(enrolments, db, ct);
            var certificates = await db.Set<Certificate>().AsNoTracking().Where(c => c.EmploymentId == me).ToDictionaryAsync(c => c.EnrolmentId, ct);
            var rows = new List<object>();
            foreach (var e in enrolments.OrderBy(e => e.State).ThenBy(e => e.Due ?? DateOnly.MaxValue).ThenByDescending(e => e.Id))
            {
                var course = courses[e.CourseId];
                var missing = e is { State: EnrolmentState.Open, StartedAt: null } ? await learning.MissingAsync(course, e.AssignmentId, me, ct) : [];
                var certificate = certificates.GetValueOrDefault(e.Id);
                rows.Add(new
                {
                    e.Id, e.CourseId, Title = course.Title(bangla), Category = course.Category(bangla), course.Data.IsMandatory, course.Data.Minutes, Cause = e.Cause.ToString(), State = e.State.ToString(), e.Due, IsLate = e.State == EnrolmentState.Open && e.Due < today,
                    IsStarted = e.StartedAt is not null, IsLearnt = e.LearntAt is not null, Percent = PercentOf(items[e.VersionId], progress[e.Id]), e.DoneOn, e.ValidUntil, e.Stars, After = missing.Select(m => m.Title(bangla)),
                    CertificateId = certificate?.Id, Certificate = certificate?.State.ToString(),
                });
            }
            return rows;
        });

        training.MapGet("/catalogue", async (HrmsDbContext db, IEmployeeDirectory employees, ISkillCatalogue skills, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var (me, bangla, today) = (user.EmploymentId ?? default, user.Language == "bn", calendar.Today);
            var published = await db.Set<CourseVersion>().Where(v => v.State == VersionState.Published && v.EffectiveFrom <= today).Select(v => v.CourseId).Distinct().ToListAsync(ct);
            var mine = (await db.Set<Enrolment>().AsNoTracking().Where(e => e.EmploymentId == me && e.State != EnrolmentState.Cancelled).OrderBy(e => e.Id).ToListAsync(ct)).ToLookup(e => e.CourseId);
            var gaps = user.EmploymentId is null ? new Dictionary<Guid, int>() : await skills.MissingAsync(await employees.GetVisibleAsync(me, today, ct), ct);
            var names = (await skills.SkillsAsync(ct)).ToDictionary(s => s.Id, s => s.Name);
            return (await db.Set<Course>().AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct)).Where(c => c.Data is { IsOpen: true, IsRetired: false } && published.Contains(c.Id)).Select(c => new
            {
                c.Id, Title = c.Title(bangla), Category = c.Category(bangla), About = bangla ? c.Data.AboutBn ?? c.Data.About : c.Data.About, c.Data.Minutes, c.Data.GivesCertificate,
                Skills = c.Data.Skills.Select(s => names.GetValueOrDefault(s)).OfType<string>(), Helps = c.Data.Skills.Where(gaps.ContainsKey).Select(s => names.GetValueOrDefault(s)).OfType<string>(),
                State = mine[c.Id].LastOrDefault()?.State.ToString(), EnrolmentId = mine[c.Id].LastOrDefault()?.Id,
            }).OrderByDescending(c => c.Helps.Any());
        });
        training.MapPost("/catalogue/{courseId:guid}/start", async (Guid courseId, LearnService learning, CancellationToken ct) => new { Id = await learning.ChooseAsync(courseId, ct) });

        training.MapGet("/learn/{id:guid}", async (Guid id, HrmsDbContext db, LearnService learning, CourseService courses, ICurrentUser user, CancellationToken ct) =>
        {
            var e = await learning.MineAsync(id, ct);
            var bangla = user.Language == "bn";
            var (course, version) = (await courses.GetAsync(e.CourseId, ct), await courses.VersionAsync(e.VersionId, ct));
            var progress = await db.Set<ItemProgress>().AsNoTracking().Where(p => p.EnrolmentId == id).ToDictionaryAsync(p => p.ItemId, ct);
            var missing = e is { State: EnrolmentState.Open, StartedAt: null } ? await learning.MissingAsync(course, e.AssignmentId, e.EmploymentId, ct) : [];
            var isLocked = missing.Count > 0;
            var required = await learning.RequiredExamsAsync(e.CourseId, ct);
            return new
            {
                e.Id, Title = course.Title(bangla), About = bangla ? course.Data.AboutBn ?? course.Data.About : course.Data.About, course.Data.Minutes, e.Due, State = e.State.ToString(), IsLearnt = e.LearntAt is not null, e.DoneOn, e.ValidUntil, e.Stars, e.Opinion,
                version.Number, version.Note, After = missing.Select(m => m.Title(bangla)), NeedsExam = required.Count > 0,
                CertificateId = await db.Set<Certificate>().Where(c => c.EnrolmentId == id && c.State == CertificateState.Valid).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct),
                // What is inside is shown when it can be opened.
                Sections = version.Sections.Select(s => new
                {
                    s.Id, s.Title, Items = s.Items.Select(i => new
                    {
                        i.Id, i.Title, i.Kind, FileId = isLocked ? null : i.FileId, Url = isLocked ? null : i.Url, Text = isLocked ? null : i.Text, i.Seconds, i.IsRequired, Options = isLocked ? null : i.Options, AnswersWanted = i.Right?.Count,
                        Right = progress.GetValueOrDefault(i.Id)?.DoneAt is null ? null : i.Right, Why = progress.GetValueOrDefault(i.Id)?.DoneAt is null ? null : i.Why,
                        Spent = progress.GetValueOrDefault(i.Id)?.Seconds ?? 0, Place = progress.GetValueOrDefault(i.Id)?.Place ?? 0, IsDone = progress.GetValueOrDefault(i.Id)?.DoneAt is not null,
                    }),
                }),
                Files = await FilesAsync(version, db, ct), LastItem = progress.Values.MaxBy(p => p.LastAt)?.ItemId,
            };
        });
        training.MapPost("/learn/{id:guid}/items/{itemId:guid}", async (Guid id, Guid itemId, ReportBody body, LearnService learning, CancellationToken ct) =>
        {
            var p = await learning.ReportAsync(id, itemId, body, ct);
            return new { Spent = p.Seconds, p.Place, p.Furthest, IsDone = p.DoneAt is not null };
        });
        training.MapGet("/learn/{id:guid}/items/{itemId:guid}/package", (Guid id, Guid itemId, LearnService learning, CancellationToken ct) => learning.PlayAsync(id, itemId, ct));
        training.MapPost("/learn/{id:guid}/items/{itemId:guid}/package", (Guid id, Guid itemId, PackageReport body, LearnService learning, CancellationToken ct) => LearningModule.Done(itemId, learning.KeepAsync(id, itemId, body, ct)));
        training.MapPost("/learn/{id:guid}/opinion", (Guid id, OpinionBody body, LearnService learning, CancellationToken ct) => LearningModule.Done(id, learning.SayAsync(id, body, ct)));
        training.MapPost("/enrolments/{id:guid}/effect", (Guid id, OpinionBody body, LearnService learning, CancellationToken ct) => LearningModule.Done(id, learning.JudgeAsync(id, body, ct)));
        training.MapPut("/enrolments/{id:guid}", (Guid id, ChangeBody body, LearnService learning, CancellationToken ct) => LearningModule.Done(id, learning.ChangeAsync(id, body.Due, body.Cancel, ct)));

        training.MapGet("/certificates", async (HrmsDbContext db, CourseService courses, IEmployeeDirectory employees, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct, string? search = null, CertificateState? state = null, int page = 1) =>
        {
            courses.RequireTrainer();
            var query = db.Set<Certificate>().AsNoTracking().Where(c => state == null || c.State == state);
            if (!string.IsNullOrWhiteSpace(search))
                query = query.Where(c => c.Holder.Contains(search) || c.Title.Contains(search) || c.Number == search);
            var rows = await query.OrderByDescending(c => c.Id).Skip((Math.Max(page, 1) - 1) * PageSize).Take(PageSize).ToListAsync(ct);
            var (today, bangla) = (calendar.Today, user.Language == "bn");
            return new
            {
                Total = await query.CountAsync(ct), PageSize, Waiting = await db.Set<Certificate>().CountAsync(c => c.State == CertificateState.Waiting, ct),
                Items = rows.Select(c => new { c.Id, c.Number, c.Holder, Title = bangla ? c.TitleBn ?? c.Title : c.Title, c.Percent, c.IssuedOn, c.ValidUntil, State = StateOf(c, today), c.Reason, IsMine = c.EmploymentId == user.EmploymentId }),
            };
        });
        training.MapGet("/certificates/{id:guid}", async (Guid id, HrmsDbContext db, LearnService learning, AssignmentService assignments, IEmployeeDirectory employees, TenantCatalog tenants, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct) =>
        {
            var c = await db.Set<Certificate>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
            var isManager = c is not null && user.EmploymentId is { } me && (await employees.TeamAsync(me, ct)).Contains(c.EmploymentId);
            if (c is null || !(c.EmploymentId == user.EmploymentId || user.IsTrainer() || isManager) || (c.State == CertificateState.Waiting && !user.IsTrainer()))
                throw new NotFoundException("Certificate");
            var s = await assignments.SettingsAsync(ct);
            return new
            {
                c.Id, c.Number, c.Holder, c.Title, c.TitleBn, c.Percent, Grade = await learning.GradeAsync(c.Percent, ct), c.IssuedOn, c.ValidUntil, State = StateOf(c, calendar.Today), c.Reason, Company = tenants.Get(user.TenantId).Name,
                CompanyCode = user.TenantId, s.Heading, s.HeadingBn, s.Signer, s.SignerTitle, s.SecondSigner, s.SecondSignerTitle, s.PublicAddress,
            };
        });
        training.MapPost("/certificates/{id:guid}/release", (Guid id, LearnService learning, CancellationToken ct) => LearningModule.Done(id, learning.ReleaseAsync(id, ct)));
        training.MapPost("/certificates/{id:guid}/revoke", (Guid id, ReasonBody body, LearnService learning, CancellationToken ct) => LearningModule.Done(id, learning.RevokeAsync(id, body.Reason, ct)));
    }

    /// <summary>For people outside with the code of a certificate, and for a player that has a proof for one file.</summary>
    public static void MapPublic(this RouteGroupBuilder open)
    {
        open.MapGet("/certificates/{number}", async (string number, HrmsDbContext db, TenantCatalog tenants, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var wanted = number.Trim().ToUpperInvariant();
            var c = await db.Set<Certificate>().AsNoTracking().SingleOrDefaultAsync(x => x.Number == wanted && x.State != CertificateState.Waiting, ct) ?? throw new NotFoundException("Certificate");
            db.Add(new CertificateCheck(c.Id, calendar.Now));
            await db.SaveChangesAsync(ct);
            return new { c.Number, Company = tenants.Get(user.TenantId).Name, Holder = c.Initials, Title = user.Language == "bn" ? c.TitleBn ?? c.Title : c.Title, c.IssuedOn, c.ValidUntil, State = StateOf(c, calendar.Today) };
        });
        open.MapGet("/package/{ticket}/{**path}", (string ticket, string path, PackageService packages, HttpContext http, CancellationToken ct) => packages.SendAsync(ticket, path, http, ct));
        open.MapGet("/media/{ticket}", async (string ticket, FileStore files, HttpContext http, CancellationToken ct) =>
            await files.FromTicketAsync(ticket, ct) is var file && FileStore.IsMedia(file.ContentType) ? Send(file, files, http, false) : throw new NotFoundException("File"));
    }

    internal static string StateOf(Certificate c, DateOnly today) => c.State == CertificateState.Valid && c.ValidUntil < today ? "Expired" : c.State.ToString();

    internal static async Task<IEnumerable<object>> FilesAsync(CourseVersion version, HrmsDbContext db, CancellationToken ct)
    {
        var ids = version.Items.Select(i => i.FileId).OfType<Guid>().ToList();
        return await db.Set<StoredFile>().Where(f => ids.Contains(f.Id)).Select(f => new { f.Id, f.Name, f.ContentType, f.Length }).ToListAsync(ct);
    }

    internal static IResult Send(StoredFile file, FileStore files, HttpContext http, bool named)
    {
        if (file.ContentType == PackageService.Zip)
            throw new NotFoundException("File");
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.Stream(files.Open(file), file.ContentType, named ? file.Name : null, enableRangeProcessing: true);
    }

    /// <summary>The trainings, the items that have to be done and what is done, for a list of enrolments.</summary>
    internal static async Task<(Dictionary<Guid, Course>, Dictionary<Guid, List<Guid>>, ILookup<Guid, Guid>)> PartsAsync(List<Enrolment> enrolments, HrmsDbContext db, CancellationToken ct)
    {
        var (courseIds, versionIds) = (enrolments.Select(e => e.CourseId).Distinct().ToList(), enrolments.Select(e => e.VersionId).Distinct().ToList());
        var open = enrolments.Where(e => e is { State: EnrolmentState.Open, StartedAt: not null }).Select(e => e.Id).ToList();
        return (await db.Set<Course>().AsNoTracking().Where(c => courseIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct),
            (await db.Set<CourseVersion>().AsNoTracking().Where(v => versionIds.Contains(v.Id)).ToListAsync(ct)).ToDictionary(v => v.Id, v => v.Items.Where(i => i.IsRequired).Select(i => i.Id).ToList()),
            (await db.Set<ItemProgress>().Where(p => open.Contains(p.EnrolmentId) && p.DoneAt != null).Select(p => new { p.EnrolmentId, p.ItemId }).ToListAsync(ct)).ToLookup(p => p.EnrolmentId, p => p.ItemId));
    }

    internal static int PercentOf(List<Guid> required, IEnumerable<Guid> done) => required.Count == 0 ? 0 : 100 * done.Intersect(required).Count() / required.Count;
}
