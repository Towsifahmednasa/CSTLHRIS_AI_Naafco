using System.Globalization;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Administration;

public enum FieldType { Text, Number, Date, YesNo, Choice }
public sealed record FieldOption(string Code, string Name, string? NameBn);

/// <param name="ShowsToPerson">The employee sees the field about themselves. Otherwise only HR does.</param>
public sealed record CustomFieldData(string Name, string? NameBn, FieldType Type, List<FieldOption>? Options, bool IsRequired, bool ShowsToPerson, int Order, bool IsActive = true)
{
    public CustomFieldData Checked()
    {
        if (!Enum.IsDefined(Type) || (Type == FieldType.Choice && Options is not { Count: > 0 and <= 100 }))
            throw new DomainException("field.type", "Choose a type. A list to choose from needs at least one entry.");
        var options = Type != FieldType.Choice ? [] : Options!.Select(o => new FieldOption(Words.Text(o.Code, 40), Words.Text(o.Name, 100), Words.Optional(o.NameBn, 100))).ToList();
        if (options.DistinctBy(o => o.Code, StringComparer.OrdinalIgnoreCase).Count() != options.Count)
            throw new DomainException("duplicate", "Two entries have the same code.");
        return this with { Name = Words.Text(Name, 100), NameBn = Words.Optional(NameBn, 100), Options = options };
    }
}

/// <summary>Something that this company wants to know about its employees and that the program does not ask by itself.</summary>
public sealed class CustomField : TenantEntity
{
    private CustomField() { }

    public CustomField(string code, CustomFieldData data) => (Code, Data) = (Words.Text(code, 40), data.Checked());

    /// <summary>Never changes: other programs know the field by it.</summary>
    public string Code { get; private set; } = "";
    public CustomFieldData Data { get; private set; } = null!;

    public void Set(CustomFieldData data, bool isUsed)
    {
        var next = data.Checked();
        if (isUsed && next.Type != Data.Type)
            throw new DomainException("field.used", "The type cannot change once something has been entered.");
        Data = next;
    }

    /// <summary>The value as it is kept: days as 2026-12-31, numbers with a point, yes as true.</summary>
    public string? Clean(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
            return Data.IsRequired ? throw Wrong() : null;
        return Data.Type switch
        {
            FieldType.Number when decimal.TryParse(text, NumberStyles.Number & ~NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var number) => number.ToString(CultureInfo.InvariantCulture),
            FieldType.Date when DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) => text,
            FieldType.YesNo when text is "true" or "false" => text,
            FieldType.Choice when Data.Options!.Any(o => o.Code == text) => text,
            FieldType.Text when text.Length <= 1000 => text,
            _ => throw Wrong(),
        };

        DomainException Wrong() => new("field.value", $"{Data.Name}: enter a value that fits the field.");
    }
}

public sealed class CustomValue(Guid fieldId, Guid employmentId) : TenantEntity
{
    public Guid FieldId { get; private set; } = fieldId;
    public Guid EmploymentId { get; private set; } = employmentId;
    [Sensitive]
    public string Value { get; internal set; } = "";
}

public sealed record NewFieldBody(string Code, CustomFieldData Data);

internal static class CustomFieldEndpoints
{
    public static void MapCustomFields(this IEndpointRouteBuilder api)
    {
        var fields = api.MapGroup("/custom-fields").WithTags("Custom fields");

        fields.MapGet("/", async (HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            RequireKeeper(user);
            var used = await db.Set<CustomValue>().GroupBy(v => v.FieldId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
            return (await db.Set<CustomField>().AsNoTracking().ToListAsync(ct)).OrderBy(f => f.Data.Order).ThenBy(f => f.Code).Select(f => new { f.Id, f.Code, f.Data, Used = used.GetValueOrDefault(f.Id) });
        });

        fields.MapPost("/", async (NewFieldBody body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            RequireKeeper(user);
            if (await db.Set<CustomField>().CountAsync(ct) >= 100)
                throw new DomainException("field.many", "A company may have 100 fields of its own.");
            var field = new CustomField(body.Code, body.Data);
            db.Add(field);
            await db.SaveChangesAsync(ct);
            return Results.Json(new { field.Id }, statusCode: StatusCodes.Status201Created);
        });

        fields.MapPut("/{id:guid}", async (Guid id, CustomFieldData body, HrmsDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            RequireKeeper(user);
            (await db.Set<CustomField>().SingleOrDefaultAsync(f => f.Id == id, ct) ?? throw new NotFoundException("Field")).Set(body, await db.Set<CustomValue>().AnyAsync(v => v.FieldId == id, ct));
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });

        // Under the employees, so that a right for employees counts here too.
        api.MapGet("/employees/{id:guid}/custom", async (Guid id, HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees, CancellationToken ct) =>
        {
            await employees.GetLastKnownAsync(id, ct);
            if (!user.IsHr() && user.EmploymentId != id)
                throw new NotFoundException("Employee");
            var values = await db.Set<CustomValue>().Where(v => v.EmploymentId == id).ToDictionaryAsync(v => v.FieldId, v => v.Value, ct);
            var bangla = user.Language == "bn";
            return (await db.Set<CustomField>().AsNoTracking().ToListAsync(ct)).Where(f => f.Data.IsActive && (user.IsHr() || f.Data.ShowsToPerson)).OrderBy(f => f.Data.Order).ThenBy(f => f.Code).Select(f => new
            {
                f.Id, f.Code, Name = bangla ? f.Data.NameBn ?? f.Data.Name : f.Data.Name, f.Data.Type, f.Data.IsRequired, Value = values.GetValueOrDefault(f.Id),
                Options = f.Data.Options!.Select(o => new { o.Code, Name = bangla ? o.NameBn ?? o.Name : o.Name }),
            });
        }).WithTags("Custom fields");

        api.MapPut("/employees/{id:guid}/custom", async (Guid id, Dictionary<string, string?> body, HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin);
            await employees.GetLastKnownAsync(id, ct);
            var active = (await db.Set<CustomField>().ToListAsync(ct)).Where(f => f.Data.IsActive).ToDictionary(f => f.Code, StringComparer.OrdinalIgnoreCase);
            if (body.Keys.FirstOrDefault(k => !active.ContainsKey(k)) is { } unknown)
                throw new DomainException("field.unknown", $"There is no field {Words.Cut(unknown, 40)}.");
            var values = await db.Set<CustomValue>().Where(v => v.EmploymentId == id).ToDictionaryAsync(v => v.FieldId, ct);
            foreach (var (code, text) in body)
            {
                var (field, value) = (active[code], active[code].Clean(text));
                var known = values.GetValueOrDefault(field.Id);
                if (value is null)
                {
                    if (known is not null)
                        db.Remove(known);
                    continue;
                }
                if (known is null)
                    db.Add(known = new CustomValue(field.Id, id));
                known.Value = value;
            }
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        }).WithTags("Custom fields");
    }

    private static void RequireKeeper(ICurrentUser user) => user.RequireRole(Roles.Administrator, Roles.HrAdmin);
}
