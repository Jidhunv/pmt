using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Data;

// A document store inside the existing PostgreSQL database. Each row holds one JSON document (jsonb) under a
// collection name and a key, so new kinds of record can be added without a schema change. Used for the checklist
// master and the checklist answers, which change often and differ from one area to another.
public class DocumentRecord
{
    public Guid Id { get; set; }
    public string Collection { get; set; } = "";
    public string Key { get; set; } = "";
    public string Body { get; set; } = "{}";        // JSON document, stored as jsonb
    public int Version { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

public static class DocumentStore
{
    public const string ChecklistQuestions = "checklist-questions";
    public const string ChecklistAnswers = "checklist-answers";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static async Task<List<(DocumentRecord Row, T Body)>> ListAsync<T>(AppDbContext db, string collection, string? keyPrefix = null)
    {
        var query = db.Documents.Where(d => d.Collection == collection);
        if (keyPrefix is not null) query = query.Where(d => d.Key.StartsWith(keyPrefix));
        var rows = await query.OrderBy(d => d.Key).ToListAsync();
        return rows.Select(r => (r, JsonSerializer.Deserialize<T>(r.Body, Options)!)).ToList();
    }

    public static async Task<(DocumentRecord? Row, T? Body)> GetAsync<T>(AppDbContext db, string collection, string key)
    {
        var row = await db.Documents.FirstOrDefaultAsync(d => d.Collection == collection && d.Key == key);
        return row is null ? (null, default) : (row, JsonSerializer.Deserialize<T>(row.Body, Options));
    }

    // Creates the document, or replaces its body and bumps its version.
    public static void Put<T>(AppDbContext db, string collection, string key, T body, Guid? by)
    {
        var row = db.Documents.Local.FirstOrDefault(d => d.Collection == collection && d.Key == key);
        row ??= db.Documents.FirstOrDefault(d => d.Collection == collection && d.Key == key);
        if (row is null)
        {
            row = new DocumentRecord { Id = Guid.NewGuid(), Collection = collection, Key = key };
            db.Documents.Add(row);
        }
        row.Body = JsonSerializer.Serialize(body, Options);
        row.Version++;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        row.UpdatedBy = by;
    }
}
