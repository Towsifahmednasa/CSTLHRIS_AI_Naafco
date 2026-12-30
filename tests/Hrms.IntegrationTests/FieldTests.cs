using System.Text.Json;
using System.Text.Json.Nodes;
using Hrms.Contracts;
using Hrms.Platform;

namespace Hrms.IntegrationTests;

/// <summary>The fuller forms: what is typed comes back, reaches the approver, and is checked.</summary>
public class FieldTests(Api api) : IClassFixture<Api>
{
    private static object Full(Company c, object personal, object? terms = null, object? work = null) =>
        new { hire = Company.Person("Full " + Guid.NewGuid().ToString("N")[..6], c.OfficerSeat, c.Manager), personal, terms, work };

    [Fact]
    public async Task Somebody_new_is_entered_with_everything_at_once()
    {
        var c = await Company.Create(api);
        var family = new[] { new { relation = "Spouse", name = "Rina", isDependant = true, nomineePercent = 60 }, new { relation = "Son", name = "Omi", isDependant = true, nomineePercent = 40 } };
        var papers = new[] { new { kind = "Passport", number = "A1", country = "BD", expiresOn = "2027-01-10" } };
        var id = await c.Hr.Create("/employees/full", Full(c, new { title = "Dr.", birthPlace = "Khulna", family, papers },
            new { number = "C-7", weeklyHours = 48, category = "Officer", workPlace = "Hybrid", companyNoticeDays = 60 }, new { workEmail = "x@example.com", desk = "4B", otherManagerId = c.OtherManager }));
        var personal = await c.Hr.Get($"/employees/{id}/personal");
        Assert.Equal(("Dr.", "Khulna", "Rina", "A1"), ((string)personal["title"]!, (string)personal["birthPlace"]!, (string)personal["family"]![0]!["name"]!, (string)personal["papers"]![0]!["number"]!));
        var view = await c.Hr.Get($"/employees/{id}");
        Assert.Equal(("C-7", "Hybrid", "4B", "Other"), ((string)view["contracts"]![0]!["terms"]!["number"]!, (string)view["contracts"]![0]!["terms"]!["workPlace"]!, (string)view["work"]!["desk"]!, (string)view["otherManager"]!));
        Assert.Contains((await c.Hr.Get("/employees/due?days=30")).AsArray(), d => (string)d!["kind"]! == "Paper" && (Guid)d["employmentId"]! == id);

        // The shares of the nominees make up the whole.
        await c.Hr.Refused("person.nominees", $"/employees/{id}/personal", With(personal, "family", new JsonArray(new JsonObject { ["relation"] = "Son", ["name"] = "Omi", ["nomineePercent"] = 40 })), HttpMethod.Put);
        await c.Hr.Ok(HttpMethod.Put, $"/employees/{id}/contracts/{view["contracts"]![0]!["id"]}/terms", new { number = "C-8" });
        Assert.Equal("C-8", (string)(await c.Hr.Get($"/employees/{id}"))["contracts"]![0]!["terms"]!["number"]!);
        Assert.Equal(403, (await c.Boss.Send(HttpMethod.Put, $"/employees/{id}/work", new { work = new { desk = "1" } })).Status);
    }

    [Fact]
    public async Task Whether_somebody_may_come_back_is_for_HR_only()
    {
        var c = await Company.Create(api);
        await c.Hr.Ok(HttpMethod.Put, $"/employees/{c.Officer}/work", new { work = new { desk = "2" }, retiresOn = "2027-01-20", mayReturn = false, mayReturnNote = "Kept the laptop" });
        Assert.False((bool)(await c.Hr.Get($"/employees/{c.Officer}"))["mayReturn"]!);
        foreach (var other in new[] { c.Boss, api.As(c.Tenant, "o" + c.Officer, c.Officer) })
        {
            var seen = await other.Get($"/employees/{c.Officer}");
            Assert.Null(seen["mayReturn"]);
            Assert.Null(seen["mayReturnNote"]);
            Assert.DoesNotContain("Kept the laptop", seen.ToJsonString());
        }
        Assert.Contains((await c.Hr.Get("/employees/due?days=60")).AsArray(), d => (string)d!["kind"]! == "Retirement" && (Guid)d["employmentId"]! == c.Officer);
    }

    [Fact]
    public async Task A_company_hides_and_demands_fields()
    {
        var c = await Company.Create(api, "gamma");
        Assert.Equal("Hidden", (string)(await c.Hr.Get("/person-form"))["religion"]!);
        Assert.Equal(403, (await c.Boss.Send(HttpMethod.Put, "/person-form", new { title = "Required" })).Status);
        await c.Hr.Refused("person.form", "/person-form", new { salary = "Required" }, HttpMethod.Put);
        Assert.Equal(204, (await c.Hr.Send(HttpMethod.Put, "/person-form", new { bloodGroup = "Required" })).Status);
        try
        {
            await c.Hr.Refused("person.missing", "/employees/full", Full(c, new { title = "Mr." }));
            // What is hidden is not taken, even when a program sends it.
            var id = await c.Hr.Create("/employees/full", Full(c, new { bloodGroup = "O+", religion = "Not for you" }));
            Assert.Null((await c.Hr.Get($"/employees/{id}/personal"))["religion"]);
        }
        finally
        {
            Assert.Equal(204, (await c.Hr.Send(HttpMethod.Put, "/person-form", new { })).Status);
        }
    }

