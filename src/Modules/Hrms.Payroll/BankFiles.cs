using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using Hrms.Platform;
using Microsoft.AspNetCore.Http;

namespace Hrms.Payroll;

[JsonConverter(typeof(JsonStringEnumConverter<BankField>))]
public enum BankField { Serial, EmployeeNo, Name, AccountName, AccountNo, BankName, Branch, RoutingNo, SwiftCode, Amount, Currency, Reference, FromAccount, Date, Text }

[JsonConverter(typeof(JsonStringEnumConverter<BankFileKind>))]
public enum BankFileKind { Excel, Csv }

/// <param name="Heading">What the bank calls the column.</param>
/// <param name="Text">Only for a column that always says the same, such as the kind of transfer.</param>
public sealed record BankColumn(BankField Field, string Heading, string? Text = null);

/// <summary>What the file for the company's own bank looks like. Each bank wants its own columns.</summary>
public sealed record BankFormat(BankFileKind Kind, string Separator, bool HasHeadings, string DateFormat, List<BankColumn> Columns)
{
    public BankFormat() : this(BankFileKind.Excel, ",", true, "yyyy-MM-dd",
        [
            new(BankField.EmployeeNo, "Employee no."), new(BankField.Name, "Name"), new(BankField.BankName, "Bank"), new(BankField.Branch, "Branch"), new(BankField.RoutingNo, "Routing no."), new(BankField.AccountNo, "Account no."),
            new(BankField.Amount, "Amount"), new(BankField.Currency, "Currency"), new(BankField.Reference, "Reference"), new(BankField.FromAccount, "From account"),
        ]) { }

    private static readonly string[] Dates = ["yyyy-MM-dd", "dd/MM/yyyy", "dd-MM-yyyy", "yyyyMMdd", "ddMMyyyy"];

    public BankFormat Checked()
    {
        if (!Enum.IsDefined(Kind) || Separator is not ("," or ";" or "|" or "\t") || !Dates.Contains(DateFormat) || Columns is not { Count: > 0 and <= 30 } || Columns.Any(c => !Enum.IsDefined(c.Field) || c.Heading is null || c.Heading.Length > 60 || c.Text?.Length > 100)
            || Columns.All(c => c.Field != BankField.Amount) || Columns.All(c => c.Field != BankField.AccountNo))
            throw new DomainException("bank.format", "The file needs the account number and the amount, up to 30 columns, and one of the offered separators and dates.");
        return this with { Columns = Columns.Select(c => c with { Heading = c.Heading.Trim() }).ToList() };
    }
}

/// <summary>One transfer.</summary>
public sealed record Transfer(string EmployeeNo, string Name, string? AccountName, string? BankName, string? Branch, string? RoutingNo, string? SwiftCode, string? AccountNo, decimal Amount);

public static class BankFile
{
    /// <summary>Where the net salary goes. With a second account it is shared out; the first account gets the rest.</summary>
    public static IEnumerable<Transfer> Of(PaidPerson p, decimal net)
    {
        var second = p.Second is { } s ? Math.Min(net, s.Amount ?? Money.Round(net * (s.Percent ?? 0) / 100)) : 0;
        if (net - second > 0)
            yield return new(p.EmployeeNo, p.Name, p.AccountName ?? p.Name, p.BankName, p.Branch, p.RoutingNo, p.SwiftCode, p.AccountNo, net - second);
        if (second > 0)
            yield return new(p.EmployeeNo, p.Name, p.Second!.AccountName ?? p.Name, p.Second.BankName, p.Second.Branch, p.Second.RoutingNo, null, p.Second.AccountNo, second);
    }

    public static IResult Write(string name, BankFormat format, IEnumerable<Transfer> transfers, SettingsData settings, string reference, DateOnly date)
    {
        object? Value(BankColumn column, Transfer t, int number) => column.Field switch
        {
            BankField.Serial => number, BankField.EmployeeNo => t.EmployeeNo, BankField.Name => t.Name, BankField.AccountName => t.AccountName, BankField.AccountNo => t.AccountNo, BankField.BankName => t.BankName,
            BankField.Branch => t.Branch, BankField.RoutingNo => t.RoutingNo, BankField.SwiftCode => t.SwiftCode, BankField.Amount => t.Amount, BankField.Currency => settings.Currency, BankField.Reference => reference,
            BankField.FromAccount => settings.CompanyBankAccount, BankField.Date => date.ToString(format.DateFormat, CultureInfo.InvariantCulture), _ => column.Text,
        };
        var rows = transfers.Select((t, i) => format.Columns.Select(c => Value(c, t, i + 1)).ToArray());
        if (format.Kind == BankFileKind.Excel)
            return Excel.File(name, format.Columns.Select(c => c.Heading).ToArray(), rows);
        var text = new StringBuilder();
        if (format.HasHeadings)
            text.Append(string.Join(format.Separator, format.Columns.Select(c => Cell(c.Heading, format.Separator)))).Append("\r\n");
        foreach (var row in rows)
            text.Append(string.Join(format.Separator, row.Select(v => Cell(v is decimal d ? d.ToString("0.00", CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture) ?? "", format.Separator)))).Append("\r\n");
        // With the mark at the start, so that a program that guesses reads Bangla names rightly.
        return Results.File([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())], "text/csv; charset=utf-8", name + ".csv");
    }

    private static string Cell(string value, string separator)
    {
        // A name that begins like a formula must stay a name when the file is opened in Excel.
        var safe = value.Length > 0 && value[0] is '=' or '+' or '-' or '@' && !decimal.TryParse(value, CultureInfo.InvariantCulture, out _) ? "'" + value : value;
        return safe.Contains(separator) || safe.Contains('"') || safe.Contains('\n') || safe.Contains('\r') ? $"\"{safe.Replace("\"", "\"\"")}\"" : safe;
    }
}
