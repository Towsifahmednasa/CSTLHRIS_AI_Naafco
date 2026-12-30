using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hrms.Engagement;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.IntegrationTests;

/// <summary>It is 27 December 2026, noon in Dhaka.</summary>
public class EngagementTests(Api api) : IClassFixture<Api>, IAsyncLifetime
{
    public Task InitializeAsync() { api.Later = default; return Task.CompletedTask; }
    public Task DisposeAsync() => InitializeAsync();

    private static string UserOf(Guid employment) => "user" + employment;
    private static Caller Me(Company c, Guid employment, params string[] roles) => c.Api.As(c.Tenant, UserOf(employment), employment, roles);
    private static Task<Guid> Account(Company c, string user, Guid? employment, params string[] roles) =>
        c.Api.As(c.Tenant, "admin", null, Roles.Administrator).Create("/accounts", new { userName = user, displayName = "x", employmentId = employment, roles });
    private static async Task<string> News(Caller who) => (await who.Get("/notifications")).ToJsonString();

    /// <summary>The three of the company and four more officers.</summary>
    private static async Task<Guid[]> Seven(Company c)
    {
        var more = new List<Guid> { c.Officer, c.Manager, c.OtherManager };
        for (var i = 0; i < 4; i++)
            more.Add(await c.Hr.Create("/employees", Company.Person("Officer " + i, c.OfficerSeat, c.Manager)));
        return [.. more];
    }

    private static object Survey(Guid[] people, bool anonymous = true, string from = "2026-12-27", string to = "2027-01-05", int? repeat = null) => new
    {
        title = "Pulse", titleBn = "মতামত", kind = "Pulse", isAnonymous = anonymous, from, to, repeatMonths = repeat, audience = new { employmentIds = people },
        questions = new object[]
        {
            new { id = "load", kind = "Scale", text = "My workload can be managed.", theme = "Wellbeing", isRequired = true },
            new { id = "tell", kind = "Recommend", text = "Would you recommend us?", theme = "Company", isRequired = false },
            new { id = "say", kind = "Text", text = "What should change?", theme = "Other", isRequired = false },
        },
    };

    private static object Answers(int load, string? text = null) => new { answers = new object[] { new { questionId = "load", number = load }, new { questionId = "tell", number = load * 2 }, new { questionId = "say", text } } };

    private static async Task<Guid> Released(Company c, object survey)
    {
        var id = await c.Hr.Create("/engagement/surveys", survey);
        await c.Hr.Ok(HttpMethod.Post, $"/engagement/surveys/{id}/release");
        return id;
    }

    [Fact]
    public async Task An_anonymous_answer_leads_to_nobody()
    {
        var c = await Company.Create(api);
        var people = await Seven(c);
        await Account(c, UserOf(c.Officer), c.Officer);
        var id = await Released(c, Survey(people));
        var me = Me(c, c.Officer);
        Assert.Contains("SurveyOpen", await News(me));
        Assert.True((bool)(await me.Get($"/engagement/surveys/{id}/form"))["isAnonymous"]!);
        await me.Refused("survey.missing", $"/engagement/surveys/{id}/answers", new { answers = Array.Empty<object>() });
        await me.Ok(HttpMethod.Post, $"/engagement/surveys/{id}/answers", Answers(4, "More light"));
        await me.Refused("survey.answered", $"/engagement/surveys/{id}/answers", Answers(4));

        await using var services = api.ServicesOf(c.Tenant);
        var db = services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>();
        var reply = await db.Set<SurveyReply>().SingleAsync(r => r.SurveyId == id);
        Assert.Null(reply.EmploymentId);
        Assert.Equal(4, reply.Id.Version); // of chance alone, where every other id holds its moment
        Assert.False(await db.AuditLogs.AnyAsync(l => l.UserId == UserOf(c.Officer) && l.Entity.StartsWith("Survey")));
    }