    [Fact]
    public async Task What_the_requisition_and_the_offer_say_reaches_the_contract_and_the_career_page_only_as_far_as_it_may()
    {
        var c = await Company.Create(api);
        object Body(object more) => new { positionId = c.TargetSeat, seats = 1, reason = "Growth", description = "Sells", neededBy = "2027-03-01", hiringManagerId = c.Manager, criteria = new[] { new { text = "Sales", required = true } }, more };
        await c.Hr.Refused("requisition.more", "/recruitment/requisitions", Body(new { minSalary = 50_000, maxSalary = 40_000 }));
        await c.Hr.Refused("employee.type", "/recruitment/requisitions", Body(new { employmentType = "Forever" }));
        var id = await c.Hr.Create("/recruitment/requisitions", Body(new { cause = "Replacement", replaces = "Karim", minSalary = 40_000, maxSalary = 50_000, employmentType = "FixedTerm", minYears = 3 }));
        var seen = await c.Hr.Get($"/recruitment/requisitions/{id}");
        Assert.Equal(("Karim", 3), ((string)seen["more"]!["replaces"]!, (int)seen["more"]!["minYears"]!));
        Assert.Equal("Karim", (string)(await c.Hr.Get($"/approvals/{seen["requestId"]}"))["payload"]!["more"]!["replaces"]!);
        await c.Approve((Guid)seen["requestId"]!);

        var application = (Guid)(await RecruitmentTests.Apply(c.Hr, id)).Body!["id"]!;
        Assert.Equal(200, await RecruitmentTests.Move(c.Hr, application, "Screening"));
        await c.Hr.Ok(HttpMethod.Put, $"/recruitment/applications/{application}/checks", new { checks = new[] { new { result = "Met", evidence = "Page 1" } } });
        Assert.Equal(200, await RecruitmentTests.Move(c.Hr, application, "Interview"));
        var (_, planned) = await c.Hr.Post($"/recruitment/applications/{application}/interviews", new { interviewerIds = new[] { c.OtherManager }, at = "2027-01-05T10:00:00+06:00" });
        await c.NewBoss.Ok(HttpMethod.Put, $"/recruitment/interviews/{planned!["ids"]![0]}/score", new { recommendation = "Yes", comment = "Good" });
        object Offer(object more) => new { salary = 42_000, currency = "BDT", startDate = "2027-03-01", managerId = c.Manager, more };
        await c.Hr.Refused("offer.more", $"/recruitment/applications/{application}/offer", Offer(new { employmentType = "FixedTerm" }));
        var (_, offer) = await c.Hr.Post($"/recruitment/applications/{application}/offer", Offer(new { employmentType = "FixedTerm", contractUntil = "2028-02-29", probationMonths = 3, signingBonus = 5_000 }));
        await c.Approve((Guid)offer!["requestId"]!);
        Assert.Equal(5_000, (int)(await c.Hr.Get($"/recruitment/applications/{application}/letter"))["more"]!["signingBonus"]!);
        await c.Hr.Ok(HttpMethod.Post, $"/recruitment/applications/{application}/offer/answer", new { accepted = true });
        var hired = (Guid)(await c.Hr.Post($"/recruitment/applications/{application}/hire", new { employeeNo = "E-" + Guid.NewGuid().ToString("N")[..8], reasonCode = "VACANT" })).Body!["employmentId"]!;
        var contract = (await c.Hr.Get($"/employees/{hired}"));
        Assert.Equal(("FixedTerm", "2028-02-29", "2027-05-31"), ((string)contract["contracts"]![0]!["type"]!, (string)contract["contracts"]![0]!["until"]!, (string)contract["probationUntil"]!));
    }

    [Fact]
    public async Task Leave_says_who_stands_in()
    {
        var c = await Company.Create(api);
        var me = api.As(c.Tenant, "o" + c.Officer, c.Officer);
        await c.Hr.Ok(HttpMethod.Post, "/leave/years/2026");
        var casual = (Guid)(await me.Get("/leave/types")).AsArray().Single(t => (string)t!["code"]! == "CASUAL")!["id"]!;
        object Leave(Guid standIn) => new { leaveTypeId = casual, from = "2026-12-29", to = "2026-12-29", isHalfDay = true, reason = "Bank", more = new { half = "Second", standInId = standIn, phone = "0171", handOver = "The Rahman order" } };
        await me.Refused("leave.stand_in", "/leave/requests", Leave(c.Officer));
        var (_, sent) = await me.Post("/leave/requests", Leave(c.OtherManager));
        var payload = (await c.Boss.Get($"/approvals/{sent!["requestId"]}"))["payload"]!;
        Assert.Equal(("Second", "Other", "The Rahman order"), ((string)payload["more"]!["half"]!, (string)payload["standIn"]!, (string)payload["more"]!["handOver"]!));
    }

