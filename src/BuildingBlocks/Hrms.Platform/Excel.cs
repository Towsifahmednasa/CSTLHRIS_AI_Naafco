using System.Globalization;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;

namespace Hrms.Platform;

/// <summary>Lists as a workbook.</summary>
public static class Excel
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>A workbook without macros, whose content is what its name says.</summary>
    public static bool IsWorkbook(string name, byte[] content)
    {
        if (!name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            return false;
        try
        {
            using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(content));
            return zip.GetEntry("xl/workbook.xml") is not null && zip.Entries.All(e => !e.Name.Equals("vbaProject.bin", StringComparison.OrdinalIgnoreCase));
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    public static IResult File(string name, string[] columns, IEnumerable<object?[]> rows) => Book(name, [(name, columns, rows)]);

    /// <summary>One workbook with a sheet for each list.</summary>
    public static IResult Book(string name, IEnumerable<(string Name, string[] Columns, IEnumerable<object?[]> Rows)> sheets)
    {
        using var book = new XLWorkbook();
        foreach (var (title, columns, rows) in sheets)
            Fill(book.AddWorksheet(title), columns, rows);
        using var memory = new MemoryStream();
        book.SaveAs(memory);
        return Results.File(memory.ToArray(), ContentType, name + ".xlsx");
    }

    private static void Fill(IXLWorksheet sheet, string[] columns, IEnumerable<object?[]> rows)
    {
        for (var i = 0; i < columns.Length; i++)
            sheet.Cell(1, i + 1).SetValue(columns[i]).Style.Font.Bold = true;
        var line = 2;
        foreach (var row in rows)
        {
            for (var i = 0; i < row.Length; i++)
                sheet.Cell(line, i + 1).Value = XLCellValue.FromObject(row[i]); // text stays text, also when it begins with "="
            line++;
        }
        sheet.Columns(1, columns.Length).Width = 16;
        sheet.SheetView.FreezeRows(1);
    }

    /// <summary>The rows of the first sheet by the names in its first row. The number is the one that Excel shows.</summary>
    public static List<(int Number, Dictionary<string, string> Cells)> Read(Stream file, string[] needed, int maxRows)
    {
        XLWorkbook book;
        try
        {
            book = new XLWorkbook(file);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Whatever is wrong with somebody else's file, it is a file we cannot read.
            throw new DomainException("import.file", "Choose an Excel (.xlsx) file made from the template.");
        }
        using var _ = book;
        var sheet = book.Worksheets.First();
        var last = sheet.LastRowUsed()?.RowNumber() ?? 1;
        if (last > maxRows + 1)
            throw new DomainException("import.rows", $"A file may hold {maxRows} rows.");
        var columns = sheet.Row(1).CellsUsed().GroupBy(c => c.GetFormattedString().Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Address.ColumnNumber, StringComparer.OrdinalIgnoreCase);
        if (needed.FirstOrDefault(c => !columns.ContainsKey(c)) is { } missing)
            throw new DomainException("import.column", $"The column {missing} is missing.");
        var rows = new List<(int, Dictionary<string, string>)>();
        for (var number = 2; number <= last; number++)
        {
            var row = sheet.Row(number);
            if (row.IsEmpty())
                continue;
            rows.Add((number, columns.Select(c => (c.Key, Cell: row.Cell(c.Value))).Select(c => (c.Key, Text: c.Cell.DataType == XLDataType.DateTime ? c.Cell.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : c.Cell.GetFormattedString(CultureInfo.InvariantCulture).Trim()))
                .Where(c => c.Text.Length > 0).ToDictionary(c => c.Key, c => c.Text, StringComparer.OrdinalIgnoreCase)));
        }
        return rows;
    }

    /// <summary>An empty file to fill in, with one example. The cells are text, so that Excel keeps numbers and days as they were typed.</summary>
    public static IResult Template(string name, (string Name, string Example)[] columns)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet(name);
        for (var i = 0; i < columns.Length; i++)
        {
            sheet.Cell(1, i + 1).SetValue(columns[i].Name).Style.Font.Bold = true;
            sheet.Cell(2, i + 1).SetValue(columns[i].Example);
        }
        sheet.Columns(1, columns.Length).Style.NumberFormat.Format = "@";
        sheet.Columns(1, columns.Length).Width = 18;
        using var memory = new MemoryStream();
        book.SaveAs(memory);
        return Results.File(memory.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx");
    }
}

/// <param name="Row">As Excel counts them, so that the person finds it.</param>
public sealed record RowProblem(int Row, string? Column, string Code, string Message);
