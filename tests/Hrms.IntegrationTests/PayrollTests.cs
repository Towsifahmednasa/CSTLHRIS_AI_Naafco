using ClosedXML.Excel;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hrms.Platform;
using Microsoft.Extensions.AI;

namespace Hrms.IntegrationTests;

/// <summary>It is December 2026. A company has one payroll a month, so each of these tests has a company of its own.</summary>
public class PayrollTests(Api api) : IClassFixture<Api>, IAsyncLifetime
{
    public Task InitializeAsync() { api.Later = default; return Task.CompletedTask; }
    public Task DisposeAsync() => InitializeAsync();

    private Caller Pay(string tenant) => api.As(tenant, "pay1", null, Roles.Payroll);
    private Caller Me(Company c) => api.As(c.Tenant, "officer" + c.Officer, c.Officer);

    private static async Task<Guid> Find(Caller caller, string path, string list, string code)
    {
        var all = await caller.Get(path);
        return (Guid)(list == "" ? all : all[list]!).AsArray().Single(x => (string)x!["code"]! == code)!["id"]!;
    }

    private async Task<Guid> AskSalary(Company c, string from, params (Guid Who, decimal Gross)[] wishes)
    {
        var structure = await Find(Pay(c.Tenant), "/payroll/setup", "structures", "STANDARD");
        return await Pay(c.Tenant).Create("/payroll/salaries",
            new { reason = "Agreed", changes = wishes.Select(w => new { employmentId = w.Who, structureId = structure, gross = w.Gross, from }) }, "requestId");
    }

    private async Task Salary(Company c, string from, params (Guid, decimal)[] wishes) => await c.Approve(await AskSalary(c, from, wishes));

    private async Task<Guid> Release(Company c, Guid run)
    {
        var request = await Pay(c.Tenant).Create($"/payroll/runs/{run}/submit", new { }, "requestId");
        await c.Approve(request);
        return request;
    }

    private async Task<JsonNode> Slip(Company c, Guid run, Guid who)
    {
        var rows = (await Pay(c.Tenant).Get($"/payroll/runs/{run}/results"))["items"]!.AsArray();
        return await Pay(c.Tenant).Get($"/payroll/payslips/{rows.Single(r => (Guid)r!["employmentId"]! == who)!["id"]}");
    }

    private static decimal Line(JsonNode slip, string name) => slip["lines"]!.AsArray().Where(l => (string)l!["name"]! == name).Sum(l => (decimal)l!["amount"]!);

