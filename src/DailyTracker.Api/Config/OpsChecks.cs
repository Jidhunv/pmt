using DailyTracker.Api.Data;

namespace DailyTracker.Api.Config;

// The daily operations and security checks answered by the product and delivery head, and the standing controls.
// Attention is the answer that needs follow-up: "yes" for a problem question, "no" for a question about something that should be in place.
public static class OpsChecks
{
    public sealed record Item(string Key, string Section, string Text, string Attention);

    public const string Questions = "Operations and security, yesterday";
    public const string Controls = "Non-negotiable controls";

    public static readonly Item[] All =
    [
        new("ops-availability", Questions, "Were all critical applications available yesterday?", OpsAnswers.No),
        new("ops-downtime", Questions, "Did any server or API experience downtime?", OpsAnswers.Yes),
        new("ops-backups", Questions, "Were all scheduled backups successful?", OpsAnswers.No),
        new("ops-security-alerts", Questions, "Are there any unresolved security alerts?", OpsAnswers.Yes),
        new("ops-unusual-logins", Questions, "Are there any unusual login attempts?", OpsAnswers.Yes),
        new("ops-certificates", Questions, "Are any SSL certificates or domains nearing expiry?", OpsAnswers.Yes),
        new("ops-resources", Questions, "Is any server approaching resource limits?", OpsAnswers.Yes),
        new("ops-cloud-spend", Questions, "Are there any unusual increases in AWS or cloud expenditure?", OpsAnswers.Yes),
        new("ops-monitoring", Questions, "Are all production systems monitored?", OpsAnswers.No),
        new("ops-dr-tested", Questions, "Are backup restoration and disaster recovery procedures tested?", OpsAnswers.No),
        new("ctl-backup-verification", Controls, "Daily backup verification is done.", OpsAnswers.No),
        new("ctl-restore-testing", Controls, "Restoration testing is done regularly.", OpsAnswers.No),
        new("ctl-mfa-privileged", Controls, "MFA is on for every privileged account.", OpsAnswers.No),
        new("ctl-least-privilege", Controls, "Access follows least privilege.", OpsAnswers.No),
        new("ctl-central-logs", Controls, "Audit logs are centralised.", OpsAnswers.No),
        new("ctl-vulnerability-mgmt", Controls, "Vulnerability management is in place.", OpsAnswers.No),
        new("ctl-incident-response", Controls, "An incident response procedure is in place.", OpsAnswers.No),
        new("ctl-dr-plan", Controls, "A disaster recovery plan is documented.", OpsAnswers.No),
    ];

    public static Item? Find(string key) => All.FirstOrDefault(i => i.Key == key);
}
