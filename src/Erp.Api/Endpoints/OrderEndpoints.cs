using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record OrderInput(int CustomerId, int ItemId, decimal Quantity, decimal UnitPrice, string Currency, DateOnly RequestedDate, DateOnly? PromisedDate, int DeliveryDays,
    decimal PenaltyPctPerDay, decimal PenaltyCapPct, Incoterm Terms, decimal OriginCharges, decimal Freight, decimal Insurance, decimal ImportDutyPct, decimal ImportFees);
public record ChargeInput(string Code, string Name, decimal Quantity, string Unit, decimal UnitPrice, decimal VatPct);
/// <param name="StopJobs">Jobs not started yet that are cancelled together with the order.</param>
public record CancelRequest(decimal Quantity, string Reason, List<int> StopJobs, List<ChargeInput> Charges);

public static class OrderEndpoints
{
    public static void MapOrders(this IEndpointRouteBuilder app)
    {
        app.MapGet("/orders", async (ErpDb db, ClaimsPrincipal user) =>
        {
            var prices = user.Can(Permission.ViewCosts) || user.Can(Permission.CreateInvoices);
            return await db.Orders.OrderByDescending(o => o.Id).Select(o => new
            {
                o.Id, o.Number, o.CustomerId, Customer = o.Customer!.Name, o.Customer.Country, o.ItemId, o.Quantity, o.OrderDate, o.RequestedDate, o.PromisedDate, o.DeliveredQuantity, o.DeliveredOn, o.CancelledOn, o.Terms,
                Deliveries = db.Despatches.Where(d => d.OrderId == o.Id && d.Status != EDocumentStatus.Cancelled).OrderBy(d => d.Id).Select(d => new { d.Number, d.Quantity, d.IssuedAt }).ToList(),
                UnitPrice = prices ? o.UnitPrice : (decimal?)null, o.Currency, o.DeliveryDays,
                PenaltyPctPerDay = prices ? o.PenaltyPctPerDay : 0, PenaltyCapPct = prices ? o.PenaltyCapPct : 0, OriginCharges = prices ? o.OriginCharges : 0, Freight = prices ? o.Freight : 0,
                Insurance = prices ? o.Insurance : 0, ImportDutyPct = prices ? o.ImportDutyPct : 0, ImportFees = prices ? o.ImportFees : 0,
                Quote = db.Quotes.Where(q => q.Id == o.QuoteId).Select(q => q.Number).FirstOrDefault(),
                Cancellations = db.Cancellations.Where(c => c.OrderId == o.Id).OrderBy(c => c.Id).Select(c => new
                {
                    c.Id, c.Date, c.Quantity, c.Reason, c.CreatedBy, Charges = prices ? c.Charges.OrderBy(x => x.Id).ToList() : null,
                    Invoiced = db.Invoices.Any(i => i.CancellationId == c.Id && i.Status != EDocumentStatus.Cancelled),
                }).ToList(),
            }).AsSplitQuery().ToListAsync();
        });

        app.MapPost("/orders", async (OrderInput r, ErpDb db, PlanningService planning) =>
        {
            await Check(r, db, planning.Today);
            var order = new CustomerOrder { Number = $"SO-{await db.NextNumber("order_no")}", OrderDate = planning.Today, Currency = r.Currency };
            Fill(order, r);
            db.Add(order);
            await db.SaveChangesAsync();
            return new { order.Id, order.Number };
        }).Requires(Permission.CreateOrders);

        app.MapPut("/orders/{id:int}", async (int id, OrderInput r, ErpDb db, PlanningService planning) =>
        {
            var order = await Open(id, db);
            // Lowering the quantity is a cancellation: it needs a reason and may have to be paid for.
            if (r.Quantity < order.Quantity) throw new RuleException("order_use_cancel");
            // The deliveries and invoices already written say who bought what at which price.
            if (order.DeliveredQuantity > 0 && (r.CustomerId, r.ItemId, r.UnitPrice, r.Currency) != (order.CustomerId, order.ItemId, order.UnitPrice, order.Currency)) throw new RuleException("order_partly_delivered");
            await Check(r, db, r.RequestedDate == order.RequestedDate ? DateOnly.MinValue : planning.Today);
            Fill(order, r);
            await db.SaveChangesAsync();
        }).Requires(Permission.CreateOrders);

        // What cancelling would touch, so a person can decide about each part of it.
        app.MapGet("/orders/{id:int}/cancellation", async (int id, decimal quantity, ErpDb db, PlanningService planning) =>
        {
            var order = await Open(id, db);
            if (quantity <= 0 || quantity > order.Quantity - order.DeliveredQuantity) throw new RuleException("cancel_quantity");
            var jobs = await db.Jobs.Where(j => j.Status == JobStatus.Released && j.MadeFor.Contains(order.Number)).Select(j => new
            {
                j.Id, j.Number, j.ItemId, j.Quantity, j.MadeFor, Started = j.PartsTaken || j.Times.Any(), Shared = j.MadeFor != order.Number,
            }).ToListAsync();
            var bought = await (from l in db.Set<PurchaseOrderLine>().AsNoTracking().Include(l => l.Item).Include(l => l.Shipments).Include(l => l.PurchaseOrder).Include(l => l.Orders)
                                where l.Orders.Any(o => o.OrderId == id) orderby l.Id select l).AsSplitQuery().ToListAsync();
            var data = await planning.Load();
            var costing = new Costing(data, planning.Today);
            var ordered = order.Quantity + await db.Cancellations.Where(c => c.OrderId == id).SumAsync(c => c.Quantity);
            var parts = new List<object>();
            foreach (var l in bought)
            {
                var share = l.Orders.Single(o => o.OrderId == id).Quantity * quantity / ordered;
                if (l.Item!.WholeUnits) share = Math.Round(share, MidpointRounding.AwayFromZero);
                if (share <= 0) continue;
                decimal? unit = null;
                try { unit = Math.Round(await UnitCost(l, db, costing) / costing.ToTry(1, order.Currency), 2); }
                catch (MissingCostDataException) { } // the person fills it in
                var open = l.Shipments.Where(s => s.ArrivedOn is null && s.CancelledOn is null).ToList();
                parts.Add(new
                {
                    l.ItemId, l.Item.Code, l.Item.Name, l.Item.NameEn, Quantity = share, Unit = l.Item.StockUnit, UnitPrice = unit, l.Item.VatPct,
                    Purchase = l.PurchaseOrder!.Number, OnTheWay = open.Sum(s => s.Quantity - s.ReceivedQuantity), Eta = open.Min(s => (DateOnly?)s.Eta),
                });
            }
            return new { order.Currency, Jobs = jobs, Parts = parts };
        }).Requires(Permission.CreateOrders);

        app.MapPost("/orders/{id:int}/cancel", async (int id, CancelRequest r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var order = await Open(id, db);
            var item = (await db.Items.FindAsync(order.ItemId))!;
            if (r.Quantity <= 0 || r.Quantity > order.Quantity - order.DeliveredQuantity || item.WholeUnits && r.Quantity % 1 != 0) throw new RuleException("cancel_quantity");
            if (string.IsNullOrWhiteSpace(r.Reason)) throw new RuleException("cancel_reason");
            var charges = Charges(r.Charges);
            foreach (var job in await db.Jobs.Where(j => r.StopJobs.Contains(j.Id)).ToListAsync())
            {
                if (job.Status != JobStatus.Released || job.PartsTaken || !job.MadeFor.Contains(order.Number)) throw new RuleException("job_started", job.Number);
                job.Status = JobStatus.Cancelled;
            }
            db.Add(new OrderCancellation
            {
                OrderId = id, Date = planning.Today, Quantity = r.Quantity, Reason = r.Reason.Trim(), CreatedBy = user.DisplayName(),
                Charges = charges,
            });
            if (r.Quantity == order.Quantity) order.CancelledOn = planning.Today;
            else order.Quantity -= r.Quantity;
            // The part that was still open is gone, so the order is complete.
            if (order.DeliveredQuantity > 0 && order.DeliveredQuantity == order.Quantity)
                order.DeliveredOn = DateOnly.FromDateTime(planning.Local(await db.Despatches.Where(d => d.OrderId == id && d.Status != EDocumentStatus.Cancelled).MaxAsync(d => d.IssuedAt)));
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }).Requires(Permission.CreateOrders);
    }

