using Hrms.Platform;

namespace Hrms.IntegrationTests;

public class OrganizationTests(Api api) : IClassFixture<Api>, IAsyncLifetime
{
    private static string Code() => Guid.NewGuid().ToString("N")[..8];
    public Task InitializeAsync() { api.Later = default; return Task.CompletedTask; }
    public Task DisposeAsync() => InitializeAsync();

    private static object Unit(string name, string kind, Guid? parent, bool isActive = true) => new { name, kind, parentId = parent, isActive };

    [Fact]
    public async Task A_planned_change_waits_for_its_day_and_every_state_can_be_seen_again()
    {
        var c = await Company.Create(api);
        var division = await c.Hr.Create("/organization/departments", new { code = Code(), name = "Division", kind = "Division", effectiveFrom = "2026-01-01" });
        var unit = await c.Hr.Create("/organization/departments", new { code = Code(), name = "Old name", effectiveFrom = "2026-01-01" });
        await c.Hr.Ok(HttpMethod.Post, $"/organization/departments/{unit}/changes", new { data = Unit("New name", "Department", division), effectiveFrom = "2027-01-01" });
        await c.Hr.Refused("organization.planned", $"/organization/departments/{unit}/changes", new { data = Unit("Third", "Department", null), effectiveFrom = "2027-02-01" });

        async Task<(string, Guid?)> On(string day)
        {
            var found = (await c.Hr.Get($"/organization/departments{day}")).AsArray().Single(d => (Guid)d!["id"]! == unit)!;
            return ((string)found["name"]!, (Guid?)found["parentId"]);
        }
        Assert.Equal(("Old name", null), await On(""));
        Assert.Equal(("New name", division), await On("?asOf=2027-01-01"));
        await api.RunDueWork();
        Assert.Equal(("Old name", null), await On(""));

        api.Later = TimeSpan.FromDays(10);
        await api.RunDueWork();
        Assert.Equal(("New name", division), await On(""));
        Assert.Equal(("Old name", null), await On("?asOf=2026-06-01"));
        Assert.DoesNotContain((await c.Hr.Get("/organization/departments?asOf=2025-06-01")).AsArray(), d => (Guid)d!["id"]! == unit);
    }

    [Fact]
    public async Task Units_cannot_stand_in_a_circle_or_under_a_narrower_one()
    {
        var c = await Company.Create(api);
        var top = await c.Hr.Create("/organization/departments", new { code = Code(), name = "Top" });
        var below = await c.Hr.Create("/organization/departments", new { code = Code(), name = "Below", parentId = top });
        await c.Hr.Refused("unit.circle", $"/organization/departments/{top}/changes", new { data = Unit("Top", "Department", below), effectiveFrom = "2026-12-27" });
        await c.Hr.Refused("unit.level", "/organization/departments", new { code = Code(), name = "X", kind = "Company", parentId = top });
        await c.Hr.Refused("unit.level", $"/organization/departments/{top}/changes", new { data = Unit("Top", "Section", null), effectiveFrom = "2026-12-27" });
        await c.Hr.Refused("unit.not_empty", $"/organization/departments/{top}/changes", new { data = Unit("Top", "Department", null, false), effectiveFrom = "2026-12-27" });
        await c.Hr.Ok(HttpMethod.Post, $"/organization/departments/{below}/changes", new { data = Unit("Below", "Department", top, false), effectiveFrom = "2026-12-27" });
        await c.Hr.Ok(HttpMethod.Post, $"/organization/departments/{top}/changes", new { data = Unit("Top", "Department", null, false), effectiveFrom = "2026-12-27" });
        Assert.Equal(403, (await c.Boss.Post($"/organization/departments/{top}/changes", new { data = Unit("Mine", "Department", null), effectiveFrom = "2026-12-27" })).Status);
    }

    [Fact]
    public async Task Seats_that_are_taken_cannot_be_removed()
    {
        var c = await Company.Create(api);
        var seat = (await c.Hr.Get($"/organization/positions/{c.ManagerSeat}"))["data"]!;
        object With(int seats, bool isActive) => new
        {
            data = new { title = "Seat", departmentId = (Guid)seat["departmentId"]!, gradeId = (Guid)seat["gradeId"]!, approvedHeadcount = seats, isActive }, effectiveFrom = "2026-12-27",
        };
        await c.Hr.Refused("position.held", $"/organization/positions/{c.ManagerSeat}/changes", With(1, true));
        await c.Hr.Refused("position.held", $"/organization/positions/{c.ManagerSeat}/changes", With(2, false));
        await c.Hr.Ok(HttpMethod.Post, $"/organization/positions/{c.ManagerSeat}/changes", With(3, true));

        // Planned today, impossible on the day: it is not made, and HR is told why.
        await c.Hr.Ok(HttpMethod.Post, $"/organization/positions/{c.ManagerSeat}/changes",
            new { data = new { title = "Seat", departmentId = (Guid)seat["departmentId"]!, gradeId = (Guid)seat["gradeId"]!, approvedHeadcount = 1, isActive = false }, effectiveFrom = "2027-01-01" });
        api.Later = TimeSpan.FromDays(10);
        await api.RunDueWork();
        Assert.Contains("position.held", (await c.Hr.Get("/organization/planned")).ToString());
        await c.Hr.Ok(HttpMethod.Post, $"/organization/positions/{c.ManagerSeat}/cancel-planned", new { });
        Assert.DoesNotContain(c.ManagerSeat.ToString(), (await c.Hr.Get("/organization/planned")).ToString());
    }

