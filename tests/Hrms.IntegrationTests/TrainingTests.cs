using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hrms.Platform;
using Microsoft.Extensions.AI;

namespace Hrms.IntegrationTests;

/// <summary>It is 27 December 2026, noon in Dhaka.</summary>
public class TrainingTests(Api api) : IClassFixture<Api>, IAsyncLifetime
{
    public Task InitializeAsync() { api.Later = default; return Task.CompletedTask; }
    public Task DisposeAsync() => InitializeAsync();

    private static Caller Trainer(Company c) => c.Api.As(c.Tenant, "trainer", null, Roles.Training);
    private static Caller Me(Company c) => c.Api.As(c.Tenant, "officer" + c.Officer, c.Officer);

    /// <summary>News goes to accounts, so these two get one.</summary>
    private static async Task Accounts(Company c)
    {
        foreach (var (name, employment) in new[] { ("officer" + c.Officer, c.Officer), ("boss" + c.Manager, c.Manager) })
            await c.Api.As(c.Tenant, "admin", null, Roles.Administrator).Create("/accounts", new { userName = name, displayName = "x", employmentId = employment, roles = Array.Empty<string>() });
    }

    private static object People(params Guid[] ids) => new { employmentIds = ids };

    private static object Data(string title, bool open = false, bool certificate = false, bool release = false, int? months = null, Guid[]? needs = null) => new
    {
        title, category = "Safety", minutes = 30, isMandatory = true, isOpen = open, givesCertificate = certificate, mustRelease = release, validMonths = months, needs = needs ?? [], skills = Array.Empty<Guid>(),
    };

    private static object Content(string from = "2026-12-27", bool repeat = false, params object[] items) => new
    {
        effectiveFrom = from, mustRepeat = repeat, sections = new[] { new { id = Guid.NewGuid(), title = "Part 1", items } },
    };

    private static object Text(Guid id, int seconds = 0) => new { id, title = "Read this", kind = "Text", text = "Wear a helmet. " + new string('x', 250), seconds };

    private static async Task<Guid> Publish(Company c, Guid course, object content)
    {
        var version = await Trainer(c).Create($"/training/courses/{course}/versions", new { });
        await c.Approve(await Trainer(c).Create($"/training/versions/{version}/submit", content, "requestId"));
        return version;
    }

    /// <summary>A published training with one text.</summary>
    private static async Task<(Guid Course, Guid Item)> Course(Company c, object data)
    {
        var (course, item) = (await Trainer(c).Create("/training/courses", new { code = Guid.NewGuid().ToString("N")[..8], data }), Guid.NewGuid());
        await Publish(c, course, Content(items: Text(item)));
        return (course, item);
    }

    private static async Task<JsonNode> Mine(Caller who, Guid course) => (await who.Get("/training/mine")).AsArray().First(e => (Guid)e!["courseId"]! == course)!;

    private static Task Finish(Caller who, JsonNode enrolment, Guid item) => who.Ok(HttpMethod.Post, $"/training/learn/{enrolment["id"]}/items/{item}", new { seconds = 0, place = 0, isDone = true });

    private static async Task<(int Status, JsonNode? Body)> Upload(Caller who, string path, string name, byte[] content)
    {
        var part = new ByteArrayContent(content);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return await who.SendContent(HttpMethod.Post, path, new MultipartFormDataContent { { part, "file", name } });
    }