    public static List<CancellationCharge> Charges(List<ChargeInput> list) => list.Any(c => string.IsNullOrWhiteSpace(c.Name) || c.Quantity <= 0 || c.UnitPrice <= 0 || c.VatPct is < 0 or > 100 || !Ubl.Units.ContainsKey(c.Unit))
        ? throw new RuleException("charge_invalid")
        : list.Select(c => new CancellationCharge { Code = c.Code.Trim(), Name = c.Name.Trim(), Quantity = c.Quantity, Unit = c.Unit, UnitPrice = c.UnitPrice, VatPct = c.VatPct }).ToList();

    private static async Task<CustomerOrder> Open(int id, ErpDb db)
    {
        var order = await db.Orders.SingleOrDefaultAsync(o => o.Id == id) ?? throw new NotFoundException();
        if (order.DeliveredOn is not null) throw new RuleException("order_delivered");
        if (order.CancelledOn is not null) throw new RuleException("order_cancelled");
        return order;
    }

    private static async Task Check(OrderInput r, ErpDb db, DateOnly earliest)
    {
        if (r.Quantity <= 0 || r.UnitPrice <= 0 || r.DeliveryDays is < 0 or > 365 || r.RequestedDate < earliest || r.PenaltyPctPerDay < 0 || r.PenaltyCapPct is < 0 or > 100
            || r.OriginCharges < 0 || r.Freight < 0 || r.Insurance < 0 || r.ImportDutyPct < 0 || r.ImportFees < 0) throw new RuleException("order_invalid");
        var item = await db.Items.FindAsync(r.ItemId);
        if (item is null || item.WholeUnits && r.Quantity % 1 != 0 || !await db.Customers.AnyAsync(c => c.Id == r.CustomerId)) throw new RuleException("order_invalid");
        await CheckCurrency(db, r.Currency);
    }

