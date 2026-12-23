using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

/// <summary>Maintenance that will stop a line: work already dated, or work a plan will ask for.</summary>
/// <param name="JobId">Null while it is only expected from the plan.</param>
public record ExpectedWork(int MachineId, int LineId, int? JobId, int? PlanId, string Name, string NameEn, DateOnly Date, decimal Hours)
{
    public Downtime Downtime => new(LineId, Date, Hours);
}

public static class MaintenanceWork
{
    /// <summary>How far ahead repeating maintenance takes time out of the production plan.</summary>
    private const int HorizonDays = 180;

    /// <summary>Work that should have been done already still has to be done, so it counts from today.</summary>
    public static async Task<List<ExpectedWork>> Load(ErpDb db, DateOnly today)
    {
        var jobs = await db.MaintenanceJobs.AsNoTracking().Include(j => j.Machine).Where(j => j.Status == MaintenanceStatus.Open).OrderBy(j => j.Id).ToListAsync();
        var plans = await db.MaintenancePlans.AsNoTracking().Include(p => p.Machine).Where(p => p.Active && p.Machine!.Active).OrderBy(p => p.Id).ToListAsync();
        var run = await RunHours(db, plans);
        DateOnly Late(DateOnly d) => d < today ? today : d;
        var work = jobs.Select(j => new ExpectedWork(j.MachineId, j.Machine!.LineId, j.Id, j.PlanId, j.Description, j.Description, Late(j.Date), j.Hours)).ToList();
        foreach (var p in plans)
        {
            var open = jobs.FirstOrDefault(j => j.PlanId == p.Id);
            var next = open is not null ? p.EveryDays > 0 ? Late(open.Date).AddDays(p.EveryDays) : (DateOnly?)null : NextDue(p, run[p.Id], today);
            for (; next is { } due && due <= today.AddDays(HorizonDays); next = p.EveryDays > 0 ? Late(due).AddDays(p.EveryDays) : null)
                work.Add(new(p.MachineId, p.Machine!.LineId, null, p.Id, p.Name, p.NameEn, Late(due), p.Hours));
        }
        return work;
    }

    /// <summary>By date, or today once the machine has run long enough, whichever comes first. Null when only running hours count and they are not reached.</summary>
    public static DateOnly? NextDue(MaintenancePlan p, decimal runHours, DateOnly today)
    {
        DateOnly? byDate = p.EveryDays > 0 ? p.LastDone?.AddDays(p.EveryDays) ?? p.FirstDue : null;
        return p.EveryHours > 0 && runHours >= p.EveryHours && !(byDate < today) ? today : byDate;
    }

    /// <summary>Planned hours of the sub-jobs finished on the machine's line since the last maintenance.</summary>
    public static async Task<Dictionary<int, decimal>> RunHours(ErpDb db, IReadOnlyCollection<MaintenancePlan> plans)
    {
        var lines = plans.Select(p => p.Machine!.LineId).Distinct().ToList();
        var steps = await db.JobSteps.Where(s => s.DoneOn != null && s.LineId != null && lines.Contains(s.LineId.Value))
            .Select(s => new { s.LineId, s.DoneOn, Hours = s.SetupHours + s.RunHoursPerUnit * s.Job!.Quantity }).ToListAsync();
        return plans.ToDictionary(p => p.Id, p => steps.Where(s => s.LineId == p.Machine!.LineId && (p.LastDone is null || s.DoneOn > p.LastDone)).Sum(s => s.Hours));
    }
}
