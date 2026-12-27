using System.Security.Claims;
using Erp.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record CheckInput(int Sequence, string Name, string NameEn, string Unit, decimal? Min, decimal? Max);
/// <param name="Ok">Used for checks without limits. A measured value is judged by its limits.</param>
public record ResultInput(int CheckId, decimal? Measured, bool Ok);
public record LotQuantity(int LotId, decimal Quantity);
/// <param name="PlaceId">Where the good part is put. Null means the usual shelf.</param>
/// <param name="Rejected">For items without numbers. Otherwise RejectedLots says which.</param>
public record InspectionInput(List<ResultInput> Results, decimal Rejected, List<LotQuantity> RejectedLots, RejectAction Action, string Note, int? PlaceId = null);
public record ReturnInput(int OrderId, decimal Quantity, List<LotQuantity> Lots, string Reason, string CustomerDocument);

/// <summary>Quality checks, batch and serial numbers, and goods that customers send back.</summary>
public static class StockEndpoints
{
    public static void MapStock(this IEndpointRouteBuilder app)
    {
        app.MapPost("/items/{id:int}/checks", async (int id, CheckInput r, ErpDb db) =>
        {
            if (!await db.Items.AnyAsync(i => i.Id == id)) throw new NotFoundException();
            var check = new QualityCheck { ItemId = id, Name = "", NameEn = "" };
            Fill(check, r);
            db.Add(check);
            await db.SaveChangesAsync();
        }).RequiresOneOf(Permission.EditProducts, Permission.InspectGoods);
        app.MapPut("/checks/{id:int}", async (int id, CheckInput r, ErpDb db) =>
        {
            Fill(await db.QualityChecks.FindAsync(id) ?? throw new NotFoundException(), r);
            await db.SaveChangesAsync();
        }).RequiresOneOf(Permission.EditProducts, Permission.InspectGoods);
        app.MapDelete("/checks/{id:int}", async (int id, ErpDb db) =>
        {
            db.Remove(await db.QualityChecks.FindAsync(id) ?? throw new NotFoundException());
            await db.SaveChangesAsync();
        }).RequiresOneOf(Permission.EditProducts, Permission.InspectGoods);

        app.MapGet("/inspections", async (ErpDb db) =>
        {
            var list = await db.Inspections.AsNoTracking().Include(i => i.Lots).ThenInclude(l => l.Lot).Include(i => i.Results).AsSplitQuery().OrderBy(i => i.DoneOn == null ? 0 : 1).ThenByDescending(i => i.DoneOn).ThenBy(i => i.Id).Take(300).ToListAsync();
            var waiting = list.Where(i => i.DoneOn is null).Select(i => i.ItemId).ToHashSet();
            var checks = (await db.QualityChecks.Where(c => waiting.Contains(c.ItemId)).OrderBy(c => c.Sequence).ThenBy(c => c.Id).ToListAsync()).ToLookup(c => c.ItemId);
            return list.Select(i => new
            {
                i.Id, i.Number, i.ItemId, i.Source, i.Reference, i.Quantity, i.Rejected, i.Action, i.Note, i.CreatedOn, i.DoneOn, i.DoneBy,
                Lots = i.Lots.OrderBy(l => l.LotId).Select(l => new { l.LotId, l.Lot!.Number, l.Lot.SupplierNumber, l.Quantity, l.Rejected }),
                Results = i.Results.OrderBy(r => r.Id), Checks = i.DoneOn is null ? checks[i.ItemId] : [],
            });
        });

        app.MapPost("/inspections/{id:int}/finish", async (int id, InspectionInput r, ErpDb db, PlanningService planning, StockService stock, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var x = await db.Inspections.Include(i => i.Lots).ThenInclude(l => l.Lot).SingleOrDefaultAsync(i => i.Id == id) ?? throw new NotFoundException();
            if (x.DoneOn is not null) throw new RuleException("inspection_done");
            var item = (await db.Items.FindAsync(x.ItemId))!;
            foreach (var check in await db.QualityChecks.Where(c => c.ItemId == x.ItemId).OrderBy(c => c.Sequence).ThenBy(c => c.Id).ToListAsync())
            {
                var answer = r.Results.SingleOrDefault(a => a.CheckId == check.Id);
                var measured = check.Min is not null || check.Max is not null;
                if (answer is null || measured && answer.Measured is null) throw new RuleException("check_missing", check.Name);
                x.Results.Add(new InspectionResult
                {
                    Name = check.Name, NameEn = check.NameEn, Unit = check.Unit, Min = check.Min, Max = check.Max, Measured = measured ? answer.Measured : null,
                    Ok = measured ? !(answer.Measured < check.Min) && !(answer.Measured > check.Max) : answer.Ok,
                });
            }
            foreach (var l in r.RejectedLots) (x.Lots.SingleOrDefault(o => o.LotId == l.LotId) ?? throw new RuleException("reject_quantity")).Rejected = l.Quantity;
            var rejected = x.Lots.Count > 0 ? x.Lots.Sum(l => l.Rejected) : r.Rejected;
            if (rejected < 0 || rejected > x.Quantity || item.WholeUnits && rejected % 1 != 0 || x.Lots.Any(l => l.Rejected < 0 || l.Rejected > l.Quantity)) throw new RuleException("reject_quantity");
            // Accepting goods that failed a check is allowed, but somebody has to say why.
            if ((rejected > 0 || x.Results.Any(a => !a.Ok)) && string.IsNullOrWhiteSpace(r.Note)) throw new RuleException("reject_note");
            if (rejected > 0 && r.Action == RejectAction.ReturnToSupplier && x.Source != InspectionSource.Receipt) throw new RuleException("reject_supplier");
            (x.Rejected, x.Action, x.Note, x.DoneOn, x.DoneBy) = (rejected, rejected > 0 ? r.Action : null, r.Note.Trim(), planning.Today, user.DisplayName());
            var passed = x.Lots.Where(l => l.Quantity > l.Rejected).Select(l => (l.Lot!, l.Quantity - l.Rejected)).ToList();
            var reason = x.Source switch { InspectionSource.Job => "job_output", InspectionSource.Return => "customer_return", _ => "receipt" };
            if (x.Quantity > rejected) stock.Add(x.ItemId, x.Quantity - rejected, passed, reason, x.Reference, user.DisplayName(), await stock.Shelf(item, r.PlaceId));
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }).Requires(Permission.InspectGoods);

        app.MapGet("/lots", async (string? search, int? itemId, ErpDb db) =>
        {
            var find = search?.Trim().ToUpper() ?? "";
            return await db.Lots.Where(l => (itemId == null || l.ItemId == itemId) && (find == "" || l.Number.ToUpper().Contains(find) || l.SupplierNumber.ToUpper().Contains(find) || l.Source.ToUpper().Contains(find)))
                .OrderByDescending(l => l.Id).Take(200).Select(l => new
                {
                    l.Id, l.Number, l.SupplierNumber, l.ItemId, l.Source, l.CreatedOn, OnHand = db.StockMovements.Where(m => m.LotId == l.Id).Sum(m => m.Quantity),
                    OnHold = db.Set<InspectionLot>().Any(x => x.LotId == l.Id && db.Inspections.Any(i => i.Id == x.InspectionId && i.DoneOn == null)),
                }).ToListAsync();
        });

        app.MapGet("/lots/{id:int}/trace", async (int id, ErpDb db) =>
        {
            var lot = await db.Lots.AsNoTracking().SingleOrDefaultAsync(l => l.Id == id) ?? throw new NotFoundException();
            return new { Lot = await Origin(lot, db), MadeFrom = await MadeFrom(lot, db, []), WentInto = await WentInto(lot, db, []) };
        });

        app.MapGet("/returns", async (ErpDb db, ClaimsPrincipal user) =>
        {
            var money = user.Can(Permission.ManageMoney);
            var list = await db.Returns.AsNoTracking().OrderByDescending(r => r.Id).Select(r => new
            {
                r.Id, r.Number, r.OrderId, Order = r.Order!.Number, Customer = r.Order.Customer!.Name, r.Order.ItemId, r.Quantity, r.Reason, r.CustomerDocument, r.Date, r.CreatedBy,
                Credit = db.Payments.Where(p => p.Id == r.PaymentId && p.CancelledOn == null).Select(p => new { p.Number, p.Amount, p.Currency }).SingleOrDefault(),
                Check = db.Inspections.Where(i => i.Source == InspectionSource.Return && i.Reference == r.Number).Select(i => new { i.Number, i.DoneOn, i.Rejected, i.Note }).SingleOrDefault(),
                // The share of the invoices, as a starting point for the credit.
                Invoices = db.Invoices.Where(i => i.OrderId == r.OrderId && i.CancellationId == null && i.Status != EDocumentStatus.Cancelled && i.Status != EDocumentStatus.Rejected)
                    .Select(i => new { i.Number, i.Currency, i.Total, Quantity = db.Despatches.Where(d => d.Id == i.DespatchId).Select(d => (decimal?)d.Quantity).FirstOrDefault() ?? r.Order.Quantity }).ToList(),
            }).AsSplitQuery().ToListAsync();
            return list.Select(r => new { r.Id, r.Number, r.OrderId, r.Order, r.Customer, r.ItemId, r.Quantity, r.Reason, r.CustomerDocument, r.Date, r.CreatedBy, r.Check, Credited = r.Credit is not null, Credit = money ? r.Credit : null,
                Invoice = money && r.Invoices.Count > 0 ? new { Number = string.Join(", ", r.Invoices.Select(i => i.Number)), r.Invoices[0].Currency, Share = Math.Round(r.Invoices.Sum(i => i.Total) * Math.Min(1, r.Quantity / r.Invoices.Sum(i => i.Quantity)), 2) } : null });
        });

        // What a customer can still send back, with the numbers that were shipped.
        app.MapGet("/returns/orders", async (ErpDb db, StockService stock) =>
        {
            var result = new List<object>();
            foreach (var o in await db.Orders.AsNoTracking().Include(o => o.Customer).Where(o => o.DeliveredQuantity > 0).OrderByDescending(o => o.DeliveredOn == null).ThenByDescending(o => o.DeliveredOn).ThenByDescending(o => o.Id).Take(300).ToListAsync())
            {
                var (left, lots) = await Returnable(o, db, stock);
                if (left <= 0) continue;
                var ids = lots.Select(l => l.LotId).ToList();
                var numbers = await db.Lots.Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Number);
                result.Add(new { o.Id, o.Number, Customer = o.Customer!.Name, o.ItemId, o.DeliveredOn, Left = left, Lots = lots.Select(l => new { l.LotId, Number = numbers[l.LotId], l.Quantity }) });
            }
            return result;
        }).Requires(Permission.ReceiveReturns);

