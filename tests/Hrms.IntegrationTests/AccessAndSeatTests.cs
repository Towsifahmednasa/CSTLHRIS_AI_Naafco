using Hrms.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.IntegrationTests;

public class AccessAndSeatTests(Api api) : IClassFixture<Api>
{
    [Theory]
    [InlineData("beta")]  // same database
    [InlineData("gamma")] // another database
    public async Task One_customer_never_sees_another(string stranger)
    {
        var c = await Company.Create(api);
        var request = await c.Hr.Create("/employee-changes", c.Transfer(), "requestId");
        var other = api.As(stranger, "hr1", null, Roles.HrAdmin);

        Assert.Equal(404, (await other.Send(HttpMethod.Get, $"/employees/{c.Officer}")).Status);
        Assert.Equal(404, (await other.Send(HttpMethod.Get, $"/approvals/{request}")).Status);
        Assert.Equal(404, (await other.Post("/employee-changes", c.Transfer())).Status);
        Assert.Equal(0, (int)(await other.Get("/employees"))["total"]!);
        Assert.Empty((await other.Get("/organization/positions")).AsArray());
        Assert.Equal(404, (await other.Post("/employees", Company.Person("X", c.OfficerSeat, null))).Status);
    }

    [Fact]
    public async Task A_token_must_name_a_known_customer()
    {
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/v1/employees")).StatusCode);
        Assert.Equal(403, (await api.As(null, "x").Send(HttpMethod.Get, "/employees")).Status);
        Assert.Equal(403, (await api.As("nobody", "x").Send(HttpMethod.Get, "/employees")).Status);
    }

    [Fact]
    public async Task People_see_themselves_and_their_team_only()
    {
        var c = await Company.Create(api);
        var officer = api.As(c.Tenant, "officer", c.Officer);
        Assert.Equal(1, (int)(await officer.Get("/employees"))["total"]!);
        Assert.Equal(404, (await officer.Send(HttpMethod.Get, $"/employees/{c.Manager}")).Status);
        Assert.Equal(403, (await officer.Post("/employee-changes", c.Transfer())).Status);
        Assert.Equal(403, (await officer.Post("/organization/departments", new { code = "X", name = "X" })).Status);
        Assert.Equal(2, (int)(await c.Boss.Get("/employees"))["total"]!);
        Assert.Equal(1, (int)(await c.NewBoss.Get("/employees"))["total"]!);
    }

