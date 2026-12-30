using System.Text.Json;
using System.Text.Json.Nodes;
using Hrms.Platform;
using Microsoft.Extensions.AI;

namespace Hrms.IntegrationTests;

/// <summary>It is 27 December 2026.</summary>
public class PerformanceTests(Api api) : IClassFixture<Api>, IAsyncLifetime
{
    public Task InitializeAsync() { api.Later = default; return Task.CompletedTask; }
    public Task DisposeAsync() => InitializeAsync();

    private Caller Me(Company c) => api.As(c.Tenant, "officer" + c.Officer, c.Officer);
    private static object Text(IEnumerable<Guid> goals, IEnumerable<Guid> competencies, int value, string? strengths = null) => new
    {
        goals = goals.Select(g => new { of = g, value }), competencies = competencies.Select(x => new { of = x, value }), strengths,
    };
    private static object Write(object text, bool send = true) => new { text, send };

    private static object Goal(string title, decimal target, int weight, Guid? parent = null, Guid? id = null) =>
        new { id, title, unit = "BDT", start = 0, target, weight, due = "2026-12-31", parentId = parent };

    private static Task<Guid> Cycle(Company c, string name) =>
        c.Hr.Create("/performance/cycles", new { name, from = "2026-01-01", to = "2026-12-31", selfDue = "2027-01-10", managerDue = "2027-01-20", goalWeight = 70 });

    private static async Task<Guid> ReviewOf(Company c, Guid cycle, Guid who)
    {
        for (var page = 1; ; page++)
        {
            var items = (await c.Hr.Get($"/performance/cycles/{cycle}/people?page={page}"))["items"]!.AsArray();
            Assert.NotEmpty(items);
            if (items.SingleOrDefault(p => (Guid)p!["id"]! == who) is { } found)
                return (Guid)found["reviewId"]!;
        }
    }

    [Fact]
    public async Task A_manager_gives_one_goal_to_the_team()
    {
        var c = await Company.Create(api);
        var (me, cycle) = (Me(c), await Cycle(c, "Team"));
        await c.Hr.Create($"/performance/cycles/{cycle}/company-goals", Goal("Grow", 1000, 100));
        var parent = (Guid)(await c.Boss.Get($"/performance/cycles/{cycle}/team-goals"))["goals"]!.AsArray().Single()!["key"]!;
        object Given(string title, string start = "2026-02-01") => new
        {
            title, unit = "%", start = 0, target = 100, weight = 100, due = "2026-12-31", parentId = parent, category = "Quality", priority = "High", startOn = start,
            steps = new[] { new { id = "a", text = "Plan", due = "2026-06-30" }, new { id = "b", text = "Done", due = "2026-12-01" } },
        };
        var team = $"/performance/cycles/{cycle}/team-goals";
        await c.Boss.Refused("performance.nobody", team, new { goal = Given("Fewer errors"), employmentIds = Array.Empty<Guid>() });
        await c.Boss.Refused("performance.goal_more", team, new { goal = Given("Fewer errors", "2027-02-01"), employmentIds = new[] { c.Officer } });
        Assert.Equal(404, (await c.NewBoss.Post(team, new { goal = Given("Fewer errors"), employmentIds = new[] { c.Officer } })).Status);
        Assert.Equal(404, (await me.Post(team, new { goal = Given("Fewer errors"), employmentIds = new[] { c.Officer } })).Status);
        Assert.Empty((await c.Boss.Post(team, new { goal = Given("Fewer errors"), employmentIds = new[] { c.Officer } })).Body!["passedOver"]!.AsArray());

        var mine = $"/performance/cycles/{cycle}/goals/{c.Officer}";
        var draft = (await me.Get(mine))["draft"]!.AsArray();
        Assert.Equal(("Fewer errors", "Quality", "High", 2), ((string)draft.Single()!["title"]!, (string)draft[0]!["category"]!, (string)draft[0]!["priority"]!, draft[0]!["steps"]!.AsArray().Count));
        var request = await me.Create(mine + "/submit", draft, "requestId");
        Assert.Equal("Officer", (string)(await c.Boss.Post(team, new { goal = Given("Another"), employmentIds = new[] { c.Officer } })).Body!["passedOver"]![0]!);
        await c.Approve(request);
        var goal = (await me.Get(mine))["goals"]!.AsArray().Single()!;
        await me.Ok(HttpMethod.Post, $"/performance/goals/{goal["id"]}/progress", new { value = 30, health = "AtRisk", doneSteps = new[] { "a", "nothing" } });
        goal = (await me.Get(mine))["goals"]!.AsArray().Single()!;
        Assert.Equal(("AtRisk", "a"), ((string)goal["health"]!, (string)goal["doneSteps"]!.AsArray().Single()!));
        var served = (await c.Boss.Get(team))["goals"]![0]!["servedBy"]!.AsArray().Single()!;
        Assert.Equal(("Officer", 30, "AtRisk"), ((string)served["name"]!, (int)served["progress"]!, (string)served["health"]!));

        // What is given later joins the goals that hold.
        await c.Boss.Post(team, new { goal = Given("Another"), employmentIds = new[] { c.Officer } });
        Assert.Equal(["Fewer errors", "Another"], (await me.Get(mine))["draft"]!.AsArray().Select(g => (string)g!["title"]!));
    }

