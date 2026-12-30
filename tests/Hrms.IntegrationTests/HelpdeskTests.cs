using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.Extensions.AI;

namespace Hrms.IntegrationTests;

/// <summary>It is Sunday 27 December 2026, noon in Dhaka. Fridays are off.</summary>
public class HelpdeskTests(Api api) : IClassFixture<Api>, IAsyncLifetime
{
    public Task InitializeAsync() { api.Later = default; return Task.CompletedTask; }
    public Task DisposeAsync() => InitializeAsync();

    private static string UserOf(Guid employment) => "user" + employment;
    private static Caller Me(Company c, Guid employment, params string[] roles) => c.Api.As(c.Tenant, UserOf(employment), employment, roles);
    private static Task<Guid> Account(Company c, string user, Guid? employment, params string[] roles) =>
        c.Api.As(c.Tenant, "admin", null, Roles.Administrator).Create("/accounts", new { userName = user, displayName = user, employmentId = employment, roles });
    private static async Task<string> News(Caller who) => (await who.Get("/notifications")).ToJsonString();
    private static Caller Head(Company c) => c.Api.As(c.Tenant, "head", null, Roles.HrHead);

    private static Task<Guid> Subject(Company c, bool confidential = false, bool sharesOut = false, params string[] helpers) =>
        Head(c).Create("/helpdesk/categories", new { name = "Subject " + Guid.NewGuid().ToString("N")[..8], nameBn = "বিষয়", answerHours = 4, solveHours = 8, isConfidential = confidential, helpers, sharesOut });

    private static object Question(Guid subject, string text = "My tax looks wrong.", string priority = "Normal", Guid? forId = null) => new { categoryId = subject, priority, subject = "Tax on my payslip", text, forId };

    [Fact]
    public async Task What_employees_write_by_email_becomes_a_ticket()
    {
        var c = await Company.Create(api, "gamma");
        var address = $"{Guid.NewGuid():N}@example.com";
        var person = await c.Hr.Create("/employees", new { employeeNo = "E-" + Guid.NewGuid().ToString("N")[..8], fullName = "Writer", email = address, hireDate = "2024-02-01", positionId = c.OfficerSeat, managerId = c.Manager, reasonCode = "VACANT" });
        await Account(c, UserOf(person), person);
        var (me, subject) = (Me(c, person), await Subject(c));
        async Task Arrive(string id, string title, string text, string? from = null, bool isAutomatic = false, params IncomingFile[] files)
        {
            api.Mailbox.Waiting.Add(new(id, from ?? address.ToUpperInvariant(), title, text, isAutomatic, files));
            await api.RunDueWork();
        }
        async Task<List<JsonNode>> Mine() => [.. (await me.Get("/helpdesk"))["tickets"]!.AsArray().Select(t => t!)];

        await c.Hr.Refused("help.subject", "/helpdesk/settings", new { opens = "09:00", closes = "18:00", closeDays = 5, emailCategoryId = Guid.NewGuid() }, HttpMethod.Put);
        await c.Hr.Ok(HttpMethod.Put, "/helpdesk/settings", new { opens = "09:00", closes = "18:00", closeDays = 5, emailCategoryId = subject });
        Assert.True((bool)(await c.Hr.Get("/helpdesk/settings"))["hasMailbox"]!);
        var one = Guid.NewGuid().ToString();
        await Arrive(one, "Lost card", "I lost my card.\n\nOn Friday HR wrote:\n> old words", files: [new("card.txt", "a picture"u8.ToArray()), new("bad.exe", "MZ"u8.ToArray())]);
        await Arrive(one, "Lost card", "The same email again.");
        var ticket = await me.Get($"/helpdesk/tickets/{Assert.Single(await Mine())["id"]}");
        Assert.Equal(("Lost card", "Email"), ((string)ticket["subject"]!, (string)ticket["more"]!["channel"]!));
        Assert.Contains("I lost my card.", ticket.ToJsonString());
        Assert.DoesNotContain("old words", ticket.ToJsonString());
        Assert.Contains("card.txt", ticket.ToJsonString());
        Assert.DoesNotContain("bad.exe", ticket.ToJsonString());
        Assert.Contains("TicketByEmail", await News(me));

        // The number in the subject leads to the ticket, but only for the one whose ticket it is.
        await Head(c).Ok(HttpMethod.Post, $"/helpdesk/tickets/{ticket["id"]}/messages", new { text = "Which card?", then = "Waiting" });
        await Arrive(Guid.NewGuid().ToString(), $"Re: {ticket["number"]} Lost card", "The blue one.");
        ticket = await me.Get($"/helpdesk/tickets/{ticket["id"]}");
        Assert.Contains("The blue one.", ticket.ToJsonString());
        Assert.Equal("Working", (string)ticket["state"]!);
        await Arrive(Guid.NewGuid().ToString(), "Re: H-2026-0000", "Somebody else's number");
        Assert.Equal(2, (await Mine()).Count);

        var (stranger, machine) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await Arrive(stranger, "Hello", "Buy this", "stranger@example.org");
        await Arrive(machine, "On holiday", "I am away", isAutomatic: true);
        Assert.Equal([stranger, machine], api.Mailbox.NotTaken);
        Assert.Equal(2, (await Mine()).Count);
    }