    [Fact]
    public async Task Lists_and_the_manpower_plan_are_kept()
    {
        var c = await Company.Create(api);
        var place = await c.Hr.Create("/organization/lists", new { kind = "Location", code = Code(), name = "Dhaka", nameBn = "ঢাকা" });
        await c.Hr.Create("/organization/departments", new { code = Code(), name = "Office", locationId = place });
        Assert.Equal(404, (await c.Hr.Post("/organization/departments", new { code = Code(), name = "Office", costCentreId = place })).Status);
        await c.Hr.Ok(HttpMethod.Put, $"/organization/plan/2027/{c.ManagerSeat}", new { headcount = 4, note = "Growth" });
        await c.Hr.Ok(HttpMethod.Put, $"/organization/plan/2027/{c.ManagerSeat}", new { headcount = 5 });
        Assert.Contains((await c.Hr.Get("/organization/plan/2027")).AsArray(), l => (Guid)l!["positionId"]! == c.ManagerSeat && (int)l["headcount"]! == 5);
    }

    [Fact]
    public async Task An_entry_goes_only_while_nothing_points_at_it()
    {
        var c = await Company.Create(api);
        async Task<List<string>> Uses(string path) => (await c.Hr.Get($"{path}/uses")).AsArray().Select(u => (string)u!["where"]!).Order().ToList();
        async Task<string> List(string kind) => $"/organization/lists/{await c.Hr.Create("/organization/lists", new { kind, code = Code(), name = kind })}";
        static Guid Id(string path) => Guid.Parse(path[^36..]);

        // Made by mistake: gone, and only once.
        var wrong = await List("Location");
        Assert.Equal(403, (await c.Boss.Send(HttpMethod.Delete, wrong)).Status);
        Assert.Empty(await Uses(wrong));
        await c.Hr.Ok(HttpMethod.Delete, wrong);
        Assert.Equal(404, (await c.Hr.Send(HttpMethod.Delete, wrong)).Status);
        Assert.DoesNotContain(wrong[^36..], (await c.Hr.Get("/organization/lists")).ToString());

        // A place is held by a unit and, inside a stored text, by a position.
        var (place, cost, family) = (await List("Location"), await List("CostCentre"), await List("JobFamily"));
        var unit = await c.Hr.Create("/organization/departments", new { code = Code(), name = "Office", locationId = Id(place) });
        var grade = $"/organization/grades/{await c.Hr.Create("/organization/grades", new { code = Code(), name = "Grade", rank = 5 })}";
        await c.Hr.Create("/organization/positions", new
        {
            code = Code(), title = "Clerk", departmentId = unit, gradeId = Id(grade), approvedHeadcount = 1, jobFamilyId = Id(family), more = new { kind = "Regular", costCentreId = Id(cost) },
        });
        Assert.Equal(["Department"], await Uses(place));
        Assert.Equal("Office", (string)(await c.Hr.Get($"{place}/uses"))[0]!["names"]![0]!);
        foreach (var path in new[] { cost, family, grade })
            Assert.Equal(["Position"], await Uses(path));
        foreach (var path in new[] { place, cost, family, grade })
            await c.Hr.Refused("entry.in_use", path, null, HttpMethod.Delete);

        // Let go today, but the past still names it.
        await c.Hr.Ok(HttpMethod.Post, $"/organization/departments/{unit}/changes", new { data = Unit("Office", "Department", null), effectiveFrom = "2026-12-27" });
        Assert.Equal(["OrgVersion"], await Uses(place));
        await c.Hr.Refused("entry.in_use", place, null, HttpMethod.Delete);

        // Another customer neither sees nor removes it.
        var other = await Company.Create(api, "beta");
        Assert.Equal(404, (await other.Hr.Send(HttpMethod.Delete, family)).Status);
    }

    [Fact]
    public async Task A_reason_goes_only_while_no_history_rule_or_program_needs_it()
    {
        var c = await Company.Create(api);
        async Task<string> Reason(string kind, string code) => $"/event-reasons/{await c.Hr.Create("/event-reasons", new { @event = kind, code, name = code })}";
        var free = await Reason("Transfer", "T" + Code());
        await c.Hr.Ok(HttpMethod.Delete, free);
        var all = (await c.Hr.Get("/event-reasons")).AsArray();
        Assert.DoesNotContain(free[^36..], all.ToString());
        var history = 0;
        foreach (var hire in all.Where(r => (string)r!["event"]! == "Hire"))
        {
            if (!(await c.Hr.Get($"/event-reasons/{hire!["id"]}/uses")).ToString().Contains("EmployeeHistory"))
                continue;
            history++;
            await c.Hr.Refused("entry.in_use", $"/event-reasons/{hire["id"]}", null, HttpMethod.Delete);
        }
        Assert.True(history > 0);
        var resigned = all.Single(r => (string)r!["code"]! == "RESIGNED")!;
        Assert.Contains("Program", (await c.Hr.Get($"/event-reasons/{resigned["id"]}/uses")).ToString());
        await c.Hr.Refused("entry.in_use", $"/event-reasons/{resigned["id"]}", null, HttpMethod.Delete);
    }
}
