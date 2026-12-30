using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Employees;

/// <summary>The face that colleagues see beside a name. A new picture is a new row, so that a browser never shows the old one.</summary>
public sealed class PersonPhoto(Guid personId, string contentType, byte[] content) : TenantEntity, INotAudited
{
    public const int MaxBytes = 512 * 1024;

    public Guid PersonId { get; private set; } = personId;
    public string ContentType { get; private set; } = contentType;
    public byte[] Content { get; private set; } = content;
}

internal static class PhotoEndpoints
{
    public static void MapPhotos(this IEndpointRouteBuilder employees)
    {
        // For everybody who may see that the person works here. Without a picture the answer is empty, not an error.
        employees.MapGet("/{id:guid}/photo", async (Guid id, EmployeeService service, HrmsDbContext db, HttpContext http, CancellationToken ct) =>
        {
            var personId = await service.Visible().Where(e => e.Id == id).Select(e => (Guid?)e.PersonId).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Employee");
            return await db.Set<PersonPhoto>().AsNoTracking().FirstOrDefaultAsync(p => p.PersonId == personId, ct) is { } photo ? Uploads.Send(http, "photo", photo.ContentType, photo.Content) : Results.NoContent();
        });

        employees.MapPost("/{id:guid}/photo", async (Guid id, IFormFile file, EmployeeService service, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var personId = await MineAsync(id, service, user, ct);
            using var memory = new MemoryStream();
            if (file.Length <= PersonPhoto.MaxBytes)
                await file.CopyToAsync(memory, ct);
            var type = DocumentText.PictureTypeOf(file.FileName, memory.ToArray()) ?? throw new DomainException("photo.file", "Choose a JPG or PNG picture of up to 500 KB.");
            db.RemoveRange(await db.Set<PersonPhoto>().Where(p => p.PersonId == personId).ToListAsync(ct));
            db.Add(new PersonPhoto(personId, type, memory.ToArray()));
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        }).DisableAntiforgery(); // signed in by a header, which no other site can send

        employees.MapDelete("/{id:guid}/photo", async (Guid id, EmployeeService service, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var personId = await MineAsync(id, service, user, ct);
            db.RemoveRange(await db.Set<PersonPhoto>().Where(p => p.PersonId == personId).ToListAsync(ct));
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });
    }

    /// <summary>HR changes the picture of anybody, and everybody their own.</summary>
    private static async Task<Guid> MineAsync(Guid id, EmployeeService service, ICurrentUser user, CancellationToken ct)
    {
        var personId = (await service.LoadPrivateAsync(id, ct)).PersonId;
        if (user.EmploymentId != id)
            await service.RequireEntryAsync(id, ct);
        return personId;
    }
}
