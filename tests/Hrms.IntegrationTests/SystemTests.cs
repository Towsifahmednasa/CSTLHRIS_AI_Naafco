using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using Hrms.Accounts;
using Hrms.Platform;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Hrms.IntegrationTests;

/// <summary>Module 22: who may do what, how people and programs come in, and how the installation is kept. The switches of a company are tried in "gamma", which nobody shares.</summary>
public class SystemTests(Api api) : IClassFixture<Api>, IAsyncLifetime
{
    private const string Own = "my own long password";
    public Task InitializeAsync() { api.Later = default; api.World.Answer = (_, _) => new(HttpStatusCode.OK); return Task.CompletedTask; }
    public Task DisposeAsync() => InitializeAsync();

    private Caller Administrator(string tenant = "alpha") => api.As(tenant, "root", null, Roles.Administrator);
    private Caller Public => new(api.CreateClient());

    private Caller With(string token)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new Caller(client);
    }

    private static object Role(params (string Area, string Role, bool CanChange)[] grants) =>
        new { name = "R" + Guid.NewGuid().ToString("N")[..8], grants = grants.Select(g => new { area = g.Area, role = g.Role, canChange = g.CanChange }) };

    private async Task<(string User, Guid Id, string Token)> Person(string tenant = "alpha", Guid? employment = null, string[]? roles = null, Guid[]? own = null)
    {
        var user = "s" + Guid.NewGuid().ToString("N")[..8];
        var (status, made) = await Administrator(tenant).Post("/accounts", new { userName = user, displayName = "Rahim", employmentId = employment, roles = roles ?? [], customRoleIds = own ?? [] });
        Assert.True(status == 201, made?.ToString());
        var (_, entered) = await Public.Post("/sign-in", new { company = tenant, userName = user, password = (string)made!["temporaryPassword"]!, newPassword = Own });
        return (user, (Guid)made["id"]!, (string)entered!["token"]!);
    }

    private Task<(int Status, JsonNode? Body)> SignIn(string user, string? code = null, string password = Own, string company = "alpha", string? newPassword = null) =>
        Public.Post("/sign-in", new { company, userName = user, password, code, newPassword });

    [Fact]
    public void Every_address_of_the_api_belongs_to_an_area_or_is_open_on_purpose()
    {
        var paths = api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().Select(e => "/" + e.RoutePattern.RawText!.TrimStart('/')).Where(p => p.StartsWith("/api/v1/")).Select(p => p["/api/v1".Length..]).Distinct().ToList();
        Assert.True(paths.Count > 300);
        Assert.DoesNotContain(paths, p => Areas.OfPath(p) is null && !Areas.IsOpen(p));
        Assert.DoesNotContain(paths, p => Areas.OfPath(p) is not null && Areas.IsOpen(p));
    }

    [Fact]
    public async Task An_own_role_counts_only_in_its_area_and_only_as_far_as_it_goes()
    {
        var c = await Company.Create(api);
        var root = Administrator();
        await root.Refused("role.grant", "/access/roles", Role(("assistant", Roles.HrAdmin, true)));
        await root.Refused("role.grant", "/access/roles", Role(("leave", Roles.Administrator, true)));
        await root.Refused("role.empty", "/access/roles", Role());
        Assert.Equal(403, (await c.Hr.Post("/access/roles", Role(("leave", Roles.HrAdmin, true)))).Status);

        var reads = await root.Create("/access/roles", Role(("employees", Roles.HrAdmin, false)));
        var me = await Person(own: [reads]);
        var caller = With(me.Token);
        Assert.Equal((string)(await c.Hr.Get($"/employees/{c.Officer}/personal"))["email"]!, (string)(await caller.Get($"/employees/{c.Officer}/personal"))["email"]!);
        Assert.Equal(403, (await caller.Send(HttpMethod.Put, $"/employees/{c.Officer}/personal", new { fullName = "Other" })).Status);
        Assert.Equal(403, (await caller.Post("/employees", Company.Person("New", c.OfficerSeat, c.Manager))).Status);
        // Not in any other area, and not where decisions and salaries are.
        Assert.Equal(403, await caller.Status("/organization/planned"));
        Assert.Equal(403, await caller.Status("/accounts"));
        Assert.Equal(403, await caller.Status("/access/roles"));
        Assert.Empty((await caller.Get("/me"))["roles"]!.AsArray());
        var grant = Assert.Single((await caller.Get("/me"))["grants"]!.AsArray())!;
        Assert.Equal(("employees", "HrAdmin", false), ((string)grant["area"]!, (string)grant["role"]!, (bool)grant["canChange"]!));

        // A change counts for the open session at once.
        await root.Ok(HttpMethod.Put, $"/access/roles/{reads}", Role(("organization", Roles.HrAdmin, true)));
        Assert.Equal(404, await caller.Status($"/employees/{c.Officer}/personal"));
        Assert.Equal(201, (await caller.Post("/organization/lists", new { kind = "Location", code = Guid.NewGuid().ToString("N")[..8], name = "Place" })).Status);

        var (status, body) = await root.Send(HttpMethod.Delete, $"/access/roles/{reads}");
        Assert.Equal((422, "role.used"), (status, (string)body!["code"]!));
    }

    [Fact]
    public async Task A_role_for_one_branch_reaches_the_people_of_that_branch_and_no_setting()
    {
        var (c, other) = (await Company.Create(api), await Company.Create(api));
        var root = Administrator();
        var branch = await c.Hr.Create("/organization/departments", new { code = Guid.NewGuid().ToString("N")[..8], name = "Branch" });
        var below = await c.Hr.Create("/organization/departments", new { code = Guid.NewGuid().ToString("N")[..8], name = "Shop", parentId = branch });
        var grade = (Guid)(await c.Hr.Get("/organization/grades")).AsArray()[0]!["id"]!;
        var shopSeat = await c.Hr.Create("/organization/positions", new { code = Guid.NewGuid().ToString("N")[..8], title = "Seller", departmentId = below, gradeId = grade, approvedHeadcount = 9 });
        var seller = await c.Hr.Create("/employees", Company.Person("Branch Seller", shopSeat, c.Manager));

        object Role(string area, string role = Roles.HrAdmin) => new { name = "Branch HR " + Guid.NewGuid().ToString("N")[..8], grants = new[] { new { area, role, canChange = true } }, unitIds = new[] { branch } };
        await root.Refused("role.limited", "/access/roles", Role("payroll", Roles.Payroll));
        await root.Refused("not_found", "/access/roles", new { name = "x", grants = new[] { new { area = "leave", role = Roles.HrAdmin, canChange = true } }, unitIds = new[] { Guid.NewGuid() } });
        var roles = new[] { await root.Create("/access/roles", Role("employees")), await root.Create("/access/roles", Role("leave")), await root.Create("/access/roles", Role("attendance")) };
        var caller = With((await Person(own: roles)).Token);
        Assert.All((await caller.Get("/me"))["grants"]!.AsArray(), g => Assert.True((bool)g!["isLimited"]! && g["positions"] is null));

        // The people of the branch and of what is below it, and nobody else.
        Assert.Equal(["Branch Seller"], (await caller.Get("/employees"))["items"]!.AsArray().Select(e => (string)e!["fullName"]!));
        Assert.True((bool)(await caller.Get($"/employees/{seller}"))["mayEnter"]!);
        Assert.Equal(200, await caller.Status($"/employees/{seller}/personal"));
        Assert.Equal(200, await caller.Status($"/employees/{seller}/documents"));
        foreach (var path in new[] { "", "/personal", "/documents", "/clearance" })
            Assert.Equal(404, await caller.Status($"/employees/{c.Officer}{path}"));
        Assert.Empty((await caller.Get($"/employees/{c.Officer}/tasks")).AsArray());
        Assert.Equal(403, (await caller.Send(HttpMethod.Put, $"/employees/{c.Officer}/personal", new { fullName = "Other" })).Status);
        await caller.Ok(HttpMethod.Put, $"/employees/{seller}/personal", new { fullName = "Branch Seller", email = "seller@example.com" });

        // New people only on the positions of the branch.
        Assert.Equal(403, (await caller.Post("/employees", Company.Person("New", c.OfficerSeat, c.Manager))).Status);
        var second = await caller.Create("/employees", Company.Person("Second Seller", shopSeat, seller));
        Assert.Equal(404, (await caller.Post("/employee-changes", c.Transfer())).Status);

        await c.Hr.Ok(HttpMethod.Post, "/leave/years/2026");
        var kinds = (await caller.Get("/leave/types")).AsArray();
        var casual = (Guid)kinds.Single(k => (string)k!["code"]! == "CASUAL")!["id"]!;
        object Leave(Guid who) => new { employmentId = who, leaveTypeId = casual, from = "2026-12-30", to = "2026-12-30", reason = "Family" };
        Assert.Equal(403, (await caller.Post("/leave/requests", Leave(other.Officer))).Status);
        Assert.Equal(202, (await caller.Post("/leave/requests", Leave(second))).Status);
        Assert.Equal(403, (await caller.Post("/leave/adjustments", new { employmentId = c.Officer, leaveTypeId = casual, year = 2026, days = 1, note = "x" })).Status);
        Assert.All((await caller.Get("/leave/requests?from=2026-12-01&to=2026-12-31")).AsArray(), r => Assert.Equal(second, (Guid)r!["employmentId"]!));
        Assert.Equal(2, (int)(await caller.Get("/leave/balances/all"))["total"]!);
        Assert.Equal(2, (int)(await caller.Get("/attendance/summary?month=2026-12-01"))["total"]!);
        await caller.Ok(HttpMethod.Put, "/attendance/roster", new { items = new[] { new { employmentId = seller, date = "2026-12-29" } } });
        Assert.Equal(403, (await caller.Send(HttpMethod.Put, "/attendance/roster", new { items = new[] { new { employmentId = c.Officer, date = "2026-12-29" } } })).Status);

        // Nothing that is for the whole company.
        Assert.Equal(403, (await caller.Post("/leave/years/2026", new { })).Status);
        Assert.Equal(403, (await caller.Post("/attendance/imports", new { text = "x" })).Status);
        Assert.Equal(403, await caller.Status("/task-templates"));
        Assert.Equal(403, await caller.Status("/organization/planned"));
    }

    [Fact]
    public async Task A_claim_in_the_token_of_another_provider_gives_no_own_role()
    {
        var token = new JsonWebTokenHandler().ReadJsonWebToken((await Person()).Token);
        Assert.DoesNotContain(token.Claims, c => c.Type == "grant");
        Assert.Equal(403, await api.As("alpha", "x", null, "grant").Status("/organization/planned"));
    }

    [Fact]
    public async Task What_the_company_has_switched_off_answers_nobody()
    {
        var root = Administrator("gamma");
        var hr = api.As("gamma", "hr1", null, Roles.HrAdmin);
        Assert.Equal(200, await hr.Status("/training/courses"));
        Assert.Equal(422, (await root.Send(HttpMethod.Put, "/company/areas", new { off = new[] { "employees" } })).Status);
        await root.Ok(HttpMethod.Put, "/company/areas", new { off = new[] { "training", "recruitment" } });
        try
        {
            var (status, body) = await hr.Send(HttpMethod.Get, "/training/courses");
            Assert.Equal((422, "area.off"), (status, (string)body!["code"]!));
            Assert.Equal(422, await Public.Status("/careers/gamma"));
            Assert.Equal(["recruitment", "training"], (await hr.Get("/me"))["off"]!.AsArray().Select(a => (string)a!).Order());
            Assert.Equal(200, await hr.Status("/employees"));
            Assert.Equal(200, await api.As("alpha", "hr1", null, Roles.HrAdmin).Status("/training/courses"));
        }
        finally
        {
            await root.Ok(HttpMethod.Put, "/company/areas", new { off = Array.Empty<string>() });
        }
        Assert.Equal(200, await hr.Status("/training/courses"));
    }

    [Fact]
    public async Task The_second_step_needs_the_phone_and_a_code_works_once()
    {
        var me = await Person();
        var caller = With(me.Token);
        Assert.Equal("sign.password", (string)(await caller.Post("/me/security/app", new { password = "wrong password" })).Body!["code"]!);
        var secret = (string)(await caller.Post("/me/security/app", new { password = Own })).Body!["secret"]!;
        // Not yet: the app has not proved itself.
        Assert.NotNull((await SignIn(me.User)).Body!["token"]);
        await caller.Refused("signin.code_wrong", "/me/security/app/confirm", new { code = "000000x" });
        var code = OneTimeCode.At(secret, api.Now);
        var spare = (await caller.Post("/me/security/app/confirm", new { code })).Body!["recoveryCodes"]!.AsArray().Select(c => (string)c!).ToList();
        Assert.Equal(10, spare.Count);

        Assert.Equal("signin.code", (string)(await SignIn(me.User)).Body!["code"]!);
        Assert.Equal("signin.code_wrong", (string)(await SignIn(me.User, code)).Body!["code"]!); // used for the confirmation
        api.Later = TimeSpan.FromMinutes(1);
        code = OneTimeCode.At(secret, api.Now + api.Later);
        Assert.NotNull((await SignIn(me.User, code)).Body!["token"]);
        Assert.Equal("signin.code_wrong", (string)(await SignIn(me.User, code)).Body!["code"]!);
        Assert.NotNull((await SignIn(me.User, spare[0].ToUpperInvariant())).Body!["token"]);
        Assert.Equal("signin.code_wrong", (string)(await SignIn(me.User, spare[0])).Body!["code"]!);

        // Whoever knows only the password cannot try all codes, nor set another password.
        Assert.Equal("signin.code", (string)(await SignIn(me.User, newPassword: "another long password")).Body!["code"]!);
        for (var i = 0; i < 4; i++)
            await SignIn(me.User, "111111");
        Assert.Equal("signin.failed", (string)(await SignIn(me.User, spare[1])).Body!["code"]!);

        await Administrator().Ok(HttpMethod.Post, $"/accounts/{me.Id}/app/reset");
        Assert.Equal(401, await caller.Status("/me"));
        api.Later = TimeSpan.FromMinutes(20);
        Assert.NotNull((await SignIn(me.User)).Body!["token"]);
        var kinds = (await Administrator().Get($"/access/events?userId={me.User}"))["items"]!.AsArray().Select(e => (string)e!["kind"]!).ToHashSet();
        Assert.Superset(new HashSet<string> { "SignedIn", "WrongCode", "Locked", "SecondStepOn", "SecondStepReset", "RecoveryCodeUsed" }, kinds);
    }

    [Fact]
    public async Task A_company_can_ask_for_the_second_step_and_for_longer_passwords()
    {
        var root = Administrator("gamma");
        object Rules(string who, int least) => new { data = new { leastPassword = least, sessionHours = 8, secondStep = who, onlySso = false, sso = new { isOn = false, authority = "", clientId = "", claim = "email", buttonText = "" } } };
        var plain = await Person("gamma");
        var keeper = await Person("gamma", roles: [Roles.Payroll]);
        Assert.Equal(422, (await root.Send(HttpMethod.Put, "/access/security", Rules("Nobody", 8))).Status);
        await root.Ok(HttpMethod.Put, "/access/security", Rules("Privileged", 30));
        try
        {
            Assert.NotNull((await SignIn(plain.User, company: "gamma")).Body!["token"]);
            await With(plain.Token).Refused("account.password_short", "/me/security/password", new { password = Own, newPassword = "twenty characters!!!" });
            var (_, changed) = await With(plain.Token).Post("/me/security/password", new { password = Own, newPassword = "a password of more than thirty letters" });
            Assert.Equal(401, await With(plain.Token).Status("/me"));
            Assert.Equal(200, await With((string)changed!["token"]!).Status("/me"));

            var (_, offer) = await SignIn(keeper.User, company: "gamma");
            Assert.Null(offer!["token"]);
            var secret = (string)offer["connect"]!["secret"]!;
            Assert.Contains(secret, (string)offer["connect"]!["address"]!);
            var (_, entered) = await SignIn(keeper.User, OneTimeCode.At(secret, api.Now), company: "gamma");
            Assert.Equal(10, entered!["recoveryCodes"]!.AsArray().Count);
            await With((string)entered["token"]!).Refused("security.app_needed", "/me/security/app/remove", new { password = Own });
        }
        finally
        {
            await root.Ok(HttpMethod.Put, "/access/security", Rules("Nobody", 12));
        }
    }

    [Fact]
    public async Task Somebody_comes_in_through_the_provider_of_the_company_and_nobody_else_does()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "k1" };
        const string issuer = "https://login.example.com/one";
        var (subject, email, nonce, audience, signer) = ("sub-" + Guid.NewGuid(), "", "", "hrms-app", new SigningCredentials(key, SecurityAlgorithms.RsaSha256));
        var forms = new List<string>();
        api.World.Answer = (request, body) => request.RequestUri!.AbsolutePath switch
        {
            "/one/.well-known/openid-configuration" => Json(new { issuer, authorization_endpoint = issuer + "/authorize", token_endpoint = issuer + "/token", jwks_uri = issuer + "/keys" }),
            "/one/keys" => Json(new { keys = new[] { new { kty = "RSA", use = "sig", kid = "k1", alg = "RS256", n = Base64UrlEncoder.Encode(rsa.ExportParameters(false).Modulus), e = Base64UrlEncoder.Encode(rsa.ExportParameters(false).Exponent) } } }),
            "/one/token" => Json(new { access_token = "x", token_type = "Bearer", id_token = Token(body) }),
            _ => new(HttpStatusCode.NotFound),
        };
        static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
        string Token(string body)
        {
            forms.Add(body);
            return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = issuer, Audience = audience, Expires = DateTime.UtcNow.AddMinutes(5), SigningCredentials = signer,
                Subject = new ClaimsIdentity([new("sub", subject), new("email", email), new("nonce", nonce)]),
            });
        }

        var root = Administrator("gamma");
        var me = await Person("gamma");
        email = me.User;
        object Rules(bool isOn, bool only = false) => new { data = new { leastPassword = 12, sessionHours = 10, secondStep = "Nobody", onlySso = only, sso = new { isOn, authority = issuer, clientId = "hrms-app", claim = "email", buttonText = "Company account" } }, ssoSecret = isOn ? "the secret" : null };
        Assert.Equal(422, (await root.Send(HttpMethod.Put, "/access/security", new { data = new { leastPassword = 12, sessionHours = 10, secondStep = "Nobody", onlySso = false, sso = new { isOn = true, authority = "http://login.example.com", clientId = "a", claim = "email", buttonText = "b" } }, ssoSecret = "s" })).Status);
        Assert.False((bool)(await Public.Get("/sso/gamma"))["isOn"]!);
        await root.Ok(HttpMethod.Put, "/access/security", Rules(true));
        Assert.DoesNotContain("the secret", (await root.Get("/access/security")).ToString());
        try
        {
            async Task<(HttpClient Browser, string End)> Go(string? state = null)
            {
                var browser = api.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
                var start = await browser.GetAsync("/api/v1/sso/gamma/start");
                var way = QueryHelpers.ParseQuery(start.Headers.Location!.Query);
                Assert.StartsWith(issuer + "/authorize?", start.Headers.Location.ToString());
                Assert.Equal("S256", way["code_challenge_method"]);
                nonce = nonce == "wrong" ? nonce : way["nonce"]!;
                var back = await browser.GetAsync($"/api/v1/sso/callback?code=abc&state={state ?? way["state"]}");
                return (browser, back.Headers.Location!.ToString());
            }
            static async Task<JsonNode?> Change(HttpClient browser, string end) =>
                await (await browser.PostAsJsonAsync("/api/v1/sso/ticket", new { ticket = Uri.UnescapeDataString(end["/#sso=".Length..]) })).Content.ReadFromJsonAsync<JsonNode>();

            var (first, end) = await Go();
            Assert.StartsWith("/#sso=", end);
            Assert.Contains("client_secret=the+secret", forms[0]);
            Assert.Contains("code_verifier=", forms[0]);
            // The address alone is worth nothing in another browser, and in its own only once.
            Assert.Null((await Change(api.CreateClient(), end))!["token"]);
            var token = (string)(await Change(first, end))!["token"]!;
            Assert.Equal(me.User, (string)(await With(token).Get("/me"))["userId"]!);
            Assert.Null((await Change(first, end))!["token"]);

            // From now on the person at the provider counts, whatever the provider calls them.
            email = "renamed@example.com";
            Assert.StartsWith("/#sso=", (await Go()).End);
            (subject, email) = ("somebody else", me.User);
            Assert.Equal("/#sso-problem=signin.sso_unknown", (await Go()).End);
            (subject, email) = ("nobody", "nobody");
            Assert.Equal("/#sso-problem=signin.sso_unknown", (await Go()).End);

            Assert.Equal("/#sso-problem=signin.sso_failed", (await Go("wrong")).End);
            (nonce, email) = ("wrong", me.User);
            Assert.Equal("/#sso-problem=signin.sso_failed", (await Go()).End);
            nonce = "";
            audience = "another program";
            Assert.Equal("/#sso-problem=signin.sso_failed", (await Go()).End);
            audience = "hrms-app";
            using var other = RSA.Create(2048);
            signer = new(new RsaSecurityKey(other) { KeyId = "k1" }, SecurityAlgorithms.RsaSha256);
            Assert.Equal("/#sso-problem=signin.sso_failed", (await Go()).End);

            // Passwords only for administrators.
            await root.Ok(HttpMethod.Put, "/access/security", Rules(true, true));
            Assert.Equal("signin.only_sso", (string)(await SignIn(me.User, company: "gamma")).Body!["code"]!);
        }
        finally
        {
            await root.Ok(HttpMethod.Put, "/access/security", Rules(false));
        }
    }

    private async Task<(int Status, JsonNode? Body)> Enter(string id, string secret, bool basic = false)
    {
        var client = api.CreateClient();
        var form = new Dictionary<string, string> { ["grant_type"] = "client_credentials" };
        if (basic)
            client.DefaultRequestHeaders.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{id}:{secret}")));
        else
            (form["client_id"], form["client_secret"]) = (id, secret);
        var answer = await client.PostAsync("/api/v1/oauth/token", new FormUrlEncodedContent(form));
        return ((int)answer.StatusCode, await answer.Content.ReadFromJsonAsync<JsonNode>());
    }

    [Fact]
    public async Task Another_program_gets_in_with_its_secret_and_may_do_what_its_role_allows()
    {
        var c = await Company.Create(api);
        var root = Administrator();
        var role = await root.Create("/access/roles", Role(("employees", Roles.HrAdmin, false)));
        Assert.Equal(422, (await root.Post("/access/clients", new { name = "Accounts", roleId = role, expiresOn = "2026-12-01" })).Status);
        var (_, made) = await root.Post("/access/clients", new { name = "Accounts", roleId = role, expiresOn = "2027-01-31" });
        var (id, clientId, secret) = ((Guid)made!["id"]!, (string)made["clientId"]!, (string)made["secret"]!);
        Assert.DoesNotContain(secret, (await root.Get("/access/clients")).ToString());

        Assert.Equal(401, (await Enter(clientId, "wrong")).Status);
        Assert.Equal(401, (await Enter("nobody.abc", secret)).Status);
        Assert.Equal(401, (await Enter(clientId.Replace("alpha", "beta"), secret)).Status);
        var (status, entered) = await Enter(clientId, secret);
        Assert.Equal((200, "Bearer"), (status, (string)entered!["token_type"]!));
        var program = With((string)entered["access_token"]!);
        Assert.True((int)(await program.Get("/employees"))["total"]! >= 3);
        Assert.Equal(200, await program.Status($"/employees/{c.Officer}/personal"));
        Assert.Equal(403, (await program.Post("/employees", Company.Person("New", c.OfficerSeat, c.Manager))).Status);
        Assert.Equal(403, await program.Status("/access/clients"));

        // A new secret, with a week in which the old one still works.
        var next = (string)(await root.Post($"/access/clients/{id}/secret", new { endOldNow = false })).Body!["secret"]!;
        Assert.Equal(200, (await Enter(clientId, next, basic: true)).Status);
        Assert.Equal(200, (await Enter(clientId, secret)).Status);
        api.Later = TimeSpan.FromDays(8);
        Assert.Equal(401, (await Enter(clientId, secret)).Status);
        Assert.Equal(200, (await Enter(clientId, next)).Status);
        api.Later = TimeSpan.FromDays(60);
        Assert.Equal(401, (await Enter(clientId, next)).Status);
        api.Later = default;

        await root.Post($"/access/clients/{id}/secret", new { endOldNow = true });
        Assert.Equal(401, await program.Status("/employees"));
        Assert.Equal(401, (await Enter(clientId, next)).Status);
    }

    [Fact]
    public async Task A_webhook_brings_signed_news_without_names_and_tries_again()
    {
        var c = await Company.Create(api, "beta");
        var root = Administrator("beta");
        var got = new List<(HttpRequestMessage Request, string Body)>();
        var answer = HttpStatusCode.InternalServerError;
        api.World.Answer = (request, body) => { got.Add((request, body)); return new(answer); };
        foreach (var address in new[] { "http://hook.example.com/a", "https://user:word@hook.example.com", "ftp://x", "" })
            Assert.Equal(422, (await root.Post("/integration/webhooks", new { name = "Payroll", address, events = new[] { "employee.hired" } })).Status);
        await root.Refused("webhook.events", "/integration/webhooks", new { name = "Payroll", address = "https://hook.example.com/a", events = new[] { "salary.changed" } });
        var (_, made) = await root.Post("/integration/webhooks", new { name = "Payroll", address = "https://hook.example.com/a", events = new[] { "employee.hired", "request.decided", "employee.changed" } });
        var (id, key) = ((Guid)made!["id"]!, (string)made["key"]!);

        var hired = await c.Hr.Create("/employees", Company.Person("Nasrin Akter", c.OfficerSeat, c.Manager));
        await api.RunDueWork();
        var (first, text) = Assert.Single(got);
        var data = JsonNode.Parse(text)!;
        Assert.Equal(("employee.hired", hired, "beta"), ((string)data["type"]!, (Guid)data["data"]!["id"]!, (string)data["data"]!["company"]!));
        Assert.DoesNotContain("Nasrin", text);
        string Header(HttpRequestMessage r, string name) => r.Headers.GetValues(name).Single();
        var signed = $"{Header(first, "webhook-id")}.{Header(first, "webhook-timestamp")}.{text}";
        Assert.Equal("v1," + Convert.ToBase64String(HMACSHA256.HashData(Convert.FromBase64String(key["whsec_".Length..]), Encoding.UTF8.GetBytes(signed))), Header(first, "webhook-signature"));

        await api.RunDueWork();
        Assert.Single(got); // not before a minute has passed
        api.Later = TimeSpan.FromMinutes(2);
        answer = HttpStatusCode.NoContent;
        await api.RunDueWork();
        Assert.Equal(Header(first, "webhook-id"), Header(got[1].Request, "webhook-id"));
        var delivery = (await root.Get($"/integration/webhooks/{id}/deliveries"))["items"]![0]!;
        Assert.Equal(("Delivered", 2, 204), ((string)delivery["state"]!, (int)delivery["tries"]!, (int)delivery["status"]!));

        // An approved request tells twice: that it was decided, and what changed.
        var request = await c.Hr.Create("/employee-changes", c.Transfer(), "requestId");
        await c.Approve(request);
        await api.RunDueWork();
        Assert.Equal(["employee.changed", "request.decided"], got.Skip(2).Select(g => (string)JsonNode.Parse(g.Body)!["type"]!).Order());

        // After eight times the administrator hears of it and can send it again.
        answer = HttpStatusCode.Gone;
        await root.Ok(HttpMethod.Post, $"/integration/webhooks/{id}/test");
        for (var i = 0; i < 8; i++)
        {
            await api.RunDueWork();
            api.Later += TimeSpan.FromDays(1.01);
        }
        delivery = (await root.Get($"/integration/webhooks/{id}/deliveries"))["items"]!.AsArray().Single(d => (string)d!["kind"]! == "test")!;
        Assert.Equal(("Failed", 8, "test"), ((string)delivery["state"]!, (int)delivery["tries"]!, (string)delivery["kind"]!));
        answer = HttpStatusCode.OK;
        await root.Ok(HttpMethod.Post, $"/integration/deliveries/{(Guid)delivery["id"]!}/again");
        await api.RunDueWork();
        Assert.Equal("Delivered", (string)(await root.Get($"/integration/webhooks/{id}/deliveries"))["items"]!.AsArray().Single(d => (string)d!["kind"]! == "test")!["state"]!);
        Assert.Equal(403, await c.Hr.Status("/integration/webhooks"));
        await root.Ok(HttpMethod.Delete, $"/integration/webhooks/{id}");
    }

    [Fact]
    public async Task The_audit_log_shows_each_reader_only_what_they_may_know()
    {
        var c = await Company.Create(api);
        var (root, auditor) = (Administrator(), api.As("alpha", "audit", null, Roles.Auditor));
        var grade = await c.Hr.Create("/organization/grades", new { code = Guid.NewGuid().ToString("N")[..8], name = "First", rank = 1 });
        await c.Hr.Ok(HttpMethod.Put, $"/organization/grades/{grade}", new { code = "x", name = "Second", rank = 1 });
        async Task<JsonNode> Row(Caller who) => (await who.Get($"/audit?entity=Grade&entityId={grade}&action=Modified"))["items"]!.AsArray().Single()!;
        var seen = (await Row(auditor))["changes"]!.AsArray().Single(x => (string)x!["field"]! == "Name")!;
        Assert.Equal(("First", "Second"), ((string)seen["old"]!, (string)seen["new"]!));
        var closed = await Row(root);
        Assert.True((bool)closed["closed"]!);
        Assert.Null(closed["changes"]![0]!["old"]);

        // What an administrator keeps, both may read, with the roles written out and never the password.
        var me = await Person(roles: [Roles.HrAdmin]);
        var made = (await root.Get($"/audit?entity=Account&entityId={me.Id}&action=Added"))["items"]![0]!.ToString();
        Assert.Contains("HrAdmin", made);
        Assert.Contains("***", made);
        // Confidential records stay closed to the auditor alone.
        await api.As("alpha", "head", null, Roles.HrHead).Post("/compliance/cases", new { employmentId = c.Officer, text = "Came late", on = "2026-12-20" });
        var cases = (await auditor.Get("/audit?entity=Discipline"))["items"]!.AsArray();
        Assert.All(cases, x => Assert.True((bool)x!["closed"]!));

        await auditor.File($"/audit/export.xlsx?entity=Grade&entityId={grade}");
        Assert.Equal(403, await c.Hr.Status("/audit"));
        Assert.Equal(403, (await auditor.Post("/access/roles", Role(("leave", Roles.HrAdmin, true)))).Status);
        Assert.Empty((await api.As("beta", "audit", null, Roles.Auditor).Get($"/audit?entityId={grade}"))["items"]!.AsArray());
    }

    [Fact]
    public async Task Own_fields_are_asked_of_every_employee_and_shown_as_decided()
    {
        var c = await Company.Create(api);
        string Code() => "F" + Guid.NewGuid().ToString("N")[..8];
        var (size, secret, colour) = (Code(), Code(), Code());
        object Field(string code, string type, bool shows, object[]? options = null) => new { code, data = new { name = "Shoe size", nameBn = "জুতার মাপ", type, options, isRequired = false, showsToPerson = shows, order = 1 } };
        await c.Hr.Create("/custom-fields", Field(size, "Number", true));
        await c.Hr.Create("/custom-fields", Field(secret, "Date", false));
        var choice = await c.Hr.Create("/custom-fields", Field(colour, "Choice", true, [new { code = "R", name = "Red", nameBn = "লাল" }]));
        await c.Hr.Refused("field.type", "/custom-fields", Field(Code(), "Choice", true));

        var path = $"/employees/{c.Officer}/custom";
        async Task<string?> Put(string code, string? value) => (string?)(await c.Hr.Send(HttpMethod.Put, path, new Dictionary<string, string?> { [code] = value })).Body?["code"];
        Assert.Equal("field.value", await Put(size, "big"));
        Assert.Equal("field.value", await Put(secret, "31/12/2026"));
        Assert.Equal("field.value", await Put(colour, "B"));
        Assert.Equal("field.unknown", await Put("nothing", "1"));
        Assert.Null(await Put(size, "42.5"));
        Assert.Null(await Put(colour, "R"));
        async Task<string> Of(Caller who, params string[] codes) { var all = (await who.Get(path)).AsArray(); return codes.Select(x => (string?)all.SingleOrDefault(f => (string)f!["code"]! == x)?["value"] ?? "-") is var v ? string.Join(' ', v) : ""; }
        Assert.Equal("42.5 R", await Of(c.Hr, size, colour));
        var me = api.As("alpha", "o" + c.Officer, c.Officer);
        Assert.DoesNotContain(secret, (await me.Get(path)).ToString());
        Assert.Equal("42.5 R", await Of(me, size, colour));
        Assert.Equal(403, (await me.Send(HttpMethod.Put, path, new Dictionary<string, string?> { [size] = "1" })).Status);
        Assert.Equal(404, await c.Boss.Status(path));
        Assert.Equal("field.used", (string)(await c.Hr.Send(HttpMethod.Put, $"/custom-fields/{choice}", new { name = "x", type = "Text", isRequired = false, showsToPerson = true, order = 1 })).Body!["code"]!);
        Assert.Null(await Put(size, ""));
        Assert.Equal("-", await Of(c.Hr, size));
    }

    [Fact]
    public async Task An_organisation_comes_from_excel_as_a_whole_or_not_at_all()
    {
        var hr = api.As("alpha", "hr1", null, Roles.HrAdmin);
        static MultipartFormDataContent File(params string[][] rows)
        {
            using var book = new XLWorkbook();
            var sheet = book.AddWorksheet("x");
            for (var r = 0; r < rows.Length; r++)
                for (var c = 0; c < rows[r].Length; c++)
                    sheet.Cell(r + 1, c + 1).SetValue(rows[r][c]);
            using var memory = new MemoryStream();
            book.SaveAs(memory);
            return new() { { new ByteArrayContent(memory.ToArray()), "file", "list.xlsx" } };
        }
        async Task<JsonNode> Send(string list, bool save, params string[][] rows)
        {
            var (status, body) = await hr.SendContent(HttpMethod.Post, $"/organization/import/{list}?save={save}", File(rows));
            Assert.True(status == 200, body?.ToString());
            return body!;
        }
        var x = Guid.NewGuid().ToString("N")[..6];
        await hr.File("/organization/import/Units/template");
        Assert.True((bool)(await Send("Grades", true, ["Code", "Name", "NameBn", "Rank"], ["G" + x, "Officer", "কর্মকর্তা", "3"]))["isSaved"]!);

        string[] head = ["Code", "Name", "Kind", "ParentCode"];
        // The department stands before the company that it belongs to.
        string[] sales = ["S" + x, "Sales", "Department", "C" + x], company = ["C" + x, "Company", "Company", ""];
        var bad = await Send("Units", true, head, sales, company, ["Z" + x, "Lost", "Department", "nowhere"], ["C" + x, "Twice", "Company", ""], ["K" + x, "Odd", "Village", ""]);
        Assert.False((bool)bad["isSaved"]!);
        Assert.Equal(["import.above", "duplicate", "unit.kind"], bad["problems"]!.AsArray().Select(p => (string)p!["code"]!));
        Assert.False((bool)(await Send("Units", false, head, sales, company))["isSaved"]!);
        Assert.True((bool)(await Send("Units", true, head, sales, company))["isSaved"]!);
        var units = (await hr.Get("/organization/departments")).AsArray();
        Assert.Equal((Guid)units.Single(u => (string)u!["code"]! == "C" + x)!["id"]!, (Guid)units.Single(u => (string)u!["code"]! == "S" + x)!["parentId"]!);

        string[] posts = ["Code", "Title", "UnitCode", "GradeCode", "Headcount", "ReportsToCode"];
        Assert.Equal(["import.unknown"], (await Send("Positions", true, posts, ["P" + x, "Officer", "S" + x, "none", "2", ""]))["problems"]!.AsArray().Select(p => (string)p!["code"]!));
        Assert.True((bool)(await Send("Positions", true, posts, ["P" + x, "Officer", "S" + x, "G" + x, "2", "H" + x], ["H" + x, "Head", "S" + x, "G" + x, "1", ""]))["isSaved"]!);
        Assert.Equal(403, (await api.As("alpha", "x", null).SendContent(HttpMethod.Post, "/organization/import/Units", File(head, company))).Status);
    }

    [Fact]
    public async Task The_administrator_sees_how_the_system_is_and_can_try_the_mail_server()
    {
        await api.RunDueWork();
        var root = Administrator("beta");
        var status = await root.Get("/system/status");
        Assert.Equal(0, (int)status["database"]!["missing"]!);
        Assert.True((decimal)status["database"]!["megabytes"]! > 0);
        Assert.Contains(status["work"]!.AsArray(), w => (string)w!["work"]! == "Webhooks" && w["problem"] is null);
        Assert.True((bool)(await root.Get("/system/queues"))["email"]!["isOn"]!);
        Assert.True((bool)(await root.Post("/system/test-email", new { to = "admin@example.com" })).Body!["sent"]!);
        Assert.Contains(api.Post.Sent, m => m.To == "admin@example.com");
        await root.Refused("email.invalid", "/system/test-email", new { to = "nobody" });
        api.Post.Problem = new IOException("No connection");
        Assert.Equal("No connection", (string)(await root.Post("/system/test-email", new { to = "admin@example.com" })).Body!["problem"]!);
        api.Post.Problem = null;
        await Administrator().Refused("email.off", "/system/test-email", new { to = "admin@example.com" });
        Assert.Equal(403, await api.As("beta", "hr1", null, Roles.HrAdmin).Status("/system/status"));
    }

    [Fact]
    public async Task The_company_writes_its_own_letterhead()
    {
        var root = Administrator("gamma");
        Assert.Equal("company.website", (string)(await root.Send(HttpMethod.Put, "/company/setup", new { website = "javascript:alert(1)" })).Body!["code"]!);
        await root.Ok(HttpMethod.Put, "/company/setup", new { name = "Gamma Ltd.", nameBn = "গামা লিমিটেড", address = "12 Road, Dhaka", website = "https://gamma.example.com", taxNo = "123" });
        Assert.Equal("Gamma Ltd.", (string)(await api.As("gamma", "anyone").Get("/company"))["info"]!["name"]!);
        static MultipartFormDataContent Logo(byte[] content) => new() { { new ByteArrayContent(content), "file", "logo.png" } };
        Assert.Equal(422, (await root.SendContent(HttpMethod.Post, "/company/logo", Logo("<svg>"u8.ToArray()))).Status);
        Assert.Equal(200, (await root.SendContent(HttpMethod.Post, "/company/logo", Logo([0x89, 0x50, 0x4E, 0x47, 1, 2]))).Status);
        Assert.Equal(200, await api.As("gamma", "anyone").Status("/company/logo"));
        // Also on the sign-in page. A company that does not exist answers like one without a logo.
        Assert.Equal(200, await api.As("gamma", "anyone").Status("/sso/gamma/logo"));
        Assert.Equal(204, await api.As("gamma", "anyone").Status("/sso/nobody/logo"));
        await root.Ok(HttpMethod.Delete, "/company/logo");
        Assert.Equal(204, await api.As("gamma", "anyone").Status("/sso/gamma/logo"));
        Assert.Equal(404, await root.Status("/company/logo"));
        Assert.Equal(403, await api.As("gamma", "hr1", null, Roles.HrAdmin).Status("/company/setup"));
    }
}
