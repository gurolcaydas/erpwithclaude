using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

/// <param name="Lines">Production line chosen for a work centre. The plan chooses where none is given.</param>
public record NewJob(int ItemId, decimal Quantity, DateOnly Start, string MadeFor, Dictionary<int, int>? Lines = null);
public record JobChange(decimal Quantity, DateOnly Start, string MadeFor, Dictionary<int, int>? Lines);
public record NewTime(int EmployeeId, int WorkCenterId, DateOnly Date, decimal Hours, bool Overtime, int? ShiftId = null);
/// <param name="Lots">Batches or serial numbers scanned for the parts. The oldest are used where nothing was scanned.</param>
public record JobCompletion(decimal Quantity, List<int>? Lots = null);

public static class JobEndpoints
{
    public static void MapJobs(this IEndpointRouteBuilder app)
    {
        app.MapGet("/jobs", async (ErpDb db) => await db.Jobs.OrderByDescending(j => j.Id).Select(j => new
        {
            j.Id, j.Number, j.ItemId, j.Item!.DepartmentId, j.Quantity, j.PlannedStart, j.PlannedFinish, j.MadeFor, j.Status, j.CompletedQuantity, j.CompletedOn, j.CreatedBy, j.PartsTaken,
            Hours = j.Times.Sum(t => t.Hours),
            Steps = j.Steps.OrderBy(s => s.Sequence).Select(s => new { s.Id, s.Sequence, s.Name, s.NameEn, s.WorkCenterId, s.LineId, s.GoodQuantity, s.DoneOn, s.DoneBy }),
        }).AsSplitQuery().ToListAsync());

        app.MapPost("/jobs", async (NewJob r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            var data = await planning.Load();
            var number = $"WO-{await db.NextNumber("job_no")}";
            var job = new Job { Number = number, ItemId = r.ItemId, CreatedBy = user.DisplayName() };
            foreach (var s in await db.RoutingSteps.Where(s => s.ItemId == r.ItemId).ToListAsync())
                job.Steps.Add(new JobStep
                {
                    Sequence = s.Sequence, Name = s.Name, NameEn = s.NameEn, WorkCenterId = s.WorkCenterId, SetupHours = s.SetupHours, RunHoursPerUnit = s.RunHoursPerUnit,
                    SubcontractPriceTry = s.SubcontractPriceTry, SubcontractDays = s.SubcontractDays,
                });
            Schedule(job, data, planning.Today, r.Quantity, r.Start, r.MadeFor, r.Lines);
            db.Add(job);
            await db.SaveChangesAsync();
            return new { job.Id, job.Number };
        }).Requires(Permission.CreateJobs);

        app.MapPut("/jobs/{id:int}", async (int id, JobChange r, ErpDb db, PlanningService planning) =>
        {
            var job = await db.Jobs.Include(j => j.Steps).SingleOrDefaultAsync(j => j.Id == id) ?? throw new NotFoundException();
            if (job.Status != JobStatus.Released) throw new RuleException("job_completed");
            if (job.PartsTaken) throw new RuleException("job_started");
            var data = await planning.Load();
            Schedule(job, data with { Jobs = data.Jobs.Where(j => j.Id != id).ToList() }, planning.Today, r.Quantity, r.Start, r.MadeFor, r.Lines);
            await db.SaveChangesAsync();
        }).Requires(Permission.CreateJobs);

        app.MapPost("/jobs/{id:int}/cancel", async (int id, ErpDb db) =>
        {
            var job = await db.Jobs.SingleOrDefaultAsync(j => j.Id == id) ?? throw new NotFoundException();
            if (job.Status != JobStatus.Released) throw new RuleException("job_completed");
            if (job.PartsTaken) throw new RuleException("job_started");
            job.Status = JobStatus.Cancelled;
            await db.SaveChangesAsync();
        }).Requires(Permission.CreateJobs);

        // A negative entry corrects an earlier one, because time entries are never changed.
        app.MapPost("/jobs/{id:int}/times", async (int id, NewTime r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            if (r.Hours is 0 or > 24 or < -24 || r.Date > planning.Today) throw new RuleException("time_invalid");
            if (!await db.Jobs.AnyAsync(j => j.Id == id)) throw new NotFoundException();
            if (!await db.Employees.AnyAsync(e => e.Id == r.EmployeeId) || !await db.WorkCenters.AnyAsync(w => w.Id == r.WorkCenterId)) throw new RuleException("time_invalid");
            if (r.ShiftId is { } shift && !await db.Shifts.AnyAsync(s => s.Id == shift)) throw new RuleException("time_invalid");
            if (r.Hours < 0)
            {
                var entered = await db.TimeEntries.Where(t => t.JobId == id && t.EmployeeId == r.EmployeeId && t.WorkCenterId == r.WorkCenterId && t.Date == r.Date && t.Overtime == r.Overtime && t.ShiftId == r.ShiftId)
                    .SumAsync(t => t.Hours);
                if (entered + r.Hours < 0) throw new RuleException("time_correction");
            }
            db.Add(new TimeEntry { JobId = id, EmployeeId = r.EmployeeId, WorkCenterId = r.WorkCenterId, ShiftId = r.ShiftId, Date = r.Date, Hours = r.Hours, Overtime = r.Overtime, EnteredBy = user.DisplayName() });
            await db.SaveChangesAsync();
        }).Requires(Permission.ReportJobs);

        // Hands the good pieces on to the next step. After the last one they go into stock.
        app.MapPost("/jobs/{id:int}/steps/{stepId:int}/finish", (int id, int stepId, JobCompletion r, ErpDb db, PlanningService planning, StockService stock, ClaimsPrincipal user) =>
            Finish(id, stepId, r, db, planning, stock, user)).Requires(Permission.ReportJobs);

        // All remaining steps at once.
        app.MapPost("/jobs/{id:int}/complete", (int id, JobCompletion r, ErpDb db, PlanningService planning, StockService stock, ClaimsPrincipal user) =>
            Finish(id, null, r, db, planning, stock, user)).Requires(Permission.ReportJobs);

        // Estimated against actual. Names and pay per person only for those who may see pay.
        app.MapGet("/jobs/{id:int}/cost", async (int id, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            var job = await db.Jobs.AsNoTracking().Include(j => j.Times).Include(j => j.Steps).AsSplitQuery().SingleOrDefaultAsync(j => j.Id == id) ?? throw new NotFoundException();
            var data = await planning.Load();
            var settings = await db.Settings.SingleAsync();
            var shifts = await db.Shifts.ToDictionaryAsync(s => s.Id, s => s.ExtraPayPct);
            var pay = await db.EmployeePay.Select(p => new EmployeeCost(p.EmployeeId, p.MonthlyCostTry, p.WorkedHoursPerMonth, p.ValidFrom, p.ValidTo)).ToListAsync();
            decimal subcontract = 0, going = job.Quantity;
            foreach (var s in job.Steps.OrderBy(s => s.Sequence).Where(s => s.DoneOn is not null))
            {
                subcontract += s.SubcontractPriceTry * going;
                going = s.GoodQuantity!.Value;
            }
            try
            {
                var tree = new Costing(data, planning.Today).Explode(job.ItemId, job.Quantity);
                var parts = tree.Components.Sum(c => c.Cost!.Total);
                var own = tree.Cost!;
                var children = tree.Components.Aggregate(CostBreakdown.Zero, (sum, c) => sum + c.Cost!);
                var actual = JobCosting.Actual(job.Times.Select(t => new WorkedTime(t.EmployeeId, t.WorkCenterId, t.Date, t.Hours, t.Overtime, t.ShiftId is { } s ? shifts[s] : 0)), pay, data.WorkCenterRates,
                    job.MaterialCostTry, subcontract, settings.OverheadPct, settings.OvertimePct);
                var hours = job.Steps.Where(s => s.WorkCenterId != null).Sum(s => s.SetupHours + s.RunHoursPerUnit * job.Quantity);
                return Results.Ok(new
                {
                    Estimated = new ActualJobCost(parts, own.Labour - children.Labour, own.Machine - children.Machine, own.Subcontract - children.Subcontract, own.Overhead - children.Overhead, hours, []),
                    Actual = user.Can(Permission.ViewPay) ? actual : actual with { Employees = [] },
                    job.CompletedQuantity,
                });
            }
            catch (MissingCostDataException e) { throw new RuleException("price_missing", e.Message); }
        }).Requires(Permission.ViewCosts);

        app.MapGet("/jobs/{id:int}/document.{format}", async (int id, string format, string? lang, DocumentBuilder documents) => SupplyEndpoints.File(await documents.JobCard(id, lang), format));
    }

