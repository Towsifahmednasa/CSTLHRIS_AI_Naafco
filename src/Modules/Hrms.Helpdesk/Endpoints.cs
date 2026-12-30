using Hrms.Contracts;
using Hrms.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Helpdesk;

public enum QueueView { Open, Mine, Free, Late, Waiting, Solved, All }

public sealed record HelpText(string? Subject, string? Text);
public sealed record VoteBody(bool Helped);

internal static class Endpoints
{
    private const int PageSize = 50;

    private static async Task<object> Done(Guid id, Task work)
    {
        await work;
        return new { Id = id };
    }

    private static IResult Created(object body) => Results.Json(body, statusCode: StatusCodes.Status201Created);

    public static void MapTickets(this RouteGroupBuilder help)
    {
        // What everybody sees first: the subjects, the own tickets, and whether there is a queue to look at.
        help.MapGet("/", async (HrmsDbContext db, TicketService service, ICurrentUser user, BusinessCalendar calendar, IDrafting drafting, CancellationToken ct) =>
        {
            var (categories, now, bangla) = (await service.CategoriesAsync(ct), calendar.LocalNow, service.IsBangla);
            var mine = user.EmploymentId is { } me ? await db.Set<Ticket>().AsNoTracking().Where(t => t.RequesterId == me).OrderByDescending(t => t.At).Take(200).ToListAsync(ct) : [];
            var helps = (await service.MineToHelpAsync(ct)).ToHashSet();
            return new
            {
                Categories = categories.Values.Where(c => !c.Data.IsRetired).OrderBy(c => c.Data.In(bangla)).Select(c => new { c.Id, Name = c.Data.In(bangla), About = c.Data.AboutIn(bangla), c.Data.IsConfidential, c.Data.AnswerHours, c.Data.SolveHours, CanHelp = helps.Contains(c.Id) }),
                Tickets = mine.Select(t => new { t.Id, t.Number, t.Subject, Category = categories[t.CategoryId].Data.In(bangla), State = t.State.ToString(), t.At, t.HelperName, t.Rating, SolveDue = t.IsOver ? null : (DateTime?)t.SolveDue, IsLate = !t.IsOver && t.IsSolveLate(now) }),
                HasQueue = helps.Count > 0, CanAsk = user.EmploymentId is not null, CanSet = user.IsHr(), SeesReport = service.IsHelper || user.IsInRole(Roles.Management), HasAssistant = drafting.IsAvailable,
            };
        });
        help.MapGet("/tickets", async (HrmsDbContext db, TicketService service, IEmployeeDirectory employees, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct,
            QueueView view = QueueView.Open, Guid? categoryId = null, string? search = null, int page = 1) =>
        {
            var all = await QueueAsync(view, categoryId, search, service, employees, user, calendar, ct);
            var now = calendar.LocalNow;
            var open = (await service.ToHelpAsync(ct)).Where(t => t.State != TicketState.Solved && t.State != TicketState.Closed);
            var ordered = view is QueueView.Solved or QueueView.All ? all.OrderByDescending(t => t.At) : all.OrderBy(t => t.SolveDue);
            return new
            {
                Total = await all.CountAsync(ct), PageSize, Items = await RowsAsync(await ordered.ThenBy(t => t.Id).Skip((Math.Max(page, 1) - 1) * PageSize).Take(PageSize).AsNoTracking().ToListAsync(ct), service, employees, now, ct),
                Counts = new { Open = await open.CountAsync(ct), Mine = await open.CountAsync(t => t.HelperUserId == user.UserId, ct), Free = await open.CountAsync(t => t.HelperUserId == null, ct), Late = await Late(open, now).CountAsync(ct), Waiting = await open.CountAsync(t => t.State == TicketState.Waiting, ct) },
            };
        });
        help.MapGet("/tickets.xlsx", async (TicketService service, IEmployeeDirectory employees, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, QueueView view = QueueView.All, Guid? categoryId = null, string? search = null) =>
        {
            var rows = await RowsAsync(await (await QueueAsync(view, categoryId, search, service, employees, user, calendar, ct)).OrderByDescending(t => t.At).Take(20_000).AsNoTracking().ToListAsync(ct), service, employees, calendar.LocalNow, ct);
            return Excel.File("tickets", ["Number", "Sent", "Employee", "Subject", "About", "Priority", "Status", "Helper", "Answer by", "Answered", "Solve by", "Solved", "Opened again", "Stars", "Comment"],
                rows.Select(t => new object?[] { t.Number, t.At, t.Requester, t.Subject, t.Category, t.Priority, t.State, t.HelperName, t.AnswerDue, t.AnsweredAt, t.SolveDue, t.SolvedAt, t.Reopened, t.Rating, t.RatingNote }));
        });
        help.MapPost("/tickets", async (TicketBody body, TicketService service, CancellationToken ct) =>
        {
            var (id, number) = await service.SendAsync(body, ct);
            return Created(new { Id = id, Number = number });
        });
        help.MapGet("/tickets/{id:guid}", async (Guid id, HrmsDbContext db, TicketService service, IEmployeeDirectory employees, IDrafting drafting, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct) =>
        {
            var (t, isRequester) = await service.OpenAsync(id, ct);
            var (categories, settings, now) = (await service.CategoriesAsync(ct), await service.SettingsAsync(ct), calendar.LocalNow);
            var entries = await db.Set<TicketEntry>().AsNoTracking().Where(e => e.TicketId == id && (!isRequester || e.Kind != TicketEntryKind.Note)).OrderBy(e => e.Order).ToListAsync(ct);
            var files = await db.Set<TicketFile>().Where(f => f.TicketId == id).Select(f => new { f.Id, f.Name }).ToDictionaryAsync(f => f.Id, f => f.Name, ct);
            var category = categories[t.CategoryId].Data;
            var helps = isRequester ? [] : (await service.MineToHelpAsync(ct)).ToHashSet();
            return new
            {
                t.Id, t.Number, t.Subject, State = t.State.ToString(), Priority = t.Priority.ToString(), t.CategoryId, Category = category.In(service.IsBangla), category.IsConfidential, t.At, t.SentByName, More = isRequester ? t.More with { FollowUpOn = null } : t.More, t.HelperUserId, t.HelperName, t.AnswerDue, t.AnsweredAt, t.SolveDue, t.SolvedAt,
                IsAnswerLate = t.IsAnswerLate(now), IsSolveLate = t.IsSolveLate(now), t.Reopened, t.Rating, t.RatingNote, IsRequester = isRequester, t.RequesterId, Requester = (await employees.NamesAsync([t.RequesterId], ct)).GetValueOrDefault(t.RequesterId),
                ClosesOn = t.State == TicketState.Solved ? t.SolvedAt?.AddDays(settings.CloseDays) : null, CanDraft = !isRequester && drafting.IsAvailable && !category.IsConfidential, SeesEmployee = !isRequester && user.IsHr(),
                Helpers = isRequester ? [] : (await service.HelpersAsync(category, t.RequesterId, ct)).Select(h => new { h.UserId, h.Name }).ToArray(),
                Categories = isRequester ? [] : categories.Values.Where(c => !c.Data.IsRetired || c.Id == t.CategoryId).Select(c => new { c.Id, Name = c.Data.In(service.IsBangla), StaysMine = helps.Contains(c.Id) }).OrderBy(c => c.Name).ToArray(),
                Entries = entries.Select(e => new { e.Order, Kind = e.Kind.ToString(), e.IsFromRequester, e.ByName, e.At, e.Text, e.FileId, FileName = e.FileId is { } f ? files.GetValueOrDefault(f) : null }),
            };
        });
        help.MapPost("/tickets/{id:guid}/messages", (Guid id, TicketMessageBody body, TicketService service, CancellationToken ct) => Done(id, service.WriteAsync(id, body, null, ct)));
        help.MapPost("/tickets/{id:guid}/files", async (Guid id, IFormFile file, [FromForm] bool? isNote, TicketService service, CancellationToken ct) =>
        {
            await service.WriteAsync(id, new(null, isNote == true), await Uploads.ReadAsync(file, ct), ct);
            return new { Id = id };
        }).DisableAntiforgery(); // signed in by a header, which no other site can send
        help.MapGet("/tickets/{id:guid}/files/{fileId:guid}", async (Guid id, Guid fileId, HrmsDbContext db, TicketService service, HttpContext http, CancellationToken ct) =>
        {
            var (_, isRequester) = await service.OpenAsync(id, ct);
            var file = await db.Set<TicketFile>().AsNoTracking().SingleOrDefaultAsync(f => f.Id == fileId && f.TicketId == id, ct);
            if (file is null || (isRequester && await db.Set<TicketEntry>().AnyAsync(e => e.FileId == fileId && e.Kind == TicketEntryKind.Note, ct)))
                throw new NotFoundException("File");
            return Uploads.Send(http, file.Name, file.ContentType, file.Content);
        });
        help.MapPut("/tickets/{id:guid}", (Guid id, TicketWorkBody body, TicketService service, CancellationToken ct) => Done(id, service.WorkAsync(id, body, ct)));
        help.MapPost("/tickets/{id:guid}/rating", (Guid id, TicketRatingBody body, TicketService service, CancellationToken ct) => Done(id, service.RateAsync(id, body, ct)));
        help.MapPost("/tickets/{id:guid}/end", (Guid id, TicketService service, CancellationToken ct) => Done(id, service.EndAsync(id, ct)));
        help.MapPost("/tickets/{id:guid}/draft", async (Guid id, ArticleService articles, CancellationToken ct) =>
        {
            var (text, from) = await articles.DraftReplyAsync(id, ct);
            return new { Text = text, From = from.Select(f => new { f.Kind, f.Title, f.Link }) };
        });
        help.MapGet("/report", ReportAsync);
    }

