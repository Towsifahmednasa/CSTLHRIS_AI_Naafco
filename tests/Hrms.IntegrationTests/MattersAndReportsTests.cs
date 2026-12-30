using System.Text.Json.Nodes;
using Hrms.Employees;
using Hrms.Payroll;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.IntegrationTests;

/// <summary>It is 27 December 2026, noon in Dhaka.</summary>
public class MattersAndReportsTests(Api api) : IClassFixture<Api>
{
    private Caller Head => api.As("alpha", "head", null, Roles.HrHead);
    private Caller Pay => api.As("alpha", "pay1", null, Roles.Payroll);
    private Caller Top => api.As("alpha", "top", null, Roles.Management);

    private static object Spec(string data, string[]? columns = null, string[]? groupBy = null, object[]? measures = null, object[]? filters = null, int months = 12, string? sortBy = null, bool isDescending = false) =>
        new { data, months, columns = columns ?? [], groupBy, measures, filters, sortBy, isDescending };

    private Caller Self(Company c) => api.As("alpha", "o" + c.Officer, c.Officer);

    private static async Task<JsonNode> Ask(Caller caller, string path, object body)
    {
        var (status, answer) = await caller.Post(path, body);
        Assert.True(status is 200 or 201, $"{path}: {status} {answer}");
        return answer!;
    }

    private static JsonArray Rows(JsonNode report) => report["rows"]!.AsArray();

