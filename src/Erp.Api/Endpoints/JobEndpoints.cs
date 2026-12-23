using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record NewJob(int ItemId, decimal Quantity, DateOnly Start, string MadeFor);
public record NewTime(int EmployeeId, int WorkCenterId, DateOnly Date, decimal Hours, bool Overtime);
public record JobCompletion(decimal Quantity);

public static class JobEndpoints
{
    public static void MapJobs(this IEndpointRouteBuilder app)
    {
        app.MapGet("/jobs", async (ErpDb db) => await db.Jobs.OrderByDescending(j => j.Id).Select(j => new
        {
            j.Id, j.Number, j.ItemId, j.Item!.DepartmentId, j.Quantity, j.PlannedStart, j.PlannedFinish, j.MadeFor, j.Status, j.CompletedQuantity, j.CompletedOn, j.CreatedBy,
            Hours = j.Times.Sum(t => t.Hours),
        }).ToListAsync());

        app.MapPost("/jobs", async (NewJob r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            var data = await planning.Load();
            var item = data.Items.SingleOrDefault(i => i.Id == r.ItemId);
            if (item?.Type != ItemType.Make || r.Quantity <= 0 || item.WholeUnits && r.Quantity % 1 != 0) throw new RuleException("job_invalid");
            var number = $"WO-{await db.NextNumber("job_no")}";
            // The planner knows when the job can really start and end, so ask it with the new job included.
            var start = r.Start < planning.Today ? planning.Today : r.Start;
            var planned = Planner.Run(data with { Jobs = [.. data.Jobs, new OpenJob(-1, number, r.ItemId, r.Quantity, start)] }, planning.Today).Jobs.Single(j => j.OpenJobId == -1);
            var job = new Job { Number = number, ItemId = r.ItemId, Quantity = r.Quantity, PlannedStart = planned.Start, PlannedFinish = planned.Finish, MadeFor = r.MadeFor, CreatedBy = user.DisplayName() };
            db.Add(job);
            await db.SaveChangesAsync();
            return new { job.Id, job.Number };
        }).Requires(Permission.CreateJobs);

        app.MapPost("/jobs/{id:int}/times", async (int id, NewTime r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            if (r.Hours is <= 0 or > 24 || r.Date > planning.Today) throw new RuleException("time_invalid");
            if (!await db.Jobs.AnyAsync(j => j.Id == id)) throw new NotFoundException();
            if (!await db.Employees.AnyAsync(e => e.Id == r.EmployeeId) || !await db.WorkCenters.AnyAsync(w => w.Id == r.WorkCenterId)) throw new RuleException("time_invalid");
            db.Add(new TimeEntry { JobId = id, EmployeeId = r.EmployeeId, WorkCenterId = r.WorkCenterId, Date = r.Date, Hours = r.Hours, Overtime = r.Overtime, EnteredBy = user.DisplayName() });
            await db.SaveChangesAsync();
        }).Requires(Permission.ReportJobs);

        app.MapPost("/jobs/{id:int}/complete", async (int id, JobCompletion r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var job = await db.Jobs.SingleOrDefaultAsync(j => j.Id == id) ?? throw new NotFoundException();
            if (job.Status != JobStatus.Released) throw new RuleException("job_completed");
            if (r.Quantity < 0 || r.Quantity > job.Quantity) throw new RuleException("job_invalid");
            var data = await planning.Load();
            var costing = new Costing(data, planning.Today);
            var items = data.Items.ToDictionary(i => i.Id);
            foreach (var line in new Bom(data.BomLines, planning.Today).Components(job.ItemId))
            {
                // Parts for the whole job were used, even if some of the output was scrapped.
                var used = job.Quantity * line.Quantity * (1 + line.ScrapPct / 100);
                if (items[line.ComponentId].WholeUnits) used = Math.Ceiling(used);
                if (data.Stock.GetValueOrDefault(line.ComponentId) < used) throw new RuleException("parts_short", items[line.ComponentId].Code);
                try { job.MaterialCostTry += costing.Cost(line.ComponentId, used).Total; }
                catch (MissingCostDataException e) { throw new RuleException("price_missing", e.Message); }
                db.Add(new StockMovement { ItemId = line.ComponentId, Quantity = -used, Reason = "job_use", Reference = job.Number, CreatedBy = user.DisplayName(), At = planning.Now });
            }
            if (r.Quantity > 0) db.Add(new StockMovement { ItemId = job.ItemId, Quantity = r.Quantity, Reason = "job_output", Reference = job.Number, CreatedBy = user.DisplayName(), At = planning.Now });
            (job.Status, job.CompletedQuantity, job.CompletedOn) = (JobStatus.Completed, r.Quantity, planning.Today);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }).Requires(Permission.ReportJobs);

        // Estimated against actual. Names and pay per person only for those who may see pay.
        app.MapGet("/jobs/{id:int}/cost", async (int id, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            var job = await db.Jobs.AsNoTracking().Include(j => j.Times).SingleOrDefaultAsync(j => j.Id == id) ?? throw new NotFoundException();
            var data = await planning.Load();
            var settings = await db.Settings.SingleAsync();
            var pay = await db.EmployeePay.Select(p => new EmployeeCost(p.EmployeeId, p.MonthlyCostTry, p.WorkedHoursPerMonth, p.ValidFrom, p.ValidTo)).ToListAsync();
            try
            {
                var tree = new Costing(data, planning.Today).Explode(job.ItemId, job.Quantity);
                var parts = tree.Components.Sum(c => c.Cost!.Total);
                var own = tree.Cost!;
                var children = tree.Components.Aggregate(CostBreakdown.Zero, (sum, c) => sum + c.Cost!);
                var actual = JobCosting.Actual(job.Times.Select(t => new WorkedTime(t.EmployeeId, t.WorkCenterId, t.Date, t.Hours, t.Overtime)), pay, data.WorkCenterRates,
                    job.Status == JobStatus.Completed ? job.MaterialCostTry : 0, job.Status == JobStatus.Completed ? own.Subcontract - children.Subcontract : 0, settings.OverheadPct, settings.OvertimePct);
                var hours = data.RoutingSteps.Where(s => s.ItemId == job.ItemId && s.WorkCenterId != null).Sum(s => s.SetupHours + s.RunHoursPerUnit * job.Quantity);
                return Results.Ok(new
                {
                    Estimated = new ActualJobCost(parts, own.Labour - children.Labour, own.Machine - children.Machine, own.Subcontract - children.Subcontract, own.Overhead - children.Overhead, hours, []),
                    Actual = user.Can(Permission.ViewPay) ? actual : actual with { Employees = [] },
                    job.CompletedQuantity,
                });
            }
            catch (MissingCostDataException e) { throw new RuleException("price_missing", e.Message); }
        }).Requires(Permission.ViewCosts);

        app.MapGet("/employees/pay", async (ErpDb db, PlanningService planning) =>
        {
            var today = planning.Today;
            var month = new DateOnly(today.Year, today.Month, 1);
            return await (from e in db.Employees join p in db.EmployeePay on e.Id equals p.EmployeeId
                          where p.ValidFrom <= today && (p.ValidTo == null || p.ValidTo > today) orderby e.Name
                          select new { e.Id, p.MonthlyCostTry, HourlyTry = p.MonthlyCostTry / p.WorkedHoursPerMonth, HoursThisMonth = db.TimeEntries.Where(t => t.EmployeeId == e.Id && t.Date >= month).Sum(t => t.Hours) }).ToListAsync();
        }).Requires(Permission.ViewPay);

        app.MapGet("/jobs/{id:int}/document.{format}", async (int id, string format, string? lang, DocumentBuilder documents) => SupplyEndpoints.File(await documents.JobCard(id, lang), format));
    }
}