    [Fact]
    public async Task A_class_has_seats_a_waiting_list_and_finishes_the_training_for_who_came()
    {
        var c = await Company.Create(api);
        await Accounts(c);
        var (trainer, me, other) = (Trainer(c), Me(c), c.Boss);
        var (course, _) = await Course(c, Data("First aid", certificate: true));
        await trainer.Ok(HttpMethod.Post, "/training/assignments", new { courseId = course, audience = People(c.Officer, c.Manager) });
        object Class(string starts = "2026-12-29T10:00", string ends = "2026-12-29T12:00", int? seats = 1) => new { starts, ends, place = "Room 2", link = "https://meet.example.com/1", trainer = "Dr. Rahman", seats };
        Assert.Equal(403, (await me.Post($"/training/courses/{course}/classes", Class())).Status);
        await trainer.Refused("class.data", $"/training/courses/{course}/classes", Class(ends: "2026-12-29T09:00"));
        await trainer.Refused("class.over", $"/training/courses/{course}/classes", Class("2026-12-27T08:00", "2026-12-27T13:00"));
        var session = await trainer.Create($"/training/courses/{course}/classes", Class());
        Assert.Contains("ClassNew", (await me.Get("/notifications")).ToJsonString());

        async Task<string> Seat(Caller who, bool comes = true, Guid? where = null) => (string)(await who.Post($"/training/classes/{where ?? session}/seat", new { comes })).Body!["state"]!;
        var mine = $"/training/learn/{(await Mine(me, course))["id"]}/classes";
        Assert.Null((await me.Get(mine))[0]!["link"]);
        Assert.Equal(("Yes", "Waiting"), (await Seat(me), await Seat(other)));
        Assert.Equal("https://meet.example.com/1", (string)(await me.Get(mine))[0]!["link"]!);
        await c.NewBoss.Refused("class.not_meant", $"/training/classes/{session}/seat", new { comes = true });
        var same = await trainer.Create($"/training/courses/{course}/classes", Class("2026-12-29T11:00", "2026-12-29T13:00"));
        await me.Refused("class.overlap", $"/training/classes/{same}/seat", new { comes = true });

        // The one who waits moves up, and more seats let the first one in again.
        Assert.Equal("No", await Seat(me, false));
        Assert.Contains("ClassSeat", (await other.Get("/notifications")).ToJsonString());
        Assert.Equal("Waiting", await Seat(me));
        await trainer.Ok(HttpMethod.Put, $"/training/classes/{session}", Class(seats: 2));
        Assert.Equal("Yes", (string)(await me.Get(mine))[0]!["mine"]!);

        await trainer.Refused("class.not_begun", $"/training/classes/{session}/present", new { employmentIds = new[] { c.Officer } });
        api.Later = TimeSpan.FromHours(30);
        await api.RunDueWork();
        await api.RunDueWork();
        Assert.Single(System.Text.RegularExpressions.Regex.Matches((await me.Get("/notifications")).ToJsonString(), "ClassSoon"));
        api.Later = TimeSpan.FromHours(49);
        await trainer.Ok(HttpMethod.Post, $"/training/classes/{session}/present", new { employmentIds = new[] { c.Officer, c.OtherManager } });
        Assert.Equal(("Done", "Valid"), ((string)(await Mine(me, course))["state"]!, (string)(await Mine(me, course))["certificate"]!));
        Assert.Equal("Open", (string)(await Mine(other, course))["state"]!);
        await trainer.Refused("class.noted", $"/training/classes/{session}/present", new { employmentIds = Array.Empty<Guid>() });
        var row = (await trainer.Get($"/training/courses/{course}/classes")).AsArray().Single(x => (Guid)x!["id"]! == session)!;
        Assert.Equal(2, row["people"]!.AsArray().Count); // somebody without this training is not noted
    }

    private static byte[] Zip(params (string Path, string Text)[] files)
    {
        using var memory = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(memory, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            foreach (var (path, text) in files)
            {
                using var stream = zip.CreateEntry(path).Open();
                stream.Write(Encoding.UTF8.GetBytes(text));
            }
        }
        return memory.ToArray();
    }

    private const string Manifest = """
        <?xml version="1.0"?><manifest identifier="m" xmlns="http://www.imsproject.org/xsd/imscp_rootv1p1p2" xmlns:adlcp="http://www.adlnet.org/xsd/adlcp_rootv1p2">
        <metadata><schema>ADL SCORM</schema><schemaversion>1.2</schemaversion></metadata>
        <organizations default="o"><organization identifier="o"><title>Ladder safety</title>
        <item identifier="i1" identifierref="r1"><title>Part one</title></item><item identifier="i2" identifierref="r2" parameters="?p=2"><title>Part two</title></item></organization></organizations>
        <resources><resource identifier="r1" type="webcontent" adlcp:scormtype="sco" href="one/index.html"/><resource identifier="r2" type="webcontent" adlcp:scormtype="sco" href="two.html"/></resources></manifest>
        """;