    [Fact]
    public async Task A_new_company_sees_what_is_left_to_settle_and_the_records_are_checked()
    {
        var c = await Company.Create(api);
        Assert.Equal(403, await c.Boss.Status("/setup"));
        Assert.Equal(403, await c.Boss.Status("/data-check"));
        async Task<JsonNode> Step(string key) => (await c.Hr.Get("/setup")).AsArray().Single(s => (string)s!["key"]! == key)!;
        Assert.True((bool)(await Step("units"))["isDone"]!);
        Assert.True((bool)(await Step("leaveRules"))["isSeen"]!);
        await c.Hr.Ok(HttpMethod.Put, "/setup/leaveRules", new { isDone = true });
        Assert.Equal((true, "2026-12-27"), ((bool)(await Step("leaveRules"))["isDone"]!, (string)(await Step("leaveRules"))["mark"]!["on"]!));
        await c.Hr.Ok(HttpMethod.Put, "/setup/leaveRules", new { isDone = false });
        Assert.False((bool)(await Step("leaveRules"))["isDone"]!);
        Assert.Equal(404, (await c.Hr.Send(HttpMethod.Put, "/setup/nothing", new { isDone = true })).Status);

        var no = Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var (who, name) in new[] { (c.Officer, "Officer " + no), (c.Manager, "Manager " + no) })
            await c.Hr.Ok(HttpMethod.Put, $"/employees/{who}/personal", new { fullName = name, nationalId = no, dateOfBirth = who == c.Officer ? "2010-03-01" : "1990-01-01" });
        async Task<List<string>> Kinds(Caller caller) => (await caller.Get("/data-check"))["kinds"]!.AsArray()
            .SelectMany(k => k!["items"]!.AsArray().Where(i => ((string)i!["name"]!) == "Officer " + no).Select(_ => (string)k["kind"]!)).ToList();
        var seen = await Kinds(c.Hr);
        Assert.Superset(new HashSet<string> { "SameNationalId", "TooYoung", "NoPhone" }, seen.ToHashSet());
        // Who has no salary is not for HR.
        Assert.DoesNotContain("NoSalary", seen);
        Assert.Contains("NoSalary", await Kinds(api.As(c.Tenant, "pay1", null, Roles.Payroll)));
        await c.Hr.File("/data-check/export.xlsx");
    }

    [Fact]
    public async Task Each_person_sees_the_late_work_that_is_theirs()
    {
        var c = await Company.Create(api);
        await using (var services = api.ServicesOf("alpha"))
        {
            var db = services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>();
            db.AddRange(
                new EmployeeTask(c.Officer, ChecklistKind.Other, "Give the laptop", null, TaskOwner.Hr, new(2026, 12, 20)),
                new EmployeeTask(c.Officer, ChecklistKind.Other, "Talk about the goals", null, TaskOwner.Manager, new(2026, 12, 21)),
                new EmployeeTask(c.Officer, ChecklistKind.Other, "Bring the certificate", null, TaskOwner.Employee, new(2027, 1, 5)));
            await db.SaveChangesAsync();
        }
        async Task<List<string>> Tasks(Caller caller, int days = 30) => (await caller.Get($"/matters?days={days}"))["items"]!.AsArray().Where(m => (string)m!["kind"]! == "Task" && ((string)m["link"]!).Contains(c.Officer.ToString())).Select(m => (string)m!["title"]!).ToList();

        Assert.Equal(["Give the laptop", "Talk about the goals", "Bring the certificate"], await Tasks(c.Hr));
        Assert.Equal(["Give the laptop", "Talk about the goals"], await Tasks(c.Hr, 0));
        Assert.Equal(["Talk about the goals"], await Tasks(c.Boss));
        Assert.Equal(["Bring the certificate"], await Tasks(Self(c)));
        Assert.Empty(await Tasks(Pay));
        // The end of a probation is told to HR and to the manager, never to the person this way.
        async Task<bool> HasProbation(Caller caller) => (await caller.Get("/matters?days=365"))["items"]!.AsArray().Any(m => (string)m!["kind"]! == "Probation" && ((string)m["link"]!).Contains(c.Officer.ToString()));
        await using (var services = api.ServicesOf("alpha"))
        {
            var db = services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>();
            await db.Set<Employment>().Where(e => e.Id == c.Officer).ExecuteUpdateAsync(s => s.SetProperty(e => e.ProbationUntil, new DateOnly(2027, 1, 31)).SetProperty(e => e.ConfirmedOn, (DateOnly?)null));
        }
        Assert.Equal((true, true, false), (await HasProbation(c.Hr), await HasProbation(c.Boss), await HasProbation(Self(c))));
        await Self(c).File("/matters/export.xlsx");
    }

    [Fact]
    public async Task Reports_can_be_put_together_and_show_only_what_the_reader_may_see()
    {
        var c = await Company.Create(api);
        await using (var services = api.ServicesOf("alpha"))
        {
            var db = services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>();
            var run = new PayrollRun(new(2026, 11, 1));
            db.Add(run);
            await db.SaveChangesAsync();
            foreach (var (person, gross) in new[] { (c.Officer, 30_000m), (c.Manager, 60_000m) })
                db.Add(new PayResult(run.Id, person, new(2026, 11, 1), new("x", "x", "x", "x", "x", PayMethod.Cash, null, null, null, null, null), [], new(gross, gross, gross, 30, 30, 0, 0, null), []) { Gross = gross, EmployerCost = 1000 });
            await db.SaveChangesAsync();
            await db.Set<PayrollRun>().Where(r => r.Id == run.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.State, RunState.Paid));
        }
        var officer = await c.Hr.Get($"/employees/{c.Officer}");
        var name = (string)officer["fullName"]!;

        var list = await Ask(c.Hr, "/analytics/builder/run", Spec("People", ["name", "department", "hireDate"], filters: [new { column = "employeeNo", op = "Is", value = (string)officer["employeeNo"]! }]));
        Assert.Equal(name, (string)Rows(list).Single()![0]!);
        var department = (string)Rows(list)[0]![1]!;

        var filter = new object[] { new { column = "department", op = "Is", value = department } };
        var cost = await Ask(Pay, "/analytics/builder/run", Spec("Cost", groupBy: ["department", "month"], measures: [new { how = "Count" }, new { how = "Sum", column = "cost" }, new { how = "Average", column = "gross" }], filters: filter));
        Assert.Equal([department, "2026-11", "2", "92000", "45000"], Rows(cost).Single()!.AsArray().Select(v => v!.GetValueKind() == System.Text.Json.JsonValueKind.Number ? ((decimal)v).ToString("0") : (string)v!));

        // HR without the right to salaries does not see them, whoever asks and however.
        Assert.Equal(403, (await c.Hr.Send(HttpMethod.Post, "/analytics/builder/run", Spec("Cost", ["name", "cost"]))).Status);
        Assert.DoesNotContain("\"Cost\"", (await c.Hr.Get("/analytics/builder")).ToJsonString());
        Assert.Equal(403, (await Pay.Send(HttpMethod.Post, "/analytics/builder/run", Spec("Hiring", ["department"]))).Status);
        foreach (var other in new[] { Top, c.Boss, Self(c) })
            Assert.Equal(403, (await other.Send(HttpMethod.Post, "/analytics/builder/run", Spec("People", ["name"]))).Status);
        // Women and men are off until the head of HR turns them on.
        Assert.Equal(403, (await c.Hr.Send(HttpMethod.Post, "/analytics/builder/run", Spec("People", groupBy: ["gender"], measures: [new { how = "Count" }]))).Status);

        foreach (var wrong in new[] { Spec("People"), Spec("People", ["salary"]), Spec("Leave", groupBy: ["month"], measures: [new { how = "Sum", column = "name" }]), Spec("People", ["name"], filters: [new { column = "hireDate", op = "AtLeast", value = "soon" }]), Spec("People", ["name"], months: 99) })
            Assert.Equal(422, (await c.Hr.Send(HttpMethod.Post, "/analytics/builder/run", wrong)).Status);

        // Kept reports: a shared one is found by those who may see its data, and changed only by whoever made it.
        var kept = $"Costs {Guid.NewGuid():N}";
        var id = (string)(await Ask(Head, "/analytics/saved", new { name = kept, spec = Spec("Cost", ["name", "cost"]), isShared = true }))["id"]!;
        Assert.Contains(kept, (await Pay.Get("/analytics/saved")).ToJsonString());
        Assert.DoesNotContain(kept, (await c.Hr.Get("/analytics/saved")).ToJsonString());
        Assert.Equal(404, (await Pay.Send(HttpMethod.Delete, $"/analytics/saved/{id}")).Status);
        Assert.Equal(204, (await Head.Send(HttpMethod.Delete, $"/analytics/saved/{id}")).Status);

        var overview = await Pay.Get("/payroll/overview");
        Assert.NotNull(overview["last"]!["departments"]);
        Assert.Equal(403, (await c.Hr.Send(HttpMethod.Get, "/payroll/overview")).Status);
    }
}
