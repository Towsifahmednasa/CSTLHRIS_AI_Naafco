using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using static Hrms.IntegrationTests.RecruitmentTests;

namespace Hrms.IntegrationTests;

public class HiringTests(Api api) : IClassFixture<Api>
{
    private const string Reviewed = """{"for":["Interview 1: clear answers"],"against":[],"open":["Check: Reference"]}""";

    internal static async Task<(Guid Id, string Number)> Open(Company c, int seats = 1)
    {
        var id = await c.Hr.Create("/recruitment/requisitions", Requisition(c, seats));
        var made = await c.Hr.Get($"/recruitment/requisitions/{id}");
        await c.Approve((Guid)made["requestId"]!);
        return (id, (string)made["number"]!);
    }

    internal static async Task<Guid> AtInterview(Company c, Guid requisition)
    {
        var id = (Guid)(await Apply(c.Hr, requisition)).Body!["id"]!;
        await Move(c.Hr, id, "Screening");
        await Check(c.Hr, id);
        Assert.Equal(200, await Move(c.Hr, id, "Interview"));
        return id;
    }

    internal static Task Settings(Company c, bool isOn = true) =>
        c.Hr.Ok(HttpMethod.Put, "/recruitment/settings", new { isCareerPageOn = isOn, intro = "Come and work with us." });

    private Caller Public => new(api.CreateClient());

    internal static MultipartFormDataContent Form(string email, params (string, string)[] more)
    {
        var form = new MultipartFormDataContent { { new StringContent("Public Person"), "fullName" }, { new StringContent(email), "email" }, { new StringContent("true"), "consent" } };
        foreach (var (name, value) in more)
            form.Add(new StringContent(value), name);
        form.Add(new ByteArrayContent("%PDF-1.7 test"u8.ToArray()) { Headers = { ContentType = new MediaTypeHeaderValue("application/pdf") } }, "cv", "cv.pdf");
        return form;
    }

    private static string Mail() => $"{Guid.NewGuid():N}@example.com";

    [Fact]
    public async Task Somebody_applies_on_the_career_page_and_follows_it_with_a_code()
    {
        var c = await Company.Create(api);
        var (id, number) = await Open(c);
        await Settings(c);
        Assert.Equal(404, (await Public.SendContent(HttpMethod.Post, $"/careers/alpha/{number}/applications", Form(Mail()))).Status); // not published
        await c.Hr.Ok(HttpMethod.Put, $"/recruitment/requisitions/{id}/posting", new { isPublished = true, until = "2027-01-31", place = "Dhaka" });

        var job = (await Public.Get("/careers/alpha"))["jobs"]!.AsArray().Single(j => (string)j!["number"]! == number)!;
        Assert.Equal("Dhaka", (string)job["place"]!);
        Assert.DoesNotContain((await Public.Get("/careers/alpha"))["jobs"]!.AsArray(), j => j!["reason"] is not null); // the inner reason stays inside

        var mail = Mail();
        var (status, sent) = await Public.SendContent(HttpMethod.Post, $"/careers/alpha/{number}/applications", Form(mail, ("message", "I sell well.")));
        Assert.Equal(201, status);
        var again = await Public.SendContent(HttpMethod.Post, $"/careers/alpha/{number}/applications", Form(mail.ToUpperInvariant()));
        Assert.Equal(201, again.Status); // nobody learns that this address has applied
        Assert.Equal(422, (await Public.SendContent(HttpMethod.Post, $"/careers/alpha/{number}/applications", Form(Mail(), ("website", "spam")))).Status);

        var proof = new { email = mail, code = (string)sent!["code"]! };
        Assert.Equal(404, (await Public.Post("/careers/alpha/status", new { email = mail, code = (string)again.Body!["code"]! })).Status);
        Assert.Equal(404, (await Public.Post("/careers/alpha/status", new { email = Mail(), proof.code })).Status);
        Assert.Equal(404, (await Public.Post("/careers/beta/status", proof)).Status);
        Assert.Equal("Received", (string)(await Public.Post("/careers/alpha/status", proof)).Body!["step"]!);

        var application = Assert.Single((await c.Hr.Get($"/recruitment/requisitions/{id}"))["applications"]!.AsArray())!;
        Assert.Equal("CareerPage", (string)application["channel"]!);
        Assert.Equal(200, (await Public.Post("/careers/alpha/message", new { proof.email, proof.code, text = "My number has changed." })).Status);
        Assert.Contains("My number has changed.", (string)(await c.Hr.Get($"/recruitment/applications/{application["id"]}"))["message"]!);
        Assert.Equal(200, (await Public.Post("/careers/alpha/withdraw", proof)).Status);
        var seen = await c.Hr.Get($"/recruitment/applications/{application["id"]}");
        Assert.Equal(("Withdrawn", "CandidateWithdrew"), ((string)seen["stage"]!, (string)seen["moves"]![1]!["cause"]!));
    }

