using System.Text.Json.Nodes;
using Hrms.Platform;

namespace Hrms.IntegrationTests;

public class WorkflowTests(Api api) : IClassFixture<Api>
{
    private Caller Administrator(string tenant) => api.As(tenant, "admin", null, Roles.Administrator);

    /// <summary>An account like the one the caller's token speaks of.</summary>
    private Task<Guid> Account(Company c, string user, Guid? employment, params string[] roles) =>
        Administrator(c.Tenant).Create("/accounts", new { userName = user, displayName = user, employmentId = employment, roles });

    private Task Managers(Company c) => Task.WhenAll(Account(c, "boss" + c.Manager, c.Manager), Account(c, "boss" + c.OtherManager, c.OtherManager));

    private static Task Steps(Company c, string type, params object[] steps) => c.Hr.Ok(HttpMethod.Put, $"/workflow-definitions/{type}", new { steps });

    private static async Task<bool> CanDecide(Caller caller, Guid request)
    {
        var (status, body) = await caller.Send(HttpMethod.Get, $"/approvals/{request}");
        return status == 200 && (bool)body!["canDecide"]!;
    }

    private static object Leave(Company c, string reason = "TERMINATED") =>
        new { employmentId = c.Officer, @event = "Separation", date = "2027-01-31", reasonCode = reason };

    [Fact]
    public async Task Steps_at_the_same_time_wait_for_each_other_and_a_condition_can_add_one()
    {
        var c = await Company.Create(api, "beta");
        await Steps(c, "employee.separation",
            new { kind = "CurrentManager" }, new { kind = "Role", role = Roles.HrHead, withPrevious = true },
            new { kind = "Role", role = Roles.Management, condition = new { fact = "reason", comparison = "Is", value = "TERMINATED" } });
        var head = api.As(c.Tenant, "head", null, Roles.HrHead);
        var top = api.As(c.Tenant, "top", null, Roles.Management);

        var request = await c.Hr.Create("/employee-changes/status", Leave(c), "requestId");
        Assert.True(await CanDecide(c.Boss, request) && await CanDecide(head, request));
        Assert.Equal("Pending", (string)(await head.Decide(request, "approve")).Body!["status"]!);
        Assert.False(await CanDecide(top, request)); // the manager has not decided yet
        await c.Boss.Decide(request, "approve");
        Assert.Equal("Approved", (string)(await top.Decide(request, "approve")).Body!["status"]!);

        var other = await Company.Create(api, "beta");
        var retired = await other.Hr.Create("/employee-changes/status", Leave(other, "RETIRED"), "requestId");
        await head.Decide(retired, "return", "Wait");
        Assert.False(await CanDecide(other.Boss, retired)); // one answer ends the step for both
        Assert.Equal(2, (await other.Hr.Get($"/approvals/{retired}"))["steps"]!.AsArray().Count);

        await c.Hr.Refused("workflow.condition", "/workflow-definitions/employee.separation",
            new { steps = new[] { new { kind = "CurrentManager", condition = new { fact = "salary", comparison = "AtLeast", value = "1" } } } }, HttpMethod.Put);
        await c.Hr.Refused("workflow.first", "/workflow-definitions/employee.separation",
            new { steps = new[] { new { kind = "CurrentManager", withPrevious = true } } }, HttpMethod.Put);
    }

