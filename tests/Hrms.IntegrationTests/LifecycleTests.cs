using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using Hrms.Platform;

namespace Hrms.IntegrationTests;

public class LifecycleTests(Api api) : IClassFixture<Api>, IAsyncLifetime
{
    public Task InitializeAsync() { api.Later = default; return Task.CompletedTask; }
    public Task DisposeAsync() => InitializeAsync();

    private static object Status(Guid id, string @event, string date, string reason, string? until = null) => new { employmentId = id, @event, date, until, reasonCode = reason };

    [Fact]
    public async Task Probation_is_extended_then_confirmed()
    {
        var c = await Company.Create(api);
        var body = JsonSerializer.SerializeToNode(Company.Person("New", c.OfficerSeat, c.Manager))!.AsObject();
        body["hireDate"] = "2026-11-01";
        var id = await c.Hr.Create("/employees", body);
        Assert.Equal("2027-04-30", (string)(await c.Hr.Get($"/employees/{id}"))["probationUntil"]!);
        await c.Hr.Refused("employee.extension", "/employee-changes/status", Status(id, "ProbationExtension", "2026-12-27", "MORE_TIME", "2027-03-01"));
        await c.Approve(await c.Boss.Create("/employee-changes/status", Status(id, "ProbationExtension", "2026-12-27", "MORE_TIME", "2027-07-31"), "requestId"));
        Assert.Equal("2027-07-31", (string)(await c.Hr.Get($"/employees/{id}"))["probationUntil"]!);
        await c.Approve(await c.Hr.Create("/employee-changes/status", Status(id, "Confirmation", "2026-12-27", "COMPLETED"), "requestId"));
        var after = await c.Hr.Get($"/employees/{id}");
        Assert.Equal("Employed", (string)after["status"]!);
        Assert.Equal(2, after["events"]!.AsArray().Count);
        await c.Hr.Refused("employee.no_probation", "/employee-changes/status", Status(id, "Confirmation", "2026-12-27", "COMPLETED"));
    }

    [Fact]
    public async Task When_a_manager_leaves_the_team_goes_to_the_next_one_and_the_account_closes()
    {
        var c = await Company.Create(api);
        await c.Approve(await c.Hr.Create("/employee-changes",
            new { employmentId = c.Manager, @event = "ManagerChange", newPositionId = c.ManagerSeat, newManagerId = c.OtherManager, effectiveFrom = "2026-12-28", reasonCode = "REORGANISATION" }, "requestId"));
        var admin = api.As(c.Tenant, "admin", null, Roles.Administrator);
        var name = "u" + Guid.NewGuid().ToString("N")[..8];
        await admin.Create("/accounts", new { userName = name, displayName = "Manager", employmentId = c.Manager, roles = Array.Empty<string>() });

        await c.Boss.Refused("employee.reason", "/employee-changes/status", Status(c.Manager, "Separation", "2026-12-31", "RETIRED"));
        await c.Approve(await c.Boss.Create("/employee-changes/status", Status(c.Manager, "Separation", "2026-12-31", "RESIGNED"), "requestId"));
        var leaving = await c.Hr.Get($"/employees/{c.Manager}");
        Assert.Equal(("Leaving", "2026-12-31"), ((string)leaving["status"]!, (string)leaving["lastDay"]!));
        await c.Hr.Refused("employee.leaving", "/employee-changes/status", Status(c.Manager, "Separation", "2027-01-31", "RESIGNED"));

        async Task<Guid?> ManagerOn(string day) => (Guid?)(await c.Hr.Get($"/employees/{c.Officer}?asOf={day}"))["assignment"]!["managerId"];
        Assert.Equal(c.Manager, await ManagerOn("2026-12-31"));
        Assert.Equal(c.OtherManager, await ManagerOn("2027-01-01"));

        await api.RunDueWork();
        async Task<bool> IsOpen() => (bool)(await admin.Get("/accounts")).AsArray().Single(a => (string)a!["userName"]! == name)!["isActive"]!;
        Assert.True(await IsOpen());
        api.Later = TimeSpan.FromDays(5);
        await api.RunDueWork();
        Assert.False(await IsOpen());
        Assert.Equal("Left", (string)(await c.Hr.Get($"/employees/{c.Manager}"))["status"]!);
        var no = (string)leaving["employeeNo"]!;
        Assert.Equal(0, (int)(await c.Hr.Get($"/employees?search={no}"))["total"]!);
        Assert.Equal(1, (int)(await c.Hr.Get($"/employees?search={no}&status=Left"))["total"]!);

        // The seat is free, and the same person can come back under a new number.
        var again = JsonSerializer.SerializeToNode(Company.Person("ignored", c.ManagerSeat, null))!.AsObject();
        await c.Hr.Refused("employee.still_employed", $"/employees/{c.Manager}/rehire", With(again, "2026-12-31"));
        var back = await c.Hr.Create($"/employees/{c.Manager}/rehire", With(again, "2027-01-01"));
        var person = await c.Hr.Get($"/employees/{back}");
        Assert.Equal(("Manager", "Rehire"), ((string)person["fullName"]!, (string)person["history"]![0]!["event"]!));

        static JsonObject With(JsonObject body, string date) { var copy = body.DeepClone().AsObject(); copy["hireDate"] = date; return copy; }
    }

