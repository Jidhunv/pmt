using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// The checklist master and its answers. Questions are documents, so the delivery and developer leads can add,
// reword or switch off questions without a code change. Questions are never deleted, only switched off, so the
// history of answers stays readable.
public static class ChecklistEndpoints
{
    public sealed record QuestionBody(string? Area, string? Text, string? Hint);
    public sealed record QuestionPatch(string? Area, string? Text, string? Hint, bool? Active);
    public sealed record AnswerBody(string Answer, string? Notes);

    private static readonly string[] Answers = ["yes", "no", "na"];

    public static void MapChecklistEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/checklists").RequireAuthorization();

        api.MapGet("/questions", ListQuestions);                       // team.view
        api.MapPost("/questions", AddQuestion);                        // projects.manage
        api.MapPatch("/questions/{key}", UpdateQuestion);              // projects.manage
        api.MapGet("/projects/{id:guid}/answers", ProjectAnswers);     // team.view
        api.MapPut("/projects/{id:guid}/answers/{key}", SaveProjectAnswer); // stages.answer
        api.MapGet("/day/answers", DayAnswers);                        // team.view, ?date=
        api.MapPut("/day/answers/{key}", SaveDayAnswer);               // ops.answer, ?date=
    }

    // Writes the starting questions the first time the master is opened. After that the master is the team's own list.
    // Adds each starting question the master does not have yet, by key. Questions already there, including any the team
    // has reworded or switched off, are never changed, so new defaults reach existing installs without overwriting work.
    private static async Task EnsureDefaults(AppDbContext db)
    {
        var have = await db.Documents.Where(d => d.Collection == DocumentStore.ChecklistQuestions).Select(d => d.Key).ToListAsync();
        var missing = ChecklistDefaults.Questions.Where(q => !have.Contains(q.Key)).ToList();
        if (missing.Count == 0) return;
        foreach (var q in missing) DocumentStore.Put(db, DocumentStore.ChecklistQuestions, q.Key, q, null);
        await db.SaveChangesAsync();
    }

    private static async Task<IResult> ListQuestions(HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;

        await EnsureDefaults(db);
        var questions = (await DocumentStore.ListAsync<ChecklistQuestion>(db, DocumentStore.ChecklistQuestions))
            .Select(x => x.Body).OrderBy(q => q.Area).ThenBy(q => q.Order).ToList();
        return Results.Ok(new { areas = ChecklistAreas.All, questions });
    }

    private static async Task<IResult> AddQuestion(QuestionBody body, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;

        var area = ChecklistAreas.Find(body.Area ?? "");
        if (area is null) return Results.BadRequest(new { error = "Choose an area for the question." });
        var text = (body.Text ?? "").Trim();
        if (text.Length < 5 || text.Length > 500) return Results.BadRequest(new { error = "A question needs 5 to 500 characters." });
        var hint = (body.Hint ?? "").Trim();
        if (hint.Length > 500) return Results.BadRequest(new { error = "The hint must be 500 characters or fewer." });

        await EnsureDefaults(db);
        var all = (await DocumentStore.ListAsync<ChecklistQuestion>(db, DocumentStore.ChecklistQuestions)).Select(x => x.Body).ToList();
        var key = "q-" + Guid.NewGuid().ToString("N")[..10];
        var question = new ChecklistQuestion(key, area.Key, text, hint, all.Where(q => q.Area == area.Key).DefaultIfEmpty().Max(q => q?.Order ?? 0) + 1, true);

        DocumentStore.Put(db, DocumentStore.ChecklistQuestions, key, question, me!.Id);
        Common.Audit(db, ctx, me.Id, "checklist.question-add", "checklist-question", key, text);
        await db.SaveChangesAsync();
        return Results.Ok(question);
    }

    private static async Task<IResult> UpdateQuestion(string key, QuestionPatch patch, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.ManageProjects);
        if (deny is not null) return deny;

        await EnsureDefaults(db);
        var (_, current) = await DocumentStore.GetAsync<ChecklistQuestion>(db, DocumentStore.ChecklistQuestions, key);
        if (current is null) return Results.NotFound(new { error = "Unknown question." });

        var area = patch.Area is null ? current.Area : ChecklistAreas.Find(patch.Area)?.Key;
        if (area is null) return Results.BadRequest(new { error = "Choose a valid area." });
        var text = patch.Text is null ? current.Text : patch.Text.Trim();
        if (text.Length < 5 || text.Length > 500) return Results.BadRequest(new { error = "A question needs 5 to 500 characters." });
        var hint = patch.Hint is null ? current.Hint : patch.Hint.Trim();
        if (hint.Length > 500) return Results.BadRequest(new { error = "The hint must be 500 characters or fewer." });

        var updated = current with
        {
            Area = area,
            Text = text,
            Hint = hint,
            Active = patch.Active ?? current.Active,
            Order = area == current.Area ? current.Order : (await DocumentStore.ListAsync<ChecklistQuestion>(db, DocumentStore.ChecklistQuestions))
                .Select(x => x.Body).Where(q => q.Area == area).DefaultIfEmpty().Max(q => q?.Order ?? 0) + 1,
        };
        DocumentStore.Put(db, DocumentStore.ChecklistQuestions, key, updated, me!.Id);
        Common.Audit(db, ctx, me.Id, "checklist.question-edit", "checklist-question", key, updated.Active ? "active" : "switched off");
        await db.SaveChangesAsync();
        return Results.Ok(updated);
    }

    private static async Task<IResult> ProjectAnswers(Guid id, HttpContext ctx, AppDbContext db)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;
        if (!await db.Projects.AnyAsync(p => p.Id == id)) return Results.NotFound(new { error = "Project not found." });

        return Results.Ok(new { projectId = id, rows = await BuildRows(db, ChecklistAreas.Scope_Project, id.ToString()) });
    }

    private static async Task<IResult> SaveProjectAnswer(Guid id, string key, AnswerBody body, HttpContext ctx, AppDbContext db)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.AnswerStages);
        if (deny is not null) return deny;
        if (!await db.Projects.AnyAsync(p => p.Id == id)) return Results.NotFound(new { error = "Project not found." });

        return await SaveAnswer(ctx, db, me!, ChecklistAreas.Scope_Project, id.ToString(), key, body);
    }

    private static async Task<IResult> DayAnswers(string? date, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (_, deny) = await Common.Require(ctx, db, Perm.ViewTeam);
        if (deny is not null) return deny;

        var day = Common.ParseDate(date, Insights.PreviousWorkingDay(Common.Today(rules)));
        return Results.Ok(new { date = day, rows = await BuildRows(db, ChecklistAreas.Scope_Day, day.ToString("yyyy-MM-dd")) });
    }

    private static async Task<IResult> SaveDayAnswer(string key, string? date, AnswerBody body, HttpContext ctx, AppDbContext db, AttendanceRules rules)
    {
        var (me, deny) = await Common.Require(ctx, db, Perm.AnswerOps);
        if (deny is not null) return deny;

        var day = Common.ParseDate(date, Insights.PreviousWorkingDay(Common.Today(rules)));
        return await SaveAnswer(ctx, db, me!, ChecklistAreas.Scope_Day, day.ToString("yyyy-MM-dd"), key, body);
    }

    // The active questions for one scope, each with the answer given for this project or day.
    private static async Task<List<object>> BuildRows(AppDbContext db, string scope, string scopeId)
    {
        await EnsureDefaults(db);
        var areas = ChecklistAreas.All.Where(a => a.Scope == scope).Select(a => a.Key).ToHashSet();
        var questions = (await DocumentStore.ListAsync<ChecklistQuestion>(db, DocumentStore.ChecklistQuestions))
            .Select(x => x.Body).Where(q => q.Active && areas.Contains(q.Area)).OrderBy(q => q.Area).ThenBy(q => q.Order).ToList();
        var answers = await DocumentStore.ListAsync<AnswerRecord>(db, DocumentStore.ChecklistAnswers, scopeId + "|");
        var people = await db.Users.ToDictionaryAsync(u => u.Id, u => u.Name);

        return questions.Select(q =>
        {
            var a = answers.FirstOrDefault(x => x.Row.Key == scopeId + "|" + q.Key).Body;
            var status = a is null ? "not-answered" : a.Answer == "no" ? "attention" : "ok";
            return (object)new
            {
                q.Key, q.Area, q.Text, q.Hint,
                answer = a?.Answer ?? "",
                notes = a?.Notes ?? "",
                answeredBy = a is null ? "" : people.GetValueOrDefault(a.By, "Former member"),
                answeredAt = a?.At,
                status,
            };
        }).ToList();
    }

    private static async Task<IResult> SaveAnswer(HttpContext ctx, AppDbContext db, AppUser me, string scope, string scopeId, string key, AnswerBody body)
    {
        if (!Answers.Contains(body.Answer)) return Results.BadRequest(new { error = "Answer must be yes, no or na." });
        var notes = (body.Notes ?? "").Trim();
        if (notes.Length > 2000) return Results.BadRequest(new { error = "Notes must be 2000 characters or fewer." });

        await EnsureDefaults(db);
        var (_, question) = await DocumentStore.GetAsync<ChecklistQuestion>(db, DocumentStore.ChecklistQuestions, key);
        var areaScope = question is null ? null : ChecklistAreas.Find(question.Area)?.Scope;
        if (question is null || !question.Active || areaScope != scope)
            return Results.BadRequest(new { error = "This question is not asked for this item." });

        var record = new AnswerRecord(body.Answer, notes, me.Id, DateTimeOffset.UtcNow);
        DocumentStore.Put(db, DocumentStore.ChecklistAnswers, scopeId + "|" + key, record, me.Id);
        Common.Audit(db, ctx, me.Id, "checklist.answer", "checklist-answer", $"{scopeId}:{key}", body.Answer);
        await db.SaveChangesAsync();
        return Results.Ok(new { key, answer = record.Answer, notes = record.Notes });
    }

    // What one answer document holds.
    public sealed record AnswerRecord(string Answer, string Notes, Guid By, DateTimeOffset At);
}
