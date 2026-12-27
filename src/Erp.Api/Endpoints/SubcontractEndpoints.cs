using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

/// <param name="Lots">Batch numbers of the parts, when this is the first step and the parts leave the stock now.</param>
public record NewSubcontract(int JobStepId, int SupplierId, decimal Quantity, decimal UnitPrice, string Currency, DateOnly DueOn, string Note = "", List<int>? Lots = null);
public record SubcontractChange(decimal UnitPrice, DateOnly DueOn, string Note);
/// <param name="Good">Usable pieces.</param>
/// <param name="Scrap">Pieces that came back spoiled. They are charged too.</param>
public record SubcontractReturn(decimal Good, decimal Scrap);

/// <summary>Fason: pieces of a job go to a subcontractor for one step and come back. They stay part of the job all the time.</summary>
public static class SubcontractEndpoints
{
    public static void MapSubcontracting(this IEndpointRouteBuilder app)
    {
        app.MapGet("/subcontracts", async (ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            var prices = user.Can(Permission.ManageSubcontracting) || user.Can(Permission.ViewPurchasePrices) || user.Can(Permission.ViewCosts);
            var orders = await db.Subcontracts.OrderByDescending(s => s.Id).Take(300).Select(s => new
            {
                s.Id, s.Number, s.JobStepId, s.JobStep!.JobId, Job = s.JobStep.Job!.Number, s.JobStep.Job.ItemId, Step = s.JobStep.Name, StepEn = s.JobStep.NameEn, s.SupplierId, SupplierName = s.Supplier!.Name, s.Quantity, s.GoodQuantity, s.ScrapQuantity,
                Out = s.ClosedOn == null && s.CancelledOn == null ? s.Quantity - s.GoodQuantity - s.ScrapQuantity : 0, UnitPrice = prices ? s.UnitPrice : (decimal?)null, s.Currency, s.SentOn, s.DueOn, s.ClosedOn, s.CancelledOn, s.Note, s.CreatedBy,
                Receipts = s.Receipts.OrderBy(r => r.Id).Select(r => new { r.Date, r.Good, r.Scrap, r.ReceivedBy }).ToList(),
            }).AsSplitQuery().ToListAsync();
            // Steps whose turn it is and that have pieces nobody has sent yet.
            var jobs = await db.Jobs.AsNoTracking().Include(j => j.Steps).Where(j => j.Status == JobStatus.Released && j.Steps.Any(s => s.WorkCenterId == null && s.DoneOn == null)).ToListAsync();
            var next = jobs.Select(j => (Job: j, Step: Next(j))).Where(x => x.Step?.WorkCenterId is null && x.Step is not null).ToList();
            var ids = next.Select(x => x.Step!.Id).ToList();
            var sent = (await db.Subcontracts.Where(s => ids.Contains(s.JobStepId) && s.CancelledOn == null).GroupBy(s => s.JobStepId).Select(g => new { g.Key, Quantity = g.Sum(s => s.Quantity) }).ToListAsync()).ToDictionary(x => x.Key, x => x.Quantity);
            return new
            {
                Orders = orders,
                Ready = next.Select(x => new
                {
                    JobStepId = x.Step!.Id, x.Job.Id, x.Job.Number, x.Job.ItemId, Step = x.Step.Name, StepEn = x.Step.NameEn, x.Step.SupplierId, UnitPrice = prices ? x.Step.SubcontractPriceTry : (decimal?)null, x.Step.SubcontractDays, x.Job.PlannedStart,
                    Quantity = Pieces(x.Job) - sent.GetValueOrDefault(x.Step.Id), TakesParts = !x.Job.PartsTaken, x.Job.BomVersionId,
                }).Where(x => x.Quantity > 0).OrderBy(x => x.PlannedStart),
            };
        });

        app.MapPost("/subcontracts", async (NewSubcontract r, ErpDb db, PlanningService planning, StockService stock, BomService boms, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var job = await db.Jobs.Include(j => j.Steps).SingleOrDefaultAsync(j => j.Steps.Any(s => s.Id == r.JobStepId)) ?? throw new NotFoundException();
            if (job.Status != JobStatus.Released) throw new RuleException("job_completed");
            var step = job.Steps.Single(s => s.Id == r.JobStepId);
            if (step.WorkCenterId is not null) throw new RuleException("subcontract_invalid");
            if (Next(job)?.Id != step.Id) throw new RuleException("step_order");
            if (!await db.Suppliers.AnyAsync(s => s.Id == r.SupplierId && s.Active)) throw new RuleException("subcontract_invalid");
            var item = (await db.Items.FindAsync(job.ItemId))!;
            var left = Pieces(job) - await db.Subcontracts.Where(s => s.JobStepId == step.Id && s.CancelledOn == null).SumAsync(s => s.Quantity);
            if (r.Quantity <= 0 || r.Quantity > left || item.WholeUnits && r.Quantity % 1 != 0) throw new RuleException("subcontract_quantity");
            if (r.UnitPrice < 0 || r.DueOn < planning.Today) throw new RuleException("subcontract_invalid");
            var currency = r.Currency.Trim().ToUpperInvariant();
            decimal rate;
            try { rate = new Costing(await planning.Load(), planning.Today).ToTry(1, currency); }
            catch (MissingCostDataException) { throw new RuleException("rate_missing"); }
            if (!job.PartsTaken) await JobEndpoints.TakeParts(job, r.Lots, db, planning, stock, boms, user);
            var order = new SubcontractOrder
            {
                Number = $"FS-{await db.NextNumber("subcontract_no")}", JobStepId = step.Id, SupplierId = r.SupplierId, Quantity = r.Quantity, UnitPrice = r.UnitPrice, Currency = currency, RateToTry = rate,
                SentOn = planning.Today, DueOn = r.DueOn, Note = r.Note.Trim(), CreatedBy = user.DisplayName(),
            };
            db.Add(order);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return new { order.Id, order.Number };
        }).Requires(Permission.ManageSubcontracting);

        app.MapPut("/subcontracts/{id:int}", async (int id, SubcontractChange r, ErpDb db) =>
        {
            var order = await Load(db, id);
            if (r.UnitPrice < 0 || r.DueOn < order.SentOn) throw new RuleException("subcontract_invalid");
            // Pieces that are back may be billed already at the old price.
            if (r.UnitPrice != order.UnitPrice && order.Receipts.Count > 0) throw new RuleException("subcontract_received");
            (order.UnitPrice, order.DueOn, order.Note) = (r.UnitPrice, r.DueOn, r.Note.Trim());
            await db.SaveChangesAsync();
        }).Requires(Permission.ManageSubcontracting);

        // When the last piece of the step is back, the step ends and the good pieces go on.
        app.MapPost("/subcontracts/{id:int}/receive", async (int id, SubcontractReturn r, ErpDb db, PlanningService planning, StockService stock, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var order = await Load(db, id);
            var job = await db.Jobs.Include(j => j.Steps).SingleAsync(j => j.Id == order.JobStep!.JobId);
            var item = (await db.Items.FindAsync(job.ItemId))!;
            if (r.Good < 0 || r.Scrap < 0 || r.Good + r.Scrap <= 0 || r.Good + r.Scrap > order.Out || item.WholeUnits && (r.Good % 1 != 0 || r.Scrap % 1 != 0)) throw new RuleException("subcontract_quantity");
            order.GoodQuantity += r.Good;
            order.ScrapQuantity += r.Scrap;
            order.Receipts.Add(new SubcontractReceipt { Date = planning.Today, Good = r.Good, Scrap = r.Scrap, ReceivedBy = user.DisplayName() });
            if (order.Out == 0) order.ClosedOn = planning.Today;
            await db.SaveChangesAsync();
            var ended = await EndStep(job, order.JobStepId, item, db, planning, stock, user);
            await tx.CommitAsync();
            return new { StepFinished = ended };
        }).RequiresOneOf(Permission.ManageSubcontracting, Permission.ReceiveGoods);

        // The rest comes back without any work done. It can then be sent again or done in another way.
        app.MapPost("/subcontracts/{id:int}/cancel", async (int id, ErpDb db, PlanningService planning) =>
        {
            var order = await Load(db, id);
            if (order.Receipts.Count == 0) order.CancelledOn = planning.Today;
            else (order.Quantity, order.ClosedOn) = (order.GoodQuantity + order.ScrapQuantity, planning.Today);
            await db.SaveChangesAsync();
        }).Requires(Permission.ManageSubcontracting);

        app.MapGet("/subcontracts/{id:int}/document.{format}", async (int id, string format, string? lang, DocumentBuilder documents) => SupplyEndpoints.File(await documents.SubcontractSlip(id, lang), format));
    }