    [Fact]
    public async Task Ready_replies_and_more_about_a_ticket()
    {
        var c = await Company.Create(api);
        var helper = "helper" + Guid.NewGuid().ToString("N")[..6];
        await Account(c, helper, null, Roles.Helpdesk);
        await Account(c, UserOf(c.Officer), c.Officer);
        var subject = await Subject(c, helpers: helper);
        var (me, desk) = (Me(c, c.Officer), api.As(c.Tenant, helper, null, Roles.Helpdesk));
        var reply = await desk.Create("/helpdesk/replies", new { name = "Tax", text = "Dear {name}, we look at it.", textBn = "প্রিয় {name}", categoryId = subject });
        Assert.Contains("Dear {name}", (await desk.Get("/helpdesk/replies")).ToJsonString());
        Assert.Equal(403, await me.Status("/helpdesk/replies"));
        Assert.Equal(403, (await me.Post("/helpdesk/replies", new { name = "Mine", text = "x" })).Status);
        await desk.Ok(HttpMethod.Put, $"/helpdesk/replies/{reply}", new { name = "Tax", text = "Changed" });
        await desk.Ok(HttpMethod.Delete, $"/helpdesk/replies/{reply}");
        Assert.DoesNotContain("Changed", (await desk.Get("/helpdesk/replies")).ToJsonString());

        // Whoever asks for themselves asks in the program, whatever they say.
        var id = await me.Create("/helpdesk/tickets", new { categoryId = subject, priority = "Normal", subject = "Network", text = "No network", more = new { channel = "Phone", reach = "Team", place = "Floor 3", neededBy = "2026-12-30" } });
        var more = (await desk.Get($"/helpdesk/tickets/{id}"))["more"]!;
        Assert.Equal(("Web", "Team", "Floor 3", "2026-12-30"), ((string)more["channel"]!, (string)more["reach"]!, (string)more["place"]!, (string)more["neededBy"]!));
        await desk.Ok(HttpMethod.Put, $"/helpdesk/tickets/{id}", new { followUpOn = "2026-12-29" });
        Assert.Equal("2026-12-29", (string)(await desk.Get($"/helpdesk/tickets/{id}"))["more"]!["followUpOn"]!);
        await desk.Ok(HttpMethod.Put, $"/helpdesk/tickets/{id}", new { noFollowUp = true });
        Assert.Null((await desk.Get($"/helpdesk/tickets/{id}"))["more"]!["followUpOn"]);
        Assert.Equal("Phone", (string)(await desk.Get($"/helpdesk/tickets/{await desk.Create("/helpdesk/tickets", new { categoryId = subject, priority = "Normal", subject = "Call", text = "Called", forId = c.Officer, more = new { channel = "Phone", reach = "One" } })}"))["more"]!["channel"]!);
    }

