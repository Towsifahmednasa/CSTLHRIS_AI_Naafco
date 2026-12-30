using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Learning;

/// <param name="Picked">The answers that somebody chose, for a question.</param>
public sealed record ReportBody(int Seconds, int Place, bool IsDone, List<int>? Picked = null);
public sealed record OpinionBody(int Stars, string? Text);

/// <summary>Somebody learns: opens, spends time, finishes, and gets a certificate.</summary>
public sealed class LearnService(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, IEmployeeDirectory employees, AssignmentService assignments, INotifications notifications, PackageService packages)
{
    public Guid Me => user.EmploymentId ?? throw new DomainException("time.no_employee", "This account is not linked to an employee.");

    public async Task<Enrolment> MineAsync(Guid id, CancellationToken ct) =>
        await db.Set<Enrolment>().SingleOrDefaultAsync(e => e.Id == id && e.EmploymentId == Me && e.State != EnrolmentState.Cancelled, ct) ?? throw new NotFoundException("Training");

    /// <summary>What still has to be finished before this training opens.</summary>
    public async Task<List<Course>> MissingAsync(Course course, Guid? assignmentId, Guid employmentId, CancellationToken ct)
    {
        var needs = course.Data.Needs.ToList();
        if (assignmentId is { } a && await db.Set<CourseAssignment>().Where(x => x.Id == a).Select(x => x.PathId).SingleOrDefaultAsync(ct) is { } pathId
            && (await db.Set<LearningPath>().AsNoTracking().SingleAsync(p => p.Id == pathId, ct)).Data is { InOrder: true } path)
            needs.AddRange(path.CourseIds.TakeWhile(c => c != course.Id));
        if (needs.Count == 0)
            return [];
        var today = calendar.Today;
        var done = (await db.Set<Enrolment>().AsNoTracking().Where(e => e.EmploymentId == employmentId && needs.Contains(e.CourseId) && e.State == EnrolmentState.Done).ToListAsync(ct)).Where(e => e.Holds(today)).Select(e => e.CourseId).ToHashSet();
        return (await db.Set<Course>().AsNoTracking().Where(c => needs.Contains(c.Id)).ToListAsync(ct)).Where(c => !done.Contains(c.Id) && !c.Data.IsRetired).ToList();
    }