    [Fact]
    public async Task The_inbox_shows_short_requests_in_full_and_the_search_finds_what_the_caller_may_open()
    {
        var c = await Company.Create(api);
        var request = await c.Hr.Create("/employee-changes/status", Leave(c), "requestId");
        var row = (await c.Boss.Get("/approvals/inbox")).AsArray().Single(r => (Guid)r!["id"]! == request)!;
        Assert.Null(row["short"]); // the end of an employment is worth a look of its own
        Assert.Equal((string)(await c.Boss.Get($"/approvals/{request}"))["payloadHash"]!, (string)row["payloadHash"]!);

        // By the name of the manager who sent it, which nobody else has.
        var other = await Company.Create(api);
        request = await other.Boss.Create("/employee-changes/status", Leave(other), "requestId");
        var name = "boss" + other.Manager;
        async Task<bool> Finds(Caller caller) => (await caller.Get($"/search?text={name}")).AsArray().Any(f => (string)f!["kind"]! == "Request" && (string)f["link"]! == $"/approvals/{request}");
        Assert.True(await Finds(other.Hr) && await Finds(other.Boss));
        Assert.False(await Finds(api.As(c.Tenant, "stranger" + c.Officer)) || await Finds(c.Boss));
        Assert.Empty((await c.Hr.Get("/search?text=a")).AsArray());

        var word = "Zq" + c.Officer.ToString("N")[..8];
        var hr = api.As(c.Tenant, "hr1", null, Roles.HrAdmin);
        var policy = await hr.Create("/policies", new { code = word, title = "Travel " + word, audience = "Everyone" });
        Assert.Empty((await hr.Get($"/search?text={word}")).AsArray()); // nothing is in force yet
        Assert.NotEqual(Guid.Empty, policy);
    }

    [Fact]
    public async Task A_step_finds_the_head_of_the_unit_or_a_named_employee()
    {
        var c = await Company.Create(api, "gamma");
        await Managers(c);
        var unit = (Guid)(await c.Hr.Get("/organization/positions")).AsArray().Single(p => (Guid)p!["id"]! == c.OfficerSeat)!["departmentId"]!;
        var detail = await c.Hr.Get($"/organization/departments/{unit}");
        var data = detail["data"]!.DeepClone();
        data["headPositionId"] = c.ManagerSeat;
        await c.Hr.Ok(HttpMethod.Post, $"/organization/departments/{unit}/changes", new { data, effectiveFrom = "2026-12-27" });
        await Steps(c, "employee.confirmation", new { kind = "DepartmentHead" }, new { kind = "Person", targetId = c.OtherManager });

        var request = await c.Hr.Create("/employee-changes/status",
            new { employmentId = c.Officer, @event = "Confirmation", date = "2026-12-27", reasonCode = "COMPLETED" }, "requestId");
        var steps = (await c.Hr.Get($"/approvals/{request}"))["steps"]!.AsArray();
        Assert.Contains((string)steps[0]!["approverName"]!, new[] { "Manager", "Other" });
        Assert.Equal("Other", (string)steps[1]!["approverName"]!);
        await c.Hr.Refused("workflow.no_account", "/workflow-definitions/employee.confirmation",
            new { steps = new[] { new { kind = "Person", targetId = c.Officer } } }, HttpMethod.Put);
    }

    [Fact]
    public async Task Steps_can_be_tried_before_they_are_saved()
    {
        var c = await Company.Create(api);
        await Managers(c);
        object[] steps = [new { kind = "CurrentManager" }, new { kind = "Role", role = "HrHead", condition = new { fact = "reason", comparison = "Is", value = "TERMINATED" } }, new { kind = "Person", targetId = c.OtherManager, withPrevious = true }];
        async Task<List<string>> Try(object? facts, Guid about, bool byThemselves = true)
        {
            var (status, body) = await c.Hr.Post("/workflow-definitions/employee.separation/try", new { steps, employmentId = about, byThemselves, facts });
            Assert.True(status == 200, body?.ToJsonString());
            return body!.AsArray().Select(s => (string)s!["result"]! + ((string?)s["name"] is { } name ? " " + name : (bool)s["isHrInstead"]! ? " HR" : "")).ToList();
        }
        Assert.Equal(["Decides Manager", "NotNeeded", "Decides Other"], await Try(new { reason = "RETIRED" }, c.Officer));
        Assert.Equal("Decides", (await Try(null, c.Officer))[1]); // not known counts as needed
        Assert.Equal(["PassedOver HR", "NotNeeded", "Decides HR"], await Try(new { reason = "RETIRED" }, c.OtherManager)); // nobody decides about themselves, and HR decides once
        await c.Hr.Refused("workflow.condition", "/workflow-definitions/employee.separation/try", new { steps, employmentId = c.Officer, facts = new { nothing = "1" } });
        Assert.Equal(403, (await c.Boss.Post("/workflow-definitions/employee.separation/try", new { steps, employmentId = c.Officer })).Status);
    }

