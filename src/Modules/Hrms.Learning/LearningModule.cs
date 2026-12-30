using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Learning;

internal sealed class LearningModel : IModuleModel
{
    private const string Schema = "training";

    public void Configure(ModelBuilder model)
    {
        model.Entity<TrainingSettings>(s =>
        {
            s.ToTable("Settings", Schema);
            s.HasIndex(x => x.TenantId).IsUnique();
            s.Property(x => x.Data).IsJson();
        });
        model.Entity<Course>(c =>
        {
            c.ToTable("Course", Schema);
            c.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            c.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<LearningPath>(p =>
        {
            p.ToTable("Path", Schema);
            p.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<CourseVersion>(v =>
        {
            v.ToTable("CourseVersion", Schema);
            v.HasIndex(x => new { x.TenantId, x.CourseId, x.Number }).IsUnique();
            v.Property(x => x.Sections).IsJson(-1);
            v.Property(x => x.Note).HasMaxLength(1000);
            v.Ignore(x => x.Items);
            v.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<StoredFile>(f =>
        {
            f.ToTable("File", Schema);
            f.HasIndex(x => new { x.TenantId, x.AnswerOf });
        });
        model.Entity<FileChunk>(c =>
        {
            c.ToTable("FileChunk", Schema);
            c.HasIndex(x => new { x.TenantId, x.FileId, x.Order }).IsUnique();
            c.HasOne<StoredFile>().WithMany().HasForeignKey(x => x.FileId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<CourseAssignment>(a =>
        {
            a.ToTable("Assignment", Schema);
            a.HasIndex(x => new { x.TenantId, x.IsEnded });
            a.Property(x => x.Audience).IsJson(-1);
            a.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
            a.HasOne<LearningPath>().WithMany().HasForeignKey(x => x.PathId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Enrolment>(e =>
        {
            e.ToTable("Enrolment", Schema);
            // One person cannot have the same training twice at the same time.
            e.HasIndex(x => new { x.TenantId, x.CourseId, x.EmploymentId }).IsUnique().HasFilter("[State] = 'Open'").HasDatabaseName("UX_Enrolment_OneOpen");
            e.HasIndex(x => new { x.TenantId, x.EmploymentId, x.State });
            e.HasIndex(x => new { x.TenantId, x.CourseId, x.State });
            e.HasIndex(x => new { x.TenantId, x.AssignmentId });
            e.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CourseVersion>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ItemProgress>(p =>
        {
            p.ToTable("Progress", Schema);
            p.HasIndex(x => new { x.TenantId, x.EnrolmentId, x.ItemId }).IsUnique();
            p.HasIndex(x => new { x.TenantId, x.EmploymentId, x.LastAt });
            p.HasOne<Enrolment>().WithMany().HasForeignKey(x => x.EnrolmentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Package>(p =>
        {
            p.ToTable("Package", Schema);
            p.HasIndex(x => new { x.TenantId, x.FileId }).IsUnique();
            p.Property(x => x.Units).IsJson(-1);
            p.HasOne<StoredFile>().WithMany().HasForeignKey(x => x.FileId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<PackagePart>(p =>
        {
            p.ToTable("PackagePart", Schema);
            p.Property(x => x.Path).HasMaxLength(400);
            p.HasIndex(x => new { x.TenantId, x.PackageId, x.Path }).IsUnique();
            p.HasOne<Package>().WithMany().HasForeignKey(x => x.PackageId).OnDelete(DeleteBehavior.Restrict);
            p.HasOne<StoredFile>().WithMany().HasForeignKey(x => x.FileId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<PackageState>(p =>
        {
            p.ToTable("PackageState", Schema);
            p.Property(x => x.Data).HasMaxLength(-1);
            p.Property(x => x.Score).HasPrecision(9, 2);
            p.HasIndex(x => new { x.TenantId, x.EnrolmentId, x.ItemId, x.UnitId }).IsUnique();
            p.HasOne<Enrolment>().WithMany().HasForeignKey(x => x.EnrolmentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ClassSession>(s =>
        {
            s.ToTable("Class", Schema);
            s.HasIndex(x => new { x.TenantId, x.CourseId, x.Starts });
            s.HasIndex(x => new { x.TenantId, x.Starts });
            s.Property(x => x.Link).HasMaxLength(500);
            s.Property(x => x.Bring).HasMaxLength(1000);
            s.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ClassSeat>(s =>
        {
            s.ToTable("ClassSeat", Schema);
            s.HasIndex(x => new { x.TenantId, x.SessionId, x.EmploymentId }).IsUnique();
            s.HasIndex(x => new { x.TenantId, x.EmploymentId });
            s.HasOne<ClassSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Certificate>(c =>
        {
            c.ToTable("Certificate", Schema);
            c.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
            c.HasIndex(x => new { x.TenantId, x.EmploymentId });
            c.Property(x => x.Percent).HasPrecision(5, 1);
            c.HasOne<Enrolment>().WithMany().HasForeignKey(x => x.EnrolmentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<CertificateCheck>(c =>
        {
            c.ToTable("CertificateCheck", Schema);
            c.HasIndex(x => new { x.TenantId, x.CertificateId });
        });
        model.Entity<QuestionBank>(b =>
        {
            b.ToTable("QuestionBank", Schema);
            b.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
        });
        model.Entity<Question>(q =>
        {
            q.ToTable("Question", Schema);
            q.HasIndex(x => new { x.TenantId, x.BankId });
            q.Property(x => x.Data).IsJson(-1);
            q.HasOne<QuestionBank>().WithMany().HasForeignKey(x => x.BankId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Exam>(x =>
        {
            x.ToTable("Exam", Schema);
            x.HasIndex(e => new { e.TenantId, e.Code }).IsUnique();
            x.HasOne<Course>().WithMany().HasForeignKey(e => e.CourseId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ExamVersion>(v =>
        {
            v.ToTable("ExamVersion", Schema);
            v.HasIndex(x => new { x.TenantId, x.ExamId, x.Number }).IsUnique();
            v.Property(x => x.Rules).IsJson(-1);
            v.Property(x => x.Sections).IsJson(-1);
            v.Property(x => x.Questions).IsJson(-1);
            v.HasOne<Exam>().WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ExamSchedule>(s =>
        {
            s.ToTable("ExamSchedule", Schema);
            s.HasIndex(x => new { x.TenantId, x.ExamId });
            s.Property(x => x.Audience!).IsJson(-1);
            s.Property(x => x.Extra).IsJson(-1);
            s.HasOne<Exam>().WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Attempt>(a =>
        {
            a.ToTable("Attempt", Schema);
            a.HasIndex(x => new { x.TenantId, x.EmploymentId, x.ExamId });
            a.HasIndex(x => new { x.TenantId, x.ExamId, x.State });
            a.HasIndex(x => new { x.TenantId, x.State, x.EndsAt });
            a.HasIndex(x => new { x.TenantId, x.EnrolmentId });
            a.Property(x => x.Asked).IsJson(-1);
            a.Property(x => x.Marks).IsJson(-1);
            a.Property(x => x.Score).HasPrecision(9, 2);
            a.Property(x => x.Percent).HasPrecision(5, 1);
            a.HasOne<ExamVersion>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Restrict);
            a.HasOne<ExamSchedule>().WithMany().HasForeignKey(x => x.ScheduleId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<AttemptAnswers>(a =>
        {
            a.ToTable("AttemptAnswers", Schema);
            a.HasIndex(x => new { x.TenantId, x.AttemptId }).IsUnique();
            a.Property(x => x.Answers).IsJson(-1);
            a.HasOne<Attempt>().WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public static class LearningModule
{
    public static IServiceCollection AddLearning(this IServiceCollection services)
    {
        services.AddDataProtection();
        return services.AddSingleton<IModuleModel, LearningModel>()
            .AddScoped<FileStore>()
            .AddScoped<PackageService>()
            .AddScoped<ITrainingHints, TrainingHints>()
            .AddScoped<ITrainingFigures, TrainingFigures>()
            .AddScoped<AssignmentService>()
            .AddScoped<CourseService>()
            .AddScoped<LearnService>()
            .AddScoped<ExamService>()
            .AddScoped<ClassService>()
            .AddScoped<IBackgroundWork>(p => p.GetRequiredService<ClassService>())
            .AddScoped<IApprovedChangeHandler>(p => new LazyHandler<CourseService>(p, CourseService.ContentType))
            .AddScoped<IApprovedChangeHandler>(p => new LazyHandler<ExamService>(p, ExamService.ExamType))
            .AddScoped<IBackgroundWork>(p => p.GetRequiredService<AssignmentService>())
            .AddScoped<IBackgroundWork>(p => p.GetRequiredService<ExamService>())
            .AddScoped<IOpenMatters, DueTrainings>()
            .AddScoped<ISearch, CourseSearch>()
            .AddScoped<IAssistantTools, TrainingTools>();
    }

    public static void MapLearning(this IEndpointRouteBuilder api)
    {
        var training = api.MapGroup("/training").WithTags("Training");
        training.MapCourses();
        training.MapLearn();
        training.MapClasses();
        training.MapReports();
        var exams = api.MapGroup("/exams").WithTags("Exams");
        exams.MapExamSetup();
        exams.MapAttempts();
    }

    /// <summary>The caller opens the group to everybody, finds the company in the address and limits how often it may be called.</summary>
    public static void MapTrainingForAnyone(this RouteGroupBuilder open) => open.MapPublic();

    internal static async Task<object> Done(Guid id, Task work)
    {
        await work;
        return new { Id = id };
    }

    internal static async Task<IResult> Added(Task<Guid> work) => Results.Json(new { Id = await work }, statusCode: StatusCodes.Status201Created);
    internal static async Task<IResult> Sent(Task<Guid> work) => Results.Accepted(value: new { RequestId = await work });
}
