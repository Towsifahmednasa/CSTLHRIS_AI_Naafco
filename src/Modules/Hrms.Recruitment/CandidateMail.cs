using System.Globalization;
using System.Xml.Linq;
using Hrms.Contracts;
using Hrms.Platform;

namespace Hrms.Recruitment;

public enum InterviewNews { Planned, Moved, Cancelled }

/// <summary>What a candidate gets by email. In English and Bangla, because nobody asked which one they read. The caller saves.</summary>
public sealed class CandidateMail(IEmail email, ICurrentUser user, TenantCatalog tenants, BusinessCalendar calendar, IPositionDirectory positions)
{
    private string Company => tenants.Get(user.TenantId).Name;
    private string? StatusPage => tenants.Get(user.TenantId).Link($"/careers/{user.TenantId}/status");

    private async Task<string> PositionAsync(Requisition requisition, CancellationToken ct) => (await positions.GetAsync([requisition.PositionId], ct))[requisition.PositionId].MainTitle;

    public async Task ReceivedAsync(JobApplication application, Requisition requisition, string code, CancellationToken ct)
    {
        var position = await PositionAsync(requisition, ct);
        email.Send(application.Candidate.Email, $"{Company}: {position}", $"""
            Dear {application.Candidate.FullName},

            We have received your application for {position} ({requisition.Number}) at {Company}. Thank you.
            With this code you can follow it, write to us or withdraw: {code}
            {StatusPage}

            {Company}-এ {position} ({requisition.Number}) পদে আপনার আবেদন আমরা পেয়েছি। ধন্যবাদ।
            এই কোড দিয়ে আপনি আবেদনের অবস্থা দেখতে, আমাদের লিখতে বা আবেদন ফিরিয়ে নিতে পারবেন: {code}
            """, application.Id);
    }

    /// <summary>Goes to the owner of the address only, so it may say what the screen must not: that they had applied before.</summary>
    public async Task AgainAsync(JobApplication first, Requisition requisition, CancellationToken ct)
    {
        // The page is open to everybody, and nobody shall fill the letter box of somebody else.
        if ((await email.AboutAsync(first.Id, ct)).Any(e => e.At > calendar.Now.AddDays(-1)))
            return;
        var position = await PositionAsync(requisition, ct);
        email.Send(first.Candidate.Email, $"{Company}: {position}", $"""
            Dear {first.Candidate.FullName},

            You had already applied for {position} ({requisition.Number}) at {Company}. Your first application stays, and so does its code.
            {StatusPage}

            আপনি {Company}-এ {position} ({requisition.Number}) পদে আগেই আবেদন করেছেন। প্রথম আবেদন ও তার কোড আগের মতোই আছে।
            """, first.Id);
    }

    public async Task InterviewAsync(JobApplication application, Requisition requisition, Interview interview, InterviewNews news, CancellationToken ct)
    {
        var position = await PositionAsync(requisition, ct);
        var when = calendar.Local(interview.At).ToString("d MMMM yyyy, HH:mm", CultureInfo.InvariantCulture);
        var (english, bangla) = news switch
        {
            InterviewNews.Planned => ("We invite you to an interview", "আপনাকে সাক্ষাৎকারে আমন্ত্রণ জানাচ্ছি"),
            InterviewNews.Moved => ("Your interview has changed. These are the new details", "আপনার সাক্ষাৎকারের তথ্য বদলেছে। নতুন তথ্য নিচে"),
            _ => ("This interview will not take place", "এই সাক্ষাৎকারটি হচ্ছে না"),
        };
        email.Send(application.Candidate.Email, $"{Company}: {position}", $"""
            Dear {application.Candidate.FullName},

            {english}: {position}, {Company}.
            {when} ({interview.Minutes} minutes)
            {interview.Place}

            {bangla}: {position}, {Company}।
            {when} ({interview.Minutes} মিনিট)
            """, application.Id, news == InterviewNews.Cancelled ? null : Invitation($"{position}, {Company}", interview));
    }

