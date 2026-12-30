using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Learning;

public sealed record BankBody(string? Name, string? About);
public sealed record NewExam(string Code, ExamData Data);

internal static class ExamEndpoints
{
    private const int PageSize = 50;

    public static void MapExamSetup(this RouteGroupBuilder exams)
    {
        exams.MapPost("/banks", async (BankBody body, HrmsDbContext db, CourseService courses, CancellationToken ct) =>
        {
            courses.RequireTrainer();
            var bank = new QuestionBank { Name = Words.Text(body.Name), About = Words.Optional(body.About) };
            db.Add(bank);
            await db.SaveChangesAsync(ct);
            return Results.Json(new { bank.Id }, statusCode: StatusCodes.Status201Created);
        });
        exams.MapPut("/banks/{id:guid}", async (Guid id, BankBody body, HrmsDbContext db, CourseService courses, CancellationToken ct) =>
        {
            courses.RequireTrainer();
            var bank = await db.Set<QuestionBank>().SingleOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("Question bank");
            (bank.Name, bank.About) = (Words.Text(body.Name), Words.Optional(body.About));
            await db.SaveChangesAsync(ct);
            return new { bank.Id };
        });
        exams.MapGet("/questions", async (HrmsDbContext db, CourseService courses, CancellationToken ct, Guid? bankId = null, bool all = false) =>
        {
            courses.RequireTrainer();
            return (await db.Set<Question>().AsNoTracking().Where(q => bankId == null || q.BankId == bankId).OrderBy(q => q.Id).Take(5000).ToListAsync(ct)).Where(q => all || !q.Data.IsRetired).Select(q => new { q.Id, q.BankId, q.Data });
        });
        exams.MapPost("/questions", (QuestionBody body, ExamService service, CancellationToken ct) => LearningModule.Added(service.SaveQuestionAsync(null, body, ct)));
        exams.MapPut("/questions/{id:guid}", async (Guid id, QuestionBody body, ExamService service, CancellationToken ct) => new { Id = await service.SaveQuestionAsync(id, body, ct) });
        exams.MapPost("/questions/draft", (DraftBody body, ExamService service, CancellationToken ct) => service.DraftQuestionsAsync(body, ct));

        exams.MapGet("/", async (HrmsDbContext db, CourseService courses, ICurrentUser user, CancellationToken ct) =>
        {
            courses.RequireTrainer();
            var bangla = user.Language == "bn";
            var titles = (await db.Set<Course>().AsNoTracking().ToListAsync(ct)).ToDictionary(c => c.Id, c => c.Title(bangla));
            var versions = (await db.Set<ExamVersion>().Select(v => new { v.ExamId, v.Number, v.State }).ToListAsync(ct)).ToLookup(v => v.ExamId);
            var attempts = (await db.Set<Attempt>().GroupBy(a => new { a.ExamId, a.State, a.IsPassed }).Select(g => new { g.Key.ExamId, g.Key.State, g.Key.IsPassed, Count = g.Count() }).ToListAsync(ct)).ToLookup(a => a.ExamId);
            return (await db.Set<Exam>().AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct)).Select(x => new
            {
                x.Id, x.Code, Title = x.TitleIn(bangla), Course = x.CourseId is { } c ? titles[c] : null, x.IsRequired, x.IsRetired, Version = versions[x.Id].Where(v => v.State == VersionState.Published).Select(v => (int?)v.Number).Max(),
                HasDraft = versions[x.Id].Any(v => v.State != VersionState.Published), Attempts = attempts[x.Id].Sum(a => a.Count), Passed = attempts[x.Id].Where(a => a.IsPassed == true).Sum(a => a.Count), ToMark = attempts[x.Id].Where(a => a.State == AttemptState.Waiting).Sum(a => a.Count),
            });
        });
        exams.MapPost("/", (NewExam body, ExamService service, CancellationToken ct) => LearningModule.Added(service.SaveAsync(null, body.Code, body.Data, ct)));
        exams.MapPut("/{id:guid}", async (Guid id, ExamData body, ExamService service, CancellationToken ct) => new { Id = await service.SaveAsync(id, null, body, ct) });
        exams.MapGet("/{id:guid}", async (Guid id, HrmsDbContext db, ExamService service, CourseService courses, IWorkflowService workflow, ICurrentUser user, CancellationToken ct) =>
        {
            courses.RequireTrainer();
            var x = await service.GetAsync(id, ct);
            var versions = await db.Set<ExamVersion>().Where(v => v.ExamId == id).OrderByDescending(v => v.Number).Select(v => new { v.Id, v.Number, v.State, v.Rules, v.Sections, v.PublishedAt, v.RequestId }).ToListAsync(ct);
            var statuses = await workflow.StatusesAsync(versions.Select(v => v.RequestId).OfType<Guid>().ToList(), ct);
            return new
            {
                x.Id, x.Code, Data = new ExamData(x.Title, x.TitleBn, x.CourseId, x.IsRequired, x.IsRetired), Title = x.TitleIn(user.Language == "bn"), Course = x.CourseId is { } c ? (await courses.GetAsync(c, ct)).Title(user.Language == "bn") : null,
                Versions = versions.Select(v => new
                {
                    v.Id, v.Number, State = v.State.ToString(), v.Rules, Questions = v.Sections.Sum(s => s.Take ?? s.QuestionIds.Count), v.PublishedAt, v.RequestId, RequestStatus = v.RequestId is { } r ? statuses.GetValueOrDefault(r).ToString() : null,
                }),
                Schedules = (await db.Set<ExamSchedule>().AsNoTracking().Where(s => s.ExamId == id).OrderByDescending(s => s.From).ToListAsync(ct)).Select(s => new { s.Id, s.From, s.To, s.Audience, s.ByName, s.IsCancelled }),
            };
        });
        exams.MapPost("/{id:guid}/versions", (Guid id, ExamService service, CancellationToken ct) => LearningModule.Added(service.NewVersionAsync(id, ct)));
        exams.MapGet("/versions/{id:guid}", async (Guid id, ExamService service, IWorkflowService workflow, ICurrentUser user, CancellationToken ct) =>
        {
            var v = await service.VersionAsync(id, ct);
            if (!user.IsTrainer() && !(v.RequestId is { } asked && await workflow.CanOpenAsync(asked, ct)))
                throw new NotFoundException("Version");
            var status = v.RequestId is { } r ? (await workflow.StatusesAsync([r], ct)).GetValueOrDefault(r) : (RequestStatus?)null;
            var canEdit = user.IsTrainer() && (v.State == VersionState.Draft || (v.State == VersionState.Submitted && status != RequestStatus.Pending));
            // What is still being written shows the bank as it is, everything else what was frozen.
            var questions = canEdit ? (await service.QuestionsAsync(v.Sections.SelectMany(s => s.QuestionIds).ToList(), ct)).Select(q => new PaperQuestion(q.Key, q.Value)) : v.Questions;
            return new { v.Id, v.ExamId, Title = (await service.GetAsync(v.ExamId, ct)).TitleIn(user.Language == "bn"), v.Number, State = v.State.ToString(), v.RequestId, RequestStatus = status?.ToString(), v.Rules, v.Sections, CanEdit = canEdit, Questions = questions };
        });
        exams.MapPut("/versions/{id:guid}", (Guid id, ExamVersionBody body, ExamService service, CancellationToken ct) => LearningModule.Done(id, service.SaveVersionAsync(id, body, ct)));
        exams.MapDelete("/versions/{id:guid}", (Guid id, ExamService service, CancellationToken ct) => LearningModule.Done(id, service.DeleteVersionAsync(id, ct)));
        exams.MapPost("/versions/{id:guid}/submit", (Guid id, ExamVersionBody body, ExamService service, CancellationToken ct) => LearningModule.Sent(service.SubmitVersionAsync(id, body, ct)));
        exams.MapPost("/schedules", (ScheduleBody body, ExamService service, CancellationToken ct) => LearningModule.Added(service.ScheduleAsync(null, body, ct)));
        exams.MapPut("/schedules/{id:guid}", async (Guid id, ScheduleBody body, ExamService service, CancellationToken ct) => new { Id = await service.ScheduleAsync(id, body, ct) });
        exams.MapDelete("/schedules/{id:guid}", (Guid id, ExamService service, CancellationToken ct) => LearningModule.Done(id, service.CancelScheduleAsync(id, ct)));

