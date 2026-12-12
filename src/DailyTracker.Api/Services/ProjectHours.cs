using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Services;

// The hours a project was planned for, and the hours its team has actually spent on it.
// Planned hours are the hours the project manager entered at onboarding, plus the build estimate of every feature and
// enhancement. Actual hours are every timer run on its work items, by every team member (developers, testers, and so on).
// Money is hours times each person's hourly cost: that part is computed only for people with the cost permission.
public static class ProjectHours
{
    public sealed record PersonHours(Guid UserId, long Seconds);

    public sealed record Health(decimal PlannedHours, decimal ActualHours, decimal Percent, bool Bleeding, IReadOnlyList<PersonHours> People);

    public static async Task<Health?> ComputeAsync(AppDbContext db, Guid projectId, DateTimeOffset now)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId);
        if (project is null) return null;

        var items = await db.Items.AsNoTracking().Where(i => i.ProjectId == projectId)
            .Select(i => new { i.Id, i.Type, i.EstimateMinutes }).ToListAsync();
        var plannedMinutes = project.PlannedMinutes
            + items.Where(i => i.Type is ItemTypes.Feature or ItemTypes.Enhancement).Sum(i => i.EstimateMinutes ?? 0);

        var ids = items.Select(i => i.Id).ToList();
        var timers = ids.Count == 0 ? [] : await db.WorkTimers.AsNoTracking().Where(t => ids.Contains(t.ItemId))
            .Select(t => new { t.UserId, t.StartedAt, t.StoppedAt }).ToListAsync();
        var people = timers.GroupBy(t => t.UserId)
            .Select(g => new PersonHours(g.Key, g.Sum(t => Seconds(t.StartedAt, t.StoppedAt ?? now))))
            .ToList();

        var actualSeconds = people.Sum(p => p.Seconds);
        var planned = plannedMinutes / 60m;
        var actual = actualSeconds / 3600m;
        var percent = planned == 0 ? (actual == 0 ? 0 : 100) : Math.Round(actual / planned * 100, 1);
        return new Health(Math.Round(planned, 2), Math.Round(actual, 2), percent, actual > planned, people);
    }

    private static long Seconds(DateTimeOffset start, DateTimeOffset end) => Math.Max(0, (long)(end - start).TotalSeconds);
}