    [Fact]
    public async Task Results_come_when_the_survey_is_closed_and_enough_people_answered()
    {
        var c = await Company.Create(api);
        var people = await Seven(c);
        var id = await Released(c, Survey(people));
        foreach (var person in people[..4])
            await Me(c, person).Ok(HttpMethod.Post, $"/engagement/surveys/{id}/answers", Answers(5, "Text " + person));
        Assert.Equal("survey.not_closed", (string)(await c.Hr.Send(HttpMethod.Get, $"/engagement/surveys/{id}/results")).Body!["code"]!);
        // HR sees how many answered, not who.
        Assert.Contains(((await c.Hr.Get("/engagement/surveys")).AsArray()), s => (Guid)s!["id"]! == id && (int)s["answered"]! == 4 && (int)s["invited"]! == 7);
        await c.Hr.Ok(HttpMethod.Post, $"/engagement/surveys/{id}/close");
        var figure = (await c.Hr.Get("/analytics/surveys?from=2026-12-01&to=2027-01-01")).AsArray().Single(s => (Guid)s!["id"]! == id)!;
        Assert.True((int)figure["invited"]! >= (int)figure["answered"]!);
        Assert.Equal(403, await c.Boss.Status("/analytics/surveys?from=2026-12-01&to=2027-01-01"));
        var few = await c.Hr.Get($"/engagement/surveys/{id}/results");
        Assert.Null(few["score"]);
        Assert.DoesNotContain("Text ", few.ToJsonString());
        Assert.Empty(few["units"]!.AsArray());
        Assert.Equal(4, (int)few["answered"]!);

        var again = await c.Hr.Create($"/engagement/surveys/{id}/again", new { });
        await c.Hr.Ok(HttpMethod.Post, $"/engagement/surveys/{again}/release");
        for (var i = 0; i < people.Length; i++)
            await Me(c, people[i]).Ok(HttpMethod.Post, $"/engagement/surveys/{again}/answers", Answers(i < 6 ? 5 : 1, i < 5 ? "Better chairs, " + i : null));
        await c.Hr.Ok(HttpMethod.Post, $"/engagement/surveys/{again}/close");
        var results = await c.Hr.Get($"/engagement/surveys/{again}/results");
        Assert.Equal((86, 100, 7), ((int)results["score"]!, (int)results["percent"]!, (int)results["answered"]!));
        Assert.Equal(5, results["questions"]![2]!["comments"]!.AsArray().Count);
        Assert.Equal(7, (int)results["units"]!.AsArray().Single()!["answers"]!);
        Assert.Equal([null, 86], results["trend"]!.AsArray().Select(t => (int?)t!["score"]));
        await c.Hr.File($"/engagement/surveys/{again}/results.xlsx");

        // Those who were asked read the overall numbers once they are shared, and nothing more.
        var me = Me(c, c.Officer);
        Assert.Equal(404, await me.Status($"/engagement/surveys/{again}/results"));
        await c.Hr.Ok(HttpMethod.Post, $"/engagement/surveys/{again}/share", new { isShared = true });
        var shared = await me.Get($"/engagement/surveys/{again}/results");
        Assert.Equal(86, (int)shared["score"]!);
        Assert.Null(shared["units"]);
        Assert.DoesNotContain("chairs", shared.ToJsonString());
        Assert.Equal(403, await me.Status($"/engagement/surveys/{again}/results.xlsx"));
        Assert.Equal(403, await me.Status("/engagement/surveys"));
        Assert.Equal(200, await c.Api.As(c.Tenant, "top", null, Roles.Management).Status($"/engagement/surveys/{again}/results"));
        await c.Api.As(c.Tenant, "top", null, Roles.Management).Ok(HttpMethod.Get, "/engagement/overview");
    }

    [Fact]
    public async Task A_survey_is_fixed_once_people_answer_and_needs_enough_of_them()
    {
        var c = await Company.Create(api);
        var few = await c.Hr.Create("/engagement/surveys", Survey([c.Officer, c.Manager]));
        await c.Hr.Refused("survey.too_few", $"/engagement/surveys/{few}/release", null);
        await c.Hr.Ok(HttpMethod.Delete, $"/engagement/surveys/{few}");
        var named = await Released(c, Survey([c.Officer, c.Manager], anonymous: false));
        await c.Hr.Refused("survey.not_draft", $"/engagement/surveys/{named}", Survey([c.Officer]), HttpMethod.Put);
        await Me(c, c.Officer).Ok(HttpMethod.Post, $"/engagement/surveys/{named}/answers", Answers(3));
        Assert.Equal(404, await Me(c, c.OtherManager).Status($"/engagement/surveys/{named}/form"));
        await c.Hr.Ok(HttpMethod.Post, $"/engagement/surveys/{named}/close");
        await c.Hr.File($"/engagement/surveys/{named}/results.xlsx");
        Assert.Equal(3m, (decimal)(await c.Hr.Get($"/engagement/surveys/{named}/results"))["themes"]![0]!["average"]!);
        await Me(c, c.Manager).Refused("survey.not_open", $"/engagement/surveys/{named}/answers", Answers(3));
        Assert.Equal(403, (await Me(c, c.Officer).Post("/engagement/surveys", Survey([c.Officer]))).Status);
        Assert.Equal(404, await api.As("beta", "hr1", null, Roles.HrAdmin).Status($"/engagement/surveys/{named}"));
    }

