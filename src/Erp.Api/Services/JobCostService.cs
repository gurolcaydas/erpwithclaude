using Erp.Api.Data;
using Erp.Api.Endpoints;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

/// <param name="Cost">Null when a wage or rate is missing; <paramref name="Problem"/> then says which.</param>
/// <param name="Good">Finished pieces without those a quality check scrapped.</param>
/// <param name="NoTime">Hours were planned but nobody entered any, so the cost is too low.</param>
public record JobResult(Job Job, ActualJobCost? Cost, JobCostSide? Side, decimal Good, bool NoTime, string? Problem);

/// <summary>What jobs were planned to cost, the parts they used, and what they really cost.</summary>
public class JobCostService(ErpDb db)
{
    /// <summary>How much of a part a job takes from stock.</summary>
    public static decimal Needed(BomLineRow line, decimal quantity, bool whole)
    {
        var used = Math.Round(quantity * line.Quantity * (1 + line.ScrapPct / 100), 4);
        return whole ? Math.Ceiling(used) : used;
    }

    /// <summary>The planned cost at that day's prices and rates. Null when one of them is missing.</summary>
    public static List<JobPlanLine>? Plan(Job job, BomVersion? version, PlanningData data, DateOnly on, out string? problem)
    {
        var costing = new Costing(data, on);
        var whole = data.Items.Where(i => i.WholeUnits).Select(i => i.Id).ToHashSet();
        var lines = new List<JobPlanLine>();
        problem = null;
        try
        {
            foreach (var l in version?.Lines ?? [])
            {
                var used = Needed(l, job.Quantity, whole.Contains(l.ComponentId));
                lines.Add(new() { ItemId = l.ComponentId, Quantity = used, MaterialTry = Round(costing.Cost(l.ComponentId, used).Total) });
            }
        }
        catch (MissingCostDataException e) { problem = e.Message; return null; }
        foreach (var g in job.Steps.Where(s => s.WorkCenterId is not null).GroupBy(s => s.WorkCenterId!.Value))
        {
            var hours = g.Sum(s => s.SetupHours + s.RunHoursPerUnit * job.Quantity);
            if (costing.Work(g.Key, hours) is not { } work) { problem = $"No hourly rate for {data.WorkCenters.First(w => w.Id == g.Key).Code}"; return null; }
            lines.Add(new() { WorkCenterId = g.Key, Quantity = Round(hours), LabourTry = Round(work.Labour), MachineTry = Round(work.Machine), OverheadTry = Round(work.Overhead) });
        }
        if (job.Steps.Where(s => s.WorkCenterId is null).Sum(s => s.SubcontractPriceTry) * job.Quantity is not 0 and var outside) lines.Add(new() { SubcontractTry = Round(outside) });
        return lines;
    }

    /// <summary>Keeps the planned cost with the job. A missing price does not stop the job.</summary>
    public static void SavePlan(Job job, BomVersion? version, PlanningData data, DateOnly today)
    {
        job.Plan.Clear();
        var lines = Plan(job, version, data, today, out _);
        job.PlannedCostOn = lines is null ? null : today;
        job.Plan.AddRange(lines ?? []);
    }

    public static JobCostSide Side(IReadOnlyCollection<JobPlanLine> plan) => new(
        plan.Where(l => l.ItemId is not null).Select(l => new PartCost(l.ItemId!.Value, l.Quantity, l.MaterialTry)).ToList(),
        plan.Where(l => l.WorkCenterId is not null).Select(l => new WorkCost(l.WorkCenterId!.Value, l.Quantity, l.LabourTry)).ToList(),
        plan.Sum(l => l.MachineTry), plan.Sum(l => l.SubcontractTry), plan.Sum(l => l.OverheadTry));

    /// <summary>Adds parts to the cost of a job, at today's cost.</summary>
    public static void Book(Job job, int item, decimal quantity, Costing costing, DateOnly today, string note, string by)
    {
        try { Book(job, item, quantity, costing.Cost(item, quantity).Total, today, note, by); }
        catch (MissingCostDataException e) { throw new RuleException("price_missing", e.Message); }
    }

    private static void Book(Job job, int item, decimal quantity, decimal cost, DateOnly today, string note, string by)
    {
        cost = Round(cost);
        job.Parts.Add(new() { ItemId = item, Quantity = quantity, CostTry = cost, Date = today, Note = note, CreatedBy = by });
        job.MaterialCostTry += cost;
    }

