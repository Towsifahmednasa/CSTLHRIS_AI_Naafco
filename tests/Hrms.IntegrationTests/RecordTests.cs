using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Hrms.Platform;

namespace Hrms.IntegrationTests;

/// <summary>It is 27 December 2026, noon in Dhaka.</summary>
public class RecordTests(Api api) : IClassFixture<Api>, IAsyncLifetime
{
    public Task InitializeAsync() { api.Later = default; return Task.CompletedTask; }
    public Task DisposeAsync() => InitializeAsync();

    private const string Own = "my own long password";
    private static string UserOf(Guid employment) => "user" + employment;
    private static Caller Me(Company c, Guid employment) => c.Api.As(c.Tenant, UserOf(employment), employment);
    private static Caller Head(Company c) => c.Api.As(c.Tenant, "head", null, Roles.HrHead);
    private static async Task<string> News(Caller who) => (await who.Get("/notifications")).ToJsonString();

    /// <summary>With a password of their own, to sign with.</summary>
    private static async Task Account(Company c, Guid employment)
    {
        var (_, made) = await c.Api.As(c.Tenant, "admin", null, Roles.Administrator).Post("/accounts", new { userName = UserOf(employment), displayName = "Somebody", employmentId = employment, roles = Array.Empty<string>() });
        var (status, _) = await new Caller(c.Api.CreateClient()).Post("/sign-in", new { company = c.Tenant, userName = UserOf(employment), password = (string)made!["temporaryPassword"]!, newPassword = Own });
        Assert.Equal(200, status);
    }

    private static async Task<Guid> Template(Caller hr, string name) => (Guid)(await hr.Get("/letters/templates"))["items"]!.AsArray().First(t => (string)t!["data"]!["name"]! == name)!["id"]!;