    /// <summary>The planner knows when the job can really start and end and which lines are free, so ask it with the job included.</summary>
    private static void Schedule(Job job, PlanningData data, DateOnly today, decimal quantity, DateOnly from, string madeFor, Dictionary<int, int>? lines)
    {
        var item = data.Items.SingleOrDefault(i => i.Id == job.ItemId);
        if (item?.Type != ItemType.Make || quantity <= 0 || item.WholeUnits && quantity % 1 != 0) throw new RuleException("job_invalid");
        var centerOf = data.WorkCenters.SelectMany(w => w.Lines.Select(l => (Line: l.Id, Center: w.Id))).ToDictionary(x => x.Line, x => x.Center);
        if (lines is not null && lines.Any(l => centerOf.GetValueOrDefault(l.Value) != l.Key)) throw new RuleException("line_invalid");
        var steps = job.Steps.OrderBy(s => s.Sequence).Select(s => new RoutingStep(job.ItemId, s.Sequence, s.Name, s.WorkCenterId, s.SetupHours, s.RunHoursPerUnit, s.SubcontractPriceTry, s.SubcontractDays)).ToList();
        var planned = Planner.Run(data with { Jobs = [.. data.Jobs, new OpenJob(-1, job.Number, job.ItemId, quantity, from < today ? today : from, lines, steps)] }, today).Jobs.Single(j => j.OpenJobId == -1);
        (job.Quantity, job.PlannedStart, job.PlannedFinish, job.MadeFor) = (quantity, planned.Start, planned.Finish, madeFor.Trim());
        var chosen = new Dictionary<int, int>();
        foreach (var line in planned.Stages.Select(s => s.LineId).OfType<int>()) chosen[centerOf[line]] = line;
        foreach (var s in job.Steps) s.LineId = s.WorkCenterId is { } center && chosen.TryGetValue(center, out var line) ? line : null;
    }

