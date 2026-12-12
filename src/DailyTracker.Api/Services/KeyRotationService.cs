using System.Reflection;
using DailyTracker.Api.Data;
using DailyTracker.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Services;

// Data key rotation. The operator sets a new DT_DATA_KEY and moves the old key to DT_DATA_KEY_PREVIOUS, then an admin runs
// the re-encrypt, which rewrites every encrypted column under the current key in one transaction and records it.
// The app alerts admins when the last re-encrypt is 30 days old, or when the key has changed since then.
public static class KeyRotationService
{
    public static readonly TimeSpan Every = TimeSpan.FromDays(30);

    // Reason is "never" (no re-encrypt recorded), "key-changed" (the key changed since the last one) or "overdue" (30 days passed).
    public sealed record Status(string CurrentKeyId, DateTimeOffset? LastAt, string? LastKeyId, bool Due, string Reason);

    public static async Task<Status> CheckAsync(AppDbContext db, FieldCipher cipher, DateTimeOffset now)
    {
        var last = await db.KeyRotations.AsNoTracking().OrderByDescending(r => r.At).FirstOrDefaultAsync();
        if (last is null) return new Status(cipher.CurrentKeyId, null, null, true, "never");
        if (last.KeyId != cipher.CurrentKeyId) return new Status(cipher.CurrentKeyId, last.At, last.KeyId, true, "key-changed");
        if (now - last.At >= Every) return new Status(cipher.CurrentKeyId, last.At, last.KeyId, true, "overdue");
        return new Status(cipher.CurrentKeyId, last.At, last.KeyId, false, "ok");
    }

    // Rewrites every encrypted column under the current key and records the run. Returns the number of rows rewritten.
    public static async Task<int> ReEncryptAsync(AppDbContext db, FieldCipher cipher, Guid? actorId, DateTimeOffset now, CancellationToken ct)
    {
        var rows = 0;
        foreach (var entity in db.Model.GetEntityTypes())
        {
            var names = entity.GetProperties()
                .Where(p => p.GetValueConverter() is not null && (p.ClrType == typeof(string) || p.ClrType == typeof(byte[])))
                .Select(p => p.Name).ToArray();
            if (names.Length == 0) continue;
            var method = typeof(KeyRotationService).GetMethod(nameof(MarkForRewrite), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(entity.ClrType);
            rows += await (Task<int>)method.Invoke(null, [db, names, ct])!;
        }

        // Marking the columns modified makes EF write each one through the converter, so it is encrypted under the current key.
        // One SaveChanges is one transaction: either every row and the record are written, or none are.
        db.KeyRotations.Add(new KeyRotation { Id = Guid.NewGuid(), At = now, KeyId = cipher.CurrentKeyId, Rows = rows, ActorId = actorId });
        await db.SaveChangesAsync(ct);
        return rows;
    }

    private static async Task<int> MarkForRewrite<T>(AppDbContext db, string[] names, CancellationToken ct) where T : class
    {
        var list = await db.Set<T>().ToListAsync(ct);
        foreach (var row in list)
            foreach (var name in names)
                db.Entry(row).Property(name).IsModified = true;
        return list.Count;
    }
}
