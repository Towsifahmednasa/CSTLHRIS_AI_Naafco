using Hrms.Accounts;
using Hrms.Administration;
using Hrms.Assets;
using Hrms.Assistant;
using Hrms.Analytics;
using Hrms.Compliance;
using Hrms.Employees;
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
using Hrms.Workflow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Migrator;

public static class Setup
{
    public static IConfiguration Configuration() => new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("appsettings.json", optional: true)
        .AddJsonFile("appsettings.Local.json", optional: true)
        .AddUserSecrets(typeof(Setup).Assembly, optional: true)
        .AddEnvironmentVariables()
        .Build();

    public static ServiceProvider Services(IConfiguration configuration, string tenant) => new ServiceCollection()
        .AddLogging()
        .AddPlatform(configuration)
        .AddScoped<ICurrentUser>(_ => new SystemUser(tenant))
        .AddAdministration().AddOrganization().AddWorkflow().AddEmployees().AddAccounts().AddRecruitment().AddTime().AddPayroll().AddExpenses().AddPerformance().AddLearning().AddEngagement().AddHelpdesk().AddAssets().AddRecords().AddCompliance().AddAnalytics().AddKnowledge().AddAssistant(configuration)
        .BuildServiceProvider();
}

/// <summary>Used only by "dotnet ef migrations add". It never connects.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<HrmsDbContext>
{
    public HrmsDbContext CreateDbContext(string[] args) => Setup.Services(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Tenants:design:ConnectionString"] = "Server=none;Database=none",
        }).Build(), "design").CreateScope().ServiceProvider.GetRequiredService<HrmsDbContext>();
}

