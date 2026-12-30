using Hrms.Contracts;
using Hrms.Platform;

namespace Hrms.Learning;

/// <summary>A result from this many percent on has this name, such as "Distinction".</summary>
public sealed record GradeStep(int From, string Name, string? NameBn);

/// <param name="Heading">What stands on top of a certificate.</param>
/// <param name="PublicAddress">Where people outside reach this system, for the code on a certificate. Without one the address in use is taken.</param>
/// <param name="RemindDays">How many days before the last day somebody is reminded.</param>
/// <param name="RenewDays">How many days before a certificate ends the training is given again.</param>
public sealed record TrainingSettingsData(
    string Heading, string? HeadingBn, string Signer, string SignerTitle, string? SecondSigner, string? SecondSignerTitle, string? PublicAddress, int RemindDays, int RenewDays, List<GradeStep> Grades);

public sealed class TrainingSettings(TrainingSettingsData data) : TenantEntity
{
    private TrainingSettings() : this(null!) { }

    public TrainingSettingsData Data { get; private set; } = data;

    public void Set(TrainingSettingsData d)
    {
        if (d.RemindDays is < 1 or > 60 || d.RenewDays is < 1 or > 180 || (d.Grades ?? []).Count > 10 || d.Grades!.Any(g => g.From is < 0 or > 100) || d.Grades!.DistinctBy(g => g.From).Count() != d.Grades!.Count
            || (Words.Optional(d.PublicAddress) is { } address && !Words.IsWebAddress(address)))
            throw new DomainException("training.settings", "Check the days, the grades from 0 to 100 percent and the address, which starts with https://.");
        Data = d with
        {
            Heading = Words.Text(d.Heading), HeadingBn = Words.Optional(d.HeadingBn), Signer = Words.Text(d.Signer), SignerTitle = Words.Text(d.SignerTitle), SecondSigner = Words.Optional(d.SecondSigner),
            SecondSignerTitle = Words.Optional(d.SecondSignerTitle), PublicAddress = Words.Optional(d.PublicAddress)?.TrimEnd('/'),
            Grades = d.Grades!.OrderByDescending(g => g.From).Select(g => g with { Name = Words.Text(g.Name, 100), NameBn = Words.Optional(g.NameBn) }).ToList(),
        };
    }
}

/// <summary>What a training is, whatever its content is at the moment.</summary>
/// <param name="IsOpen">Everybody finds it in the catalogue and can start it.</param>
/// <param name="Needs">Trainings that must be finished first.</param>
/// <param name="Skills">The skills it teaches. People with a gap in one of them are shown this training.</param>
/// <param name="MustRelease">A trainer looks at each certificate before it holds.</param>
/// <param name="ValidMonths">After so many months the training has to be done again.</param>
public sealed record CourseData(
    string Title, string? TitleBn, string Category, string? CategoryBn, string? About, string? AboutBn, bool IsMandatory, bool IsOpen, int Minutes, Guid? OwnerId, List<Guid> Needs, List<Guid> Skills,
    bool GivesCertificate, bool MustRelease, int? ValidMonths, bool IsRetired = false,
    string? Provider = null, string? Level = null, string? Language = null, decimal? Credits = null, decimal? Cost = null);

public sealed class Course(string code) : TenantEntity
{
    public string Code { get; private set; } = code;
    public CourseData Data { get; internal set; } = null!;

    public string Title(bool bangla) => bangla ? Data.TitleBn ?? Data.Title : Data.Title;
    public string Category(bool bangla) => bangla ? Data.CategoryBn ?? Data.Category : Data.Category;
}

/// <summary>Trainings that belong together, in this order.</summary>
/// <param name="InOrder">Each one opens when the one before it is finished.</param>
public sealed record PathData(string Title, string? TitleBn, string? About, List<Guid> CourseIds, bool InOrder, bool IsRetired = false);

public sealed class LearningPath : TenantEntity
{
    public PathData Data { get; internal set; } = null!;
}

/// <summary>A question stops the learner until the answer is right. A package is a training in the SCORM format.</summary>
public enum ItemKind { File, Link, Text, Question, Package }

/// <param name="Options">The answers to choose from, for a question.</param>
/// <param name="Right">Which of them are right, counted from 0. The learner does not get this list.</param>
/// <param name="Why">Shown once the answer is right.</param>
/// <param name="Seconds">For a video or a sound its length, for everything else the least time to spend on it.</param>
public sealed record Item(Guid Id, string Title, ItemKind Kind, Guid? FileId, string? Url, string? Text, int Seconds, bool IsRequired = true, List<string>? Options = null, List<int>? Right = null, string? Why = null);
public sealed record Section(Guid Id, string Title, List<Item> Items);