    [Fact]
    public async Task The_career_page_shows_nothing_until_HR_opens_it()
    {
        Assert.Equal(404, (await Public.Send(HttpMethod.Get, "/careers/gamma")).Status);
        Assert.Equal(404, (await Public.Send(HttpMethod.Get, "/careers/nobody")).Status);
        Assert.Equal(401, (await Public.Send(HttpMethod.Get, "/recruitment/jobs")).Status);
        var c = await Company.Create(api, "beta");
        Assert.Equal(403, (await c.Boss.Send(HttpMethod.Put, "/recruitment/settings", new { isCareerPageOn = true })).Status);
        var (id, number) = await Open(c);
        await c.Hr.Ok(HttpMethod.Put, $"/recruitment/requisitions/{id}/posting", new { isPublished = true, until = "2027-01-31" });
        await Settings(c, false);
        Assert.Equal(404, (await Public.Send(HttpMethod.Get, "/careers/beta")).Status);
        await Settings(c);
        Assert.Contains((await Public.Get("/careers/beta"))["jobs"]!.AsArray(), j => (string)j!["number"]! == number);
        await c.Hr.Ok(HttpMethod.Post, $"/recruitment/requisitions/{id}/close", new { });
        Assert.DoesNotContain((await Public.Get("/careers/beta"))["jobs"]!.AsArray(), j => (string)j!["number"]! == number);
    }

    [Fact]
    public async Task A_colleague_suggests_somebody_and_sees_only_how_far_it_is()
    {
        var c = await Company.Create(api);
        var (id, _) = await Open(c);
        var officer = api.As(c.Tenant, "officer", c.Officer);
        Assert.Equal(404, (await officer.SendContent(HttpMethod.Post, $"/recruitment/jobs/{id}/referrals", Form(Mail()))).Status);
        await c.Hr.Ok(HttpMethod.Put, $"/recruitment/requisitions/{id}/posting", new { isPublished = true, until = "2027-01-31" });
        Assert.Contains((await officer.Get("/recruitment/jobs")).AsArray(), j => (Guid)j!["id"]! == id);
        var (status, made) = await officer.SendContent(HttpMethod.Post, $"/recruitment/jobs/{id}/referrals", Form(Mail()));
        Assert.Equal(201, status);
        var row = Assert.Single((await officer.Get("/recruitment/referrals")).AsArray())!;
        Assert.Equal(["fullName", "id", "position", "step"], row.AsObject().Select(f => f.Key).Order());
        Assert.Equal(404, (await officer.Send(HttpMethod.Get, $"/recruitment/applications/{made!["id"]}")).Status);
        Assert.Equal("Officer", (string)(await c.Hr.Get($"/recruitment/applications/{made["id"]}"))["referredBy"]!);
    }