    public static async Task CheckCurrency(ErpDb db, string currency)
    {
        if (currency != "TRY" && !await db.ExchangeRates.AnyAsync(x => x.Currency == currency)) throw new RuleException("currency_unknown");
    }

    private static void Fill(CustomerOrder o, OrderInput r)
    {
        (o.CustomerId, o.ItemId, o.Quantity, o.UnitPrice, o.Currency) = (r.CustomerId, r.ItemId, r.Quantity, r.UnitPrice, r.Currency);
        (o.RequestedDate, o.PromisedDate, o.DeliveryDays, o.PenaltyPctPerDay, o.PenaltyCapPct) = (r.RequestedDate, r.PromisedDate ?? r.RequestedDate, r.DeliveryDays, r.PenaltyPctPerDay, r.PenaltyCapPct);
        (o.Terms, o.OriginCharges, o.Freight, o.Insurance, o.ImportDutyPct, o.ImportFees) = (r.Terms, r.OriginCharges, r.Freight, r.Insurance, r.ImportDutyPct, r.ImportFees);
    }

    /// <summary>The agreed price of one stock unit, plus freight, duty and fees at today's rates.</summary>
    private static async Task<decimal> UnitCost(PurchaseOrderLine line, ErpDb db, Costing costing)
    {
        var goods = costing.ToTry(line.UnitPrice / line.Item!.PurchaseToStock, line.Currency);
        var part = await db.SupplierParts.AsNoTracking().Include(p => p.Supplier!.Routes).Include(p => p.Prices).SingleOrDefaultAsync(p => p.ItemId == line.ItemId && p.SupplierId == line.PurchaseOrder!.SupplierId);
        var route = part?.Supplier!.Routes.FirstOrDefault(r => r.Mode == line.PurchaseOrder!.Mode && r.Terms == line.PurchaseOrder.Terms);
        if (part is null || route is null) return goods;
        try
        {
            var landed = costing.Landed(PlanningService.Option(part, route), line.Quantity).Cost;
            return goods + (landed.Total - landed.Material) / line.Quantity;
        }
        catch (MissingCostDataException) { return goods; }
    }
}