    [Fact]
    public async Task A_survey_opens_reminds_closes_and_comes_back_by_the_calendar()
    {
        var c = await Company.Create(api);
        var people = await Seven(c);
        await Account(c, UserOf(c.Officer), c.Officer);
        var id = await Released(c, Survey(people, from: "2026-12-29", to: "2027-01-04", repeat: 1));
        var me = Me(c, c.Officer);
        Assert.Equal(404, await me.Status($"/engagement/surveys/{id}/form"));
        api.Later = TimeSpan.FromDays(2);
        await api.RunDueWork();
        await api.RunDueWork();
        Assert.Equal(200, await me.Status($"/engagement/surveys/{id}/form"));
        var joined = await c.Hr.Create("/employees", Company.Person("Newcomer", c.TargetSeat, c.Manager));
        api.Later = TimeSpan.FromDays(6);
        await api.RunDueWork();
        var news = await News(me);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(news, "SurveyOpen"));
        Assert.Contains("SurveyDue", news);
        Assert.Equal(404, await Me(c, joined).Status($"/engagement/surveys/{id}/form")); // named one by one, so nobody else is meant
        api.Later = TimeSpan.FromDays(9);
        await api.RunDueWork();
        var all = (await c.Hr.Get("/engagement/surveys")).AsArray().Where(s => (int)s!["invited"]! == 7 || (string)s["from"]! == "2027-01-29").ToList();
        Assert.Contains(all, s => (Guid)s!["id"]! == id && (string)s["state"]! == "Closed");
        Assert.Contains(all, s => (string)s!["state"]! == "Planned" && (string)s["to"]! == "2027-02-04");
    }

    [Fact]
    public async Task Each_person_is_asked_at_a_moment_of_their_own_and_only_once()
    {
        var c = await Company.Create(api);
        var body = JsonSerializer.SerializeToNode(Company.Person("New", c.OfficerSeat, c.Manager))!.AsObject();
        body["hireDate"] = "2026-12-01";
        var fresh = await c.Hr.Create("/employees", body);
        await Account(c, UserOf(fresh), fresh);
        var survey = JsonSerializer.SerializeToNode(Survey([fresh, c.Officer], from: "2026-12-27", to: "2026-12-28", repeat: 1))!.AsObject();
        (survey["moment"], survey["momentDays"]) = ("AfterJoining", 30);
        var id = await Released(c, survey); // two people only, but nobody knows yet how many will be asked
        Assert.Equal("2027-01-26", (string)(await c.Hr.Get($"/engagement/surveys/{id}"))["data"]!["to"]!);
        Assert.Equal(404, await Me(c, fresh).Status($"/engagement/surveys/{id}/form"));
        api.Later = TimeSpan.FromDays(4);
        await api.RunDueWork();
        Assert.Equal(200, await Me(c, fresh).Status($"/engagement/surveys/{id}/form"));
        Assert.Equal(404, await Me(c, c.Officer).Status($"/engagement/surveys/{id}/form")); // joined long ago
        Assert.DoesNotContain("SurveyDue", await News(Me(c, fresh)));
        api.Later = TimeSpan.FromDays(12);
        await api.RunDueWork();
        Assert.Contains("SurveyDue", await News(Me(c, fresh)));
        api.Later = TimeSpan.FromDays(31);
        await api.RunDueWork();
        await api.RunDueWork();
        var next = (await c.Hr.Get("/engagement/surveys")).AsArray().Single(s => (string)s!["from"]! == "2027-01-27" && (string?)s["moment"] == "AfterJoining")!;
        Assert.Equal(("Open", 0, "2027-02-26"), ((string)next["state"]!, (int)next["invited"]!, (string)next["to"]!));
    }

    [Fact]
    public async Task The_assistant_sums_up_comments_without_names_and_a_person_saves_it()
    {
        var c = await Company.Create(api);
        var people = await Seven(c);
        var id = await Released(c, Survey(people));
        foreach (var person in people)
            await Me(c, person).Ok(HttpMethod.Post, $"/engagement/surveys/{id}/answers", Answers(2, "Too much paper"));
        await c.Hr.Ok(HttpMethod.Post, $"/engagement/surveys/{id}/close");
        api.Model.Answer = (_, _) => new TextContent(JsonSerializer.Serialize(new { Themes = new[] { new { Name = "Paper", About = "Many find there is too much.", Idea = "Use the system." } } }));
        var draft = await c.Hr.Send(HttpMethod.Post, $"/engagement/surveys/{id}/draft-summary");
        Assert.Equal(200, draft.Status);
        Assert.Contains("Too much paper", api.Model.SeenText);
        Assert.DoesNotContain(c.Officer.ToString(), api.Model.SeenText);
        Assert.Null((await c.Hr.Get($"/engagement/surveys/{id}/results"))["summary"]);
        await c.Hr.Ok(HttpMethod.Put, $"/engagement/surveys/{id}/summary", draft.Body);
        Assert.Equal("Paper", (string)(await c.Hr.Get($"/engagement/surveys/{id}/results"))["summary"]!["themes"]![0]!["name"]!);
        api.Model.Answer = (_, _) => new TextContent(JsonSerializer.Serialize(new { Questions = new[] { new { Kind = "Scale", Text = "The canteen is good.", TextBn = "ক্যানটিন ভালো।", Theme = "Wellbeing" } } }));
        Assert.Equal("Scale", (string)(await c.Hr.Post("/engagement/surveys/draft-questions", new { about = "Canteen" })).Body![0]!["kind"]!);
    }

    [Fact]
    public async Task Thanks_reach_the_colleague_and_private_ones_stay_between_them()
    {
        var c = await Company.Create(api);
        await Account(c, UserOf(c.Officer), c.Officer);
        await Account(c, UserOf(c.Manager), c.Manager);
        var (from, to, boss) = (Me(c, c.OtherManager), Me(c, c.Officer), Me(c, c.Manager));
        object Thanks(bool open, string text, params Guid[] people) => new { employmentIds = people, valueCode = "TEAM", text, isPublic = open };
        await from.Refused("recognition.people", "/engagement/recognitions", Thanks(true, "x", c.OtherManager));
        await from.Refused("recognition.value", "/engagement/recognitions", new { employmentIds = new[] { c.Officer }, valueCode = "NOPE", text = "x" });
        var mark = Guid.NewGuid().ToString();
        var open = await from.Create("/engagement/recognitions", Thanks(true, "Open " + mark, c.Officer));
        var quiet = await from.Create("/engagement/recognitions", Thanks(false, "Quiet " + mark, c.Officer));
        Assert.Contains("Recognised", await News(to));
        Assert.Contains("TeamRecognised", await News(boss));
        var stranger = await Company.Create(api);
        Assert.Contains("Quiet " + mark, (await boss.Get("/engagement/recognitions")).ToJsonString());
        var seen = (await Me(stranger, stranger.Officer).Get("/engagement/recognitions")).ToJsonString();
        Assert.Contains("Open " + mark, seen);
        Assert.DoesNotContain("Quiet " + mark, seen);
        Assert.Equal(404, (await Me(stranger, stranger.Officer).Post($"/engagement/recognitions/{quiet}/applause", new { })).Status);
        await to.Ok(HttpMethod.Post, $"/engagement/recognitions/{open}/applause");
        Assert.Contains((await to.Get("/engagement/recognitions?mine=true"))["items"]!.AsArray(), r => (Guid)r!["id"]! == open && (int)r["applause"]! == 1 && (bool)r["haveApplauded"]!);
        Assert.Equal(403, (await to.Post($"/engagement/recognitions/{open}/remove", new { why = "No" })).Status);
        await c.Hr.Refused("text.required", $"/engagement/recognitions/{open}/remove", new { });
        await c.Hr.Ok(HttpMethod.Post, $"/engagement/recognitions/{open}/remove", new { why = "Not suitable" });
        Assert.DoesNotContain("Open " + mark, (await to.Get("/engagement/recognitions")).ToJsonString());
        for (var i = 2; i < 10; i++)
            await from.Create("/engagement/recognitions", Thanks(false, "x", c.Officer));
        await from.Refused("recognition.limit", "/engagement/recognitions", Thanks(false, "x", c.Officer));
    }

    [Fact]
    public async Task Seats_of_an_event_go_round()
    {
        var c = await Company.Create(api);
        await Account(c, UserOf(c.Manager), c.Manager);
        await Account(c, UserOf(c.Officer), c.Officer);
        object Event(int? seats, string starts = "2026-12-30T10:00:00", string place = "Hall") => new
        {
            title = "Town hall", place, starts, ends = starts.Replace("T10", "T12"), seats, audience = new { employmentIds = new[] { c.Officer, c.Manager, c.OtherManager } },
        };
        await c.Hr.Refused("event.past", "/engagement/events", Event(1, "2026-12-27T10:00:00"));
        var id = await c.Hr.Create("/engagement/events", Event(1));
        var (officer, manager) = (Me(c, c.Officer), Me(c, c.Manager));
        async Task<string> Answer(Caller who, bool comes) => (string)(await who.Post($"/engagement/events/{id}/answer", new { comes })).Body!["coming"]!;
        Assert.Contains("EventNew", await News(officer));
        Assert.Equal(("Yes", "Yes", "Waiting"), (await Answer(officer, true), await Answer(officer, true), await Answer(manager, true)));
        Assert.Equal("No", await Answer(officer, false));
        Assert.Contains("EventSeat", await News(manager));
        Assert.Equal("Waiting", await Answer(officer, true));
        await c.Hr.Ok(HttpMethod.Put, $"/engagement/events/{id}", Event(2, place: "Roof"));
        Assert.Contains("EventChanged", await News(manager));
        Assert.Equal("Yes", (string)(await officer.Get($"/engagement/events/{id}"))["mine"]!);
        var stranger = await Company.Create(api);
        Assert.Equal(404, await Me(stranger, stranger.Officer).Status($"/engagement/events/{id}"));
        Assert.Null((await officer.Get($"/engagement/events/{id}"))["people"]);
        await c.Hr.Refused("event.not_begun", $"/engagement/events/{id}/present", new { });

        api.Later = TimeSpan.FromDays(2.5);
        await api.RunDueWork();
        await api.RunDueWork();
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(await News(manager), "EventSoon"));
        api.Later = TimeSpan.FromDays(3);
        await officer.Refused("event.over", $"/engagement/events/{id}/answer", new { comes = false });
        await c.Hr.Ok(HttpMethod.Post, $"/engagement/events/{id}/present", new { employmentIds = new[] { c.Manager, c.OtherManager } });
        Assert.Equal(2, (int)(await c.Hr.Get($"/engagement/events/{id}"))["came"]!);
        await c.Hr.File($"/engagement/events/{id}/people.xlsx");
        await c.Hr.Refused("event.over", $"/engagement/events/{id}/cancel", new { why = "Rain" });
    }

    [Fact]
    public async Task A_suggestion_without_a_name_leaves_no_trace()
    {
        var c = await Company.Create(api);
        await Account(c, UserOf(c.Officer), c.Officer);
        var (me, other) = (Me(c, c.Officer), Me(c, c.Manager));
        object Idea(string title, bool anonymous) => new { subjectCode = "SAVING", title, text = "Turn off the lights.", isAnonymous = anonymous };
        var (named, hidden) = (await me.Create("/engagement/suggestions", Idea("Lights", false)), await me.Create("/engagement/suggestions", Idea("Heating", true)));
        await using var services = api.ServicesOf(c.Tenant);
        var logs = services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>().AuditLogs;
        Assert.True(await logs.AnyAsync(l => l.EntityId == named && l.UserId == UserOf(c.Officer)));
        Assert.False(await logs.AnyAsync(l => l.EntityId == hidden));

        Assert.DoesNotContain(named.ToString(), (await other.Get("/engagement/suggestions")).ToJsonString());
        await c.Hr.Refused("suggestion.answer", $"/engagement/suggestions/{named}", new { state = "Declined", isPublished = true }, HttpMethod.Put);
        foreach (var id in new[] { named, hidden })
            await c.Hr.Ok(HttpMethod.Put, $"/engagement/suggestions/{id}", new { state = "Planned", answer = "We begin in May.", isPublished = true });
        Assert.True(await logs.AnyAsync(l => l.EntityId == hidden && l.UserId == "hr1")); // what HR does is kept
        Assert.Contains("SuggestionAnswered", await News(me));
        await other.Ok(HttpMethod.Post, $"/engagement/suggestions/{hidden}/vote");
        var shown = (await other.Get("/engagement/suggestions?popular=true"))["items"]!.AsArray();
        Assert.Contains(shown, s => (Guid)s!["id"]! == hidden && s["author"] is null && (int)s["votes"]! == 1);
        Assert.Equal(403, (await other.Send(HttpMethod.Put, $"/engagement/suggestions/{named}", new { state = "Done", answer = "x", isPublished = true })).Status);

        // The company does something about it.
        var action = await c.Hr.Create("/engagement/actions", new { source = "Suggestion", sourceId = named, title = "New switches", theme = "Work", ownerId = c.Officer, due = "2026-12-29", isPublic = true });
        Assert.Contains("ActionGiven", await News(me));
        Assert.Equal(403, (await other.Post($"/engagement/actions/{action}/progress", new { percent = 10, state = "Open" })).Status);
        await me.Ok(HttpMethod.Post, $"/engagement/actions/{action}/progress", new { percent = 40, state = "Open", note = "Ordered" });
        Assert.DoesNotContain("Ordered", (await other.Get("/engagement/actions")).ToJsonString());
        api.Later = TimeSpan.FromDays(4);
        await api.RunDueWork();
        Assert.Contains("ActionLate", await News(me));
        await me.Refused("action.progress", $"/engagement/actions/{action}/progress", new { percent = 40, state = "Dropped" });
        await me.Ok(HttpMethod.Post, $"/engagement/actions/{action}/progress", new { percent = 40, state = "Done" });
        await c.Hr.Refused("action.closed", $"/engagement/actions/{action}/progress", new { percent = 1, state = "Open" });
        Assert.Contains((await other.Get("/engagement/actions?finished=true")).AsArray(), a => (Guid)a!["id"]! == action && (int)a["percent"]! == 100);
    }

    private static object Grievance(bool anonymous = false, params Guid[] about) => new { kindCode = "CONDUCT", severity = "High", subject = "Shouting", text = "He shouts every day.", about, isAnonymous = anonymous };

    [Fact]
    public async Task A_grievance_is_read_only_by_those_who_look_into_it()
    {
        var c = await Company.Create(api);
        await Account(c, UserOf(c.Officer), c.Officer);
        await Account(c, UserOf(c.OtherManager), c.OtherManager, Roles.Cases);
        await Account(c, UserOf(c.Manager), c.Manager, Roles.Cases);
        var (me, handler, accused) = (Me(c, c.Officer), Me(c, c.OtherManager, Roles.Cases), Me(c, c.Manager, Roles.Cases));
        await me.Refused("case.about", "/engagement/cases", Grievance(false, c.Officer));
        var id = await me.Create("/engagement/cases", Grievance(false, c.Manager));

        // Neither HR nor the one it is about, although they look into other cases.
        foreach (var stranger in new[] { c.Hr, accused, c.Api.As(c.Tenant, "top", null, Roles.Management), Me(c, c.OtherManager) })
        {
            Assert.Equal(404, await stranger.Status($"/engagement/cases/{id}"));
            Assert.DoesNotContain(id.ToString(), (await stranger.Get("/engagement/cases")).ToJsonString());
        }
        Assert.DoesNotContain("CaseNew", await News(accused));
        Assert.Contains("CaseNew", await News(handler));
        Assert.DoesNotContain("Shouting", await News(handler));

        var shown = await handler.Get($"/engagement/cases/{id}");
        Assert.Equal(("He shouts every day.", "Officer"), ((string)shown["text"]!, (string)shown["raisedBy"]!));
        Assert.DoesNotContain(UserOf(c.Manager), shown["handlers"]!.ToJsonString());
        await handler.Refused("case.handler", $"/engagement/cases/{id}", new { handlerUserId = UserOf(c.Manager) }, HttpMethod.Put);
        await handler.Ok(HttpMethod.Put, $"/engagement/cases/{id}", new { handlerUserId = UserOf(c.OtherManager), state = "Investigating", severity = "Urgent" });
        await handler.Ok(HttpMethod.Post, $"/engagement/cases/{id}/messages", new { text = "Speak to witnesses", isNote = true });
        await handler.Ok(HttpMethod.Post, $"/engagement/cases/{id}/messages", new { text = "When was it?" });
        var mine = (await me.Get($"/engagement/cases/{id}")).ToJsonString();
        Assert.Contains("When was it?", mine);
        Assert.DoesNotContain("witnesses", mine);
        Assert.DoesNotContain("Opened", mine);

        await handler.Refused("case.finding", $"/engagement/cases/{id}", new { state = "Resolved" }, HttpMethod.Put);
        await handler.Ok(HttpMethod.Put, $"/engagement/cases/{id}", new { state = "Resolved", finding = "Upheld", outcome = "We spoke to him." });
        await handler.Refused("case.over", $"/engagement/cases/{id}", new { severity = "Normal" }, HttpMethod.Put);
        Assert.Equal(403, (await handler.Post($"/engagement/cases/{id}/decide", new { to = "Closed" })).Status);
        await me.Refused("text.required", $"/engagement/cases/{id}/decide", new { to = "Investigating" });
        await me.Ok(HttpMethod.Post, $"/engagement/cases/{id}/decide", new { to = "Investigating", why = "It goes on." });
        await handler.Ok(HttpMethod.Put, $"/engagement/cases/{id}", new { state = "Resolved", finding = "Settled", outcome = "He moves to another team." });
        api.Later = TimeSpan.FromDays(16);
        await api.RunDueWork();
        Assert.Equal("Closed", (string)(await me.Get($"/engagement/cases/{id}"))["state"]!);
        await me.Refused("case.over", $"/engagement/cases/{id}/messages", new { text = "?" });

        await using var services = api.ServicesOf(c.Tenant);
        var logs = services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>().AuditLogs;
        Assert.True(await logs.AnyAsync(l => l.EntityId == id));
        Assert.False(await logs.AnyAsync(l => l.Changes.Contains("shouts") || l.Changes.Contains("another team")));
    }

    [Fact]
    public async Task A_grievance_without_a_name_is_followed_with_a_key()
    {
        var c = await Company.Create(api);
        await Account(c, "head" + c.Officer, null, Roles.HrHead);
        var (me, head) = (Me(c, c.Officer), c.Api.As(c.Tenant, "head" + c.Officer, null, Roles.HrHead));
        var (status, raised) = await me.Post("/engagement/cases", Grievance(true));
        Assert.Equal(201, status);
        Assert.Null(raised!["id"]);
        var (key, number) = ((string)raised["key"]!, (string)raised["number"]!);
        Assert.DoesNotContain(number, (await me.Get("/engagement/cases")).ToJsonString());
        await me.Refused("case.key", "/engagement/cases/by-key", new { key = "WRONG" });
        var shown = (await me.Post("/engagement/cases/by-key", new { key = $"{key[..4]}-{key[4..].ToLowerInvariant()}" })).Body!;
        var id = (Guid)shown["id"]!;
        await me.Ok(HttpMethod.Post, $"/engagement/cases/{id}/messages", new { text = "It was on Monday.", key });
        using (var form = new MultipartFormDataContent())
        {
            var content = new ByteArrayContent(Encoding.UTF8.GetBytes("What I heard"));
            content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
            form.Add(content, "file", "note.txt");
            form.Add(new StringContent(key), "key");
            Assert.Equal(200, (await me.SendContent(HttpMethod.Post, $"/engagement/cases/{id}/files", form)).Status);
        }
        var forHead = await head.Get($"/engagement/cases/{id}");
        Assert.True((bool)forHead["isAnonymous"]! && forHead["raisedBy"] is null);
        var entries = forHead["entries"]!.AsArray();
        Assert.All(entries.Where(e => (bool)e!["isFromRaiser"]!), e => Assert.True((string)e!["byName"]! == "" && ((string)e["at"]!).EndsWith("T00:00:00")));
        Assert.Contains(entries, e => (string?)e!["fileName"] == "note.txt");
        Assert.Contains(entries, e => (string)e!["kind"]! == "Opened");

        await using var services = api.ServicesOf(c.Tenant);
        var db = services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>();
        await me.Ok(HttpMethod.Post, $"/engagement/cases/{id}/decide", new { to = "Withdrawn", key });
        Assert.False(await db.AuditLogs.AnyAsync(l => l.EntityId == id));
        Assert.False(await db.AuditLogs.AnyAsync(l => l.UserId == UserOf(c.Officer)));
        Assert.Equal("Withdrawn", (string)(await head.Get($"/engagement/cases/{id}"))["state"]!);
        // The key opens its own case and no other.
        var other = await me.Create("/engagement/cases", Grievance());
        Assert.Equal(404, (await Me(c, c.Manager).Post($"/engagement/cases/{other}/messages", new { text = "x", key })).Status);
    }

    [Fact]
    public async Task A_grievance_about_the_only_handler_goes_to_the_management()
    {
        var c = await Company.Create(api, "gamma");
        await Account(c, UserOf(c.Manager), c.Manager, Roles.HrHead);
        await Me(c, c.Officer).Refused("case.no_handler", "/engagement/cases", Grievance(false, c.Manager));
        await Account(c, UserOf(c.OtherManager), c.OtherManager, Roles.Management);
        var id = await Me(c, c.Officer).Create("/engagement/cases", Grievance(false, c.Manager));
        Assert.Equal(404, await Me(c, c.Manager, Roles.HrHead).Status($"/engagement/cases/{id}"));
        var top = Me(c, c.OtherManager, Roles.Management);
        Assert.Equal(200, await top.Status($"/engagement/cases/{id}"));
        api.Later = TimeSpan.FromDays(31);
        await api.RunDueWork();
        Assert.Contains("CaseLate", await News(top));
        var usual = await Me(c, c.Officer).Create("/engagement/cases", Grievance());
        Assert.Equal(404, await top.Status($"/engagement/cases/{usual}"));
    }

    [Fact]
    public async Task The_assistant_reads_numbers_of_groups_and_fills_in_forms()
    {
        var c = await Company.Create(api);
        async Task<JsonNode> Ask(Caller who) => (await who.Post("/assistant/questions", new { question = "?" })).Body!;
        var id = await Released(c, Survey([c.Officer, c.Manager], anonymous: false));
        await Me(c, c.Officer).Ok(HttpMethod.Post, $"/engagement/surveys/{id}/answers", Answers(1));
        await c.Hr.Ok(HttpMethod.Post, $"/engagement/surveys/{id}/close");
        api.Model.UseTool("get_survey_results");
        Assert.True((bool)(await Ask(Me(c, c.Officer)))["tools"]![0]!["refused"]!);
        var hr = c.Api.As(c.Tenant, "hr" + c.Officer, null, Roles.HrAdmin);
        // One answer is too little, also in a survey with names.
        var latest = JsonNode.Parse((string)(await Ask(hr))["answer"]!)![0]!;
        Assert.True((bool)latest["tooFewToShow"]! && latest["percentFavourable"] is null);
        api.Model.UseTool("get_my_engagement");
        Assert.Contains("surveysToAnswer", (string)(await Ask(Me(c, c.Officer)))["answer"]!);
        var number = (string)(await c.Hr.Get($"/employees/{c.Manager}"))["employeeNo"]!;
        api.Model.UseTool("prepare_recognition", new() { ["colleague"] = number, ["text"] = "Helped me & my team", ["value"] = "honesty" });
        var form = (await Ask(Me(c, c.Officer)))["forms"]![0]!;
        Assert.Equal($"/engagement?tab=recognition&to={c.Manager}&name=Manager&text=Helped%20me%20%26%20my%20team&value=INTEGRITY", (string)form["link"]!);
    }

    [Fact]
    public async Task HR_sets_the_rules()
    {
        var c = await Company.Create(api, "gamma");
        var settings = await c.Hr.Get("/engagement/settings");
        settings["values"]!.AsArray().Add(new JsonObject { ["code"] = "", ["name"] = "Courage" });
        settings["anonymousCases"] = false;
        await c.Hr.Ok(HttpMethod.Put, "/engagement/settings", settings);
        await Me(c, c.Officer).Refused("case.name_needed", "/engagement/cases", Grievance(true));
        Assert.Contains("Courage", (await Me(c, c.Officer).Get("/engagement/recognitions"))["values"]!.ToJsonString());
        settings["minimumGroup"] = 1;
        await c.Hr.Refused("engagement.settings", "/engagement/settings", settings, HttpMethod.Put);
        Assert.Equal(403, await Me(c, c.Officer).Status("/engagement/settings"));
    }
}