    [Fact]
    public async Task Goals_are_agreed_followed_and_changed()
    {
        var c = await Company.Create(api);
        var me = Me(c);
        Assert.Equal(403, (await me.Post("/performance/cycles", new { name = "x", from = "2026-01-01", to = "2026-12-31", selfDue = "2027-01-10", managerDue = "2027-01-20", goalWeight = 70 })).Status);
        var cycle = await Cycle(c, "Goals");
        await c.Hr.Create($"/performance/cycles/{cycle}/company-goals", Goal("Grow", 1000, 100));
        var mine = $"/performance/cycles/{cycle}/goals/{c.Officer}";
        var company = (Guid)(await me.Get(mine))["above"]!.AsArray().Single()!["key"]!;

        // Payroll finds everybody in the directory, but goals are not its business.
        Assert.Equal(404, await api.As(c.Tenant, "pay1", null, Roles.Payroll).Status(mine));
        Assert.Equal(404, await c.NewBoss.Status(mine));
        await me.Refused("performance.goals", mine + "/submit", new[] { Goal("Sell", 500, 60) });
        await me.Refused("performance.goal", mine, new[] { new { title = "Errors", unit = "errors", lowerIsBetter = true, start = 2, target = 10, weight = 100, due = "2026-12-31" } }, HttpMethod.Put);
        Assert.Equal(404, (await me.Send(HttpMethod.Put, mine, new[] { Goal("Sell", 500, 60, Guid.NewGuid()) })).Status);
        await me.Ok(HttpMethod.Put, mine, new[] { Goal("Sell", 500, 60, company) });
        var request = await me.Create(mine + "/submit", new[] { Goal("Sell", 500, 60, company), Goal("Visit", 40, 40) }, "requestId");
        Assert.Equal(409, (await me.Send(HttpMethod.Put, mine, new[] { Goal("Sell", 1, 100) })).Status);

        // Sent back, corrected and agreed. The manager sees which goal of the company it serves.
        Assert.Equal(200, (await c.Boss.Decide(request, "return", "More")).Status);
        Assert.Equal(request, await me.Create(mine + "/submit", new[] { Goal("Sell", 800, 60, company), Goal("Visit", 40, 40) }, "requestId"));
        Assert.Equal("Grow", (string)(await c.Boss.Get($"/approvals/{request}"))["payload"]!["goals"]![0]!["serves"]!);
        await c.Approve(request);
        var goals = (await me.Get(mine))["goals"]!.AsArray();
        Assert.Equal(1, (int)(await c.Hr.Get($"/performance/cycles/{cycle}/company-goals"))[0]!["servedBy"]!);
        await me.Ok(HttpMethod.Post, $"/performance/goals/{goals[0]!["id"]}/progress", new { value = 400, note = "Half" });
        Assert.Equal(404, (await c.NewBoss.Post($"/performance/goals/{goals[0]!["id"]}/progress", new { value = 1 })).Status);

        // A change needs a new yes. Until then the old goals hold, and the progress stays.
        var again = await me.Create(mine + "/submit", new[] { Goal("Sell more", 1600, 100, company, (Guid)goals[0]!["key"]!) }, "requestId");
        Assert.NotEqual(request, again);
        Assert.Equal(2, (await me.Get(mine))["goals"]!.AsArray().Count);
        Assert.Equal((800, 60), ((int)(await c.Boss.Get($"/approvals/{again}"))["payload"]!["goals"]![0]!["oldTarget"]!, (int)(await c.Boss.Get($"/approvals/{again}"))["payload"]!["goals"]![0]!["oldWeight"]!));
        await c.Approve(again);
        var after = (await me.Get(mine))["goals"]!.AsArray().Single()!;
        Assert.Equal((25, "Half"), ((int)after["progress"]!, (string)after["updates"]![0]!["note"]!));
        // Somebody cannot take over an id that is not theirs.
        await me.Ok(HttpMethod.Put, mine, new[] { Goal("Taken", 1, 100, null, company) });
        Assert.NotEqual(company, (Guid)(await me.Get(mine))["draft"]![0]!["id"]!);
    }

