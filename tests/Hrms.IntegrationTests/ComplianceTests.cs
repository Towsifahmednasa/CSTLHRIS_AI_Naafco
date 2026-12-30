using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.IntegrationTests;

/// <summary>It is 27 December 2026, noon in Dhaka.</summary>
public class ComplianceTests(Api api) : IClassFixture<Api>, IAsyncLifetime
{
    public Task InitializeAsync() { api.Later = default; return Task.CompletedTask; }
    public Task DisposeAsync() => InitializeAsync();

    private static string UserOf(Guid employment) => "user" + employment;
    private static Caller Me(Company c, Guid employment) => c.Api.As(c.Tenant, UserOf(employment), employment);
    private static Caller Officer(Company c) => c.Api.As(c.Tenant, "law", null, Roles.Compliance);
    private static Caller Head(Company c) => c.Api.As(c.Tenant, "head", null, Roles.HrHead);
    private static Caller Handler(Company c) => c.Api.As(c.Tenant, "cases", null, Roles.Cases);
    private static Caller Top(Company c) => c.Api.As(c.Tenant, "top", null, Roles.Management);
    private static async Task<List<string>> News(Caller who) => (await who.Get("/notifications"))["items"]!.AsArray().Select(n => (string)n!["kind"]!).ToList();
    private static Task Account(Company c, Guid employment) =>
        c.Api.As(c.Tenant, "admin", null, Roles.Administrator).Create("/accounts", new { userName = UserOf(employment), displayName = "Somebody", employmentId = employment, roles = Array.Empty<string>() });