    [Fact]
    public async Task A_panel_rates_each_criterion_and_nobody_is_led_by_the_others()
    {
        var c = await Company.Create(api);
        var id = await AtInterview(c, (await Open(c)).Id);
        var path = $"/recruitment/applications/{id}/interviews";
        var panel = new { interviewerIds = new[] { c.Manager, c.OtherManager }, at = "2027-01-05T10:00:00+06:00", minutes = 45, round = "First", place = "Room 2" };
        var (_, planned) = await c.Hr.Post(path, panel);
        Assert.Empty(planned!["busy"]!.AsArray());
        var second = await c.Hr.Post(path, new { interviewerIds = new[] { c.Manager }, at = "2027-01-05T10:30:00+06:00", minutes = 45, round = "Second" });
        Assert.Equal("Manager", (string)Assert.Single(second.Body!["busy"]!.AsArray())!);
        await c.Hr.Ok(HttpMethod.Post, $"/recruitment/interviews/{second.Body!["ids"]![0]}/cancel", new { });
        Assert.Equal(409, (await c.Hr.Post(path, panel)).Status);

        var (mine, other) = ((Guid)planned["ids"]![0]!, (Guid)planned["ids"]![1]!);
        await c.Boss.Refused("interview.ratings", $"/recruitment/interviews/{mine}/score", new { recommendation = "Yes", comment = "Good", ratings = new[] { 6, 1 } }, HttpMethod.Put);
        await c.NewBoss.Ok(HttpMethod.Put, $"/recruitment/interviews/{other}/score", new { recommendation = "No", comment = "Weak", ratings = new int?[] { 2, null } });
        var before = await c.Boss.Get($"/recruitment/applications/{id}");
        Assert.True((bool)before["hidesResults"]!);
        Assert.All(before["interviews"]!.AsArray(), i => Assert.True(i!["comment"] is null && i["ratings"]!.AsArray().Count == 0));
        await c.Boss.Ok(HttpMethod.Put, $"/recruitment/interviews/{mine}/score", new { recommendation = "Yes", comment = "Good", ratings = new[] { 4, 5 } });
        var after = await c.Boss.Get($"/recruitment/applications/{id}");
        Assert.Contains(after["interviews"]!.AsArray(), i => (string?)i!["comment"] == "Weak" && (int?)i["ratings"]![0] == 2 && i["ratings"]![1] is null);
        await c.Hr.Refused("interview.over", $"/recruitment/interviews/{mine}", new { at = "2027-01-06T10:00:00+06:00", minutes = 45 }, HttpMethod.Put);
    }