    [Fact]
    public async Task A_stand_in_decides_for_the_other_person_and_never_about_their_own_matters()
    {
        var c = await Company.Create(api);
        await Managers(c);
        var request = await c.Hr.Create("/employee-changes/status", Leave(c, "RETIRED"), "requestId");
        Assert.False(await CanDecide(c.NewBoss, request));
        var delegation = await c.Boss.Create("/delegations", new { toEmploymentId = c.OtherManager, start = "2026-12-27", end = "2026-12-31", note = "Holiday" });
        Assert.True(await CanDecide(c.NewBoss, request));
        Assert.Equal("boss" + c.Manager, (string)(await c.NewBoss.Get("/approvals/inbox")).AsArray().Single()!["forName"]!);

        // What the absent person asked for is still not theirs to decide, nor anybody's in their place.
        var own = await c.Boss.Create("/employee-changes", c.Transfer(), "requestId");
        var step = (await c.Hr.Get($"/approvals/{own}"))["steps"]!.AsArray();
        Assert.Equal("Skipped", (string)step[0]!["state"]!);

        Assert.Equal(200, (await c.NewBoss.Decide(request, "approve")).Status);
        var decided = (await c.Hr.Get($"/approvals/{request}"))["steps"]![0]!;
        Assert.Equal("boss" + c.Manager, (string)decided["decidedForName"]!);

        var second = await Company.Create(api);
        await c.Boss.Refused("delegation.self", "/delegations", new { toEmploymentId = c.Manager, start = "2026-12-27", end = "2026-12-31" });
        await c.Boss.Refused("delegation.dates", "/delegations", new { toEmploymentId = c.OtherManager, start = "2026-12-01", end = "2026-12-31" });
        Assert.Equal(403, (await c.Boss.Post("/delegations", new { fromEmploymentId = second.Manager, toEmploymentId = c.OtherManager, start = "2026-12-27", end = "2026-12-31" })).Status);

        Assert.Equal(404, (await second.Boss.Post($"/delegations/{delegation}/stop", new { })).Status);
        var third = await c.Hr.Create("/employee-changes", c.Transfer("2027-01-15"), "requestId");
        Assert.True(await CanDecide(c.NewBoss, third));
        await c.Boss.Ok(HttpMethod.Post, $"/delegations/{delegation}/stop", new { });
        Assert.False(await CanDecide(c.NewBoss, third));
    }

    [Fact]
    public async Task A_role_is_handed_over_only_by_the_person_who_holds_it()
    {
        var c = await Company.Create(api);
        await Managers(c);
        var name = "head" + c.Officer.ToString("N")[..8];
        await Account(c, name, c.Officer, Roles.HrHead);
        var head = api.As(c.Tenant, name, c.Officer, Roles.HrHead);
        var body = new { employmentId = c.OtherManager, @event = "Separation", date = "2027-01-31", reasonCode = "RETIRED" };
        var request = await c.Hr.Create("/employee-changes/status", body, "requestId");
        await c.SecondHr.Decide(request, "approve"); // no manager, so HR

        await c.Hr.Create("/delegations", new { fromEmploymentId = c.Officer, toEmploymentId = c.Manager, start = "2026-12-27", end = "2026-12-31" });
        Assert.False(await CanDecide(c.Boss, request));
        await head.Create("/delegations", new { toEmploymentId = c.Manager, start = "2026-12-27", end = "2026-12-31" });
        Assert.True(await CanDecide(c.Boss, request));
        Assert.Equal(403, (await c.Boss.Send(HttpMethod.Get, "/approvals/open")).Status); // only the steps, not the rest of the role
    }