    [Fact]
    public async Task From_the_own_review_to_the_shared_result()
    {
        // A cycle takes in everybody, so this one has a customer of its own.
        var c = await Company.Create(api, "gamma");
        var me = Me(c);
        var cycle = await Cycle(c, "Year");
        var mine = $"/performance/cycles/{cycle}/goals/{c.Officer}";
        await c.Approve(await me.Create(mine + "/submit", new[] { Goal("Sell", 100, 100) }, "requestId"));
        var goal = (Guid)(await me.Get(mine))["goals"]![0]!["key"]!;
        var colleagues = new List<Guid>();
        for (var i = 0; i < 3; i++)
            colleagues.Add(await c.Hr.Create("/employees", Company.Person("Colleague " + i, c.OfficerSeat, c.Manager)));

        await c.Hr.Ok(HttpMethod.Post, $"/performance/cycles/{cycle}/reviews", new { });
        Assert.Equal(0, (int)(await c.Hr.Post($"/performance/cycles/{cycle}/reviews", new { })).Body!["added"]!);
        await me.Refused("performance.goals_closed", mine, new[] { Goal("Late", 100, 100) }, HttpMethod.Put);
        var id = await ReviewOf(c, cycle, c.Officer);
        var path = $"/performance/reviews/{id}";
        var marks = (await me.Get(path))["competencies"]!.AsArray().Select(x => (Guid)x!["id"]!).ToList();
        Assert.Equal(4, marks.Count);
        Assert.Equal(404, await c.NewBoss.Status(path));

        // The draft of the employee is not shown to anybody, and the manager waits for the finished text.
        await me.Refused("performance.marks", path + "/self", Write(Text([goal], [], 4)), HttpMethod.Put);
        await me.Ok(HttpMethod.Put, path + "/self", Write(Text([goal], [], 4, "Draft"), false));
        Assert.Null((await c.Boss.Get(path))["self"]);
        await c.Boss.Refused("performance.self_first", path + "/manager", Write(Text([goal], marks, 4)), HttpMethod.Put);
        await me.Ok(HttpMethod.Put, path + "/self", Write(Text([goal], marks, 5, "I sold a lot")));
        Assert.Equal(409, (await me.Send(HttpMethod.Put, path + "/self", Write(Text([goal], marks, 5)))).Status);
        Assert.Equal("I sold a lot", (string)(await c.Boss.Get(path))["self"]!["strengths"]!);

        // The employee proposes, the manager asks, the colleagues answer.
        await me.Refused("performance.givers", path + "/feedback", new { employmentIds = new[] { c.Manager } });
        await me.Ok(HttpMethod.Post, path + "/feedback", new { employmentIds = colleagues });
        foreach (var giver in (await c.Boss.Get(path))["givers"]!.AsArray())
        {
            Assert.Equal(409, (await me.Post($"/performance/feedback/{giver!["id"]}/ask", new { })).Status);
            await c.Boss.Ok(HttpMethod.Post, $"/performance/feedback/{giver["id"]}/ask", new { });
        }
        foreach (var colleague in colleagues)
        {
            var they = api.As(c.Tenant, "col" + colleague, colleague);
            var asked = (await they.Get("/performance/mine"))["feedback"]!.AsArray().Single()!;
            Assert.Equal("Officer", (string)asked["employee"]!);
            Assert.Equal(404, await they.Status(path));
            Assert.Equal(404, (await me.Send(HttpMethod.Put, $"/performance/feedback/{asked["id"]}", new { text = Text([], marks, 5) })).Status);
            await they.Ok(HttpMethod.Put, $"/performance/feedback/{asked["id"]}", new { text = Text([], marks, 4, "Helps " + colleague) });
        }
        Assert.Equal(3, (await c.Boss.Get(path))["givers"]!.AsArray().Count(g => g!["text"] is not null));
        var hidden = await me.Get(path);
        Assert.True(hidden["colleagues"] is null && hidden["givers"]!.AsArray().Count == 0);

        // The assistant proposes words, never a mark, and hears nobody's name.
        api.Model.Answer = (_, _) => new TextContent(JsonSerializer.Serialize(new { strengths = "Sold a lot.", improve = "Plan earlier.", comment = "Thank you." }));
        Assert.Equal("Sold a lot.", (string)(await c.Boss.Post(path + "/draft", new { })).Body!["strengths"]!);
        Assert.Contains("I sold a lot", api.Model.SeenText);
        Assert.DoesNotContain("Colleague 0", api.Model.SeenText);
        Assert.Equal(403, (await me.Post(path + "/draft", new { })).Status);

        // 5 for the goals at 70 percent and 3 for the competencies: 4.4.
        await c.Boss.Ok(HttpMethod.Put, path + "/manager", Write(new { goals = new[] { new { of = goal, value = 5 } }, competencies = marks.Select(x => new { of = x, value = 3 }), strengths = "Strong" }));
        Assert.Equal((4.4m, 4), ((decimal)(await c.Hr.Get(path))["score"]!, (int)(await c.Hr.Get(path))["final"]!));
        hidden = await me.Get(path);
        Assert.True(hidden["score"] is null && hidden["final"] is null && hidden["manager"] is null && hidden["managerAt"] is null);
        Assert.Equal(409, (await c.Hr.Send(HttpMethod.Put, path + "/final", new { value = 3, note = "x" })).Status);

        // The page of the employee says the same: the reviewer knows the rating, the employee not yet, others find nothing.
        var page = $"/performance/people/{c.Officer}";
        JsonNode Only(JsonNode sheet) => sheet["cycles"]!.AsArray().Single()!;
        Assert.Equal((4, id), ((int)Only(await c.Boss.Get(page))["final"]!, (Guid)Only(await c.Boss.Get(page))["reviewId"]!));
        hidden = Only(await me.Get(page));
        Assert.True(hidden["score"] is null && hidden["final"] is null && hidden["managerAt"] is null);
        Assert.Null(Only(await api.As(c.Tenant, "hrofficer", c.Officer, Roles.HrAdmin).Get(page))["final"]);
        Assert.Equal(404, await c.NewBoss.Status(page));
        Assert.Equal(404, await api.As(c.Tenant, "pay1", null, Roles.Payroll).Status(page));

        // HR compares, changes one with a reason, and the results are approved.
        await c.Hr.Ok(HttpMethod.Post, $"/performance/cycles/{cycle}/calibrate");
        await c.Hr.Refused("performance.final", path + "/final", new { value = 3 }, HttpMethod.Put);
        Assert.Equal(403, (await api.As(c.Tenant, "hrofficer", c.Officer, Roles.HrAdmin).Send(HttpMethod.Put, path + "/final", new { value = 5, note = "Me" })).Status);
        Assert.Null((await api.As(c.Tenant, "hrofficer", c.Officer, Roles.HrAdmin).Get(path))["final"]);
        await c.Hr.Ok(HttpMethod.Put, path + "/final", new { value = 3, note = "Compared with the others" });
        await c.Hr.File($"/performance/cycles/{cycle}/results.xlsx");
        var request = await c.Hr.Create($"/performance/cycles/{cycle}/submit", new { }, "requestId");
        Assert.Equal(409, (await c.Hr.Send(HttpMethod.Put, path + "/final", new { value = 5, note = "Late" })).Status);
        var payload = (await api.As(c.Tenant, "head", null, Roles.HrHead).Get($"/approvals/{request}"))["payload"]!;
        Assert.Equal((1, 1, 1), ((int)payload["people"]!, (int)payload["changed"]!, (int)payload["ratings"]!.AsArray().Single(r => (int)r!["value"]! == 3)!["people"]!));
        await c.Approve(request);

        var shared = await me.Get(path);
        Assert.Equal((3, "Compared with the others", "Strong"), ((int)shared["final"]!, (string)shared["finalNote"]!, (string)shared["manager"]!["strengths"]!));
        Assert.Equal((3, 4m), (shared["colleagues"]!["strengths"]!.AsArray().Count, (decimal)shared["colleagues"]!["marks"]![0]!["average"]!));
        Assert.DoesNotContain("Colleague 0", shared.ToJsonString());
        Assert.Equal((3, "Sell"), ((int)Only(await me.Get(page))["final"]!, (string)Only(await me.Get(page))["goals"]![0]!["title"]!));
        await me.Ok(HttpMethod.Post, path + "/read", new { answer = "Agreed" });
        Assert.Equal(409, (await me.Post(path + "/read", new { answer = "Again" })).Status);
        Assert.Equal("Agreed", (string)(await c.Boss.Get(path))["answer"]!);

        // The middle rating stands in the middle of the nine boxes. The person never sees the opinion about them.
        await c.Boss.Ok(HttpMethod.Put, $"/skills/people/{c.Officer}/potential", new { level = 3, note = "Could lead" });
        Assert.Equal(403, (await me.Send(HttpMethod.Put, $"/skills/people/{c.Officer}/potential", new { level = 3 })).Status);
        await c.Hr.Refused("skills.potential", $"/skills/people/{c.Officer}/potential", new { level = 4 }, HttpMethod.Put);
        var box = (await c.Boss.Get("/skills/nine-box"))["people"]!.AsArray().Single(p => (Guid)p!["id"]! == c.Officer)!;
        Assert.Equal((2, 3, "Could lead"), ((int)box["performance"]!, (int)box["potential"]!, (string)box["note"]!));
        Assert.Empty((await me.Get("/skills/nine-box"))["people"]!.AsArray());
        Assert.DoesNotContain("Could lead", (await me.Get($"/skills/people/{c.Officer}")).ToJsonString());
    }

