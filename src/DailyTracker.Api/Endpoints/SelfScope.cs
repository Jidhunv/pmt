using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DailyTracker.Api.Endpoints;

// Self scope: when a role's area is set to Self, the person sees and changes only the records they own.
// Enforced for the work area (items) and the team area (attendance and the day view). Every other area is All only,
// so a Self setting is never saved where it is not enforced (see AccessModel.Areas).
internal static class SelfScope
{
    public const string Work = "work";
    public const string Team = "team";

    public static async Task<bool> IsSelf(AppDbContext db, AppUser me, string area)
    {
        if (me.Role == BuiltInRoles.Admin) return false; // the Administrator always keeps everything
        var role = await db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Key == me.Role);
        if (role is null) return false;
        var scope = AccessModel.ParseScopes(role.Scopes).GetValueOrDefault(area, AccessModel.All);
        return scope == AccessModel.Self && (AccessModel.Find(area)?.Scopes.Contains(AccessModel.Self) ?? false);
    }

    // Items a person owns: created or reported by them, assigned to them, logged time against, or changed.
    public static async Task<HashSet<Guid>> OwnedItems(AppDbContext db, Guid userId)
    {
        var ids = new HashSet<Guid>();
        ids.UnionWith(await db.Items.Where(i => i.CreatedBy == userId || i.ReportedBy == userId).Select(i => i.Id).ToListAsync());
        ids.UnionWith(await db.ItemAssignees.Where(a => a.UserId == userId).Select(a => a.ItemId).ToListAsync());
        ids.UnionWith(await db.Logs.Where(l => l.UserId == userId && l.ItemId != null).Select(l => l.ItemId!.Value).Distinct().ToListAsync());
        ids.UnionWith(await db.ItemChanges.Where(c => c.ActorId == userId).Select(c => c.ItemId).Distinct().ToListAsync());
        return ids;
    }

    // The items a list may show: all of them, or only the ones this person owns when the area is Self.
    public static async Task<List<WorkItem>> VisibleItems(AppDbContext db, AppUser me, List<WorkItem> items)
    {
        if (!await IsSelf(db, me, Work)) return items;
        var owned = await OwnedItems(db, me.Id);
        return items.Where(i => owned.Contains(i.Id)).ToList();
    }

    // True when this person must not see or change the item. The caller answers 404, as for a missing item.
    public static async Task<bool> HidesItem(AppDbContext db, AppUser me, Guid itemId) =>
        await IsSelf(db, me, Work) && !(await OwnedItems(db, me.Id)).Contains(itemId);
}
