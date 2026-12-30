using System.Globalization;
using ClosedXML.Excel;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Employees;

/// <param name="Row">As Excel counts them, so that the person finds it.</param>
public sealed record ImportProblem(int Row, string? Column, string Code, string Message);
public sealed record ImportResult(int Rows, bool IsSaved, IReadOnlyList<ImportProblem> Problems);

/// <summary>Brings employees from an Excel file. Either every row is saved or none, and every problem is told at once.</summary>
public sealed class EmployeeImport(HrmsDbContext db, ICurrentUser user, EmployeeService service)
{
    public const int MaxRows = 2000;

    private static readonly (string Name, string Example)[] Columns =
    [
        ("EmployeeNo", "E-1001"), ("FullName", "Karim Uddin"), ("FullNameBn", "করিম উদ্দিন"), ("Email", "karim@example.com"), ("Phone", "01700000000"),
        ("HireDate", "2024-02-01"), ("PositionCode", "SAL-OFF"), ("ManagerNo", "E-1000"), ("EmploymentType", "Permanent"), ("ProbationUntil", ""),
        ("ContractUntil", ""), ("DateOfBirth", "1995-05-20"), ("Gender", "Male"), ("NationalId", ""), ("PresentAddress", ""), ("PermanentAddress", ""),
        ("Title", "Mr"), ("GivenName", "Karim"), ("FamilyName", "Uddin"), ("BirthPlace", ""), ("MaritalStatus", ""), ("BloodGroup", ""), ("Nationality", ""), ("Religion", ""),
        ("FatherName", ""), ("MotherName", ""), ("PrivateEmail", ""), ("SecondPhone", ""), ("PresentArea", ""), ("PresentDistrict", ""), ("PresentPostCode", ""),
        ("PermanentArea", ""), ("PermanentDistrict", ""), ("PermanentPostCode", ""), ("ContractNumber", ""), ("Category", ""), ("WorkPlace", ""), ("WeeklyHours", ""),
        ("CompanyNoticeDays", ""), ("EmployeeNoticeDays", ""),
    ];

    private sealed record Row(int Number, NewHire Hire, string PositionCode, string? ManagerNo, PersonalDetails Details, DateOnly? ProbationUntil, ContractTerms Terms);