    public static void MapArticles(this RouteGroupBuilder help)
    {
        // POSTs, so that what somebody writes to HR never stands in an address.
        help.MapPost("/find", async (HelpText body, ArticleService articles, CancellationToken ct) => (await articles.FindAsync($"{body.Subject} {body.Text}", 3, ct)).Select(f => new { f.Kind, f.Title, Text = Words.Cut(f.Text, 300), f.Link }));
        help.MapPost("/sort", async (HelpText body, ArticleService articles, CancellationToken ct) =>
        {
            var (category, priority) = await articles.SortAsync(Words.Text(body.Subject), body.Text ?? "", ct);
            return new { CategoryId = category, Priority = priority.ToString() };
        });
        help.MapGet("/articles", async (HrmsDbContext db, ArticleService articles, TicketService service, CancellationToken ct) =>
        {
            var (all, categories) = (await articles.ReadableAsync(ct), await service.CategoriesAsync(ct));
            var votes = (await db.Set<ArticleVote>().GroupBy(v => new { v.ArticleId, v.Helped }).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct)).ToDictionary(g => (g.Key.ArticleId, g.Key.Helped), g => g.Count);
            return new
            {
                articles.CanWrite, Items = all.OrderByDescending(a => votes.GetValueOrDefault((a.Id, true)) - votes.GetValueOrDefault((a.Id, false))).ThenBy(a => a.Data.TitleIn(service.IsBangla)).Select(a => new
                {
                    a.Id, Title = a.Data.TitleIn(service.IsBangla), Text = Words.Cut(a.Data.TextIn(service.IsBangla), 200), a.Data.CategoryId, Category = a.Data.CategoryId is { } c ? categories[c].Data.In(service.IsBangla) : null, a.Data.IsPublished, a.ChangedOn, Helped = votes.GetValueOrDefault((a.Id, true)), DidNot = votes.GetValueOrDefault((a.Id, false)),
                }),
            };
        });
        help.MapGet("/articles/{id:guid}", async (Guid id, HrmsDbContext db, ArticleService articles, TicketService service, ICurrentUser user, CancellationToken ct) =>
        {
            var a = (await articles.ReadableAsync(ct)).SingleOrDefault(a => a.Id == id) ?? throw new NotFoundException("Article");
            var mine = await db.Set<ArticleVote>().Where(v => v.ArticleId == id && v.EmploymentId == user.EmploymentId).Select(v => (bool?)v.Helped).SingleOrDefaultAsync(ct);
            return new { a.Id, Title = a.Data.TitleIn(service.IsBangla), Text = a.Data.TextIn(service.IsBangla), a.ChangedOn, a.ChangedBy, a.Data.IsPublished, a.Data.CategoryId, MyVote = mine, CanVote = user.EmploymentId is not null, articles.CanWrite, Data = articles.CanWrite ? a.Data : null };
        });
        help.MapPost("/articles", async (ArticleData body, ArticleService articles, CancellationToken ct) => Created(new { Id = await articles.SaveAsync(null, body, ct) }));
        help.MapPut("/articles/{id:guid}", (Guid id, ArticleData body, ArticleService articles, CancellationToken ct) => Done(id, articles.SaveAsync(id, body, ct)));
        help.MapDelete("/articles/{id:guid}", (Guid id, ArticleService articles, CancellationToken ct) => Done(id, articles.RemoveAsync(id, ct)));
        help.MapPost("/articles/{id:guid}/vote", (Guid id, VoteBody body, ArticleService articles, CancellationToken ct) => Done(id, articles.VoteAsync(id, body.Helped, ct)));
    }

    /// <summary>Ready words for helpers.</summary>
    public static void MapReplies(this RouteGroupBuilder help)
    {
        help.MapGet("/replies", async (HrmsDbContext db, TicketService service, CancellationToken ct) =>
        {
            await RequireHelperAsync(service, ct);
            return (await db.Set<Reply>().AsNoTracking().ToListAsync(ct)).OrderBy(r => r.Data.Name).Select(r => new { r.Id, r.Data });
        });
        help.MapPost("/replies", async (ReplyData body, HrmsDbContext db, TicketService service, CancellationToken ct) =>
        {
            await RequireHelperAsync(service, ct);
            var reply = new Reply(await CheckedAsync(body, service, ct));
            db.Add(reply);
            await db.SaveChangesAsync(ct);
            return Created(new { reply.Id });
        });
        help.MapPut("/replies/{id:guid}", async (Guid id, ReplyData body, HrmsDbContext db, TicketService service, CancellationToken ct) =>
        {
            await RequireHelperAsync(service, ct);
            (await db.Set<Reply>().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Reply")).Data = await CheckedAsync(body, service, ct);
            await db.SaveChangesAsync(ct);
            return new { Id = id };
        });
        help.MapDelete("/replies/{id:guid}", async (Guid id, HrmsDbContext db, TicketService service, CancellationToken ct) =>
        {
            await RequireHelperAsync(service, ct);
            db.Remove(await db.Set<Reply>().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Reply"));
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    private static async Task RequireHelperAsync(TicketService service, CancellationToken ct)
    {
        if ((await service.MineToHelpAsync(ct)).Count == 0)
            throw new ForbiddenException("You do not have permission for this action.");
    }

    private static async Task<ReplyData> CheckedAsync(ReplyData body, TicketService service, CancellationToken ct) =>
        body.CategoryId is { } c && !(await service.CategoriesAsync(ct)).ContainsKey(c) ? throw new DomainException("help.subject", "Choose what it is about.") : body.Checked();

    public static void MapSetup(this RouteGroupBuilder help)
    {
        help.MapGet("/settings", async (TicketService service, IMailbox mailbox, IAccountDirectory accounts, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            var categories = (await service.CategoriesAsync(ct)).Values.OrderBy(c => c.Data.IsRetired).ThenBy(c => c.Data.Name).ToList();
            var people = (await accounts.FindAsync([], [Roles.HrAdmin, Roles.HrHead, Roles.Helpdesk, Roles.Payroll, Roles.Cases, Roles.Training, Roles.Assets], ct)).ToList();
            foreach (var id in categories.SelectMany(c => c.Data.Helpers).Distinct().Where(id => people.All(p => p.UserId != id)).ToList())
            {
                if (await accounts.GetAsync(id, ct) is { } account)
                    people.Add(account);
            }
            return new { Settings = await service.SettingsAsync(ct), HasMailbox = mailbox.IsOn, Categories = categories.Select(c => new { c.Id, c.Data }), People = people.OrderBy(p => p.Name).Select(p => new { p.UserId, p.Name }) };
        });
        help.MapPut("/settings", async (HelpdeskSettingsData body, HrmsDbContext db, TicketService service, ICurrentUser user, CancellationToken ct) =>
        {
            user.RequireRole(Roles.HrAdmin, Roles.HrHead);
            if (body.EmailCategoryId is { } c && !(await service.CategoriesAsync(ct)).ContainsKey(c))
                throw new DomainException("help.subject", "Choose what it is about.");
            (await db.Set<HelpdeskSettings>().SingleAsync(ct)).Set(body);
            await db.SaveChangesAsync(ct);
            return body;
        });
        help.MapPost("/categories", async (CategoryData body, HrmsDbContext db, IAccountDirectory accounts, ICurrentUser user, CancellationToken ct) => Created(new { Id = await SaveAsync(null, body, db, accounts, user, ct) }));
        help.MapPut("/categories/{id:guid}", async (Guid id, CategoryData body, HrmsDbContext db, IAccountDirectory accounts, ICurrentUser user, CancellationToken ct) => new { Id = await SaveAsync(id, body, db, accounts, user, ct) });
    }

    private static async Task<Guid> SaveAsync(Guid? id, CategoryData body, HrmsDbContext db, IAccountDirectory accounts, ICurrentUser user, CancellationToken ct)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead);
        var data = body.Checked();
        var category = id is null ? new Category(data) : await db.Set<Category>().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Category");
        // Only the head of HR opens up what was confidential, or says who reads it.
        if (!user.IsInRole(Roles.HrHead) && id is not null && category.Data.IsConfidential && (!data.IsConfidential || !data.Helpers.ToHashSet().SetEquals(category.Data.Helpers)))
            throw new ForbiddenException("Only the head of HR changes who reads confidential tickets.");
        foreach (var helper in data.Helpers.Except(id is null ? [] : category.Data.Helpers))
        {
            if (await accounts.GetAsync(helper, ct) is null)
                throw new DomainException("help.helper", "This person cannot answer this ticket.");
        }
        category.Data = data;
        if (id is null)
            db.Add(category);
        await db.SaveChangesAsync(ct);
        return category.Id;
    }

    private static IQueryable<Ticket> Late(IQueryable<Ticket> open, DateTime now) => open.Where(t => t.State != TicketState.Waiting && (t.SolveDue < now || (t.AnsweredAt == null && t.AnswerDue < now)));

    private static async Task<IQueryable<Ticket>> QueueAsync(QueueView view, Guid? categoryId, string? search, TicketService service, IEmployeeDirectory employees, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct)
    {
        if ((await service.MineToHelpAsync(ct)).Count == 0)
            throw new ForbiddenException("You do not have permission for this action.");
        var all = await service.ToHelpAsync(ct);
        var open = all.Where(t => t.State != TicketState.Solved && t.State != TicketState.Closed);
        var found = view switch
        {
            QueueView.Open => open, QueueView.Mine => open.Where(t => t.HelperUserId == user.UserId), QueueView.Free => open.Where(t => t.HelperUserId == null), QueueView.Late => Late(open, calendar.LocalNow),
            QueueView.Waiting => open.Where(t => t.State == TicketState.Waiting), QueueView.Solved => all.Where(t => t.State == TicketState.Solved || t.State == TicketState.Closed), _ => all,
        };
        if (categoryId is { } category)
            found = found.Where(t => t.CategoryId == category);
        if (Words.Cut(search, 100) is { Length: > 0 } words)
        {
            var people = (await employees.EveryoneAsync(ct)).Where(p => p.FullName.Contains(words, StringComparison.OrdinalIgnoreCase) || p.EmployeeNo.Equals(words, StringComparison.OrdinalIgnoreCase)).Select(p => p.Id).Take(500).ToList();
            found = found.Where(t => t.Number.Contains(words) || t.Subject.Contains(words) || people.Contains(t.RequesterId));
        }
        return found;
    }

    private sealed record Row(Guid Id, string Number, DateTime At, string? Requester, string Subject, string Category, bool IsConfidential, string Priority, string State, string? HelperName, DateTime AnswerDue, DateTime? AnsweredAt, DateTime SolveDue, DateTime? SolvedAt, int Reopened, int? Rating, string? RatingNote, bool IsLate);

    private static async Task<List<Row>> RowsAsync(List<Ticket> tickets, TicketService service, IEmployeeDirectory employees, DateTime now, CancellationToken ct)
    {
        var (categories, names) = (await service.CategoriesAsync(ct), await employees.NamesAsync(tickets.Select(t => t.RequesterId).Distinct().ToList(), ct));
        return tickets.Select(t => new Row(t.Id, t.Number, t.At, names.GetValueOrDefault(t.RequesterId), t.Subject, categories[t.CategoryId].Data.In(service.IsBangla), categories[t.CategoryId].Data.IsConfidential, t.Priority.ToString(), t.State.ToString(), t.HelperName, t.AnswerDue, t.AnsweredAt, t.SolveDue, t.SolvedAt, t.Reopened, t.Rating, t.RatingNote,
            !t.IsOver && t.State != TicketState.Waiting && (t.SolveDue < now || (t.AnsweredAt is null && t.AnswerDue < now)))).ToList();
    }

    /// <summary>How the helpdesk does over a time: only of the subjects that the caller answers.</summary>
    private static async Task<object> ReportAsync(HrmsDbContext db, TicketService service, ICurrentUser user, BusinessCalendar calendar, CancellationToken ct, DateOnly? from = null, DateOnly? to = null)
    {
        user.RequireRole(Roles.HrAdmin, Roles.HrHead, Roles.Helpdesk, Roles.Management);
        var (first, last, now) = (from ?? calendar.Today.AddMonths(-3), to ?? calendar.Today, calendar.LocalNow);
        if (last < first || last.DayNumber - first.DayNumber > 1100)
            throw new DomainException("help.report", "Choose at most three years.");
        var (start, end, sees) = (first.ToDateTime(default), last.AddDays(1).ToDateTime(default), await service.MineToHelpAsync(ct));
        var isTop = user.IsInRole(Roles.Management) || user.IsInRole(Roles.HrHead); // numbers of all subjects, without a single ticket
        var all = await db.Set<Ticket>().AsNoTracking().Where(t => t.At >= start && t.At < end && (isTop || sees.Contains(t.CategoryId))).ToListAsync(ct);
        var categories = await service.CategoriesAsync(ct);
        static int? Percent(int part, int whole) => whole == 0 ? null : (int)Math.Round(100.0 * part / whole);
        object Of(IReadOnlyCollection<Ticket> some)
        {
            // Those not yet due say nothing about whether it was in time.
            var answers = some.Where(t => t.AnsweredAt is not null || t.IsOver || t.AnswerDue < now).ToList();
            var solutions = some.Where(t => t.IsOver || (t.State != TicketState.Waiting && t.SolveDue < now)).ToList();
            var stars = some.Where(t => t.Rating is not null).Select(t => t.Rating!.Value).ToList();
            return new
            {
                Count = some.Count, Open = some.Count(t => !t.IsOver), AnsweredInTime = Percent(answers.Count(t => !t.IsAnswerLate(now)), answers.Count), SolvedInTime = Percent(solutions.Count(t => !t.IsSolveLate(now)), solutions.Count),
                Reopened = some.Count(t => t.Reopened > 0), Stars = stars.Count == 0 ? null : (double?)Math.Round(stars.Average(), 1), Ratings = stars.Count,
            };
        }
        return new
        {
            From = first, To = last, Total = Of(all), Months = all.GroupBy(t => new DateOnly(t.At.Year, t.At.Month, 1)).OrderBy(g => g.Key).Select(g => new { Month = g.Key, Count = g.Count(), Solved = g.Count(t => t.IsOver) }),
            Categories = all.GroupBy(t => t.CategoryId).OrderByDescending(g => g.Count()).Select(g => new { g.Key, Name = categories[g.Key].Data.In(service.IsBangla), Numbers = Of(g.ToList()) }),
            Helpers = all.Where(t => t.HelperUserId is not null).GroupBy(t => t.HelperUserId).OrderByDescending(g => g.Count()).Select(g => new { g.Key, Name = g.First().HelperName, Numbers = Of(g.ToList()) }),
        };
    }
}
