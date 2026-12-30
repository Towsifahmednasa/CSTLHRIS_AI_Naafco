using System.Text.Json.Nodes;
using Hrms.Organization;
using Hrms.Payroll;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.IntegrationTests;

/// <summary>It is 27 December 2026, noon in Dhaka.</summary>
public class AnalyticsTests(Api api) : IClassFixture<Api>, IAsyncLifetime
{
    public Task InitializeAsync() { api.Later = default; return Task.CompletedTask; }
    public Task DisposeAsync() => InitializeAsync();

    private Caller Head => api.As("alpha", "head", null, Roles.HrHead);
    private Caller Top => api.As("alpha", "top", null, Roles.Management);
    private Caller Pay => api.As("alpha", "pay1", null, Roles.Payroll);

    private async Task<T> Data<T>(Func<HrmsDbContext, Task<T>> work)
    {
        await using var services = api.ServicesOf("alpha");
        return await work(services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>());
    }

    private Task<Guid> Unit(Company c) => Data(db => db.Set<Position>().Where(p => p.Id == c.OfficerSeat).Select(p => p.DepartmentId).SingleAsync());

    /// <summary>A paid month without going through payroll, which has its own tests.</summary>
    private Task Paid(DateOnly month, params (Guid Person, decimal Gross)[] people) => Data(async db =>
    {
        var run = new PayrollRun(month);
        db.Add(run);
        await db.SaveChangesAsync();
        foreach (var (person, gross) in people)
            db.Add(new PayResult(run.Id, person, month, new("x", "x", "x", "x", "x", PayMethod.Cash, null, null, null, null, null), [], new(gross, gross, gross, 30, 30, 0, 0, null), []) { Gross = gross, EmployerCost = 1000 });
        await db.SaveChangesAsync();
        return await db.Set<PayrollRun>().Where(r => r.Id == run.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.State, RunState.Paid));
    });

    [Fact]
    public async Task Everyone_sees_the_figures_that_are_theirs()
    {
        var c = await Company.Create(api);
        var unit = await Unit(c);
        await Paid(new(2026, 11, 1), (c.Officer, 30_000), (c.Manager, 60_000));
        var path = $"/analytics?unitId={unit}";

        var hr = await c.Hr.Get(path);
        Assert.Equal((3, 9, false), ((int)hr["now"]!["headcount"]!, (int)hr["now"]!["seats"]!, (bool)hr["hasCost"]!));
        Assert.Equal(12, hr["months"]!.AsArray().Count);
        Assert.Null(hr["now"]!["cost"]);
        Assert.Null(hr["genders"]);
        Assert.DoesNotContain("92000", hr.ToJsonString());

        var pay = await Pay.Get(path);
        Assert.Equal((92_000m, 46_000m, 1), ((decimal)pay["now"]!["cost"]!, (decimal)pay["now"]!["costPerHead"]!, (int)pay["costMonths"]!));
        var top = await Top.Get(path); // two people are too few
        Assert.True((bool)top["hasCost"]!);
        Assert.True((bool)top["hidesSmall"]!);
        Assert.DoesNotContain("92000", top.ToJsonString());
        Assert.DoesNotContain("46000", (await Top.Get($"/analytics/forecast?unitId={unit}")).ToJsonString());
        Assert.Equal(46_000m, (decimal)(await Pay.Get($"/analytics/forecast?unitId={unit}"))["costPerHead"]!);

        var boss = await c.Boss.Get("/analytics");
        Assert.Equal((1, true, false), ((int)boss["now"]!["headcount"]!, (bool)boss["isMyPeople"]!, (bool)boss["hasCost"]!));
        Assert.Null(boss["hiring"]);
        Assert.Equal(403, await c.NewBoss.Status("/analytics")); // leads nobody
        Assert.Equal(403, await c.Boss.Status("/analytics/forecast"));
        Assert.Equal(403, await c.Boss.Status("/analytics/plans"));
        await c.Hr.File($"/analytics/export.xlsx?unitId={unit}");
        Assert.Contains("analytics", (await Head.Get("/documents/log")).ToJsonString());
        await c.Hr.File("/analytics/export.xlsx?from=2026-01-01&to=2026-03-01");
        Assert.Equal(422, await c.Hr.Status("/analytics?from=2020-01-01&to=2026-01-01"));
        Assert.Equal(422, await c.Hr.Status("/analytics?from=2027-03-01&to=2027-04-01"));
        Assert.Equal(404, await c.Hr.Status($"/analytics?unitId={Guid.NewGuid()}"));
    }

    [Fact]
    public async Task Diversity_is_off_until_the_head_of_HR_turns_it_on()
    {
        var c = await Company.Create(api);
        Assert.Equal(403, (await c.Hr.Send(HttpMethod.Put, "/analytics/settings", new { smallestGroup = 5, showsDiversity = true })).Status);
        await Head.Refused("analytics.settings", "/analytics/settings", new { smallestGroup = 1, showsDiversity = true }, HttpMethod.Put);
        await Head.Ok(HttpMethod.Put, "/analytics/settings", new { smallestGroup = 5, showsDiversity = true });
        try
        {
            var small = await c.Hr.Get($"/analytics?unitId={await Unit(c)}");
            Assert.All(small["genders"]!.AsArray(), g => Assert.Null(g!["value"])); // three people
            Assert.True((bool)small["hidesSmall"]!);
            Assert.Null((await Pay.Get("/analytics"))["ages"]);
            Assert.Null((await c.Boss.Get("/analytics"))["ages"]);
        }
        finally
        {
            await Head.Ok(HttpMethod.Put, "/analytics/settings", new { smallestGroup = 5, showsDiversity = false });
        }
    }

    [Fact]
    public async Task A_report_comes_every_month_and_is_cut_for_its_reader()
    {
        var c = await Company.Create(api);
        await Paid(new(2026, 10, 1), (c.Officer, 77_777), (c.Manager, 77_777));
        var admin = api.As("alpha", "admin", null, Roles.Administrator);
        await admin.Create("/accounts", new { userName = "reader" + c.Officer, displayName = "Reader", employmentId = c.Officer, roles = Array.Empty<string>() });
        var reader = api.As("alpha", "reader" + c.Officer, c.Officer);
        object Plan(string next = "2026-12-27", object? sections = null) => new
        {
            data = new { name = "Monthly figures", unitId = await2(Unit(c)), sections = sections ?? new[] { "Workforce", "Cost" }, every = "Month", span = 3, userIds = Array.Empty<string>(), employmentIds = new[] { c.Officer }, isActive = true }, nextOn = next,
        };
        await c.Hr.Refused("analytics.next", "/analytics/plans", Plan("2026-12-01"));
        await c.Hr.Refused("analytics.day", "/analytics/plans", Plan("2027-01-31"));
        await c.Hr.Refused("analytics.plan", "/analytics/plans", Plan(sections: Array.Empty<string>()));
        Assert.Equal(403, (await reader.Post("/analytics/plans", Plan())).Status);
        var plan = await c.Hr.Create("/analytics/plans", Plan());
        await api.RunDueWork();
        await api.RunDueWork();
        var made = Assert.Single((await reader.Get("/analytics/reports")).AsArray())!;
        Assert.Contains("ReportReady", (await reader.Get("/notifications")).ToJsonString());
        Assert.Equal("2027-01-27", (string)(await c.Hr.Get("/analytics/plans"))["items"]!.AsArray().Single(p => (Guid)p!["id"]! == plan)!["nextOn"]!);

        var path = $"/analytics/reports/{made["id"]}";
        var seen = await reader.Get(path);
        Assert.Equal(("2026-09-01", "2026-11-30", 3), ((string)seen["view"]!["from"]!, (string)seen["view"]!["to"]!, (int)seen["view"]!["now"]!["headcount"]!));
        Assert.DoesNotContain("157554", seen.ToJsonString()); // cost with what the company pays on top
        Assert.Null(seen["view"]!["training"]);
        Assert.Contains("157554", (await Head.Get(path)).ToJsonString());
        await reader.File(path + "/export.xlsx");
        Assert.Equal(404, await c.Boss.Status(path));
        Assert.Empty((await c.Boss.Get("/analytics/reports")).AsArray());

        api.Later = TimeSpan.FromDays(70); // two turns were missed, one report is enough
        await api.RunDueWork();
        Assert.Equal(2, (await reader.Get("/analytics/reports")).AsArray().Count);

        static Guid await2(Task<Guid> task) => task.GetAwaiter().GetResult();
    }

    [Fact]
    public async Task Assumptions_are_kept_and_worked_out_anew()
    {
        var c = await Company.Create(api);
        var input = new { unitId = await Unit(c), months = 6, joinersPerMonth = 1, leaversPercent = 0, raisePercent = 0, raiseInMonth = 1 };
        var id = await c.Hr.Create("/analytics/scenarios", new { name = "Grow", input });
        Assert.Contains("Grow", (await Top.Get("/analytics/scenarios")).ToJsonString());
        var (_, forecast) = await c.Hr.Post("/analytics/forecast", input);
        Assert.Equal(("2027-01-01", 9m), ((string)forecast!["months"]![0]!["month"]!, (decimal)forecast["months"]![5]!["headcount"]!));
        await c.Hr.Refused("analytics.scenario", "/analytics/forecast", new { months = 60, joinersPerMonth = 1, leaversPercent = 0, raisePercent = 0, raiseInMonth = 1 });
        Assert.Equal(404, (await Top.Send(HttpMethod.Delete, $"/analytics/scenarios/{id}")).Status);
        Assert.Equal(204, (await c.Hr.Send(HttpMethod.Delete, $"/analytics/scenarios/{id}")).Status);
    }

    [Fact]
    public async Task The_assistant_gets_groups_and_never_people()
    {
        var c = await Company.Create(api);
        for (var i = 0; i < 2; i++)
            await c.Hr.Create("/employees", Company.Person("Zakia Hidden", c.OfficerSeat, c.Manager));
        api.Model.Answer = (_, _) => new TextContent("""{"summary":"Five people.","points":["Three joined."," "],"questions":["Why?"]}""");
        var (status, reading) = await c.Hr.Post($"/analytics/explain?unitId={await Unit(c)}", new { });
        Assert.Equal((200, "Five people.", 1), (status, (string)reading!["summary"]!, reading["points"]!.AsArray().Count));
        Assert.DoesNotContain("Zakia", api.Model.SeenText);
        Assert.DoesNotContain(c.Officer.ToString(), api.Model.SeenText);
        var small = await Company.Create(api);
        await small.Hr.Refused("analytics.too_few", $"/analytics/explain?unitId={await Unit(small)}", new { });
    }
}
