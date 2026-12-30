using System.Security.Cryptography;
using System.Text;
using Hrms.Contracts;
using Hrms.Platform;

namespace Hrms.Records;

/// <param name="Folder">Free words, such as "Forms". Documents with the same words stand together.</param>
/// <param name="ReviewOn">When somebody should look whether it still holds.</param>
public sealed record DocumentData(string Title, string? TitleBn, string? Folder, string? About, Audience Audience, DateOnly? ReviewOn, bool IsRetired = false)
{
    public string In(bool bangla) => bangla ? TitleBn ?? Title : Title;

    public DocumentData Checked() => this with { Title = Words.Text(Title), TitleBn = Words.Optional(TitleBn), Folder = Words.Optional(Folder, 100), About = Words.Optional(About, 1000), Audience = (Audience ?? throw new DomainException("training.audience", "Choose who is meant.")).Checked() };
}

/// <summary>A paper of the company that people may need, such as a form or a manual. Rules that people must know are policies.</summary>
public sealed class CompanyDocument(DocumentData data) : TenantEntity
{
    private CompanyDocument() : this(null!) { }

    public DocumentData Data { get; internal set; } = data;
    public DateOnly? ToldReview { get; internal set; }
}

public sealed class DocumentVersion(Guid documentId, int number, string fileName, string contentType, byte[] content, string? note, string addedBy, DateTimeOffset addedAt) : TenantEntity
{
    public Guid DocumentId { get; private set; } = documentId;
    public int Number { get; private set; } = number;
    public string FileName { get; private set; } = fileName;
    public string ContentType { get; private set; } = contentType;
    [Sensitive] public byte[] Content { get; private set; } = content;

    /// <summary>What changed.</summary>
    public string? Note { get; private set; } = note;
    public string AddedBy { get; private set; } = addedBy;
    public DateTimeOffset AddedAt { get; private set; } = addedAt;

    /// <summary>When a newer version took its place.</summary>
    public DateTimeOffset? ReplacedAt { get; internal set; }
}

/// <summary>Somebody opened a paper.</summary>
public sealed class DocumentAccess(string kind, Guid documentId, string name, Guid? employmentId, string userId, string userName, DateTimeOffset at) : TenantEntity, INotAudited
{
    public string Kind { get; private set; } = kind;
    public Guid DocumentId { get; private set; } = documentId;
    public string Name { get; private set; } = name;

    /// <summary>Whose paper it is.</summary>
    public Guid? EmploymentId { get; private set; } = employmentId;
    public string UserId { get; private set; } = userId;
    public string UserName { get; private set; } = userName;
    public DateTimeOffset At { get; private set; } = at;
}

/// <param name="Text">With places in braces that are filled in for each person.</param>
/// <param name="CanBeAsked">Employees may ask for it.</param>
/// <param name="NeedsSignature">The employee signs it too.</param>
public sealed record TemplateData(string Name, string? NameBn, string Text, string? TextBn, bool CanBeAsked, bool NeedsSignature, string? Signer, string? SignerTitle, bool IsRetired = false)
{
    public static readonly string[] Places = ["name", "number", "position", "department", "grade", "joined", "lastDay", "today", "company", "purpose", "salary"];

    public string In(bool bangla) => bangla ? NameBn ?? Name : Name;
    public bool HasSalary => $"{Text}{TextBn}".Contains("{salary}", StringComparison.Ordinal);

    public TemplateData Checked()
    {
        var data = this with { Name = Words.Text(Name, 100), NameBn = Words.Optional(NameBn, 100), Text = Words.Text(Text, 8000), TextBn = Words.Optional(TextBn, 8000), Signer = Words.Optional(Signer, 100), SignerTitle = Words.Optional(SignerTitle, 100) };
        return Regex().Matches(data.Text + data.TextBn).Select(m => m.Groups[1].Value).FirstOrDefault(p => !Places.Contains(p)) is { } unknown
            ? throw new DomainException("letter.place", $"There is nothing to fill in for {{{unknown}}}.") : data;
    }

