using System.Security.Claims;
using System.Text.Json.Serialization;
using Hrms.Accounts;
using Hrms.Administration;
using Hrms.Assistant;
using Hrms.Contracts;
using Hrms.Employees;
using Hrms.Assets;
using Hrms.Analytics;
using Hrms.Compliance;
using Hrms.Engagement;
using Hrms.Helpdesk;
using Hrms.Expenses;
using Hrms.Knowledge;
using Hrms.Learning;
using Hrms.Organization;
using Hrms.Payroll;
using Hrms.Performance;
using Hrms.Platform;
using Hrms.Records;
using Hrms.Recruitment;
using Hrms.Time;
using Hrms.WebApi;
using Hrms.Workflow;
using Microsoft.AspNetCore.Authentication.JwtBearer;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true);

builder.UseSecretsKey();
builder.Services.AddPlatform(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<BackgroundCaller>();
builder.Services.AddScoped<ICurrentUser>(provider => provider.GetRequiredService<BackgroundCaller>().TenantId is { } tenant
    ? new SystemUser(tenant) : new TokenUser(provider.GetRequiredService<IHttpContextAccessor>()));
builder.Services.AddSingleton<BackgroundRunner>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<BackgroundRunner>());
builder.Services.AddAdministration().AddOrganization().AddWorkflow().AddEmployees().AddAccounts().AddRecruitment().AddTime().AddPayroll().AddExpenses().AddPerformance().AddLearning().AddEngagement().AddHelpdesk().AddAssets().AddRecords().AddCompliance().AddAnalytics().AddKnowledge().AddAssistant(builder.Configuration);

// The token settings come from "Authentication:Schemes:Bearer". Claims keep their short names.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters.NameClaimType = "sub";
    options.TokenValidationParameters.RoleClaimType = "role";
});
// Every endpoint needs a signed-in user of a known customer, unless it says otherwise.
builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
    .RequireAuthenticatedUser().RequireClaim("sub").RequireClaim(TokenUser.TenantClaim).Build());

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ErrorHandler>();
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.AddSignIn();

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseCompanyInAddress();
app.UseCompanySwitches();
app.UseUploadScan();

// The description of the API, for whoever connects another program. It needs a sign-in, except on the machine of a developer.
var description = app.MapOpenApi();
if (app.Environment.IsDevelopment())
    description.AllowAnonymous();
app.MapHealth();

var api = app.MapGroup("/api/v1");
api.MarkAreas();
api.MapGet("/me", async (ICurrentUser user, TenantCatalog tenants, IEmployeeDirectory employees, IPaidItems pay, ICompany company, HttpContext http, CancellationToken ct) => new
{
    user.UserId, user.DisplayName, user.EmploymentId, user.TenantId, Company = tenants.Get(user.TenantId).Name,
    Roles = Roles.All.Where(user.IsInRole), Currency = await pay.CurrencyAsync(ct), IsManager = user.EmploymentId is { } me && await employees.HasReportsAsync(me, ct),
    Grants = Access.Grants(http.User).Select(g => new { g.Area, g.Role, g.CanChange, IsLimited = g.Positions is not null }), Off = await company.OffAsync(ct),
}).WithTags("Me");
api.MapSignIn();
api.MapSso();
api.MapSystem();
api.MapAdministration();
api.MapPublicCareers();
api.MapPublicClock();
api.MapPublicTraining();
api.MapPublicLetters();
api.MapOrganization();
api.MapEmployees();
api.MapWorkflow();
api.MapAccounts();
api.MapRecruitment();
api.MapTime();
api.MapPayroll();
api.MapExpenses();
api.MapPerformance();
api.MapLearning();
api.MapEngagement();
api.MapHelpdesk();
api.MapAssets();
api.MapRecords();
api.MapCompliance();
api.MapAnalytics();
api.MapKnowledge();
api.MapAssistant();

// Every other address is a page of the web application.
app.MapFallbackToFile("{*path:nonfile:regex(^(?!(api|health)(/|$)).*$)}", "index.html").AllowAnonymous();

app.Run();

public partial class Program;
