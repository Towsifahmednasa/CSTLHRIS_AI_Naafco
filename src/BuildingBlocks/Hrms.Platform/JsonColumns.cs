using System.Text.Json;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hrms.Platform;

public static class JsonColumns
{
    /// <summary>Keeps a record or a list as text in one column.</summary>
    /// <param name="length">-1: no limit.</param>
    public static void IsJson<T>(this PropertyBuilder<T> property, int length = 4000) where T : class => property.HasMaxLength(length).HasConversion(
        value => Text(value), json => JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Default)!,
        // Compared by what is written, because a record that holds a list is never equal to another one.
        new ValueComparer<T>((a, b) => Text(a) == Text(b), value => Text(value).GetHashCode(), value => value));

    private static string Text<T>(T? value) => JsonSerializer.Serialize(value, JsonSerializerOptions.Default);
}
