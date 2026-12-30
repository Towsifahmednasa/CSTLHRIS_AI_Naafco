using System.ComponentModel;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Assets;

internal sealed class AssetsModel : IModuleModel
{
    private const string Schema = "asset";

    public void Configure(ModelBuilder model)
    {
        model.Entity<AssetCategory>(c =>
        {
            c.ToTable("Category", Schema);
            c.Property(x => x.Data).IsJson(-1);
        });
        model.Entity<Asset>(a =>
        {
            a.ToTable("Asset", Schema);
            a.HasIndex(x => new { x.TenantId, x.Tag }).IsUnique();
            a.HasIndex(x => new { x.TenantId, x.State });
            a.HasIndex(x => new { x.TenantId, x.HolderId });
            a.Property(x => x.Tag).HasMaxLength(40);
            a.Property(x => x.Price).HasPrecision(18, 2);
            a.Property(x => x.More).IsJson();
            a.Property(x => x.Note).HasMaxLength(1000);
            a.Property(x => x.EndedWhy).HasMaxLength(500);
            a.HasOne<AssetCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Handover>(h =>
        {
            h.ToTable("Handover", Schema);
            // Nobody can have what somebody else has.
            h.HasIndex(x => new { x.TenantId, x.AssetId }).IsUnique().HasFilter("[ReturnedOn] IS NULL");
            h.HasIndex(x => new { x.TenantId, x.EmploymentId });
            h.Property(x => x.GivenNote).HasMaxLength(1000);
            h.Property(x => x.ReturnedNote).HasMaxLength(1000);
            h.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<AssetReport>(r =>
        {
            r.ToTable("Report", Schema);
            r.HasIndex(x => new { x.TenantId, x.AssetId });
            r.HasIndex(x => new { x.TenantId, x.EmploymentId });
            r.Property(x => x.Text).HasMaxLength(2000);
            r.Property(x => x.Answer).HasMaxLength(1000);
            r.Property(x => x.ToPay).HasPrecision(18, 2);
            r.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ServiceVisit>(s =>
        {
            s.ToTable("Service", Schema);
            s.HasIndex(x => new { x.TenantId, x.AssetId });
            s.Property(x => x.Text).HasMaxLength(1000);
            s.Property(x => x.Result).HasMaxLength(1000);
            s.Property(x => x.Cost).HasPrecision(18, 2);
            s.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<AssetWish>(w =>
        {
            w.ToTable("Request", Schema);
            w.HasIndex(x => new { x.TenantId, x.EmploymentId });
            w.HasIndex(x => new { x.TenantId, x.State });
            w.Property(x => x.Reason).HasMaxLength(1000);
            w.HasOne<AssetCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<AssetFile>(f =>
        {
            f.ToTable("File", Schema);
            f.HasIndex(x => new { x.TenantId, x.AssetId });
            f.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public static class AssetsModule
{
    public static IServiceCollection AddAssets(this IServiceCollection services) => services.AddSingleton<IModuleModel, AssetsModel>()
        .AddScoped<AssetService>()
        .AddScoped<AssetImport>()
        .AddScoped<IApprovedChangeHandler>(p => new LazyHandler<AssetService>(p, AssetService.WishType))
        .AddScoped<IBackgroundWork>(p => p.GetRequiredService<AssetService>())
        .AddScoped<IClearance>(p => p.GetRequiredService<AssetService>())
        .AddScoped<IOpenMatters, DueThings>()
        .AddScoped<IAssistantTools, AssetTools>();

    public static void MapAssets(this IEndpointRouteBuilder api) => api.MapGroup("/assets").WithTags("Assets").MapAll();
}

internal sealed class AssetTools(HrmsDbContext db, ICurrentUser user, AssetService service) : IAssistantTools
{
    private readonly List<AssistantForm> _forms = [];

    public IReadOnlyList<AssistantForm> Forms => _forms;

    public IEnumerable<AssistantTool> Tools =>
    [
        new("get_my_assets", "The things of the company that the person asking has, with number, since when and until when, and whether they still have to confirm them.", Mine),
        new("prepare_asset_request", "Fills in the form to ask for a device or another thing to work with. It sends nothing.", Prepare),
    ];

    private async Task<object> Mine(CancellationToken ct = default) => user.EmploymentId is not { } me ? "This account is not linked to an employee."
        : await (from h in db.Set<Handover>() join a in db.Set<Asset>() on h.AssetId equals a.Id where h.EmploymentId == me && h.ReturnedOn == null orderby h.GivenOn select new { a.Tag, a.Name, a.Serial, State = a.State.ToString(), Since = h.GivenOn, h.DueBack, MustConfirm = h.ConfirmedAt == null }).ToListAsync(ct);

    private async Task<object> Prepare([Description("What is needed, such as laptop.")] string what, [Description("Why, in the words of the person.")] string reason, CancellationToken ct = default)
    {
        var categories = (await service.CategoriesAsync(ct)).Where(c => c.Value is { CanBeAsked: true, IsRetired: false }).ToList();
        var id = categories.Where(c => c.Value.Name.Contains(what.Trim(), StringComparison.OrdinalIgnoreCase) || c.Value.NameBn?.Contains(what.Trim()) == true).Select(c => (Guid?)c.Key).FirstOrDefault();
        _forms.Clear(); // the newest wish counts
        _forms.Add(new("asset", $"/assets?new=1&reason={Uri.EscapeDataString(Words.Cut(reason, 1000))}{(id is null ? "" : "&kind=" + id)}"));
        return new { Result = "The form is filled in and shown below the answer. Nothing was sent: the person must open it, check it and send it.", CanBeAskedFor = categories.Select(c => c.Value.In(service.IsBangla)) };
    }
}
