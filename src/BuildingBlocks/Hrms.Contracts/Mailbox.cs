namespace Hrms.Contracts;

public sealed record IncomingFile(string Name, byte[] Content);

/// <param name="Id">The number that the sender's mail program gave it.</param>
/// <param name="IsAutomatic">Written by a machine, such as "I am on holiday". Answering it could go on for ever.</param>
public sealed record IncomingEmail(string Id, string From, string Subject, string Text, bool IsAutomatic, IReadOnlyList<IncomingFile> Files);

/// <summary>Provided by Administration: the mailbox to which people write to HR.</summary>
public interface IMailbox
{
    bool IsOn { get; }

    /// <summary>Hands on every email that nobody has read yet, and marks it as read. One that was not taken gets a flag too, so that people find it. One that fails is offered again the next time.</summary>
    /// <param name="take">Whether it was taken.</param>
    Task ReadAsync(Func<IncomingEmail, Task<bool>> take, CancellationToken ct);
}