    [Fact]
    public async Task Trips_claims_things_trainings_and_incidents_keep_what_was_added()
    {
        var c = await Company.Create(api);
        var me = api.As(c.Tenant, "o" + c.Officer, c.Officer);
        var (_, trip) = await me.Post("/trips", new { purpose = "Fair", destination = "Delhi", from = "2027-01-20", to = "2027-01-22", estimate = 6_000, advance = 0, legs = Array.Empty<object>(), more = new { isAbroad = true, needsVisa = true, meets = "Agent" } });
        Assert.True((bool)(await c.Boss.Get($"/approvals/{trip!["requestId"]}"))["payload"]!["more"]!["needsVisa"]!);
        Assert.Equal("Agent", (string)(await me.Get("/trips")).AsArray().Single()!["more"]!["meets"]!);

        var type = (Guid)(await me.Get("/expenses/setup"))["types"]!.AsArray().First(t => (string)t!["code"]! == "OTHER")!["id"]!;
        object Claim(decimal kilometres) => new { title = "Visit", lines = new[] { new { date = "2026-12-20", typeId = type, amount = 300, more = new { seller = "CNG", kilometres } } } };
        await me.Refused("expense.kilometres", "/expenses/claims", Claim(-1));
        var (_, claim) = await me.Post("/expenses/claims", Claim(12.5m));
        Assert.Equal((12.5m, "CNG"), ((decimal)Line()["kilometres"]!, (string)Line()["seller"]!));
        JsonNode Line() => c.Boss.Get($"/approvals/{claim!["requestId"]}").Result["payload"]!["lines"]![0]!["more"]!;

        var incident = await me.Create("/compliance/incidents", new { kind = "Accident", at = "2026-12-27T09:30", place = "Store", text = "A shelf fell", hurt = 1, more = new { bodyPart = "Hand", witnesses = "Two" } });
        Assert.Equal("Hand", (string)(await me.Get($"/compliance/incidents/{incident}"))["more"]!["bodyPart"]!);

        var keeper = api.As(c.Tenant, "keeper", null, Roles.Assets);
        var kind = await keeper.Create("/assets/categories", new { name = "Laptop", prefix = "FLD", isReturned = true });
        var thing = await keeper.Create("/assets", new { categoryId = kind, data = new { name = "Laptop", more = new { maker = "Dell", invoiceNo = "INV-1" } } });
        Assert.Equal("Dell", (string)(await keeper.Get($"/assets/{thing}"))["data"]!["more"]!["maker"]!);
    }

    [Fact]
    public async Task A_position_says_what_it_needs_and_a_place_where_it_is()
    {
        var c = await Company.Create(api);
        var place = await c.Hr.Create("/organization/lists", new { kind = "Location", code = Guid.NewGuid().ToString("N")[..8], name = "Dhaka office", isActive = true, more = new { address = "Road 1", district = "Dhaka" } });
        Assert.Equal("Road 1", (string)(await c.Hr.Get("/organization/lists")).AsArray().Single(l => (Guid)l!["id"]! == place)!["more"]!["address"]!);
        var unit = (Guid)(await c.Hr.Get("/organization/positions")).AsArray().Single(p => (Guid)p!["id"]! == c.TargetSeat)!["departmentId"]!;
        var grade = (Guid)(await c.Hr.Get("/organization/grades")).AsArray()[0]!["id"]!;
        object Seat(object more) => new { code = Guid.NewGuid().ToString("N")[..8], title = "Driver", departmentId = unit, gradeId = grade, approvedHeadcount = 1, more };
        await c.Hr.Refused("position.more", "/organization/positions", Seat(new { weeklyHours = 100 }));
        Assert.Equal(404, (await c.Hr.Post("/organization/positions", Seat(new { locationId = grade }))).Status);
        var seat = await c.Hr.Create("/organization/positions", Seat(new { kind = "Project", isCritical = true, probationMonths = 3, locationId = place }));
        var more = (await c.Hr.Get($"/organization/positions/{seat}"))["data"]!["more"]!;
        Assert.Equal(("Project", true, 3, place), ((string)more["kind"]!, (bool)more["isCritical"]!, (int)more["probationMonths"]!, (Guid)more["locationId"]!));
    }

    private static JsonObject With(JsonNode body, string name, JsonNode value)
    {
        var copy = body.DeepClone().AsObject();
        copy[name] = value;
        return copy;
    }
}
