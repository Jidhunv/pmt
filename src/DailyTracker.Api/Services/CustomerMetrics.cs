using DailyTracker.Api.Data;

namespace DailyTracker.Api.Services;

public sealed record CustomerProjectMetrics(
    Guid CustomerId,
    Guid ProjectId,
    string Responsibility,
    Guid? ContactOwnerId,
    int ContactsLast30Days,
    DateOnly? LastContact,
    int? DaysSinceContact,
    bool ContactOverdue,
    int IssuesRaised,
    int IssuesOpen,
    double? AverageHoursToFirstResponse,
    int EscalationsTotal,
    int EscalationsOpen,
    int HighestEscalationLevel,
    double? AverageHoursToResolveEscalation,
    int StagesAccepted,
    int StagesRejected);

public static class CustomerMetrics
{
    // A project customer with no contact for longer than this is flagged as overdue for follow-up.
    public const int ContactCadenceDays = 7;

    public static CustomerProjectMetrics Compute(
        ProjectCustomer link,
        IReadOnlyList<CustomerContact> contacts,
        IReadOnlyList<WorkItem> issues,
        IReadOnlyList<WorkflowEvent> staffEvents,
        IReadOnlyList<Escalation> escalations,
        IReadOnlyList<StageAnswer> acceptanceAnswers,
        DateOnly today)
    {
        var mine = contacts.Where(c => c.CustomerId == link.UserId && c.ProjectId == link.ProjectId).ToList();
        var lastContact = mine.Count == 0 ? (DateOnly?)null : DateOnly.FromDateTime(mine.Max(c => c.At).UtcDateTime);
        var days = lastContact is { } lc ? today.DayNumber - lc.DayNumber : (int?)null;

        var myIssues = issues.Where(i => i.ReportedBy == link.UserId && i.ProjectId == link.ProjectId).ToList();

        // Response time: from the customer raising an issue to the first team step on it.
        var responses = myIssues
            .Select(i => (i.CreatedAt, First: staffEvents.Where(e => e.ItemId == i.Id && e.ActorId != link.UserId)
                .OrderBy(e => e.At).FirstOrDefault()?.At))
            .Where(r => r.First is not null)
            .Select(r => (r.First!.Value - r.CreatedAt).TotalHours)
            .Where(h => h >= 0)
            .ToList();

        var myEscalations = escalations.Where(e => e.CustomerId == link.UserId && e.ProjectId == link.ProjectId).ToList();
        var resolved = myEscalations.Where(e => e.ResolvedAt is not null).ToList();

        var acceptance = acceptanceAnswers.Where(a => a.AnsweredBy == link.UserId).Select(a => a.Value).ToList();

        return new CustomerProjectMetrics(
            link.UserId,
            link.ProjectId,
            link.Responsibility,
            link.ContactOwnerId,
            mine.Count(c => c.At >= DateTimeOffset.UtcNow.AddDays(-30)),
            lastContact,
            days,
            days is null || days > ContactCadenceDays,
            myIssues.Count,
            myIssues.Count(i => !ItemStatus.IsResolved(i.Status)),
            responses.Count == 0 ? null : Math.Round(responses.Average(), 1),
            myEscalations.Count,
            myEscalations.Count(e => e.ResolvedAt is null),
            myEscalations.Count == 0 ? 0 : myEscalations.Max(e => e.Level),
            resolved.Count == 0 ? null : Math.Round(resolved.Average(e => (e.ResolvedAt!.Value - e.RaisedAt).TotalHours), 1),
            acceptance.Count(v => v == "accepted"),
            acceptance.Count(v => v == "rejected"));
    }
}