    /// <summary>Sets what was really used. The difference leaves the stock, or goes back to the shelves and batches it came from.</summary>
    public async Task Correct(Job job, PartsUsed r, PlanningService planning, StockService stock, string by)
    {
        if (r.Parts.Count is 0 or > 500 || r.Parts.DistinctBy(p => p.ItemId).Count() != r.Parts.Count || string.IsNullOrWhiteSpace(r.Note)) throw new RuleException("parts_used_invalid");
        var data = await planning.Load();
        var items = data.Items.ToDictionary(i => i.Id);
        var costing = new Costing(data, planning.Today);
        var taken = (await db.StockMovements.Where(m => m.Reference == job.Number && m.Reason == "job_use").GroupBy(m => new { m.ItemId, m.LotId, m.PlaceId }).Select(g => new { g.Key, Quantity = -g.Sum(m => m.Quantity) }).ToListAsync()).ToLookup(m => m.Key.ItemId);
        if (job.Parts.Count == 0) Divide();
        foreach (var p in r.Parts)
        {
            if (!items.TryGetValue(p.ItemId, out var item) || p.ItemId == job.ItemId || p.Quantity < 0 || item.WholeUnits && p.Quantity % 1 != 0 || decimal.Round(p.Quantity, 4) != p.Quantity) throw new RuleException("parts_used_invalid", item?.Code);
            var before = taken[p.ItemId].Sum(m => m.Quantity);
            var more = p.Quantity - before;
            if (more > 0)
            {
                if (!await stock.Take(p.ItemId, more, "job_use", job.Number, by)) throw new RuleException("parts_short", item.Code);
                Book(job, p.ItemId, more, costing, planning.Today, r.Note.Trim(), by);
            }
            else if (more < 0)
            {
                Book(job, p.ItemId, more, more * job.Parts.Where(x => x.ItemId == p.ItemId).Sum(x => x.CostTry) / before, planning.Today, r.Note.Trim(), by);
                foreach (var m in taken[p.ItemId].Where(m => m.Quantity > 0).OrderByDescending(m => m.Key.LotId ?? 0))
                {
                    var back = Math.Min(-more, m.Quantity);
                    if (back <= 0) break;
                    stock.Move(p.ItemId, back, m.Key.LotId, m.Key.PlaceId, "job_use", job.Number, by);
                    more += back;
                }
            }
        }

        // Older jobs only know the cost of all parts together. It is divided by what the parts cost today.
        void Divide()
        {
            var used = taken.Select(g => (Item: g.Key, Quantity: g.Sum(m => m.Quantity))).Where(x => x.Quantity > 0).ToList();
            if (used.Count == 0) return;
            List<decimal> worth;
            try { worth = used.Select(x => costing.Cost(x.Item, x.Quantity).Total).ToList(); }
            catch (MissingCostDataException e) { throw new RuleException("price_missing", e.Message); }
            var parts = worth.Sum() > 0 ? Overheads.Split(job.MaterialCostTry, worth) : worth;
            foreach (var (x, cost) in used.Zip(parts)) job.Parts.Add(new() { ItemId = x.Item, Quantity = x.Quantity, CostTry = cost, Date = job.PlannedStart, CreatedBy = job.CreatedBy });
        }
    }

    /// <summary>What these jobs cost so far. Nothing is changed.</summary>
    public async Task<List<JobResult>> Results(IQueryable<Job> which, PlanningData data)
    {
        var jobs = await which.AsNoTracking().Include(j => j.Times).Include(j => j.Steps).Include(j => j.Parts).Include(j => j.Plan).AsSplitQuery().ToListAsync();
        var overtime = await db.Settings.Select(s => s.OvertimePct).SingleAsync();
        var shifts = await db.Shifts.ToDictionaryAsync(s => s.Id, s => s.ExtraPayPct);
        var pay = await Pay();
        var ids = jobs.Select(j => j.Id).ToList();
        var numbers = jobs.Select(j => j.Number).ToList();
        var sent = (await db.Subcontracts.AsNoTracking().Where(s => ids.Contains(s.JobStep!.JobId) && s.CancelledOn == null).ToListAsync()).ToLookup(s => s.JobStepId);
        var scrapped = (await db.Inspections.Where(i => i.Source == InspectionSource.Job && i.Action == RejectAction.Scrap && numbers.Contains(i.Reference)).Select(i => new { i.Reference, i.Rejected }).ToListAsync()).ToLookup(i => i.Reference, i => i.Rejected);
        return jobs.Select(job =>
        {
            decimal subcontract = 0, going = job.Quantity;
            foreach (var s in job.Steps.OrderBy(s => s.Sequence))
            {
                // What the subcontractor really charges. The price on the stock card stands in for pieces nobody recorded.
                subcontract += sent[s.Id].Sum(x => (x.GoodQuantity + x.ScrapQuantity) * x.UnitPrice * x.RateToTry);
                if (s.DoneOn is null) break;
                subcontract += s.SubcontractPriceTry * Math.Max(0, going - sent[s.Id].Sum(x => x.GoodQuantity + x.ScrapQuantity));
                going = s.GoodQuantity!.Value;
            }
            var good = job.CompletedQuantity - scrapped[job.Number].Sum();
            var noTime = job.Status == JobStatus.Completed && job.Times.Sum(t => t.Hours) == 0 && job.Steps.Any(s => s.WorkCenterId is not null && s.SetupHours + s.RunHoursPerUnit > 0);
            try
            {
                ActualJobCost Cost(IEnumerable<TimeEntry> times, decimal material, decimal outside) => JobCosting.Actual(times.Select(t => Worked(t, shifts)), pay, data.WorkCenterRates, material, outside, data.OverheadPct, overtime, data.OverheadRates);
                var cost = Cost(job.Times, job.MaterialCostTry, subcontract);
                return new JobResult(job, cost, new(
                    job.Parts.GroupBy(p => p.ItemId).Select(g => new PartCost(g.Key, g.Sum(p => p.Quantity), g.Sum(p => p.CostTry))).ToList(),
                    job.Times.GroupBy(t => t.WorkCenterId).Select(g => Cost(g, 0, 0) is var c ? new WorkCost(g.Key, c.Hours, c.Labour) : null!).ToList(),
                    cost.Machine, cost.Subcontract, cost.Overhead), good, noTime, null);
            }
            catch (MissingCostDataException e) { return new JobResult(job, null, null, good, noTime, e.Message); }
        }).ToList();
    }

    public Task<List<EmployeeCost>> Pay() => db.EmployeePay.Select(p => new EmployeeCost(p.EmployeeId, p.MonthlyCostTry, p.WorkedHoursPerMonth, p.ValidFrom, p.ValidTo)).ToListAsync();

    public static WorkedTime Worked(TimeEntry t, IReadOnlyDictionary<int, decimal> shifts) => new(t.EmployeeId, t.WorkCenterId, t.Date, t.Hours, t.Overtime, t.ShiftId is { } s ? shifts[s] : 0);

    private static decimal Round(decimal n) => Math.Round(n, 4);
}
