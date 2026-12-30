namespace Hrms.Platform;

/// <summary>A business rule was broken. The API answers 422 with this message.</summary>
public sealed class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class NotFoundException(string what) : Exception($"{what} was not found.");

public sealed class ForbiddenException(string message) : Exception(message);

/// <summary>The record changed since the caller read it. The API answers 409.</summary>
public sealed class ConflictException(string message) : Exception(message);
