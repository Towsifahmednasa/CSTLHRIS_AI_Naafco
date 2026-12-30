using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Hrms.Platform;

namespace Hrms.IntegrationTests;

/// <summary>The clock stands at Sunday 27 December 2026, 12:00 in Dhaka. Friday is free.</summary>
public class TimeTests(Api api) : IClassFixture<Api>, IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        api.Later = default;
        var hr = api.As("alpha", "hr1", null, Roles.HrAdmin);
        await Settings(hr);
    }

    public Task DisposeAsync() { api.Later = default; return Task.CompletedTask; }

    private static async Task Settings(Caller hr, string webPunch = "Anywhere", bool overtimeNeedsApproval = true, bool wantsPhoto = false)
    {
        var shift = (string)(await hr.Get("/time/setup"))["shifts"]!.AsArray().Single(s => (string)s!["code"]! == "GENERAL")!["id"]!;
        await hr.Ok(HttpMethod.Put, "/time/settings", new { weeklyOff = new[] { "Friday" }, defaultShiftId = shift, webPunch, startsOn = "2026-10-01", overtimeNeedsApproval, wantsPhoto, photoDays = 30 });
    }

    private Caller Me(Company c) => api.As(c.Tenant, "officer" + c.Officer, c.Officer);

    private static async Task<Guid> Type(Caller caller, string code) =>
        (Guid)(await caller.Get("/leave/types")).AsArray().Single(t => (string)t!["code"]! == code)!["id"]!;

    private static async Task<decimal> Balance(Caller caller, string code, int year = 2026) =>
        (decimal)(await caller.Get($"/leave/balances?year={year}")).AsArray().Single(b => (string)b!["code"]! == code)!["balance"]!;

    private static object Leave(Guid type, string from, string? to = null, bool half = false, Guid? document = null, Guid? who = null) =>
        new { leaveTypeId = type, from, to = to ?? from, isHalfDay = half, reason = "Family", documentId = document, employmentId = who };

    private static async Task<string> No(Caller hr, Guid id) => (string)(await hr.Get($"/employees/{id}"))["employeeNo"]!;

    private static async Task<JsonNode> Day(Caller caller, string date, Guid? who = null) =>
        (await caller.Get($"/attendance/days?month={date}{(who is null ? "" : $"&employmentId={who}")}"))["days"]!.AsArray().Single(d => (string)d!["date"]! == date)!;

    private async Task Clock(Company c, params string[] times)
    {
        var no = await No(c.Hr, c.Officer);
        var (status, body) = await c.Hr.Post("/attendance/imports", new { text = string.Join('\n', times.Select(t => $"{no},{t}")) });
        Assert.True(status == 200 && (int)body!["problemCount"]! == 0, body?.ToString());
    }

    [Fact]
    public async Task The_roster_is_watched_and_two_people_exchange_their_shifts()
    {
        var c = await Company.Create(api);
        var me = Me(c);
        var other = await c.Hr.Create("/employees", Company.Person("Second Officer", c.OfficerSeat, c.Manager));
        var partner = api.As(c.Tenant, "officer" + other, other);
        var night = await c.Hr.Create("/time/shifts", new { code = "N" + other.ToString()[..8], rules = new { name = "Night", start = "22:00", end = "06:00", breakMinutes = 0, graceMinutes = 10, overtimeAfterMinutes = 30 } });
        // The officer works the night to Tuesday, and then the usual day.
        await c.Boss.Ok(HttpMethod.Put, "/attendance/roster", new { items = new[] { new { employmentId = c.Officer, date = "2026-12-28", shiftId = night } } });
        var warnings = (await c.Boss.Get("/attendance/roster/warnings?from=2026-12-27&to=2027-01-02")).AsArray();
        Assert.Equal((3, 10), warnings.Where(w => (string)w!["kind"]! == "Rest" && (string)w["date"]! == "2026-12-29").Select(w => ((int)w!["value"]!, (int)w["limit"]!)).Single());

        await me.Refused("roster.swap_same", "/attendance/swaps", new { partnerId = other, date = "2026-12-30" });
        await me.Refused("roster.swap", "/attendance/swaps", new { partnerId = other, date = "2026-12-20" });
        var swap = await me.Create("/attendance/swaps", new { partnerId = other, date = "2026-12-28", note = "Exam" });
        Assert.Contains((await me.Get("/attendance/swaps/colleagues?date=2026-12-28")).AsArray(), p => (string?)p!["shift"] == "Night" && (bool)p["isMe"]!);
        Assert.Equal(404, (await me.Post($"/attendance/swaps/{swap}/answer", new { isYes = true })).Status);
        Assert.Contains((await partner.Get("/matters"))["items"]!.AsArray(), m => (string)m!["kind"]! == "Swap");
        await partner.Ok(HttpMethod.Post, $"/attendance/swaps/{swap}/answer", new { isYes = true });
        var request = (Guid)(await c.Boss.Get("/approvals/inbox")).AsArray().Single(r => (string)r!["transactionType"]! == "attendance.swap")!["id"]!;
        var asked = (await c.Boss.Get($"/approvals/{request}"))["payload"]!;
        Assert.Contains(asked["warnings"]!.AsArray(), w => (string)w!["employee"]! == "Second Officer");
        await c.Approve(request);
        var after = (await c.Boss.Get("/attendance/roster?from=2026-12-28&to=2026-12-28"))["items"]!.AsArray();
        Assert.Equal((Guid?)night, (Guid?)after.Single(r => (Guid)r!["id"]! == other)!["days"]![0]!["shiftId"]);
        Assert.Equal("Approved", (string)(await me.Get("/attendance/swaps"))["items"]!.AsArray().Single()!["state"]!);
        Assert.Equal(409, (await partner.Post($"/attendance/swaps/{swap}/answer", new { isYes = false })).Status);
    }

    [Fact]
    public async Task Work_on_a_free_day_earns_a_day_off_or_overtime_but_not_both()
    {
        var c = await Company.Create(api);
        var me = Me(c);
        // Two Fridays, which are free.
        await Clock(c, "2026-12-11 09:00", "2026-12-11 17:00", "2026-12-18 09:00", "2026-12-18 12:30");
        await me.Refused("roster.comp", "/attendance/comp", new { date = "2026-12-10", reason = "Stock count" });
        var request = await me.Create("/attendance/comp", new { date = "2026-12-11", reason = "Stock count" }, "requestId");
        await me.Refused("roster.comp_open", "/attendance/comp", new { date = "2026-12-11", reason = "Again" });
        await me.Refused("roster.overtime_comp", "/attendance/overtime", new { date = "2026-12-11", minutes = 60, reason = "Again" });
        await c.Approve(request);
        await c.Approve(await me.Create("/attendance/comp", new { date = "2026-12-18", reason = "Stock count" }, "requestId"));
        Assert.Equal(1.5m, await Balance(me, "COMP"));
        await c.Approve(await me.Create("/leave/requests", Leave(await Type(me, "COMP"), "2026-12-29"), "requestId"));
        Assert.Equal(0.5m, await Balance(me, "COMP"));
    }

    [Fact]
    public async Task Leave_uses_days_when_it_is_approved_and_gives_them_back_when_cancelled()
    {
        var c = await Company.Create(api);
        await c.Hr.Ok(HttpMethod.Post, "/leave/years/2026");
        var me = Me(c);
        var casual = await Type(me, "CASUAL");
        Assert.Equal(10, await Balance(me, "CASUAL"));

        // Thursday to Sunday, and Friday is free anyway.
        await me.Refused("leave.year", "/leave/requests", Leave(casual, "2026-12-31", "2027-01-02"));
        var preview = (await me.Post("/leave/requests/check", Leave(casual, "2026-12-29", "2026-12-31"))).Body!;
        Assert.Equal((3m, 7m), ((decimal)preview["days"]!, (decimal)preview["balanceAfter"]!));
        await me.Refused("leave.too_long", "/leave/requests", Leave(casual, "2026-12-26", "2026-12-30"));
        await me.Refused("leave.only_hr", "/leave/requests", Leave(await Type(c.Hr, "MATERNITY"), "2026-12-29"));
        await me.Refused("leave.no_days", "/leave/requests", Leave(casual, "2026-12-25"));

        var (status, sent) = await me.Post("/leave/requests", Leave(casual, "2026-12-29", "2026-12-31"));
        Assert.Equal(202, status);
        await me.Refused("leave.overlap", "/leave/requests", Leave(casual, "2026-12-31"));
        Assert.Equal(10, await Balance(me, "CASUAL"));
        Assert.Equal(200, (await c.Boss.Decide((Guid)sent!["requestId"]!, "approve")).Status);
        Assert.Equal(7, await Balance(me, "CASUAL"));

        await me.Ok(HttpMethod.Post, $"/leave/requests/{sent["id"]}/cancel");
        Assert.Equal(10, await Balance(me, "CASUAL"));
    }

    [Fact]
    public async Task A_leave_that_was_asked_for_can_be_withdrawn_and_corrected()
    {
        var c = await Company.Create(api);
        await c.Hr.Ok(HttpMethod.Post, "/leave/years/2026");
        var me = Me(c);
        var casual = await Type(me, "CASUAL");
        var (_, sent) = await me.Post("/leave/requests", Leave(casual, "2026-12-29"));
        var request = (Guid)sent!["requestId"]!;
        Assert.Equal(200, (await c.Boss.Decide(request, "return", "Another day please")).Status);
        await me.Ok(HttpMethod.Put, $"/leave/requests/{sent["id"]}", Leave(casual, "2026-12-30", half: true));
        await c.Boss.Get($"/approvals/{request}");
        await me.Ok(HttpMethod.Post, $"/approvals/{request}/withdraw", new { comment = (string?)null });
        var row = (await me.Get("/leave/requests?from=2026-12-01&to=2026-12-31")).AsArray().Single()!;
        Assert.Equal(("Cancelled", 0.5m), ((string)row["status"]!, (decimal)row["days"]!));
        Assert.Equal(404, (await c.NewBoss.Send(HttpMethod.Get, $"/leave/balances?employmentId={c.Officer}")).Status);
    }

    [Fact]
    public async Task A_long_sick_leave_needs_a_document_that_only_HR_and_its_owner_can_open()
    {
        var c = await Company.Create(api);
        await c.Hr.Ok(HttpMethod.Post, "/leave/years/2026");
        var me = Me(c);
        var sick = await Type(me, "SICK");
        await me.Refused("leave.document", "/leave/requests", Leave(sick, "2026-12-20", "2026-12-23"));
        var file = new ByteArrayContent("%PDF-1.4 note"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        var (added, document) = await me.SendContent(HttpMethod.Post, "/leave/documents", new MultipartFormDataContent { { file, "file", "note.pdf" } });
        Assert.Equal(201, added);
        Assert.Equal(404, (await c.Hr.Post("/leave/requests", Leave(sick, "2026-12-20", "2026-12-23", document: (Guid)document!["id"]!, who: c.OtherManager))).Status);
        var (_, sent) = await me.Post("/leave/requests", Leave(sick, "2026-12-20", "2026-12-23", document: (Guid)document["id"]!));
        await c.Boss.Decide((Guid)sent!["requestId"]!, "approve");
        Assert.Equal(404, (await c.Boss.Send(HttpMethod.Get, $"/leave/requests/{sent["id"]}/document")).Status);
        Assert.Null((await c.Boss.Get($"/leave/requests?from=2026-12-01&to=2026-12-31&employmentId={c.Officer}")).AsArray().Single()!["reason"]);

        // Back two days early: those days return to the account.
        await me.Refused("leave.started", $"/leave/requests/{sent["id"]}/cancel", new { });
        Assert.Equal(403, (await me.Post($"/leave/requests/{sent["id"]}/return", new { backOn = "2026-12-22" })).Status);
        await c.Boss.Ok(HttpMethod.Post, $"/leave/requests/{sent["id"]}/return", new { backOn = "2026-12-22" });
        Assert.Equal(12, await Balance(me, "SICK"));
        Assert.Equal("OnLeave", (string)(await Day(me, "2026-12-21"))["status"]!);
        Assert.Equal("Absent", (string)(await Day(me, "2026-12-22"))["status"]!);
    }

    [Fact]
    public async Task Annual_leave_grows_each_month_moves_on_and_can_be_paid_out()
    {
        var c = await Company.Create(api);
        await c.Hr.Ok(HttpMethod.Post, "/leave/years/2026");
        await c.Hr.Ok(HttpMethod.Post, "/leave/years/2026");
        var me = Me(c);
        Assert.Equal(15, await Balance(me, "ANNUAL"));
        var annual = await Type(me, "ANNUAL");
        await me.Refused("leave.notice", "/leave/requests", Leave(annual, "2026-12-29"));
        await me.Refused("leave.encash_limit", "/leave/encashments", new { leaveTypeId = annual, days = 11 });
        var request = await me.Create("/leave/encashments", new { leaveTypeId = annual, days = 5 }, "requestId");
        await c.Approve(request);
        Assert.Equal(10, await Balance(me, "ANNUAL"));
        await me.Refused("leave.encash_limit", "/leave/encashments", new { leaveTypeId = annual, days = 6 });

        api.Later = TimeSpan.FromDays(60); // 25 February
        await api.RunDueWork();
        await api.RunDueWork();
        Assert.Equal(12.5m, await Balance(me, "ANNUAL", 2027)); // ten carried over, two months earned
        Assert.Equal(10, await Balance(me, "CASUAL", 2027));

        Assert.Equal(403, (await c.Boss.Post("/leave/adjustments", new { employmentId = c.Officer, leaveTypeId = annual, year = 2027, days = 5, note = "x" })).Status);
        await c.Hr.Refused("leave.balance", "/leave/adjustments", new { employmentId = c.Officer, leaveTypeId = annual, year = 2027, days = -20, note = "Wrong" });
        await c.Hr.Ok(HttpMethod.Post, "/leave/adjustments", new { employmentId = c.Officer, leaveTypeId = annual, year = 2027, days = -2.5, note = "Wrong before" });
        Assert.Equal(10, await Balance(me, "ANNUAL", 2027));
    }

    [Fact]
    public async Task A_day_is_judged_by_its_shift_and_a_mistake_is_corrected_with_approval()
    {
        var c = await Company.Create(api);
        var me = Me(c);
        await Clock(c, "2026-12-20 09:25", "2026-12-20 18:05", "2026-12-21 08:58", "2026-12-22 08:55", "2026-12-22 20:00", "2026-12-25 10:00", "2026-12-25 12:00");
        await Clock(c, "2026-12-20 09:25"); // the same line again is no second punch
        var late = await Day(me, "2026-12-20");
        Assert.Equal(("Present", 25, 460), ((string)late["status"]!, (int)late["lateMinutes"]!, (int)late["workedMinutes"]!));
        Assert.Equal("MissingPunch", (string)(await Day(me, "2026-12-21"))["status"]!);
        Assert.Equal("Absent", (string)(await Day(me, "2026-12-23"))["status"]!);
        var friday = await Day(me, "2026-12-25");
        Assert.Equal(("WeeklyOff", 120, 0), ((string)friday["status"]!, (int)friday["overtimeMinutes"]!, (int)friday["countedOvertime"]!));

        var request = await me.Create("/attendance/corrections", new { date = "2026-12-21", @in = "09:00", @out = "18:00", reason = "Forgot" }, "requestId");
        await c.Approve(request);
        Assert.Equal(("Present", true), ((string)(await Day(me, "2026-12-21"))["status"]!, (bool)(await Day(me, "2026-12-21"))["isCorrected"]!));

        await me.Refused("time.overtime", "/attendance/overtime", new { date = "2026-12-22", minutes = 200, reason = "Closing" });
        request = await me.Create("/attendance/overtime", new { date = "2026-12-22", minutes = 90, reason = "Closing" }, "requestId");
        await me.Refused("time.overtime_open", "/attendance/overtime", new { date = "2026-12-22", minutes = 60, reason = "Again" });
        await c.Approve(request);
        Assert.Equal((120, 90), ((int)(await Day(me, "2026-12-22"))["overtimeMinutes"]!, (int)(await Day(me, "2026-12-22"))["countedOvertime"]!));

        var often = await c.Boss.Get("/attendance/exceptions?from=2026-12-01&to=2026-12-27");
        Assert.Contains(often["often"]!.AsArray(), o => (Guid)o!["id"]! == c.Officer);
        Assert.DoesNotContain(often["items"]!.AsArray(), o => (Guid)o!["id"]! == c.OtherManager);
    }

    [Fact]
    public async Task A_night_shift_from_the_roster_belongs_to_the_day_it_began()
    {
        var c = await Company.Create(api);
        var me = Me(c);
        var night = await c.Hr.Create("/time/shifts", new { code = "N" + Guid.NewGuid().ToString("N")[..6], rules = new { name = "Night", start = "22:00", end = "06:00", breakMinutes = 30, graceMinutes = 5, overtimeAfterMinutes = 15 } });
        object Plan(Guid who) => new { items = new object[] { new { employmentId = who, date = "2026-12-22", shiftId = (Guid?)night }, new { employmentId = who, date = "2026-12-23", shiftId = (Guid?)null } } };
        Assert.Equal(403, (await me.Send(HttpMethod.Put, "/attendance/roster", Plan(c.Officer))).Status);
        Assert.Equal(403, (await c.NewBoss.Send(HttpMethod.Put, "/attendance/roster", Plan(c.Officer))).Status);
        await c.Boss.Ok(HttpMethod.Put, "/attendance/roster", Plan(c.Officer));
        await Clock(c, "2026-12-22 21:50", "2026-12-23 06:10");
        var worked = await Day(me, "2026-12-22");
        Assert.Equal(("Present", 470, 0), ((string)worked["status"]!, (int)worked["workedMinutes"]!, (int)worked["lateMinutes"]!));
        Assert.Equal("WeeklyOff", (string)(await Day(me, "2026-12-23"))["status"]!);
        var row = (await c.Boss.Get("/attendance/roster?from=2026-12-20&to=2026-12-26"))["items"]!.AsArray().Single(p => (Guid)p!["id"]! == c.Officer)!;
        Assert.False((bool)row["days"]![2]!["isUsual"]!);
    }

    [Fact]
    public async Task A_closed_month_keeps_its_totals_until_it_is_opened()
    {
        // Another customer, because closing is for the whole company.
        var c = await Company.Create(api, "gamma");
        await Settings(c.Hr);
        var no = await No(c.Hr, c.Officer);
        await c.Hr.Ok(HttpMethod.Post, "/attendance/imports", new { text = $"{no},2026-11-02 09:00\n{no},2026-11-02 18:00" });
        await c.Hr.Refused("time.month_runs", "/attendance/months/2026-12-01/close", new { });
        Assert.Equal(403, (await c.Boss.Post("/attendance/months/2026-11-01/close", new { })).Status);
        await c.Hr.Ok(HttpMethod.Post, "/attendance/months/2026-11-01/close");
        await Me(c).Refused("time.closed", "/attendance/corrections", new { date = "2026-11-03", @in = "09:00", @out = "18:00", reason = "Forgot" });
        var (_, late) = await c.Hr.Post("/attendance/imports", new { text = $"{no},2026-11-03 09:00" });
        Assert.Equal("closed", (string)late!["problems"]![0]!["code"]!);
        var line = (await c.Boss.Get("/attendance/register?month=2026-11-01"))["items"]!.AsArray().Single(p => (Guid)p!["id"]! == c.Officer)!["days"]!.AsArray();
        Assert.Equal((30, "P", "A"), (line.Count, (string)line[1]!["code"]!, (string)line[2]!["code"]!));
        Assert.Equal(403, await c.Boss.Status("/attendance/register.xlsx?month=2026-11-01"));
        Assert.Equal(200, await c.Hr.Status("/attendance/register.xlsx?month=2026-11-01"));
        async Task<decimal> Present() => (decimal)(await c.Hr.Get("/attendance/summary?month=2026-11-01"))["items"]!.AsArray().Single(p => (Guid)p!["id"]! == c.Officer)!["totals"]!["present"]!;
        Assert.Equal(1, await Present());
        await c.Hr.Ok(HttpMethod.Post, "/attendance/months/2026-11-01/open");
        Assert.Null((string?)(await c.Hr.Get("/attendance/months/2026-11-01"))["closedByName"]);
    }

    [Fact]
    public async Task A_clock_on_the_wall_sends_with_its_own_key()
    {
        var c = await Company.Create(api);
        var no = await No(c.Hr, c.Officer);
        var (_, device) = await c.Hr.Post("/time/devices", new { code = "GATE" + Guid.NewGuid().ToString("N")[..6], name = "Gate" });
        using var wall = api.CreateClient();
        async Task<HttpResponseMessage> Send(string company, string key)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/clock/{company}/punches") { Content = JsonContent.Create(new { punches = new[] { new { employeeNo = no, at = "2026-12-24 09:00:05" }, new { employeeNo = "nobody", at = "2026-12-24 09:00:05" } } }) };
            message.Headers.Add("X-Device-Key", key);
            return await wall.SendAsync(message);
        }
        Assert.Equal(403, (int)(await Send("alpha", "wrong")).StatusCode);
        Assert.Equal(403, (int)(await Send("gamma", (string)device!["key"]!)).StatusCode);
        var good = await Send("alpha", (string)device["key"]!);
        var answer = JsonNode.Parse(await good.Content.ReadAsStringAsync())!;
        Assert.Equal((1, "employee"), ((int)answer["added"]!, (string)answer["problems"]![0]!["code"]!));
        await c.Hr.Ok(HttpMethod.Put, $"/time/devices/{device["id"]}", new { isActive = false });
        Assert.Equal(403, (int)(await Send("alpha", (string)device["key"]!)).StatusCode);
    }

    [Fact]
    public async Task Clocking_in_from_the_browser_can_be_bound_to_a_site()
    {
        var c = await Company.Create(api);
        var me = Me(c);
        await me.Ok(HttpMethod.Post, "/attendance/punches", new { });
        Assert.Equal("Working", (string)(await me.Get("/attendance/today"))["day"]!["status"]!);
        await c.Hr.Create("/time/sites", new { name = "Office", latitude = 23.7806, longitude = 90.4070, radiusMetres = 200 });
        await Settings(c.Hr, "AtSites");
        await me.Refused("time.no_position", "/attendance/punches", new { });
        await me.Refused("time.not_at_site", "/attendance/punches", new { latitude = 23.79, longitude = 90.407 });
        await me.Ok(HttpMethod.Post, "/attendance/punches", new { latitude = 23.7810, longitude = 90.4075 });
        await Settings(c.Hr, "Off");
        await me.Refused("time.no_web_punch", "/attendance/punches", new { });
    }

    [Fact]
    public async Task A_photo_is_taken_shown_to_few_and_deleted_after_some_time()
    {
        var c = await Company.Create(api);
        var me = Me(c);
        await Settings(c.Hr, wantsPhoto: true);
        byte[] photo = [0xFF, 0xD8, 0xFF, .. new byte[200]];
        await me.Refused("time.no_photo", "/attendance/punches", new { });
        await me.Refused("time.no_photo", "/attendance/punches", new { photo = new byte[500] });
        await me.Refused("time.no_photo", "/attendance/punches", new { photo = (byte[])[.. photo, .. new byte[300_000]] });
        await me.Ok(HttpMethod.Post, "/attendance/punches", new { photo });
        var list = $"/attendance/photos?employmentId={c.Officer}&date=2026-12-27";
        var one = $"/attendance/photos/{Assert.Single((await me.Get(list)).AsArray())!["id"]}";
        foreach (var who in new[] { me, c.Boss, c.Hr })
            Assert.Equal(200, await who.Status(one));
        Assert.Equal(404, await c.NewBoss.Status(one));
        Assert.Equal(404, await c.NewBoss.Status(list));
        // What others open is written down.
        Assert.Contains("punchPhoto", (await api.As(c.Tenant, "head", null, Roles.HrHead).Get($"/documents/log?employmentId={c.Officer}")).ToJsonString());

        await api.RunDueWork();
        Assert.Equal(200, await me.Status(one));
        api.Later = TimeSpan.FromDays(31);
        await api.RunDueWork();
        Assert.Equal(404, await me.Status(one));
        await c.Hr.Refused("time.photo_days", "/time/settings", new { weeklyOff = new[] { "Friday" }, defaultShiftId = (string)(await c.Hr.Get("/time/setup"))["shifts"]![0]!["id"]!, webPunch = "Anywhere", photoDays = 3 }, HttpMethod.Put);
    }

    [Fact]
    public async Task The_assistant_fills_in_a_leave_form_but_sends_nothing()
    {
        var c = await Company.Create(api);
        await c.Hr.Ok(HttpMethod.Post, "/leave/years/2026");
        var me = Me(c);
        api.Model.UseTool("prepare_leave_request", new() { ["leaveCode"] = "CASUAL", ["firstDay"] = "2026-12-29", ["lastDay"] = "2026-12-30", ["reason"] = "Family visit" });
        var (status, answer) = await me.Post("/assistant/questions", new { question = "Prepare casual leave for Tuesday and Wednesday" });
        Assert.True(status == 200, answer?.ToString());
        var form = answer!["forms"]!.AsArray().Single()!;
        Assert.StartsWith("/leave?type=", (string)form["link"]!);
        Assert.Contains("from=2026-12-29&to=2026-12-30&reason=Family%20visit", (string)form["link"]!);
        Assert.Empty((await me.Get("/leave/requests?from=2026-12-01&to=2026-12-31")).AsArray());
    }
}