    [Fact]
    public async Task From_a_salary_to_a_payslip_and_back()
    {
        var c = await Company.Create(api);
        var pay = Pay(c.Tenant);
        var me = Me(c);

        // Nobody in HR sees a salary without the role for it, and nobody sets their own.
        var asked = await AskSalary(c, "2026-01-01", (c.Officer, 40_000), (c.Manager, 100_000));
        Assert.Equal(404, (await c.SecondHr.Send(HttpMethod.Get, $"/approvals/{asked}")).Status);
        Assert.Equal(404, (await c.SecondHr.Send(HttpMethod.Post, $"/approvals/{asked}/withdraw", new { })).Status);
        Assert.Equal(403, (await c.Hr.Send(HttpMethod.Get, "/payroll/people")).Status);
        Assert.Equal(403, (await c.Boss.Send(HttpMethod.Get, $"/payroll/people/{c.Officer}")).Status);
        var structure = await Find(pay, "/payroll/setup", "structures", "STANDARD");
        var own = api.As(c.Tenant, "pay2", c.Manager, Roles.Payroll);
        Assert.Equal(403, (await own.Post("/payroll/salaries/check", new[] { new { employmentId = c.Manager, structureId = structure, gross = 1, from = "2026-01-01" } })).Status);
        await c.Approve(asked);
        Assert.Equal(40_000, (decimal)(await me.Get($"/payroll/people/{c.Officer}"))["salaries"]![0]!["gross"]!);
        await pay.Ok(HttpMethod.Put, $"/payroll/people/{c.Officer}/profile", new { method = "Bank", bankName = "City Bank", accountNo = "0012345", inFund = true });
        await pay.Refused("payroll.account", $"/payroll/people/{c.Officer}/profile", new { method = "Bank" }, HttpMethod.Put);

        // November: the third person has no salary yet and is left out.
        await pay.Refused("payroll.future", "/payroll/runs", new { month = "2027-01-01" });
        var november = await pay.Create("/payroll/runs", new { month = "2026-11-15" });
        Assert.Equal(409, (await pay.Post("/payroll/runs", new { month = "2026-11-01" })).Status);
        var run = await pay.Get($"/payroll/runs/{november}");
        Assert.Equal((2, 1), ((int)run["totals"]!["people"]!, run["leftOut"]!.AsArray().Count));
        var slip = await Slip(c, november, c.Officer);
        Assert.Equal((20_000m, 2_000m, 38_000m, 2_000m), (Line(slip, "Basic salary"), Line(slip, "Provident fund"), (decimal)slip["net"]!, (decimal)slip["employerCost"]!));
        Assert.Equal(1_667, Line(await Slip(c, november, c.Manager), "Income tax"));

        // Nothing leaves before the approval, and people see their payslip only when it is paid.
        await pay.Refused("payroll.not_approved", $"/payroll/runs/{november}/journal", null, HttpMethod.Get);
        var request = await pay.Create($"/payroll/runs/{november}/submit", new { }, "requestId");
        Assert.Equal(409, (await pay.Post($"/payroll/runs/{november}/calculate", new { })).Status);
        Assert.Equal(404, (await c.SecondHr.Send(HttpMethod.Get, $"/approvals/{request}")).Status);
        await c.Approve(request);
        slip = await Slip(c, november, c.Officer);
        Assert.Empty((await me.Get("/payroll/payslips")).AsArray());
        Assert.Equal(404, (await me.Send(HttpMethod.Get, $"/payroll/payslips/{slip["id"]}")).Status);
        await pay.Ok(HttpMethod.Post, $"/payroll/runs/{november}/pay", new { paidOn = "2026-12-01" });
        Assert.Equal(38_000, (decimal)(await me.Get("/payroll/payslips")).AsArray().Single()!["net"]!);
        Assert.Equal(200, (await me.Send(HttpMethod.Get, $"/payroll/payslips/{slip["id"]}")).Status);
        Assert.Equal(404, (await c.Boss.Send(HttpMethod.Get, $"/payroll/payslips/{slip["id"]}")).Status);
        var journal = (await pay.Get($"/payroll/runs/{november}/journal")).AsArray();
        Assert.Equal(journal.Sum(j => (decimal?)j!["debit"] ?? 0), journal.Sum(j => (decimal?)j!["credit"] ?? 0));
        Assert.Equal(409, (await pay.Post($"/payroll/runs/{november}/reverse", new { reason = "Late" })).Status);
        await pay.Refused("payroll.month_closed", "/payroll/inputs", new { employmentId = c.Officer, month = "2026-11-01", componentId = Guid.Empty, amount = 1 });

        // A raise that goes back, a loan, a bill and a bonus all meet in December.
        await Salary(c, "2026-11-01", (c.Officer, 44_000));
        var advance = await Find(me, "/loans/products", "", "ADVANCE");
        await me.Refused("loan.too_much", "/loans", new { productId = advance, amount = 44_001, installments = 3, firstMonth = "2026-12-01", reason = "Rent" });
        await me.Refused("loan.too_heavy", "/loans", new { productId = advance, amount = 40_000, installments = 1, firstMonth = "2026-12-01", reason = "Rent" });
        await me.Refused("loan.guarantor", "/loans", new { productId = advance, amount = 30_000, installments = 3, firstMonth = "2026-12-01", reason = "Rent", guarantorId = c.Officer });
        var (_, loan) = await me.Post("/loans", new { productId = advance, amount = 30_000, installments = 3, firstMonth = "2026-12-01", reason = "Rent", guarantorId = c.OtherManager });
        Assert.Equal("Other", (string)(await me.Get($"/loans/{loan!["id"]}"))["guarantor"]!);
        await me.Refused("loan.running", "/loans", new { productId = advance, amount = 1_000, installments = 1, firstMonth = "2026-12-01", reason = "More" });
        await c.Approve((Guid)loan!["requestId"]!);
        await pay.Ok(HttpMethod.Post, $"/loans/{loan["id"]}/pay-out", new { on = "2026-12-20" });
        var type = await Find(me, "/expenses/setup", "types", "TRANSPORT");
        var (_, claim) = await me.Post("/expenses/claims", new { title = "Client visits", lines = new[] { new { date = "2026-12-10", typeId = type, amount = 450 } } });
        await c.Approve((Guid)claim!["requestId"]!);
        var bonus = await Find(pay, "/payroll/setup", "components", "BONUS");
        Assert.Equal(2, (int)(await pay.Post("/payroll/inputs/bonus", new { month = "2026-12-01", componentId = bonus, percentOfBasic = 50, minServiceMonths = 12 })).Body!["added"]!);
        await pay.Refused("payroll.bonus_twice", "/payroll/inputs/bonus", new { month = "2026-12-01", componentId = bonus, percentOfBasic = 50, minServiceMonths = 12 });

        var december = await pay.Create("/payroll/runs", new { month = "2026-12-01" });
        slip = await Slip(c, december, c.Officer);
        Assert.Equal((4_000m, 10_000m, 450m, 11_000m, 2_200m),
            (Line(slip, "Difference for earlier months"), Line(slip, "Loan installment"), Line(slip, "Expense claims"), Line(slip, "Festival bonus"), Line(slip, "Provident fund")));
        Assert.Equal(44_000 + 4_000 + 450 + 11_000 - 10_000 - 2_200, (decimal)slip["net"]!);
        await Release(c, december);
        async Task<decimal> Owed() => (decimal)(await me.Get("/loans")).AsArray().Single()!["balance"]!;
        async Task<string?> ClaimMonth() => (string?)(await me.Get("/expenses/claims")).AsArray().Single()!["paidMonth"];
        Assert.Equal((20_000m, "2026-12-01"), (await Owed(), await ClaimMonth()));
        Assert.Equal(409, (await pay.Post($"/expenses/claims/{claim["id"]}/pay", new { on = "2026-12-27" })).Status);

        // It was wrong after all and not paid yet: undone with another approval, and worked out again.
        await c.Approve(await pay.Create($"/payroll/runs/{december}/reverse", new { reason = "Wrong bonus" }, "requestId"));
        Assert.Equal((30_000m, null), (await Owed(), await ClaimMonth()));
        await pay.Ok(HttpMethod.Delete, $"/payroll/inputs/bonus?month=2026-12-01&componentId={bonus}");
        await pay.Ok(HttpMethod.Post, $"/expenses/claims/{claim["id"]}/pay", new { on = "2026-12-27" });
        var again = await pay.Create("/payroll/runs", new { month = "2026-12-01" });
        slip = await Slip(c, again, c.Officer);
        Assert.Equal((0m, 0m, 10_000m), (Line(slip, "Festival bonus"), Line(slip, "Expense claims"), Line(slip, "Loan installment")));
        await pay.Ok(HttpMethod.Post, $"/loans/{loan["id"]}/repayments", new { amount = 25_000, on = "2026-12-27" });
        Assert.Equal(5_000, Line(await Slip(c, again, c.Officer) is var old && await Again(pay, again) ? await Slip(c, again, c.Officer) : old, "Loan installment"));
        foreach (var file in new[] { "register", "bank", "journal", "tax" })
            await (file == "register" ? pay.File($"/payroll/runs/{again}/{file}.xlsx") : pay.Refused("payroll.not_approved", $"/payroll/runs/{again}/{file}{(file == "bank" ? "" : ".xlsx")}", null, HttpMethod.Get));
        await Release(c, again);
        foreach (var file in new[] { "bank", "journal", "tax" })
            await pay.File($"/payroll/runs/{again}/{file}{(file == "bank" ? "" : ".xlsx")}");
        Assert.Equal("Closed", (string)(await me.Get("/loans")).AsArray().Single()!["status"]!);

        // The assistant tells everybody about their own pay only.
        api.Model.UseTool("get_my_payslip", new() { ["month"] = "2026-11" });
        Assert.Contains("38000", (string)(await me.Post("/assistant/questions", new { question = "Why is my salary like this?" })).Body!["answer"]!);
        api.Model.UseTool("get_payroll");
        Assert.DoesNotContain("100000", (string)(await me.Post("/assistant/questions", new { question = "What do the others earn?" })).Body!["answer"]!);
        api.Model.UseTool("get_payroll_checks");
        Assert.Contains("2800", (string)(await pay.Post("/assistant/questions", new { question = "What should I check?" })).Body!["answer"]!);
    }