    /// <summary>Starts a training from the catalogue, or finds the one that is open already.</summary>
    public async Task<Guid> ChooseAsync(Guid courseId, CancellationToken ct)
    {
        var me = Me;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"training:{courseId}", ct);
        if (await db.Set<Enrolment>().Where(e => e.CourseId == courseId && e.EmploymentId == me && e.State == EnrolmentState.Open).Select(e => (Guid?)e.Id).SingleOrDefaultAsync(ct) is { } open)
            return open;
        var course = await db.Set<Course>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == courseId, ct);
        var today = calendar.Today;
        var version = await db.Set<CourseVersion>().Where(v => v.CourseId == courseId && v.State == VersionState.Published && v.EffectiveFrom <= today).OrderByDescending(v => v.Number).FirstOrDefaultAsync(ct);
        if (course?.Data is not { IsOpen: true, IsRetired: false } || version is null)
            throw new NotFoundException("Training");
        var enrolment = new Enrolment(me, courseId, version.Id, null, EnrolmentCause.Chosen, today, null);
        db.Add(enrolment);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return enrolment.Id;
    }

    private async Task<Item> ItemOfAsync(Enrolment enrolment, Guid itemId, CancellationToken ct) =>
        (await db.Set<CourseVersion>().AsNoTracking().SingleAsync(v => v.Id == enrolment.VersionId, ct)).Items.SingleOrDefault(i => i.Id == itemId && i.Kind == ItemKind.Package) ?? throw new NotFoundException("Item");

    public async Task<object> PlayAsync(Guid enrolmentId, Guid itemId, CancellationToken ct)
    {
        var enrolment = await MineAsync(enrolmentId, ct);
        var course = await db.Set<Course>().AsNoTracking().SingleAsync(c => c.Id == enrolment.CourseId, ct);
        if (enrolment.StartedAt is null && (await MissingAsync(course, enrolment.AssignmentId, enrolment.EmploymentId, ct)).Count > 0)
            throw new DomainException("training.needs", "Another training has to be finished first.");
        return await packages.PlayAsync((await ItemOfAsync(enrolment, itemId, ct)).FileId!.Value, enrolmentId, itemId, ct);
    }

    /// <summary>What a package says about the learner. When the training is over, nothing in it changes any more.</summary>
    public async Task KeepAsync(Guid enrolmentId, Guid itemId, PackageReport report, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"learn:{Me}", ct);
        var enrolment = await MineAsync(enrolmentId, ct);
        if (enrolment is { State: EnrolmentState.Open, StartedAt: not null })
            await packages.KeepAsync(enrolmentId, await ItemOfAsync(enrolment, itemId, ct), report, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<ItemProgress> ReportAsync(Guid enrolmentId, Guid itemId, ReportBody body, CancellationToken ct)
    {
        var me = Me;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.HoldAsync($"learn:{me}", ct);
        var enrolment = await MineAsync(enrolmentId, ct);
        var version = await db.Set<CourseVersion>().AsNoTracking().SingleAsync(v => v.Id == enrolment.VersionId, ct);
        var item = version.Items.SingleOrDefault(i => i.Id == itemId) ?? throw new NotFoundException("Item");
        var progress = await db.Set<ItemProgress>().SingleOrDefaultAsync(p => p.EnrolmentId == enrolmentId && p.ItemId == itemId, ct);
        if (enrolment.StartedAt is null)
        {
            var course = await db.Set<Course>().AsNoTracking().SingleAsync(c => c.Id == enrolment.CourseId, ct);
            if ((await MissingAsync(course, enrolment.AssignmentId, me, ct)).Count > 0)
                throw new DomainException("training.needs", "Another training has to be finished first.");
            enrolment.StartedAt = calendar.Now;
        }
        if (progress is null)
            db.Add(progress = new ItemProgress(enrolmentId, me, itemId));
        var last = await db.Set<ItemProgress>().Where(p => p.EmploymentId == me).MaxAsync(p => (DateTimeOffset?)p.LastAt, ct);
        if (body.IsDone && progress.DoneAt is null)
        {
            if (item.Kind == ItemKind.Question && !(body.Picked ?? []).Distinct().Order().SequenceEqual(item.Right!))
                throw new DomainException("training.not_right", "That is not right yet. Think again, or look at the part before.");
            if (item.Kind == ItemKind.Package && !await packages.IsDoneAsync(enrolmentId, item, ct))
                throw new DomainException("training.package_open", "The package does not say yet that it is finished. Go through all its parts first.");
        }
        var isMedia = item.FileId is { } file && FileStore.IsMedia(await db.Set<StoredFile>().Where(f => f.Id == file).Select(f => f.ContentType).SingleAsync(ct));
        progress.Report(item, isMedia, body.Seconds, body.Place, body.IsDone, last, calendar.Now);
        await db.SaveChangesAsync(ct);
        if (body.IsDone && enrolment is { State: EnrolmentState.Open, LearntAt: null })
        {
            var done = await db.Set<ItemProgress>().Where(p => p.EnrolmentId == enrolmentId && p.DoneAt != null).Select(p => p.ItemId).ToListAsync(ct);
            if (version.Items.Where(i => i.IsRequired).All(i => done.Contains(i.Id)))
            {
                enrolment.LearntAt = calendar.Now;
                await FinishAsync(enrolment, ct);
                await db.SaveChangesAsync(ct);
            }
        }
        await transaction.CommitAsync(ct);
        return progress;
    }

    /// <summary>The exams that belong to the training and that somebody can take at all.</summary>
    public async Task<List<Guid>> RequiredExamsAsync(Guid courseId, CancellationToken ct) => await db.Set<Exam>()
        .Where(x => x.CourseId == courseId && x.IsRequired && !x.IsRetired && db.Set<ExamVersion>().Any(v => v.ExamId == x.Id && v.State == VersionState.Published)).Select(x => x.Id).ToListAsync(ct);

    /// <summary>Closes the training when the content and every required exam are done, and writes the certificate. The caller saves.</summary>
    public async Task FinishAsync(Enrolment enrolment, CancellationToken ct)
    {
        if (enrolment.State != EnrolmentState.Open || enrolment.LearntAt is null)
            return;
        var required = await RequiredExamsAsync(enrolment.CourseId, ct);
        // Those of this moment may not be saved yet, so they are read where the changes are.
        await db.Set<Attempt>().Where(a => a.EnrolmentId == enrolment.Id).LoadAsync(ct);
        var passed = db.Set<Attempt>().Local.Where(a => a.EnrolmentId == enrolment.Id && a.IsPassed == true && a.StartedAt >= enrolment.LearntAt).ToList(); // what was passed before the content was new does not count
        if (required.Any(x => passed.All(a => a.ExamId != x)))
            return;
        var (today, course) = (calendar.Today, await db.Set<Course>().AsNoTracking().SingleAsync(c => c.Id == enrolment.CourseId, ct));
        (enrolment.State, enrolment.DoneAt, enrolment.DoneOn) = (EnrolmentState.Done, calendar.Now, today);
        enrolment.ValidUntil = course.Data.ValidMonths is { } months ? today.AddMonths(months).AddDays(-1) : null;
        if (!course.Data.GivesCertificate)
            return;
        var holder = (await employees.NamesAsync([enrolment.EmploymentId], ct))[enrolment.EmploymentId];
        // With several exams the average of the best results stands on it.
        decimal? percent = passed.Count == 0 ? null : Math.Round(passed.GroupBy(a => a.ExamId).Average(g => g.Max(a => a.Percent!.Value)), 1, MidpointRounding.AwayFromZero);
        var certificate = new Certificate(Certificate.NewNumber(), enrolment.Id, enrolment.EmploymentId, course.Id, holder, course.Data.Title, course.Data.TitleBn, percent, today, enrolment.ValidUntil,
            course.Data.MustRelease ? CertificateState.Waiting : CertificateState.Valid);
        db.Add(certificate);
        if (certificate.State == CertificateState.Valid)
            await TellAsync(certificate, ct);
    }

    public async Task ReleaseAsync(Guid id, CancellationToken ct)
    {
        user.RequireRole(Roles.Training, Roles.HrAdmin, Roles.HrHead);
        var certificate = await db.Set<Certificate>().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Certificate");
        if (certificate.State != CertificateState.Waiting)
            throw new ConflictException("This certificate does not wait for a release.");
        if (certificate.EmploymentId == user.EmploymentId)
            throw new ForbiddenException("Somebody else has to do this for your own certificate.");
        (certificate.State, certificate.IssuedOn) = (CertificateState.Valid, calendar.Today);
        await TellAsync(certificate, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task RevokeAsync(Guid id, string? reason, CancellationToken ct)
    {
        user.RequireRole(Roles.Training, Roles.HrAdmin, Roles.HrHead);
        var certificate = await db.Set<Certificate>().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Certificate");
        if (certificate.State == CertificateState.Revoked)
            throw new ConflictException("This certificate is revoked already.");
        (certificate.State, certificate.Reason) = (CertificateState.Revoked, Words.Text(reason, 200));
        await db.SaveChangesAsync(ct);
    }

    public async Task SayAsync(Guid enrolmentId, OpinionBody body, CancellationToken ct)
    {
        var enrolment = await MineAsync(enrolmentId, ct);
        if (enrolment.State != EnrolmentState.Done || body.Stars is < 1 or > 5)
            throw new DomainException("training.opinion", "Give 1 to 5 stars after you have finished.");
        (enrolment.Stars, enrolment.Opinion) = (body.Stars, Words.Optional(body.Text, 200));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The manager says whether the training changed something at work.</summary>
    public async Task JudgeAsync(Guid enrolmentId, OpinionBody body, CancellationToken ct)
    {
        var enrolment = await db.Set<Enrolment>().SingleOrDefaultAsync(e => e.Id == enrolmentId, ct) ?? throw new NotFoundException("Training");
        if (user.EmploymentId is not { } me || !(await employees.TeamAsync(me, ct)).Contains(enrolment.EmploymentId))
            throw new NotFoundException("Training");
        if (enrolment.State != EnrolmentState.Done || body.Stars is < 1 or > 5)
            throw new DomainException("training.opinion", "Give 1 to 5 stars after you have finished.");
        (enrolment.Effect, enrolment.EffectNote) = (body.Stars, Words.Optional(body.Text, 200));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A trainer moves the last day, or takes the training off somebody.</summary>
    public async Task ChangeAsync(Guid enrolmentId, DateOnly? due, bool cancel, CancellationToken ct)
    {
        user.RequireRole(Roles.Training, Roles.HrAdmin, Roles.HrHead);
        var enrolment = await db.Set<Enrolment>().SingleOrDefaultAsync(e => e.Id == enrolmentId, ct) ?? throw new NotFoundException("Training");
        if (enrolment.State != EnrolmentState.Open || (!cancel && (due is null || due < calendar.Today)))
            throw new DomainException("training.change", "Only an open training can change, and its last day must lie ahead.");
        if (cancel)
            enrolment.State = EnrolmentState.Cancelled;
        else
            (enrolment.Due, enrolment.RemindedOn) = (due, null);
        await db.SaveChangesAsync(ct);
    }

    public async Task<string?> GradeAsync(decimal? percent, CancellationToken ct) =>
        percent is { } p && (await assignments.SettingsAsync(ct)).Grades.Find(g => p >= g.From) is { } grade ? user.Language == "bn" ? grade.NameBn ?? grade.Name : grade.Name : null;

    private Task TellAsync(Certificate certificate, CancellationToken ct) =>
        notifications.SendAsync(new("CertificateReady", "", certificate.Title, $"/training/certificates/{certificate.Id}"), [certificate.EmploymentId], ct);
}
