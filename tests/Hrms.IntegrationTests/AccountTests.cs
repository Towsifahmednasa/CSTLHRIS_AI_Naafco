using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Hrms.Accounts;
using Hrms.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.IntegrationTests;

public class AccountTests(Api api) : IClassFixture<Api>
{
    private const string Own = "my own long password";
    private Caller Administrator => api.As("alpha", "root", null, Roles.Administrator);

    private Task<(int Status, JsonNode? Body)> SignIn(string user, string password, string? newPassword = null, string company = "alpha") =>
        new Caller(api.CreateClient()).Post("/sign-in", new { company, userName = user, password, newPassword });

    private Caller With(JsonNode? answer)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (string)answer!["token"]!);
        return new Caller(client);
    }

    private async Task<(string User, Guid Id, string Password)> NewAccount(Guid? employment = null, params string[] roles)
    {
        var user = "u" + Guid.NewGuid().ToString("N")[..8];
        var (status, body) = await Administrator.Post("/accounts", new { userName = user.ToUpperInvariant(), displayName = "Rahim", employmentId = employment, roles });
        Assert.Equal(201, status);
        return (user, (Guid)body!["id"]!, (string)body["temporaryPassword"]!);
    }

    [Fact]
    public async Task A_new_account_must_choose_its_own_password_and_then_gets_its_role()
    {
        var a = await NewAccount(null, Roles.HrAdmin);
        Assert.Equal("signin.new_password", (string)(await SignIn(a.User, a.Password)).Body!["code"]!);
        Assert.Equal("account.password_short", (string)(await SignIn(a.User, a.Password, "short")).Body!["code"]!);
        var (status, answer) = await SignIn(a.User, a.Password, Own);
        Assert.Equal(200, status);
        var me = await With(answer).Get("/me");
        Assert.Equal((a.User, "Rahim", "HrAdmin"), ((string)me["userId"]!, (string)me["displayName"]!, (string)me["roles"]![0]!));
        await With(answer).Get("/employees");
        Assert.Equal(422, (await SignIn(a.User, a.Password)).Status);
        Assert.Equal(200, (await SignIn(a.User, Own)).Status);
    }

    [Fact]
    public async Task Every_wrong_sign_in_gets_the_same_answer()
    {
        var a = await NewAccount();
        var answers = new[]
        {
            await SignIn(a.User, "wrong password"), await SignIn("nobody", "wrong password"),
            await SignIn(a.User, a.Password, company: "beta"), await SignIn(a.User, a.Password, company: "unknown"),
        };
        Assert.All(answers, x => Assert.Equal((422, "signin.failed"), (x.Status, (string)x.Body!["code"]!)));
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_even_for_the_right_one()
    {
        var a = await NewAccount();
        await SignIn(a.User, a.Password, Own);
        for (var i = 0; i < 5; i++)
            await SignIn(a.User, "wrong password");
        Assert.Equal("signin.failed", (string)(await SignIn(a.User, Own)).Body!["code"]!);
    }

    [Fact]
    public async Task The_same_person_can_sign_in_twice_at_the_same_moment()
    {
        var a = await NewAccount();
        await SignIn(a.User, a.Password, Own);
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => SignIn(a.User, Own)));
        Assert.All(answers, x => Assert.Equal(200, x.Status));
    }

    [Fact]
    public async Task Closing_an_account_or_changing_its_role_ends_its_session()
    {
        var a = await NewAccount(null, Roles.HrAdmin);
        var first = With((await SignIn(a.User, a.Password, Own)).Body);
        await first.Get("/me");
        Assert.Equal(200, (await Administrator.Send(HttpMethod.Put, $"/accounts/{a.Id}", new { userName = a.User, displayName = "Rahim", roles = Array.Empty<string>(), isActive = true })).Status);
        Assert.Equal(401, (await first.Send(HttpMethod.Get, "/me")).Status);

        var second = With((await SignIn(a.User, Own)).Body);
        Assert.Equal(0, (int)(await second.Get("/employees"))["total"]!);
        Assert.Equal(200, (await Administrator.Send(HttpMethod.Put, $"/accounts/{a.Id}", new { userName = a.User, displayName = "Rahim", roles = Array.Empty<string>(), isActive = false })).Status);
        Assert.Equal(401, (await second.Send(HttpMethod.Get, "/me")).Status);
        Assert.Equal(422, (await SignIn(a.User, Own)).Status);
    }

    [Fact]
    public async Task Only_an_administrator_manages_accounts_and_an_employee_has_one()
    {
        var c = await Company.Create(api);
        Assert.Equal(403, (await c.Hr.Send(HttpMethod.Get, "/accounts")).Status);
        Assert.Equal(403, (await c.Hr.Post("/accounts", new { userName = "x", displayName = "x" })).Status);
        await NewAccount(c.Officer);
        var second = await Administrator.Post("/accounts", new { userName = "second", displayName = "x", employmentId = c.Officer });
        Assert.Equal((409, "duplicate"), (second.Status, (string)second.Body!["code"]!));
    }

    [Fact]
    public async Task Passwords_are_never_in_the_audit_log()
    {
        var a = await NewAccount();
        await using var services = api.ServicesOf("alpha");
        var db = services.CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>();
        var hash = await db.Set<Account>().Where(x => x.Id == a.Id).Select(x => x.PasswordHash).SingleAsync();
        var log = await db.AuditLogs.Where(l => l.EntityId == a.Id).Select(l => l.Changes).SingleAsync();
        Assert.DoesNotContain(a.Password, log);
        Assert.DoesNotContain(hash[..20], log);
    }
}