    [Fact]
    public async Task A_bonus_before_the_payday_a_fund_with_interest_and_the_file_of_the_bank()
    {
        var c = await Company.Create(api, "delta");
        var (pay, me) = (Pay(c.Tenant), Me(c));
        await Salary(c, "2026-01-01", (c.Officer, 40_000), (c.Manager, 60_000));
        object Profile(object? second) => new { method = "Bank", bankName = "City Bank", accountNo = "0012345", inFund = true, second };
        await pay.Refused("payroll.second_account", $"/payroll/people/{c.Officer}/profile", Profile(new { bankName = "Other Bank", accountNo = "99", amount = 5, percent = 5 }), HttpMethod.Put);
        await pay.Ok(HttpMethod.Put, $"/payroll/people/{c.Officer}/profile", Profile(new { bankName = "Other; Bank", accountNo = "99", percent = 25 }));

        // The bank wants its own columns, as text.
        await pay.Refused("bank.format", "/payroll/bank-format", new { kind = "Csv", separator = ";", hasHeadings = true, dateFormat = "ddMMyyyy", columns = new[] { new { field = "Amount", heading = "AMT" } } }, HttpMethod.Put);
        await pay.Ok(HttpMethod.Put, "/payroll/bank-format", new
        {
            kind = "Csv", separator = ";", hasHeadings = true, dateFormat = "ddMMyyyy",
            columns = new object[] { new { field = "Serial", heading = "NO" }, new { field = "BankName", heading = "BANK" }, new { field = "AccountNo", heading = "ACC" }, new { field = "Amount", heading = "AMT" }, new { field = "Text", heading = "TYPE", text = "SAL" } },
        });

        // A bonus for November, paid before the salary.
        var bonus = await Find(pay, "/payroll/setup", "components", "BONUS");
        var wrong = (await pay.Post("/payroll/extras", new { name = "Eid bonus", month = "2026-11-01", componentId = bonus, @base = "Basic", minServiceMonths = 0, text = "E-NONE, 100" })).Body!;
        Assert.Equal((null, "employee"), ((string?)wrong["id"], (string)wrong["problems"]![0]!["code"]!));
        var extra = (Guid)(await pay.Post("/payroll/extras", new { name = "Eid bonus", month = "2026-11-01", componentId = bonus, @base = "Basic", percent = 50, minServiceMonths = 0 })).Body!["id"]!;
        Assert.Equal(25_000, (decimal)(await pay.Get($"/payroll/extras/{extra}"))["total"]!);
        await pay.Refused("payroll.not_approved", $"/payroll/extras/{extra}/bank", null, HttpMethod.Get);
        Assert.Equal(404, (await c.Boss.Send(HttpMethod.Get, $"/payroll/fund/{c.Officer}")).Status);
        Assert.Equal(403, (await me.Send(HttpMethod.Get, "/payroll/extras")).Status);
        var request = await pay.Create($"/payroll/extras/{extra}/submit", new { }, "requestId");
        Assert.Equal(409, (await pay.Send(HttpMethod.Delete, $"/payroll/extras/{extra}")).Status);
        var november = await pay.Create("/payroll/runs", new { month = "2026-11-01" });
        await pay.Refused("payroll.extra_open", $"/payroll/runs/{november}/submit", new { });
        await c.Approve(request);
        var input = (await pay.Get("/payroll/inputs?month=2026-11-01")).AsArray().First()!["id"];
        await pay.Refused("extra.input", $"/payroll/inputs/{input}", null, HttpMethod.Delete);
        await pay.Ok(HttpMethod.Post, $"/payroll/extras/{extra}/pay", new { paidOn = "2026-12-01" });
        Assert.Contains("0012345;10000.00;SAL", await pay.Text($"/payroll/extras/{extra}/bank"));

        // The payslip shows it earned and paid, and pays it only once.
        await Release(c, november);
        var slip = await Slip(c, november, c.Officer);
        Assert.Equal((10_000m, 10_000m, 38_000m), (Line(slip, "Festival bonus"), Line(slip, "Paid earlier in the month"), (decimal)slip["net"]!));
        Assert.DoesNotContain("MostlyDeducted", slip["issues"]!.ToJsonString());
        var file = await pay.Text($"/payroll/runs/{november}/bank");
        Assert.Contains("City Bank;0012345;28500.00;SAL", file);
        Assert.Contains("\"Other; Bank\";99;9500.00;SAL", file);
        await pay.Ok(HttpMethod.Post, $"/payroll/runs/{november}/pay", new { paidOn = "2026-12-01" });

        // Both parts are in the fund, with what was there before and the interest.
        Assert.Equal((2_000m, 2_000m), ((decimal)(await me.Get($"/payroll/fund/{c.Officer}"))["own"]!, (decimal)(await me.Get($"/payroll/fund/{c.Officer}"))["employer"]!));
        object Entry(string kind, string on, decimal own, decimal employer) => new { employmentId = c.Officer, on, kind, own, employer };
        await pay.Create("/payroll/fund/entries", Entry("Opening", "2025-12-31", 60_000, 60_000));
        Assert.Equal(409, (await pay.Post("/payroll/fund/entries", Entry("Opening", "2025-12-31", 1, 1))).Status);
        await pay.Refused("fund.too_much", "/payroll/fund/entries", Entry("Withdrawal", "2026-12-20", 100_000, 0));
        await pay.Refused("fund.interest", "/payroll/fund/interest", new { from = "2026-01-01", until = "2026-12-01", percent = 12 });
        var asked = new { from = "2026-01-01", until = "2026-11-01", percent = 12 };
        Assert.Equal(13_200, (decimal)(await pay.Post("/payroll/fund/interest/check", asked)).Body!["total"]!);
        var interest = await pay.Create("/payroll/fund/interest", asked);
        await pay.Refused("fund.interest_twice", "/payroll/fund/interest", asked);
        await pay.Refused("fund.closed", "/payroll/fund/entries", Entry("Withdrawal", "2026-11-20", 1_000, 0));
        await pay.Create("/payroll/fund/entries", Entry("Withdrawal", "2026-12-20", 8_600, 0));
        Assert.Equal((60_000m, 68_600m), ((decimal)(await me.Get($"/payroll/fund/{c.Officer}"))["own"]!, (decimal)(await me.Get($"/payroll/fund/{c.Officer}"))["employer"]!));
        await pay.File("/payroll/fund/balances.xlsx");
        await pay.Ok(HttpMethod.Delete, $"/payroll/fund/interest/{interest}");
        Assert.Equal(53_400, (decimal)(await pay.Get("/payroll/fund"))["accounts"]!.AsArray().Single()!["own"]!);

        // An approved payment that the bank never saw goes back to a draft.
        var second = (Guid)(await pay.Post("/payroll/extras", new { name = "Year end", month = "2026-12-01", componentId = bonus, @base = "Gross", percent = 10, minServiceMonths = 0 })).Body!["id"]!;
        await c.Approve(await pay.Create($"/payroll/extras/{second}/submit", new { }, "requestId"));
        Assert.NotEmpty((await pay.Get("/payroll/inputs?month=2026-12-01")).AsArray());
        await pay.Ok(HttpMethod.Post, $"/payroll/extras/{second}/take-back", new { });
        Assert.Empty((await pay.Get("/payroll/inputs?month=2026-12-01")).AsArray());
        await pay.Ok(HttpMethod.Delete, $"/payroll/extras/{second}");
    }

