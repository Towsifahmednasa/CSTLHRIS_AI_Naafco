using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Hrms.Platform;

/// <summary>Uploaded files, which somebody else made: the name says one thing and the content may say another.</summary>
public static class DocumentText
{
    public const string Pdf = "application/pdf";
    public const string Word = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    public const string Plain = "text/plain";

    /// <summary>The type, when the name and the first bytes agree. Otherwise null.</summary>
    public static string? TypeOf(string fileName, ReadOnlySpan<byte> content) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".pdf" when content.StartsWith("%PDF-"u8) => Pdf,
        ".docx" when content.StartsWith("PK\u0003\u0004"u8) => Word,
        ".txt" when !content.Contains((byte)0) => Plain,
        _ => null,
    };

    /// <summary>The type of a photo or a scan. It holds no text that could be read.</summary>
    public static string? PictureTypeOf(string fileName, ReadOnlySpan<byte> content) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" when content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) => "image/jpeg",
        ".png" when content.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) => "image/png",
        _ => null,
    };

    /// <summary>The text of each page, or an empty list when it cannot be read. Word and plain text have no pages, so they are one.</summary>
    public static IReadOnlyList<string> Pages(string contentType, byte[] content, int maxPages)
    {
        try
        {
            if (contentType == Plain)
                return [new UTF8Encoding(false, true).GetString(content).TrimStart('\uFEFF')];
            if (contentType == Pdf)
            {
                using var pdf = PdfDocument.Open(content);
                return pdf.GetPages().Take(maxPages).Select(page => ContentOrderTextExtractor.GetText(page)).ToList();
            }
            using var zip = new ZipArchive(new MemoryStream(content));
            var entry = zip.GetEntry("word/document.xml");
            if (entry is null || entry.Length > 20_000_000)
                return [];
            using var reader = XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            return [string.Join('\n', XDocument.Load(reader).Descendants(w + "p").Select(p => string.Concat(p.Descendants(w + "t").Select(t => t.Value))))];
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Whatever is wrong with somebody else's file, it is a file we cannot read.
            return [];
        }
    }
}