    [Fact]
    public async Task A_question_holds_the_learner_and_a_scorm_package_reports_its_own_end()
    {
        var c = await Company.Create(api);
        var (trainer, me) = (Trainer(c), Me(c));
        Assert.Equal("training.package", (string)(await Upload(trainer, "/training/packages", "x.zip", Zip(("readme.txt", "x")))).Body!["code"]!);
        Assert.Equal("training.package", (string)(await Upload(trainer, "/training/packages", "x.zip", Zip(("imsmanifest.xml", Manifest), ("one/index.html", "x")))).Body!["code"]!); // part two is missing
        Assert.Equal(403, (await Upload(me, "/training/packages", "x.zip", Zip(("imsmanifest.xml", Manifest)))).Status);
        var good = Zip(("imsmanifest.xml", Manifest), ("one/index.html", "<html><head><title>1</title></head><body>Climb</body></html>"), ("one/pic.svg", "<svg/>"), ("two.html", "<p>End</p>"), ("../evil.html", "x"));
        var package = (Guid)(await Upload(trainer, "/training/packages", "ladder.zip", good)).Body!["id"]!;
        Assert.Equal(404, await trainer.Status($"/training/files/{package}"));

        var (ask, scorm) = (Guid.NewGuid(), Guid.NewGuid());
        object Ask(int[] right) => new { id = ask, title = "Check", kind = "Question", text = "What do you wear?", options = new[] { "A cap", "A helmet", "Gloves" }, right, why = "Things fall.", seconds = 0 };
        var play = new { id = scorm, title = "Ladder", kind = "Package", fileId = package, seconds = 0 };
        var course = await trainer.Create("/training/courses", new { code = Guid.NewGuid().ToString("N")[..8], data = Data("Ladder", open: true) });
        var version = await trainer.Create($"/training/courses/{course}/versions", new { });
        await trainer.Refused("training.items", $"/training/versions/{version}", Content(items: Ask([])), HttpMethod.Put);
        await trainer.Refused("training.items", $"/training/versions/{version}", Content(items: Ask([7])), HttpMethod.Put);
        await c.Approve(await trainer.Create($"/training/versions/{version}/submit", Content(items: [Ask([1, 2]), play]), "requestId"));
        await me.Ok(HttpMethod.Post, $"/training/catalogue/{course}/start");
        var path = $"/training/learn/{(await Mine(me, course))["id"]}";

        async Task<JsonNode> Item(int n) => (await me.Get(path))["sections"]![0]!["items"]![n]!;
        var question = await Item(0);
        Assert.Equal((2, null, null), ((int)question["answersWanted"]!, question["right"], question["why"]));
        object Answer(params int[] picked) => new { seconds = 0, place = 0, isDone = true, picked };
        await me.Refused("training.not_right", $"{path}/items/{ask}", Answer(1));
        await me.Ok(HttpMethod.Post, $"{path}/items/{ask}", Answer(2, 1));
        Assert.Equal("Things fall.", (string)(await Item(0))["why"]!);

        await me.Refused("training.package_open", $"{path}/items/{scorm}", Answer());
        var units = (await me.Get($"{path}/items/{scorm}/package"))["units"]!.AsArray();
        Assert.Equal(["Part one", "Part two"], units.Select(u => (string)u!["title"]!));
        Assert.EndsWith("/two.html?p=2", (string)units[1]!["url"]!);
        var outside = api.CreateClient();
        var page = await outside.GetAsync((string)units[0]!["url"]!);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("<head><script>", html);
        Assert.Contains("API_1484_11", html);
        Assert.StartsWith("sandbox allow-scripts", page.Headers.GetValues("Content-Security-Policy").Single());
        var start = ((string)units[0]!["url"]!)[..^"index.html".Length];
        Assert.Equal("<svg/>", await outside.GetStringAsync(start + "pic.svg"));
        Assert.Equal(404, (int)(await outside.GetAsync(start + "none.html")).StatusCode);
        Assert.Equal(404, (int)(await outside.GetAsync("/api/v1/public-training/alpha/package/forged/two.html")).StatusCode);

        object Says(string unit, string status) => new { unitId = unit, data = new Dictionary<string, string> { ["cmi.core.lesson_status"] = status, ["cmi.core.score.raw"] = "85", ["cmi.suspend_data"] = "</script>page 3" } };
        await me.Ok(HttpMethod.Post, $"{path}/items/{scorm}/package", Says("i1", "completed"));
        await me.Refused("training.package_open", $"{path}/items/{scorm}", Answer());
        await me.Refused("training.package_state", $"{path}/items/{scorm}/package", Says("i9", "completed"));
        Assert.Equal(404, (await c.Boss.Post($"{path}/items/{scorm}/package", Says("i2", "completed"))).Status);
        html = await outside.GetStringAsync((string)units[0]!["url"]!);
        Assert.Contains("page 3", html); // goes on where it was
        Assert.DoesNotContain("</script>page", html);
        await me.Ok(HttpMethod.Post, $"{path}/items/{scorm}/package", Says("i2", "passed"));
        await me.Ok(HttpMethod.Post, $"{path}/items/{scorm}", Answer());
        Assert.Equal("Done", (string)(await Mine(me, course))["state"]!);
    }

    [Fact]
    public async Task A_harmful_file_is_not_taken_and_without_an_answer_of_the_scanner_none_is()
    {
        var c = await Company.Create(api);
        api.Scanner.IsOn = true;
        try
        {
            async Task<string?> Code(string text) => (string?)(await Upload(Trainer(c), "/training/files", "a.txt", Encoding.UTF8.GetBytes(text))).Body!["code"];
            Assert.Null(await Code("Wear a helmet."));
            Assert.Equal("upload.virus", await Code("EICAR"));
            Assert.Equal("upload.not_scanned", await Code("TOO LONG"));
        }
        finally
        {
            api.Scanner.IsOn = false;
        }
    }