    [Fact]
    public async Task Talks_between_a_manager_and_somebody_of_the_team()
    {
        var c = await Company.Create(api);
        var me = Me(c);
        object Note(string? next = "2026-12-28") => new { employmentId = c.Officer, on = "2026-12-20", text = "Went through the plan", own = "Seems tired", steps = new[] { new { what = "Send the list", isDone = false } }, nextOn = next };
        Assert.Equal(403, (await c.Hr.Post("/performance/talks", Note())).Status);
        await c.Boss.Refused("performance.talk", "/performance/talks", Note("2026-12-01"));
        var id = await c.Boss.Create("/performance/talks", Note());
        var mine = (await me.Get("/performance/talks"))["talks"]!.AsArray().Single()!;
        Assert.Equal(("Went through the plan", true), ((string)mine["text"]!, mine["own"] is null));
        Assert.Equal(404, (await c.NewBoss.Post($"/performance/talks/{id}/answer", new { answer = "x" })).Status);
        await me.Ok(HttpMethod.Post, $"/performance/talks/{id}/answer", new { answer = "Thanks" });
        await me.Ok(HttpMethod.Post, $"/performance/talks/{id}/step", new { index = 0, isDone = true });
        var led = (await c.Boss.Get("/performance/talks"))["talks"]!.AsArray().Single()!;
        Assert.Equal(("Seems tired", "Thanks", true), ((string)led["own"]!, (string)led["answer"]!, (bool)led["steps"]![0]!["isDone"]!));
        Assert.Contains((await c.Boss.Get("/matters"))["items"]!.AsArray(), m => (string)m!["kind"]! == "Talk");
    }