        exams.MapGet("/{id:guid}/results", async (Guid id, HrmsDbContext db, CourseService courses, IEmployeeDirectory employees, CancellationToken ct, int page = 1) =>
        {
            courses.RequireTrainer();
            var query = db.Set<Attempt>().AsNoTracking().Where(a => a.ExamId == id);
            var rows = await query.OrderByDescending(a => a.Id).Skip((Math.Max(page, 1) - 1) * PageSize).Take(PageSize).ToListAsync(ct);
            var names = await employees.NamesAsync(rows.Select(a => a.EmploymentId).Distinct().ToList(), ct);
            return new { Total = await query.CountAsync(ct), PageSize, Items = rows.Select(a => Line(a, names.GetValueOrDefault(a.EmploymentId))), Questions = await HardestAsync(id, db, ct) };
        });
        exams.MapGet("/{id:guid}/results.xlsx", async (Guid id, HrmsDbContext db, CourseService courses, IEmployeeDirectory employees, BusinessCalendar calendar, CancellationToken ct) =>
        {
            courses.RequireTrainer();
            var rows = await db.Set<Attempt>().AsNoTracking().Where(a => a.ExamId == id && a.State != AttemptState.Running).OrderBy(a => a.Id).ToListAsync(ct);
            var (people, names) = ((await employees.EveryoneAsync(ct)).ToDictionary(p => p.Id), await employees.NamesAsync(rows.Select(a => a.EmploymentId).Distinct().ToList(), ct));
            return Excel.File("exam-results", ["Employee no", "Name", "Department", "Attempt", "Handed in", "Points", "Percent", "Passed", "Marked by"], rows.Select(a => new object?[]
            {
                people.GetValueOrDefault(a.EmploymentId)?.EmployeeNo, names.GetValueOrDefault(a.EmploymentId), people.GetValueOrDefault(a.EmploymentId)?.Department, a.Number, a.HandedInAt is { } at ? calendar.Local(at) : null, a.Score, a.Percent,
                a.IsPassed switch { true => "Yes", false => "No", _ => null }, a.MarkedByName,
            }));
        });
        exams.MapGet("/marking", async (HrmsDbContext db, CourseService courses, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            courses.RequireTrainer();
            var rows = await db.Set<Attempt>().AsNoTracking().Where(a => a.State == AttemptState.Waiting).OrderBy(a => a.HandedInAt).Take(500).ToListAsync(ct);
            var (titles, names) = ((await db.Set<Exam>().AsNoTracking().ToListAsync(ct)).ToDictionary(x => x.Id, x => x.TitleIn(user.Language == "bn")), await employees.NamesAsync(rows.Select(a => a.EmploymentId).Distinct().ToList(), ct));
            return rows.Select(a => new { a.Id, Exam = titles[a.ExamId], Employee = names.GetValueOrDefault(a.EmploymentId), a.HandedInAt, Open = a.Marks.Count(m => m.Points is null), IsMine = a.EmploymentId == user.EmploymentId });
        });
        exams.MapPut("/marking/{id:guid}", (Guid id, MarkBody body, ExamService service, CancellationToken ct) => LearningModule.Done(id, service.MarkAsync(id, body.Marks, ct)));
        exams.MapPost("/marking/{id:guid}/help/{questionId:guid}", (Guid id, Guid questionId, ExamService service, CancellationToken ct) => service.HelpMarkAsync(id, questionId, ct));
        exams.MapPost("/attempts/{id:guid}/again", (Guid id, ExamService service, CancellationToken ct) => LearningModule.Done(id, service.AllowAgainAsync(id, ct)));
    }

    public static void MapAttempts(this RouteGroupBuilder exams)
    {
        exams.MapGet("/mine", async (ExamService service, ICurrentUser user, CancellationToken ct) =>
        {
            if (user.EmploymentId is not { } me)
                return [];
            await service.CloseLateAsync(me, ct);
            return (IEnumerable<object>)(await service.ForAsync(me, ct)).Select(x => new
            {
                x.Schedule.Id, Title = x.Exam.TitleIn(user.Language == "bn"), x.Exam.IsRequired, x.Schedule.From, x.Schedule.To, x.Version.Rules.Minutes, x.Version.Rules.PassPercent, x.Version.Rules.WrongPercent, x.Version.Rules.Instructions,
                Questions = x.Version.Sections.Sum(s => s.Take ?? s.QuestionIds.Count), x.AttemptsLeft, x.Reason, x.WaitUntil, EnrolmentId = x.Enrolment?.Id, RunningId = x.Attempts.Find(a => a.State == AttemptState.Running)?.Id,
                Attempts = x.Attempts.Where(a => a.State != AttemptState.Running).Select(a => Line(a, null)),
            }).ToList();
        });
        exams.MapPost("/schedules/{id:guid}/start", async (Guid id, ExamService service, CancellationToken ct) => new { Id = await service.StartAsync(id, ct) });

        // The questions of a running attempt, without anything that tells the answers.
        exams.MapGet("/attempts/{id:guid}", async (Guid id, HrmsDbContext db, ExamService service, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct) =>
        {
            await service.CloseLateAsync(user.EmploymentId ?? default, ct);
            var a = await service.MineAsync(id, ct);
            var version = await service.VersionAsync(a.VersionId, ct);
            var questions = version.Questions.ToDictionary(q => q.Id, q => q.Data);
            var isRunning = a.State == AttemptState.Running;
            return new
            {
                a.Id, Title = (await service.GetAsync(a.ExamId, ct)).TitleIn(user.Language == "bn"), State = a.State.ToString(), a.Number, a.EndsAt, calendar.Now, version.Rules.Instructions, version.Rules.WrongPercent,
                Sections = isRunning ? version.Sections.Select(s => new
                {
                    s.Id, s.Title, s.About, Questions = a.Asked.Where(q => q.SectionId == s.Id).Select(q => new { q.Id, questions[q.Id].Type, questions[q.Id].Text, Options = q.Order.Select(i => questions[q.Id].Options[i]), questions[q.Id].Rows, questions[q.Id].Marks }),
                }) : null,
                Answers = isRunning ? (await db.Set<AttemptAnswers>().AsNoTracking().SingleAsync(x => x.AttemptId == id, ct)).Answers : null,
                Files = isRunning ? await db.Set<StoredFile>().Where(f => f.AnswerOf == id).Select(f => new { f.Id, f.Name }).ToListAsync(ct) : null,
            };
        });
        exams.MapPut("/attempts/{id:guid}/answers", (Guid id, AnswersBody body, ExamService service, CancellationToken ct) => LearningModule.Done(id, service.SaveAnswersAsync(id, body.Answers, false, ct)));
        exams.MapPost("/attempts/{id:guid}/submit", (Guid id, AnswersBody body, ExamService service, CancellationToken ct) => LearningModule.Done(id, service.SaveAnswersAsync(id, body.Answers, true, ct)));
        exams.MapPost("/attempts/{id:guid}/away", (Guid id, ExamService service, CancellationToken ct) => LearningModule.Done(id, service.LeftPageAsync(id, ct)));
        exams.MapPost("/attempts/{id:guid}/files", async (Guid id, IFormFile file, ExamService service, CancellationToken ct) =>
        {
            var stored = await service.SaveFileAsync(id, file, ct);
            return Results.Json(new { stored.Id, stored.Name }, statusCode: StatusCodes.Status201Created);
        }).DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(FileStore.MaxAnswer + 1024 * 1024));

        // What came out: for the person as far as the rules of the exam allow, and for a trainer with everything.
        exams.MapGet("/attempts/{id:guid}/result", async (Guid id, HrmsDbContext db, ExamService service, IEmployeeDirectory employees, IDrafting drafting, ICurrentUser user, CancellationToken ct) =>
        {
            var a = await db.Set<Attempt>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.State != AttemptState.Running, ct);
            var isMine = a?.EmploymentId == user.EmploymentId;
            if (a is null || (!isMine && !user.IsTrainer()))
                throw new NotFoundException("Attempt");
            var version = await service.VersionAsync(a.VersionId, ct);
            var questions = version.Questions.ToDictionary(q => q.Id, q => q.Data);
            var answers = (await db.Set<AttemptAnswers>().AsNoTracking().SingleAsync(x => x.AttemptId == id, ct)).Answers.ToDictionary(x => x.Of);
            var showsRight = !isMine || (a.State == AttemptState.Marked && version.Rules.ShowRight switch { ShowRight.Always => true, ShowRight.AfterPassing => a.IsPassed == true, _ => false });
            var showsPoints = !isMine || a.State == AttemptState.Marked;
            return new
            {
                a.Id, Title = (await service.GetAsync(a.ExamId, ct)).TitleIn(user.Language == "bn"), Employee = (await employees.NamesAsync([a.EmploymentId], ct)).GetValueOrDefault(a.EmploymentId), IsMine = isMine, State = a.State.ToString(), a.Number, a.StartedAt, a.HandedInAt,
                Score = showsPoints ? a.Score : null, Most = a.Asked.Sum(q => questions[q.Id].Marks), Percent = showsPoints ? a.Percent : null, a.IsPassed, version.Rules.PassPercent, a.MarkedByName, TimesAway = isMine ? (int?)null : a.TimesAway,
                CanMark = !isMine && user.IsTrainer() && a.State == AttemptState.Waiting, CanDraft = drafting.IsAvailable, ShowsRight = showsRight,
                Questions = a.Asked.Select(q =>
                {
                    var (data, answer, mark) = (questions[q.Id], answers.GetValueOrDefault(q.Id), a.Marks.Find(m => m.Of == q.Id)!);
                    return new
                    {
                        q.Id, data.Type, data.Text, data.Options, data.Rows, data.Marks, Points = showsPoints ? mark.Points : null, Note = showsPoints ? mark.Note : null, NeedsMark = mark.Points is null || mark.ByPerson,
                        // Back in the order in which the question was written.
                        Picks = answer?.Picks?.Select(row => row.Where(p => p >= 0 && p < q.Order.Count).Select(p => q.Order[p])), answer?.Texts, answer?.FileId,
                        Right = showsRight ? data.Right : null, Words = showsRight ? data.Words : null, Explanation = showsRight ? data.Explanation : null, Guide = isMine ? null : data.Guide,
                    };
                }),
                Files = await db.Set<StoredFile>().Where(f => f.AnswerOf == id).Select(f => new { f.Id, f.Name }).ToListAsync(ct),
            };
        });
    }

    private static object Line(Attempt a, string? name) => new
    {
        a.Id, Employee = name, a.Number, State = a.State.ToString(), a.StartedAt, a.HandedInAt, Score = a.State == AttemptState.Marked ? a.Score : null, Percent = a.State == AttemptState.Marked ? a.Percent : null, a.IsPassed, TimesAway = name is null ? (int?)null : a.TimesAway,
    };

    /// <summary>The questions that go wrong most often. Either the content or the question needs work.</summary>
    private static async Task<IEnumerable<object>> HardestAsync(Guid examId, HrmsDbContext db, CancellationToken ct)
    {
        var marks = (await db.Set<Attempt>().Where(a => a.ExamId == examId && a.State == AttemptState.Marked).OrderByDescending(a => a.Id).Take(1000).Select(a => a.Marks).ToListAsync(ct)).SelectMany(m => m).Where(m => m.Points is not null).ToLookup(m => m.Of);
        var last = await db.Set<ExamVersion>().AsNoTracking().Where(v => v.ExamId == examId && v.State == VersionState.Published).OrderByDescending(v => v.Number).FirstOrDefaultAsync(ct);
        return (last?.Questions ?? []).Where(q => q.Data.Marks > 0 && marks[q.Id].Any()).Select(q => new { q.Id, q.Data.Text, Asked = marks[q.Id].Count(), Percent = (int)Math.Round(marks[q.Id].Average(m => Math.Max(0, m.Points!.Value)) / q.Data.Marks * 100) })
            .OrderBy(q => q.Percent).Take(10);
    }
}