    private static async Task<bool> Again(Caller pay, Guid run)
    {
        await pay.Ok(HttpMethod.Post, $"/payroll/runs/{run}/calculate");
        return true;
    }

    [Fact]
    public async Task Payroll_waits_for_closed_attendance_and_pays_what_it_says()
    {
        var c = await Company.Create(api, "gamma");
        var (pay, me) = (Pay("gamma"), Me(c));
        var shift = (string)(await c.Hr.Get("/time/setup"))["shifts"]![0]!["id"]!;
        await c.Hr.Ok(HttpMethod.Put, "/time/settings", new { weeklyOff = new[] { "Friday" }, defaultShiftId = shift, webPunch = "Off", startsOn = "2026-11-01", overtimeNeedsApproval = false });
        await c.Hr.Ok(HttpMethod.Post, "/leave/years/2026");
        await Salary(c, "2026-01-01", (c.Officer, 30_000));
        await pay.Refused("payroll.attendance_open", "/payroll/runs", new { month = "2026-11-01" });

        // Present on every working day but two, with one long evening.
        var no = (string)(await c.Hr.Get($"/employees/{c.Officer}"))["employeeNo"]!;
        var days = Enumerable.Range(1, 30).Select(d => new DateOnly(2026, 11, d)).Where(d => d.DayOfWeek != DayOfWeek.Friday && d.Day is not (2 or 3));
        await c.Hr.Ok(HttpMethod.Post, "/attendance/imports", new { text = string.Join('\n', days.SelectMany(d => new[] { $"{no},{d:yyyy-MM-dd} 09:00", $"{no},{d:yyyy-MM-dd} {(d.Day == 4 ? "20" : "18")}:00" })) });
        var annual = (Guid)(await c.Hr.Get("/leave/types")).AsArray().Single(t => (string)t!["code"]! == "ANNUAL")!["id"]!;
        var (_, encash) = await me.Post("/leave/encashments", new { leaveTypeId = annual, days = 3 });
        await c.Approve((Guid)encash!["requestId"]!);
        await c.Hr.Ok(HttpMethod.Post, "/attendance/months/2026-11-01/close");

        var run = await pay.Create("/payroll/runs", new { month = "2026-11-01" });
        var slip = await Slip(c, run, c.Officer);
        Assert.Equal((1_000m, 288.46m, 3_000m), (Line(slip, "Absence"), Line(slip, "Overtime"), Line(slip, "Leave paid out")));

        // Once the payroll is on its way, the attendance behind it stays as it is.
        await Release(c, run);
        var (status, body) = await c.Hr.Post("/attendance/months/2026-11-01/open", new { });
        Assert.True((string?)body?["code"] == "time.month_paid", $"{status} {body}");
        // The leave days were paid, and are not paid again.
        await c.Hr.Ok(HttpMethod.Put, "/time/settings", new { weeklyOff = new[] { "Friday" }, defaultShiftId = shift, webPunch = "Off", startsOn = "2027-01-01", overtimeNeedsApproval = false });
        Assert.Equal(0, Line(await Slip(c, await pay.Create("/payroll/runs", new { month = "2026-12-01" }), c.Officer), "Leave paid out"));
    }

    [Fact]
    public async Task A_yearly_raise_goes_from_percentages_to_salaries()
    {
        var c = await Company.Create(api, "beta");
        var pay = Pay(c.Tenant);
        await Salary(c, "2026-01-01", (c.Officer, 40_150), (c.Manager, 100_000));
        object Round(int least) => new { name = "Year 2027", from = "2027-01-01", due = "2026-12-31", budgetPercent = 8, roundTo = 100, minServiceMonths = 6, guide = new[] { new { rating = 0, least, most = 6 } } };
        Assert.Equal(403, (await c.Hr.Post("/raises", Round(2))).Status);
        await pay.Refused("raise.rules", "/raises", Round(9));
        var id = await pay.Create("/raises", Round(2));
        Assert.Equal(409, (await pay.Post("/raises", Round(2))).Status);
        Assert.Equal(403, await Me(c).Status("/raises"));

        // The manager sees the own team without any amount, and gives a reason for more than usual.
        var path = $"/raises/{id}/people";
        var seen = (await c.Boss.Get(path)).AsArray().Single(p => (Guid)p!["employmentId"]! == c.Officer)!;
        Assert.True(seen["gross"] is null && (bool)seen["hasSalary"]!);
        await c.Boss.Refused("raise.reason", path, new[] { new { employmentId = c.Officer, percent = 10 } }, HttpMethod.Put);
        Assert.Equal(404, (await c.Boss.Send(HttpMethod.Put, path, new[] { new { employmentId = c.Manager, percent = 5 } })).Status);
        await c.Boss.Ok(HttpMethod.Put, path, new[] { new { employmentId = c.Officer, percent = 10, note = "Took over a second area" } });
        Assert.Equal(409, (await pay.Post($"/raises/{id}/submit", new { })).Status);
        await pay.Ok(HttpMethod.Post, $"/raises/{id}/state", new { state = "Checking" });
        Assert.Equal(409, (await c.Boss.Send(HttpMethod.Put, path, new[] { new { employmentId = c.Officer, percent = 5 } })).Status);
        await pay.Ok(HttpMethod.Put, path, new[] { new { employmentId = c.Manager, percent = 5 } });
        var row = (await pay.Get(path)).AsArray().Single(p => (Guid)p!["employmentId"]! == c.Officer)!;
        Assert.Equal(44_200, (decimal)row["newGross"]!);
        await pay.File($"/raises/{id}/people.xlsx");

        var request = await pay.Create($"/raises/{id}/submit", new { }, "requestId");
        Assert.Equal(409, (await pay.Post($"/raises/{id}/submit", new { })).Status);
        await c.Approve(request);
        Assert.Equal(44_200, (decimal)(await pay.Get($"/payroll/people/{c.Officer}"))["salaries"]!.AsArray().Max(s => (decimal)s!["gross"]!));
        Assert.Equal("Approved", (string)(await pay.Get("/raises"))["rounds"]![0]!["request"]!);
    }