public enum VersionState { Draft, Submitted, Published }

/// <summary>What people learn. After it is published it never changes; a correction is the next version.</summary>
public sealed class CourseVersion(Guid courseId, int number) : TenantEntity
{
    public Guid CourseId { get; private set; } = courseId;
    public int Number { get; private set; } = number;
    public List<Section> Sections { get; internal set; } = [];
    public DateOnly EffectiveFrom { get; internal set; }
    /// <summary>Whoever finished an older version has to do the training again.</summary>
    public bool MustRepeat { get; internal set; }
    /// <summary>What is new in it.</summary>
    public string? Note { get; internal set; }
    public VersionState State { get; internal set; }
    public Guid? RequestId { get; internal set; }
    public DateTimeOffset? PublishedAt { get; internal set; }
    /// <summary>The day it took the place of the version before it had come, and what follows from that is done.</summary>
    public bool IsInForce { get; internal set; }

    public IEnumerable<Item> Items => Sections.SelectMany(s => s.Items);
}

/// <summary>A file of a training, or one that somebody handed in as an answer.</summary>
/// <param name="answerOf">The attempt that it belongs to.</param>
public sealed class StoredFile(string name, string contentType, long length, Guid? answerOf, string byName) : TenantEntity
{
    public string Name { get; private set; } = name;
    public string ContentType { get; private set; } = contentType;
    public long Length { get; private set; } = length;
    public Guid? AnswerOf { get; private set; } = answerOf;
    public string ByName { get; private set; } = byName;
}

/// <summary>A piece of a file. A long video is never in memory as a whole.</summary>
public sealed class FileChunk(Guid fileId, int order, byte[] content) : TenantEntity, INotAudited
{
    public const int Size = 1024 * 1024;

    public Guid FileId { get; private set; } = fileId;
    public int Order { get; private set; } = order;
    public byte[] Content { get; private set; } = content;
}

/// <summary>A rule that gives a training, or a path, to people: to those who fit today and to those who fit later.</summary>
public sealed class CourseAssignment(Guid? courseId, Guid? pathId, Audience audience, DateOnly? dueOn, int? dueDays, DateOnly from, string byName) : TenantEntity
{
    public Guid? CourseId { get; private set; } = courseId;
    public Guid? PathId { get; private set; } = pathId;
    public Audience Audience { get; private set; } = audience;
    public DateOnly? DueOn { get; private set; } = dueOn;
    /// <summary>So many days after the rule was made, or after the day somebody joined, whichever is later.</summary>
    public int? DueDays { get; private set; } = dueDays;
    public DateOnly From { get; private set; } = from;
    public string ByName { get; private set; } = byName;
    public bool IsEnded { get; internal set; }

    public DateOnly? DueFor(DateOnly hired, DateOnly today)
    {
        var due = DueOn ?? (DueDays is { } days ? (hired > From ? hired : From).AddDays(days) : null);
        // Somebody who only now fits the rule still gets a fair time.
        return due < today ? today.AddDays(DueDays ?? 14) : due;
    }
}

public enum EnrolmentCause { Assigned, Chosen, NewVersion, Renewal }
public enum EnrolmentState { Open, Done, Cancelled }

/// <summary>One person and one training, from the day it is given to the day it is finished. A repetition is a new one.</summary>
public sealed class Enrolment(Guid employmentId, Guid courseId, Guid versionId, Guid? assignmentId, EnrolmentCause cause, DateOnly on, DateOnly? due) : TenantEntity
{
    public Guid EmploymentId { get; private set; } = employmentId;
    public Guid CourseId { get; private set; } = courseId;
    public Guid VersionId { get; internal set; } = versionId;
    public Guid? AssignmentId { get; internal set; } = assignmentId;
    public EnrolmentCause Cause { get; private set; } = cause;
    public DateOnly On { get; private set; } = on;
    public DateOnly? Due { get; internal set; } = due;
    public EnrolmentState State { get; internal set; }
    public DateTimeOffset? StartedAt { get; internal set; }
    /// <summary>The content is finished. An exam may still be missing.</summary>
    public DateTimeOffset? LearntAt { get; internal set; }
    public DateTimeOffset? DoneAt { get; internal set; }
    public DateOnly? DoneOn { get; internal set; }
    /// <summary>The training counts until this day.</summary>
    public DateOnly? ValidUntil { get; internal set; }
    /// <summary>What the person thought of it, 1 to 5.</summary>
    public int? Stars { get; internal set; }
    public string? Opinion { get; internal set; }
    /// <summary>What the manager says some time later: 1 = nothing changed at work, 5 = it helps a lot.</summary>
    public int? Effect { get; internal set; }
    public string? EffectNote { get; internal set; }
    public DateOnly? RemindedOn { get; internal set; }

