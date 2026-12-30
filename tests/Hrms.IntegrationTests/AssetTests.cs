using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using Hrms.Platform;

namespace Hrms.IntegrationTests;

/// <summary>It is 27 December 2026, noon in Dhaka.</summary>
public class AssetTests(Api api) : IClassFixture<Api>, IAsyncLifetime
{
    public Task InitializeAsync() { api.Later = default; return Task.CompletedTask; }
    public Task DisposeAsync() => InitializeAsync();

    private static string UserOf(Guid employment) => "user" + employment;
    private static Caller Me(Company c, Guid employment, params string[] roles) => c.Api.As(c.Tenant, UserOf(employment), employment, roles);
    private static Task<Guid> Account(Company c, string user, Guid? employment, params string[] roles) =>
        c.Api.As(c.Tenant, "admin", null, Roles.Administrator).Create("/accounts", new { userName = user, displayName = user, employmentId = employment, roles });
    private static async Task<string> News(Caller who) => (await who.Get("/notifications")).ToJsonString();
    private static Caller Keeper(Company c) => c.Api.As(c.Tenant, "keeper", null, Roles.Assets);

    private static string Letters() => string.Concat(Guid.NewGuid().ToByteArray().Take(6).Select(b => (char)('A' + b % 26)));
    private static async Task<(Guid Kind, string Prefix)> Kind(Company c, int? service = null, bool asked = true)
    {
        var prefix = Letters();
        return (await Keeper(c).Create("/assets/categories", new { name = "Laptop " + prefix, nameBn = "ল্যাপটপ", prefix, isReturned = true, canBeAsked = asked, serviceMonths = service, lifeMonths = 48 }), prefix);
    }

    private static Task<Guid> Thing(Company c, Guid kind, string name = "Laptop", string? warranty = null) =>
        Keeper(c).Create("/assets", new { categoryId = kind, data = new { name, serial = "S-1", boughtOn = "2025-12-01", price = 96000, warrantyUntil = warranty } });

    private static object Give(Guid person, string? dueBack = null, Guid? wish = null) => new { employmentId = person, on = "2026-12-27", condition = "New", dueBack, wishId = wish };

    [Fact]
    public async Task A_thing_goes_to_a_person_and_comes_back()
    {
        var c = await Company.Create(api);
        await Account(c, UserOf(c.Officer), c.Officer);
        var (kind, prefix) = await Kind(c);
        var (first, second) = (await Thing(c, kind), await Thing(c, kind));
        var (keeper, me) = (Keeper(c), Me(c, c.Officer));
        Assert.Equal([$"{prefix}-0001", $"{prefix}-0002"], (await keeper.Get($"/assets?categoryId={kind}"))["items"]!.AsArray().Select(a => (string)a!["tag"]!));
        Assert.Equal(403, await me.Status("/assets"));
        Assert.Equal(403, await me.Status("/assets/labels"));
        Assert.Equal([$"{prefix}-0001", $"{prefix}-0002"], (await keeper.Get($"/assets/labels?categoryId={kind}"))["items"]!.AsArray().Select(a => (string)a!["tag"]!));
        Assert.Equal(403, await me.Status($"/assets/{first}"));
        Assert.Equal(404, await api.As("beta", "keeper", null, Roles.Assets).Status($"/assets/{first}"));

        await keeper.Ok(HttpMethod.Post, $"/assets/{first}/give", Give(c.Officer));
        Assert.Equal(409, (await keeper.Post($"/assets/{first}/give", Give(c.Manager))).Status);
        Assert.Contains("AssetGiven", await News(me));
        var mine = (await me.Get("/assets/mine"))["things"]!.AsArray().Single()!;
        Assert.False((bool)mine["isConfirmed"]!);
        Assert.Equal(404, (await c.Boss.Post($"/assets/handovers/{mine["id"]}/confirm", new { })).Status);
        await me.Ok(HttpMethod.Post, $"/assets/handovers/{mine["id"]}/confirm");
        Assert.NotNull((await keeper.Get($"/assets/{first}"))["handovers"]![0]!["confirmedAt"]);
        // The manager and HR see it on the page of the employee, a colleague does not.
        Assert.Single((await c.Boss.Get($"/assets/employees/{c.Officer}"))["things"]!.AsArray());
        Assert.Equal(404, await c.NewBoss.Status($"/assets/employees/{c.Officer}"));
        Assert.Contains($"{prefix}-0001", (await c.Hr.Get($"/employees/{c.Officer}/clearance")).ToJsonString());
        Assert.Equal(404, await c.Boss.Status($"/employees/{c.Officer}/clearance"));
        Assert.Equal(409, (await keeper.Post($"/assets/{first}/end", new { why = "Old" })).Status);

        await keeper.Refused("asset.day", $"/assets/{first}/take-back", new { on = "2026-12-01", condition = "Good" });
        await keeper.Ok(HttpMethod.Post, $"/assets/{first}/take-back", new { on = "2026-12-27", condition = "Worn", note = "A scratch", place = "Store" });
        Assert.Empty((await c.Hr.Get($"/employees/{c.Officer}/clearance")).AsArray());
        await keeper.Ok(HttpMethod.Post, $"/assets/{first}/end", new { why = "Sold" });
        Assert.Equal(409, (await keeper.Post($"/assets/{first}/give", Give(c.Officer))).Status);
        Assert.Single((await keeper.Get($"/assets?categoryId={kind}"))["items"]!.AsArray());
        Assert.Equal(72000m, (decimal)(await keeper.Get($"/assets/{second}"))["bookValue"]!);
        var seen = (await keeper.Post("/assets/seen", new { tags = $"{prefix.ToLowerInvariant()}-0002, nothing-1", place = "Floor 3" })).Body!;
        Assert.Equal((1, "NOTHING-1"), ((int)seen["seen"]!, (string)seen["unknown"]![0]!));
        Assert.Empty((await keeper.Get($"/assets?categoryId={kind}&notSeenSince=2026-12-01"))["items"]!.AsArray());
        await keeper.File("/assets/register.xlsx");
        await api.As(c.Tenant, "top", null, Roles.Management).Ok(HttpMethod.Get, "/assets/overview");
    }

