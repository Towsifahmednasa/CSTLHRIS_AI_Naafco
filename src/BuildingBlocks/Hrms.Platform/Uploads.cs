using Microsoft.AspNetCore.Http;

namespace Hrms.Platform;

public sealed record Upload(string Name, string ContentType, byte[] Content);

public static class Uploads
{
    public const int MaxBytes = 5 * 1024 * 1024;

    /// <summary>A PDF, a Word document, a text or a picture whose content is what its name says.</summary>
    public static async Task<Upload> ReadAsync(IFormFile file, CancellationToken ct, int maxBytes = MaxBytes, bool workbooks = false)
    {
        using var memory = new MemoryStream();
        if (file.Length <= maxBytes)
            await file.CopyToAsync(memory, ct);
        return Check(file.FileName, memory.ToArray(), maxBytes, workbooks) ?? throw new DomainException("upload.file", $"Choose a PDF, Word, text, JPG or PNG file of up to {maxBytes / 1024 / 1024} MB.");
    }

    /// <summary>The same for a file that came another way. Null when it cannot be taken.</summary>
    public static Upload? Check(string fileName, byte[] content, int maxBytes = MaxBytes, bool workbooks = false)
    {
        var name = Path.GetFileName(fileName);
        return content.Length > 0 && content.Length <= maxBytes && name.Length <= 200
            && (DocumentText.PictureTypeOf(name, content) ?? DocumentText.TypeOf(name, content) ?? (workbooks && Excel.IsWorkbook(name, content) ? Excel.ContentType : null)) is { } type ? new(name, type, content) : null;
    }

    /// <summary>The browser must take the file for what we say it is.</summary>
    public static IResult Send(HttpContext http, string name, string contentType, byte[] content)
    {
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(content, contentType, name);
    }
}
