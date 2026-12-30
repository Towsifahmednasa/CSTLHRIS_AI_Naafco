using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.IntegrationTests;

public class RecruitmentTests(Api api) : IClassFixture<Api>
{
    private static readonly byte[] Pdf = "%PDF-1.7 test"u8.ToArray();
    private Caller Head => api.As("alpha", "head", null, Roles.HrHead);
    private Caller Management => api.As("alpha", "boss", null, Roles.Management);

    internal static object Requisition(Company c, int seats = 1) => new
    {
        positionId = c.TargetSeat, hiringManagerId = c.Manager, seats, reason = "Growth", description = "Sell things.", neededBy = "2027-03-01",
        criteria = new[] { new { text = "Two years in sales", required = true }, new { text = "Driving licence", required = false } },
    };

    private async Task Approve(Guid request, params Caller[] approvers)
    {
        foreach (var approver in approvers)
            Assert.Equal(200, (await approver.Decide(request, "approve")).Status);
    }

    private async Task<Guid> OpenRequisition(Company c, int seats = 1)
    {
        var id = await c.Hr.Create("/recruitment/requisitions", Requisition(c, seats));
        await Approve((Guid)(await c.Hr.Get($"/recruitment/requisitions/{id}"))["requestId"]!, c.Boss, Head, Management);
        return id;
    }