/// <summary>What every customer starts with. A customer can then change it.</summary>
public static class Defaults
{
    public static async Task AddMissingAsync(HrmsDbContext db)
    {
        await AddWorkflow(EmployeeEvent.Transfer,
            new(ApproverKind.CurrentManager), new(ApproverKind.NewManager), new(ApproverKind.Role, Roles.HrAdmin));
        await AddWorkflow(EmployeeEvent.Promotion,
            new(ApproverKind.CurrentManager), new(ApproverKind.Role, Roles.HrHead), new(ApproverKind.Role, Roles.Management));
        await AddWorkflow(EmployeeEvent.ManagerChange,
            new(ApproverKind.CurrentManager), new(ApproverKind.NewManager), new(ApproverKind.Role, Roles.HrAdmin));
        await AddWorkflow(EmployeeEvent.Confirmation, new(ApproverKind.CurrentManager), new(ApproverKind.Role, Roles.HrHead));
        await AddWorkflow(EmployeeEvent.ProbationExtension, new(ApproverKind.CurrentManager), new(ApproverKind.Role, Roles.HrHead));
        await AddWorkflow(EmployeeEvent.Separation, new(ApproverKind.CurrentManager), new(ApproverKind.Role, Roles.HrHead));
        await AddSteps(EmployeeService.ProfileType, new StepRule(ApproverKind.Role, Roles.HrAdmin));
        // Here the manager is the one who will lead the new person.
        await AddSteps(RecruitmentService.RequisitionType,
            new(ApproverKind.CurrentManager), new(ApproverKind.Role, Roles.HrHead), new(ApproverKind.Role, Roles.Management));
        await AddSteps(RecruitmentService.OfferType,
            new(ApproverKind.CurrentManager), new(ApproverKind.Role, Roles.HrHead), new(ApproverKind.Role, Roles.Management));

        await AddSteps(LeaveRules.RequestType, new StepRule(ApproverKind.CurrentManager));
        await AddSteps(LeaveRules.EncashType, new(ApproverKind.CurrentManager), new(ApproverKind.Role, Roles.HrAdmin));
        await AddSteps(AttendanceService.CorrectionType, new StepRule(ApproverKind.CurrentManager));
        await AddSteps(AttendanceService.OvertimeType, new StepRule(ApproverKind.CurrentManager));
        await AddSteps(RosterService.SwapType, new StepRule(ApproverKind.CurrentManager));
        await AddSteps(RosterService.CompType, new StepRule(ApproverKind.CurrentManager));

        await AddSteps(SalaryService.ChangeType, new(ApproverKind.Role, Roles.HrHead), new(ApproverKind.Role, Roles.Management));
        await AddSteps(PayrollService.RunType, new(ApproverKind.Role, Roles.HrHead), new(ApproverKind.Role, Roles.Management));
        await AddSteps(PayrollService.ReversalType, new StepRule(ApproverKind.Role, Roles.HrHead));
        await AddSteps(SettlementService.RequestType, new(ApproverKind.Role, Roles.HrHead), new(ApproverKind.Role, Roles.Management));
        await AddSteps(ExtraService.RequestType, new(ApproverKind.Role, Roles.HrHead), new(ApproverKind.Role, Roles.Management));
        await AddSteps(LoanService.RequestType, new(ApproverKind.CurrentManager), new(ApproverKind.Role, Roles.HrHead));
        await AddSteps(ExpenseService.TripType, new StepRule(ApproverKind.CurrentManager));
        await AddSteps(ExpenseService.ClaimType, new(ApproverKind.CurrentManager),
            new(ApproverKind.Role, Roles.HrHead, Condition: new StepCondition("amount", Comparison.AtLeast, "20000")));

        await AddSteps(GoalService.PlanType, new StepRule(ApproverKind.CurrentManager));
        await AddSteps(ReviewService.ResultsType, new(ApproverKind.Role, Roles.HrHead), new(ApproverKind.Role, Roles.Management));
        await AddSteps(ImprovementService.PlanType, new StepRule(ApproverKind.Role, Roles.HrHead));

        await AddSteps(CourseService.ContentType, new StepRule(ApproverKind.Role, Roles.HrHead));
        await AddSteps(ExamService.ExamType, new StepRule(ApproverKind.Role, Roles.HrHead));

        await AddSteps(AssetService.WishType, new(ApproverKind.CurrentManager), new(ApproverKind.Role, Roles.HrAdmin));

        // Two different people, neither of whom is the manager who may have raised it.
        await AddSteps(DisciplineService.DecisionType, new(ApproverKind.Role, Roles.HrHead), new(ApproverKind.Role, Roles.Management));

        var known = await db.Set<EventReason>().Select(r => r.Event).Distinct().ToListAsync();
        db.AddRange(new EventReason[]
            {
                new EventReason(EmployeeEvent.Hire, "NEW", "New position", "নতুন পদ"),
                new EventReason(EmployeeEvent.Hire, "VACANT", "Vacancy", "শূন্য পদ"),
                new EventReason(EmployeeEvent.Transfer, "BUSINESS", "Business need", "ব্যবসার প্রয়োজন"),
                new EventReason(EmployeeEvent.Transfer, "REQUEST", "Employee’s request", "কর্মীর আবেদন"),
                new EventReason(EmployeeEvent.Promotion, "PERFORMANCE", "Performance", "কর্মদক্ষতা"),
                new EventReason(EmployeeEvent.ManagerChange, "REORGANISATION", "Reorganisation", "পুনর্বিন্যাস"),
                new EventReason(EmployeeEvent.Confirmation, "COMPLETED", "Probation completed", "শিক্ষানবিশকাল সম্পন্ন"),
                new EventReason(EmployeeEvent.ProbationExtension, "MORE_TIME", "More time needed", "আরও সময় দরকার"),
                new EventReason(EmployeeEvent.Separation, "RESIGNED", "Resignation", "পদত্যাগ"),
                new EventReason(EmployeeEvent.Separation, "RETIRED", "Retirement", "অবসর"),
                new EventReason(EmployeeEvent.Separation, "CONTRACT_END", "End of contract", "চুক্তির মেয়াদ শেষ"),
                new EventReason(EmployeeEvent.Separation, "TERMINATED", "Termination by the company", "প্রতিষ্ঠানের পক্ষ থেকে অব্যাহতি"),
                new EventReason(EmployeeEvent.Separation, "DECEASED", "Death", "মৃত্যু"),
            }.Where(r => !known.Contains(r.Event)));
        if (!await db.Set<TaskTemplate>().AnyAsync())
        {
            var (joining, leaving) = (ChecklistKind.Onboarding, ChecklistKind.Offboarding);
            db.AddRange(
                new TaskTemplate(joining, "Prepare the workplace, devices and access", "কাজের জায়গা, ডিভাইস ও অ্যাক্সেস তৈরি রাখা", TaskOwner.Manager, -3),
                new TaskTemplate(joining, "Get the appointment letter signed", "নিয়োগপত্রে স্বাক্ষর নেওয়া", TaskOwner.Hr, 0),
                new TaskTemplate(joining, "Collect national ID, certificates and photo", "জাতীয় পরিচয়পত্র, সনদ ও ছবি সংগ্রহ করা", TaskOwner.Hr, 0),
                new TaskTemplate(joining, "Welcome and introduce to the team", "স্বাগত জানিয়ে দলের সঙ্গে পরিচয় করানো", TaskOwner.Manager, 0),
                new TaskTemplate(joining, "Fill in personal details and an emergency contact", "ব্যক্তিগত তথ্য ও জরুরি যোগাযোগ পূরণ করা", TaskOwner.Employee, 3),
                new TaskTemplate(joining, "Read and confirm the policies", "নীতিমালা পড়ে নিশ্চিত করা", TaskOwner.Employee, 7),
                new TaskTemplate(joining, "Agree on the first goals", "প্রথম লক্ষ্যগুলো ঠিক করা", TaskOwner.Manager, 14),
                new TaskTemplate(leaving, "Hand over the work", "কাজ বুঝিয়ে দেওয়া", TaskOwner.Employee, -7),
                new TaskTemplate(leaving, "Hold the exit interview", "বিদায়ী সাক্ষাৎকার নেওয়া", TaskOwner.Hr, -3),
                new TaskTemplate(leaving, "Take back devices, ID card and keys", "ডিভাইস, আইডি কার্ড ও চাবি ফেরত নেওয়া", TaskOwner.Manager, 0),
                new TaskTemplate(leaving, "Final settlement and release letter", "চূড়ান্ত পাওনা ও ছাড়পত্র দেওয়া", TaskOwner.Hr, 7));
        }
        if (!await db.Set<TimeSettings>().AnyAsync())
        {
            var day = new Shift("GENERAL", new("General", "সাধারণ", new(9, 0), new(18, 0), 60, 10, 30));
            // What the labour law of Bangladesh gives, as a start. Each customer changes it to their own rules.
            db.AddRange(day, new TimeSettings(day.Id),
                new LeaveType("ANNUAL", new("Annual leave", "অর্জিত ছুটি", 15, 40, true, false, false, Accrual.Monthly, AfterMonths: 12, NoticeDays: 7, EncashLimit: 10)),
                new LeaveType("CASUAL", new("Casual leave", "নৈমিত্তিক ছুটি", 10, 0, true, false, true, MaxAtOnce: 3)),
                new LeaveType("SICK", new("Sick leave", "অসুস্থতার ছুটি", 14, 0, true, false, true, DocumentAfterDays: 2)),
                new LeaveType("MATERNITY", new("Maternity leave", "মাতৃত্বকালীন ছুটি", null, 0, true, true, false, AfterMonths: 6, MaxAtOnce: 120, OnlyThroughHr: true)),
                new LeaveType("UNPAID", new("Leave without pay", "বিনা বেতনে ছুটি", null, 0, false, false, true)));
        }
        // Nobody gets these days by the year: they are earned by work on free days.
        if (!await db.Set<LeaveType>().AnyAsync(t => t.Code == RosterService.CompLeave))
            db.Add(new LeaveType(RosterService.CompLeave, new("Compensatory leave", "বদলি ছুটি", 0, 10, true, false, true)));
        if (!await db.Set<PaySettings>().AnyAsync())
        {
            AddPayroll(db);
            // Who did everything in HR until now goes on doing so. The administrator can take the role away.
            foreach (var account in (await db.Set<Account>().ToListAsync()).Where(a => a.Roles.Contains(Roles.HrAdmin)))
                account.Update(account.DisplayName, account.EmploymentId, [.. account.Roles, Roles.Payroll], account.IsActive);
        }
        if (!await db.Set<BenefitPlan>().AnyAsync())
        {
            // Added after the first version, so that a company that has its payroll already gets them too.
            db.AddRange(
                new PayComponent("BENEFIT", ComponentUse.Benefit, new("Benefits, employee’s share", "সুবিধা, কর্মীর অংশ", ComponentKind.Deduction, false, "2140")),
                new PayComponent("BENEFIT_EMPLOYER", ComponentUse.EmployerBenefit, new("Benefits, company’s share", "সুবিধা, প্রতিষ্ঠানের অংশ", ComponentKind.EmployerCost, false, "6170", "2140")),
                new BenefitPlan("HEALTH", new("Health insurance", "স্বাস্থ্য বিমা", BenefitKind.Health, Cover: 200_000, EmployeeShare: 300, EmployerShare: 700, PerRelative: 300, MaxRelatives: 5, MinServiceMonths: 6, IsActive: false)),
                new BenefitPlan("LIFE", new("Group life insurance", "গোষ্ঠী জীবন বিমা", BenefitKind.Life, Cover: 500_000, EmployerShare: 250, IsActive: false)),
                new BenefitPlan("PHONE", new("Phone allowance package", "ফোনের সুবিধা", BenefitKind.Phone, EmployerShare: 500, IsActive: false)));
        }
        // For money that was paid before the payslip of its month.
        if (!await db.Set<PayComponent>().AnyAsync(c => c.Use == ComponentUse.PaidBefore))
            db.Add(new PayComponent("PAID_BEFORE", ComponentUse.PaidBefore, new("Paid earlier in the month", "মাসের আগে পরিশোধিত", ComponentKind.Deduction, false, "2150")));
        if (!await db.Set<SettlementSettings>().AnyAsync())
        {
            // From the labour law of Bangladesh as summed up by law firms, with the pay on resigning of 2026. A lawyer has to look at it before the first use.
            // The gratuity is the least of section 2(10): 30 days of basic pay a year, 45 for long service. From the fifth year on is a choice of ours; each customer sets its own policy.
            db.Add(new SettlementSettings(new([
                new("RESIGNED", [new(1, 7), new(3, 15), new(10, 30)], NoticeSide.Employee, 60),
                new("RETIRED", [new(1, 30)], NoticeSide.Nobody, 0),
                new("TERMINATED", [new(1, 30)], NoticeSide.Company, 120),
                new("DECEASED", [new(2, 30)], NoticeSide.Nobody, 0),
                new("CONTRACT_END", [], NoticeSide.Nobody, 0),
            ], HasGratuity: true)));
        }
        if (!await db.Set<ExpenseSettings>().AnyAsync())
        {
            db.AddRange(new ExpenseSettings(),
                new ExpenseType("TRANSPORT", new("Local transport", "স্থানীয় যাতায়াত", 3000, 500, "6220")),
                new ExpenseType("TICKET", new("Bus, train or air ticket", "বাস, ট্রেন বা বিমানের টিকিট", null, 0, "6220")),
                new ExpenseType("HOTEL", new("Hotel", "হোটেল", null, 0, "6230")),
                new ExpenseType("MEAL", new("Meals with guests", "অতিথিসহ খাবার", 5000, 500, "6240")),
                new ExpenseType("OFFICE", new("Office supplies", "অফিসের জিনিসপত্র", 5000, 500, "6250")),
                new ExpenseType("OTHER", new("Other", "অন্যান্য", 5000, 0, "6290")),
                // Examples. The customer enters their own amounts and grades.
                new DailyRate("CITY", new("Dhaka and other large cities", "ঢাকা ও অন্যান্য বড় শহর", [new(0, 1500), new(8, 2500)])),
                new DailyRate("DISTRICT", new("Other districts", "অন্যান্য জেলা", [new(0, 1000), new(8, 1800)])));
        }
        if (!await db.Set<PerformanceSettings>().AnyAsync())
            AddPerformance(db);
        if (!await db.Set<TrainingSettings>().AnyAsync())
        {
            // The names under a certificate are the customer's to fill in.
            db.Add(new TrainingSettings(new("Certificate of completion", "সমাপনী সনদ", "Head of HR", "Human Resources", null, null, null, 3, 30,
                [new(90, "Distinction", "অসাধারণ"), new(75, "Very good", "খুব ভালো"), new(0, "Passed", "উত্তীর্ণ")])));
        }
        if (!await db.Set<EngagementSettings>().AnyAsync())
        {
            // Samples. The customer enters their own values.
            db.Add(new EngagementSettings(new(
                [new("TEAM", "Working together", "একসঙ্গে কাজ করা"), new("CUSTOMER", "Customer first", "গ্রাহক সবার আগে"), new("QUALITY", "Quality in every detail", "প্রতিটি কাজে মান"), new("INTEGRITY", "Honesty", "সততা"), new("NEW_IDEAS", "New ideas", "নতুন ভাবনা")],
                [new("WORKPLACE", "Workplace", "কাজের পরিবেশ"), new("PROCESS", "How we work", "কাজের পদ্ধতি"), new("PRODUCT", "Products and customers", "পণ্য ও গ্রাহক"), new("SAVING", "Saving costs", "খরচ কমানো"), new("WELFARE", "Welfare", "কর্মীকল্যাণ"), new("OTHER", "Other", "অন্যান্য")],
                [new("CONDUCT", "Behaviour of a person", "কারও আচরণ"), new("HARASSMENT", "Harassment", "হয়রানি"), new("DISCRIMINATION", "Unequal treatment", "বৈষম্য"), new("PAY", "Pay and leave", "বেতন ও ছুটি"), new("SAFETY", "Safety and health", "নিরাপত্তা ও স্বাস্থ্য"), new("INTEGRITY", "Fraud or bribery", "জালিয়াতি বা ঘুষ"), new("OTHER", "Other", "অন্যান্য")],
                5, 10, true, true, 30, 14)));
        }
        if (!await db.Set<HelpdeskSettings>().AnyAsync())
            AddHelpdesk(db);
        if (!await db.Set<AssetCategory>().AnyAsync())
        {
            // Samples. The customer enters their own kinds and years.
            db.AddRange(
                new AssetCategory(new("Laptop", "ল্যাপটপ", "LAP", true, true, 12, 48)), new AssetCategory(new("Mobile phone", "মোবাইল ফোন", "MOB", true, true, null, 36)),
                new AssetCategory(new("Monitor", "মনিটর", "MON", true, true, null, 60)), new AssetCategory(new("SIM card", "সিম কার্ড", "SIM", true, true, null, null)),
                new AssetCategory(new("Vehicle", "গাড়ি", "VEH", true, false, 6, 60)), new AssetCategory(new("ID card", "আইডি কার্ড", "IDC", true, false, null, null)),
                new AssetCategory(new("Furniture", "আসবাব", "FUR", true, false, null, 120)), new AssetCategory(new("Uniform", "ইউনিফর্ম", "UNI", false, true, null, 12)));
        }
        if (!await db.Set<LetterTemplate>().AnyAsync())
            AddLetters(db);
        if (!await db.Set<ComplianceSettings>().AnyAsync())
            db.Add(new ComplianceSettings(new(7, 14, 12))); // to start from, not from a law
        if (!await db.Set<AnalyticsSettings>().AnyAsync())
            db.Add(new AnalyticsSettings());
        await db.SaveChangesAsync();

        Task AddWorkflow(EmployeeEvent @event, params StepRule[] steps) => AddSteps(EmployeeService.TransactionType(@event), steps);

        async Task AddSteps(string type, params StepRule[] steps)
        {
            if (!await db.Set<WorkflowDefinition>().AnyAsync(d => d.TransactionType == type))
                db.Add(new WorkflowDefinition(type, 1, steps));
        }
    }