    private static async Task Finish(int id, int? stepId, JobCompletion r, ErpDb db, PlanningService planning, StockService stock, ClaimsPrincipal user)
    {
        var quantity = r.Quantity;
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.LockStock();
        var job = await db.Jobs.Include(j => j.Steps).SingleOrDefaultAsync(j => j.Id == id) ?? throw new NotFoundException();
        if (job.Status != JobStatus.Released) throw new RuleException("job_completed");
        var steps = job.Steps.OrderBy(s => s.Sequence).ToList();
        var left = steps.Where(s => s.DoneOn is null).ToList();
        var available = steps.LastOrDefault(s => s.DoneOn is not null)?.GoodQuantity ?? job.Quantity;
        if (stepId is not null && left.FirstOrDefault()?.Id != stepId) throw new RuleException("step_order");
        var item = (await db.Items.FindAsync(job.ItemId))!;
        if (quantity < 0 || quantity > available || item.WholeUnits && quantity % 1 != 0) throw new RuleException("job_invalid");
        if (!job.PartsTaken) await TakeParts(job, r.Lots, planning, stock, user);
        foreach (var s in stepId is null ? left : left.Take(1)) (s.GoodQuantity, s.DoneOn, s.DoneBy) = (quantity, planning.Today, user.DisplayName());
        if (left.Count <= 1 || stepId is null || quantity == 0) // nothing is left to hand on when every piece was scrapped
        {
            if (quantity > 0) await stock.Put(item, quantity, InspectionSource.Job, job.Number, user.DisplayName());
            (job.Status, job.CompletedQuantity, job.CompletedOn) = (JobStatus.Completed, quantity, planning.Today);
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    /// <summary>Parts for the whole job leave the stock with the first step, even if some of the output is scrapped later.</summary>
    private static async Task TakeParts(Job job, List<int>? lots, PlanningService planning, StockService stock, ClaimsPrincipal user)
    {
        var data = await planning.Load();
        var costing = new Costing(data, planning.Today);
        var items = data.Items.ToDictionary(i => i.Id);
        var parts = new Bom(data.BomLines, planning.Today).Components(job.ItemId).ToList();
        await stock.CheckChosen(lots, parts.Select(p => p.ComponentId));
        foreach (var line in parts)
        {
            var used = Math.Round(job.Quantity * line.Quantity * (1 + line.ScrapPct / 100), 4);
            if (items[line.ComponentId].WholeUnits) used = Math.Ceiling(used);
            if (!await stock.Take(line.ComponentId, used, "job_use", job.Number, user.DisplayName(), lots)) throw new RuleException("parts_short", items[line.ComponentId].Code);
            try { job.MaterialCostTry += costing.Cost(line.ComponentId, used).Total; }
            catch (MissingCostDataException e) { throw new RuleException("price_missing", e.Message); }
        }
        job.PartsTaken = true;
    }
}
