namespace Hrms.Platform;

public static class Words
{
    public static string Text(string? value, int most = 200) => value?.Trim() is { Length: > 0 } text && text.Length <= most ? text
        : throw new DomainException("text.required", "A text is missing or too long.");

    public static string? Optional(string? value, int most = 200) => string.IsNullOrWhiteSpace(value) ? null : Text(value, most);

    public static bool IsWebAddress(string? address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && uri?.UserInfo == "";

    public static string Cut(string? text, int most) => text?.Trim() is not { } t ? "" : t.Length <= most ? t : t[..most];
}
