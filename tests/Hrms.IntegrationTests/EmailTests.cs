using System.Text.Json;
using System.Text.RegularExpressions;
using Hrms.Administration;
using Hrms.Platform;
using Microsoft.Extensions.AI;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Writer;

namespace Hrms.IntegrationTests;

/// <summary>Only "beta" has a mail server.</summary>
public class EmailTests(Api api) : IClassFixture<Api>, IAsyncLifetime
{
    public Task InitializeAsync() { api.Later = default; api.Post.Problem = null; api.Post.Sent.Clear(); return Task.CompletedTask; }
    public Task DisposeAsync() => InitializeAsync();

    private Caller Public => new(api.CreateClient());

    [Fact]
    public async Task A_candidate_hears_by_email_and_job_sites_can_fetch_the_jobs()
    {
        var c = await Company.Create(api, "beta");
        var (id, number) = await HiringTests.Open(c);
        Assert.Equal(404, await Public.Status("/careers/beta/jobs.xml"));
        await HiringTests.Settings(c);
        await c.Hr.Ok(HttpMethod.Put, $"/recruitment/requisitions/{id}/posting", new { isPublished = true, until = "2027-01-31", place = "Dhaka <1>" });
        var feed = System.Xml.Linq.XDocument.Parse(await api.CreateClient().GetStringAsync("/api/v1/careers/beta/jobs.xml"));
        var job = feed.Root!.Elements("job").Single(j => j.Element("referencenumber")!.Value == number);
        Assert.Equal(("Dhaka <1>", "2026-12-27", $"https://hr.example.com/careers/beta/{number}"), (job.Element("city")!.Value, job.Element("date")!.Value, job.Element("url")!.Value));

        var mail = $"{Guid.NewGuid():N}@example.com";
        var (_, sent) = await Public.SendContent(HttpMethod.Post, $"/careers/beta/{number}/applications", HiringTests.Form(mail));
        await api.RunDueWork();
        var received = Assert.Single(api.Post.Sent, m => m.To == mail);
        Assert.Contains((string)sent!["code"]!, received.Body);
        Assert.Contains("https://hr.example.com/careers/beta/status", received.Body);

        // Whoever applies again is told so by email, not on the screen, and only once a day.
        for (var i = 0; i < 2; i++)
        {
            api.Later += TimeSpan.FromDays(1.1 * (1 - i));
            await Public.SendContent(HttpMethod.Post, $"/careers/beta/{number}/applications", HiringTests.Form(mail));
        }
        await api.RunDueWork();
        Assert.Contains("already applied", Assert.Single(api.Post.Sent.Skip(1), m => m.To == mail).Body);
        Assert.Single((await c.Hr.Get($"/recruitment/requisitions/{id}"))["applications"]!.AsArray());
    }