    [Fact]
    public async Task Approved_headcount_holds_when_many_hire_at_once()
    {
        var c = await Company.Create(api);
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => c.Hr.Post("/employees", Company.Person("P" + i, c.TargetSeat, null))));
        Assert.Single(results, r => r.Status == 201);
        Assert.All(results.Where(r => r.Status != 201), r => Assert.Equal((422, "position.full"), (r.Status, (string)r.Body!["code"]!)));
    }

    [Fact]
    public async Task A_seat_taken_while_waiting_stops_the_last_approval()
    {
        var c = await Company.Create(api);
        var request = await c.Hr.Create("/employee-changes", c.Transfer(), "requestId");
        await c.Boss.Decide(request, "approve");
        await c.NewBoss.Decide(request, "approve");
        await c.Hr.Create("/employees", Company.Person("Quicker", c.TargetSeat, null));

        Assert.Equal(422, (await c.SecondHr.Decide(request, "approve")).Status);
        Assert.Equal("Pending", (string)(await c.Hr.Get($"/approvals/{request}"))["status"]!);
        Assert.Single((await c.Hr.Get($"/employees/{c.Officer}"))["history"]!.AsArray());
    }

    [Fact]
    public async Task Bad_changes_are_refused_before_anybody_has_to_approve()
    {
        var c = await Company.Create(api);
        async Task Refused(string code, object body)
        {
            var (status, answer) = await c.Hr.Post("/employee-changes", body);
            Assert.Equal((422, code), (status, (string)answer!["code"]!));
        }
        await Refused("employee.reason", new { employmentId = c.Officer, @event = "Transfer", newPositionId = c.TargetSeat, effectiveFrom = "2027-01-01", reasonCode = "NEW" });
        await Refused("employee.promotion_grade", new { employmentId = c.Officer, @event = "Promotion", newPositionId = c.TargetSeat, effectiveFrom = "2027-01-01", reasonCode = "PERFORMANCE" });
        await Refused("employee.manager_circle", new { employmentId = c.Manager, @event = "Transfer", newPositionId = c.SeniorSeat, newManagerId = c.Officer, effectiveFrom = "2027-01-01", reasonCode = "BUSINESS" });
        await Refused("employee.date", c.Transfer("2024-01-01"));
    }

    [Fact]
    public async Task Every_change_is_in_the_audit_log_without_private_values()
    {
        var c = await Company.Create(api);
        await using var services = api.ServicesOf(c.Tenant);
        var logs = services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>().AuditLogs;
        Assert.Equal(("hr1", "Added"), await logs.Where(l => l.EntityId == c.Officer).Select(l => ValueTuple.Create(l.UserId, l.Action)).SingleAsync());
        Assert.False(await logs.AnyAsync(l => l.Changes.Contains("secret@example.com")));
        Assert.True(await logs.AnyAsync(l => l.Entity == "Person" && l.Changes.Contains("***")));
    }

    [Fact]
    public async Task Seat_counts_are_for_hr_and_names_are_for_everybody()
    {
        var c = await Company.Create(api);
        var officer = api.As(c.Tenant, "officer", c.Officer);
        Assert.Equal(403, (await officer.Send(HttpMethod.Get, "/position-holders")).Status);
        var seat = (await c.Hr.Get("/position-holders")).AsArray().Single(p => (Guid)p!["positionId"]! == c.OfficerSeat)!;
        Assert.Equal((1, 1), ((int)seat["today"]!, (int)seat["taken"]!));

        var found = (await officer.Get("/directory?search=Manager")).AsArray();
        Assert.NotEmpty(found);
        Assert.All(found, p => Assert.Equal(["fullName", "id", "position"], p!.AsObject().Select(x => x.Key).Order()));
    }

    [Fact]
    public async Task The_list_can_be_narrowed_to_a_department()
    {
        var c = await Company.Create(api);
        await Company.Create(api);
        var position = (await c.Hr.Get("/organization/positions")).AsArray().Single(p => (Guid)p!["id"]! == c.OfficerSeat)!;
        Assert.Equal(3, (int)(await c.Hr.Get($"/employees?departmentId={position["departmentId"]}"))["total"]!);
    }

    [Fact]
    public async Task The_list_can_be_narrowed_by_position_manager_contract_and_hire_date()
    {
        var c = await Company.Create(api);
        var unit = (await c.Hr.Get("/organization/positions")).AsArray().Single(p => (Guid)p!["id"]! == c.OfficerSeat)!["departmentId"];
        async Task<List<Guid>> Found(string filter) =>
            (await c.Hr.Get($"/employees?departmentId={unit}&{filter}"))["items"]!.AsArray().Select(e => (Guid)e!["id"]!).Order().ToList();
        List<Guid> officer = [c.Officer], managers = [.. new[] { c.Manager, c.OtherManager }.Order()];

        Assert.Equal(officer, await Found($"positionId={c.OfficerSeat}"));
        Assert.Equal(managers, await Found($"positionId={c.ManagerSeat}"));
        Assert.Empty(await Found($"positionId={c.TargetSeat}"));
        Assert.Equal(officer, await Found($"managerId={c.Manager}"));
        Assert.Equal(managers, await Found("noManager=true"));
        Assert.Equal(3, (await Found("employmentType=Permanent")).Count);
        Assert.Empty(await Found("employmentType=Intern"));

        var hired = DateOnly.Parse((string)(await c.Hr.Get($"/employees/{c.Officer}"))["hireDate"]!);
        Assert.Contains(c.Officer, await Found($"hiredFrom={hired:yyyy-MM-dd}&hiredTo={hired:yyyy-MM-dd}"));
        Assert.DoesNotContain(c.Officer, await Found($"hiredFrom={hired.AddDays(1):yyyy-MM-dd}"));
        Assert.DoesNotContain(c.Officer, await Found($"hiredTo={hired.AddDays(-1):yyyy-MM-dd}"));
        Assert.Equal(officer, await Found($"positionId={c.OfficerSeat}&managerId={c.Manager}&employmentType=Permanent&hiredTo={hired:yyyy-MM-dd}"));
    }

    [Fact]
    public async Task An_approver_sees_the_job_before_and_after()
    {
        var c = await Company.Create(api);
        var request = await c.Hr.Create("/employee-changes", c.Transfer(), "requestId");
        var seen = await c.Boss.Get($"/approvals/{request}");
        Assert.Equal(("Officer", "Manager", "Other", true, false), (
            (string)seen["subjectName"]!, (string)seen["payload"]!["before"]!["manager"]!, (string)seen["payload"]!["after"]!["manager"]!,
            (bool)seen["canDecide"]!, (bool)seen["isMine"]!));
    }
}
