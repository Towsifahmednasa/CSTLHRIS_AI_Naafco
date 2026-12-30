using System.ComponentModel;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Records;

internal sealed class RecordsModel : IModuleModel
{
    private const string Schema = "doc";

    public void Configure(ModelBuilder model)
    {
        model.Entity<CompanyDocument>(d =>
        {
            d.ToTable("Document", Schema);
            d.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<DocumentVersion>(v =>
        {
            v.ToTable("DocumentVersion", Schema);
            v.HasIndex(x => new { x.TenantId, x.DocumentId, x.Number }).IsUnique();
            v.Property(x => x.Note).HasMaxLength(500);
            v.HasOne<CompanyDocument>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<DocumentAccess>(a =>
        {
            a.ToTable("Access", Schema);
            a.HasIndex(x => new { x.TenantId, x.At });
            a.HasIndex(x => new { x.TenantId, x.EmploymentId, x.At });
        });
        model.Entity<LetterTemplate>(t =>
        {
            t.ToTable("LetterTemplate", Schema);
            t.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<Letter>(l =>
        {
            l.ToTable("Letter", Schema);
            l.HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("[Number] IS NOT NULL");
            l.HasIndex(x => new { x.TenantId, x.Code }).IsUnique().HasFilter("[Code] IS NOT NULL");
            l.HasIndex(x => new { x.TenantId, x.EmploymentId });
            l.HasIndex(x => new { x.TenantId, x.State });
            l.Property(x => x.Number).HasMaxLength(20);
            l.Property(x => x.Code).HasMaxLength(20);
            l.Property(x => x.Purpose).HasMaxLength(500);
            l.Property(x => x.Answer).HasMaxLength(1000);
            l.Property(x => x.DeclinedWhy).HasMaxLength(1000);
            l.Property(x => x.Text).HasMaxLength(-1);
            l.Property(x => x.Seal).HasMaxLength(64);
            l.Ignore(x => x.IsSealIntact);
            l.HasOne<LetterTemplate>().WithMany().HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<LegalHold>(h =>
        {
            h.ToTable("LegalHold", Schema);
            h.HasIndex(x => new { x.TenantId, x.EmploymentId }).IsUnique().HasFilter("[LiftedOn] IS NULL");
            h.Property(x => x.Reason).HasMaxLength(1000);
        });
        model.Entity<RetentionRule>(r =>
        {
            r.ToTable("RetentionRule", Schema);
            r.HasIndex(x => new { x.TenantId, x.Kind }).IsUnique();
            r.Property(x => x.Kind).HasMaxLength(40);
        });
        model.Entity<DataRequest>(r =>
        {
            r.ToTable("DataRequest", Schema);
            r.HasIndex(x => new { x.TenantId, x.State, x.Due });
            r.HasIndex(x => new { x.TenantId, x.EmploymentId });
            r.Property(x => x.Text).HasMaxLength(4000);
            r.Property(x => x.Answer).HasMaxLength(4000);
        });
        model.Entity<RetentionRun>().ToTable("RetentionRun", Schema);
    }
}

public static class RecordsModule
{
    public static IServiceCollection AddRecords(this IServiceCollection services) => services.AddSingleton<IModuleModel, RecordsModel>()
        .AddScoped<DocumentService>()
        .AddScoped<LetterService>()
        .AddScoped<RetentionService>()
        .AddScoped<ILegalHolds, LegalHolds>()
        .AddScoped<IRetention, OwnRetention>()
        .AddScoped<IAccessLog>(p => p.GetRequiredService<DocumentService>())
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<DocumentService>())
        .AddScoped<ISetupSteps, LetterChecks>()
        .AddScoped<IOpenMatters, DueDataRequests>()
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<LetterService>())
        .AddScoped<IAssistantTools, RecordTools>();

    public static void MapRecords(this IEndpointRouteBuilder api)
    {
        api.MapGroup("/documents").WithTags("Documents").MapDocuments();
        api.MapGroup("/documents/data-requests").WithTags("Data requests").MapDataRequests();
        api.MapGroup("/letters").WithTags("Letters").MapLetters();
        api.MapGroup("/retention").WithTags("Retention").MapRetention();
    }

    /// <summary>Checks a letter without signing in. The caller has set the company and limits how often.</summary>
    public static void MapLettersForAnyone(this RouteGroupBuilder open) => open.MapPublic();
}

internal sealed class RecordTools(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, DocumentService documents, LetterService letters, IServiceProvider services) : IAssistantTools
{
    private readonly List<AssistantForm> _forms = [];

    public IReadOnlyList<AssistantForm> Forms => _forms;

    public IEnumerable<AssistantTool> Tools =>
    [
        new("find_company_documents", "Forms, manuals and other papers of the company that the person may open. Titles only, not what is in them.", Find),
        new("get_my_letters", "The letters that the person got from the company or asked for, and those that wait for their signature.", Mine),
        new("prepare_letter_request", "Fills in the form to ask HR for a letter, such as a certificate of employment. It sends nothing.", Prepare),
        new("get_papers_ending", "For HR: papers of employees, such as a permit or a licence, that end in the next 90 days or have ended.", Ending),
    ];

    private async Task<object> Find([Description("Words from the title. Empty for all.")] string? words = null, CancellationToken ct = default) =>
        (await documents.ReadableAsync(ct)).Where(d => !d.Data.IsRetired && (string.IsNullOrWhiteSpace(words) || $"{d.Data.Title} {d.Data.TitleBn} {d.Data.Folder} {d.Data.About}".Contains(words.Trim(), StringComparison.OrdinalIgnoreCase)))
            .Take(40).Select(d => new { Title = d.Data.In(documents.IsBangla), d.Data.Folder, d.Data.About, Page = "/documents" });

    private async Task<object> Mine(CancellationToken ct = default)
    {
        if (user.EmploymentId is not { } me)
            return "This account is not linked to an employee.";
        var templates = await letters.TemplatesAsync(ct);
        return (await db.Set<Letter>().AsNoTracking().Where(l => l.EmploymentId == me && l.State != LetterState.Cancelled).OrderByDescending(l => l.Id).Take(30).ToListAsync(ct))
            .Select(l => new { Letter = templates[l.TemplateId].In(letters.IsBangla), l.Number, State = l.State.ToString(), AskedOn = DateOnly.FromDateTime(calendar.Local(l.AskedAt)), l.IssuedOn, WaitsForMySignature = l is { State: LetterState.Issued, Signature: SignatureState.Waiting } });
    }

    private async Task<object> Prepare([Description("Which letter, such as certificate of employment.")] string letter, [Description("What it is for, such as a bank or a visa. Empty when not said.")] string? purpose = null, CancellationToken ct = default)
    {
        var choices = (await letters.TemplatesAsync(ct)).Where(t => t.Value is { CanBeAsked: true, IsRetired: false }).ToList();
        var id = choices.Where(t => t.Value.Name.Contains(letter.Trim(), StringComparison.OrdinalIgnoreCase) || t.Value.NameBn?.Contains(letter.Trim()) == true).Select(t => (Guid?)t.Key).FirstOrDefault();
        _forms.Clear(); // the newest wish counts
        _forms.Add(new("letter", $"/documents?tab=letters&new=1{(id is null ? "" : "&template=" + id)}{(string.IsNullOrWhiteSpace(purpose) ? "" : "&purpose=" + Uri.EscapeDataString(Words.Cut(purpose, 500)))}"));
        return new { Result = "The form is filled in and shown below the answer. Nothing was sent: the person must open it, check it and send it.", Letters = choices.Select(t => t.Value.In(letters.IsBangla)) };
    }

    private async Task<object> Ending(CancellationToken ct = default)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        return await services.GetRequiredService<IEmployeePapers>().EndingAsync(calendar.Today.AddDays(90), ct);
    }
}
