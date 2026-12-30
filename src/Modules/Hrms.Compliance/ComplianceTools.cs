using System.ComponentModel;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Compliance;

/// <summary>Duties, confirmations and numbers of incidents. Disciplinary cases are not here on purpose.</summary>
internal sealed class ComplianceTools(HrmsDbContext db, ICurrentUser user, BusinessCalendar calendar, DutyService duties, IPolicyConfirmations policies) : IAssistantTools
{
    private readonly List<AssistantForm> _forms = [];

    public IReadOnlyList<AssistantForm> Forms => _forms;

    public IEnumerable<AssistantTool> Tools =>
    [
        new("get_compliance_duties", "What the company must do for the law and the authorities: what is late, what comes in the next days, who does it and whether proof is there. Others than officers see their own.", Duties),
        new("get_policy_confirmations", "How many people have confirmed each policy that needs it. Only for HR and compliance.", Confirmations),
        new("get_incident_numbers", "Numbers of accidents and other incidents of the last 12 months by kind, and what is still to be done. Only for HR and compliance.", Incidents),
        new("prepare_incident_report", "Fills in the form to report an accident, a near miss or another incident. It sends nothing.", Prepare),
    ];

    private async Task<object> Duties([Description("How many days ahead, 1 to 365.")] int days = 60, CancellationToken ct = default)
    {
        var (today, all) = (calendar.Today, duties.IsOfficer);
        var until = today.AddDays(Math.Clamp(days, 1, 365));
        var (rules, tasks) = (await duties.DutiesAsync(ct), await db.Set<DutyTask>().AsNoTracking().Where(t => t.State == DutyState.Open && t.Due <= until && (all || t.OwnerId == user.EmploymentId)).OrderBy(t => t.Due).Take(100).ToListAsync(ct));
        var ids = tasks.Select(t => t.Id).ToList();
        var proof = (await db.Set<ComplianceFile>().Where(f => f.Owner == FileOwner.DutyTask && ids.Contains(f.OwnerId)).Select(f => f.OwnerId).ToListAsync(ct)).ToHashSet();
        return tasks.Select(t => new { Duty = rules[t.DutyId].In(duties.IsBangla), Area = rules[t.DutyId].Area.ToString(), rules[t.DutyId].Source, t.Due, IsLate = t.Due < today, NeedsProof = rules[t.DutyId].NeedsProof, HasProof = proof.Contains(t.Id) });
    }

    private async Task<object> Confirmations(CancellationToken ct = default)
    {
        duties.RequireOfficer();
        return (await policies.StateAsync(ct)).Select(p => new { Policy = p.Title, p.Version, InForceSince = p.Since, p.Needed, p.Confirmed, Missing = p.Missing.Count });
    }

    private async Task<object> Incidents(CancellationToken ct = default)
    {
        duties.RequireOfficer();
        var (today, since) = (calendar.Today, calendar.LocalNow.AddYears(-1));
        var all = await db.Set<Incident>().AsNoTracking().Where(i => i.At >= since).ToListAsync(ct);
        return new
        {
            Total = all.Count, Open = all.Count(i => i.State != IncidentState.Closed), PeopleHurt = all.Sum(i => i.Hurt), all.OrderByDescending(i => i.At).FirstOrDefault(i => i.Kind == IncidentKind.Accident)?.At, LostDays = all.Sum(i => i.LostDays),
            ByKind = all.GroupBy(i => i.Kind).ToDictionary(g => g.Key.ToString(), g => g.Count()), ActionsOpen = all.Sum(i => i.Actions.Count(a => a.DoneOn is null)), ActionsLate = all.Sum(i => i.Actions.Count(a => a.DoneOn is null && a.Due < today)),
        };
    }

    private object Prepare([Description("What happened, in the words of the person.")] string text, [Description("Where it happened.")] string? place = null, [Description("Accident, NearMiss, Fire, Security, Data or Other.")] string? kind = null)
    {
        _forms.Clear(); // the newest wish counts
        _forms.Add(new("incident", $"/compliance?tab=incidents&new=1&text={Uri.EscapeDataString(Words.Cut(text, 1000))}&place={Uri.EscapeDataString(Words.Cut(place, 200))}{(Enum.TryParse<IncidentKind>(kind, true, out var k) && Enum.IsDefined(k) ? "&kind=" + k : "")}"));
        return new { Result = "The form is filled in and shown below the answer. Nothing was sent: the person must open it, add when it happened, and send it. If somebody is hurt, help comes first." };
    }
}