    [Fact]
    public async Task Paying_back_early_saves_the_interest_of_the_months_left()
    {
        var c = await Company.Create(api, "beta");
        var (pay, me) = (Pay(c.Tenant), Me(c));
        var code = Guid.NewGuid().ToString("N")[..8];
        var product = await pay.Create("/loans/products", new { code, rules = new { name = "House", maxTimesGross = 0, maxInstallments = 24, minServiceMonths = 0, interestPercent = 12, isActive = true, interestBack = true } });
        var (_, loan) = await me.Post("/loans", new { productId = product, amount = 12_000, installments = 12, firstMonth = "2026-12-01", reason = "Roof" });
        await c.Approve((Guid)loan!["requestId"]!);
        var path = $"/loans/{loan["id"]}";
        await pay.Ok(HttpMethod.Post, path + "/pay-out", new { on = "2026-10-27" });
        // Two of the twelve months have begun, so ten twelfths of 1,440 fall away.
        var early = await me.Get(path + "/early?on=2026-12-27");
        Assert.Equal((13_440m, 1_200m, 12_240m), ((decimal)early["balance"]!, (decimal)early["interestBack"]!, (decimal)early["amount"]!));
        Assert.Equal(404, await c.Boss.Status(path + "/early?on=2026-12-27"));
        await pay.Refused("loan.repayment", path + "/repayments", new { amount = 12_241, on = "2026-12-27" });
        await pay.Ok(HttpMethod.Post, path + "/repayments", new { amount = 2_240, on = "2026-12-27" });
        Assert.Equal("Running", (string)(await me.Get(path))["loan"]!["status"]!);
        await pay.Ok(HttpMethod.Post, path + "/repayments", new { amount = 10_000, on = "2026-12-27" });
        var after = (await me.Get(path))["loan"]!;
        Assert.Equal(("Closed", 0m), ((string)after["status"]!, (decimal)after["balance"]!));
    }

    [Fact]
    public async Task Who_leaves_gets_one_last_account_of_everything()
    {
        var c = await Company.Create(api, "beta");
        var (pay, me) = (Pay(c.Tenant), Me(c));
        var path = $"/payroll/settlements/{c.Officer}";
        await pay.Refused("settlement.stays", path, null, HttpMethod.Get);
        Assert.Equal(403, await c.Hr.Status("/payroll/settlements"));
        await Salary(c, "2026-01-01", (c.Officer, 60_000));
        var advance = await Find(me, "/loans/products", "", "ADVANCE");
        var (_, loan) = await me.Post("/loans", new { productId = advance, amount = 6_000, installments = 3, firstMonth = "2026-12-01", reason = "Rent" });
        await c.Approve((Guid)loan!["requestId"]!);
        await pay.Ok(HttpMethod.Post, $"/loans/{loan["id"]}/pay-out", new { on = "2026-12-01" });
        var type = await Find(me, "/expenses/setup", "types", "TRANSPORT");
        var (_, claim) = await me.Post("/expenses/claims", new { title = "Client visits", lines = new[] { new { date = "2026-11-10", typeId = type, amount = 450 } } });
        await c.Approve(await c.Boss.Create("/employee-changes/status", new { employmentId = c.Officer, @event = "Separation", date = "2026-11-30", noticeOn = "2026-10-31", reasonCode = "RESIGNED" }, "requestId"));

        // Two years and ten months count as three, at seven days of 1,000 each; thirty days of notice are missing.
        var now = await pay.Get(path);
        decimal Of(string kind) => now["sheet"]!["lines"]!.AsArray().Where(l => (string)l!["kind"]! == kind).Sum(l => (decimal)l!["amount"]!);
        Assert.Equal((21_000m, -30_000m, -9_000m), (Of("Service"), Of("NoticeMissing"), (decimal)now["net"]!));
        await pay.Refused("settlement.salary_open", path + "/submit", new { });
        var run = await pay.Create("/payroll/runs", new { month = "2026-11-01" });
        await Release(c, run);
        await pay.Refused("settlement.entry", path, new { tax = -1 }, HttpMethod.Put);
        await pay.Ok(HttpMethod.Put, path, new { noticeDays = 0 });
        await pay.Refused("settlement.why", path + "/submit", new { });
        await pay.Ok(HttpMethod.Put, path, new { noticeDays = 0, others = new[] { new { name = "Farewell", amount = 1_000 } }, tax = 500, note = "The manager let them go early." });
        // The last salary has taken the loan back already.
        now = await pay.Get(path);
        Assert.Equal((0m, 21_500m), (Of("Loan"), (decimal)now["net"]!));

        var request = await pay.Create(path + "/submit", new { }, "requestId");
        Assert.Equal(409, (await pay.Send(HttpMethod.Put, path, new { tax = 0 })).Status);
        Assert.Equal(404, (await c.SecondHr.Send(HttpMethod.Get, $"/approvals/{request}")).Status);
        // A claim that is approved in between makes it another sum: it goes back and out again.
        await c.Approve((Guid)claim!["requestId"]!);
        var (head, top) = (api.As(c.Tenant, "head", null, Roles.HrHead), api.As(c.Tenant, "top", null, Roles.Management));
        Assert.Equal(200, (await head.Decide(request, "approve")).Status);
        Assert.Equal("settlement.stale", (string)(await top.Decide(request, "approve")).Body!["code"]!);
        Assert.Equal(200, (await top.Decide(request, "return", "A bill came in")).Status);
        Assert.Equal(request, await pay.Create(path + "/submit", new { }, "requestId"));
        Assert.Equal(409, (await pay.Post(path + "/pay", new { paidOn = "2026-12-27" })).Status);
        await c.Approve(request);
        now = await pay.Get(path);
        Assert.Equal(("Approved", 21_950m, 450m), ((string)now["state"]!, (decimal)now["net"]!, Of("Expense")));
        Assert.Equal(409, (await pay.Post($"/expenses/claims/{claim["id"]}/pay", new { on = "2026-12-27" })).Status);
        await pay.Refused("payroll.paid_on", path + "/pay", new { paidOn = "2026-12-28" });
        await pay.Ok(HttpMethod.Post, path + "/pay", new { paidOn = "2026-12-27" });
        var row = (await pay.Get("/payroll/settlements")).AsArray().Single(r => (Guid)r!["id"]! == c.Officer)!;
        Assert.Equal(("Paid", "Resignation"), ((string)row["state"]!, (string)row["reason"]!));
        await pay.File("/payroll/settlements/export.xlsx");
    }