    [Fact]
    public async Task Content_is_approved_given_learnt_and_certified()
    {
        var c = await Company.Create(api);
        await Accounts(c);
        var (trainer, me) = (Trainer(c), Me(c));
        Assert.Equal(403, (await me.Post("/training/courses", new { code = "X", data = Data("X") })).Status);
        Assert.Equal(403, await me.Status("/training/setup"));
        var course = await trainer.Create("/training/courses", new { code = "FIRE" + c.Officer.ToString()[..6], data = Data("Fire", certificate: true, months: 12) });
        await trainer.Refused("training.not_published", "/training/assignments", new { courseId = course, audience = People(c.Officer) });
        var (item, version) = (Guid.NewGuid(), await trainer.Create($"/training/courses/{course}/versions", new { }));
        await trainer.Refused("training.empty", $"/training/versions/{version}/submit", Content());
        await trainer.Refused("training.items", $"/training/versions/{version}", Content(items: new { id = item, title = "Link", kind = "Link", url = "javascript:alert(1)", seconds = 0 }), HttpMethod.Put);
        var request = await trainer.Create($"/training/versions/{version}/submit", Content(items: Text(item, 30)), "requestId");
        Assert.Equal(409, (await trainer.Send(HttpMethod.Put, $"/training/versions/{version}", Content(items: Text(item)))).Status);
        await c.Approve(request);
        Assert.Equal(409, (await trainer.Send(HttpMethod.Put, $"/training/versions/{version}", Content(items: Text(item)))).Status);

        await trainer.Refused("training.audience", "/training/assignments", new { courseId = course, audience = new { everyone = false } });
        var (_, given) = await trainer.Post("/training/assignments", new { courseId = course, audience = People(c.Officer), dueDays = 10 });
        Assert.Equal(1, (int)given!["people"]!);
        var mine = await Mine(me, course);
        Assert.Equal(("2027-01-06", 0), ((string)mine["due"]!, (int)mine["percent"]!));
        Assert.Contains("TrainingGiven", (await me.Get("/notifications")).ToJsonString());

        // It takes thirty seconds, and nobody can claim them.
        var path = $"/training/learn/{mine["id"]}/items/{item}";
        Assert.Equal(404, (await c.Boss.Post(path, new { seconds = 0, place = 0, isDone = true })).Status);
        await me.Ok(HttpMethod.Post, path, new { seconds = 0, place = 0, isDone = false });
        await me.Refused("training.too_early", path, new { seconds = 500, place = 0, isDone = true });
        api.Later = TimeSpan.FromSeconds(31);
        await me.Ok(HttpMethod.Post, path, new { seconds = 31, place = 0, isDone = true });
        mine = await Mine(me, course);
        Assert.Equal(("Done", "2027-12-26", "Valid"), ((string)mine["state"]!, (string)mine["validUntil"]!, (string)mine["certificate"]!));

        // The paper is for the person, the manager and trainers. Whoever has the code sees initials, and no name.
        var certificate = await me.Get($"/training/certificates/{mine["certificateId"]}");
        Assert.Equal(404, await c.NewBoss.Status($"/training/certificates/{mine["certificateId"]}"));
        await c.Boss.Get($"/training/certificates/{mine["certificateId"]}");
        var open = api.CreateClient();
        var check = JsonNode.Parse(await open.GetStringAsync($"/api/v1/public-training/{c.Tenant}/certificates/{certificate["number"]}"))!;
        Assert.Equal(("O.", "Valid", "Fire"), ((string)check["holder"]!, (string)check["state"]!, (string)check["title"]!));
        Assert.DoesNotContain("Officer", check.ToJsonString());
        Assert.Equal(404, (int)(await open.GetAsync($"/api/v1/public-training/beta/certificates/{certificate["number"]}")).StatusCode);
        await trainer.Ok(HttpMethod.Post, $"/training/certificates/{mine["certificateId"]}/revoke", new { reason = "Wrong person" });
        Assert.Equal("Revoked", (string)JsonNode.Parse(await open.GetStringAsync($"/api/v1/public-training/{c.Tenant}/certificates/{certificate["number"]}"))!["state"]!);

        // What the learner thought, and what the manager sees at work.
        await me.Ok(HttpMethod.Post, $"/training/learn/{mine["id"]}/opinion", new { stars = 4 });
        Assert.Equal(404, (await c.NewBoss.Post($"/training/enrolments/{mine["id"]}/effect", new { stars = 5 })).Status);
        await c.Boss.Ok(HttpMethod.Post, $"/training/enrolments/{mine["id"]}/effect", new { stars = 5 });
        Assert.Equal(1, (int)(await c.Boss.Get($"/training/people?courseId={course}"))["total"]!);
        Assert.Equal(0, (int)(await c.NewBoss.Get($"/training/people?courseId={course}"))["total"]!);
        await trainer.File($"/training/people.xlsx?courseId={course}");
        var line = (await trainer.Get("/training/report"))["courses"]!.AsArray().Single(x => (Guid)x!["id"]! == course)!;
        Assert.Equal((1, 4m, 5m), ((int)line["done"]!, (decimal)line["stars"]!, (decimal)line["effect"]!));
    }