    /// <summary>Scales, measures and competencies that suit most companies, as a start.</summary>
    private static void AddPerformance(HrmsDbContext db) => db.AddRange(
        new PerformanceSettings(new(
            [
                new(1, "Far below expectations", "প্রত্যাশার অনেক নিচে"), new(2, "Below expectations", "প্রত্যাশার নিচে"), new(3, "Meets expectations", "প্রত্যাশা অনুযায়ী"),
                new(4, "Above expectations", "প্রত্যাশার ওপরে"), new(5, "Outstanding", "অসাধারণ"),
            ],
            [
                new(1, "Beginner", "শুরুর পর্যায়"), new(2, "Works with help", "সাহায্য নিয়ে পারেন"), new(3, "Works alone", "নিজে পারেন"), new(4, "Teaches others", "অন্যকে শেখাতে পারেন"), new(5, "Expert", "বিশেষজ্ঞ"),
            ])),
        new Kpi("SALES", new("Sales", "বিক্রয়", "BDT")),
        new Kpi("COLLECTION", new("Collection of dues", "বকেয়া আদায়", "%")),
        new Kpi("NEW_CUSTOMERS", new("New customers", "নতুন গ্রাহক", "customers")),
        new Kpi("COST", new("Cost", "খরচ", "BDT", true)),
        new Kpi("ON_TIME", new("Delivered on time", "সময়মতো ডেলিভারি", "%")),
        new Kpi("ERRORS", new("Errors", "ভুল", "errors", true)),
        new Competency("QUALITY", new("Quality of work", "কাজের মান", "Core", "মূল", "Works carefully and finishes what was begun.", "যত্ন নিয়ে কাজ করেন এবং শুরু করা কাজ শেষ করেন।", true)),
        new Competency("TEAMWORK", new("Teamwork", "দলগত কাজ", "Core", "মূল", "Shares knowledge and helps others to reach their goals.", "জ্ঞান ভাগ করেন এবং অন্যদের লক্ষ্যে পৌঁছাতে সাহায্য করেন।", true)),
        new Competency("COMMUNICATION", new("Communication", "যোগাযোগ", "Core", "মূল", "Says clearly what matters and listens.", "যা জরুরি তা পরিষ্কার করে বলেন এবং শোনেন।", true)),
        new Competency("INITIATIVE", new("Initiative", "উদ্যোগ", "Core", "মূল", "Sees what is needed and acts without being told.", "কী দরকার তা বোঝেন এবং বলার আগেই কাজ করেন।", true)),
        new Competency("LEADING", new("Leading people", "মানুষ পরিচালনা", "Leadership", "নেতৃত্ব")),
        new Competency("PLANNING", new("Planning and organising", "পরিকল্পনা ও সংগঠন", "Leadership", "নেতৃত্ব")),
        new Competency("NEGOTIATION", new("Negotiation", "দর-কষাকষি", "Professional", "পেশাগত")),
        new Competency("SPREADSHEETS", new("Spreadsheets and reports", "স্প্রেডশিট ও রিপোর্ট", "Professional", "পেশাগত")));