    [Fact]
    public async Task Personal_details_are_for_HR_and_the_person_and_change_through_HR()
    {
        var c = await Company.Create(api);
        var self = api.As(c.Tenant, "o" + c.Officer, c.Officer);
        Assert.Equal(404, (await c.Boss.Send(HttpMethod.Get, $"/employees/{c.Officer}/personal")).Status);
        var mine = (await self.Get($"/employees/{c.Officer}/personal")).AsObject();
        await self.Refused("person.same", "/employee-changes/profile", mine);
        mine["phone"] = "01711111111";
        mine["emergencyContacts"] = new JsonArray(new JsonObject { ["name"] = "Father", ["phone"] = "01722222222" });
        var request = await self.Create("/employee-changes/profile", mine, "requestId");
        Assert.Equal(404, (await c.Boss.Send(HttpMethod.Get, $"/approvals/{request}")).Status);

        // HR corrects something else in the meantime. The approval must not undo it.
        var byHr = (await c.Hr.Get($"/employees/{c.Officer}/personal")).AsObject();
        byHr["fatherName"] = "Abdul";
        await c.Hr.Ok(HttpMethod.Put, $"/employees/{c.Officer}/personal", byHr);
        await c.Approve(request);
        var after = await self.Get($"/employees/{c.Officer}/personal");
        Assert.Equal(("01711111111", "Abdul", "Father"), ((string)after["phone"]!, (string)after["fatherName"]!, (string)after["emergencyContacts"]![0]!["name"]!));
        byHr["dateOfBirth"] = "2020-01-01";
        await c.Hr.Refused("person.birth", $"/employees/{c.Officer}/personal", byHr, HttpMethod.Put);
        Assert.Equal(403, (await self.Send(HttpMethod.Put, $"/employees/{c.Officer}/personal", mine)).Status);
    }

    private static Task<(int Status, JsonNode? Body)> Upload(Caller who, Guid id, byte[] content, string name, bool isShared = false, string? expires = null)
    {
        var form = new MultipartFormDataContent { { new StringContent("Identity"), "kind" }, { new StringContent("Passport"), "title" }, { new StringContent(isShared ? "true" : "false"), "isShared" } };
        if (expires is not null) form.Add(new StringContent(expires), "expiresOn");
        form.Add(new ByteArrayContent(content), "file", name);
        return who.SendContent(HttpMethod.Post, $"/employees/{id}/documents", form);
    }