    [Fact]
    public async Task A_request_is_approved_and_answered_with_a_thing()
    {
        var c = await Company.Create(api);
        var (kind, _) = await Kind(c);
        var (notAsked, _) = await Kind(c, asked: false);
        var me = Me(c, c.Officer);
        await me.Refused("asset.kind", "/assets/requests", new { categoryId = notAsked, reason = "x" });
        await me.Refused("asset.day", "/assets/requests", new { categoryId = kind, reason = "x", neededBy = "2026-12-01" });
        var request = await me.Create("/assets/requests", new { categoryId = kind, reason = "I work at home", neededBy = "2027-01-10" }, "requestId");
        var wish = (Guid)(await me.Get("/assets/mine"))["requests"]![0]!["id"]!;
        Assert.Contains("I work at home", (await c.Boss.Get($"/approvals/{request}")).ToJsonString());
        var thing = await Thing(c, kind);
        Assert.Equal(409, (await Keeper(c).Post($"/assets/{thing}/give", Give(c.Officer, wish: wish))).Status); // not approved yet
        await c.Approve(request);
        var waiting = (await Keeper(c).Get("/assets/waiting"))["requests"]!.AsArray().Single(r => (Guid)r!["id"]! == wish)!;
        Assert.Equal(thing, (Guid)waiting["inStock"]![0]!["id"]!);
        await Keeper(c).Ok(HttpMethod.Post, $"/assets/{thing}/give", Give(c.Officer, wish: wish));
        Assert.Equal("Given", (string)(await me.Get("/assets/mine"))["requests"]![0]!["state"]!);

        var second = await me.Create("/assets/requests", new { categoryId = kind, reason = "Another one" });
        Assert.Equal(404, (await c.Boss.Send(HttpMethod.Delete, $"/assets/requests/{second}")).Status);
        await me.Ok(HttpMethod.Delete, $"/assets/requests/{second}");
        Assert.Equal(409, (await me.Send(HttpMethod.Delete, $"/assets/requests/{second}")).Status);
        api.Model.UseTool("get_my_assets");
        Assert.Contains("S-1", (string)(await me.Post("/assistant/questions", new { question = "?" })).Body!["answer"]!);
    }

    [Fact]
    public async Task Damage_and_loss_are_reported_and_settled_by_somebody_else()
    {
        var c = await Company.Create(api);
        await Account(c, UserOf(c.Officer), c.Officer);
        var (kind, _) = await Kind(c, service: 6);
        var (broken, lost) = (await Thing(c, kind), await Thing(c, kind, "Lost laptop"));
        var (keeper, me) = (Keeper(c), Me(c, c.Officer, Roles.Assets)); // keeps things and has some
        foreach (var thing in new[] { broken, lost })
            await keeper.Ok(HttpMethod.Post, $"/assets/{thing}/give", Give(c.Officer));
        var mine = (await me.Get("/assets/mine"))["things"]!.AsArray().ToDictionary(t => (Guid)t!["assetId"]!, t => (Guid)t!["id"]!);
        var damage = await me.Create($"/assets/handovers/{mine[broken]}/report", new { kind = "Damage", text = "The screen is dark" });
        Assert.Equal(409, (await me.Post($"/assets/handovers/{mine[broken]}/report", new { kind = "Damage", text = "Again" })).Status);
        var loss = await me.Create($"/assets/handovers/{mine[lost]}/report", new { kind = "Loss", text = "Left in a bus" });
        Assert.Equal(403, (await me.Post($"/assets/reports/{damage}/settle", new { outcome = "NothingToDo" })).Status);

        await keeper.Ok(HttpMethod.Post, $"/assets/reports/{damage}/settle", new { outcome = "Repair", answer = "We repair it" });
        Assert.Equal("InRepair", (string)(await keeper.Get($"/assets/{broken}"))["state"]!);
        await keeper.Ok(HttpMethod.Post, $"/assets/{broken}/service/done", new { to = "2026-12-27", cost = 4500, result = "New screen" });
        var after = await keeper.Get($"/assets/{broken}");
        Assert.Equal(("WithPerson", 4500m, "2027-06-27"), ((string)after["state"]!, (decimal)after["serviceCost"]!, (string)after["nextService"]!));
        Assert.Contains("AssetRepaired", await News(me));

        await keeper.Refused("asset.outcome", $"/assets/reports/{loss}/settle", new { outcome = "Repair" });
        await keeper.Ok(HttpMethod.Post, $"/assets/reports/{loss}/settle", new { outcome = "WrittenOff", toPay = 20000 });
        Assert.Equal("Retired", (string)(await keeper.Get($"/assets/{lost}"))["state"]!);
        Assert.Equal(["asset", "assetPayment"], (await c.Hr.Get($"/employees/{c.Officer}/clearance")).AsArray().Select(p => (string)p!["kind"]!));
        await keeper.Ok(HttpMethod.Post, $"/assets/reports/{loss}/paid");
        Assert.Single((await c.Hr.Get($"/employees/{c.Officer}/clearance")).AsArray());
    }