    [Fact]
    public async Task Late_steps_are_reminded_and_then_go_on()
    {
        var c = await Company.Create(api, "gamma");
        await Managers(c);
        var name = "late" + c.Officer.ToString("N")[..8];
        await Account(c, name, null, Roles.HrHead);
        await Steps(c, "employee.separation", new { kind = "CurrentManager", remindAfterDays = 2, escalateAfterDays = 4, escalateTo = Roles.HrHead });
        var request = await c.Hr.Create("/employee-changes/status", Leave(c, "RETIRED"), "requestId");
        Assert.Equal(["Waiting"], await News(c.Boss, request));
        try
        {
            api.Later = TimeSpan.FromDays(3);
            await api.RunDueWork();
            await api.RunDueWork();
            Assert.Equal(["Reminder", "Waiting"], await News(c.Boss, request)); // once, not at every run

            api.Later = TimeSpan.FromDays(5);
            await api.RunDueWork();
        }
        finally
        {
            api.Later = default;
        }
        Assert.False(await CanDecide(c.Boss, request));
        var head = api.As(c.Tenant, name, null, Roles.HrHead);
        Assert.Equal(["Waiting"], await News(head, request));
        Assert.Equal(["Reminded", "Escalated"], (await head.Get($"/approvals/{request}"))["events"]!.AsArray().Select(e => (string)e!["kind"]!));
        Assert.Equal(200, (await head.Decide(request, "approve")).Status);

        var mine = await head.Get("/notifications");
        await head.Ok(HttpMethod.Post, "/notifications/read", new { });
        Assert.True((int)mine["unread"]! > 0);
        Assert.Equal(0, (int)(await head.Get("/notifications"))["unread"]!);
    }

    private static async Task<IEnumerable<string>> News(Caller caller, Guid request) => (await caller.Get("/notifications"))["items"]!.AsArray()
        .Where(n => (string)n!["link"]! == $"/approvals/{request}").Select(n => (string)n!["kind"]!).Order().ToList();

    [Fact]
    public async Task HR_gives_a_step_to_somebody_else_but_not_in_their_own_request()
    {
        var c = await Company.Create(api);
        await Managers(c);
        var request = await c.Hr.Create("/employee-changes/status", Leave(c, "RETIRED"), "requestId");
        var task = (Guid)(await c.Hr.Get($"/approvals/{request}"))["steps"]![0]!["id"]!;
        var body = new { taskId = task, employmentId = c.OtherManager, comment = "On sick leave" };
        Assert.Equal(403, (await c.Hr.Post($"/approvals/{request}/reassign", body)).Status);
        Assert.Equal(403, (await c.Boss.Post($"/approvals/{request}/reassign", body)).Status);
        await c.SecondHr.Refused("workflow.no_account", $"/approvals/{request}/reassign", new { taskId = task, employmentId = c.Officer, comment = "x" });
        await c.SecondHr.Ok(HttpMethod.Post, $"/approvals/{request}/reassign", body);
        Assert.False(await CanDecide(c.Boss, request));
        Assert.Equal(200, (await c.NewBoss.Decide(request, "approve")).Status);
    }

    [Fact]
    public async Task A_withdrawn_request_leaves_every_list()
    {
        var c = await Company.Create(api);
        await Managers(c);
        var request = await c.Hr.Create("/employee-changes/status", Leave(c, "RETIRED"), "requestId");
        Assert.Equal(403, (await c.Boss.Post($"/approvals/{request}/withdraw", new { })).Status);
        Assert.Contains((await c.Hr.Get("/approvals/open")).AsArray(), r => (Guid)r!["id"]! == request);
        await c.Hr.Ok(HttpMethod.Post, $"/approvals/{request}/withdraw", new { comment = "Changed their mind" });
        Assert.DoesNotContain((await c.Boss.Get("/approvals/inbox")).AsArray(), r => (Guid)r!["id"]! == request);
        Assert.Equal(409, (await c.Hr.Post($"/approvals/{request}/withdraw", new { })).Status);
        // The employee can be asked about again.
        await c.Hr.Create("/employee-changes/status", Leave(c, "RETIRED"), "requestId");
    }
}