    /// <summary>Still counts on that day.</summary>
    public bool Holds(DateOnly on) => State == EnrolmentState.Done && !(ValidUntil < on);
}

/// <summary>How far somebody got with one item. The server counts the time; the browser only says that somebody is there.</summary>
public sealed class ItemProgress(Guid enrolmentId, Guid employmentId, Guid itemId) : TenantEntity, INotAudited
{
    public Guid EnrolmentId { get; private set; } = enrolmentId;
    public Guid EmploymentId { get; private set; } = employmentId;
    public Guid ItemId { get; private set; } = itemId;
    public int Seconds { get; private set; }
    /// <summary>Where to go on, in seconds of a video.</summary>
    public int Place { get; private set; }
    public int Furthest { get; private set; }
    public DateTimeOffset LastAt { get; private set; }
    public DateTimeOffset? DoneAt { get; private set; }

    /// <param name="spent">What the browser says.</param>
    /// <param name="lastSeen">When this person was last seen in any training, so that two windows do not count twice.</param>
    public void Report(Item item, bool isMedia, int spent, int place, bool isDone, DateTimeOffset? lastSeen, DateTimeOffset now)
    {
        // Nothing before the first sign of life counts, and nobody can claim more time than has passed.
        var passed = lastSeen is { } last ? Math.Min((now - last).TotalSeconds, 60) : 0;
        Seconds += (int)Math.Clamp(spent, 0, Math.Max(passed, 0));
        Place = Math.Clamp(place, 0, Math.Max(item.Seconds, 0));
        // Twice the usual speed is the fastest that a player offers, and a jump to the end is not watching.
        Furthest = Math.Max(Furthest, Math.Min(Place, Seconds * 2 + 5));
        LastAt = now;
        if (isDone && DoneAt is null)
        {
            if (isMedia ? Furthest < item.Seconds * 0.9 : Seconds < item.Seconds)
                throw new DomainException("training.too_early", "Please take the time that this needs. It cannot be marked as done yet.");
            DoneAt = now;
        }
    }
}

public enum CertificateState { Waiting, Valid, Revoked }

/// <summary>Names and results as they were on the day, so that the paper stays true.</summary>
public sealed class Certificate(string number, Guid enrolmentId, Guid employmentId, Guid courseId, string holder, string title, string? titleBn, decimal? percent, DateOnly issuedOn, DateOnly? validUntil, CertificateState state) : TenantEntity
{
    public string Number { get; private set; } = number;
    public Guid EnrolmentId { get; private set; } = enrolmentId;
    public Guid EmploymentId { get; private set; } = employmentId;
    public Guid CourseId { get; private set; } = courseId;
    public string Holder { get; private set; } = holder;
    public string Title { get; private set; } = title;
    public string? TitleBn { get; private set; } = titleBn;
    public decimal? Percent { get; private set; } = percent;
    public DateOnly IssuedOn { get; internal set; } = issuedOn;
    public DateOnly? ValidUntil { get; private set; } = validUntil;
    public CertificateState State { get; internal set; } = state;
    public string? Reason { get; internal set; }

    /// <summary>Letters that nobody mixes up. Long enough that it cannot be guessed.</summary>
    public static string NewNumber()
    {
        var letters = System.Security.Cryptography.RandomNumberGenerator.GetString("23456789ABCDEFGHJKMNPQRSTVWXYZ", 12);
        return $"{letters[..4]}-{letters[4..8]}-{letters[8..]}";
    }

    /// <summary>What somebody who checks a certificate sees: enough to compare it with a name they know, and no more.</summary>
    public string Initials => string.Join(' ', Holder.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => System.Globalization.StringInfo.GetNextTextElement(w) + "."));
}

/// <summary>Somebody looked a certificate up.</summary>
public sealed class CertificateCheck(Guid certificateId, DateTimeOffset at) : TenantEntity, INotAudited
{
    public Guid CertificateId { get; private set; } = certificateId;
    public DateTimeOffset At { get; private set; } = at;
}