    private static Task<(int Status, JsonNode? Body)> Upload(Caller who, string path, params (string Key, string Value)[] more)
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent("%PDF-1.4 receipt"u8.ToArray()) { Headers = { ContentType = new MediaTypeHeaderValue("application/pdf") } }, "file", "receipt.pdf" } };
        foreach (var (key, value) in more)
            form.Add(new StringContent(value), key);
        return who.SendContent(HttpMethod.Post, path, form);
    }

    private static object Duty(string title, Guid owner, string first = "2026-10-31", string frequency = "Monthly", bool proof = true, bool retired = false) =>
        new { title, titleBn = "করের রিটার্ন", area = "Tax", source = "Ask the lawyer", frequency, firstDue = first, ownerId = owner, warnDays = 7, needsProof = proof, isRetired = retired };

    [Fact]
    public async Task Duties_are_taken_from_the_ready_list_once()
    {
        var c = await Company.Create(api, "beta");
        var law = Officer(c);
        Assert.Equal(403, await Me(c, c.Officer).Status("/compliance/duties/ready"));
        Assert.Equal("অগ্নিনির্বাপণ মহড়া", (string)(await Officer(c).In("bn").Get("/compliance/duties/ready")).AsArray().Single(d => (string)d!["key"]! == "fire-drill")!["title"]!);
        object[] choice = [new { key = "fire-drill", firstDue = "2027-01-15", ownerId = c.Officer }, new { key = "tds", firstDue = "2027-01-14", ownerId = c.Officer }];
        Assert.Equal(2, (int)(await law.Post("/compliance/duties/ready", choice)).Body!["added"]!);
        Assert.Equal(0, (int)(await law.Post("/compliance/duties/ready", choice)).Body!["added"]!);
        Assert.Equal(404, (await law.Post("/compliance/duties/ready", new[] { new { key = "nothing", firstDue = "2027-01-15", ownerId = c.Officer } })).Status);
        Assert.True((bool)(await law.Get("/compliance/duties/ready")).AsArray().Single(d => (string)d!["key"]! == "tds")!["isThere"]!);
        Assert.Equal(["2027-01-15", "2027-07-15"], (await law.Get("/compliance/calendar?from=2026-12-01&to=2027-12-31"))["items"]!.AsArray().Where(t => (string)t!["title"]! == "Fire drill").Select(t => (string)t!["due"]!));
    }

    [Fact]
    public async Task People_of_a_contractor_need_their_papers()
    {
        var c = await Company.Create(api);
        var law = Officer(c);
        var name = "Guards " + Guid.NewGuid();
        Assert.Equal(403, await Me(c, c.Officer).Status("/compliance/contractors"));
        await law.Refused("comp.dates", "/compliance/contractors", new { name, from = "2027-01-01", until = "2026-01-01" });
        var firm = await law.Create("/compliance/contractors", new { name, work = "Guards", licenceUntil = "2027-01-10", insuredUntil = "2028-01-01", ownerId = c.Officer });
        var path = $"/compliance/contractors/{firm}";
        var person = await law.Create(path + "/people", new { name = "Karim", idNo = "77", fitUntil = "2026-12-01" });
        async Task<JsonNode> Karim() => (await law.Get(path))["people"]!.AsArray().Single(p => (string)p!["data"]!["name"]! == "Karim")!;
        Assert.Equal(["Fit", "Trained", "Checked"], (await Karim())["gaps"]!.AsArray().Select(g => (string)g!));
        var open = (await law.Get("/matters?days=30"))["items"]!.AsArray().Where(m => (string)m!["title"]! == name).Select(m => (string)m!["kind"]!).Order();
        Assert.Equal(["ContractorHealth", "ContractorLicence"], open);
        Assert.Equal(201, (await Upload(law, $"{path}/people/{person}/files")).Status);
        Assert.Equal(201, (await Upload(law, $"{path}/files")).Status);
        var file = (Guid)(await Karim())["files"]!.AsArray().Single()!["id"]!;
        Assert.Equal(200, await law.Status($"{path}/people/{person}/files/{file}"));
        Assert.Equal(404, await law.Status($"{path}/files/{file}"));

        // The second list brings one new person and new values for the one who is known by the identity number.
        static HttpContent Sheet(string id)
        {
            using var book = new ClosedXML.Excel.XLWorkbook();
            var sheet = book.AddWorksheet();
            string[][] rows = [["Name", "IdNumber", "HealthCheckUntil", "SafetyTrainingOn", "BackgroundCheckOn"], ["Karim", "77", "2027-12-01", "2026-12-02", "2026-12-02"], ["Rahim", id, "2027-12-01", "", ""]];
            for (var r = 0; r < rows.Length; r++)
                for (var k = 0; k < rows[r].Length; k++)
                    sheet.Cell(r + 1, k + 1).Value = rows[r][k];
            using var memory = new MemoryStream();
            book.SaveAs(memory);
            return new MultipartFormDataContent { { new ByteArrayContent(memory.ToArray()) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } }, "file", "people.xlsx" } };
        }
        Assert.Equal("duplicate", (string)(await law.SendContent(HttpMethod.Post, path + "/people/import?save=true", Sheet("77"))).Body!["problems"]![0]!["code"]!);
        Assert.True((bool)(await law.SendContent(HttpMethod.Post, path + "/people/import?save=true", Sheet("78"))).Body!["isSaved"]!);
        Assert.Empty((await Karim())["gaps"]!.AsArray());
        Assert.Equal(2, (await law.Get(path))["people"]!.AsArray().Count);
        await law.File("/compliance/contractors/people.xlsx");
        await law.Ok(HttpMethod.Delete, $"{path}/people/{person}");
        Assert.Single((await law.Get(path))["people"]!.AsArray());
        Assert.Equal(404, await api.As("gamma", "law", null, Roles.Compliance).Status(path));
    }

    [Fact]
    public async Task A_duty_comes_back_every_month_and_needs_its_proof()
    {
        var c = await Company.Create(api);
        await Account(c, c.Officer);
        var (law, me, title) = (Officer(c), Me(c, c.Officer), "Tax " + Guid.NewGuid());
        Assert.Equal(403, (await me.Post("/compliance/duties", Duty(title, c.Officer))).Status);
        var duty = await law.Create("/compliance/duties", Duty(title, c.Officer));
        async Task<List<JsonNode>> Days() => (await law.Get("/compliance/calendar?from=2026-12-01&to=2027-12-31"))["items"]!.AsArray().Where(t => (Guid)t!["dutyId"]! == duty).ToList()!;
        var days = await Days();
        // The end of the month stays the end of the month.
        Assert.Equal(["2026-12-31", "2027-01-31", "2027-02-28", "2027-03-31"], days.Take(4).Select(d => (string)d["due"]!));
        Assert.Equal(12, days.Count);

        await api.RunDueWork();
        await api.RunDueWork();
        Assert.Single(await News(me), "DutyDue");
        var task = (Guid)(await me.Get("/compliance"))["tasks"]![0]!["id"]!;
        Assert.Equal(404, await c.Boss.Status($"/compliance/tasks/{task}"));
        await me.Refused("comp.proof", $"/compliance/tasks/{task}", new { state = "Done" }, HttpMethod.Put);
        Assert.Equal(403, (await me.Send(HttpMethod.Put, $"/compliance/tasks/{task}", new { state = "NotNeeded", note = "x" })).Status);
        var file = (Guid)(await Upload(me, $"/compliance/tasks/{task}/files")).Body!["id"]!;
        await me.Refused("comp.day", $"/compliance/tasks/{task}", new { state = "Done", on = "2027-01-01" }, HttpMethod.Put);
        await me.Ok(HttpMethod.Put, $"/compliance/tasks/{task}", new { state = "Done", note = "Receipt 12" });
        Assert.Equal(409, (await me.Send(HttpMethod.Delete, $"/compliance/tasks/{task}/files/{file}")).Status);
        Assert.Equal(200, await law.Status($"/compliance/tasks/{task}/files/{file}"));
        Assert.Equal(404, await c.Boss.Status($"/compliance/tasks/{task}/files/{file}"));

        // A month later the next one is late, and the officer hears of it too.
        api.Later = TimeSpan.FromDays(40);
        await api.RunDueWork();
        Assert.Contains("DutyLate", await News(me));
        Assert.Equal(14, (await Days()).Count + (await law.Get("/compliance/calendar?from=2028-01-01&to=2028-02-28"))["items"]!.AsArray().Count(t => (Guid)t!["dutyId"]! == duty && ((string)t["due"]!).StartsWith("2028")));
        // Another rhythm changes what is to come, and leaves what is done or late.
        await law.Ok(HttpMethod.Put, $"/compliance/duties/{duty}", Duty(title, c.Manager, "2027-06-30", "Yearly"));
        Assert.Equal(["2026-12-31", "2027-01-31", "2027-06-30"], (await Days()).Select(d => (string)d["due"]!));
        Assert.Equal((true, "Manager"), ((bool)(await Days())[1]["isLate"]!, (string)(await Days())[1]["owner"]!));
        await law.File("/compliance/calendar.xlsx");
        await law.Ok(HttpMethod.Put, $"/compliance/duties/{duty}", Duty(title, c.Manager, "2027-06-30", "Yearly", retired: true));
        Assert.Equal(2, (await Days()).Count);
        Assert.True((int)(await Top(c).Get("/compliance/overview"))["late"]! >= 1);
        Assert.Equal(403, await me.Status("/compliance/overview"));
    }

    [Fact]
    public async Task An_incident_is_reported_looked_into_and_closed()
    {
        var c = await Company.Create(api);
        await Account(c, c.Officer);
        await Account(c, c.OtherManager);
        var (law, me) = (Officer(c), Me(c, c.Officer));
        await me.Refused("comp.incident", "/compliance/incidents", new { kind = "Accident", at = "2026-12-28T10:00", place = "Store", text = "x" });
        var id = await me.Create("/compliance/incidents", new { kind = "Accident", at = "2026-12-27T09:30", place = "Store", text = "A shelf fell", hurt = 1 });
        Assert.Equal(201, (await Upload(me, $"/compliance/incidents/{id}/files")).Status);
        Assert.Equal(404, await c.NewBoss.Status($"/compliance/incidents/{id}"));
        Assert.Equal(403, await me.Status("/compliance/incidents"));
        Assert.Equal("High", (string)(await law.Get($"/compliance/incidents/{id}"))["severity"]!);

        object Work(string state, string? cause = null, string? result = null, object[]? actions = null) => new { kind = "Accident", state, severity = "High", hurt = 1, lostDays = 3, cause, result, actions = actions ?? [] };
        Assert.Equal(403, (await me.Send(HttpMethod.Put, $"/compliance/incidents/{id}", Work("Closed"))).Status);
        await law.Ok(HttpMethod.Put, $"/compliance/incidents/{id}", Work("Investigating", "The shelf was not fixed", null, [new { text = "Fix all shelves", ownerId = c.OtherManager, due = "2027-01-05" }]));
        Assert.Contains("IncidentAction", await News(Me(c, c.OtherManager)));
        // Whoever has something to do sees it, but not the cause, which may name people.
        var seen = await Me(c, c.OtherManager).Get($"/compliance/incidents/{id}");
        Assert.Null(seen["cause"]);
        var action = (string)seen["actions"]![0]!["id"]!;
        Assert.Empty((await me.Get($"/compliance/incidents/{id}"))["actions"]!.AsArray());
        Assert.Equal(404, (await me.Send(HttpMethod.Put, $"/compliance/incidents/{id}/actions/{action}", new { isDone = true })).Status);
        api.Later = TimeSpan.FromDays(10);
        await api.RunDueWork();
        await api.RunDueWork();
        Assert.Single(await News(Me(c, c.OtherManager)), "IncidentActionDue");
        await Me(c, c.OtherManager).Ok(HttpMethod.Put, $"/compliance/incidents/{id}/actions/{action}", new { isDone = true });
        await law.Refused("comp.cause", $"/compliance/incidents/{id}", Work("Closed", "The shelf was not fixed"), HttpMethod.Put);
        await law.Ok(HttpMethod.Put, $"/compliance/incidents/{id}", Work("Closed", "The shelf was not fixed", "All shelves are fixed", [new { id = action, text = "Fix all shelves", ownerId = c.OtherManager, due = "2027-01-05" }]));
        Assert.Contains("IncidentClosed", await News(me));
        Assert.Equal(10, (int)(await Top(c).Get("/compliance/overview"))["daysSinceAccident"]!);
        Assert.NotNull((await law.Get($"/compliance/incidents/{id}"))["actions"]![0]!["doneOn"]);
        await law.File("/compliance/incidents.xlsx");
    }

    [Fact]
    public async Task A_disciplinary_case_hears_the_employee_and_stays_between_few()
    {
        var c = await Company.Create(api);
        await Account(c, c.Officer);
        var (head, cases, me) = (Head(c), Handler(c), Me(c, c.Officer));
        Assert.Equal(404, (await c.NewBoss.Post("/compliance/cases", new { employmentId = c.Officer, text = "x" })).Status); // not their team
        Assert.Equal(403, (await me.Post("/compliance/cases", new { employmentId = c.Officer, text = "x" })).Status);
        var (_, raised) = await c.Boss.Post("/compliance/cases", new { employmentId = c.Officer, text = "Money was missing SECRETWORD" });
        Assert.Null(raised!["id"]); // the manager does not follow it
        var id = (Guid)(await cases.Get("/compliance/cases"))["items"]!.AsArray().Single(d => (string)d!["number"]! == (string)raised["number"]!)!["id"]!;
        Assert.Equal(404, await me.Status($"/compliance/cases/{id}")); // nothing was said to them yet
        Assert.Equal(404, await c.Hr.Status($"/compliance/cases/{id}"));
        Assert.Equal(403, await c.Hr.Status("/compliance/cases"));

        await cases.Ok(HttpMethod.Post, $"/compliance/cases/{id}/notice", new { text = "On 20 December 500 taka were missing. What happened?" });
        Assert.Contains("DisciplineNotice", await News(me));
        var mine = await me.Get($"/compliance/cases/{id}");
        Assert.DoesNotContain("SECRETWORD", mine.ToJsonString());
        Assert.Equal("2027-01-03", (string)mine["answerBy"]!);
        var wish = new { outcome = "FinalWarning", reason = "It was admitted" };
        await cases.Refused("comp.not_heard", $"/compliance/cases/{id}/propose", wish);
        await cases.Ok(HttpMethod.Post, $"/compliance/cases/{id}/hearing", new { at = "2026-12-29T11:00", place = "Room 2" });
        Assert.Contains("DisciplineHearing", await News(me));
        Assert.Equal(403, (await cases.Post($"/compliance/cases/{id}/answer", new { text = "x" })).Status);
        await me.Ok(HttpMethod.Post, $"/compliance/cases/{id}/answer", new { text = "I forgot to enter it" });
        await cases.Ok(HttpMethod.Post, $"/compliance/cases/{id}/propose", wish);
        mine = await me.Get($"/compliance/cases/{id}");
        Assert.Equal("Answered", (string)mine["state"]!);
        Assert.Null(mine["outcome"]); // a proposal is not a decision
        Assert.Equal("Answered", (string)(await me.Get("/compliance"))["cases"]!.AsArray().Single()!["state"]!);
        // On the page of the employee, for the handlers only.
        var about = $"/compliance/cases?employmentId={c.Officer}";
        Assert.Equal(id, (Guid)(await cases.Get(about))["items"]!.AsArray().Single()!["id"]!);
        Assert.Empty((await cases.Get($"/compliance/cases?employmentId={c.Manager}"))["items"]!.AsArray());
        foreach (var other in new[] { me, c.Boss, c.Hr })
            Assert.Equal(403, await other.Status(about));
        var request = (Guid)(await cases.Get($"/compliance/cases/{id}"))["requestId"]!;
        Assert.Equal(404, await c.Hr.Status($"/approvals/{request}")); // HR without a part in it
        Assert.Equal(404, await me.Status($"/approvals/{request}"));
        await using (var services = api.ServicesOf("alpha"))
        {
            var changes = await services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>().AuditLogs.Where(a => a.EntityId == id).Select(a => a.Changes).ToListAsync();
            Assert.NotEmpty(changes);
            Assert.DoesNotContain("SECRETWORD", string.Join('\n', changes));
        }
        await c.Approve(request);
        mine = await me.Get($"/compliance/cases/{id}");
        Assert.Equal(("Decided", "FinalWarning", "2027-12-27", true), ((string)mine["state"]!, (string)mine["outcome"]!, (string)mine["countsUntil"]!, (bool)mine["canAppeal"]!));

        await me.Ok(HttpMethod.Post, $"/compliance/cases/{id}/appeal", new { text = "It was the first time" });
        Assert.Equal(403, (await cases.Post($"/compliance/cases/{id}/appeal-answer", new { outcome = "WrittenWarning", text = "Yes" })).Status); // they proposed it
        await head.Refused("comp.milder", $"/compliance/cases/{id}/appeal-answer", new { outcome = "Dismissal", text = "No" });
        await head.Ok(HttpMethod.Post, $"/compliance/cases/{id}/appeal-answer", new { outcome = "WrittenWarning", text = "Yes" });
        Assert.Equal(("Final", "WrittenWarning"), ((string)(await me.Get($"/compliance/cases/{id}"))["state"]!, (string)(await me.Get($"/compliance/cases/{id}"))["outcome"]!));

        // The next case shows that a warning still counts, and is dropped after no answer came.
        var next = await cases.Create("/compliance/cases", new { employmentId = c.Officer, text = "Late again" });
        Assert.Single((await cases.Get($"/compliance/cases/{next}"))["earlier"]!.AsArray());
        await cases.Ok(HttpMethod.Post, $"/compliance/cases/{next}/notice", new { text = "Why?" });
        api.Later = TimeSpan.FromDays(8);
        await api.RunDueWork();
        await cases.Ok(HttpMethod.Post, $"/compliance/cases/{next}/drop", new { text = "The clock was wrong" });
        Assert.Contains("DisciplineDropped", await News(me));
        Assert.NotNull((await Top(c).Get("/compliance/overview"))["discipline"]);
        Assert.Null((await Officer(c).Get("/compliance/overview"))["discipline"]);
    }

    [Fact]
    public async Task The_only_head_of_HR_can_propose_and_management_decides()
    {
        var c = await Company.Create(api);
        await Account(c, c.Officer);
        await c.Api.As(c.Tenant, "admin", null, Roles.Administrator).Create("/accounts", new { userName = "head", displayName = "Head of HR", employmentId = (Guid?)null, roles = new[] { Roles.HrHead } });
        var (head, me) = (Head(c), Me(c, c.Officer));
        var id = await head.Create("/compliance/cases", new { employmentId = c.Officer, text = "Late every day" });
        await head.Ok(HttpMethod.Post, $"/compliance/cases/{id}/notice", new { text = "Why are you late?" });
        await me.Ok(HttpMethod.Post, $"/compliance/cases/{id}/answer", new { text = "The bus" });
        await head.Ok(HttpMethod.Post, $"/compliance/cases/{id}/propose", new { outcome = "WrittenWarning", reason = "Several times" });
        var request = (Guid)(await head.Get($"/compliance/cases/{id}"))["requestId"]!;
        Assert.False((bool)(await head.Get($"/approvals/{request}"))["canDecide"]!);
        Assert.Equal(200, (await Top(c).Decide(request, "approve")).Status);
        Assert.Equal("Decided", (string)(await me.Get($"/compliance/cases/{id}"))["state"]!);
    }

    [Fact]
    public async Task People_who_have_not_confirmed_a_policy_are_reminded()
    {
        var c = await Company.Create(api);
        await Account(c, c.Officer);
        var policy = await c.Hr.Create("/policies", new { code = Guid.NewGuid().ToString("N")[..8], title = "Safety rules", audience = "Everyone", needsConfirmation = true });
        var form = new MultipartFormDataContent { { new StringContent("2026-01-01"), "effectiveFrom" }, { new ByteArrayContent("Helmets\nEverybody who enters the store wears a helmet at all times, also visitors and drivers.\nA helmet that fell down is replaced at once."u8.ToArray()), "file", "policy.txt" } };
        var (status, added) = await c.Hr.SendContent(HttpMethod.Post, $"/policies/{policy}/versions", form);
        Assert.True(status == 201, $"{status} {added}");
        var version = (Guid)added!["id"]!;
        await c.Hr.Ok(HttpMethod.Post, $"/policy-versions/{version}/publish", new { });
        var law = Officer(c);
        async Task<JsonNode> State() => (await law.Get("/compliance/policies")).AsArray().Single(p => (Guid)p!["policyId"]! == policy)!;
        Assert.Contains((await State())["missing"]!.AsArray(), p => (Guid)p!["id"]! == c.Officer);
        Assert.True((int)(await law.Post($"/compliance/policies/{policy}/remind", new { })).Body!["told"]! >= 1);
        await law.Post($"/compliance/policies/{policy}/remind", new { }); // unread, so not told twice
        Assert.Single(await News(Me(c, c.Officer)), "PolicyToConfirm");
        await Me(c, c.Officer).Ok(HttpMethod.Post, $"/policy-versions/{version}/confirm", new { });
        Assert.DoesNotContain((await State())["missing"]!.AsArray(), p => (Guid)p!["id"]! == c.Officer);
        Assert.Equal(403, await Me(c, c.Officer).Status("/compliance/policies"));
    }
}
