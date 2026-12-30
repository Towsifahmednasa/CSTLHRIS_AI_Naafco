using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Performance;

public sealed record NewKpi(string Code, KpiRules Rules);
public sealed record NewCompetency(string Code, CompetencyRules Rules);
public sealed record WriteBody(ReviewText Text, bool Send);
public sealed record ReviewerBody(Guid? ReviewerId);
public sealed record AnswerBody(string? Answer);
public sealed record GiversBody(List<Guid>? EmploymentIds);
public sealed record FeedbackBody(ReviewText? Text);
public sealed record TalkBody(string? Text);
public sealed record StepBody(bool IsDone);

internal static class PerformanceEndpoints
{
    private const int PageSize = 50;

    public static void MapSetup(this RouteGroupBuilder performance)
    {
        performance.MapGet("/setup", async (HrmsDbContext db, GoalService goals, IDrafting drafting, ICurrentUser user, CancellationToken ct) =>
        {
            var (bangla, all) = (user.Language == "bn", user.IsHr());
            return new
            {
                Settings = await goals.SettingsAsync(ct), CanDraft = drafting.IsAvailable,
                Kpis = (await db.Set<Kpi>().AsNoTracking().OrderBy(k => k.Code).ToListAsync(ct)).Where(k => all || k.Rules.IsActive)
                    .Select(k => new { k.Id, k.Code, Name = bangla ? k.Rules.NameBn ?? k.Rules.Name : k.Rules.Name, k.Rules }),
                Competencies = (await db.Set<Competency>().AsNoTracking().ToListAsync(ct)).Where(c => all || c.Rules.IsActive).OrderBy(c => c.Rules.Group).ThenBy(c => c.Code)
                    .Select(c => new { c.Id, c.Code, Name = SkillEndpoints.NameOf(c, bangla), Group = SkillEndpoints.GroupOf(c, bangla), About = SkillEndpoints.AboutOf(c, bangla), c.Rules }),
            };
        });
        performance.MapPut("/settings", async (PerformanceSettingsData body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            (await db.Set<PerformanceSettings>().SingleAsync(ct)).Set(body);
            await db.SaveChangesAsync(ct);
            return body;
        });
        performance.MapPost("/kpis", (NewKpi body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => PerformanceModule.AddAsync(new Kpi(PerformanceModule.Text(body.Code, 30), Clean(body.Rules)), db, user, ct));
        performance.MapPut("/kpis/{id:guid}", (Guid id, KpiRules body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => PerformanceModule.ChangeAsync<Kpi>(id, k => k.Set(Clean(body)), db, user, ct));
        performance.MapPost("/competencies", (NewCompetency body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => PerformanceModule.AddAsync(new Competency(PerformanceModule.Text(body.Code, 30), Clean(body.Rules)), db, user, ct));
        performance.MapPut("/competencies/{id:guid}", async (Guid id, CompetencyRules body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            // Everybody is marked on the same competencies, so these stay while reviews are written.
            if (await db.Set<Competency>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) is { } old && (old.Rules.InReviews && old.Rules.IsActive) != (body.InReviews && body.IsActive)
                && await db.Set<Cycle>().AnyAsync(c => c.State != CycleState.Goals && c.State != CycleState.Closed, ct))
                throw new DomainException("performance.competency_used", "Reviews are being written with these competencies. Change this after the cycle.");
            return await PerformanceModule.ChangeAsync<Competency>(id, c => c.Set(Clean(body)), db, user, ct);
        });
    }

    public static void MapGoals(this RouteGroupBuilder performance)
    {
        performance.MapGet("/cycles", async (HrmsDbContext db, IWorkflowService workflow, CancellationToken ct) =>
        {
            var cycles = await db.Set<Cycle>().AsNoTracking().OrderByDescending(c => c.From).Take(40).ToListAsync(ct);
            var statuses = await workflow.StatusesAsync(cycles.Select(c => c.RequestId).OfType<Guid>().ToList(), ct);
            return cycles.Select(c => new
            {
                c.Id, c.Name, c.From, c.To, c.SelfDue, c.ManagerDue, c.GoalWeight, State = c.State.ToString(), c.RequestId, RequestStatus = c.RequestId is { } r ? statuses.GetValueOrDefault(r).ToString() : null,
            });
        });
        performance.MapPost("/cycles", (CycleBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var cycle = new Cycle();
            cycle.Set(body);
            return PerformanceModule.AddAsync(cycle, db, user, ct);
        });
        performance.MapPut("/cycles/{id:guid}", (Guid id, CycleBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) => PerformanceModule.ChangeAsync<Cycle>(id, c =>
        {
            if (c.State is CycleState.Submitted or CycleState.Closed)
                throw new ConflictException("This cycle is over.");
            c.Set(body);
        }, db, user, ct));

        // Everything the person asking has to do or can read.
        performance.MapGet("/mine", async (HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees, CancellationToken ct) =>
        {
            var me = user.EmploymentId ?? default;
            var reviews = await db.Set<Review>().AsNoTracking().Where(r => r.EmploymentId == me).OrderByDescending(r => r.Id).ToListAsync(ct);
            var asked = await (from f in db.Set<Feedback>().AsNoTracking() join r in db.Set<Review>() on f.ReviewId equals r.Id join c in db.Set<Cycle>() on r.CycleId equals c.Id
                               where f.GiverId == me && f.State != FeedbackState.Proposed && c.State == CycleState.Reviews orderby f.Id
                               select new { f.Id, f.State, About = r.EmploymentId, IsOpen = r.State == ReviewState.Open, Cycle = c.Name, Due = c.ManagerDue }).ToListAsync(ct);
            var names = await employees.NamesAsync(asked.Select(a => a.About).Distinct().ToList(), ct);
            return new
            {
                Reviews = reviews.Select(r => new { r.Id, r.CycleId, State = r.State.ToString(), r.SelfAt, Final = r.State >= ReviewState.Shared ? r.Final : null }),
                Feedback = asked.Select(a => new { a.Id, State = a.State.ToString(), Employee = names.GetValueOrDefault(a.About), a.Cycle, a.Due, CanGive = a is { IsOpen: true, State: FeedbackState.Asked } }),
            };
        });

        performance.MapGet("/cycles/{cycleId:guid}/goals/{employmentId:guid}", async (Guid cycleId, Guid employmentId, HrmsDbContext db, GoalService goals, IWorkflowService workflow, CancellationToken ct) =>
        {
            var (standing, cycle) = (await goals.StandingAsync(employmentId, ct), await goals.CycleAsync(cycleId, ct));
            var plan = await db.Set<GoalPlan>().AsNoTracking().SingleOrDefaultAsync(p => p.CycleId == cycleId && p.EmploymentId == employmentId, ct);
            var (held, above) = (await goals.HeldAsync(cycleId, employmentId, ct), await goals.AboveAsync(cycleId, standing.Employee.ManagerId, ct));
            var ids = held.Select(g => g.Id).ToList();
            var updates = (await db.Set<GoalUpdate>().AsNoTracking().Where(u => ids.Contains(u.GoalId)).OrderByDescending(u => u.Id).Take(500).ToListAsync(ct)).ToLookup(u => u.GoalId);
            var status = plan?.RequestId is { } request ? (await workflow.StatusesAsync([request], ct)).GetValueOrDefault(request).ToString() : null;
            return new
            {
                Employee = new { standing.Employee.Id, standing.Employee.FullName, standing.Employee.EmployeeNo, standing.Employee.Position, standing.Employee.Department }, standing.IsSelf,
                PlanState = plan?.State.ToString() ?? "Draft", plan?.RequestId, RequestStatus = status, Draft = plan?.Goals ?? [],
                CanPlan = cycle.State == CycleState.Goals && !(plan?.State == PlanState.Submitted && status == "Pending"), CanReport = cycle.State is CycleState.Goals or CycleState.Reviews,
                Goals = held.Select(g => new
                {
                    g.Id, g.Key, g.Data, g.Actual, g.Progress, g.UpdatedOn, Health = g.Health?.ToString(), g.DoneSteps, Serves = above.Find(a => a.Key == g.Data.ParentId)?.Data.Title, Updates = updates[g.Id].Select(u => new { u.On, u.Value, u.Note, u.ByName }),
                }),
                Above = above.Select(a => new { a.Key, a.Data.Title, IsCompany = a.EmploymentId is null }),
            };
        });
        performance.MapPut("/cycles/{cycleId:guid}/goals/{employmentId:guid}", (Guid cycleId, Guid employmentId, List<GoalBody> body, GoalService goals, CancellationToken ct) =>
            PerformanceModule.Done(employmentId, goals.SaveAsync(cycleId, employmentId, body, ct)));
        performance.MapPost("/cycles/{cycleId:guid}/goals/{employmentId:guid}/submit", async (Guid cycleId, Guid employmentId, List<GoalBody> body, GoalService goals, CancellationToken ct) =>
            Results.Accepted(value: new { RequestId = await goals.SubmitAsync(cycleId, employmentId, body, ct) }));
        performance.MapPost("/goals/{id:guid}/progress", (Guid id, ProgressBody body, GoalService goals, CancellationToken ct) => PerformanceModule.Done(id, goals.ReportAsync(id, body, ct)));

        // What the team of the caller does for the goals above it: those of the caller and of the company.
        performance.MapGet("/cycles/{cycleId:guid}/team-goals", async (Guid cycleId, HrmsDbContext db, GoalService goals, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            var me = user.EmploymentId ?? default;
            await goals.CycleAsync(cycleId, ct);
            var team = await employees.TeamAsync(me, ct);
            var (names, above) = (await employees.NamesAsync(team, ct), await goals.AboveAsync(cycleId, me, ct));
            var held = (await db.Set<Goal>().AsNoTracking().Where(g => g.CycleId == cycleId && !g.IsDropped && g.EmploymentId != null && team.Contains(g.EmploymentId.Value)).ToListAsync(ct)).ToLookup(g => g.Data.ParentId);
            return new
            {
                Team = names.OrderBy(n => n.Value).Select(n => new { Id = n.Key, Name = n.Value }),
                Goals = above.Select(a => new
                {
                    a.Key, a.Data.Title, a.Data.Unit, a.Data.Due, IsCompany = a.EmploymentId is null, a.Progress,
                    ServedBy = held[a.Key].OrderBy(g => names.GetValueOrDefault(g.EmploymentId!.Value)).Select(g => new { g.Id, g.EmploymentId, Name = names.GetValueOrDefault(g.EmploymentId!.Value), g.Data.Title, g.Progress, Health = g.Health?.ToString(), g.Data.Due }),
                }),
                WithoutParent = held[null].Count(),
            };
        });
        performance.MapPost("/cycles/{cycleId:guid}/team-goals", async (Guid cycleId, TeamGoalBody body, GoalService goals, CancellationToken ct) => new { PassedOver = await goals.GiveAsync(cycleId, body, ct) });

        performance.MapGet("/cycles/{cycleId:guid}/company-goals", async (Guid cycleId, HrmsDbContext db, GoalService goals, CancellationToken ct) =>
        {
            var company = await goals.AboveAsync(cycleId, null, ct);
            var keys = company.Select(g => g.Key).ToHashSet();
            // How many goals of people serve each of them. The link is inside the goal, so it is counted here.
            var served = (await db.Set<Goal>().AsNoTracking().Where(g => g.CycleId == cycleId && g.EmploymentId != null && !g.IsDropped).Select(g => g.Data).ToListAsync(ct))
                .Where(d => d.ParentId is { } p && keys.Contains(p)).CountBy(d => d.ParentId!.Value).ToDictionary(x => x.Key, x => x.Value);
            return company.Select(g => new { g.Id, g.Key, g.Data, g.Actual, g.Progress, g.UpdatedOn, Health = g.Health?.ToString(), g.DoneSteps, ServedBy = served.GetValueOrDefault(g.Key) });
        });
        performance.MapPost("/cycles/{cycleId:guid}/company-goals", async (Guid cycleId, GoalBody body, GoalService goals, CancellationToken ct) =>
            Results.Json(new { Id = await goals.SaveCompanyGoalAsync(cycleId, null, body, ct) }, statusCode: StatusCodes.Status201Created));
        performance.MapPut("/cycles/{cycleId:guid}/company-goals/{id:guid}", async (Guid cycleId, Guid id, GoalBody body, GoalService goals, CancellationToken ct) => new { Id = await goals.SaveCompanyGoalAsync(cycleId, id, body, ct) });
        performance.MapDelete("/cycles/{cycleId:guid}/company-goals/{id:guid}", async (Guid cycleId, Guid id, GoalService goals, CancellationToken ct) => new { Id = await goals.SaveCompanyGoalAsync(cycleId, id, null, ct) });

        // The team of a manager, or everybody for HR, with where each person stands.
        performance.MapGet("/cycles/{cycleId:guid}/people", async (Guid cycleId, HrmsDbContext db, GoalService goals, IEmployeeDirectory employees, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct, string? search = null, int page = 1, bool team = false) =>
        {
            var (cycle, me) = (await goals.CycleAsync(cycleId, ct), user.EmploymentId ?? default);
            var isHr = user.IsHr() && !team;
            var ofTeam = isHr ? null : (await employees.TeamAsync(me, ct)).ToHashSet();
            var (total, people) = isHr ? await employees.VisibleAsync(calendar.Today, search, (Math.Max(page, 1) - 1) * PageSize, PageSize, ct) : await employees.VisibleAsync(calendar.Today, search, 0, int.MaxValue, ct);
            if (ofTeam is not null)
            {
                var all = people.Where(p => ofTeam.Contains(p.Id)).ToList();
                (total, people) = (all.Count, all.Skip((Math.Max(page, 1) - 1) * PageSize).Take(PageSize).ToList());
            }
            var ids = people.Select(p => p.Id).ToList();
            var held = (await db.Set<Goal>().AsNoTracking().Where(g => g.CycleId == cycleId && !g.IsDropped && ids.Contains(g.EmploymentId!.Value)).ToListAsync(ct)).ToLookup(g => g.EmploymentId!.Value);
            var plans = await db.Set<GoalPlan>().Where(p => p.CycleId == cycleId && ids.Contains(p.EmploymentId)).Select(p => new { p.EmploymentId, p.State }).ToDictionaryAsync(p => p.EmploymentId, p => p.State, ct);
            var reviews = await db.Set<Review>().AsNoTracking().Where(r => r.CycleId == cycleId && ids.Contains(r.EmploymentId)).ToDictionaryAsync(r => r.EmploymentId, ct);
            var reviewers = await employees.NamesAsync(reviews.Values.Select(r => r.ReviewerId).OfType<Guid>().Distinct().ToList(), ct);
            return new
            {
                Total = total, PageSize, State = cycle.State.ToString(),
                Items = people.Select(p =>
                {
                    var (review, mine) = (reviews.GetValueOrDefault(p.Id), held[p.Id].ToList());
                    // Nobody finds their own rating here before it is shared.
                    var seesResult = review is not null && (p.Id == me ? review.State >= ReviewState.Shared : isHr || review.ReviewerId == me);
                    return new
                    {
                        p.Id, p.EmployeeNo, p.FullName, p.Position, p.Department, Plan = plans.TryGetValue(p.Id, out var state) ? state.ToString() : null, Goals = mine.Count,
                        Progress = mine.Count == 0 ? (int?)null : WeightedProgress(mine), ReviewId = review?.Id, Review = review?.State.ToString(), review?.SelfAt, review?.ManagerAt,
                        Reviewer = review?.ReviewerId is { } r ? reviewers.GetValueOrDefault(r) : null, Score = seesResult ? review!.Score : null, Final = seesResult ? review!.Final : null, FinalNote = seesResult ? review!.FinalNote : null,
                    };
                }),
            };
        });
    }

    /// <summary>For the page of one employee: every cycle with goals or a review, also of somebody who has left.</summary>
    public static void MapPerson(this RouteGroupBuilder performance) =>
        performance.MapGet("/people/{id:guid}", async (Guid id, HrmsDbContext db, IEmployeeDirectory employees, IWorkflowService workflow, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct) =>
        {
            var person = await employees.GetLastKnownAsync(id, ct);
            var (isSelf, isHr) = (id == user.EmploymentId, user.IsHr());
            if (!isSelf && !isHr && (person.ManagerId is not { } manager || manager != user.EmploymentId))
                throw new NotFoundException("Employee");
            var goals = (await db.Set<Goal>().AsNoTracking().Where(g => g.EmploymentId == id && !g.IsDropped).OrderBy(g => g.Id).ToListAsync(ct)).ToLookup(g => g.CycleId);
            var plans = await db.Set<GoalPlan>().Where(p => p.EmploymentId == id).Select(p => new { p.CycleId, p.State }).ToDictionaryAsync(p => p.CycleId, p => p.State, ct);
            var reviews = await db.Set<Review>().AsNoTracking().Where(r => r.EmploymentId == id).ToDictionaryAsync(r => r.CycleId, ct);
            var ids = goals.Select(g => g.Key).Concat(plans.Keys).Concat(reviews.Keys).Distinct().ToList();
            var cycles = await db.Set<Cycle>().AsNoTracking().Where(c => ids.Contains(c.Id)).OrderByDescending(c => c.From).ThenByDescending(c => c.Id).ToListAsync(ct);
            var reviewers = await employees.NamesAsync(reviews.Values.Select(r => r.ReviewerId).OfType<Guid>().Distinct().ToList(), ct);
            var improvement = (await db.Set<ImprovementPlan>().AsNoTracking().Where(p => p.EmploymentId == id).OrderByDescending(p => p.Id).ToListAsync(ct))
                .Where(p => !isSelf || p.State is not (ImprovementState.Requested or ImprovementState.Cancelled)).ToList();
            var statuses = await workflow.StatusesAsync(improvement.Select(p => p.RequestId).ToList(), ct);
            return new
            {
                IsSelf = isSelf, IsEmployed = person.LastDay is null || person.LastDay >= calendar.Today,
                Cycles = cycles.Select(c =>
                {
                    var (review, held) = (reviews.GetValueOrDefault(c.Id), goals[c.Id].ToList());
                    // The same as on the review itself: nobody finds their own rating before it is shared, and a manager who is not the reviewer never does.
                    var opens = review is not null && (isSelf || isHr || review.ReviewerId == user.EmploymentId);
                    var seesResult = opens && (!isSelf || review!.State >= ReviewState.Shared);
                    return new
                    {
                        c.Id, c.Name, c.From, c.To, State = c.State.ToString(), Plan = plans.TryGetValue(c.Id, out var state) ? state.ToString() : null,
                        Progress = held.Count == 0 ? (int?)null : WeightedProgress(held), Goals = held.Select(g => new { g.Id, g.Data.Title, g.Data.Weight, g.Data.Due, g.Progress, Health = g.Health?.ToString() }),
                        ReviewId = opens ? review!.Id : (Guid?)null, Review = review?.State.ToString(), review?.SelfAt, ManagerAt = seesResult ? review!.ManagerAt : null, Reviewer = review?.ReviewerId is { } r ? reviewers.GetValueOrDefault(r) : null,
                        Score = seesResult ? review!.Score : null, Final = seesResult ? review!.Final : null, FinalNote = seesResult ? review!.FinalNote : null,
                    };
                }),
                Improvement = improvement.Select(p => new
                {
                    p.Id, p.Reason, p.From, p.To, Steps = p.Steps.Count, Done = p.Steps.Count(s => s.DoneOn is not null), Status = p.State == ImprovementState.Requested ? statuses[p.RequestId].ToString() : p.State.ToString(),
                }),
            };
        });

    public static void MapReviews(this RouteGroupBuilder performance)
    {
        performance.MapPost("/cycles/{id:guid}/reviews", async (Guid id, ReviewService reviews, CancellationToken ct) => new { Added = await reviews.BeginAsync(id, ct) });
        performance.MapPost("/cycles/{id:guid}/calibrate", (Guid id, ReviewService reviews, CancellationToken ct) => PerformanceModule.Done(id, reviews.CalibrateAsync(id, ct)));
        performance.MapPost("/cycles/{id:guid}/submit", async (Guid id, ReviewService reviews, CancellationToken ct) => Results.Accepted(value: new { RequestId = await reviews.SubmitResultsAsync(id, ct) }));
        performance.MapGet("/cycles/{id:guid}/summary", async (Guid id, GoalService goals, ReviewService reviews, CancellationToken ct) =>
        {
            goals.RequireHr();
            return await reviews.SummaryAsync(await goals.CycleAsync(id, ct), ct);
        });
        performance.MapGet("/cycles/{id:guid}/results.xlsx", async (Guid id, HrmsDbContext db, GoalService goals, IEmployeeDirectory employees, BusinessCalendar calendar, ICurrentUser user, CancellationToken ct) =>
        {
            goals.RequireHr();
            var cycle = await goals.CycleAsync(id, ct);
            var ratings = (await goals.SettingsAsync(ct)).Ratings.ToDictionary(r => r.Value, r => r.Name);
            var people = (await employees.VisibleBetweenAsync(cycle.From, calendar.Today, null, 0, int.MaxValue, ct)).Items.ToDictionary(p => p.Id);
            var rows = (await db.Set<Review>().AsNoTracking().Where(r => r.CycleId == id).ToListAsync(ct)).Where(r => people.ContainsKey(r.EmploymentId) && (r.EmploymentId != user.EmploymentId || r.State >= ReviewState.Shared))
                .Select(r => (Review: r, Person: people[r.EmploymentId])).OrderBy(x => x.Person.EmployeeNo)
                .Select(x => new object?[] { x.Person.EmployeeNo, x.Person.FullName, x.Person.Department, x.Person.Position, x.Person.Grade, x.Review.Score, x.Review.Final, x.Review.Final is { } f ? ratings.GetValueOrDefault(f) : null, x.Review.FinalNote });
            return Excel.File("performance-results", ["Employee no", "Name", "Department", "Position", "Grade", "Score", "Rating", "Meaning", "Reason for a change"], rows);
        });

        performance.MapGet("/reviews/{id:guid}", async (Guid id, HrmsDbContext db, ReviewService reviews, GoalService goals, IEmployeeDirectory employees, ICurrentUser user, CancellationToken ct) =>
        {
            var (r, cycle, isSelf, isReviewer, isHr) = await reviews.OpenAsync(id, ct);
            var held = await goals.HeldAsync(cycle.Id, r.EmploymentId, ct);
            var given = await db.Set<Feedback>().AsNoTracking().Where(f => f.ReviewId == id).OrderBy(f => f.Id).ToListAsync(ct);
            var names = await employees.NamesAsync(given.Select(f => f.GiverId).Append(r.EmploymentId).Concat(r.ReviewerId is { } x ? [x] : []).Distinct().ToList(), ct);
            var (least, isShared, bangla) = ((await goals.SettingsAsync(ct)).MinAnswers, r.State >= ReviewState.Shared, user.Language == "bn");
            var answers = given.Where(f => f.State == FeedbackState.Given).ToList();
            var (isOpen, isRunning) = (cycle.State == CycleState.Reviews && r.State == ReviewState.Open, cycle.State is CycleState.Reviews or CycleState.Calibration);
            return new
            {
                r.Id, r.EmploymentId, Employee = names.GetValueOrDefault(r.EmploymentId), r.ReviewerId, Reviewer = r.ReviewerId is { } reviewer ? names.GetValueOrDefault(reviewer) : null,
                Cycle = new { cycle.Id, cycle.Name, State = cycle.State.ToString(), cycle.SelfDue, cycle.ManagerDue, cycle.GoalWeight }, State = r.State.ToString(), IsSelf = isSelf, IsReviewer = isReviewer,
                CanWriteSelf = isSelf && isOpen && r.SelfAt is null, CanWriteManager = isReviewer && isRunning && r.State == ReviewState.Open,
                CanAsk = isOpen, CanAnswer = isSelf && r.State == ReviewState.Shared, CanManage = isHr && isRunning,
                CanSetFinal = isHr && !isReviewer && cycle.State == CycleState.Calibration && r.State == ReviewState.Written,
                Goals = held.Select(g => new { g.Key, g.Data, g.Actual, g.Progress }),
                Competencies = (await db.Set<Competency>().AsNoTracking().ToListAsync(ct)).Where(c => c.Rules is { InReviews: true, IsActive: true } || r.Manager.Competencies.Any(m => m.Of == c.Id)).OrderBy(c => c.Rules.Group).ThenBy(c => c.Code)
                    .Select(c => new { c.Id, Name = SkillEndpoints.NameOf(c, bangla), About = SkillEndpoints.AboutOf(c, bangla) }),
                // What is still being written belongs to the writer alone.
                Self = isSelf || r.SelfAt is not null ? r.Self : null, r.SelfAt,
                Manager = isReviewer || (isHr && r.ManagerAt is not null) || (isSelf && isShared) ? r.Manager : null, ManagerAt = isSelf && !isShared ? null : r.ManagerAt,
                Score = isSelf && !isShared ? null : r.Score, Final = isSelf && !isShared ? null : r.Final, FinalNote = isSelf && !isShared ? null : r.FinalNote, r.Answer, r.ReadAt,
                Givers = given.Where(f => !isSelf || f.State == FeedbackState.Proposed).Select(f => new
                {
                    f.Id, Name = names.GetValueOrDefault(f.GiverId), Relation = f.Relation.ToString(), State = f.State.ToString(), Text = !isSelf && f.State == FeedbackState.Given ? f.Text : null,
                }),
                // For the employee without names, in an order that says nothing, and only when enough people answered.
                Colleagues = isSelf && isShared && answers.Count >= least ? new
                {
                    answers.Count, Marks = answers.SelectMany(f => f.Text.Competencies).GroupBy(m => m.Of).Where(g => g.Count() >= least).Select(g => new { Of = g.Key, Average = Math.Round(g.Average(m => (decimal)m.Value), 1) }),
                    Strengths = answers.Select(f => f.Text.Strengths).OfType<string>().Order(), Improve = answers.Select(f => f.Text.Improve).OfType<string>().Order(),
                } : null,
                FeedbackCount = answers.Count, MinAnswers = least,
            };
        });
        performance.MapPut("/reviews/{id:guid}/self", (Guid id, WriteBody body, ReviewService reviews, CancellationToken ct) => PerformanceModule.Done(id, reviews.WriteSelfAsync(id, body.Text, body.Send, ct)));
        performance.MapPut("/reviews/{id:guid}/manager", (Guid id, WriteBody body, ReviewService reviews, CancellationToken ct) => PerformanceModule.Done(id, reviews.WriteManagerAsync(id, body.Text, body.Send, ct)));
        performance.MapPost("/reviews/{id:guid}/reopen", (Guid id, ReviewerBody body, ReviewService reviews, CancellationToken ct) => PerformanceModule.Done(id, reviews.HandToAsync(id, body.ReviewerId, ct)));
        performance.MapPut("/reviews/{id:guid}/final", (Guid id, FinalBody body, ReviewService reviews, CancellationToken ct) => PerformanceModule.Done(id, reviews.SetFinalAsync(id, body, ct)));
        performance.MapPost("/reviews/{id:guid}/read", (Guid id, AnswerBody body, ReviewService reviews, CancellationToken ct) => PerformanceModule.Done(id, reviews.AnswerAsync(id, body.Answer, ct)));
        performance.MapPost("/reviews/{id:guid}/draft", (Guid id, ReviewService reviews, CancellationToken ct) => reviews.DraftAsync(id, ct));
        performance.MapPost("/reviews/{id:guid}/feedback", (Guid id, GiversBody body, ReviewService reviews, CancellationToken ct) => PerformanceModule.Done(id, reviews.AskAsync(id, body.EmploymentIds ?? [], ct)));
        performance.MapPost("/feedback/{id:guid}/ask", (Guid id, ReviewService reviews, CancellationToken ct) => PerformanceModule.Done(id, reviews.ConfirmGiverAsync(id, true, ct)));
        performance.MapDelete("/feedback/{id:guid}", (Guid id, ReviewService reviews, CancellationToken ct) => PerformanceModule.Done(id, reviews.ConfirmGiverAsync(id, false, ct)));
        performance.MapPut("/feedback/{id:guid}", (Guid id, FeedbackBody body, ReviewService reviews, CancellationToken ct) => PerformanceModule.Done(id, reviews.GiveAsync(id, body.Text, ct)));
    }

    public static void MapImprovement(this RouteGroupBuilder performance)
    {
        // The own ones that were approved, those of the team, and all for HR.
        performance.MapGet("/improvement", async (HrmsDbContext db, IEmployeeDirectory employees, IWorkflowService workflow, ICurrentUser user, CancellationToken ct) =>
        {
            var (me, isHr) = (user.EmploymentId ?? default, user.IsHr());
            var team = await employees.TeamAsync(me, ct);
            var plans = (await db.Set<ImprovementPlan>().AsNoTracking().Where(p => isHr || p.EmploymentId == me || team.Contains(p.EmploymentId)).OrderByDescending(p => p.Id).Take(500).ToListAsync(ct))
                .Where(p => p.EmploymentId != me || p.State is not (ImprovementState.Requested or ImprovementState.Cancelled)).ToList();
            var (names, statuses) = (await employees.NamesAsync(plans.Select(p => p.EmploymentId).Distinct().ToList(), ct), await workflow.StatusesAsync(plans.Select(p => p.RequestId).ToList(), ct));
            return plans.Select(p => new
            {
                p.Id, p.EmploymentId, Employee = names.GetValueOrDefault(p.EmploymentId), p.Reason, p.Support, p.From, p.To, p.Steps, p.Talks, p.Outcome, p.RequestId, IsMine = p.EmploymentId == me,
                Status = p.State == ImprovementState.Requested ? statuses[p.RequestId].ToString() : p.State.ToString(),
            });
        });
        performance.MapPost("/improvement", async (ImprovementBody body, ImprovementService service, CancellationToken ct) =>
        {
            var (id, requestId) = await service.AskAsync(body, ct);
            return Results.Accepted(value: new { Id = id, RequestId = requestId });
        });
        performance.MapPut("/improvement/{id:guid}", (Guid id, ImprovementBody body, ImprovementService service, CancellationToken ct) => PerformanceModule.Done(id, service.AskAgainAsync(id, body, ct)));
        performance.MapPost("/improvement/{id:guid}/talks", (Guid id, TalkBody body, ImprovementService service, CancellationToken ct) => PerformanceModule.Done(id, service.TalkAsync(id, body.Text, ct)));
        performance.MapPut("/improvement/{id:guid}/steps/{step:int}", (Guid id, int step, StepBody body, ImprovementService service, CancellationToken ct) => PerformanceModule.Done(id, service.MarkStepAsync(id, step, body.IsDone, ct)));
        performance.MapPost("/improvement/{id:guid}/close", (Guid id, CloseBody body, ImprovementService service, CancellationToken ct) => PerformanceModule.Done(id, service.CloseAsync(id, body, ct)));
    }

    /// <summary>More than the whole way counts as the whole way, so that one goal cannot hide another.</summary>
    private static int WeightedProgress(List<Goal> goals) => goals.Sum(g => g.Data.Weight) is > 0 and var all ? goals.Sum(g => Math.Min(g.Progress, 100) * g.Data.Weight) / all : 0;

    private static KpiRules Clean(KpiRules r) => r with { Name = PerformanceModule.Text(r.Name), NameBn = PerformanceModule.Optional(r.NameBn), Unit = PerformanceModule.Text(r.Unit, 30), About = About(r.About) };
    private static CompetencyRules Clean(CompetencyRules r) => r with
    {
        Name = PerformanceModule.Text(r.Name), NameBn = PerformanceModule.Optional(r.NameBn), Group = PerformanceModule.Text(r.Group), GroupBn = PerformanceModule.Optional(r.GroupBn), About = About(r.About), AboutBn = About(r.AboutBn),
    };
    private static string? About(string? text) => string.IsNullOrWhiteSpace(text) ? null : PerformanceModule.Text(text, 1000);
}