    /// <summary>Asks the candidate to take one of several times on the career page.</summary>
    public async Task ChooseAsync(JobApplication application, Requisition requisition, string code, CancellationToken ct)
    {
        var position = await PositionAsync(requisition, ct);
        email.Send(application.Candidate.Email, $"{Company}: {position}", $"""
            Dear {application.Candidate.FullName},

            We invite you to an interview: {position}, {Company}.
            Please choose the time that suits you. You need this code, which replaces any earlier one: {code}
            {StatusPage}

            আপনাকে সাক্ষাৎকারে আমন্ত্রণ জানাচ্ছি: {position}, {Company}।
            আপনার সুবিধামতো সময়টি বেছে নিন। এই কোডটি লাগবে, আগের কোড আর চলবে না: {code}
            """, application.Id);
    }

    /// <summary>The interview in the form that calendars read (RFC 5545).</summary>
    internal static string Invitation(string title, Interview interview)
    {
        static string Moment(DateTimeOffset at) => at.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        static string Text(string text) => text.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").ReplaceLineEndings("\\n");
        // A line may hold 75 bytes. The next one begins with a space.
        static string Line(string line)
        {
            var (result, bytes) = (new System.Text.StringBuilder(), 0);
            foreach (var rune in line.EnumerateRunes())
            {
                if ((bytes += rune.Utf8SequenceLength) > 73)
                {
                    result.Append("\r\n ");
                    bytes = 1 + rune.Utf8SequenceLength;
                }
                result.Append(rune);
            }
            return result.ToString();
        }
        return string.Join("\r\n", new[]
        {
            "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//HRMS//Interview//EN", "METHOD:PUBLISH", "BEGIN:VEVENT", $"UID:{interview.Id}", $"DTSTAMP:{Moment(interview.At.AddDays(-1))}",
            $"DTSTART:{Moment(interview.At)}", $"DTEND:{Moment(interview.At.AddMinutes(interview.Minutes))}", "SUMMARY:" + Text(title), "LOCATION:" + Text(interview.Place ?? ""), "END:VEVENT", "END:VCALENDAR", "",
        }.Select(Line));
    }

    /// <summary>HR writes in its own words.</summary>
    public void Write(JobApplication application, string? subject, string? text)
    {
        if (!email.IsOn)
            throw new DomainException("email.off", "There is no mail server for this company yet.");
        if (application.Candidate.Email is null)
            throw new DomainException("email.no_address", "There is no email address.");
        email.Send(application.Candidate.Email, Words.Text(subject), Words.Text(text, 4000), application.Id);
    }

    /// <summary>The open jobs in the form that Indeed introduced and most job sites read.</summary>
    public string Feed(IReadOnlyList<Careers.Job> jobs, string address)
    {
        // Letters that XML does not know would make the whole list unreadable.
        static XCData Text(string? text) => new(string.Concat((text ?? "").Where(c => System.Xml.XmlConvert.IsXmlChar(c) || char.IsSurrogate(c))));
        var page = $"{address.TrimEnd('/')}/careers/{user.TenantId}";
        return new XDeclaration("1.0", "utf-8", null) + "\n" + new XElement("source",
            new XElement("publisher", Text(Company)), new XElement("publisherurl", Text(page)), new XElement("lastBuildDate", calendar.Now.ToString("r", CultureInfo.InvariantCulture)),
            jobs.Select(j => new XElement("job",
                new XElement("title", Text(j.Position)), new XElement("date", Text(j.Since.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))),
                new XElement("referencenumber", Text(j.Number)), new XElement("url", Text($"{page}/{j.Number}")), new XElement("company", Text(Company)),
                new XElement("city", Text(j.Place)), new XElement("category", Text(j.Department)), new XElement("expirationdate", Text(j.Until.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))),
                new XElement("description", Text(string.Join("\n", [j.Description, "", .. j.Criteria.Select(c => "- " + c.Text)]))))));
    }
}