    private static Task<(int Status, JsonNode? Body)> Upload(Caller who, string path, string text, string name = "form.txt", params (string Key, string Value)[] more)
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(text)) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } }, "file", name } };
        foreach (var (key, value) in more)
            form.Add(new StringContent(value), key);
        return who.SendContent(HttpMethod.Post, path, form);
    }

    private static object Everybody(string title, string? review = null) => new { title, titleBn = "ফরম", folder = "Forms", audience = new { everyone = true }, reviewOn = review };

    [Fact]
    public async Task A_document_has_versions_and_readers()
    {
        var c = await Company.Create(api);
        await Account(c, c.Officer);
        var (me, title) = (Me(c, c.Officer), "Travel form " + Guid.NewGuid());
        Assert.Equal(403, (await me.Post("/documents", Everybody(title))).Status);
        var id = await c.Hr.Create("/documents", Everybody(title));
        Assert.DoesNotContain(title, (await me.Get("/documents")).ToJsonString()); // nothing in it yet
        Assert.Equal(201, (await Upload(c.Hr, $"/documents/{id}/versions", "first words", more: ("tell", "true"))).Status);
        Assert.Contains("DocumentNew", await News(me));
        Assert.Contains(title, (await me.Get("/documents")).ToJsonString());
        Assert.Contains("ফরম", (await Me(c, c.Officer).In("bn").Get("/documents"))["items"]!.AsArray().Select(d => (string)d!["title"]!));
        Assert.Equal(2, (int)(await Upload(c.Hr, $"/documents/{id}/versions", "second words", more: ("note", "New limits"))).Body!["number"]!);
        Assert.Equal("upload.file", (string)(await Upload(c.Hr, $"/documents/{id}/versions", "MZ", "virus.exe")).Body!["code"]!);
        Assert.Equal(200, await me.Status($"/documents/{id}/file"));
        Assert.Equal(404, await me.Status($"/documents/{id}/file?version=1")); // old ones are for HR
        Assert.Equal(200, await c.Hr.Status($"/documents/{id}/file?version=1"));
        Assert.Contains(UserOf(c.Officer), (await c.Hr.Get($"/documents/log?search={Uri.EscapeDataString(title)}")).ToJsonString());
        Assert.Equal(403, await me.Status("/documents/log"));

        // Only for the managers: the officer does not see it, whatever address they type.
        var secret = await c.Hr.Create("/documents", new { title = "Managers " + title, audience = new { employmentIds = new[] { c.Manager } } });
        await Upload(c.Hr, $"/documents/{secret}/versions", "for managers");
        Assert.DoesNotContain("Managers", (await me.Get("/documents")).ToJsonString());
        Assert.Equal(404, await me.Status($"/documents/{secret}/file"));
        Assert.Equal(200, await c.Boss.Status($"/documents/{secret}/file"));
        Assert.Equal(404, await api.As("beta", "hr1", null, Roles.HrAdmin).Status($"/documents/{secret}"));
    }

    [Fact]
    public async Task People_ask_about_their_data_and_get_an_answer_in_time()
    {
        var c = await Company.Create(api);
        await Account(c, c.Officer);
        var me = Me(c, c.Officer);
        var id = await me.Create("/documents/data-requests", new { wish = "Copy", text = "Everything that you keep" });
        Assert.Equal(403, await me.Status("/documents/data-requests?all=true"));
        Assert.Equal(403, await me.Status("/documents/data-requests/register.xlsx"));
        Assert.Equal(403, (await me.Post("/documents/data-requests", new { wish = "Copy", text = "x", employmentId = c.Manager })).Status);
        Assert.Equal("2027-01-26", (string)(await me.Get("/documents/data-requests")).AsArray().Single()!["due"]!);
        Assert.Contains(id.ToString(), (await c.Hr.Get("/documents/data-requests?all=true")).ToJsonString());
        Assert.Contains("DataRequest", (await c.Hr.Get("/matters?days=31")).ToJsonString());
        Assert.Equal(403, (await me.Post($"/documents/data-requests/{id}/close", new { state = "Done", answer = "x" })).Status);
        Assert.Equal(403, (await c.Api.As(c.Tenant, "own", c.Officer, Roles.HrAdmin).Post($"/documents/data-requests/{id}/close", new { state = "Done", answer = "x" })).Status);
        await c.Hr.Refused("data.due", $"/documents/data-requests/{id}/due", new { due = "2026-12-01" }, HttpMethod.Put);
        await c.Hr.Ok(HttpMethod.Put, $"/documents/data-requests/{id}/due", new { due = "2027-01-10" });
        await c.Hr.Ok(HttpMethod.Post, $"/documents/data-requests/{id}/close", new { state = "Done", answer = "The file is under My documents." });
        Assert.Contains("DataRequestAnswered", await News(me));
        var mine = (await me.Get("/documents/data-requests")).AsArray().Single()!;
        Assert.Equal(("Done", "The file is under My documents."), ((string)mine["state"]!, (string)mine["answer"]!));
        Assert.Equal(404, (await c.Hr.Post($"/documents/data-requests/{id}/close", new { state = "Refused", answer = "x" })).Status);
        // Somebody who never worked here asks too.
        await c.Hr.Refused("data.day", "/documents/data-requests", new { wish = "Delete", text = "My application", name = "A candidate", on = "2027-01-01" });
        await c.Hr.Create("/documents/data-requests", new { wish = "Delete", text = "My application", name = "A candidate", on = "2026-12-20" });
        Assert.Equal(200, await c.Hr.Status("/documents/data-requests/register.xlsx"));
    }

    [Fact]
    public async Task A_letter_goes_to_a_whole_group()
    {
        var c = await Company.Create(api);
        var template = await Template(c.Hr, "Certificate of employment");
        var (status, sent) = await c.Hr.Post("/letters/send", new { templateId = template, isBangla = false, employmentIds = Array.Empty<Guid>(), audience = new { employmentIds = new[] { c.Officer, c.Manager } } });
        Assert.Equal((201, 2, 2), (status, (int)sent!["sent"]!, sent["ids"]!.AsArray().Count));
        Assert.Equal(200, await c.Hr.Status($"/letters/{sent["ids"]![0]}"));
    }

    [Fact]
    public async Task A_letter_is_asked_for_written_and_checked_by_a_stranger()
    {
        var c = await Company.Create(api);
        await Account(c, c.Officer);
        var (me, template) = (Me(c, c.Officer), await Template(c.Hr, "Certificate of employment"));
        var id = await me.Create("/letters", new { templateId = template, isBangla = false, purpose = "A bank {salary}" });
        Assert.Equal(404, await Me(c, c.Manager).Status($"/letters/{id}"));
        Assert.Equal(404, (await c.Boss.Post($"/letters/{id}/issue", new { })).Status);
        var draft = (string)(await c.Hr.Get($"/letters/{id}/draft"))["text"]!;
        Assert.Contains("Officer", draft);
        Assert.Contains("1 February 2024", draft);
        Assert.Contains("A bank {salary}", draft); // what somebody types fills in nothing
        await c.Hr.Ok(HttpMethod.Post, $"/letters/{id}/issue", new { text = draft.Replace("A bank {salary}", "A bank") });
        Assert.Equal(409, (await c.Hr.Post($"/letters/{id}/issue", new { })).Status);
        Assert.Contains("LetterReady", await News(me));
        var letter = await me.Get($"/letters/{id}");
        Assert.Equal("NotNeeded", (string)letter["signature"]!);

        var anybody = new Caller(api.CreateClient());
        var code = (string)letter["code"]!;
        var seen = await anybody.Get($"/public-letters/alpha/{code[..4]}-{code[4..].ToLowerInvariant()}");
        Assert.Equal(("Issued", "Officer", (string)letter["number"]!), ((string)seen["state"]!, (string)seen["name"]!, (string)seen["number"]!));
        Assert.Null(seen["text"]);
        Assert.Equal(404, await anybody.Status("/public-letters/alpha/AAAAAAAAAAAA"));
        Assert.Equal(404, await anybody.Status($"/public-letters/beta/{code}"));
        Assert.Equal(403, (await c.Hr.Post($"/letters/{id}/revoke", new { why = "Wrong" })).Status);
        await Head(c).Ok(HttpMethod.Post, $"/letters/{id}/revoke", new { why = "Wrong position" });
        Assert.Equal("Revoked", (string)(await anybody.Get($"/public-letters/alpha/{code}"))["state"]!);
    }

    [Fact]
    public async Task A_letter_with_a_salary_is_for_those_who_may_see_it()
    {
        var c = await Company.Create(api);
        var (me, head) = (Me(c, c.Officer), Head(c));
        var template = await Template(c.Hr, "Salary certificate");
        var id = await me.Create("/letters", new { templateId = template, isBangla = true });
        Assert.Equal(403, await c.Hr.Status($"/letters/{id}/draft"));
        Assert.Equal(403, (await c.Hr.Post($"/letters/{id}/issue", new { })).Status);
        await head.Refused("letter.salary", $"/letters/{id}/issue", new { });
        var pay = api.As(c.Tenant, "pay1", null, Roles.Payroll);
        var structure = (await pay.Get("/payroll/setup"))["structures"]!.AsArray().First(s => s!.ToJsonString().Contains("STANDARD"))!["id"];
        await c.Approve(await pay.Create("/payroll/salaries", new { reason = "Agreed", changes = new[] { new { employmentId = c.Officer, structureId = structure, gross = 40_000, from = "2026-01-01" } } }, "requestId"));
        var draft = (string)(await head.Get($"/letters/{id}/draft"))["text"]!;
        Assert.True(draft.Contains("40,000") || draft.Contains("৪০,০০০"), draft);
        await head.Ok(HttpMethod.Post, $"/letters/{id}/issue", new { });
        Assert.Equal(404, await c.Hr.Status($"/letters/{id}"));
        Assert.Equal(200, await me.Status($"/letters/{id}"));
        await c.Hr.Refused("letter.place", "/letters/templates", new { name = "Wrong", text = "Dear {nobody}" });
    }

    [Fact]
    public async Task An_agreement_is_signed_with_the_password_and_sealed()
    {
        var c = await Company.Create(api);
        await Account(c, c.Officer);
        var (me, template) = (Me(c, c.Officer), await Template(c.Hr, "Confidentiality agreement"));
        await me.Refused("letter.template", "/letters", new { templateId = template, isBangla = false }); // not one to ask for
        Assert.Equal(2, (int)(await c.Hr.Post("/letters/send", new { templateId = template, isBangla = false, employmentIds = new[] { c.Officer, c.Manager } })).Body!["sent"]!);
        Assert.Contains("LetterToSign", await News(me));
        var id = (Guid)(await me.Get("/letters/mine"))["items"]![0]!["id"]!;
        await me.Refused("sign.password", $"/letters/{id}/sign", new { password = "wrong" });
        Assert.Equal(409, (await c.Hr.Post($"/letters/{id}/decline", new { why = "x" })).Status);
        await me.Ok(HttpMethod.Post, $"/letters/{id}/sign", new { password = Own });
        Assert.Equal(409, (await me.Post($"/letters/{id}/sign", new { password = Own })).Status);
        var letter = await c.Hr.Get($"/letters/{id}");
        Assert.Equal(("Signed", true, 64), ((string)letter["signature"]!, (bool)letter["isSealIntact"]!, ((string)letter["seal"]!).Length));
        // The other one says no, and HR hears why.
        var boss = Me(c, c.Manager);
        var other = (Guid)(await boss.Get("/letters/mine"))["items"]![0]!["id"]!;
        await boss.Ok(HttpMethod.Post, $"/letters/{other}/decline", new { why = "I need to read it with a lawyer" });
        Assert.Equal("Declined", (string)(await c.Hr.Get($"/letters/{other}"))["signature"]!);
    }

    [Fact]
    public async Task Nothing_is_deleted_without_the_head_and_never_under_a_hold()
    {
        var c = await Company.Create(api);
        var head = Head(c);
        await Upload(c.Hr, $"/employees/{c.Officer}/documents", "%PDF-1.4 test", "contract.pdf", ("kind", "Contract"), ("title", "Contract"), ("isShared", "false"));
        await c.Approve(await c.Boss.Create("/employee-changes/status", new { employmentId = c.Officer, @event = "Separation", date = "2026-12-28", reasonCode = "RESIGNED" }, "requestId"));
        await c.Hr.Create("/letters/templates", new { name = "Goodbye", text = "Dear {name}, thank you. Your last day was {lastDay}." });
        api.Later = TimeSpan.FromDays(400);
        // Also for somebody who has left.
        Assert.Equal(201, (await c.Hr.Post("/letters/send", new { templateId = await Template(c.Hr, "Goodbye"), isBangla = false, employmentIds = new[] { c.Officer } })).Status);

        Assert.Equal(403, (await c.Hr.Send(HttpMethod.Put, "/retention/letters", new { months = 12 })).Status);
        await head.Refused("retention.months", "/retention/letters", new { months = 1 }, HttpMethod.Put);
        await head.Ok(HttpMethod.Put, "/retention/letters", new { months = 12 });
        await head.Ok(HttpMethod.Put, "/retention/employeeDocuments", new { months = 12 });
        async Task<int> Count(string kind) => (int)(await head.Get("/retention"))["kinds"]!.AsArray().Single(k => (string)k!["kind"]! == kind)!["count"]!;
        var before = (Letters: await Count("letters"), Papers: await Count("employeeDocuments"));
        Assert.True(before is { Letters: >= 1, Papers: >= 1 });
        var hold = await head.Create("/retention/holds", new { employmentId = c.Officer, reason = "A dispute in court" });
        Assert.Equal((before.Letters - 1, before.Papers - 1), (await Count("letters"), await Count("employeeDocuments")));
        var paper = (Guid)(await c.Hr.Get($"/employees/{c.Officer}/documents")).AsArray().Single()!["id"]!;
        Assert.Equal(409, (await c.Hr.Send(HttpMethod.Delete, $"/employees/{c.Officer}/documents/{paper}")).Status);
        Assert.Equal(403, await c.Hr.Status("/retention/holds"));
        await head.Ok(HttpMethod.Post, $"/retention/holds/{hold}/lift");
        Assert.Equal(409, (await head.Post("/retention/employeeDocuments/delete", new { expected = before.Papers + 5 })).Status);
        Assert.Equal(403, (await c.Hr.Post("/retention/employeeDocuments/delete", new { expected = before.Papers })).Status);
        await head.Ok(HttpMethod.Post, "/retention/employeeDocuments/delete", new { expected = before.Papers });
        Assert.Empty((await c.Hr.Get($"/employees/{c.Officer}/documents")).AsArray());
        Assert.NotEmpty((await head.Get("/retention"))["runs"]!.AsArray());
        // Every kind can be counted and deleted.
        foreach (var kind in (await head.Get("/retention"))["kinds"]!.AsArray().Select(k => (string)k!["kind"]!).ToList())
        {
            await head.Ok(HttpMethod.Put, $"/retention/{kind}", new { months = 12 });
            await head.Ok(HttpMethod.Post, $"/retention/{kind}/delete", new { expected = await Count(kind) });
        }
    }

    [Fact]
    public async Task HR_hears_of_a_paper_that_ends_and_the_assistant_reads_one()
    {
        var c = await Company.Create(api);
        await Account(c, c.Officer);
        await Upload(c.Hr, $"/employees/{c.Officer}/documents", "%PDF-1.4 test", "permit.pdf", ("kind", "Identity"), ("title", "Work permit"), ("isShared", "true"), ("expiresOn", "2027-01-15"));
        await api.RunDueWork();
        await api.RunDueWork();
        Assert.Single((await Me(c, c.Officer).Get("/notifications"))["items"]!.AsArray(), n => (string)n!["kind"]! == "PaperEnding");
        Assert.Contains((await c.Hr.Get("/documents"))["ending"]!.AsArray(), p => (Guid)p!["employmentId"]! == c.Officer);

        api.Model.Answer = (_, _) => new Microsoft.Extensions.AI.TextContent("""{"kind":"Certificate","title":"Degree of Dhaka University","endsOn":"soon","problem":null}""");
        var (status, read) = await Upload(c.Hr, $"/employees/{c.Officer}/documents/read", "\xFF\xD8", "x.jpg");
        Assert.True(status == 422, $"{status} {read}"); // not a picture at all
        var form = new MultipartFormDataContent { { new ByteArrayContent([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3]), "file", "degree.jpg" } };
        (status, read) = await c.Hr.SendContent(HttpMethod.Post, $"/employees/{c.Officer}/documents/read", form);
        Assert.True(status == 200, $"{status} {read}");
        Assert.Equal("Certificate", (string)read!["kind"]!);
        Assert.Null(read["endsOn"]); // no guess is taken for a day

        var id = Guid.Empty;
        api.Model.UseTool("prepare_letter_request", new() { ["letter"] = "salary", ["purpose"] = "Visa" });
        var form2 = (await Me(c, c.Officer).Post("/assistant/questions", new { question = "I need a salary certificate" })).Body!["forms"]![0]!;
        Assert.Contains("template=", (string)form2["link"]!);
        Assert.NotEqual(id, c.Officer);
    }
}