    [Fact]
    public async Task Tests_and_checks_are_recorded_and_an_open_check_stops_the_hire()
    {
        var c = await Company.Create(api);
        var id = await AtInterview(c, (await Open(c)).Id);
        var path = $"/recruitment/applications/{id}";
        var test = await c.Hr.Create($"{path}/tests", new { title = "Excel", maxScore = 50, passScore = 30 });
        await c.Boss.Refused("assessment.score", $"/recruitment/tests/{test}/result", new { score = 51 }, HttpMethod.Put);
        await c.Boss.Ok(HttpMethod.Put, $"/recruitment/tests/{test}/result", new { score = 29.5 });
        await c.Hr.Refused("check.consent", $"{path}/inquiries", new { kind = "Reference", contact = "Former manager", consent = false });
        var check = await c.Hr.Create($"{path}/inquiries", new { kind = "Reference", contact = "Former manager 01700", consent = true });

        var seen = await c.Boss.Get(path);
        Assert.False((bool)seen["tests"]![0]!["isPassed"]!);
        Assert.Null(seen["inquiries"]![0]!["contact"]); // only HR sees who is asked

        var (_, planned) = await c.Hr.Post($"{path}/interviews", new { interviewerIds = new[] { c.OtherManager }, at = "2027-01-05T10:00:00+06:00" });
        await c.NewBoss.Ok(HttpMethod.Put, $"/recruitment/interviews/{planned!["ids"]![0]}/score", new { recommendation = "Yes", comment = "Good" });
        await c.Hr.Refused("offer.not_approved", $"{path}/letter", null, HttpMethod.Get);
        await c.Hr.Refused("offer.answer_by", $"{path}/offer", new { salary = 42000, currency = "BDT", startDate = "2027-03-01", answerBy = "2027-03-02" });
        await c.Approve((Guid)(await c.Hr.Post($"{path}/offer", new { salary = 42000, currency = "BDT", startDate = "2027-03-01", managerId = c.Manager, answerBy = "2027-02-01" })).Body!["requestId"]!);
        var letter = await c.Hr.Get($"{path}/letter");
        Assert.Equal(("Secret Candidate", "2027-02-01"), ((string)letter["candidate"]!, (string)letter["answerBy"]!));
        Assert.Contains("{salary}", (string)letter["text"]!);
        Assert.Equal(403, (await c.Boss.Send(HttpMethod.Get, $"{path}/letter")).Status);

        await c.Hr.Ok(HttpMethod.Post, $"{path}/offer/answer", new { accepted = true });
        var hire = new { employeeNo = "N" + Guid.NewGuid().ToString("N")[..8], reasonCode = "NEW" };
        await c.Hr.Refused("check.open", $"{path}/hire", hire);
        await c.Hr.Ok(HttpMethod.Put, $"/recruitment/inquiries/{check}/result", new { state = "Clear", notes = "Confirmed" });
        var employee = (Guid)(await c.Hr.Post($"{path}/hire", hire)).Body!["employmentId"]!;

        // The list for the new colleague is there, and each owner sees their own part.
        var tasks = (await c.Hr.Get($"/employees/{employee}/tasks")).AsArray();
        Assert.Equal(7, tasks.Count);
        var bossTask = tasks.First(t => (string)t!["owner"]! == "Manager")!;
        var hrTask = tasks.First(t => (string)t!["owner"]! == "Hr")!;
        Assert.Equal(403, (await c.Boss.Send(HttpMethod.Put, $"/tasks/{hrTask["id"]}", new { isDone = true })).Status);
        await c.Boss.Ok(HttpMethod.Put, $"/tasks/{bossTask["id"]}", new { isDone = true });
        Assert.Equal(404, (await c.NewBoss.Send(HttpMethod.Put, $"/tasks/{bossTask["id"]}", new { isDone = true })).Status);
        var newcomer = api.As(c.Tenant, "new", employee);
        Assert.Equal(7, (await newcomer.Get($"/employees/{employee}/tasks")).AsArray().Count);
    }

    [Fact]
    public async Task What_is_due_is_told_once_and_old_candidates_are_forgotten()
    {
        var c = await Company.Create(api, "gamma");
        var name = "b" + c.OtherManager.ToString("N")[..8];
        await api.As(c.Tenant, "admin", null, Roles.Administrator).Create("/accounts", new { userName = name, displayName = name, employmentId = c.OtherManager, roles = Array.Empty<string>() });
        var boss = api.As(c.Tenant, name, c.OtherManager);
        var (id, _) = await Open(c);
        var application = await AtInterview(c, id);
        await c.Hr.Ok(HttpMethod.Post, $"/recruitment/applications/{application}/interviews", new { interviewerIds = new[] { c.OtherManager }, at = "2026-12-28T10:00:00+06:00" });
        async Task<string[]> News() => (await boss.Get("/notifications"))["items"]!.AsArray().Select(n => (string)n!["kind"]!).ToArray();
        Assert.Equal(["InterviewPlanned"], await News());
        try
        {
            api.Later = TimeSpan.FromDays(3);
            await api.RunDueWork();
            await api.RunDueWork();
            Assert.Equal(["ResultDue", "InterviewPlanned"], await News());
            api.Later = TimeSpan.FromDays(400);
            await api.RunDueWork();
            Assert.Equal("Secret Candidate", (string)(await c.Hr.Get($"/recruitment/applications/{application}"))["fullName"]!); // still in the process
            Assert.Equal(200, (await c.Hr.Post($"/recruitment/applications/{application}/stage", new { to = "Rejected", cause = "BetterCandidate" })).Status);
            await api.RunDueWork();
        }
        finally
        {
            api.Later = default;
        }
        Assert.Contains("InterviewCancelled", await News());
        var seen = await c.Hr.Get($"/recruitment/applications/{application}");
        Assert.True((bool)seen["isErased"]!);
        await using var services = api.ServicesOf(c.Tenant);
        Assert.False(await services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>().AuditLogs.AnyAsync(l => l.Changes.Contains("Secret Candidate")));
    }