    /// <summary>Usual subjects with times to start from, and a few answers about this software itself.</summary>
    private static void AddHelpdesk(HrmsDbContext db)
    {
        Category Subject(string name, string nameBn, string about, string aboutBn, int answer, int solve)
        {
            var category = new Category(new(name, nameBn, about, aboutBn, answer, solve, false, [], false));
            db.Add(category);
            return category;
        }
        var pay = Subject("Pay and tax", "বেতন ও কর", "Payslip, tax, bank account, provident fund", "পে-স্লিপ, কর, ব্যাংক হিসাব, ভবিষ্য তহবিল", 8, 24);
        var leave = Subject("Leave and attendance", "ছুটি ও হাজিরা", "Balances, corrections, shifts", "ছুটির হিসাব, সংশোধন, শিফট", 8, 16);
        var papers = Subject("Letters and documents", "চিঠি ও কাগজপত্র", "Certificates, letters, copies", "সনদ, চিঠি, অনুলিপি", 8, 24);
        Subject("Personal details", "ব্যক্তিগত তথ্য", "Name, address, family, nominee", "নাম, ঠিকানা, পরিবার, নমিনি", 8, 16);
        Subject("Things to work with", "কাজের জিনিসপত্র", "Laptop, phone, ID card, access", "ল্যাপটপ, ফোন, আইডি কার্ড, অ্যাক্সেস", 4, 24);
        Subject("Something else", "অন্য কিছু", "Whatever fits nowhere else", "যা অন্য কোথাও পড়ে না", 8, 40);
        db.Add(new HelpdeskSettings(new(new(9, 0), new(18, 0), 7)));
        foreach (var data in new ArticleData[]
        {
            new(leave.Id, "How do I ask for leave?", "ছুটির আবেদন কীভাবে করব?", "Open Leave, press Ask for leave, choose the kind and the days, and send it. Your manager gets it at once. You see the state on the same page.",
                "ছুটি পাতা খুলে “ছুটির আবেদন” চাপুন, ছুটির ধরন ও দিন বেছে পাঠান। আপনার ম্যানেজার সঙ্গে সঙ্গে পাবেন। একই পাতায় অবস্থা দেখা যায়।", true),
            new(leave.Id, "I forgot to clock in or out", "হাজিরা দিতে ভুলে গেছি", "Open Attendance, choose the day and ask for a correction with the right times and the reason. Your manager decides.",
                "হাজিরা পাতা খুলে দিনটি বেছে সঠিক সময় ও কারণ লিখে সংশোধনের আবেদন করুন। আপনার ম্যানেজার সিদ্ধান্ত নেবেন।", true),
            new(pay.Id, "Where is my payslip?", "আমার পে-স্লিপ কোথায়?", "Open My pay. Each month that was released is in the list, and you can print it from there.",
                "আমার বেতন পাতা খুলুন। প্রকাশিত প্রতিটি মাস তালিকায় আছে, সেখান থেকেই ছাপানো যায়।", true),
            new(papers.Id, "How do I change my address or phone number?", "ঠিকানা বা ফোন নম্বর কীভাবে বদলাব?", "Open your own page under Employees and ask for a change of your details. HR checks it before it counts.",
                "কর্মী পাতা থেকে নিজের পাতা খুলে তথ্য বদলের আবেদন করুন। এইচআর দেখে নিশ্চিত করলে তা কার্যকর হয়।", true),
        })
        {
            var article = new Article(data);
            article.Set(data, "Sample", new(2026, 12, 27));
            db.Add(article);
        }
    }