    [Fact]
    public async Task Rules_reach_who_joins_later_and_who_has_to_repeat()
    {
        var c = await Company.Create(api, "gamma");
        await Accounts(c);
        var (trainer, me) = (Trainer(c), Me(c));
        var (course, item) = await Course(c, Data("Yearly", certificate: true, months: 12));
        var unit = (Guid)(await c.Hr.Get("/organization/departments")).AsArray().Last()!["id"]!;
        var rule = await trainer.Create("/training/assignments", new { courseId = course, audience = new { unitIds = new[] { unit } }, dueDays = 30 });
        var joined = await c.Hr.Create("/employees", Company.Person("Late", c.OfficerSeat, c.Manager));
        var they = api.As(c.Tenant, "late" + joined, joined);
        Assert.Empty((await they.Get("/training/mine")).AsArray());
        await api.RunDueWork();
        await api.RunDueWork();
        Assert.Single((await they.Get("/training/mine")).AsArray());

        // A trainer takes it off somebody, and the rule does not bring it back.
        await trainer.Ok(HttpMethod.Put, $"/training/enrolments/{(await Mine(they, course))["id"]}", new { cancel = true });
        await api.RunDueWork();
        Assert.Empty((await they.Get("/training/mine")).AsArray());

        // New content that everybody has to know: whoever was finished begins again, once.
        await Finish(me, await Mine(me, course), item);
        await api.RunDueWork();
        Assert.Single((await me.Get("/training/mine")).AsArray());
        var next = Guid.NewGuid();
        await Publish(c, course, Content(repeat: true, items: Text(next)));
        var again = await Mine(me, course);
        Assert.Equal("NewVersion", (string)again["cause"]!);
        Assert.Equal(404, (await me.Post($"/training/learn/{again["id"]}/items/{item}", new { seconds = 0, place = 0, isDone = true })).Status);
        await Finish(me, again, next);

        // A small correction bothers nobody who is finished, and reaches who has not begun.
        await Publish(c, course, Content(repeat: false, items: Text(next)));
        Assert.Equal(2, (await me.Get("/training/mine")).AsArray().Count);
        var boss = await Mine(c.Boss, course);
        Assert.Equal(3, (int)(await c.Boss.Get($"/training/learn/{boss["id"]}"))["number"]!);

        // Before the year is over it is given again, and the late ones are reminded.
        api.Later = TimeSpan.FromDays(340);
        await api.RunDueWork();
        Assert.Equal(("Renewal", "2027-12-26"), ((string)(await Mine(me, course))["cause"]!, (string)(await Mine(me, course))["due"]!));
        Assert.Contains("TrainingLate", (await c.Boss.Get("/notifications")).ToJsonString());
        api.Later = TimeSpan.FromDays(370);
        await api.RunDueWork();
        Assert.Contains("TeamTrainingLate", (await c.Boss.Get("/notifications")).ToJsonString());
        await trainer.Ok(HttpMethod.Post, $"/training/assignments/{rule}/end", new { takeBack = true });
        Assert.DoesNotContain((await me.Get("/training/mine")).AsArray(), e => (string)e!["state"]! == "Open");
    }

    [Fact]
    public async Task A_path_opens_step_by_step_and_the_catalogue_is_free()
    {
        var c = await Company.Create(api);
        var (trainer, me) = (Trainer(c), Me(c));
        var ((first, one), (second, two), (free, _)) = (await Course(c, Data("One")), await Course(c, Data("Two", certificate: true, release: true)), await Course(c, Data("Free", open: true)));
        await trainer.Refused("training.path", "/training/paths", new { title = "P", courseIds = new[] { first } });
        var path = await trainer.Create("/training/paths", new { title = "New people", courseIds = new[] { first, second }, inOrder = true });
        await trainer.Ok(HttpMethod.Post, "/training/assignments", new { pathId = path, audience = People(c.Officer) });
        var later = await Mine(me, second);
        Assert.Equal("One", (string)later["after"]![0]!);
        Assert.Null((await me.Get($"/training/learn/{later["id"]}"))["sections"]![0]!["items"]![0]!["text"]);
        await me.Refused("training.needs", $"/training/learn/{later["id"]}/items/{two}", new { seconds = 0, place = 0, isDone = true });
        await Finish(me, await Mine(me, first), one);
        await Finish(me, later, two);

        // This certificate waits for a trainer.
        later = await Mine(me, second);
        Assert.Equal(("Done", "Waiting"), ((string)later["state"]!, (string)later["certificate"]!));
        Assert.Equal(404, await me.Status($"/training/certificates/{later["certificateId"]}"));
        await trainer.Ok(HttpMethod.Post, $"/training/certificates/{later["certificateId"]}/release");
        await me.Get($"/training/certificates/{later["certificateId"]}");

        Assert.Equal(404, (await me.Post($"/training/catalogue/{first}/start", new { })).Status);
        var chosen = (Guid)(await me.Post($"/training/catalogue/{free}/start", new { })).Body!["id"]!;
        Assert.Equal(chosen, (Guid)(await me.Post($"/training/catalogue/{free}/start", new { })).Body!["id"]!);
        // Two trainings cannot wait for each other.
        await trainer.Ok(HttpMethod.Put, $"/training/courses/{second}", Data("Two", needs: [first]));
        await trainer.Refused("training.circle", $"/training/courses/{first}", Data("One", needs: [second]), HttpMethod.Put);
    }

