using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

/// <summary>
/// Keeps the versions of each product's parts list. A version that was in use or that a job is made to never changes, so it can always be seen what a product was made of.
/// Callers hold the lock and save.
/// </summary>
public class BomService(ErpDb db, PlanningService planning)
{
    /// <summary>Two edits at once could each be fine but form a loop together.</summary>
    public Task Lock() => db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(2)");

    /// <summary>The version valid on a day. Null when the product has no parts list yet.</summary>
    public static BomVersion? On(IEnumerable<BomVersion> versions, DateOnly day) => versions.Where(v => v.ValidFrom <= day).OrderBy(v => v.ValidFrom).ThenBy(v => v.Number).LastOrDefault();

    public Task<List<BomVersion>> Versions(int itemId) => db.BomVersions.Include(v => v.Lines).Where(v => v.ItemId == itemId).OrderBy(v => v.ValidFrom).ThenBy(v => v.Number).ToListAsync();

    /// <summary>The version of a job: the one asked for, or the one valid when the job starts.</summary>
    public async Task<int?> ForJob(int itemId, int? asked, DateOnly start)
    {
        if (asked is null) return On(await Versions(itemId), start < planning.Today ? planning.Today : start)?.Id;
        return await db.BomVersions.AnyAsync(v => v.Id == asked && v.ItemId == itemId) ? asked : throw new RuleException("bom_version_invalid");
    }

    /// <summary>The parts list the job is made to. A job that was made before the product had one uses today's.</summary>
    public async Task<BomVersion?> Of(Job job)
    {
        if (job.BomVersionId is { } id) return await db.BomVersions.Include(v => v.Lines).SingleAsync(v => v.Id == id);
        var versions = await Versions(job.ItemId);
        return On(versions, planning.Today) ?? versions.FirstOrDefault();
    }

    /// <summary>Today's version, ready to be changed. When it was already in use, this is a copy that starts today.</summary>
    public async Task<BomVersion> Current(int itemId, string by) =>
        On(await Versions(itemId), planning.Today) is { } v && await CanChange(v) ? v : await Start(itemId, planning.Today, "", by);

    /// <summary>The version a line belongs to, or its copy when it was already in use.</summary>
    public async Task<BomVersion> Changeable(BomVersion v, string by)
    {
        if (await CanChange(v)) return v;
        return On(await Versions(v.ItemId), planning.Today)?.Id == v.Id ? await Start(v.ItemId, planning.Today, "", by) : throw new RuleException("bom_version_old");
    }

    public async Task<bool> CanChange(BomVersion v) => v.ValidFrom >= planning.Today && !await db.Jobs.AnyAsync(j => j.BomVersionId == v.Id);

    /// <summary>A new version with the parts of the one it follows.</summary>
    /// <param name="copy">Take the parts of this version instead.</param>
    public async Task<BomVersion> Start(int itemId, DateOnly from, string note, string by, int? copy = null)
    {
        var all = await Versions(itemId);
        var source = copy is null ? On(all, from) : all.SingleOrDefault(v => v.Id == copy) ?? throw new RuleException("bom_version_invalid");
        var version = new BomVersion
        {
            ItemId = itemId, Number = all.Select(v => v.Number).DefaultIfEmpty(0).Max() + 1, ValidFrom = from, Note = note.Trim(), CreatedBy = by, CreatedAt = planning.Now,
            Lines = source?.Lines.OrderBy(l => l.Id).Select(l => new BomLineRow { ComponentId = l.ComponentId, Quantity = l.Quantity, ScrapPct = l.ScrapPct }).ToList() ?? [],
        };
        db.Add(version);
        await db.SaveChangesAsync();
        return version;
    }

    /// <summary>Checked against every version from today on, because they will all be used together some day.</summary>
    public async Task CheckLoop(int parentId, int componentId)
    {
        var today = planning.Today;
        var lines = Lines(await db.BomVersions.AsNoTracking().Include(v => v.Lines).ToListAsync()).Where(l => l.ValidTo is null || l.ValidTo > today).Select(l => l with { ValidFrom = DateOnly.MinValue, ValidTo = null });
        if (new Bom(lines, today).WouldCreateCycle(parentId, componentId)) throw new RuleException("bom_loop");
    }

    /// <summary>For the planner a version ends where the next one starts.</summary>
    public static List<BomLine> Lines(IEnumerable<BomVersion> versions) => versions.GroupBy(v => v.ItemId).SelectMany(g =>
    {
        var order = g.OrderBy(v => v.ValidFrom).ThenBy(v => v.Number).ToList();
        return order.SelectMany((v, i) => v.Lines.Select(l => Line(l, v.ItemId, v.ValidFrom, i + 1 < order.Count ? order[i + 1].ValidFrom : null)));
    }).OrderBy(l => l.Id).ToList();

    public static BomLine Line(BomLineRow l, int parentId, DateOnly from, DateOnly? to) => new(l.Id, parentId, l.ComponentId, l.Quantity, l.ScrapPct, from, to);

    /// <summary>The same data as if this version of the product were the only one.</summary>
    public static PlanningData With(PlanningData data, BomVersion version) =>
        data with { BomLines = [.. data.BomLines.Where(l => l.ParentId != version.ItemId), .. version.Lines.Select(l => Line(l, version.ItemId, DateOnly.MinValue, null))] };
}