    /// <summary>Letters that most companies write. The words are samples, for the customer and their lawyer to change.</summary>
    private static void AddLetters(HrmsDbContext db) => db.AddRange(new TemplateData[]
    {
        new("Certificate of employment", "চাকরির প্রত্যয়নপত্র",
            "To whom it may concern\n\nThis is to certify that {name}, employee number {number}, has been working at {company} since {joined}. At present {name} holds the position of {position} in the department {department}.\n\nThis certificate is issued at the request of the employee. Purpose: {purpose}.",
            "যাঁর জন্য প্রযোজ্য\n\nএই মর্মে প্রত্যয়ন করা যাচ্ছে যে {name}, কর্মী নম্বর {number}, {joined} তারিখ থেকে {company}-এ কর্মরত আছেন। বর্তমানে তিনি {department} বিভাগে {position} পদে আছেন।\n\nকর্মীর অনুরোধে এই প্রত্যয়নপত্র দেওয়া হলো। উদ্দেশ্য: {purpose}।", true, false, null, null),
        new("Salary certificate", "বেতনের সনদ",
            "To whom it may concern\n\nThis is to certify that {name}, employee number {number}, works at {company} as {position} since {joined}. The gross monthly salary is {salary}.\n\nPurpose: {purpose}.",
            "যাঁর জন্য প্রযোজ্য\n\nএই মর্মে প্রত্যয়ন করা যাচ্ছে যে {name}, কর্মী নম্বর {number}, {joined} তারিখ থেকে {company}-এ {position} পদে কর্মরত আছেন। তাঁর মাসিক মোট বেতন {salary}।\n\nউদ্দেশ্য: {purpose}।", true, false, null, null),
        new("Experience letter", "অভিজ্ঞতার সনদ",
            "To whom it may concern\n\nThis is to certify that {name}, employee number {number}, worked at {company} from {joined} to {lastDay}, last as {position} in the department {department}.\n\nWe thank {name} for the work done and wish all the best for the future.",
            "যাঁর জন্য প্রযোজ্য\n\nএই মর্মে প্রত্যয়ন করা যাচ্ছে যে {name}, কর্মী নম্বর {number}, {joined} থেকে {lastDay} পর্যন্ত {company}-এ কাজ করেছেন। তাঁর সর্বশেষ পদ ছিল {department} বিভাগে {position}।\n\nতাঁর কাজের জন্য আমরা ধন্যবাদ জানাই এবং ভবিষ্যতের জন্য শুভকামনা করি।", false, false, null, null),
        new("Confidentiality agreement", "গোপনীয়তার অঙ্গীকার",
            "I, {name}, employee number {number}, keep secret what I learn at work about customers, prices, people and plans of {company}, unless it is known to everybody or I am asked to share it as part of my work. This also holds after I leave.",
            "আমি, {name}, কর্মী নম্বর {number}, কাজের সূত্রে {company}-এর গ্রাহক, দাম, কর্মী ও পরিকল্পনা সম্পর্কে যা জানব তা গোপন রাখব, যদি না তা সবার জানা থাকে বা কাজের অংশ হিসেবে জানাতে বলা হয়। চাকরি ছাড়ার পরও এই অঙ্গীকার বহাল থাকবে।", false, true, null, null),
    }.Select(t => new LetterTemplate(t)));

