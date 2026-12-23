using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record MachineInput(string Code, string Name, string NameEn, int LineId, string Maker, string SerialNumber, bool Active);
public record MaintenancePlanInput(string Name, string NameEn, int EveryDays, decimal EveryHours, decimal Hours, DateOnly FirstDue, bool Active);
/// <param name="Hours">How long the line stands still.</param>
public record MaintenanceInput(int MachineId, int? PlanId, bool Breakdown, string Description, DateOnly Date, decimal Hours);
public record MaintenancePreview(int MachineId, int? JobId, int? PlanId, DateOnly Date, decimal Hours);
public record MaintenancePartInput(int ItemId, decimal Quantity);
public record MaintenanceResult(decimal Hours, string Note, decimal ServiceCostTry, List<MaintenancePartInput> Parts);

/// <summary>Machines, what they need regularly, and repairs. The hours they take are missing from the production plan.</summary>
public static class MaintenanceEndpoints
{
    private const int LookBackDays = 14;

    public static void MapMaintenance(this IEndpointRouteBuilder app)
    {
        app.MapGet("/maintenance", async (ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            var today = planning.Today;
            var costs = user.Can(Permission.ViewCosts);
            var plans = await db.MaintenancePlans.AsNoTracking().Include(p => p.Machine).OrderBy(p => p.Id).ToListAsync();
            var run = await MaintenanceWork.RunHours(db, plans);
            var jobs = await db.MaintenanceJobs.AsNoTracking().Include(j => j.Parts).OrderByDescending(j => j.Id).ToListAsync();
            var year = jobs.Where(j => j.DoneOn > today.AddYears(-1)).ToList();
            return new
            {
                Machines = await db.Machines.OrderBy(m => m.Code).ToListAsync(),
                Plans = plans.Select(p => new { p.Id, p.MachineId, p.Name, p.NameEn, p.EveryDays, p.EveryHours, p.Hours, p.FirstDue, p.LastDone, p.Active, RunHours = run[p.Id], NextDue = p.Active ? MaintenanceWork.NextDue(p, run[p.Id], today) : null }),
                Jobs = jobs.Select(j => new
                {
                    j.Id, j.Number, j.MachineId, j.PlanId, j.Breakdown, j.Description, j.Date, j.Hours, j.Status, j.DoneOn, j.DoneBy, j.ActualHours, j.Note, j.CreatedBy, CostTry = costs ? j.ServiceCostTry + j.PartsCostTry : (decimal?)null,
                    Parts = j.Parts.Select(p => new { p.ItemId, p.Quantity }),
                }),
                Work = (await MaintenanceWork.Load(db, today)).OrderBy(w => w.Date),
                Year = new { Breakdowns = year.Count(j => j.Breakdown), BreakdownHours = year.Where(j => j.Breakdown).Sum(j => j.ActualHours), PlannedHours = year.Where(j => !j.Breakdown).Sum(j => j.ActualHours), CostTry = costs ? year.Sum(j => j.ServiceCostTry + j.PartsCostTry) : (decimal?)null },
            };
        });

        var g = app.MapGroup("/maintenance").Requires(Permission.ManageMaintenance);

        g.MapPost("/machines", async (MachineInput r, ErpDb db) => await Save(new Machine { Code = "", Name = "", NameEn = "" }, r, db));
        g.MapPut("/machines/{id:int}", async (int id, MachineInput r, ErpDb db) => await Save(await db.Machines.FindAsync(id) ?? throw new NotFoundException(), r, db));
        g.MapPost("/machines/{id:int}/plans", async (int id, MaintenancePlanInput r, ErpDb db) =>
        {
            if (!await db.Machines.AnyAsync(m => m.Id == id)) throw new NotFoundException();
            var plan = new MaintenancePlan { MachineId = id, Name = "", NameEn = "" };
            Fill(plan, r);
            db.Add(plan);
            await db.SaveChangesAsync();
        });
        g.MapPut("/plans/{id:int}", async (int id, MaintenancePlanInput r, ErpDb db) =>
        {
            Fill(await db.MaintenancePlans.FindAsync(id) ?? throw new NotFoundException(), r);
            await db.SaveChangesAsync();
        });

        // The day in the two weeks before the due date on which the line has the most free time. The latest one wins a tie.
        g.MapGet("/plans/{id:int}/best-day", async (int id, ErpDb db, PlanningService planning) =>
        {
            var plan = await db.MaintenancePlans.AsNoTracking().Include(p => p.Machine).SingleOrDefaultAsync(p => p.Id == id) ?? throw new NotFoundException();
            var today = planning.Today;
            var due = MaintenanceWork.NextDue(plan, (await MaintenanceWork.RunHours(db, [plan]))[id], today) ?? today.AddDays(LookBackDays);
            var (from, to) = due.AddDays(-LookBackDays) > today ? (due.AddDays(-LookBackDays), due) : (today, due > today ? due : today.AddDays(LookBackDays));
            var work = Without(await MaintenanceWork.Load(db, today), null, id);
            var load = Planner.Run(await planning.Load(work), today).Capacity.SingleOrDefault(c => c.LineId == plan.Machine!.LineId);
            // Beyond the last planned job every day is free.
            var days = load?.Days.Where(d => d.Date >= from && d.Date <= to && d.AvailableHours > 0).Select(d => (d.Date, Free: Math.Min(plan.Hours, d.AvailableHours - d.PlannedHours))).ToList() ?? [];
            if (load is not null && load.Days.Count > 0 && load.Days[^1].Date < to) return new { Date = Working(await planning.Load(), to) };
            return new { Date = days.Count == 0 ? Working(await planning.Load(), from) : days.OrderByDescending(d => d.Free).ThenByDescending(d => d.Date).First().Date };
        });

        // What standing still on that day would do to the customer orders. Nothing is saved.
        g.MapPost("/preview", async (MaintenancePreview r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            var machine = await db.Machines.FindAsync(r.MachineId) ?? throw new NotFoundException();
            CheckTime(r.Hours);
            var work = await MaintenanceWork.Load(db, planning.Today);
            var changed = Without(work, r.JobId, r.PlanId).Append(new(machine.Id, machine.LineId, r.JobId, r.PlanId, "", "", r.Date < planning.Today ? planning.Today : r.Date, r.Hours)).ToList();
            return PlanEndpoints.Impact(PlanEndpoints.Visible(Planner.Run(await planning.Load(work), planning.Today), user), PlanEndpoints.Visible(Planner.Run(await planning.Load(changed), planning.Today), user));
        });

        g.MapPost("/jobs", async (MaintenanceInput r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            if (!await db.Machines.AnyAsync(m => m.Id == r.MachineId) || r.PlanId is not null && !await db.MaintenancePlans.AnyAsync(p => p.Id == r.PlanId && p.MachineId == r.MachineId)) throw new RuleException("maintenance_invalid");
            if (r.PlanId is not null && await db.MaintenanceJobs.AnyAsync(j => j.PlanId == r.PlanId && j.Status == MaintenanceStatus.Open)) throw new RuleException("maintenance_open");
            var job = new MaintenanceJob { Number = $"MW-{await db.NextNumber("maintenance_no")}", MachineId = r.MachineId, PlanId = r.PlanId, Breakdown = r.Breakdown && r.PlanId is null, Description = "", CreatedBy = user.DisplayName() };
            Fill(job, r, planning.Today);
            db.Add(job);
            await db.SaveChangesAsync();
            return new { job.Id, job.Number };
        });
        g.MapPut("/jobs/{id:int}", async (int id, MaintenanceInput r, ErpDb db, PlanningService planning) =>
        {
            Fill(await Open(id, db), r, planning.Today);
            await db.SaveChangesAsync();
        });
        g.MapPost("/jobs/{id:int}/cancel", async (int id, ErpDb db) =>
        {
            (await Open(id, db)).Status = MaintenanceStatus.Cancelled;
            await db.SaveChangesAsync();
        });
        g.MapPost("/jobs/{id:int}/finish", async (int id, MaintenanceResult r, ErpDb db, PlanningService planning, StockService stock, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var job = await Open(id, db);
            if (r.Hours is < 0 or > 10000 || r.ServiceCostTry < 0 || r.Parts.Any(p => p.Quantity <= 0) || r.Parts.DistinctBy(p => p.ItemId).Count() != r.Parts.Count) throw new RuleException("maintenance_invalid");
            var data = await planning.Load();
            var costing = new Costing(data, planning.Today);
            foreach (var p in r.Parts)
            {
                var item = data.Items.SingleOrDefault(i => i.Id == p.ItemId) ?? throw new RuleException("maintenance_invalid");
                if (item.WholeUnits && p.Quantity % 1 != 0) throw new RuleException("maintenance_invalid");
                if (!await stock.Take(p.ItemId, p.Quantity, "maintenance", job.Number, user.DisplayName())) throw new RuleException("parts_short", item.Code);
                try { job.PartsCostTry += Math.Round(costing.Cost(p.ItemId, p.Quantity).Total, 2); }
                catch (MissingCostDataException e) { throw new RuleException("price_missing", e.Message); }
                job.Parts.Add(new MaintenancePart { ItemId = p.ItemId, Quantity = p.Quantity });
            }
            (job.Status, job.DoneOn, job.DoneBy, job.ActualHours, job.Note, job.ServiceCostTry) = (MaintenanceStatus.Done, planning.Today, user.DisplayName(), r.Hours, r.Note.Trim(), r.ServiceCostTry);
            if (job.PlanId is not null) (await db.MaintenancePlans.FindAsync(job.PlanId))!.LastDone = planning.Today;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        });
    }