    [Fact]
    public async Task Documents_are_seen_only_by_those_they_are_for()
    {
        var c = await Company.Create(api);
        var self = api.As(c.Tenant, "o" + c.Officer, c.Officer);
        var pdf = "%PDF-1.4 test"u8.ToArray();
        var secret = await Upload(c.Hr, c.Officer, pdf, "warning.pdf");
        var shared = await Upload(c.Hr, c.Officer, pdf, "passport.pdf", true, "2027-01-15");
        Assert.True(secret.Status == 201 && shared.Status == 201, $"{secret} {shared}");
        Assert.Equal(201, (await Upload(self, c.Officer, [0xFF, 0xD8, 0xFF, 0xE0], "photo.jpg")).Status);
        Assert.Equal("document.file", (string)(await Upload(self, c.Officer, "MZ"u8.ToArray(), "photo.jpg")).Body!["code"]!);
        Assert.Equal(2, (await self.Get($"/employees/{c.Officer}/documents")).AsArray().Count);
        Assert.Equal(3, (await c.Hr.Get($"/employees/{c.Officer}/documents")).AsArray().Count);
        var path = $"/employees/{c.Officer}/documents/{secret.Body!["id"]}";
        Assert.Equal(404, (await self.Send(HttpMethod.Get, path + "/file")).Status);
        Assert.Equal(404, (await c.Boss.Send(HttpMethod.Get, $"/employees/{c.Officer}/documents")).Status);
        Assert.Equal(404, (await Upload(c.Boss, c.Officer, pdf, "x.pdf")).Status);
        Assert.Contains((await c.Hr.Get("/employees/due")).AsArray(), d => (Guid)d!["employmentId"]! == c.Officer && (string)d["kind"]! == "Document");
        await c.Hr.Ok(HttpMethod.Delete, path);
        Assert.Equal(2, (await c.Hr.Get($"/employees/{c.Officer}/documents")).AsArray().Count);
    }

    [Fact]
    public async Task A_face_beside_the_name_and_the_talk_on_leaving()
    {
        var c = await Company.Create(api);
        var self = api.As(c.Tenant, "self" + c.Officer, c.Officer);
        static HttpContent Picture(byte[] content, string name) => new MultipartFormDataContent { { new ByteArrayContent(content), "file", name } };
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 1, 2];
        Assert.Equal(204, (await c.Boss.Send(HttpMethod.Get, $"/employees/{c.Officer}/photo")).Status);
        Assert.Equal(200, (await self.SendContent(HttpMethod.Post, $"/employees/{c.Officer}/photo", Picture(png, "me.png"))).Status);
        Assert.Equal(200, (await c.Hr.SendContent(HttpMethod.Post, $"/employees/{c.Officer}/photo", Picture(png, "me.png"))).Status);
        Assert.Equal("photo.file", (string)(await self.SendContent(HttpMethod.Post, $"/employees/{c.Officer}/photo", Picture("MZ"u8.ToArray(), "me.png"))).Body!["code"]!);
        Assert.Equal(404, (await c.Boss.SendContent(HttpMethod.Post, $"/employees/{c.Officer}/photo", Picture(png, "me.png"))).Status);
        Assert.NotNull((await c.Boss.Get($"/employees/{c.Officer}"))["photoId"]);
        Assert.Equal(200, await c.Boss.Status($"/employees/{c.Officer}/photo"));
        await self.Ok(HttpMethod.Delete, $"/employees/{c.Officer}/photo");
        Assert.Null((await c.Hr.Get($"/employees/{c.Officer}"))["photoId"]);