    [Fact]
    public async Task Files_are_kept_in_pieces_and_shown_only_to_who_learns()
    {
        var c = await Company.Create(api);
        var (trainer, me) = (Trainer(c), Me(c));
        Assert.Equal(422, (await Upload(trainer, "/training/files", "macro.docm", "PK\u0003\u0004"u8.ToArray())).Status);
        Assert.Equal(422, (await Upload(trainer, "/training/files", "film.mp4", "hello"u8.ToArray())).Status);
        Assert.Equal(403, (await Upload(me, "/training/files", "a.txt", "hello"u8.ToArray())).Status);
        var film = new byte[2_500_000];
        Random.Shared.NextBytes(film);
        "\0\0\0\u0018ftypmp42"u8.ToArray().CopyTo(film, 0);
        var file = (Guid)(await Upload(trainer, "/training/files", "film.mp4", film)).Body!["id"]!;
        var text = (Guid)(await Upload(trainer, "/training/files", "rules.txt", "Always lock the door."u8.ToArray())).Body!["id"]!;
        var course = await trainer.Create("/training/courses", new { code = "FILM" + c.Officer.ToString()[..6], data = Data("Film") });
        await Publish(c, course, Content(items: [new { id = Guid.NewGuid(), title = "Film", kind = "File", fileId = file, seconds = 60 }, new { id = Guid.NewGuid(), title = "Rules", kind = "File", fileId = text, seconds = 0 }]));
        Assert.Equal(404, await me.Status($"/training/files/{file}"));
        await trainer.Ok(HttpMethod.Post, "/training/assignments", new { courseId = course, audience = People(c.Officer) });
        Assert.Equal("Always lock the door.", (string)(await me.Get($"/training/files/{text}/preview"))["pages"]![0]!);

        // The player reads any part, with a proof that is good for this file alone.
        var url = (string)(await me.Post($"/training/files/{file}/ticket", new { })).Body!["url"]!;
        var open = api.CreateClient();
        open.DefaultRequestHeaders.Range = new RangeHeaderValue(1_048_570, 1_048_580);
        using var part = await open.GetAsync(url);
        Assert.Equal((206, "video/mp4"), ((int)part.StatusCode, part.Content.Headers.ContentType!.MediaType));
        Assert.Equal(film[1_048_570..1_048_581], await part.Content.ReadAsByteArrayAsync());
        Assert.Equal(film, await api.CreateClient().GetByteArrayAsync(url));
        Assert.Equal(404, (int)(await open.GetAsync(url[..^3] + "abc")).StatusCode);
        Assert.Equal(404, (int)(await open.GetAsync(url.Replace(c.Tenant, "gamma"))).StatusCode);
        Assert.Equal(404, (await me.Post($"/training/files/{text}/ticket", new { })).Status);

        api.Model.Answer = (_, _) => new TextContent(JsonSerializer.Serialize(new { about = "About doors.", points = new[] { "Lock it" } }));
        await trainer.Refused("training.no_text", $"/training/versions/{(await trainer.Get($"/training/courses/{course}"))["versions"]![0]!["id"]}/summary", new { });
    }

    private static object Question(Guid bank, string type, object? options = null, object? right = null, object? words = null, object? rows = null, int marks = 1) => new
    {
        bankId = bank, data = new { type, text = "Q " + type, options = options ?? Array.Empty<string>(), rows = rows ?? Array.Empty<string>(), right = right ?? Array.Empty<int[]>(), words = words ?? Array.Empty<string[]>(), marks, difficulty = "Easy", tags = Array.Empty<string>(), explanation = "SECRET-KEY" },
    };

    private static object Rules(int attempts = 2, int pass = 60, bool again = false, int wrong = 0, string show = "AfterPassing") => new
    {
        minutes = 30, passPercent = pass, attempts, wrongPercent = wrong, shuffleQuestions = true, shuffleOptions = true, showRight = show, waitHours = 0, learnAgain = again,
    };

    private static async Task<Guid> Exam(Company c, Guid? course, object rules, params Guid[] questions)
    {
        var exam = await Trainer(c).Create("/exams", new { code = Guid.NewGuid().ToString("N")[..8], data = new { title = "Exam", courseId = course, isRequired = true } });
        await Trainer(c).Refused("training.exam_not_published", "/exams/schedules", new { examId = exam, from = "2026-12-27T00:00:00" });
        var version = await Trainer(c).Create($"/exams/{exam}/versions", new { });
        await c.Approve(await Trainer(c).Create($"/exams/versions/{version}/submit", new { rules, sections = new[] { new { title = "All", questionIds = questions } } }, "requestId"));
        return exam;
    }

    /// <summary>Answers by the words of the options, because their places differ each time.</summary>
    private static object[] Answers(JsonNode attempt, string pick, string text = "Because it is safe") => attempt["sections"]!.AsArray().SelectMany(s => s!["questions"]!.AsArray()).Select(q => (string)q!["type"]! switch
    {
        "SingleChoice" => (object)new { of = (Guid)q["id"]!, picks = new[] { new[] { q["options"]!.AsArray().Select(o => (string)o!).ToList().IndexOf(pick) } } },
        _ => new { of = (Guid)q["id"]!, texts = new[] { text } },
    }).ToArray();

