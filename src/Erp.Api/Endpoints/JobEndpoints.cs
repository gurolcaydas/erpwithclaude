using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

/// <param name="BomVersionId">Null takes the parts list that is valid when the job starts.</param>
/// <param name="Lines">Production line chosen for a work centre. The plan chooses where none is given.</param>
public record NewJob(int ItemId, decimal Quantity, DateOnly Start, string MadeFor, Dictionary<int, int>? Lines = null, int? BomVersionId = null);
public record JobChange(decimal Quantity, DateOnly Start, string MadeFor, Dictionary<int, int>? Lines, int? BomVersionId = null);
public record NewTime(int EmployeeId, int WorkCenterId, DateOnly Date, decimal Hours, bool Overtime, int? ShiftId = null);
/// <param name="Parts">The total each part was used for this job. Parts left out stay as they are.</param>
public record PartsUsed(List<PartUsed> Parts, string Note);
public record PartUsed(int ItemId, decimal Quantity);
/// <param name="Lots">Batches or serial numbers scanned for the parts. The oldest are used where nothing was scanned.</param>
public record JobCompletion(decimal Quantity, List<int>? Lots = null);

public static class JobEndpoints
{
    public static void MapJobs(this IEndpointRouteBuilder app)
    {
        app.MapGet("/jobs", async (ErpDb db) => await db.Jobs.OrderByDescending(j => j.Id).Select(j => new
        {
            j.Id, j.Number, j.ItemId, j.Item!.DepartmentId, j.Quantity, j.PlannedStart, j.PlannedFinish, j.MadeFor, j.Status, j.CompletedQuantity, j.CompletedOn, j.CreatedBy, j.PartsTaken, j.BomVersionId, BomVersion = db.BomVersions.Where(v => v.Id == j.BomVersionId).Select(v => (int?)v.Number).FirstOrDefault(),
            Hours = j.Times.Sum(t => t.Hours),
            Steps = j.Steps.OrderBy(s => s.Sequence).Select(s => new { s.Id, s.Sequence, s.Name, s.NameEn, s.WorkCenterId, s.LineId, s.SupplierId, s.GoodQuantity, s.DoneOn, s.DoneBy }),
        }).AsSplitQuery().ToListAsync());

        app.MapPost("/jobs", async (NewJob r, ErpDb db, PlanningService planning, BomService boms, ClaimsPrincipal user) =>
        {
            var data = await planning.Load();
            var number = $"WO-{await db.NextNumber("job_no")}";
            var job = await Draft(r.ItemId, r.BomVersionId, r.Start, number, db, boms, user);
            var version = await boms.Of(job);
            Schedule(job, data, planning.Today, r.Quantity, r.Start, r.MadeFor, r.Lines, version);
            JobCostService.SavePlan(job, version, data, planning.Today);
            db.Add(job);
            await db.SaveChangesAsync();
            return new { job.Id, job.Number };
        }).Requires(Permission.CreateJobs);

        app.MapPut("/jobs/{id:int}", async (int id, JobChange r, ErpDb db, PlanningService planning, BomService boms) =>
        {
            var job = await db.Jobs.Include(j => j.Steps).Include(j => j.Plan).AsSplitQuery().SingleOrDefaultAsync(j => j.Id == id) ?? throw new NotFoundException();
            if (job.Status != JobStatus.Released) throw new RuleException("job_completed");
            if (job.PartsTaken) throw new RuleException("job_started");
            var before = (job.Quantity, job.BomVersionId);
            var data = await planning.Load();
            job.BomVersionId = await boms.ForJob(job.ItemId, r.BomVersionId, r.Start);
            Schedule(job, data with { Jobs = data.Jobs.Where(j => j.Id != id).ToList() }, planning.Today, r.Quantity, r.Start, r.MadeFor, r.Lines, await boms.Of(job));
            // Another day or line keeps the planned cost; another quantity or parts list needs a new one.
            if (job.PlannedCostOn is null || before != (job.Quantity, job.BomVersionId)) JobCostService.SavePlan(job, await boms.Of(job), data, planning.Today);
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
        app.MapPost("/jobs/{id:int}/steps/{stepId:int}/finish", (int id, int stepId, JobCompletion r, ErpDb db, PlanningService planning, StockService stock, BomService boms, ClaimsPrincipal user) =>
            Finish(id, stepId, r, db, planning, stock, boms, user)).Requires(Permission.ReportJobs);

        // All remaining steps at once.
        app.MapPost("/jobs/{id:int}/complete", (int id, JobCompletion r, ErpDb db, PlanningService planning, StockService stock, BomService boms, ClaimsPrincipal user) =>
            Finish(id, null, r, db, planning, stock, boms, user)).Requires(Permission.ReportJobs);

        // What the parts list asked for and what was really used, for correcting it.
        app.MapGet("/jobs/{id:int}/parts", async (int id, ErpDb db, BomService boms) =>
        {
            var job = await db.Jobs.AsNoTracking().SingleOrDefaultAsync(j => j.Id == id) ?? throw new NotFoundException();
            var whole = await db.Items.Where(i => i.WholeUnits).Select(i => i.Id).ToHashSetAsync();
            var planned = ((await boms.Of(job))?.Lines ?? []).ToDictionary(l => l.ComponentId, l => JobCostService.Needed(l, job.Quantity, whole.Contains(l.ComponentId)));
            var used = await db.StockMovements.Where(m => m.Reference == job.Number && m.Reason == "job_use").GroupBy(m => m.ItemId).Select(g => new { g.Key, Quantity = -g.Sum(m => m.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Quantity);
            return planned.Keys.Union(used.Keys).Order().Select(i => new { ItemId = i, Planned = planned.GetValueOrDefault(i), Used = used.GetValueOrDefault(i) });
        }).Requires(Permission.ReportJobs);
        app.MapPut("/jobs/{id:int}/parts", async (int id, PartsUsed r, ErpDb db, PlanningService planning, StockService stock, JobCostService costs, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var job = await db.Jobs.Include(j => j.Parts).SingleOrDefaultAsync(j => j.Id == id) ?? throw new NotFoundException();
            if (job.Status == JobStatus.Cancelled || !job.PartsTaken) throw new RuleException("job_not_started");
            await costs.Correct(job, r, planning, stock, user.DisplayName());
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }).Requires(Permission.ReportJobs);

        // Planned against actual. Names and pay per person only for those who may see pay.
        app.MapGet("/jobs/{id:int}/cost", async (int id, ErpDb db, PlanningService planning, BomService boms, JobCostService costs, ClaimsPrincipal user) =>
        {
            var data = await planning.Load();
            var result = (await costs.Results(db.Jobs.Where(j => j.Id == id), data)).SingleOrDefault() ?? throw new NotFoundException();
            if (result.Cost is not { } actual) throw new RuleException("price_missing", result.Problem);
            var job = result.Job;
            // A job without a saved plan is compared with what it would cost today, which does not tell why.
            var plan = job.PlannedCostOn is null ? JobCostService.Plan(job, await boms.Of(job), data, planning.Today, out var problem) ?? throw new RuleException("price_missing", problem) : job.Plan;
            var planned = JobCostService.Side(plan);
            return new
            {
                Estimated = new ActualJobCost(planned.Parts.Sum(p => p.CostTry), planned.Work.Sum(w => w.LabourTry), planned.Machine, planned.Subcontract, planned.Overhead, planned.Work.Sum(w => w.Hours), []),
                Actual = user.Can(Permission.ViewPay) ? actual : actual with { Employees = [] },
                job.PlannedCostOn, job.Quantity, job.CompletedQuantity, result.Good, result.NoTime,
                Reasons = job.Status == JobStatus.Completed && job.PlannedCostOn is not null ? JobReasons.Explain(planned, result.Side!, job.Quantity, result.Good) : null,
            };
        }).Requires(Permission.ViewCosts);

        app.MapGet("/jobs/{id:int}/document.{format}", async (int id, string format, string? lang, DocumentBuilder documents) => SupplyEndpoints.File(await documents.JobCard(id, lang), format));
    }

    /// <summary>A job with the steps of its product, not saved yet.</summary>
    public static async Task<Job> Draft(int itemId, int? bomVersionId, DateOnly start, string number, ErpDb db, BomService boms, ClaimsPrincipal user)
    {
        var job = new Job { Number = number, ItemId = itemId, CreatedBy = user.DisplayName() };
        foreach (var s in await db.RoutingSteps.Where(s => s.ItemId == itemId).ToListAsync())
            job.Steps.Add(new JobStep
            {
                Sequence = s.Sequence, Name = s.Name, NameEn = s.NameEn, WorkCenterId = s.WorkCenterId, SetupHours = s.SetupHours, RunHoursPerUnit = s.RunHoursPerUnit,
                SubcontractPriceTry = s.SubcontractPriceTry, SubcontractDays = s.SubcontractDays, SupplierId = s.SupplierId,
            });
        job.BomVersionId = await boms.ForJob(itemId, bomVersionId, start);
        return job;
    }

    /// <summary>The planner knows when the job can really start and end and which lines are free, so ask it with the job included.</summary>
    private static void Schedule(Job job, PlanningData data, DateOnly today, decimal quantity, DateOnly from, string madeFor, Dictionary<int, int>? lines, BomVersion? version)
    {
        var item = data.Items.SingleOrDefault(i => i.Id == job.ItemId);
        if (item?.Type != ItemType.Make || quantity <= 0 || item.WholeUnits && quantity % 1 != 0) throw new RuleException("job_invalid");
        CheckLines(data, lines);
        var planned = Planner.Run(data with { Jobs = [.. data.Jobs, Open(job, -1, quantity, from < today ? today : from, madeFor, lines, version)] }, today).Jobs.Single(j => j.OpenJobId == -1);
        (job.Quantity, job.PlannedStart, job.PlannedFinish, job.MadeFor) = (quantity, planned.Start, planned.Finish, madeFor.Trim());
        PutOnLines(job, planned, data);
    }

    /// <summary>A new job as the planner sees it, before it is saved.</summary>
    public static OpenJob Open(Job job, int id, decimal quantity, DateOnly start, string madeFor, IReadOnlyDictionary<int, int>? lines, BomVersion? version) => new(id, job.Number, job.ItemId, quantity, start, lines,
        job.Steps.OrderBy(s => s.Sequence).Select(s => new RoutingStep(job.ItemId, s.Sequence, s.Name, s.WorkCenterId, s.SetupHours, s.RunHoursPerUnit, s.SubcontractPriceTry, s.SubcontractDays)).ToList(), false,
        version?.Lines.OrderBy(l => l.Id).Select(l => BomService.Line(l, job.ItemId, DateOnly.MinValue, null)).ToList(), job.Rank, PlanningService.Orders(madeFor));

    private static Dictionary<int, int> CenterOf(PlanningData data) => data.WorkCenters.SelectMany(w => w.Lines.Select(l => (Line: l.Id, Center: w.Id))).ToDictionary(x => x.Line, x => x.Center);

    public static void CheckLines(PlanningData data, IReadOnlyDictionary<int, int>? lines)
    {
        var centerOf = CenterOf(data);
        if (lines is not null && lines.Any(l => centerOf.GetValueOrDefault(l.Value) != l.Key)) throw new RuleException("line_invalid");
    }

    /// <summary>Writes the lines of the plan on the steps that are still to be done.</summary>
    public static void PutOnLines(Job job, PlannedJob planned, PlanningData data)
    {
        var centerOf = CenterOf(data);
        var chosen = new Dictionary<int, int>();
        foreach (var line in planned.Stages.Select(s => s.LineId).OfType<int>()) chosen[centerOf[line]] = line;
        foreach (var s in job.Steps.Where(s => s.DoneOn is null)) s.LineId = s.WorkCenterId is { } center && chosen.TryGetValue(center, out var line) ? line : null;
    }

    private static async Task Finish(int id, int? stepId, JobCompletion r, ErpDb db, PlanningService planning, StockService stock, BomService boms, ClaimsPrincipal user)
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
        var ending = (stepId is null ? left : left.Take(1)).ToList();
        var ids = ending.Select(s => s.Id).ToList();
        if (await db.Subcontracts.AnyAsync(s => ids.Contains(s.JobStepId) && s.ClosedOn == null && s.CancelledOn == null)) throw new RuleException("subcontract_open");
        if (!job.PartsTaken) await TakeParts(job, r.Lots, db, planning, stock, boms, user);
        await Close(job, item, ending, quantity, planning, stock, user);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    /// <summary>Ends these steps with the same number of good pieces. After the last step they go into stock.</summary>
    public static async Task Close(Job job, ItemRow item, IReadOnlyCollection<JobStep> steps, decimal quantity, PlanningService planning, StockService stock, ClaimsPrincipal user)
    {
        foreach (var s in steps) (s.GoodQuantity, s.DoneOn, s.DoneBy) = (quantity, planning.Today, user.DisplayName());
        if (job.Steps.Any(s => s.DoneOn is null) && quantity > 0) return; // nothing is left to hand on when every piece was scrapped
        if (quantity > 0) await stock.Put(item, quantity, InspectionSource.Job, job.Number, user.DisplayName());
        (job.Status, job.CompletedQuantity, job.CompletedOn) = (JobStatus.Completed, quantity, planning.Today);
    }

    /// <summary>Parts for the whole job leave the stock with the first step, even if some of the output is scrapped later.</summary>
    public static async Task TakeParts(Job job, List<int>? lots, ErpDb db, PlanningService planning, StockService stock, BomService boms, ClaimsPrincipal user)
    {
        var data = await planning.Load();
        var costing = new Costing(data, planning.Today);
        var items = data.Items.ToDictionary(i => i.Id);
        var version = await boms.Of(job);
        job.BomVersionId = version?.Id;
        var parts = version?.Lines.OrderBy(l => l.Id).ToList() ?? [];
        await stock.CheckChosen(lots, parts.Select(p => p.ComponentId));
        foreach (var line in parts)
        {
            var used = JobCostService.Needed(line, job.Quantity, items[line.ComponentId].WholeUnits);
            if (!await stock.Take(line.ComponentId, used, "job_use", job.Number, user.DisplayName(), lots)) throw new RuleException("parts_short", items[line.ComponentId].Code);
            JobCostService.Book(job, line.ComponentId, used, costing, planning.Today, "", user.DisplayName());
        }
        job.PartsTaken = true;
    }
}