    [Fact]
    public async Task The_candidate_chooses_a_time_and_a_good_one_is_remembered_for_the_next_job()
    {
        var c = await Company.Create(api, "beta");
        var job = (await HiringTests.Open(c)).Id;
        var application = await HiringTests.AtInterview(c, job);
        var path = $"/recruitment/applications/{application}";
        var offer = new { interviewerIds = new[] { c.OtherManager }, times = new[] { "2027-01-05T04:00:00Z", "2027-01-05T06:00:00Z", "2027-01-06T04:00:00Z" }, round = "First", minutes = 60, place = "Room 3, floor 2" };
        await HiringTests.Settings(c, false);
        await c.Hr.Refused("interview.page_off", path + "/times", offer);
        await HiringTests.Settings(c);
        await c.Hr.Refused("interview.times", path + "/times", offer with { times = ["2027-01-05T04:00:00Z"] });
        Assert.Equal(403, (await c.Boss.Post(path + "/times", offer)).Status);
        var code = (string)(await c.Hr.Post(path + "/times", offer)).Body!["code"]!;
        // Meanwhile the interviewer is asked to see somebody else at the first of the times.
        var other = await HiringTests.AtInterview(c, job);
        await c.Hr.Ok(HttpMethod.Post, $"/recruitment/applications/{other}/interviews", new { interviewerIds = new[] { c.OtherManager }, at = "2027-01-05T04:30:00Z" });
        var details = await c.Hr.Get(path);
        var email = (string)details["email"]!;
        var free = (await Public.Post("/careers/beta/status", new { email, code })).Body!["choice"]!["times"]!.AsArray().Select(x => (DateTimeOffset)x!).ToList();
        Assert.Equal([DateTimeOffset.Parse("2027-01-05T06:00:00Z"), DateTimeOffset.Parse("2027-01-06T04:00:00Z")], free);
        await Public.Refused("interview.time_gone", "/careers/beta/time", new { email, code, at = "2027-01-05T04:00:00Z" });
        Assert.Equal(404, (await Public.Post("/careers/beta/time", new { email, code = "WRONG", at = free[0] })).Status);
        await Public.Ok(HttpMethod.Post, "/careers/beta/time", new { email, code, at = free[0] });
        await Public.Refused("interview.time_gone", "/careers/beta/time", new { email, code, at = free[1] });
        details = await c.Hr.Get(path);
        Assert.Null(details["choice"]);
        Assert.Equal(free[0], (DateTimeOffset)Assert.Single(details["interviews"]!.AsArray())!["at"]!);
        api.Post.Calendars.Clear();
        await api.RunDueWork();
        var file = Assert.Single(api.Post.Calendars);
        Assert.Contains("DTSTART:20270105T060000Z\r\nDTEND:20270105T070000Z", file);
        Assert.Contains("LOCATION:Room 3\\, floor 2", file);

        var candidate = (Guid)details["candidateId"]!;
        await c.Hr.Ok(HttpMethod.Post, path + "/stage", new { to = "Rejected", cause = "BetterCandidate" });
        var next = await Company.Create(api, "beta");
        var second = (await HiringTests.Open(next)).Id;
        Assert.Equal(404, (await c.Hr.Post($"/recruitment/requisitions/{second}/pool/{candidate}", new { })).Status);
        await c.Hr.Ok(HttpMethod.Put, $"/recruitment/candidates/{candidate}/pool", new { isIn = true, note = "Second best" });
        Assert.Contains((await c.Hr.Get("/recruitment/pool")).AsArray(), p => (Guid)p!["id"]! == candidate && (string)p["poolNote"]! == "Second best");
        Assert.Equal(403, await c.Boss.Status("/recruitment/pool"));
        var again = await c.Hr.Create($"/recruitment/requisitions/{second}/pool/{candidate}", new { });
        var fresh = await c.Hr.Get($"/recruitment/applications/{again}");
        Assert.Equal(("TalentPool", "cv.pdf"), ((string)fresh["channel"]!, (string)fresh["cv"]!));
        Assert.Equal(409, (await c.Hr.Post($"/recruitment/requisitions/{second}/pool/{candidate}", new { })).Status);
        var report = await c.Hr.Get("/recruitment/report");
        Assert.Contains(report["waits"]!.AsArray(), w => (string)w!["stage"]! == "Interview");
        Assert.NotNull(report["offers"]!["accepted"]);
        await HiringTests.Settings(c, false);
    }

    [Fact]
    public async Task The_candidate_is_invited_by_email_when_hr_says_so_and_a_failed_email_is_tried_again()
    {
        var c = await Company.Create(api, "beta");
        var application = await HiringTests.AtInterview(c, (await HiringTests.Open(c)).Id);
        var plan = new { interviewerIds = new[] { c.Manager }, at = "2027-01-05T04:30:00Z", minutes = 45, place = "Room 3", tellCandidate = false };
        await c.Hr.Ok(HttpMethod.Post, $"/recruitment/applications/{application}/interviews", plan);
        async Task<string[]> States() => (await c.Hr.Get($"/recruitment/applications/{application}/emails"))["items"]!.AsArray().Select(m => (string)m!["state"]!).ToArray();
        Assert.Empty(await States());
        await c.Hr.Ok(HttpMethod.Post, $"/recruitment/applications/{application}/interviews", plan with { interviewerIds = new[] { c.OtherManager }, at = "2027-01-06T04:30:00Z", tellCandidate = true });

        api.Post.Problem = new IOException("No connection");
        await api.RunDueWork();
        Assert.Equal(["Waiting"], await States());
        api.Post.Problem = null;
        await api.RunDueWork(); // too early
        Assert.Empty(api.Post.Sent);
        api.Later = TimeSpan.FromMinutes(2);
        await api.RunDueWork();
        Assert.Contains("6 January 2027, 10:30 (45 minutes)", Assert.Single(api.Post.Sent).Body);
        Assert.Equal(["Sent"], await States());
        await api.RunDueWork();
        Assert.Single(api.Post.Sent);

        Assert.Equal(403, (await c.Boss.Post($"/recruitment/applications/{application}/emails", new { subject = "Hello", text = "x" })).Status);
        await c.Hr.Ok(HttpMethod.Post, $"/recruitment/applications/{application}/emails", new { subject = "Hello", text = "Please bring your papers." });
        api.Post.Problem = new RefusedForGood("No such person");
        await api.RunDueWork();
        Assert.Equal(["Failed", "Sent"], await States());

        // A company without a mail server.
        var other = await Company.Create(api);
        var quiet = await HiringTests.AtInterview(other, (await HiringTests.Open(other)).Id);
        await other.Hr.Refused("email.off", $"/recruitment/applications/{quiet}/emails", new { subject = "Hello", text = "x" });
        await other.Hr.Ok(HttpMethod.Post, $"/recruitment/applications/{quiet}/interviews", plan with { interviewerIds = new[] { other.Manager }, tellCandidate = true });
        Assert.False((bool)(await other.Hr.Get($"/recruitment/applications/{quiet}/emails"))["isOn"]!);
    }