    [Fact]
    public async Task An_exam_opens_after_the_content_and_ends_in_a_certificate()
    {
        var c = await Company.Create(api);
        var (trainer, me) = (Trainer(c), Me(c));
        var (course, item) = await Course(c, Data("Exam", certificate: true));
        var bank = await trainer.Create("/exams/banks", new { name = "Bank " + c.Officer });
        await trainer.Refused("training.question", "/exams/questions", Question(bank, "SingleChoice", new[] { "a", "b" }));
        var choice = await trainer.Create("/exams/questions", Question(bank, "SingleChoice", new[] { "right", "wrong", "other" }, new[] { new[] { 0 } }));
        var essay = await trainer.Create("/exams/questions", Question(bank, "Paragraph", marks: 3));
        var exam = await Exam(c, course, Rules(), choice, essay);
        // The bank may change. The published exam does not.
        await trainer.Ok(HttpMethod.Put, $"/exams/questions/{choice}", Question(bank, "SingleChoice", new[] { "right", "wrong", "other" }, new[] { new[] { 1 } }));
        await trainer.Ok(HttpMethod.Post, "/training/assignments", new { courseId = course, audience = People(c.Officer) });
        Assert.Empty((await me.Get("/exams/mine")).AsArray());
        var schedule = await trainer.Create("/exams/schedules", new { examId = exam, from = "2026-12-27T00:00:00", to = "2026-12-29T18:00:00" });
        Assert.Equal("Content", (string)(await me.Get("/exams/mine"))[0]!["reason"]!);
        await me.Refused("training.exam_content", $"/exams/schedules/{schedule}/start", new { });
        await Finish(me, await Mine(me, course), item);
        Assert.Equal((true, "Open"), ((bool)(await Mine(me, course))["isLearnt"]!, (string)(await Mine(me, course))["state"]!));

        Assert.Equal(404, (await c.Boss.Post($"/exams/schedules/{schedule}/start", new { })).Status);
        var id = (Guid)(await me.Post($"/exams/schedules/{schedule}/start", new { })).Body!["id"]!;
        Assert.Equal(id, (Guid)(await me.Post($"/exams/schedules/{schedule}/start", new { })).Body!["id"]!);
        var attempt = await me.Get($"/exams/attempts/{id}");
        Assert.DoesNotContain("SECRET-KEY", attempt.ToJsonString());
        Assert.False(attempt.ToJsonString().Contains("\"right\":") || attempt.ToJsonString().Contains("explanation"));
        Assert.Equal(404, await c.Boss.Status($"/exams/attempts/{id}"));
        await me.Ok(HttpMethod.Put, $"/exams/attempts/{id}/answers", new { answers = Answers(attempt, "wrong") });
        await me.Refused("training.answers", $"/exams/attempts/{id}/answers", new { answers = new[] { new { of = Guid.NewGuid() } } }, HttpMethod.Put);
        await me.Ok(HttpMethod.Post, $"/exams/attempts/{id}/away");
        await me.Ok(HttpMethod.Post, $"/exams/attempts/{id}/submit", new { answers = Answers(attempt, "right") });
        Assert.Equal(409, (await me.Send(HttpMethod.Put, $"/exams/attempts/{id}/answers", new { answers = Answers(attempt, "right") })).Status);
        Assert.Equal("Marking", (string)(await me.Get("/exams/mine"))[0]!["reason"]!);
        Assert.Null((await me.Get($"/exams/attempts/{id}/result"))["questions"]![0]!["right"]);

        // The machine marked one, a person marks the other. The assistant helps with words and hears no name.
        var result = await trainer.Get($"/exams/attempts/{id}/result");
        Assert.Equal((1, "Officer"), ((int)result["timesAway"]!, (string)result["employee"]!));
        api.Model.Answer = (_, _) => new TextContent(JsonSerializer.Serialize(new { feedback = "Good.", covered = new[] { "Safety" }, missing = Array.Empty<string>() }));
        Assert.Equal("Good.", (string)(await trainer.Post($"/exams/marking/{id}/help/{essay}", new { })).Body!["feedback"]!);
        Assert.DoesNotContain("Officer", api.Model.SeenText);
        await trainer.Refused("training.points", $"/exams/marking/{id}", new { marks = new[] { new { of = essay, points = 9 } } }, HttpMethod.Put);
        await trainer.Ok(HttpMethod.Put, $"/exams/marking/{id}", new { marks = new[] { new { of = essay, points = 2, note = "Say why" }, new { of = choice, points = 0, note = "x" } } });
        result = await me.Get($"/exams/attempts/{id}/result");
        Assert.Equal((3m, 75m, true, true), ((decimal)result["score"]!, (decimal)result["percent"]!, (bool)result["isPassed"]!, (bool)result["showsRight"]!));
        var done = await Mine(me, course);
        Assert.Equal(("Done", "Valid"), ((string)done["state"]!, (string)done["certificate"]!));
        var paper = await me.Get($"/training/certificates/{done["certificateId"]}");
        Assert.Equal((75m, "Very good"), ((decimal)paper["percent"]!, (string)paper["grade"]!));
        await me.Refused("training.exam_passed", $"/exams/schedules/{schedule}/start", new { });
        await trainer.File($"/exams/{exam}/results.xlsx");
        Assert.Equal(1, (int)(await trainer.Get($"/exams/{exam}/results"))["total"]!);
    }