    /// <summary>Leaves out one job, or the first time a plan comes up, because the same work gets another date.</summary>
    private static List<ExpectedWork> Without(List<ExpectedWork> work, int? jobId, int? planId)
    {
        var gone = work.FirstOrDefault(w => jobId is not null ? w.JobId == jobId : planId is not null && w.PlanId == planId);
        return work.Where(w => w != gone).ToList();
    }

    private static DateOnly Working(PlanningData data, DateOnly day) => new WorkCalendar(data.Holidays, data.WorkingSaturdays).PreviousWorkingDay(day);

    private static async Task<MaintenanceJob> Open(int id, ErpDb db)
    {
        var job = await db.MaintenanceJobs.Include(j => j.Parts).SingleOrDefaultAsync(j => j.Id == id) ?? throw new NotFoundException();
        return job.Status == MaintenanceStatus.Open ? job : throw new RuleException("maintenance_closed");
    }

    private static void CheckTime(decimal hours) { if (hours is < 0 or > 2000) throw new RuleException("maintenance_invalid"); }

    private static void Fill(MaintenanceJob j, MaintenanceInput r, DateOnly today)
    {
        CheckTime(r.Hours);
        if (string.IsNullOrWhiteSpace(r.Description) || !j.Breakdown && r.Date < today && r.Date != j.Date || j.Breakdown && r.Date > today) throw new RuleException("maintenance_invalid");
        (j.Description, j.Date, j.Hours) = (r.Description.Trim(), r.Date, r.Hours);
    }