        object Talk(string main) => new { main, others = new[] { "Pay", main }, ratings = new { Work = 4, Manager = 2 }, wouldReturn = true, toImprove = "More training" };
        await self.Refused("exit.stays", $"/employees/{c.Officer}/exit", Talk("Growth"), HttpMethod.Put);
        await c.Approve(await c.Boss.Create("/employee-changes/status", Status(c.Officer, "Separation", "2026-12-31", "RESIGNED"), "requestId"));
        await self.Ok(HttpMethod.Put, $"/employees/{c.Officer}/exit", Talk("Growth"));
        Assert.Equal(404, await c.Boss.Status($"/employees/{c.Officer}/exit"));
        var held = await c.Hr.Get($"/employees/{c.Officer}/exit");
        Assert.Equal(("Growth", 1, true), ((string)held["answers"]!["main"]!, held["answers"]!["others"]!.AsArray().Count, (bool)held["canWrite"]!));
        await c.Hr.Ok(HttpMethod.Put, $"/employees/{c.Officer}/exit", Talk("Commute"));
        Assert.Equal(409, (await self.Send(HttpMethod.Put, $"/employees/{c.Officer}/exit", Talk("Growth"))).Status);
        Assert.Equal(403, await self.Status("/employees/exits?year=2026"));
        var year = await c.Hr.Get("/employees/exits?year=2026");
        Assert.Contains(year["causes"]!.AsArray(), x => (string)x!["cause"]! == "Commute" && (int)x["main"]! >= 1);
        await c.Hr.File("/employees/exits.xlsx?year=2026");
    }

    [Fact]
    public async Task An_import_saves_all_rows_or_none_and_names_every_problem()
    {
        var c = await Company.Create(api, "gamma");
        var seat = (string)(await c.Hr.Get($"/organization/positions/{c.OfficerSeat}"))["code"]!;
        var top = (string)(await c.Hr.Get($"/organization/positions/{c.SeniorSeat}"))["code"]!;
        var tag = Guid.NewGuid().ToString("N")[..6];
        async Task<JsonNode> Import(bool save, params string[][] rows)
        {
            using var book = new XLWorkbook();
            var sheet = book.AddWorksheet("Employees");
            string[] head = ["EmployeeNo", "FullName", "HireDate", "PositionCode", "ManagerNo", "Gender"];
            for (var r = 0; r <= rows.Length; r++)
                for (var i = 0; i < head.Length; i++)
                    sheet.Cell(r + 1, i + 1).SetValue(r == 0 ? head[i] : rows[r - 1][i]);
            using var memory = new MemoryStream();
            book.SaveAs(memory);
            var form = new MultipartFormDataContent { { new StringContent(save ? "true" : "false"), "save" } };
            form.Add(new ByteArrayContent(memory.ToArray()), "file", "people.xlsx");
            var (status, body) = await c.Hr.SendContent(HttpMethod.Post, "/employees/import", form);
            Assert.True(status == 200, $"{status} {body}");
            return body!;
        }

        // The officer stands before the manager in the file, and was hired before the manager came.
        string[] officer = [tag + "-2", "Karim", "01/02/2020", seat, tag + "-1", "Male"], boss = [tag + "-1", "Rahima", "2022-03-01", top, "", "Female"];
        var bad = await Import(true, officer, boss, [tag + "-3", "", "31/31/2020", seat, "", "Robot"], [tag + "-4", "X", "2024-01-01", "NOWHERE", "", ""], [tag + "-5", "Y", "2024-01-01", seat, "NOBODY", ""]);
        Assert.False((bool)bad["isSaved"]!);
        Assert.Equal([4, 4, 4, 5, 6], bad["problems"]!.AsArray().Select(p => (int)p!["row"]!));
        Assert.Equal(0, (int)(await c.Hr.Get($"/employees?search={tag}"))["total"]!);

        Assert.False((bool)(await Import(false, officer, boss))["isSaved"]!);
        Assert.True((bool)(await Import(true, officer, boss))["isSaved"]!);
        var found = (await c.Hr.Get($"/employees?search={tag}-2"))["items"]![0]!;
        Assert.Equal("Rahima", (string)found["manager"]!);
        var full = await c.Hr.Get($"/employees/{found["id"]}");
        Assert.Equal(("2020-02-01", "2022-03-01", "Employed"), ((string)full["hireDate"]!, (string)full["history"]![0]!["effectiveFrom"]!, (string)full["status"]!));
        Assert.Equal("duplicate", (string)(await Import(true, officer))["problems"]![0]!["code"]!);
    }
}