    [Fact]
    public async Task Services_warranties_and_things_lent_are_remembered()
    {
        var c = await Company.Create(api);
        var name = "keeper" + Guid.NewGuid().ToString("N")[..6];
        await Account(c, name, null, Roles.Assets);
        await Account(c, UserOf(c.Officer), c.Officer);
        var (kind, prefix) = await Kind(c, service: 6);
        var thing = await Thing(c, kind, warranty: "2027-01-20");
        await Keeper(c).Ok(HttpMethod.Post, $"/assets/{thing}/give", Give(c.Officer, dueBack: "2027-01-05"));
        await api.RunDueWork();
        Assert.DoesNotContain("AssetDueBack", await News(Me(c, c.Officer)));
        api.Later = TimeSpan.FromDays(12);
        await api.RunDueWork();
        await api.RunDueWork();
        int Count(JsonNode news, string what) => news["items"]!.AsArray().Count(n => (string)n!["kind"]! == what && n.ToJsonString().Contains(prefix));
        Assert.Equal(1, Count(await Me(c, c.Officer).Get("/notifications"), "AssetDueBack"));
        var keeper = api.As(c.Tenant, name, null, Roles.Assets);
        Assert.Equal(1, Count(await keeper.Get("/notifications"), "AssetWarranty"));
        api.Later = TimeSpan.FromDays(190);
        await api.RunDueWork();
        Assert.Equal(1, Count(await keeper.Get("/notifications"), "AssetServiceDue"));
        Assert.Contains((await keeper.Get("/assets?due=true"))["items"]!.AsArray(), a => (Guid)a!["id"]! == thing);
    }

    [Fact]
    public async Task A_register_comes_from_Excel_completely_or_not_at_all()
    {
        var c = await Company.Create(api);
        var (kind, prefix) = await Kind(c);
        var no = (string)(await c.Hr.Get($"/employees/{c.Officer}"))["employeeNo"]!;
        MultipartFormDataContent Book(params string[][] rows)
        {
            using var book = new XLWorkbook();
            var sheet = book.AddWorksheet();
            string[] names = ["Tag", "Category", "Name", "BoughtOn", "Price", "HolderNo"];
            foreach (var (row, r) in rows.Prepend(names).Select((row, r) => (row, r)))
            {
                foreach (var (cell, i) in row.Select((cell, i) => (cell, i)))
                    sheet.Cell(r + 1, i + 1).SetValue(cell);
            }
            using var memory = new MemoryStream();
            book.SaveAs(memory);
            return new() { { new ByteArrayContent(memory.ToArray()) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } }, "file", "assets.xlsx" } };
        }
        var keeper = Keeper(c);
        var bad = (await keeper.SendContent(HttpMethod.Post, "/assets/import?save=true", Book([$"{prefix}-0007", prefix, "One", "2025-01-01", "1000", no], [$"{prefix}-0007", "??", "Two", "January", "much", "nobody"]))).Body!;
        Assert.False((bool)bad["isSaved"]!);
        Assert.Equal(5, bad["problems"]!.AsArray().Count);
        var good = Book([$"{prefix}-0007", prefix, "One", "2025-01-01", "1000", no], ["", prefix, "Two", "", "", ""]);
        Assert.True((bool)(await keeper.SendContent(HttpMethod.Post, "/assets/import?save=true", good)).Body!["isSaved"]!);
        Assert.Equal([$"{prefix}-0007", $"{prefix}-0008"], (await keeper.Get($"/assets?categoryId={kind}"))["items"]!.AsArray().Select(a => (string)a!["tag"]!));
        Assert.Single((await Me(c, c.Officer).Get("/assets/mine"))["things"]!.AsArray());
        Assert.Equal(403, (await Me(c, c.Officer).SendContent(HttpMethod.Post, "/assets/import?save=false", Book([prefix, prefix, "x", "", "", ""]))).Status);
        await keeper.File("/assets/template.xlsx");
    }
}