    [Fact]
    public async Task A_ticket_is_answered_waits_is_solved_and_rated()
    {
        var c = await Company.Create(api);
        var helper = "helper" + Guid.NewGuid().ToString("N")[..6];
        await Account(c, helper, null, Roles.Helpdesk);
        await Account(c, UserOf(c.Officer), c.Officer);
        var subject = await Subject(c, helpers: helper);
        var (me, desk) = (Me(c, c.Officer), api.As(c.Tenant, helper, null, Roles.Helpdesk));
        var id = await me.Create("/helpdesk/tickets", Question(subject));
        Assert.Contains("TicketNew", await News(desk));
        var ticket = await desk.Get($"/helpdesk/tickets/{id}");
        Assert.StartsWith("H-2026-", (string)ticket["number"]!);
        Assert.Equal(("2026-12-27T16:00:00", "2026-12-28T11:00:00"), ((string)ticket["answerDue"]!, (string)ticket["solveDue"]!)); // 9 to 18 o'clock
        Assert.Contains((await desk.Get("/helpdesk/tickets?view=Free&search=" + ticket["number"]))["items"]!.AsArray(), t => (Guid)t!["id"]! == id);

        await desk.Ok(HttpMethod.Post, $"/helpdesk/tickets/{id}/messages", new { text = "Only for us", isNote = true });
        Assert.Null((await desk.Get($"/helpdesk/tickets/{id}"))["answeredAt"]); // a note is no answer
        await desk.Ok(HttpMethod.Post, $"/helpdesk/tickets/{id}/messages", new { text = "Which month?", then = "Waiting" });
        var mine = await me.Get($"/helpdesk/tickets/{id}");
        Assert.DoesNotContain("Only for us", mine.ToJsonString());
        Assert.Equal("Waiting", (string)mine["state"]!);
        Assert.Contains("TicketAnswered", await News(me));

        // The time in which the employee is asked does not count: 6 working hours today and 3 tomorrow.
        api.Later = TimeSpan.FromHours(24);
        await me.Ok(HttpMethod.Post, $"/helpdesk/tickets/{id}/messages", new { text = "November" });
        ticket = await desk.Get($"/helpdesk/tickets/{id}");
        Assert.Equal(("Working", "2026-12-29T11:00:00", false), ((string)ticket["state"]!, (string)ticket["solveDue"]!, (bool)ticket["isSolveLate"]!));

        await desk.Ok(HttpMethod.Post, $"/helpdesk/tickets/{id}/messages", new { text = "Corrected in December.", then = "Solved" });
        Assert.Contains("TicketSolved", await News(me));
        await me.Ok(HttpMethod.Post, $"/helpdesk/tickets/{id}/messages", new { text = "It is still wrong" });
        Assert.Equal(1, (int)(await me.Get($"/helpdesk/tickets/{id}"))["reopened"]!);
        await desk.Ok(HttpMethod.Post, $"/helpdesk/tickets/{id}/messages", new { text = "Now it is right.", then = "Solved" });
        await me.Refused("help.rating", $"/helpdesk/tickets/{id}/rating", new { stars = 6 });
        Assert.Equal(403, (await desk.Post($"/helpdesk/tickets/{id}/rating", new { stars = 5 })).Status);
        await me.Ok(HttpMethod.Post, $"/helpdesk/tickets/{id}/rating", new { stars = 4, note = "Thanks" });
        Assert.Equal("Closed", (string)(await me.Get($"/helpdesk/tickets/{id}"))["state"]!);
        await me.Refused("help.closed", $"/helpdesk/tickets/{id}/messages", new { text = "And again" });
        await desk.File("/helpdesk/tickets.xlsx");
        var report = await desk.Get("/helpdesk/report");
        Assert.Contains(report["categories"]!.AsArray(), g => (Guid)g!["key"]! == subject && (double)g["numbers"]!["stars"]! == 4 && (int)g["numbers"]!["solvedInTime"]! == 100);
    }

    [Fact]
    public async Task Confidential_tickets_are_read_by_the_named_helpers_only()
    {
        var c = await Company.Create(api);
        var helper = "helper" + Guid.NewGuid().ToString("N")[..6];
        await Account(c, helper, null, Roles.HrAdmin);
        Assert.Equal(422, (await c.Hr.Post("/helpdesk/categories", new { name = "Health", answerHours = 4, solveHours = 8, isConfidential = true, helpers = Array.Empty<string>() })).Status);
        var subject = await Subject(c, confidential: true, helpers: helper);
        var id = await Me(c, c.Officer).Create("/helpdesk/tickets", Question(subject, "About my illness"));
        Assert.Equal(404, await c.Hr.Status($"/helpdesk/tickets/{id}")); // HR, but not named
        Assert.Equal(404, await c.Boss.Status($"/helpdesk/tickets/{id}"));
        Assert.Equal(404, await api.As("beta", helper, null, Roles.HrAdmin).Status($"/helpdesk/tickets/{id}"));
        Assert.DoesNotContain((await c.Hr.Get("/helpdesk/tickets?view=All"))["items"]!.AsArray(), t => (Guid)t!["id"]! == id);
        Assert.Equal(200, await api.As(c.Tenant, helper, null, Roles.HrAdmin).Status($"/helpdesk/tickets/{id}"));
        Assert.Equal(200, await Head(c).Status($"/helpdesk/tickets/{id}"));
        await Head(c).Refused("help.confidential", $"/helpdesk/tickets/{id}/draft", null);
        // HR cannot name itself.
        Assert.Equal(403, (await c.Hr.Send(HttpMethod.Put, $"/helpdesk/categories/{subject}", new { name = "Health", answerHours = 4, solveHours = 8, isConfidential = false, helpers = Array.Empty<string>() })).Status);
        // Somebody else gets it on another subject only by the hand of a helper.
        await Head(c).Refused("help.helper", $"/helpdesk/tickets/{id}", new { helperUserId = "hr1" }, HttpMethod.Put);
        Assert.Equal(403, await c.Boss.Status("/helpdesk/tickets"));
        Assert.Equal(403, await c.Boss.Status("/helpdesk/report"));
        Assert.Equal(403, await c.Boss.Status("/helpdesk/settings"));
    }