    [Fact]
    public async Task Help_for_somebody_who_falls_behind()
    {
        var c = await Company.Create(api);
        var me = Me(c);
        object Plan(string due) => new
        {
            employmentId = c.Officer, reason = "Too many errors", support = "A mentor", from = "2027-01-01", to = "2027-03-31", steps = new[] { new { what = "Check every order", measure = "No errors in a week", due } },
        };
        Assert.Equal(403, (await me.Post("/performance/improvement", Plan("2027-02-01"))).Status);
        Assert.Equal(404, (await c.NewBoss.Post("/performance/improvement", Plan("2027-02-01"))).Status);
        await c.Boss.Refused("performance.plan", "/performance/improvement", Plan("2027-05-01"));
        var (_, asked) = await c.Boss.Post("/performance/improvement", Plan("2027-02-01"));
        var (id, request) = ((Guid)asked!["id"]!, (Guid)asked["requestId"]!);
        Assert.Equal(409, (await c.Boss.Post("/performance/improvement", Plan("2027-02-01"))).Status);
        Assert.Empty((await me.Get("/performance/improvement")).AsArray()); // not before it is approved
        Assert.Equal(404, await me.Status($"/approvals/{request}"));
        var page = $"/performance/people/{c.Officer}";
        Assert.Empty((await me.Get(page))["improvement"]!.AsArray());
        Assert.Equal("Pending", (string)(await c.Boss.Get(page))["improvement"]![0]!["status"]!);
        await c.Approve(request);
        Assert.Equal("Running", (string)(await me.Get(page))["improvement"]!.AsArray().Single()!["status"]!);
        Assert.Equal("Running", (string)(await me.Get("/performance/improvement")).AsArray().Single()!["status"]!);
        await c.Boss.Ok(HttpMethod.Post, $"/performance/improvement/{id}/talks", new { text = "Going well" });
        await c.Boss.Ok(HttpMethod.Put, $"/performance/improvement/{id}/steps/0", new { isDone = true });
        Assert.Equal(403, (await me.Post($"/performance/improvement/{id}/close", new { isReached = true, outcome = "Done" })).Status);
        await c.Boss.Ok(HttpMethod.Post, $"/performance/improvement/{id}/close", new { isReached = true, outcome = "Works well now" });
        Assert.Equal(409, (await c.Boss.Post($"/performance/improvement/{id}/talks", new { text = "More" })).Status);
    }