        app.MapPost("/returns", async (ReturnInput r, ErpDb db, PlanningService planning, StockService stock, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var order = await db.Orders.Include(o => o.Item).SingleOrDefaultAsync(o => o.Id == r.OrderId) ?? throw new NotFoundException();
            if (order.DeliveredQuantity == 0) throw new RuleException("order_not_delivered");
            var (left, lots) = await Returnable(order, db, stock);
            if (r.Quantity <= 0 || r.Quantity > left || order.Item!.WholeUnits && r.Quantity % 1 != 0) throw new RuleException("return_quantity");
            if (string.IsNullOrWhiteSpace(r.Reason)) throw new RuleException("cancel_reason");
            var unnumbered = left - lots.Sum(l => l.Quantity);
            if (r.Lots.DistinctBy(l => l.LotId).Count() != r.Lots.Count || r.Lots.Any(l => l.Quantity <= 0 || l.Quantity > lots.Where(x => x.LotId == l.LotId).Sum(x => x.Quantity)) || r.Quantity - r.Lots.Sum(l => l.Quantity) is var rest && (rest < 0 || rest > unnumbered || rest > 0 && r.Lots.Count > 0))
                throw new RuleException("return_lots");
            var back = new CustomerReturn { Number = $"RT-{await db.NextNumber("return_no")}", OrderId = order.Id, Quantity = r.Quantity, Reason = r.Reason.Trim(), CustomerDocument = r.CustomerDocument.Trim(), Date = planning.Today, CreatedBy = user.DisplayName() };
            db.Add(back);
            var ids = r.Lots.Select(l => l.LotId).ToList();
            var rows = await db.Lots.Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id);
            await stock.Hold(order.ItemId, r.Quantity, InspectionSource.Return, back.Number, r.Lots.Select(l => (rows[l.LotId], l.Quantity)).ToList());
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return new { back.Id, back.Number };
        }).Requires(Permission.ReceiveReturns);
    }

    private static void Fill(QualityCheck c, CheckInput r)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.Min > r.Max) throw new RuleException("check_invalid");
        (c.Sequence, c.Name, c.NameEn, c.Unit, c.Min, c.Max) = (r.Sequence, r.Name.Trim(), string.IsNullOrWhiteSpace(r.NameEn) ? r.Name.Trim() : r.NameEn.Trim(), r.Unit.Trim(), r.Min, r.Max);
    }

    private static async Task<(decimal Left, List<(int LotId, decimal Quantity)> Lots)> Returnable(CustomerOrder o, ErpDb db, StockService stock)
    {
        var numbers = db.Returns.Where(r => r.OrderId == o.Id).Select(r => r.Number);
        var left = o.DeliveredQuantity - await db.Returns.Where(r => r.OrderId == o.Id).SumAsync(r => r.Quantity);
        var back = await db.Set<InspectionLot>().Where(l => db.Inspections.Any(i => i.Id == l.InspectionId && i.Source == InspectionSource.Return && numbers.Contains(i.Reference)))
            .GroupBy(l => l.LotId).Select(g => new { g.Key, Quantity = g.Sum(l => l.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Quantity);
        return (left, (await stock.Delivered(o)).Where(l => l.LotId is not null).Select(l => (l.LotId!.Value, l.Quantity - back.GetValueOrDefault(l.LotId!.Value))).Where(l => l.Item2 > 0).ToList());
    }

    public record TraceNode(int? LotId, string Number, string SupplierNumber, int? ItemId, string Source, string Party, DateOnly? Date, decimal? Quantity, List<TraceNode> Next);

    private static async Task<TraceNode> Origin(Lot l, ErpDb db, decimal? quantity = null, List<TraceNode>? next = null)
    {
        var supplier = await db.Shipments.Where(s => s.Reference == l.Source).Select(s => s.Line!.PurchaseOrder!.Supplier!.Name).FirstOrDefaultAsync();
        return new(l.Id, l.Number, l.SupplierNumber, l.ItemId, l.Source, supplier ?? "", l.CreatedOn, quantity, next ?? []);
    }

    /// <summary>The numbered parts used by the job that made this lot, down to the suppliers. A job is one batch: it is known which parts went into it, not into which single piece.</summary>
    private static async Task<List<TraceNode>> MadeFrom(Lot lot, ErpDb db, HashSet<int> seen)
    {
        var result = new List<TraceNode>();
        if (!seen.Add(lot.Id)) return result;
        var used = await db.StockMovements.Where(m => m.Reference == lot.Source && m.Reason == "job_use" && m.LotId != null).GroupBy(m => m.LotId!.Value).Select(g => new { g.Key, Quantity = -g.Sum(m => m.Quantity) }).ToListAsync();
        var ids = used.Select(u => u.Key).ToList();
        var lots = await db.Lots.AsNoTracking().Where(l => ids.Contains(l.Id)).OrderBy(l => l.Id).ToListAsync();
        foreach (var l in lots) result.Add(await Origin(l, db, used.Single(u => u.Key == l.Id).Quantity, await MadeFrom(l, db, seen)));
        return result;
    }

    /// <summary>Where this lot went: jobs with what they made, and customers.</summary>
    private static async Task<List<TraceNode>> WentInto(Lot lot, ErpDb db, HashSet<string> seen)
    {
        var result = new List<TraceNode>();
        var outgoing = await db.StockMovements.Where(m => m.LotId == lot.Id && (m.Reason == "job_use" || m.Reason == "delivery" || m.Reason == "delivery_cancelled")).GroupBy(m => new { m.Reference, Job = m.Reason == "job_use" })
            .Select(g => new { g.Key.Reference, g.Key.Job, Quantity = -g.Sum(m => m.Quantity), At = g.Max(m => m.At) }).ToListAsync();
        foreach (var x in outgoing.Where(x => x.Quantity > 0).OrderBy(x => x.At))
        {
            if (!x.Job)
            {
                var customer = await db.Orders.Where(o => o.Number == x.Reference).Select(o => new { o.Customer!.Name, o.DeliveredOn }).SingleAsync();
                result.Add(new(null, x.Reference, "", lot.ItemId, "", customer.Name, customer.DeliveredOn ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(x.At, PlanningService.Istanbul)), x.Quantity, []));
                continue;
            }
            var job = await db.Jobs.Where(j => j.Number == x.Reference).Select(j => new { j.ItemId, j.CompletedOn }).SingleAsync();
            var next = new List<TraceNode>();
            if (seen.Add(x.Reference))
                foreach (var made in await db.Lots.AsNoTracking().Where(l => l.Source == x.Reference).OrderBy(l => l.Id).ToListAsync())
                    next.Add(await Origin(made, db, null, await WentInto(made, db, seen)));
            result.Add(new(null, x.Reference, "", job.ItemId, "", "", job.CompletedOn, x.Quantity, next));
        }
        return result;
    }
}
