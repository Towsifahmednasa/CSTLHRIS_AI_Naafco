using Hrms.Platform;
using Hrms.Workflow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.IntegrationTests;

public class ApprovalTests(Api api) : IClassFixture<Api>
{
    [Fact]
    public async Task A_transfer_changes_the_record_only_after_the_last_approval()
    {
        var c = await Company.Create(api);
        var request = await c.Hr.Create("/employee-changes", c.Transfer(), "requestId");

        Assert.Equal(200, (await c.Boss.Decide(request, "approve")).Status);
        Assert.Equal(403, (await c.Boss.Decide(request, "approve")).Status);
        Assert.Equal(200, (await c.NewBoss.Decide(request, "approve")).Status);
        Assert.Single((await c.Hr.Get($"/employees/{c.Officer}"))["history"]!.AsArray());

        Assert.Equal(403, (await c.Hr.Decide(request, "approve")).Status); // asked for it, so may not approve it
        var (status, body) = await c.SecondHr.Decide(request, "approve");
        Assert.Equal((200, "Approved"), (status, (string)body!["status"]!));

        var before = await c.Hr.Get($"/employees/{c.Officer}?asOf=2026-12-31");
        var after = await c.Hr.Get($"/employees/{c.Officer}?asOf=2027-01-01");
        Assert.Equal((c.OfficerSeat, "2026-12-31"), ((Guid)before["assignment"]!["positionId"]!, (string)before["assignment"]!["effectiveTo"]!));
        Assert.Equal((c.TargetSeat, c.OtherManager), ((Guid)after["assignment"]!["positionId"]!, (Guid)after["assignment"]!["managerId"]!));
        Assert.Equal(409, (await c.SecondHr.Decide(request, "approve")).Status);
    }

    [Fact]
    public async Task Sending_back_voids_earlier_approvals_and_old_content_cannot_be_approved()
    {
        var c = await Company.Create(api);
        var request = await c.Hr.Create("/employee-changes", c.Transfer(), "requestId");
        await c.Boss.Decide(request, "approve");
        var oldHash = (string)(await c.Boss.Get($"/approvals/{request}"))["payloadHash"]!;

        Assert.Equal(422, (await c.NewBoss.Decide(request, "return")).Status); // no reason given
        Assert.Equal(200, (await c.NewBoss.Decide(request, "return", "Start later")).Status);
        Assert.Equal(202, (await c.Hr.Post($"/employee-changes/{request}/resubmit", c.Transfer("2027-02-01"))).Status);

        Assert.Equal(409, (await c.Boss.Post($"/approvals/{request}/approve", new { payloadHash = oldHash })).Status);
        Assert.Equal(403, (await c.NewBoss.Decide(request, "approve")).Status); // starts again at the first step
        Assert.Equal(200, (await c.Boss.Decide(request, "approve")).Status);
    }

    [Fact]
    public async Task A_rejected_request_changes_nothing()
    {
        var c = await Company.Create(api);
        var request = await c.Hr.Create("/employee-changes", c.Transfer(), "requestId");
        Assert.Equal(200, (await c.Boss.Decide(request, "reject", "Not now")).Status);
        Assert.Single((await c.Hr.Get($"/employees/{c.Officer}"))["history"]!.AsArray());
    }

    [Fact]
    public async Task Two_approvers_at_the_same_moment_do_not_both_count()
    {
        var c = await Company.Create(api);
        var request = await c.Hr.Create("/employee-changes", c.Transfer(), "requestId");
        await c.Boss.Decide(request, "approve");
        await c.NewBoss.Decide(request, "approve");

        var results = await Task.WhenAll(
            Enumerable.Range(2, 4).Select(i => api.As(c.Tenant, "hr" + i, null, Roles.HrAdmin).Decide(request, "approve")));
        Assert.Single(results, r => r.Status == 200);
        Assert.All(results.Where(r => r.Status != 200), r => Assert.Equal(409, r.Status));
        Assert.Equal(2, (await c.Hr.Get($"/employees/{c.Officer}"))["history"]!.AsArray().Count);
    }

    [Fact]
    public async Task Repeating_a_submission_does_not_make_a_second_request()
    {
        var c = await Company.Create(api);
        var key = Guid.NewGuid().ToString();
        var first = await c.Hr.Post("/employee-changes", c.Transfer(), key);
        var again = await c.Hr.Post("/employee-changes", c.Transfer(), key);
        Assert.Equal((string)first.Body!["requestId"]!, (string)again.Body!["requestId"]!);
        Assert.Equal(409, (await c.Hr.Post("/employee-changes", c.Transfer("2027-03-01"), key)).Status);
    }

    [Fact]
    public async Task A_running_request_keeps_the_route_it_started_with()
    {
        var c = await Company.Create(api, "gamma"); // its own database, so other tests keep the default route
        var running = await c.Hr.Create("/employee-changes", c.Transfer(), "requestId");
        var change = await c.Hr.Send(HttpMethod.Put, "/workflow-definitions/employee.transfer",
            new { steps = new[] { new { kind = "Role", role = Roles.HrHead } } });
        Assert.Equal((200, 2), (change.Status, (int)change.Body!["version"]!));

        var next = await c.Hr.Create("/employee-changes", c.Transfer(), "requestId");
        Assert.Equal(3, (await c.Hr.Get($"/approvals/{running}"))["steps"]!.AsArray().Count);
        Assert.Single((await c.Hr.Get($"/approvals/{next}"))["steps"]!.AsArray());

        await api.Migrate("gamma"); // an update must not put the default route back
        await using var services = api.ServicesOf("gamma");
        var definitions = services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>().Set<WorkflowDefinition>();
        Assert.Equal(2, (await definitions.SingleAsync(d => d.TransactionType == "employee.transfer" && d.IsActive)).Version);
    }
}