    /// <summary>A usual salary structure and the income tax of Bangladesh, as a start. Accounts are examples for the general ledger.</summary>
    private static void AddPayroll(HrmsDbContext db)
    {
        PayComponent Part(string code, ComponentUse use, string name, string nameBn, ComponentKind kind, bool isTaxable, string account, string? creditAccount = null)
        {
            var component = new PayComponent(code, use, new(name, nameBn, kind, isTaxable, account, creditAccount));
            db.Add(component);
            return component;
        }
        var (earning, deduction) = (ComponentKind.Earning, ComponentKind.Deduction);
        var basic = Part("BASIC", ComponentUse.Basic, "Basic salary", "মূল বেতন", earning, true, "6110");
        var house = Part("HOUSE", ComponentUse.None, "House rent allowance", "বাড়িভাড়া ভাতা", earning, true, "6120");
        var medical = Part("MEDICAL", ComponentUse.None, "Medical allowance", "চিকিৎসা ভাতা", earning, true, "6120");
        var transport = Part("TRANSPORT", ComponentUse.None, "Transport allowance", "যাতায়াত ভাতা", earning, true, "6120");
        Part("BONUS", ComponentUse.None, "Festival bonus", "উৎসব বোনাস", earning, true, "6130");
        Part("OTHER_PAY", ComponentUse.None, "Other pay", "অন্যান্য প্রাপ্তি", earning, true, "6120");
        Part("OTHER_CUT", ComponentUse.None, "Other deduction", "অন্যান্য কর্তন", deduction, false, "2190");
        Part("OVERTIME", ComponentUse.Overtime, "Overtime", "ওভারটাইম", earning, true, "6140");
        Part("LEAVE_PAY", ComponentUse.LeaveDays, "Leave paid out", "ছুটি নগদায়ন", earning, true, "6150");
        Part("ARREARS", ComponentUse.Arrears, "Difference for earlier months", "আগের মাসের বকেয়া সমন্বয়", earning, true, "6110");
        Part("EXPENSES", ComponentUse.Expense, "Expense claims", "খরচের বিল", earning, false, "2110");
        Part("ABSENCE", ComponentUse.Absence, "Absence", "অনুপস্থিতি", deduction, true, "6110");
        Part("UNPAID", ComponentUse.UnpaidLeave, "Leave without pay", "বিনা বেতনে ছুটি", deduction, true, "6110");
        Part("TAX", ComponentUse.Tax, "Income tax", "আয়কর", deduction, false, "2120");
        Part("PF", ComponentUse.Fund, "Provident fund", "ভবিষ্য তহবিল", deduction, false, "2130");
        Part("LOAN", ComponentUse.Loan, "Loan installment", "ঋণের কিস্তি", deduction, false, "1320");
        Part("PF_EMPLOYER", ComponentUse.EmployerFund, "Provident fund, company’s share", "ভবিষ্য তহবিল, প্রতিষ্ঠানের অংশ", ComponentKind.EmployerCost, false, "6160", "2130");
        var all = new[] { basic, house, medical, transport }.ToDictionary(c => c.Id);
        db.AddRange(new PaySettings(),
            new PayStructure("STANDARD", "Standard", "সাধারণ", [
                new(basic.Id, LineMethod.PercentOfGross, 50), new(house.Id, LineMethod.PercentOfBasic, 60), new(medical.Id, LineMethod.PercentOfBasic, 20), new(transport.Id, LineMethod.Rest, 0)], all),
            Tax(2025), Tax(2026),
            new LoanProduct("ADVANCE", new("Salary advance", "অগ্রিম বেতন", 1, null, 3, 6)),
            new LoanProduct("STAFF", new("Staff loan", "কর্মী ঋণ", 6, null, 24, 24)));

        // The rates that hold for the income years 2025-26 and 2026-27.
        TaxTable Tax(int year) => new(year, new(
            new() { [TaxCategory.General] = 400_000, [TaxCategory.WomanOrSenior] = 450_000, [TaxCategory.DisabledOrThirdGender] = 525_000, [TaxCategory.FreedomFighter] = 550_000 }, 50_000,
            [new(300_000, 10), new(400_000, 15), new(500_000, 20), new(2_000_000, 25), new(null, 30)], 3, 500_000, 5_000, 3, 10, 750_000, 30));
    }
}