    [Fact]
    public async Task The_clock_and_the_number_of_attempts_are_kept_by_the_server()
    {
        var c = await Company.Create(api);
        await Accounts(c);
        var (trainer, me) = (Trainer(c), Me(c));
        var (course, item) = await Course(c, Data("Again"));
        var bank = await trainer.Create("/exams/banks", new { name = "Clock " + c.Officer });
        var choice = await trainer.Create("/exams/questions", Question(bank, "SingleChoice", new[] { "right", "wrong", "other" }, new[] { new[] { 0 } }));
        var exam = await Exam(c, course, Rules(attempts: 2, again: true, wrong: 50), choice);
        await trainer.Ok(HttpMethod.Post, "/training/assignments", new { courseId = course, audience = People(c.Officer) });
        await trainer.Refused("training.schedule", "/exams/schedules", new { examId = exam, from = "2026-12-20T00:00:00", to = "2026-12-21T00:00:00" });
        var schedule = await trainer.Create("/exams/schedules", new { examId = exam, from = "2026-12-27T00:00:00" });
        await Finish(me, await Mine(me, course), item);

        async Task<Guid> Try(string pick)
        {
            var id = (Guid)(await me.Post($"/exams/schedules/{schedule}/start", new { })).Body!["id"]!;
            await me.Ok(HttpMethod.Put, $"/exams/attempts/{id}/answers", new { answers = Answers(await me.Get($"/exams/attempts/{id}"), pick) });
            return id;
        }
        // The time runs out. What was saved counts, what comes later does not.
        var first = await Try("wrong");
        api.Later = TimeSpan.FromMinutes(31);
        Assert.Equal(409, (await me.Send(HttpMethod.Put, $"/exams/attempts/{first}/answers", new { answers = Array.Empty<object>() })).Status);
        await api.RunDueWork();
        var result = await me.Get($"/exams/attempts/{first}/result");
        Assert.Equal(("Marked", 0m, false, false), ((string)result["state"]!, (decimal)result["score"]!, (bool)result["isPassed"]!, (bool)result["showsRight"]!));
        Assert.Equal(1, (int)(await me.Get("/exams/mine"))[0]!["attemptsLeft"]!);

        // After the last attempt the content has to be gone through again, and then there are new attempts.
        var second = await Try("wrong");
        await me.Ok(HttpMethod.Post, $"/exams/attempts/{second}/submit", new { answers = Answers(await me.Get($"/exams/attempts/{second}"), "wrong") });
        Assert.Equal("Content", (string)(await me.Get("/exams/mine"))[0]!["reason"]!);
        Assert.Contains("LearnAgain", (await me.Get("/notifications")).ToJsonString());
        await Finish(me, await Mine(me, course), item);
        var third = await Try("right");
        await me.Ok(HttpMethod.Post, $"/exams/attempts/{third}/submit", new { answers = Answers(await me.Get($"/exams/attempts/{third}"), "right") });
        Assert.Equal("Done", (string)(await Mine(me, course))["state"]!);

        // An exam that belongs to no training, for one person, with one attempt more from the trainer.
        var alone = await Exam(c, null, Rules(attempts: 1, show: "Never"), choice);
        await trainer.Refused("training.schedule", "/exams/schedules", new { examId = alone, from = "2026-12-27T00:00:00" });
        schedule = await trainer.Create("/exams/schedules", new { examId = alone, from = "2026-12-27T00:00:00", audience = People(c.Officer) });
        Assert.Contains("ExamOpen", (await me.Get("/notifications")).ToJsonString());
        var last = await Try("wrong");
        await me.Ok(HttpMethod.Post, $"/exams/attempts/{last}/submit", new { answers = Answers(await me.Get($"/exams/attempts/{last}"), "wrong") });
        await me.Refused("training.exam_used", $"/exams/schedules/{schedule}/start", new { });
        await trainer.Ok(HttpMethod.Post, $"/exams/attempts/{last}/again");
        await Try("right");
    }

    [Fact]
    public async Task The_assistant_drafts_questions_and_prepares_but_gives_nothing()
    {
        var c = await Company.Create(api);
        var (trainer, me) = (Trainer(c), Me(c));
        var (course, _) = await Course(c, Data("Helmets", open: true));
        var version = (Guid)(await trainer.Get($"/training/courses/{course}"))["versions"]![0]!["id"]!;
        api.Model.Answer = (_, _) => new TextContent(JsonSerializer.Serialize(new { questions = new[]
        {
            new { text = "What to wear?", options = new[] { "Helmet", "Hat" }, right = new[] { 0 }, explanation = "The text says so." }, new { text = "Broken", options = new[] { "Only one" }, right = new[] { 5 }, explanation = "" },
        } }));
        var drafts = (await trainer.Post("/exams/questions/draft", new { versionId = version, count = 2, type = "SingleChoice", difficulty = "Easy" })).Body!.AsArray();
        Assert.Equal("What to wear?", (string)Assert.Single(drafts)!["text"]!);
        Assert.Contains("Wear a helmet", api.Model.SeenText);
        Assert.Equal(403, (await me.Post("/exams/questions/draft", new { versionId = version, count = 2, type = "SingleChoice", difficulty = "Easy" })).Status);
        await trainer.Ok(HttpMethod.Post, "/training/assignments", new { courseId = course, audience = People(c.Officer) });
        Assert.Single((await c.Hr.Get($"/training/employees/{c.Officer}")).AsArray());
        Assert.Equal(404, await c.NewBoss.Status($"/training/employees/{c.Officer}"));
        Assert.Contains((await me.Get("/training/catalogue")).AsArray(), x => (Guid)x!["id"]! == course);
    }
}