    [Fact]
    public async Task The_report_counts_what_the_caller_may_see()
    {
        var c = await Company.Create(api);
        var (id, _) = await Open(c);
        await AtInterview(c, id);
        var second = (Guid)(await Apply(c.Hr, id)).Body!["id"]!;
        Assert.Equal(422, (await c.Hr.Post($"/recruitment/applications/{second}/stage", new { to = "Rejected", cause = "Other" })).Status);
        await c.Hr.Ok(HttpMethod.Post, $"/recruitment/applications/{second}/stage", new { to = "Rejected", cause = "MissingRequirement" });
        var report = await c.Boss.Get("/recruitment/report");
        Assert.Equal([2, 1, 1, 0, 0], report["funnel"]!.AsArray().Select(s => (int)s!["count"]!));
        Assert.Equal(("MissingRequirement", 1), ((string)report["causes"]![0]!["cause"]!, (int)report["causes"]![0]!["count"]!));
        Assert.Equal((1, 1), ((int)report["openRequisitions"]!, (int)report["openSeats"]!));
        Assert.Equal(0, (int)(await c.NewBoss.Get("/recruitment/report"))["openRequisitions"]!);
    }

    [Fact]
    public async Task Drafts_help_to_write_and_never_carry_the_person()
    {
        var c = await Company.Create(api);
        api.Model.Answer = (_, _) => new TextContent(JsonSerializer.Serialize(new { description = "Sell.", criteria = new[] { new { text = new string('x', 400), required = true } } }));
        var draft = (await c.Boss.Post("/recruitment/requisitions/draft", new { positionId = c.TargetSeat, note = "Field work" })).Body!;
        Assert.Equal(300, ((string)draft["criteria"]![0]!["text"]!).Length);
        Assert.Equal(403, (await api.As(c.Tenant, "officer", c.Officer).Post("/recruitment/requisitions/draft", new { positionId = c.TargetSeat })).Status);

        var id = await AtInterview(c, (await Open(c)).Id);
        var path = $"/recruitment/applications/{id}";
        await c.Hr.Refused("offer.no_interview", $"{path}/summary/draft", new { });
        var (_, planned) = await c.Hr.Post($"{path}/interviews", new { interviewerIds = new[] { c.OtherManager }, at = "2027-01-05T10:00:00+06:00" });
        api.Model.Answer = (_, _) => new TextContent("""{"items":[{"text":"What did you sell?","goodAnswer":"Numbers."}]}""");
        Assert.Equal("What did you sell?", (string)(await c.NewBoss.Post($"{path}/questions/draft", new { })).Body!["questions"]![0]!["question"]!);
        await c.NewBoss.Ok(HttpMethod.Put, $"/recruitment/interviews/{planned!["ids"]![0]}/score", new { recommendation = "Yes", comment = "Secret Candidate gave clear answers" });
        await c.Hr.Create($"{path}/inquiries", new { kind = "Reference", contact = "Former manager 01700", consent = true });
        api.Model.Answer = (_, _) => new TextContent(Reviewed);
        Assert.Equal("Check: Reference", (string)(await c.Hr.Post($"{path}/summary/draft", new { })).Body!["open"]![0]!);
        Assert.Contains("gave clear answers", api.Model.SeenText);
        Assert.DoesNotContain("Secret", api.Model.SeenText);
        Assert.DoesNotContain("01700", api.Model.SeenText);
    }
}
