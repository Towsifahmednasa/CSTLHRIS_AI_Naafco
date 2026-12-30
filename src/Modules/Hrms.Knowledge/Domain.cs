using Hrms.Platform;

namespace Hrms.Knowledge;

public enum Audience { Everyone, Managers, Hr }

/// <summary>A policy or procedure of the company. What it says is in its versions.</summary>
public sealed class Policy : TenantEntity
{
    private readonly List<PolicyVersion> _versions = [];

    private Policy() { }

    public Policy(string code) => Code = code;

    public string Code { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string? TitleBn { get; private set; }
    public Audience Audience { get; private set; }

    /// <summary>Whether everybody who may read it must confirm that they did.</summary>
    public bool NeedsConfirmation { get; private set; }
    public bool IsRetired { get; private set; }
    public IReadOnlyList<PolicyVersion> Versions => _versions;

    public void Set(string title, string? titleBn, Audience audience, bool needsConfirmation, bool isRetired) =>
        (Title, TitleBn, Audience, NeedsConfirmation, IsRetired) = (title, titleBn, audience, needsConfirmation, isRetired);

    public PolicyVersion AddVersion(string fileName, byte[] content, DateOnly effectiveFrom)
    {
        var version = new PolicyVersion(Id, _versions.Count == 0 ? 1 : _versions.Max(v => v.Number) + 1, fileName, content, effectiveFrom);
        _versions.Add(version);
        return version;
    }
}

public sealed class PolicyVersion : TenantEntity
{
    public const int MaxBytes = 10 * 1024 * 1024;
    private const int MaxPages = 300;

    private readonly List<Passage> _passages = [];

    private PolicyVersion() { }

    internal PolicyVersion(Guid policyId, int number, string fileName, byte[] content, DateOnly effectiveFrom)
    {
        var type = content.Length <= MaxBytes ? DocumentText.TypeOf(fileName, content) : null;
        (PolicyId, Number, FileName, ContentType, EffectiveFrom) = (policyId, number, Path.GetFileName(fileName),
            type ?? throw new DomainException("policy.file", "Choose a PDF, Word (.docx) or text file of up to 10 MB."), effectiveFrom);
        var pages = DocumentText.Pages(type, content, MaxPages);
        for (var i = 0; i < pages.Count; i++)
        {
            foreach (var text in Passages.Split(pages[i]))
                _passages.Add(new Passage(Id, _passages.Count + 1, i + 1, text));
        }
        if (_passages.Sum(p => p.Text.Length) < 50)
            throw new DomainException("policy.no_text", "The file holds no readable text. It may be a scanned picture.");
        File = new PolicyFile(Id, content);
    }

    public Guid PolicyId { get; private set; }
    public int Number { get; private set; }
    public string FileName { get; private set; } = "";
    public string ContentType { get; private set; } = "";
    public DateOnly EffectiveFrom { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }
    public string? PublishedByName { get; private set; }
    public PolicyFile? File { get; private set; }
    public IReadOnlyList<Passage> Texts => _passages;

    /// <summary>After this the version never changes. A correction is the next version.</summary>
    public void Publish(string by, DateTimeOffset at)
    {
        if (PublishedAt is not null)
            throw new ConflictException("This version is already published.");
        (PublishedAt, PublishedByName) = (at, by);
    }
}

/// <summary>Kept apart, so that lists of versions do not read the files.</summary>
public sealed class PolicyFile(Guid versionId, byte[] content) : TenantEntity
{
    public Guid VersionId { get; private set; } = versionId;
    [Sensitive] public byte[] Content { get; private set; } = content;
}

/// <summary>A piece of a version, small enough to be shown to the model.</summary>
public sealed class Passage(Guid versionId, int order, int page, string text) : TenantEntity
{
    public Guid VersionId { get; private set; } = versionId;
    public int Order { get; private set; } = order;
    public int Page { get; private set; } = page;
    [Sensitive] public string Text { get; private set; } = text;

    /// <summary>The meaning as numbers, and the model that made them. Numbers of different models cannot be compared.</summary>
    [Sensitive] public byte[]? Vector { get; private set; }
    public string? VectorModel { get; private set; }

    public void SetVector(string model, float[] vector) =>
        (VectorModel, Vector) = (model, System.Runtime.InteropServices.MemoryMarshal.AsBytes(vector.AsSpan()).ToArray());
}

/// <summary>Somebody confirmed that they read one version.</summary>
public sealed class Confirmation(Guid versionId, Guid employmentId, DateTimeOffset at) : TenantEntity
{
    public Guid VersionId { get; private set; } = versionId;
    public Guid EmploymentId { get; private set; } = employmentId;
    public DateTimeOffset At { get; private set; } = at;
}