    private static async Task<SubcontractOrder> Load(ErpDb db, int id)
    {
        var order = await db.Subcontracts.Include(s => s.Receipts).Include(s => s.JobStep).SingleOrDefaultAsync(s => s.Id == id) ?? throw new NotFoundException();
        return order.ClosedOn is null && order.CancelledOn is null ? order : throw new RuleException("subcontract_closed");
    }

    private static JobStep? Next(Job job) => job.Steps.OrderBy(s => s.Sequence).FirstOrDefault(s => s.DoneOn is null);

    /// <summary>What the step before handed over.</summary>
    private static decimal Pieces(Job job) => job.Steps.OrderBy(s => s.Sequence).LastOrDefault(s => s.DoneOn is not null)?.GoodQuantity ?? job.Quantity;

    private static async Task<bool> EndStep(Job job, int stepId, ItemRow item, ErpDb db, PlanningService planning, StockService stock, ClaimsPrincipal user)
    {
        var orders = await db.Subcontracts.Where(s => s.JobStepId == stepId && s.CancelledOn == null).ToListAsync();
        if (orders.Any(s => s.ClosedOn is null) || orders.Sum(s => s.Quantity) < Pieces(job)) return false;
        await JobEndpoints.Close(job, item, [job.Steps.Single(s => s.Id == stepId)], orders.Sum(s => s.GoodQuantity), planning, stock, user);
        await db.SaveChangesAsync();
        return true;
    }
}