    private static void Fill(MaintenancePlan p, MaintenancePlanInput r)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.EveryDays is < 0 or > 3650 || r.EveryHours < 0 || r.EveryDays == 0 && r.EveryHours == 0 || r.Hours <= 0) throw new RuleException("maintenance_plan_invalid");
        CheckTime(r.Hours);
        (p.Name, p.NameEn, p.EveryDays, p.EveryHours, p.Hours, p.FirstDue, p.Active) = (r.Name.Trim(), r.NameEn.Trim() is "" ? r.Name.Trim() : r.NameEn.Trim(), r.EveryDays, r.EveryHours, r.Hours, r.FirstDue, r.Active);
    }

    private static async Task Save(Machine m, MachineInput r, ErpDb db)
    {
        var code = r.Code.Trim().ToUpperInvariant();
        if (code == "" || string.IsNullOrWhiteSpace(r.Name) || !await db.Lines.AnyAsync(l => l.Id == r.LineId)) throw new RuleException("record_invalid");
        if (await db.Machines.AnyAsync(x => x.Id != m.Id && x.Code == code)) throw new RuleException("code_taken");
        (m.Code, m.Name, m.NameEn, m.LineId, m.Maker, m.SerialNumber, m.Active) = (code, r.Name.Trim(), r.NameEn.Trim() is "" ? r.Name.Trim() : r.NameEn.Trim(), r.LineId, r.Maker.Trim(), r.SerialNumber.Trim(), r.Active);
        if (m.Id == 0) db.Add(m);
        await db.SaveChangesAsync();
    }
}