public static class DemoData
{
    public static async Task<IReadOnlyList<string>> AddAsync(IServiceProvider services)
    {
        var db = services.GetRequiredService<HrmsDbContext>();
        if (await db.Set<Employment>().AnyAsync())
            return ["This customer already has employees. Nothing was added."];

        var sales = new Department("SAL", "Sales", "বিক্রয়", null);
        var buying = new Department("PUR", "Purchasing", "ক্রয়", null);
        var g5 = new Grade("G5", "Officer", "অফিসার", 5);
        var g6 = new Grade("G6", "Senior officer", "সিনিয়র অফিসার", 6);
        var g8 = new Grade("G8", "Manager", "ম্যানেজার", 8);
        var salesManager = new Position("SAL-MGR", "Sales manager", "বিক্রয় ম্যানেজার", sales.Id, g8.Id, 1);
        var buyingManager = new Position("PUR-MGR", "Purchasing manager", "ক্রয় ম্যানেজার", buying.Id, g8.Id, 1);
        var salesOfficer = new Position("SAL-OFF", "Sales officer", "সেলস অফিসার", sales.Id, g5.Id, 3);
        var buyingOfficer = new Position("PUR-OFF", "Purchasing officer", "ক্রয় কর্মকর্তা", buying.Id, g5.Id, 1);
        var seniorSales = new Position("SAL-SNR", "Senior sales officer", "সিনিয়র সেলস অফিসার", sales.Id, g6.Id, 1);
        db.AddRange(sales, buying, g5, g6, g8, salesManager, buyingManager, salesOfficer, buyingOfficer, seniorSales);
        await db.SaveChangesAsync();

        var employees = services.GetRequiredService<EmployeeService>();
        var password = AccountService.TemporaryPassword();
        var sumaiya = await Hire("E-1017", "Sumaiya Islam", salesManager, null, new(2021, 6, 1));
        await Hire("E-1031", "Rubina Parvin", buyingManager, null, new(2022, 2, 1));
        await Hire("E-1088", "Tanvir Ahmed", salesOfficer, sumaiya, new(2024, 2, 1));
        db.AddRange(
            new Account("hr1", "HR 1", null, [Roles.HrAdmin, Roles.Payroll], password, false),
            new Account("hr2", "HR 2", null, [Roles.HrAdmin], password, false),
            new Account("hrhead", "Head of HR", null, [Roles.HrHead], password, false),
            new Account("management", "Management", null, [Roles.Management], password, false));
        await db.SaveChangesAsync();
        return [$"Demo accounts: hr1, hr2, hrhead, management, e-1017, e-1031, e-1088. The password of all of them: {password}"];

        async Task<Guid> Hire(string no, string name, Position position, Guid? manager, DateOnly date)
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var id = await employees.HireAsync(new(no, name, null, null, date, position.Id, manager, "VACANT", ProbationMonths: 0), default);
            await transaction.CommitAsync();
            db.Add(new Account(no, name, id, [], password, false));
            return id;
        }
    }
}
