using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Accounts;

internal sealed class AccountChecks(HrmsDbContext db, ICurrentUser user, IEmployeeDirectory employees, AccountService service) : ISetupSteps, IDataCheck
{
    public async Task<IReadOnlyList<SetupStep>> StepsAsync(CancellationToken ct)
    {
        var active = await db.Set<Account>().Where(a => a.IsActive).Select(a => new { a.Roles, a.EmploymentId }).ToListAsync(ct);
        bool Has(string role) => active.Any(a => a.Roles.Contains(role));
        var linked = active.Select(a => a.EmploymentId).OfType<Guid>().ToHashSet();
        var without = (await employees.EveryoneAsync(ct)).Count(e => !linked.Contains(e.Id));
        return
        [
            new(20, "keyPeople", Has(Roles.HrAdmin) && Has(Roles.HrHead) && Has(Roles.Payroll) && Has(Roles.Management), "/accounts"),
            new(21, "secondStep", (await service.RowAsync(ct))?.Data.SecondStep is { } step && step != SecondStep.Nobody, "/accounts?tab=rules"),
            new(90, "accounts", linked.Count > 0 && without == 0, "/accounts", without),
        ];
    }

    public async Task<IReadOnlyList<Flaw>> FlawsAsync(CancellationToken ct)
    {
        var link = user.IsInRole(Roles.Administrator) ? "/accounts" : null;
        var people = await employees.EveryoneAsync(ct);
        var linked = (await db.Set<Account>().Where(a => a.IsActive && a.EmploymentId != null).Select(a => a.EmploymentId!.Value).ToListAsync(ct)).ToHashSet();
        var left = await employees.LeftAsync(linked, ct);
        var names = await employees.NamesAsync(left, ct);
        return people.Where(p => !linked.Contains(p.Id)).Select(p => new Flaw("NoUser", p.FullName, link ?? $"/employees/{p.Id}"))
            .Concat(left.Select(id => new Flaw("LeftWithUser", names[id], link ?? $"/employees/{id}"))).ToList();
    }
}
