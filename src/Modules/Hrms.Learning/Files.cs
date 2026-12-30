using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using ClosedXML.Excel;
using Hrms.Platform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Learning;

/// <summary>What a file looks like without the program that made it. Nothing in it is run, no macro and no formula.</summary>
public sealed record Preview(List<string> Pages, List<PreviewSheet> Sheets);
public sealed record PreviewSheet(string Name, List<List<string>> Rows, bool IsCut);

/// <summary>Keeps files in pieces in the database, so that they are in its backup and a video can be read from any place.</summary>
public sealed class FileStore(HrmsDbContext db, ICurrentUser user, IDataProtectionProvider protection)
{
    public const long MaxContent = 300L * 1024 * 1024;
    public const long MaxAnswer = 20L * 1024 * 1024;
    private const int MaxPreview = 30 * 1024 * 1024;

    private const string Sheet = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const string Slides = "application/vnd.openxmlformats-officedocument.presentationml.presentation";

    public static bool IsMedia(string type) => type.StartsWith("video/", StringComparison.Ordinal) || type.StartsWith("audio/", StringComparison.Ordinal);

    /// <summary>The type, when the name and the first bytes agree. Files with macros have names of their own and are not in the list.</summary>
    public static string? TypeOf(string name, ReadOnlySpan<byte> start) => DocumentText.PictureTypeOf(name, start) ?? DocumentText.TypeOf(name, start) ?? Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".xlsx" when IsZip(start) => Sheet,
        ".pptx" when IsZip(start) => Slides,
        ".doc" when IsOldOffice(start) => "application/msword",
        ".xls" when IsOldOffice(start) => "application/vnd.ms-excel",
        ".ppt" when IsOldOffice(start) => "application/vnd.ms-powerpoint",
        ".mp4" or ".m4v" when start.Length > 12 && start[4..8].SequenceEqual("ftyp"u8) => "video/mp4",
        ".webm" when start.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3]) => "video/webm",
        ".m4a" when start.Length > 12 && start[4..8].SequenceEqual("ftyp"u8) => "audio/mp4",
        ".mp3" when start.StartsWith("ID3"u8) || (start.Length > 2 && start[0] == 0xFF && (start[1] & 0xE0) == 0xE0) => "audio/mpeg",
        _ => null,
    };

    private static bool IsZip(ReadOnlySpan<byte> start) => start.StartsWith("PK\u0003\u0004"u8);
    private static bool IsOldOffice(ReadOnlySpan<byte> start) => start.StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0]);

    public async Task<StoredFile> SaveAsync(IFormFile file, Guid? answerOf, CancellationToken ct)
    {
        var name = Path.GetFileName(file.FileName);
        var isAnswer = answerOf is not null;
        await using var source = file.OpenReadStream();
        var buffer = new byte[FileChunk.Size];
        var read = await source.ReadAtLeastAsync(buffer, buffer.Length, false, ct);
        if (read == 0 || name.Length > 200 || file.Length > (isAnswer ? MaxAnswer : MaxContent) || TypeOf(name, buffer.AsSpan(0, read)) is not { } type || (isAnswer && IsMedia(type)))
            throw isAnswer ? new DomainException("training.answer_file", "Choose a PDF, Word, Excel, PowerPoint, text or picture file of up to 20 MB.")
                : new DomainException("training.file", "Choose a PDF, Word, Excel, PowerPoint, text, picture, MP4, WebM, MP3 or M4A file of up to 300 MB. Files with macros are not taken.");
        var stored = new StoredFile(name, type, file.Length, answerOf, user.DisplayName);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        db.Add(stored);
        await db.SaveChangesAsync(ct);
        for (var order = 0; read > 0; order++, read = await source.ReadAtLeastAsync(buffer, buffer.Length, false, ct))
        {
            var chunk = new FileChunk(stored.Id, order, buffer[..read]);
            db.Add(chunk);
            await db.SaveChangesAsync(ct);
            db.Entry(chunk).State = EntityState.Detached;
        }
        await transaction.CommitAsync(ct);
        return stored;
    }

    /// <summary>Keeps what comes out of another file. Null when there is more of it than is allowed. The caller has a transaction.</summary>
    internal async Task<StoredFile?> StoreAsync(string name, string contentType, long length, Stream source, long most, CancellationToken ct)
    {
        if (length > most)
            return null;
        var stored = new StoredFile(name, contentType, length, null, user.DisplayName);
        db.Add(stored);
        await db.SaveChangesAsync(ct);
        var (buffer, total) = (new byte[FileChunk.Size], 0L);
        for (var order = 0; await source.ReadAtLeastAsync(buffer, buffer.Length, false, ct) is var read and > 0; order++)
        {
            if ((total += read) > length)
                return null;
            var chunk = new FileChunk(stored.Id, order, buffer[..read]);
            db.Add(chunk);
            await db.SaveChangesAsync(ct);
            db.Entry(chunk).State = EntityState.Detached;
        }
        return total == length ? stored : null;
    }

    public async Task<StoredFile> GetAsync(Guid id, CancellationToken ct) => await db.Set<StoredFile>().AsNoTracking().SingleOrDefaultAsync(f => f.Id == id, ct) ?? throw new NotFoundException("File");

    public Stream Open(StoredFile file) => new ChunkStream(db, file.Id, file.Length);

    public async Task<byte[]> ReadAsync(StoredFile file, CancellationToken ct)
    {
        using var memory = new MemoryStream((int)file.Length);
        await using var stream = Open(file);
        await stream.CopyToAsync(memory, ct);
        return memory.ToArray();
    }

    // A player in the browser cannot send who is signed in, so its address holds a proof for one file and a few hours.

    private ITimeLimitedDataProtector Protector => protection.CreateProtector("Hrms.Learning.Files", user.TenantId).ToTimeLimitedDataProtector();

    public string Ticket(Guid fileId) => Protector.Protect(fileId.ToString(), TimeSpan.FromHours(6));

    public async Task<StoredFile> FromTicketAsync(string ticket, CancellationToken ct)
    {
        try
        {
            return await GetAsync(Guid.Parse(Protector.Unprotect(ticket)), ct);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            throw new NotFoundException("File");
        }
    }

    /// <summary>The words of a Word file or of slides, or the cells of a workbook. Null when it cannot be shown.</summary>
    public async Task<Preview?> PreviewAsync(StoredFile file, CancellationToken ct)
    {
        if (file.Length > MaxPreview || file.ContentType is not (DocumentText.Word or DocumentText.Plain or DocumentText.Pdf or Sheet or Slides))
            return null;
        var content = await ReadAsync(file, ct);
        try
        {
            return file.ContentType switch { Sheet => new([], Sheets(content)), Slides => new(SlideTexts(content), []), _ => new([.. DocumentText.Pages(file.ContentType, content, 300)], []) };
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null; // somebody else's file, which this program cannot read
        }
    }

    private static List<PreviewSheet> Sheets(byte[] content)
    {
        using var book = new XLWorkbook(new MemoryStream(content));
        return book.Worksheets.Where(s => s.Visibility == XLWorksheetVisibility.Visible).Take(10).Select(s =>
        {
            var used = s.RangeUsed();
            var (rows, columns) = (used?.RangeAddress.LastAddress.RowNumber ?? 0, used?.RangeAddress.LastAddress.ColumnNumber ?? 0);
            // The value that was saved is shown. Nothing is worked out here.
            return new PreviewSheet(s.Name, Enumerable.Range(1, Math.Min(rows, 200)).Select(r => Enumerable.Range(1, Math.Min(columns, 30)).Select(c => s.Cell(r, c) is var cell && cell.HasFormula ? cell.CachedValue.ToString() : cell.GetFormattedString()).ToList()).ToList(),
                rows > 200 || columns > 30);
        }).ToList();
    }

    private static List<string> SlideTexts(byte[] content)
    {
        using var zip = new ZipArchive(new MemoryStream(content));
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        return zip.Entries.Where(e => e.FullName.StartsWith("ppt/slides/slide", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal) && e.Length < 5_000_000)
            .OrderBy(e => int.TryParse(e.FullName["ppt/slides/slide".Length..^4], out var n) ? n : int.MaxValue).Take(300).Select(e =>
            {
                using var reader = XmlReader.Create(e.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
                return string.Join('\n', XDocument.Load(reader).Descendants(a + "p").Select(p => string.Concat(p.Descendants(a + "t").Select(t => t.Value))).Where(t => t.Length > 0));
            }).ToList();
    }

    private sealed class ChunkStream(HrmsDbContext db, Guid fileId, long length) : Stream
    {
        private byte[] _chunk = [];
        private int _order = -1;

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get; set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (Position >= length)
                return 0;
            var order = (int)(Position / FileChunk.Size);
            if (order != _order)
                (_chunk, _order) = (await db.Set<FileChunk>().AsNoTracking().Where(c => c.FileId == fileId && c.Order == order).Select(c => c.Content).SingleAsync(ct), order);
            var part = _chunk.AsMemory((int)(Position % FileChunk.Size));
            var count = Math.Min(part.Length, buffer.Length);
            part[..count].CopyTo(buffer);
            Position += count;
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Use ReadAsync.");
        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => Position + offset, _ => length + offset };
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