    [Fact]
    public async Task Skills_and_what_is_missing()
    {
        var c = await Company.Create(api);
        var me = Me(c);
        var person = await c.Hr.Get($"/employees/{c.Officer}");
        var code = Guid.NewGuid().ToString("N")[..8];
        var skill = await c.Hr.Create("/performance/competencies", new { code, rules = new { name = "Selling " + code, group = "Professional", isActive = true } });
        var others = (await c.Hr.Get("/skills/needs")).AsArray().Select(n => n!.Deserialize<object>()!).ToList();
        await c.Hr.Ok(HttpMethod.Put, "/skills/needs", others.Append(new { competencyId = skill, level = 3 }));
        await c.Hr.Refused("skills.needs", "/skills/needs", new[] { new { competencyId = skill, level = 9 } }, HttpMethod.Put);
        await me.Ok(HttpMethod.Post, $"/skills/people/{c.Officer}/levels", new[] { new { competencyId = skill, level = 5 } });
        await c.Boss.Ok(HttpMethod.Post, $"/skills/people/{c.Officer}/levels", new[] { new { competencyId = skill, level = 2, note = "Learns fast" } });
        JsonNode Of(JsonNode profile) => profile["skills"]!.AsArray().Single(s => (Guid)s!["id"]! == skill)!;
        var seen = Of(await me.Get($"/skills/people/{c.Officer}"));
        Assert.Equal((3, 2, 5), ((int)seen["need"]!, (int)seen["level"]!, (int)seen["own"]!));
        Assert.Equal(404, await c.NewBoss.Status($"/skills/people/{c.Officer}"));
        Assert.Equal(1, (int)(await c.Boss.Get("/skills/matrix"))["skills"]!.AsArray().Single(s => (Guid)s!["id"]! == skill)!["below"]!);
        await c.Hr.File("/skills/gaps.xlsx");

        var step = await me.Create($"/skills/people/{c.Officer}/steps", new { competencyId = skill, what = "Sales course", way = "Training", due = "2027-03-01" });
        await c.Boss.Ok(HttpMethod.Post, $"/skills/steps/{step}/done", new { isDone = true });
        Assert.Equal(404, (await c.NewBoss.Send(HttpMethod.Delete, $"/skills/steps/{step}")).Status);

        await c.Hr.Create("/skills/career", new { fromId = c.OfficerSeat, toId = c.SeniorSeat });
        await c.Hr.Refused("skills.career", "/skills/career", new { fromId = c.OfficerSeat, toId = c.SeniorSeat });
        Assert.Equal((Guid)c.SeniorSeat, (Guid)(await me.Get($"/skills/people/{c.Officer}"))["next"]!.AsArray().Single()!["id"]!);
        await c.Hr.Ok(HttpMethod.Put, $"/skills/succession/{c.ManagerSeat}", new { risk = "High", successors = new[] { new { employmentId = c.Officer, readiness = "InAYear" } } });
        await c.Hr.Refused("skills.successors", $"/skills/succession/{c.ManagerSeat}", new { risk = "High", successors = new[] { new { employmentId = c.Manager, readiness = "Now" } } }, HttpMethod.Put);
        Assert.Equal(403, await c.Boss.Status("/skills/succession"));
        Assert.Contains((await c.Hr.Get("/skills/succession")).AsArray(), p => (Guid)p!["positionId"]! == c.ManagerSeat && (string)p["successors"]![0]!["name"]! == "Officer");
    }
}