    [Fact]
    public async Task Late_tickets_are_told_and_solved_ones_close()
    {
        var c = await Company.Create(api);
        var (a, b) = ("a" + Guid.NewGuid().ToString("N")[..6], "b" + Guid.NewGuid().ToString("N")[..6]);
        var top = "top" + Guid.NewGuid().ToString("N")[..6];
        await Account(c, a, null, Roles.Helpdesk);
        await Account(c, b, null, Roles.Helpdesk);
        await Account(c, top, null, Roles.HrHead);
        var subject = await Subject(c, sharesOut: true, helpers: [a, b]);
        var me = Me(c, c.Officer);
        var (first, second) = (await me.Create("/helpdesk/tickets", Question(subject)), await me.Create("/helpdesk/tickets", Question(subject, priority: "Urgent")));
        var (deskA, deskB) = (api.As(c.Tenant, a, null, Roles.Helpdesk), api.As(c.Tenant, b, null, Roles.Helpdesk));
        // One each, because work is shared out.
        Assert.Equal((a, b), ((string)(await deskA.Get($"/helpdesk/tickets/{first}"))["helperUserId"]!, (string)(await deskA.Get($"/helpdesk/tickets/{second}"))["helperUserId"]!));
        Assert.Equal("2026-12-27T14:00:00", (string)(await deskA.Get($"/helpdesk/tickets/{second}"))["solveDue"]!); // a quarter of the time
        await api.RunDueWork();
        Assert.DoesNotContain("TicketAnswerLate", await News(deskB));
        api.Later = TimeSpan.FromHours(3);
        await api.RunDueWork();
        await api.RunDueWork();
        Assert.Contains("TicketAnswerLate", await News(deskB));
        Assert.Single((await api.As(c.Tenant, top, null, Roles.HrHead).Get("/notifications"))["items"]!.AsArray(), n => (string)n!["kind"]! == "TicketLate" && ((string)n["link"]!).Contains(second.ToString()));
        Assert.Contains((await deskB.Get("/helpdesk/tickets?view=Late"))["items"]!.AsArray(), t => (Guid)t!["id"]! == second);
        await deskA.Ok(HttpMethod.Post, $"/helpdesk/tickets/{first}/messages", new { text = "Done", then = "Solved" });
        api.Later = TimeSpan.FromDays(6);
        await api.RunDueWork();
        Assert.Equal("Solved", (string)(await me.Get($"/helpdesk/tickets/{first}"))["state"]!);
        api.Later = TimeSpan.FromDays(8);
        await api.RunDueWork();
        Assert.Equal("Closed", (string)(await me.Get($"/helpdesk/tickets/{first}"))["state"]!);
    }

