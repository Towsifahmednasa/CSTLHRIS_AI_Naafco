using Hrms.Platform;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;

namespace Hrms.WebApi;

internal static class UploadScan
{
    /// <summary>
    /// Every file that comes in, wherever it goes, is looked at before any part of the program reads it. When the scanner is set up but does not
    /// answer, nothing is taken: a file that nobody has looked at must not slip through.
    /// </summary>
    public static void UseUploadScan(this WebApplication app) => app.Use(async (context, next) =>
    {
        var scanner = context.RequestServices.GetRequiredService<IVirusScanner>();
        if (!scanner.IsOn || context.GetEndpoint() is not { } endpoint || context.Request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) != true)
        {
            await next(context);
            return;
        }
        var options = new FormOptions();
        if (endpoint.Metadata.GetMetadata<IFormOptionsMetadata>()?.MultipartBodyLengthLimit is { } most)
            options.MultipartBodyLengthLimit = most;
        var form = await context.Request.ReadFormAsync(options, context.RequestAborted);
        foreach (var file in form.Files)
        {
            string? found;
            try
            {
                await using var content = file.OpenReadStream();
                found = await scanner.FindAsync(content, context.RequestAborted);
            }
            catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or OperationCanceledException && !context.RequestAborted.IsCancellationRequested)
            {
                app.Logger.LogError(e, "The virus scanner gave no answer.");
                throw new DomainException("upload.not_scanned", "The virus scanner gives no answer, so no file can be taken now. Please tell your administrator.");
            }
            if (found is not null)
            {
                app.Logger.LogWarning("An upload to {Path} was refused: {Virus}.", context.Request.Path, found);
                throw new DomainException("upload.virus", "The virus scanner found something harmful in this file. It was not taken.");
            }
        }
        await next(context);
    });
}