    public static byte[] Template()
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Employees");
        for (var i = 0; i < Columns.Length; i++)
        {
            sheet.Cell(1, i + 1).SetValue(Columns[i].Name).Style.Font.Bold = true;
            sheet.Cell(2, i + 1).SetValue(Columns[i].Example);
        }
        sheet.Columns(1, Columns.Length).Style.NumberFormat.Format = "@"; // text, so that Excel keeps leading zeros and dates as typed
        sheet.Columns(1, Columns.Length).Width = 18;
        using var memory = new MemoryStream();
        book.SaveAs(memory);
        return memory.ToArray();
    }

    public async Task<ImportResult> RunAsync(Stream file, IReadOnlyDictionary<string, Guid> positions, bool save, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin);
        var problems = new List<ImportProblem>();
        var rows = ReadRows(file, problems);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var known = await db.Set<Employment>().Select(e => new { e.EmployeeNo, e.Id }).ToDictionaryAsync(e => e.EmployeeNo, e => e.Id, StringComparer.OrdinalIgnoreCase, ct);
        var seen = new HashSet<string>(known.Keys, StringComparer.OrdinalIgnoreCase);
        var waiting = new List<Row>();
        foreach (var row in rows)
        {
            if (!seen.Add(row.Hire.EmployeeNo))
                problems.Add(new(row.Number, "EmployeeNo", "duplicate", $"{row.Hire.EmployeeNo} exists already."));
            else if (!positions.ContainsKey(row.PositionCode))
                problems.Add(new(row.Number, "PositionCode", "import.position", $"There is no position {row.PositionCode}."));
            else
                waiting.Add(row);
        }

        // Managers first. Whoever is left when nobody can be added any more has a manager who is missing, or reports in a circle.
        for (var added = 1; added > 0;)
        {
            var ready = waiting.Where(r => r.ManagerNo is null || known.ContainsKey(r.ManagerNo)).ToList();
            waiting.RemoveAll(ready.Contains);
            added = ready.Count;
            foreach (var row in ready)
            {
                try
                {
                    var hire = row.Hire with { PositionId = positions[row.PositionCode], ManagerId = row.ManagerNo is null ? null : known[row.ManagerNo] };
                    known[hire.EmployeeNo] = await service.ImportAsync(hire, row.Details, row.ProbationUntil, row.Terms, ct);
                }
                catch (DomainException problem)
                {
                    problems.Add(new(row.Number, null, problem.Code, problem.Message));
                }
            }
            db.ChangeTracker.Clear();
        }
        problems.AddRange(waiting.Select(r => new ImportProblem(r.Number, "ManagerNo", "import.manager", $"The manager {r.ManagerNo} was not found.")));
        var isSaved = save && problems.Count == 0 && rows.Count > 0;
        if (isSaved)
            await transaction.CommitAsync(ct);
        return new(rows.Count, isSaved, problems.OrderBy(p => p.Row).Take(200).ToList());
    }

    private static List<Row> ReadRows(Stream file, List<ImportProblem> problems)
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
        if (last > MaxRows + 1)
            throw new DomainException("import.rows", $"A file may hold {MaxRows} employees.");
        var columns = sheet.Row(1).CellsUsed().GroupBy(c => c.GetFormattedString().Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Address.ColumnNumber, StringComparer.OrdinalIgnoreCase);
        if (new[] { "EmployeeNo", "FullName", "HireDate", "PositionCode" }.FirstOrDefault(c => !columns.ContainsKey(c)) is { } missing)
            throw new DomainException("import.column", $"The column {missing} is missing.");

        var rows = new List<Row>();
        for (var number = 2; number <= last; number++)
        {
            var cells = sheet.Row(number);
            if (cells.IsEmpty())
                continue;
            var before = problems.Count;
            string? Text(string column) => columns.TryGetValue(column, out var c) && cells.Cell(c).GetFormattedString(CultureInfo.InvariantCulture).Trim() is { Length: > 0 } text ? text : null;
            void Bad(string column, string message) => problems.Add(new(number, column, "import.value", message));
            string Needed(string column)
            {
                if (Text(column) is { } text)
                    return text;
                Bad(column, $"{column} is empty.");
                return "";
            }
            DateOnly? Date(string column)
            {
                if (columns.TryGetValue(column, out var c) && cells.Cell(c).DataType == XLDataType.DateTime)
                    return DateOnly.FromDateTime(cells.Cell(c).GetDateTime());
                if (Text(column) is not { } text)
                    return null;
                // Day before month, as it is written in Bangladesh. Never the other way round: a wrong date is worse than none.
                if (DateOnly.TryParseExact(text, ["yyyy-MM-dd", "d/M/yyyy", "d-M-yyyy", "d.M.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    return date;
                Bad(column, $"{text} is not a date like 2024-02-29.");
                return null;
            }
            T? Choice<T>(string column) where T : struct, Enum
            {
                if (Text(column) is not { } text)
                    return null;
                if (Enum.TryParse<T>(text, true, out var value) && Enum.IsDefined(value) && !char.IsDigit(text[0]))
                    return value;
                Bad(column, $"Use one of: {string.Join(", ", Enum.GetNames<T>())}.");
                return null;
            }

            int? Number(string column)
            {
                if (Text(column) is not { } text)
                    return null;
                if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
                    return value;
                Bad(column, $"{text} is not a whole number.");
                return null;
            }

            var (no, name, position) = (Needed("EmployeeNo"), Needed("FullName"), Needed("PositionCode"));
            var hired = Date("HireDate");
            if (hired is null && Text("HireDate") is null)
                Bad("HireDate", "HireDate is empty.");
            var type = Choice<EmploymentType>("EmploymentType") ?? EmploymentType.Permanent;
            var details = new PersonalDetails(name, Text("FullNameBn"), Text("Email"), Text("Phone"), Date("DateOfBirth"), Choice<Gender>("Gender"), Choice<MaritalStatus>("MaritalStatus"), Text("BloodGroup"),
                Text("NationalId"), Text("Nationality"), Text("FatherName"), Text("MotherName"), Text("PresentAddress"), Text("PermanentAddress"), null)
            {
                Title = Text("Title"), GivenName = Text("GivenName"), FamilyName = Text("FamilyName"), BirthPlace = Text("BirthPlace"), Religion = Text("Religion"),
                PrivateEmail = Text("PrivateEmail"), SecondPhone = Text("SecondPhone"), PresentArea = Text("PresentArea"), PresentDistrict = Text("PresentDistrict"),
                PresentPostCode = Text("PresentPostCode"), PermanentArea = Text("PermanentArea"), PermanentDistrict = Text("PermanentDistrict"), PermanentPostCode = Text("PermanentPostCode"),
            };
            var terms = new ContractTerms(Text("ContractNumber"), null, Choice<WorkerCategory>("Category"), Choice<WorkPlace>("WorkPlace"), Number("WeeklyHours"),
                CompanyNoticeDays: Number("CompanyNoticeDays"), EmployeeNoticeDays: Number("EmployeeNoticeDays"));
            var hire = new NewHire(no, name, null, null, hired ?? default, default, null, "NEW", EmploymentType: type.ToString(), ContractUntil: Date("ContractUntil"));
            var probation = Date("ProbationUntil");
            if (problems.Count > before)
                continue;
            try
            {
                rows.Add(new Row(number, hire, position, Text("ManagerNo"), Person.Clean(details), probation, terms.Checked()));
            }
            catch (DomainException problem)
            {
                problems.Add(new(number, null, problem.Code, problem.Message));
            }
        }
        return rows;
    }
}

internal static class ImportEndpoints
{
    public static void MapEmployeeImport(this IEndpointRouteBuilder employees)
    {
        employees.MapGet("/import-template", (ICurrentUser user) =>
        {
            user.RequireRole(Roles.HrAdmin);
            return Results.File(EmployeeImport.Template(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "employees.xlsx");
        });

        // First without "save", to see the problems. Then again with it.
        employees.MapPost("/import", async (
            IFormFile file, EmployeeImport import, IPositionDirectory positions, CancellationToken ct, [FromForm] bool save = false) =>
        {
            if (file.Length is 0 or > EmployeeDocument.MaxBytes)
                throw new DomainException("import.file", "Choose an Excel (.xlsx) file made from the template.");
            var all = await positions.GetAsync(await positions.FindAsync(null, null, ct), ct);
            await using var stream = file.OpenReadStream();
            return await import.RunAsync(stream, all.Values.ToDictionary(p => p.Code, p => p.Id, StringComparer.OrdinalIgnoreCase), save, ct);
        }).DisableAntiforgery(); // signed in by a header, which no other site can send
    }
}