    [Fact]
    public async Task A_helper_writes_for_an_employee_and_files_stay_with_the_ticket()
    {
        var c = await Company.Create(api);
        var subject = await Subject(c);
        var id = await c.Hr.Create("/helpdesk/tickets", Question(subject, forId: c.Officer));
        Assert.Equal(403, (await c.Boss.Post("/helpdesk/tickets", Question(subject, forId: c.Officer))).Status);
        var me = Me(c, c.Officer);
        Assert.Contains((await me.Get("/helpdesk"))["tickets"]!.AsArray(), t => (Guid)t!["id"]! == id);
        MultipartFormDataContent Form(string name, string content, bool note) => new() { { new ByteArrayContent(Encoding.UTF8.GetBytes(content)) { Headers = { ContentType = new MediaTypeHeaderValue("text/plain") } }, "file", name }, { new StringContent(note ? "true" : "false"), "isNote" } };
        Assert.Equal(200, (await me.SendContent(HttpMethod.Post, $"/helpdesk/tickets/{id}/files", Form("slip.txt", "november", false))).Status);
        Assert.Equal(200, (await c.Hr.SendContent(HttpMethod.Post, $"/helpdesk/tickets/{id}/files", Form("secret.txt", "for us", true))).Status);
        Assert.Equal("upload.file", (string)(await me.SendContent(HttpMethod.Post, $"/helpdesk/tickets/{id}/files", Form("run.exe", "MZ", false))).Body!["code"]!);
        var files = (await c.Hr.Get($"/helpdesk/tickets/{id}"))["entries"]!.AsArray().Where(e => e!["fileId"] is not null).ToDictionary(e => (string)e!["fileName"]!, e => (string)e!["fileId"]!);
        Assert.Equal(200, await me.Status($"/helpdesk/tickets/{id}/files/{files["slip.txt"]}"));
        Assert.Equal(404, await me.Status($"/helpdesk/tickets/{id}/files/{files["secret.txt"]}"));
        Assert.Equal(404, await c.Boss.Status($"/helpdesk/tickets/{id}/files/{files["slip.txt"]}"));
        await me.Ok(HttpMethod.Post, $"/helpdesk/tickets/{id}/end");
        Assert.Equal("Closed", (string)(await me.Get($"/helpdesk/tickets/{id}"))["state"]!);
    }

    [Fact]
    public async Task Answers_are_found_voted_on_and_prepared_by_the_assistant()
    {
        var c = await Company.Create(api);
        var subject = await Subject(c);
        var word = "zebra" + Guid.NewGuid().ToString("N")[..6];
        var article = await c.Hr.Create("/helpdesk/articles", new { categoryId = subject, title = $"The {word} allowance", titleBn = "জেব্রা ভাতা", text = "It is paid in June.", textBn = "জুনে দেওয়া হয়।", isPublished = true });
        var draft = await c.Hr.Create("/helpdesk/articles", new { title = $"Not ready {word}", text = "x", isPublished = false });
        var me = Me(c, c.Officer);
        var found = (await me.Post("/helpdesk/find", new { subject = word })).Body!.AsArray();
        Assert.Equal($"/helpdesk/articles/{article}", (string)found.Single(f => (string)f!["kind"]! == "Article")!["link"]!);
        Assert.Equal(404, await me.Status($"/helpdesk/articles/{draft}"));
        Assert.Equal(403, (await me.Post("/helpdesk/articles", new { title = "x", text = "y", isPublished = true })).Status);
        await me.Ok(HttpMethod.Post, $"/helpdesk/articles/{article}/vote", new { helped = true });
        await me.Ok(HttpMethod.Post, $"/helpdesk/articles/{article}/vote", new { helped = false });
        Assert.Equal((0, 1), (await me.Get("/helpdesk/articles"))["items"]!.AsArray().Where(a => (Guid)a!["id"]! == article).Select(a => ((int)a!["helped"]!, (int)a["didNot"]!)).Single());

        var name = (string)(await me.Get("/helpdesk"))["categories"]!.AsArray().Single(x => (Guid)x!["id"]! == subject)!["name"]!;
        api.Model.Answer = (_, _) => new TextContent(JsonSerializer.Serialize(new { category = name, priority = "High", text = "It is paid in June." }));
        var sorted = (await me.Post("/helpdesk/sort", new { subject = "When is it paid", text = word })).Body!;
        Assert.Equal((subject, "High"), ((Guid)sorted["categoryId"]!, (string)sorted["priority"]!));
        var id = await me.Create("/helpdesk/tickets", Question(subject, "When is the " + word + " allowance paid?"));
        var reply = (await c.Hr.Post($"/helpdesk/tickets/{id}/draft", new { })).Body!;
        Assert.Equal("It is paid in June.", (string)reply["text"]!);
        Assert.Contains("The " + word, reply["from"]!.ToJsonString());
        Assert.Single((await me.Get($"/helpdesk/tickets/{id}"))["entries"]!.AsArray()); // nothing was sent
        Assert.Equal(403, (await me.Post($"/helpdesk/tickets/{id}/draft", new { })).Status);
        await c.Hr.Ok(HttpMethod.Delete, $"/helpdesk/articles/{article}");
    }
}