    [Fact]
    public async Task A_benefit_is_asked_for_and_taken_from_the_salary()
    {
        var c = await Company.Create(api, "beta");
        var (pay, me) = (Pay("beta"), Me(c));
        await Salary(c, "2026-01-01", (c.Officer, 60_000), (c.Manager, 60_000));
        string Code() => "B" + Guid.NewGuid().ToString("N")[..8];
        var health = await pay.Create("/benefits/plans", new { code = Code(), rules = new { name = "Health", kind = "Health", employeeShare = 300, employerShare = 700, perRelative = 200, maxRelatives = 2, needsYes = true, isActive = true } });
        var phone = await pay.Create("/benefits/plans", new { code = Code(), rules = new { name = "Phone", kind = "Phone", employerShare = 500, minRank = 8, needsYes = false, isActive = true } });
        await pay.Refused("benefit.rules", $"/benefits/plans/{phone}", new { name = "Phone", kind = "Phone", employerShare = -1 }, HttpMethod.Put);
        Assert.Equal(403, await me.Status("/benefits/plans"));

        // The phone is for managers, and nobody insures a stranger.
        await me.Refused("benefit.grade", "/benefits/members", new { planId = phone, from = "2026-12-01" });
        await me.Refused("benefit.family", "/benefits/members", new { planId = health, from = "2026-12-01", relatives = new[] { "Somebody" } });
        await me.Refused("benefit.month", "/benefits/members", new { planId = health, from = "2026-11-01" });
        Assert.Equal(403, (await c.Boss.Post("/benefits/members", new { planId = health, employmentId = c.Officer, from = "2026-12-01" })).Status);
        var wish = await me.Create("/benefits/members", new { planId = health, from = "2026-12-01" });
        Assert.Equal(409, (await me.Post("/benefits/members", new { planId = health, from = "2026-12-01" })).Status);
        await c.Boss.Create("/benefits/members", new { planId = phone, from = "2026-12-10" });
        Assert.Contains((await pay.Get("/matters?days=30"))["items"]!.AsArray(), m => (string)m!["kind"]! == "Benefit" && (string)m["title"]! == "Health");
        Assert.Equal(403, (await me.Post($"/benefits/members/{wish}/decide", new { isYes = true })).Status);

        // Only what somebody said yes to is taken.
        async Task<JsonNode> December(Guid who)
        {
            var run = (await pay.Get("/payroll/runs")).AsArray().FirstOrDefault(r => (string)r!["month"]! == "2026-12-01" && (string)r["state"]! == "Draft")?["id"];
            var id = run is null ? await pay.Create("/payroll/runs", new { month = "2026-12-01" }) : (Guid)run;
            await pay.Ok(HttpMethod.Post, $"/payroll/runs/{id}/calculate");
            return await Slip(c, id, who);
        }
        Assert.Equal(0, Line(await December(c.Officer), "Benefits, employee’s share"));
        await pay.Ok(HttpMethod.Post, $"/benefits/members/{wish}/decide", new { isYes = true, memberNo = "M-7" });
        var slip = await December(c.Officer);
        Assert.Equal((300m, 700m), (Line(slip, "Benefits, employee’s share"), Line(slip, "Benefits, company’s share")));
        Assert.Equal(500, Line(await December(c.Manager), "Benefits, company’s share"));
        Assert.Equal("M-7", (string)(await me.Get("/benefits/mine"))["members"]!.AsArray().Single()!["memberNo"]!);

        await me.Refused("benefit.month", $"/benefits/members/{wish}/end", new { month = "2026-11-01" });
        await me.Ok(HttpMethod.Post, $"/benefits/members/{wish}/end", new { month = "2026-12-01" });
        await me.Create("/benefits/members", new { planId = health, from = "2027-01-01" });
        await pay.File($"/benefits/plans/{health}/members.xlsx");
        await pay.Ok(HttpMethod.Delete, $"/payroll/runs/{(await pay.Get("/payroll/runs")).AsArray().First(r => (string)r!["state"]! == "Draft")!["id"]}");
    }

    [Fact]
    public async Task The_rules_for_leaving_belong_to_the_company()
    {
        var pay = Pay("beta");
        var rules = (await pay.Get("/payroll/settlements/rules"))["rules"]!;
        Assert.Equal((true, 5, 30m, 10, 45m), ((bool)rules["hasGratuity"]!, (int)rules["gratuityFromYears"]!, (decimal)rules["gratuityDays"]!, (int)rules["gratuityLongYears"]!, (decimal)rules["gratuityLongDays"]!));
        rules["hasGratuity"] = false;
        await pay.Ok(HttpMethod.Put, "/payroll/settlements/rules", rules);
        Assert.False((bool)(await pay.Get("/payroll/settlements/rules"))["rules"]!["hasGratuity"]!);
        rules["dueInDays"] = 0;
        await pay.Refused("settlement.rules", "/payroll/settlements/rules", rules, HttpMethod.Put);
        Assert.Equal(403, (await api.As("beta", "head", null, Roles.HrHead).Send(HttpMethod.Put, "/payroll/settlements/rules", rules)).Status);
    }

