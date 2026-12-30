using System.Collections.Concurrent;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Administration;

public sealed record CompanyData(string? Name, string? NameBn, string? Address, string? AddressBn, string? Phone, string? Email, string? Website, string? RegistrationNo, string? TaxNo)
{
    public static readonly CompanyData Empty = new(null, null, null, null, null, null, null, null, null);

    public CompanyData Checked()
    {
        if (!string.IsNullOrWhiteSpace(Website) && !Words.IsWebAddress(Website.Trim()))
            throw new DomainException("company.website", "The website begins with https:// or http://.");
        if (!string.IsNullOrWhiteSpace(Email) && !System.Net.Mail.MailAddress.TryCreate(Email.Trim(), out _))
            throw new DomainException("email.invalid", "This is not an email address.");
        return new(Words.Optional(Name), Words.Optional(NameBn), Words.Optional(Address, 500), Words.Optional(AddressBn, 500), Words.Optional(Phone, 50), Words.Optional(Email), Words.Optional(Website), Words.Optional(RegistrationNo, 50), Words.Optional(TaxNo, 50));
    }
}

/// <summary>What the company says about itself, and which parts of the program it uses.</summary>
public sealed class CompanyProfile : TenantEntity
{
    public CompanyData Data { get; internal set; } = CompanyData.Empty;

    [AuditedList]
    public List<string> OffAreas { get; private set; } = [];

    /// <summary>The steps of the setup that a person has marked as done.</summary>
    public List<SetupMark> SetupMarks { get; private set; } = [];

    public void Mark(string key, SetupMark? mark) => SetupMarks = [.. SetupMarks.Where(m => m.Key != key), .. mark is null ? [] : new[] { mark }];

    public void SwitchOff(IReadOnlyCollection<string> areas) => OffAreas = areas.All(a => Areas.Find(a)?.CanBeOff == true)
        ? areas.Distinct().Order(StringComparer.Ordinal).ToList() : throw new DomainException("company.area", "This part cannot be switched off.");
}

public sealed class CompanyLogo(string contentType, byte[] content) : TenantEntity, INotAudited
{
    public string ContentType { get; private set; } = contentType;
    public byte[] Content { get; private set; } = content;
}

/// <summary>Every request asks which parts are on, so the answer is kept for some seconds. Other servers follow within that time.</summary>
internal sealed class CompanyMemory
{
    public static readonly TimeSpan Time = TimeSpan.FromSeconds(20);
    public ConcurrentDictionary<string, (DateTimeOffset Until, IReadOnlySet<string> Off)> Off { get; } = new();
}

internal sealed class Company(HrmsDbContext db, ICurrentUser user, TenantCatalog tenants, TimeProvider clock, CompanyMemory memory) : ICompany
{
    public async Task<CompanyInfo> InfoAsync(CancellationToken ct)
    {
        var d = (await db.Set<CompanyProfile>().AsNoTracking().SingleOrDefaultAsync(ct))?.Data ?? CompanyData.Empty;
        return new(d.Name ?? tenants.Get(user.TenantId).Name, d.NameBn, d.Address, d.AddressBn, d.Phone, d.Email, d.Website, d.RegistrationNo, d.TaxNo);
    }

    public async Task<IReadOnlySet<string>> OffAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (memory.Off.TryGetValue(user.TenantId, out var known) && known.Until > now)
            return known.Off;
        var off = (await db.Set<CompanyProfile>().AsNoTracking().SingleOrDefaultAsync(ct))?.OffAreas.ToHashSet() ?? [];
        memory.Off[user.TenantId] = (now + CompanyMemory.Time, off);
        return off;
    }

    public async Task<(string ContentType, byte[] Content)?> LogoAsync(CancellationToken ct) =>
        await db.Set<CompanyLogo>().AsNoTracking().FirstOrDefaultAsync(ct) is { } logo ? (logo.ContentType, logo.Content) : null;

    public async Task<CompanyProfile> ProfileAsync(CancellationToken ct)
    {
        user.RequireRole(Roles.Administrator);
        var profile = await db.Set<CompanyProfile>().SingleOrDefaultAsync(ct);
        if (profile is null)
            db.Add(profile = new CompanyProfile());
        return profile;
    }

    public async Task SaveAsync(CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        memory.Off.TryRemove(user.TenantId, out _);
    }
}

public sealed record AreasBody(List<string> Off);

internal static class CompanyEndpoints
{
    private const int MaxLogo = 512 * 1024;

    public static void MapCompany(this IEndpointRouteBuilder api)
    {
        var company = api.MapGroup("/company").WithTags("Company");

        // Everybody: it stands at the head of letters and payslips.
        company.MapGet("/", async (ICompany service, HrmsDbContext db, CancellationToken ct) =>
            new { Info = await service.InfoAsync(ct), LogoId = await db.Set<CompanyLogo>().Select(l => (Guid?)l.Id).FirstOrDefaultAsync(ct) });

        company.MapGet("/logo", async (HrmsDbContext db, HttpContext http, CancellationToken ct) =>
            await db.Set<CompanyLogo>().AsNoTracking().FirstOrDefaultAsync(ct) is { } logo ? Uploads.Send(http, "logo", logo.ContentType, logo.Content) : throw new NotFoundException("Logo"));

        company.MapGet("/setup", async (Company service, HrmsDbContext db, ICurrentUser user, TenantCatalog tenants, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            var (profile, tenant) = (await db.Set<CompanyProfile>().AsNoTracking().SingleOrDefaultAsync(ct), tenants.Get(user.TenantId));
            return new
            {
                Data = profile?.Data ?? CompanyData.Empty, Off = profile?.OffAreas ?? [], CanBeOff = Areas.All.Where(a => a.CanBeOff).Select(a => a.Key),
                // Set by whoever runs the installation.
                Code = user.TenantId, tenant.Name, tenant.TimeZone, tenant.Address,
            };
        });

        company.MapPut("/setup", async (CompanyData body, Company service, CancellationToken ct) =>
        {
            var profile = await service.ProfileAsync(ct);
            profile.Data = body.Checked();
            await service.SaveAsync(ct);
            return new { profile.Id };
        });

        company.MapPut("/areas", async (AreasBody body, Company service, CancellationToken ct) =>
        {
            var profile = await service.ProfileAsync(ct);
            profile.SwitchOff(body.Off ?? []);
            await service.SaveAsync(ct);
            return new { profile.Id };
        });

        company.MapPost("/logo", async (IFormFile file, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            using var memory = new MemoryStream();
            if (file.Length <= MaxLogo)
                await file.CopyToAsync(memory, ct);
            var type = DocumentText.PictureTypeOf(file.FileName, memory.ToArray()) ?? throw new DomainException("company.logo", "Choose a JPG or PNG picture of up to 500 KB.");
            db.RemoveRange(await db.Set<CompanyLogo>().ToListAsync(ct));
            db.Add(new CompanyLogo(type, memory.ToArray()));
            await db.SaveChangesAsync(ct);
            return new { Saved = true };
        }).DisableAntiforgery();

        company.MapDelete("/logo", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.Administrator);
            db.RemoveRange(await db.Set<CompanyLogo>().ToListAsync(ct));
            await db.SaveChangesAsync(ct);
            return new { Saved = true };
        });
    }
}