    private static System.Text.RegularExpressions.Regex Regex() => new(@"\{([^{}\s]*)\}");
}

public sealed class LetterTemplate(TemplateData data) : TenantEntity
{
    private LetterTemplate() : this(null!) { }

    public TemplateData Data { get; internal set; } = data;
}

public enum LetterState { Asked, Issued, Refused, Cancelled, Revoked }
public enum SignatureState { NotNeeded, Waiting, Signed, Declined }

/// <summary>A letter of the company to or about one employee. After it is issued its words never change.</summary>
public sealed class Letter(Guid employmentId, Guid templateId, bool isBangla, string? purpose, DateTimeOffset askedAt) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public Guid TemplateId { get; private set; } = templateId;
    public bool IsBangla { get; private set; } = isBangla;

    /// <summary>What it is for, such as a bank or a visa.</summary>
    public string? Purpose { get; private set; } = purpose;
    public DateTimeOffset AskedAt { get; private set; } = askedAt;
    public LetterState State { get; internal set; }
    public string? Answer { get; internal set; }

    public string? Number { get; private set; }
    public string? Code { get; private set; }
    public string Title { get; private set; } = "";
    [Sensitive] public string Text { get; private set; } = "";
    public bool HasSalary { get; private set; }
    public DateOnly? IssuedOn { get; private set; }
    public string? IssuedBy { get; private set; }
    public string? Signer { get; private set; }
    public string? SignerTitle { get; private set; }

    public SignatureState Signature { get; private set; }
    public DateTimeOffset? SignedAt { get; private set; }
    public string? SignedBy { get; private set; }

    /// <summary>A fingerprint of the words, the person and the moment. If one of them were changed later, it would no longer fit.</summary>
    public string? Seal { get; private set; }
    public string? DeclinedWhy { get; private set; }
    public bool ToldUnsigned { get; internal set; }

    public void Issue(string number, string title, string text, TemplateData template, DateOnly on, string by)
    {
        (State, Number, Title, Text, HasSalary, IssuedOn, IssuedBy, Signer, SignerTitle) = (LetterState.Issued, number, title, Words.Text(text, 20_000), template.HasSalary, on, by, template.Signer, template.SignerTitle);
        Code = RandomNumberGenerator.GetString("23456789ABCDEFGHJKMNPQRSTVWXYZ", 12);
        Signature = template.NeedsSignature ? SignatureState.Waiting : SignatureState.NotNeeded;
    }

    public void Sign(string by, DateTimeOffset at) => (Signature, SignedBy, SignedAt, Seal) = (SignatureState.Signed, by, at, SealOf(by, at));
    public void Decline(string why) => (Signature, DeclinedWhy) = (SignatureState.Declined, Words.Text(why, 1000));
    public bool IsSealIntact => Seal is null || Seal == SealOf(SignedBy!, SignedAt!.Value);

    private string SealOf(string by, DateTimeOffset at) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{Number}\n{Text}\n{EmploymentId}\n{by}\n{at.UtcDateTime:O}")));
}

/// <summary>Nothing about this employee may be deleted.</summary>
public sealed class LegalHold(Guid employmentId, string reason, DateOnly from, string by) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    [Sensitive] public string Reason { get; private set; } = reason;
    public DateOnly From { get; private set; } = from;
    public string By { get; private set; } = by;
    public DateOnly? LiftedOn { get; internal set; }
    public string? LiftedBy { get; internal set; }
}

/// <summary>How long one kind of record is kept after it has ended.</summary>
public sealed class RetentionRule(string kind, int months) : TenantEntity
{
    public string Kind { get; private set; } = kind;
    public int Months { get; internal set; } = months;
}

public sealed class RetentionRun(string kind, DateOnly before, int count, string by, DateTimeOffset at) : TenantEntity
{
    public string Kind { get; private set; } = kind;
    public DateOnly Before { get; private set; } = before;
    public int Count { get; private set; } = count;
    public string By { get; private set; } = by;
    public DateTimeOffset At { get; private set; } = at;
}