    [Fact]
    public async Task Lists_from_a_spreadsheet_are_read_whole_or_not_at_all()
    {
        var c = await Company.Create(api, "beta");
        var pay = Pay("beta");
        var no = (string)(await c.Hr.Get($"/employees/{c.Officer}"))["employeeNo"]!;
        var read = (await pay.Post("/payroll/salaries/read", new { text = $"{no}\tSTANDARD\t45,000.50\nE-none;STANDARD;1\n{no},x,5\nnonsense", from = "2026-12-01" })).Body!;
        Assert.Equal(["employee", "structure", "format"], read["problems"]!.AsArray().Select(p => (string)p!["code"]!));
        Assert.Empty(read["changes"]!.AsArray());
        read = (await pay.Post("/payroll/salaries/read", new { text = $"{no}\tSTANDARD\t45,000.50", from = "2026-12-01" })).Body!;
        Assert.Equal(45_000.50m, read["changes"]![0]!["parts"]!.AsArray().Sum(p => (decimal)p!["amount"]!));
        await Salary(c, "2026-12-01", (c.Officer, 45_000.50m));
        await pay.Refused("salary.order", "/payroll/salaries/check", (await Wish(pay, c.Officer, "2026-11-01")));

        Assert.Equal(0, (int)(await pay.Post("/payroll/inputs/import", new { month = "2026-12-01", text = $"{no},OTHER_CUT,500\n{no},BASIC,5" })).Body!["added"]!);
        Assert.Equal(1, (int)(await pay.Post("/payroll/inputs/import", new { month = "2026-12-01", text = $"{no},OTHER_CUT,500", note = "Lost card" })).Body!["added"]!);
        var row = (await pay.Get("/payroll/inputs?month=2026-12-01")).AsArray().Single()!;
        Assert.Equal((500m, "Imported"), ((decimal)row["amount"]!, (string)row["origin"]!));

        // Returned, changed and sent again: every approval counts only for what was seen.
        var run = await pay.Create("/payroll/runs", new { month = "2026-12-01" });
        var request = await pay.Create($"/payroll/runs/{run}/submit", new { }, "requestId");
        await pay.Refused("payroll.month_closed", "/payroll/inputs/import", new { month = "2026-12-01", text = $"{no},OTHER_CUT,1" });
        var head = api.As("beta", "head", null, Roles.HrHead);
        Assert.Equal(200, (await head.Decide(request, "return", "No fines")).Status);
        await pay.Ok(HttpMethod.Delete, $"/payroll/inputs/{row["id"]}");
        await pay.Refused("payroll.returned", $"/payroll/runs/{run}", null, HttpMethod.Delete);
        Assert.Equal(request, await pay.Create($"/payroll/runs/{run}/submit", new { }, "requestId"));
        await c.Approve(request);
        Assert.Equal("Approved", (string)(await pay.Get($"/payroll/runs/{run}"))["state"]!);
    }

    private static async Task<object> Wish(Caller pay, Guid who, string from) =>
        new[] { new { employmentId = who, structureId = await Find(pay, "/payroll/setup", "structures", "STANDARD"), gross = 50_000, from } };
}

public class ExpenseTests(Api api) : IClassFixture<Api>
{
    private Caller Me(Company c) => api.As(c.Tenant, "officer" + c.Officer, c.Officer);

    private static async Task<Guid> Upload(Caller me, string text)
    {
        var file = new ByteArrayContent([0xFF, 0xD8, 0xFF, .. System.Text.Encoding.UTF8.GetBytes(text)]);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        var (status, body) = await me.SendContent(HttpMethod.Post, "/expenses/receipts", new MultipartFormDataContent { { file, "file", "bill.jpg" } });
        Assert.True(status == 201, body?.ToString());
        return (Guid)body!["id"]!;
    }

    [Fact]
    public async Task A_trip_with_an_advance_is_settled_with_its_claim()
    {
        var c = await Company.Create(api);
        var (me, pay) = (Me(c), api.As("alpha", "pay1", null, Roles.Payroll));
        var setup = await me.Get("/expenses/setup");
        Guid Of(string list, string code) => (Guid)setup[list]!.AsArray().Single(x => (string)x!["code"]! == code)!["id"]!;
        object Trip(decimal advance) => new
        {
            purpose = "Fair", destination = "Chattogram", from = "2026-12-20", to = "2026-12-22", rateId = Of("rates", "CITY"), estimate = 6_000, advance,
            legs = new[] { new { date = "2026-12-20", from = "Dhaka", to = "Chattogram", by = "Train" } },
        };
        await me.Refused("travel.advance", "/trips", Trip(10_501));
        var (_, trip) = await me.Post("/trips", Trip(10_000));
        var id = (Guid)trip!["id"]!;
        object Claim(decimal hotel, Guid? receipt, decimal days = 3) => new
        {
            title = "Fair", tripId = id, allowanceDays = days,
            lines = new object[]
            {
                new { date = "2026-12-20", typeId = Of("types", "HOTEL"), amount = hotel, receiptId = receipt },
                new { date = "2026-12-24", typeId = Of("types", "OTHER"), currency = "USD", foreign = 10, rate = 122.5 },
            },
        };
        Assert.Equal(404, (await me.Post("/expenses/claims", Claim(1_000, null))).Status); // not approved yet
        await c.Approve((Guid)trip["requestId"]!);
        Assert.Equal(403, (await me.Post($"/trips/{id}/advance", new { on = "2026-12-19" })).Status);
        await pay.Ok(HttpMethod.Post, $"/trips/{id}/advance", new { on = "2026-12-19" });

        var receipt = await Upload(me, "Hotel " + id);
        await me.Refused("expense.days", "/expenses/claims", Claim(1_000, receipt, 3.5m));
        var check = (await me.Post("/expenses/claims/check", Claim(4_000, receipt))).Body!;
        // 4,000 + 1,225 + 3 × 1,500 − 10,000
        Assert.Equal(-275, (decimal)check["payable"]!);
        Assert.Equal(["NoReceipt", "OutsideTrip"], check["findings"]!.AsArray().Select(f => (string)f!["code"]!));
        var (_, claim) = await me.Post("/expenses/claims", Claim(4_000, receipt));
        await me.Refused("expense.trip_claimed", "/expenses/claims", Claim(1, null));

        // The one who decides can open the receipt; another manager cannot.
        Assert.Equal(200, await c.Boss.Status($"/expenses/receipts/{receipt}"));
        Assert.Equal(404, await c.NewBoss.Status($"/expenses/receipts/{receipt}"));
        await c.Approve((Guid)claim!["requestId"]!);
        Assert.Equal(409, (await me.Post($"/trips/{id}/cancel", new { })).Status);

        // The same bill in a second claim is pointed out.
        var twin = await Upload(me, "Hotel " + id);
        var second = (await me.Post("/expenses/claims/check", new { title = "Again", lines = new[] { new { date = "2026-12-20", typeId = Of("types", "HOTEL"), amount = 4_000, receiptId = twin } } })).Body!;
        Assert.Equal("ReceiptUsed", (string)second["findings"]!.AsArray().Single()!["code"]!);
        await pay.File("/expenses/journal.xlsx?from=2026-12-01&to=2026-12-31");
        Assert.Equal(403, (await me.Send(HttpMethod.Get, "/expenses/claims?all=true")).Status);
    }

