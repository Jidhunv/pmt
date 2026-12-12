using DailyTracker.Api.Data;

namespace DailyTracker.Api.Services;

// Forecasts when a project will finish from how long similar work has really taken.
// History: finished items from the last year, measured from their first "started" step to their first "finished" step,
// in working days. Each open item is given the typical (median) time for its type, and the total is shared across the
// project's developers and leads. Nothing is stored: the forecast is worked out again each time it is asked for, so it
// moves as work is finished, added or delayed.
public static class ProjectForecast
{
    public const int HistoryDays = 365;
    public const double DefaultDays = 3;   // used for a type with no finished history yet

    public static readonly string[] BuildTypes = [ItemTypes.Feature, ItemTypes.Subtask, ItemTypes.Task, ItemTypes.Bug, ItemTypes.Enhancement];

    public sealed record Sample(string Type, double Days);

    public sealed record TypeRow(string Type, int Open, double TypicalDays, int BasedOn);

    public sealed record Result(
        double RemainingDays, int Team, int WorkingDaysNeeded, DateOnly Finish,
        DateOnly? Deadline, string Status, int SlackDays, IReadOnlyList<TypeRow> ByType);

    // The working days an item took, from its start to its finish. At least one day.
    public static double? Duration(DateTimeOffset? started, DateTimeOffset? finished)
    {
        if (started is null || finished is null || finished < started) return null;
        var days = Calc.WorkingDays(DateOnly.FromDateTime(started.Value.UtcDateTime), DateOnly.FromDateTime(finished.Value.UtcDateTime));
        return Math.Max(1, days);
    }

    public static double Median(IReadOnlyList<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        var n = sorted.Count;
        return n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2.0;
    }

    public static DateOnly AddWorkingDays(DateOnly from, int days)
    {
        var d = from;
        var left = days;
        while (left > 0)
        {
            d = d.AddDays(1);
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) left--;
        }
        return d;
    }

    public static Result Build(IReadOnlyList<string> openTypes, IReadOnlyList<Sample> history, int team, DateOnly today, DateOnly? deadline)
    {
        var typical = history.GroupBy(h => h.Type)
            .ToDictionary(g => g.Key, g => (Days: Median(g.Select(x => x.Days).ToList()), Count: g.Count()));

        var rows = BuildTypes.Select(t =>
        {
            var open = openTypes.Count(o => o == t);
            var basis = typical.GetValueOrDefault(t);
            var days = basis.Count > 0 ? basis.Days : DefaultDays;
            return new TypeRow(t, open, days, basis.Count);
        }).Where(r => r.Open > 0).ToList();

        var remaining = rows.Sum(r => r.Open * r.TypicalDays);
        var people = Math.Max(1, team);
        var needed = (int)Math.Ceiling(remaining / people);
        var finish = AddWorkingDays(today, needed);

        string status;
        int slack = 0;
        if (deadline is null) status = "no-deadline";
        else
        {
            slack = deadline.Value >= finish
                ? Calc.WorkingDays(finish, deadline.Value) - 1
                : -(Calc.WorkingDays(deadline.Value, finish) - 1);
            status = finish <= deadline.Value ? "on-track" : "at-risk";
        }
        // With no open work there is nothing to forecast: no finish date is given, rather than today's date.
        if (rows.Count == 0) status = "nothing-to-forecast";

        return new Result(remaining, people, needed, finish, deadline, status, slack, rows);
    }
}