    [Fact]
    public async Task News_is_announced_once_an_hour_without_saying_what_it_is()
    {
        var c = await Company.Create(api, "beta");
        await api.As("beta", "admin", null, Roles.Administrator).Create("/accounts", new { userName = "boss" + c.Manager, displayName = "Boss", employmentId = c.Manager, roles = Array.Empty<string>() });
        var (status, asked) = await c.Hr.Post("/employee-changes", c.Transfer(), Guid.NewGuid().ToString());
        Assert.True(status is 201 or 202, $"{status} {asked}");
        int Told() => api.Post.Sent.Count(m => m.Body.Contains("Hello Boss"));
        await api.RunDueWork();
        Assert.Equal(0, Told()); // whoever is at the screen sees it there
        api.Later = TimeSpan.FromMinutes(11);
        await api.RunDueWork();
        Assert.Equal(1, Told());
        Assert.DoesNotContain("Officer", api.Post.Sent.Last().Body);
        api.Later = TimeSpan.FromHours(3);
        await api.RunDueWork();
        Assert.Equal(1, Told()); // nothing new
        var boss = c.Boss;
        Assert.True((bool)(await boss.Get("/notifications/email"))["canChoose"]!);
        await boss.Ok(HttpMethod.Put, "/notifications/email", new { isOn = false });
        Assert.False((bool)(await boss.Get("/notifications/email"))["isOn"]!);
    }

    [Fact]
    public async Task A_scanned_cv_is_read_only_after_a_person_agreed()
    {
        var c = await Company.Create(api);
        var pdf = new PdfDocumentBuilder();
        pdf.AddPage(PageSize.A4);
        var requisition = (await HiringTests.Open(c)).Id;
        var hr = api.As(c.Tenant, "hr" + Guid.NewGuid(), null, Roles.HrAdmin);
        var application = (Guid)(await RecruitmentTests.Apply(c.Hr, requisition, file: pdf.Build())).Body!["id"]!;
        var path = $"/recruitment/applications/{application}/checks/draft";
        await hr.Refused("cv.scanned", path, new { });

        List<ChatMessage> second = [];
        var pictures = 0;
        api.Model.Answer = (messages, _) =>
        {
            if (messages.Any(m => m.Contents.OfType<DataContent>().Any(d => d.MediaType == "application/pdf")))
            {
                pictures++;
                return new TextContent(JsonSerializer.Serialize(new { pages = new[] { "Secret Candidate\nReligion: Islam\nSales officer at a food company from 2019 to 2023" } }));
            }
            second = messages;
            return new TextContent(JsonSerializer.Serialize(new { criteria = new[] { new { result = "Met", quote = "Sales officer at a food company" }, new { result = "Met", quote = "Holds a driving licence" } } }));
        };
        var (status, body) = await hr.Post(path, new { readPicture = true });
        Assert.True(status == 200, $"{status} {body}");
        Assert.Equal(["Met", "Unknown"], body!["checks"]!.AsArray().Select(x => (string)x!["result"]!));
        Assert.Equal(1, pictures);
        Assert.DoesNotMatch(new Regex("Secret|Islam"), string.Join('\n', second.Select(m => m.Text)));
    }
}

public class HealthTests(Api api) : IClassFixture<Api>
{
    [Fact]
    public async Task Health_tells_the_truth_without_naming_a_customer()
    {
        var client = api.CreateClient();
        foreach (var path in new[] { "/health", "/health/live", "/health/ready" })
        {
            var answer = await client.GetAsync(path);
            Assert.Equal(200, (int)answer.StatusCode);
            Assert.Contains("\"ok\"", await answer.Content.ReadAsStringAsync());
        }
        Assert.NotEqual(200, (int)(await client.GetAsync("/health/nothing")).StatusCode);

        await using var broken = api.WithWebHostBuilder(b => b.UseSetting("Tenants:gamma:ConnectionString", "Server=127.0.0.1,1;Database=x;User Id=x;Password=x;Encrypt=False"));
        var bad = await broken.CreateClient().GetAsync("/health/ready");
        var text = await bad.Content.ReadAsStringAsync();
        Assert.Equal(503, (int)bad.StatusCode);
        Assert.Contains("\"answering\":4", text);
        Assert.DoesNotContain("gamma", text);
        Assert.Equal(200, (int)(await broken.CreateClient().GetAsync("/health/live")).StatusCode);
    }
}