    internal static Task<(int Status, JsonNode? Body)> Apply(Caller hr, Guid requisition, string? email = null, bool consent = true, byte[]? file = null, string name = "cv.pdf")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent("Secret Candidate"), "fullName" }, { new StringContent(email ?? $"{Guid.NewGuid():N}@example.com"), "email" },
            { new StringContent(consent ? "true" : "false"), "consent" },
        };
        form.Add(new ByteArrayContent(file ?? Pdf) { Headers = { ContentType = new MediaTypeHeaderValue("application/pdf") } }, "cv", name);
        return hr.SendContent(HttpMethod.Post, $"/recruitment/requisitions/{requisition}/applications", form);
    }

    internal static async Task<int> Move(Caller by, Guid application, string to, string? reason = null) =>
        (await by.Post($"/recruitment/applications/{application}/stage", new { to, reason })).Status;

    internal static Task<(int Status, JsonNode? Body)> Check(Caller by, Guid application) =>
        by.Send(HttpMethod.Put, $"/recruitment/applications/{application}/checks",
            new { checks = new[] { new { result = "Met", evidence = "Page 1" }, new { result = "Unknown", evidence = "" } } });

    private async Task<Guid> Interviewed(Company c, Guid requisition)
    {
        var id = (Guid)(await Apply(c.Hr, requisition)).Body!["id"]!;
        Assert.Equal(200, await Move(c.Hr, id, "Screening"));
        Assert.Equal(200, (await Check(c.Hr, id)).Status);
        Assert.Equal(200, await Move(c.Hr, id, "Interview"));
        var (_, planned) = await c.Hr.Post($"/recruitment/applications/{id}/interviews", new { interviewerIds = new[] { c.OtherManager }, at = "2027-01-05T10:00:00+06:00" });
        var interview = (Guid)planned!["ids"]![0]!;
        Assert.Equal(200, (await c.NewBoss.Send(HttpMethod.Put, $"/recruitment/interviews/{interview}/score", new { recommendation = "Yes", comment = "Clear answers" })).Status);
        return id;
    }

    internal static Task<(int Status, JsonNode? Body)> Offer(Company c, Guid application, decimal salary = 42000) =>
        c.Hr.Post($"/recruitment/applications/{application}/offer", new { salary, currency = "BDT", startDate = "2027-03-01", managerId = c.Manager });

    [Fact]
    public async Task From_an_empty_seat_to_a_new_employee()
    {
        var c = await Company.Create(api);
        var requisition = await OpenRequisition(c);
        var application = await Interviewed(c, requisition);

        var (status, offer) = await Offer(c, application);
        Assert.Equal(202, status);
        Assert.Equal(422, (await c.Hr.Post($"/recruitment/applications/{application}/offer/answer", new { accepted = true })).Status);
        await Approve((Guid)offer!["requestId"]!, c.Boss, Head, Management);
        Assert.Equal(422, (await c.Hr.Post($"/recruitment/applications/{application}/hire", new { employeeNo = "N1", reasonCode = "NEW" })).Status);
        Assert.Equal(200, (await c.Hr.Post($"/recruitment/applications/{application}/offer/answer", new { accepted = true })).Status);
        var number = "N" + Guid.NewGuid().ToString("N")[..8];
        var hired = await c.Hr.Post($"/recruitment/applications/{application}/hire", new { employeeNo = number, reasonCode = "NEW" });
        Assert.Equal(200, hired.Status);

        var employee = await c.Hr.Get($"/employees/{hired.Body!["employmentId"]}?asOf=2027-03-01");
        Assert.Equal((number, "Secret Candidate"), ((string)employee["employeeNo"]!, (string)employee["fullName"]!));
        Assert.Equal("Closed", (string)(await c.Hr.Get($"/recruitment/requisitions/{requisition}"))["state"]!);
        Assert.Equal(422, (await c.Hr.Post($"/recruitment/applications/{application}/hire", new { employeeNo = "N2", reasonCode = "NEW" })).Status);
    }

    [Fact]
    public async Task A_requisition_needs_a_free_seat_that_nobody_else_asked_for()
    {
        var c = await Company.Create(api);
        Assert.Equal("requisition.no_seats", (string)(await c.Hr.Post("/recruitment/requisitions", Requisition(c, 2))).Body!["code"]!);
        var results = await Task.WhenAll(c.Hr.Post("/recruitment/requisitions", Requisition(c)), c.SecondHr.Post("/recruitment/requisitions", Requisition(c)));
        Assert.Single(results, r => r.Status == 201);
    }

    [Fact]
    public async Task Nobody_is_added_before_approval_without_consent_or_with_a_false_file()
    {
        var c = await Company.Create(api);
        var waiting = await c.Hr.Create("/recruitment/requisitions", Requisition(c));
        Assert.Equal("requisition.not_open", (string)(await Apply(c.Hr, waiting)).Body!["code"]!);
        c = await Company.Create(api);
        var open = await OpenRequisition(c);
        Assert.Equal("candidate.consent", (string)(await Apply(c.Hr, open, consent: false)).Body!["code"]!);
        Assert.Equal("candidate.file", (string)(await Apply(c.Hr, open, file: "MZ program"u8.ToArray())).Body!["code"]!);
        Assert.Equal("candidate.file", (string)(await Apply(c.Hr, open, name: "cv.exe")).Body!["code"]!);
        Assert.Equal(201, (await Apply(c.Hr, open, "same@example.com")).Status);
        Assert.Equal(409, (await Apply(c.Hr, open, "SAME@example.com")).Status);
    }

    [Fact]
    public async Task Steps_cannot_be_jumped_and_a_rejection_needs_a_reason()
    {
        var c = await Company.Create(api);
        var id = (Guid)(await Apply(c.Hr, await OpenRequisition(c))).Body!["id"]!;
        Assert.Equal(422, await Move(c.Hr, id, "Interview"));
        Assert.Equal(422, await Move(c.Hr, id, "Hired"));
        Assert.Equal(200, await Move(c.Hr, id, "Screening"));
        Assert.Equal(422, await Move(c.Hr, id, "Interview")); // nobody compared the CV with the criteria
        Assert.Equal(422, (await Offer(c, id)).Status);
        Assert.Equal(422, await Move(c.Hr, id, "Rejected"));
        Assert.Equal(200, await Move(c.Hr, id, "Rejected", "No sales experience"));
    }

    [Fact]
    public async Task A_hiring_manager_sees_only_their_own_and_never_the_contact_details()
    {
        var c = await Company.Create(api);
        var requisition = await OpenRequisition(c);
        var id = await Interviewed(c, requisition);
        var seen = await c.Boss.Get($"/recruitment/applications/{id}");
        Assert.Null(seen["email"]);
        Assert.Equal(403, await Move(c.Boss, id, "Rejected", "x"));
        Assert.Equal(404, (await c.NewBoss.Send(HttpMethod.Get, $"/recruitment/applications/{id}")).Status);
        Assert.Equal(404, (await c.NewBoss.Send(HttpMethod.Get, $"/recruitment/requisitions/{requisition}")).Status);
        var officer = api.As(c.Tenant, "officer", c.Officer);
        Assert.Equal(404, (await officer.Send(HttpMethod.Get, $"/recruitment/applications/{id}/cv")).Status);
        Assert.Equal(403, (await officer.Post("/recruitment/requisitions", Requisition(c))).Status);
        Assert.Equal(404, (await api.As("beta", "hr1", null, Roles.HrAdmin).Send(HttpMethod.Get, $"/recruitment/applications/{id}")).Status);
        Assert.Equal("Yes", (string)(await c.NewBoss.Get("/recruitment/interviews/mine"))[0]!["recommendation"]!);
    }

    [Fact]
    public async Task One_seat_gets_one_offer_and_a_candidate_who_leaves_frees_it()
    {
        var c = await Company.Create(api);
        var requisition = await OpenRequisition(c);
        var (first, second) = (await Interviewed(c, requisition), await Interviewed(c, requisition));
        var offers = await Task.WhenAll(Offer(c, first), Offer(c, second));
        var made = Array.FindIndex(offers, o => o.Status == 202);
        Assert.Single(offers, o => o.Status == 202);
        var (winner, other) = made == 0 ? (first, second) : (second, first);
        Assert.Equal(409, (await Offer(c, winner)).Status);
        Assert.Equal(200, await Move(c.Hr, winner, "Withdrawn", "Took another job"));
        Assert.Equal(202, (await Offer(c, other)).Status);
        // Nobody is asked any longer about the offer to somebody who left.
        Assert.Equal("Withdrawn", (string)(await c.Hr.Get($"/approvals/{(Guid)offers[made].Body!["requestId"]!}"))["status"]!);
    }

    [Fact]
    public async Task Erasing_removes_the_person_and_the_audit_log_never_had_them()
    {
        var c = await Company.Create(api);
        var id = (Guid)(await Apply(c.Hr, await OpenRequisition(c))).Body!["id"]!;
        var candidate = (Guid)(await c.Hr.Get($"/recruitment/applications/{id}"))["candidateId"]!;
        Assert.Equal(422, (await c.Hr.Post($"/recruitment/candidates/{candidate}/erase", new { })).Status);
        await Move(c.Hr, id, "Rejected", "Not enough experience");
        Assert.Equal(200, (await c.Hr.Post($"/recruitment/candidates/{candidate}/erase", new { })).Status);
        var seen = await c.Hr.Get($"/recruitment/applications/{id}");
        Assert.Equal(("–", null, null), ((string)seen["fullName"]!, (string?)seen["email"], (string?)seen["cv"]));
        Assert.Equal(404, (await c.Hr.Send(HttpMethod.Get, $"/recruitment/applications/{id}/cv")).Status);
        await using var services = api.ServicesOf(c.Tenant);
        var logs = services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>().AuditLogs;
        Assert.False(await logs.AnyAsync(l => l.Entity == "Candidate" && l.Changes.Contains("Secret Candidate")));
    }
}
