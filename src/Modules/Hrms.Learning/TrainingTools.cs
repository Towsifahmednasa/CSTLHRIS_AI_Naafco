using System.ComponentModel;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Learning;

/// <summary>What the assistant may read about trainings. Questions, keys and answers of exams stay out.</summary>
internal sealed class TrainingTools(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, ISkillCatalogue skills, ExamService exams) : IAssistantTools
{
    private readonly List<AssistantForm> _forms = [];

    public IReadOnlyList<AssistantForm> Forms => _forms;

    public IEnumerable<AssistantTool> Tools =>
    [
        new("get_my_training", "The trainings, exams and certificates of the person asking: what is open, by when, what is finished and until when it counts.", Mine),
        new("get_team_training", "Who has not finished which training, and who is late: the team of a manager, or everybody for HR and trainers.", Team),
        new("find_trainings", "Trainings with their id that anybody can start, and which of them teach a skill that the person asking still lacks. Trainers find all of them.", Find),
        new("prepare_training_assignment", "Fills in the form that gives a training to everybody or to one department. Only for trainers and HR. It gives nothing to anybody by itself.", Prepare),
    ];

    private bool Bangla => user.Language == "bn";

    private async Task<object> Mine(CancellationToken ct = default)
    {
        if (user.EmploymentId is not { } me)
            return "This account is not linked to an employee.";
        var today = calendar.Today;
        var enrolments = await db.Set<Enrolment>().AsNoTracking().Where(e => e.EmploymentId == me && e.State != EnrolmentState.Cancelled).OrderByDescending(e => e.Id).Take(50).ToListAsync(ct);
        var titles = (await db.Set<Course>().AsNoTracking().ToListAsync(ct)).ToDictionary(c => c.Id, c => c.Title(Bangla));
        return new
        {
            Trainings = enrolments.Select(e => new { Title = titles[e.CourseId], State = e.State.ToString(), ContentFinished = e.LearntAt is not null, LastDay = e.Due, IsLate = e.State == EnrolmentState.Open && e.Due < today, Finished = e.DoneOn, CountsUntil = e.ValidUntil }),
            Exams = (await exams.ForAsync(me, ct)).Select(x => new { Title = x.Exam.TitleIn(Bangla), x.Schedule.From, x.Schedule.To, x.AttemptsLeft, CanBeginNow = x.Reason is null, WhyNot = x.Reason, x.Version.Rules.Minutes, x.Version.Rules.PassPercent }),
            Certificates = (await db.Set<Certificate>().AsNoTracking().Where(c => c.EmploymentId == me && c.State != CertificateState.Waiting).ToListAsync(ct)).Select(c => new { Title = Bangla ? c.TitleBn ?? c.Title : c.Title, c.Number, State = TrainingEndpoints.StateOf(c, today), c.ValidUntil }),
        };
    }

    private async Task<object> Team([Description("A part of the title. Empty for all trainings.")] string? training = null, [Description("Only those whose last day has passed.")] bool onlyLate = false, CancellationToken ct = default)
    {
        var today = calendar.Today;
        var people = (await employees.EveryoneAsync(ct)).ToDictionary(p => p.Id);
        if (!user.IsTrainer())
        {
            var team = user.EmploymentId is { } me ? (await employees.TeamAsync(me, ct)).ToHashSet() : [];
            people = people.Where(p => team.Contains(p.Key)).ToDictionary();
        }
        if (people.Count == 0)
            return "This person has no team.";
        var titles = (await db.Set<Course>().AsNoTracking().ToListAsync(ct)).Where(c => string.IsNullOrWhiteSpace(training) || c.Data.Title.Contains(training, StringComparison.OrdinalIgnoreCase) || c.Data.TitleBn?.Contains(training) == true).ToDictionary(c => c.Id, c => c.Title(Bangla));
        var open = (await db.Set<Enrolment>().AsNoTracking().Where(e => e.State == EnrolmentState.Open && (!onlyLate || e.Due < today)).OrderBy(e => e.Due).ToListAsync(ct)).Where(e => people.ContainsKey(e.EmploymentId) && titles.ContainsKey(e.CourseId)).ToList();
        return new
        {
            Total = open.Count, Late = open.Count(e => e.Due < today),
            Shown = open.Take(100).Select(e => new { people[e.EmploymentId].EmployeeNo, people[e.EmploymentId].FullName, Training = titles[e.CourseId], LastDay = e.Due, IsLate = e.Due < today, Started = e.StartedAt is not null, ContentFinished = e.LearntAt is not null }),
        };
    }

    private async Task<object> Find([Description("A subject. Empty for all.")] string? subject = null, CancellationToken ct = default)
    {
        var gaps = user.EmploymentId is { } me ? await skills.MissingAsync(await employees.GetVisibleAsync(me, calendar.Today, ct), ct) : new Dictionary<Guid, int>();
        var names = (await skills.SkillsAsync(ct)).ToDictionary(s => s.Id, s => s.Name);
        var published = await db.Set<CourseVersion>().Where(v => v.IsInForce).Select(v => v.CourseId).Distinct().ToListAsync(ct);
        return (await db.Set<Course>().AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct))
            .Where(c => !c.Data.IsRetired && published.Contains(c.Id) && (c.Data.IsOpen || user.IsTrainer()))
            .Where(c => string.IsNullOrWhiteSpace(subject) || $"{c.Data.Title} {c.Data.TitleBn} {c.Data.Category} {c.Data.About}".Contains(subject, StringComparison.OrdinalIgnoreCase)).Take(40)
            .Select(c => new { c.Id, Title = c.Title(Bangla), Category = c.Category(Bangla), c.Data.About, c.Data.Minutes, AnybodyCanStart = c.Data.IsOpen, HelpsWithMissingSkill = c.Data.Skills.Where(gaps.ContainsKey).Select(s => names.GetValueOrDefault(s)) });
    }

    private async Task<object> Prepare([Description("The id that find_trainings gives.")] Guid trainingId, [Description("The id of a department. Empty for everybody.")] Guid? departmentId = null,
        [Description("How many days people have, 1 to 365.")] int days = 14, CancellationToken ct = default)
    {
        user.RequireRole(Roles.Training, Roles.HrAdmin, Roles.HrHead);
        var course = await db.Set<Course>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == trainingId, ct) ?? throw new NotFoundException("Training");
        _forms.Clear(); // the newest wish counts
        _forms.Add(new("training", $"/training-admin?tab=assignments&course={course.Id}{(departmentId is { } unit ? "&unit=" + unit : "")}&days={Math.Clamp(days, 1, 365)}"));
        return new { Result = "The form is filled in and shown below the answer. Nothing was given to anybody: the person must open it, check who is meant and save it.", Training = course.Title(Bangla) };
    }
}