    [Fact]
    public async Task A_company_card_is_explained_once_and_what_was_private_comes_back()
    {
        var c = await Company.Create(api);
        var (me, pay) = (Me(c), api.As(c.Tenant, "pay1", null, Roles.Payroll));
        var no = (string)(await c.Hr.Get($"/employees/{c.Officer}"))["employeeNo"]!;
        var mark = Guid.NewGuid().ToString("N");
        async Task<JsonNode> Import(bool save, params object[][] rows)
        {
            using var book = new XLWorkbook();
            var sheet = book.AddWorksheet("Card statement");
            object[][] all = [["EmployeeNo", "Date", "Seller", "Amount", "Reference"], .. rows];
            for (var r = 0; r < all.Length; r++)
                for (var i = 0; i < all[r].Length; i++)
                    sheet.Cell(r + 1, i + 1).Value = all[r][i].ToString();
            using var stream = new MemoryStream();
            book.SaveAs(stream);
            var file = new ByteArrayContent(stream.ToArray());
            return (await pay.SendContent(HttpMethod.Post, $"/expenses/cards/import?save={save}", new MultipartFormDataContent { { file, "file", "s.xlsx" } })).Body!;
        }
        object[] hotel = [no, "2026-11-10", "Hotel", "4500", mark + "1"], shoes = [no, "2026-12-11", "Shoes", "2000", mark + "2"];
        var bad = await Import(true, hotel, [no, "2027-01-01", "", "-1", mark + "1"]);
        Assert.False((bool)bad["isSaved"]!);
        Assert.Equal(4, bad["problems"]!.AsArray().Count);
        Assert.True((bool)(await Import(true, hotel))["isSaved"]!);
        var again = await Import(true, hotel, shoes);
        Assert.Equal((1, 1), ((int)again["rows"]!, (int)again["known"]!));
        Assert.Contains((await me.Get("/matters?days=0"))["items"]!.AsArray(), m => (string)m!["kind"]! == "CardCharges" && (int)m["count"]! == 1); // only the one of November is late

        var open = (await me.Get("/expenses/cards")).AsArray();
        Guid Charge(string seller) => (Guid)open.Single(x => (string)x!["seller"]! == seller)!["id"]!;
        var type = (Guid)(await me.Get("/expenses/setup"))["types"]!.AsArray().Single(x => (string)x!["code"]! == "HOTEL")!["id"]!;
        object Line(Guid? charge, bool isPrivate = false) => new { date = "2026-12-01", typeId = type, amount = 1, chargeId = charge, isPrivate };
        await me.Refused("expense.private", "/expenses/claims", new { title = "Trip", lines = new[] { Line(null, true) } });
        await me.Refused("expense.card_claimed", "/expenses/claims", new { title = "Trip", lines = new[] { Line(Charge("Hotel")), Line(Charge("Hotel")) } });
        Assert.Equal(404, (await c.Boss.Post("/expenses/claims", new { title = "Trip", lines = new[] { Line(Charge("Hotel")) } })).Status);
        var claim = (await me.Post("/expenses/claims", new { title = "Trip", lines = new[] { Line(Charge("Hotel")), Line(Charge("Shoes"), true) } })).Body!;
        var row = (await me.Get("/expenses/claims")).AsArray().Single()!;
        Assert.Equal((4_500m, 6_500m, -2_000m), ((decimal)row["total"]!, (decimal)row["onCard"]!, (decimal)row["payable"]!));
        await me.Refused("expense.card_claimed", "/expenses/claims", new { title = "Trip", lines = new[] { Line(Charge("Shoes")) } });
        Assert.Equal(409, (await pay.Send(HttpMethod.Delete, $"/expenses/cards/{Charge("Hotel")}")).Status);
        await c.Approve((Guid)claim["requestId"]!);
        Assert.All((await pay.Get("/expenses/cards?all=true")).AsArray().Where(x => (Guid)x!["employmentId"]! == c.Officer), x => Assert.Equal("Trip", (string)x!["claim"]!));
        Assert.Equal(403, await me.Status("/expenses/cards?all=true"));
    }

    [Fact]
    public async Task Kilometres_of_the_own_car_make_the_amount()
    {
        var c = await Company.Create(api);
        var (me, pay) = (Me(c), api.As(c.Tenant, "pay1", null, Roles.Payroll));
        var code = Guid.NewGuid().ToString("N")[..8];
        var type = await pay.Create("/expenses/types", new { code, rules = new { name = "Own car", isActive = true, perKilometre = 12.5 } });
        object Claim(decimal? kilometres) => new { title = "Visits", lines = new[] { new { date = "2026-12-10", typeId = type, amount = 99_999, more = new { kilometres } } } };
        await me.Refused("expense.kilometres", "/expenses/claims/check", Claim(null));
        Assert.Equal(531.25m, (decimal)(await me.Post("/expenses/claims/check", Claim(42.5m))).Body!["payable"]!);
        await pay.Refused("expense.type", $"/expenses/types/{type}", new { name = "Own car", isActive = false, perKilometre = 0 }, HttpMethod.Put);
        await pay.Ok(HttpMethod.Put, $"/expenses/types/{type}", new { name = "Own car", isActive = false });
    }

    [Fact]
    public async Task The_assistant_reads_a_receipt_and_keeps_only_what_can_be_right()
    {
        var c = await Company.Create(api);
        var me = Me(c);
        var receipt = await Upload(me, "Taxi");
        api.Model.Answer = (messages, _) =>
        {
            Assert.Contains(messages.Last().Contents, x => x is DataContent { MediaType: "image/jpeg" });
            return new TextContent(JsonSerializer.Serialize(new { seller = "City Taxi", date = "2031-01-01", total = 420.0, currency = "BDT", typeCode = "TRANSPORT" }));
        };
        var read = (await me.Post($"/expenses/receipts/{receipt}/read", new { })).Body!;
        Assert.Equal(("City Taxi", null, 420m), ((string?)read["seller"], (string?)read["date"], (decimal)read["total"]!));
        Assert.Equal(404, (await c.Boss.Post($"/expenses/receipts/{receipt}/read", new { })).Status);
    }
}
