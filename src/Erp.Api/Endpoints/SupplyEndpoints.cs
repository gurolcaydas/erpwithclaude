using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

/// <param name="For">The orders this is bought for. A line without an order number is for stock.</param>
public record PurchaseRequestLine(int ItemId, decimal Quantity, List<Peg> For);
public record NewPurchase(int SupplierId, int RouteId, List<PurchaseRequestLine> Lines);
public record EtaUpdate(DateOnly NewEta, string Reason, decimal ExtraCostTry);
/// <param name="SupplierLot">The batch or serial number printed by the supplier.</param>
public record Receipt(decimal Quantity, string SupplierLot = "");

public static class SupplyEndpoints
{
    public static void MapSupply(this IEndpointRouteBuilder app)
    {
        app.MapGet("/purchases", async (ErpDb db, ClaimsPrincipal user) =>
        {
            var prices = user.Can(Permission.ViewPurchasePrices);
            return await db.PurchaseOrders.OrderByDescending(p => p.OrderDate).ThenByDescending(p => p.Id).Select(p => new
            {
                p.Id, p.Number, p.SupplierId, SupplierName = p.Supplier!.Name, p.Supplier.Email, p.Mode, p.Terms, p.OrderDate, p.CreatedBy,
                Lines = p.Lines.OrderBy(l => l.Id).Select(l => new
                {
                    l.ItemId, l.SupplierItemCode, l.Quantity, UnitPrice = prices ? l.UnitPrice : (decimal?)null, l.Currency, l.BoughtFor,
                    Shipments = l.Shipments.OrderBy(s => s.Id).Select(s => new
                    {
                        s.Id, s.Reference, s.Quantity, s.ReceivedQuantity, s.Etd, s.ConfirmedEta, s.Eta, s.ArrivedOn, s.CancelledOn, s.CustomsDays,
                        Changes = s.Changes.OrderBy(c => c.Id).Select(c => new { c.OldEta, c.NewEta, c.Reason, c.ChangedBy, c.ChangedAt }),
                    }),
                }),
            }).AsSplitQuery().ToListAsync();
        });

        app.MapPost("/purchases", async (NewPurchase r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            if (r.Lines.Count == 0 || r.Lines.Any(l => l.Quantity <= 0) || r.Lines.DistinctBy(l => l.ItemId).Count() != r.Lines.Count) throw new RuleException("purchase_invalid");
            var route = await db.Set<SupplierRoute>().SingleOrDefaultAsync(x => x.Id == r.RouteId && x.SupplierId == r.SupplierId) ?? throw new RuleException("route_invalid");
            var data = await planning.Load();
            var costing = new Costing(data, planning.Today);
            var orders = await db.Orders.Where(o => o.DeliveredOn == null).ToDictionaryAsync(o => o.Number, o => o.Id);
            var number = $"PO-{await db.NextNumber("purchase_no")}";
            var order = new PurchaseOrder { Number = number, SupplierId = r.SupplierId, Mode = route.Mode, Terms = route.Terms, OrderDate = planning.Today, CreatedBy = user.DisplayName() };
            foreach (var line in r.Lines)
            {
                var part = await db.SupplierParts.Include(p => p.Supplier).Include(p => p.Prices).SingleOrDefaultAsync(p => p.ItemId == line.ItemId && p.SupplierId == r.SupplierId)
                    ?? throw new RuleException("supplier_does_not_sell");
                var option = PlanningService.Option(part, route);
                var quantity = option.OrderQuantity(line.Quantity);
                LandedCost price;
                try { price = costing.Landed(option, quantity); }
                catch (MissingCostDataException) { throw new RuleException("price_missing"); }
                var etd = planning.Today.AddDays(part.LeadTimeDays);
                var eta = etd.AddDays(route.TransitDays);
                order.Lines.Add(new PurchaseOrderLine
                {
                    ItemId = line.ItemId, SupplierItemCode = part.SupplierItemCode, Quantity = quantity, UnitPrice = price.UnitPrice, Currency = price.Currency,
                    BoughtFor = string.Join(", ", line.For.Select(p => p.OrderNumber).OfType<string>().Distinct()),
                    Orders = line.For.Where(p => p.OrderNumber is not null && p.Quantity > 0 && orders.ContainsKey(p.OrderNumber)).GroupBy(p => orders[p.OrderNumber!])
                        .Select(g => new BoughtForOrder { OrderId = g.Key, Quantity = g.Sum(p => p.Quantity) }).ToList(),
                    Shipments = [new Shipment { Reference = $"{number}/{order.Lines.Count + 1}", Quantity = quantity, Etd = etd, ConfirmedEta = eta, Eta = eta, CustomsDays = route.CustomsDays }],
                });
            }
            db.Add(order);
            await db.SaveChangesAsync();
            return new { order.Id, order.Number };
        }).Requires(Permission.CreatePurchases);

        app.MapPost("/shipments/{id:int}/eta", async (int id, EtaUpdate r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            if (r.NewEta < planning.Today) throw new RuleException("eta_past");
            if (r.ExtraCostTry < 0) throw new RuleException("scenario_invalid");
            var shipment = await db.Shipments.SingleOrDefaultAsync(s => s.Id == id && s.ArrivedOn == null && s.CancelledOn == null) ?? throw new NotFoundException();
            db.Add(new EtaChange { ShipmentId = id, OldEta = shipment.Eta, NewEta = r.NewEta, Reason = r.Reason.Trim(), ExtraCostTry = r.ExtraCostTry, ChangedBy = user.DisplayName(), ChangedAt = planning.Now });
            shipment.Eta = r.NewEta;
            shipment.ExtraCostTry += r.ExtraCostTry;
            await db.SaveChangesAsync();
        }).Requires(Permission.UpdateShipments);

        app.MapPost("/shipments/{id:int}/receive", async (int id, Receipt r, ErpDb db, PlanningService planning, StockService stock, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var shipment = await db.Shipments.Include(s => s.Line!.Item).SingleOrDefaultAsync(s => s.Id == id && s.ArrivedOn == null && s.CancelledOn == null) ?? throw new NotFoundException();
            if (r.Quantity <= 0 || r.Quantity > shipment.Quantity - shipment.ReceivedQuantity) throw new RuleException("receipt_quantity");
            shipment.ReceivedQuantity += r.Quantity;
            if (shipment.ReceivedQuantity == shipment.Quantity) shipment.ArrivedOn = planning.Today;
            await stock.Put(shipment.Line!.Item!, r.Quantity, InspectionSource.Receipt, shipment.Reference, user.DisplayName(), r.SupplierLot, shipment.PurchaseOrderLineId);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }).Requires(Permission.ReceiveGoods);

        // The rest will not come: agreed with the supplier, or no longer needed.
        app.MapPost("/shipments/{id:int}/cancel", async (int id, ErpDb db, PlanningService planning) =>
        {
            var shipment = await db.Shipments.SingleOrDefaultAsync(s => s.Id == id && s.ArrivedOn == null && s.CancelledOn == null) ?? throw new NotFoundException();
            shipment.CancelledOn = planning.Today;
            await db.SaveChangesAsync();
        }).Requires(Permission.CreatePurchases);

        app.MapGet("/purchases/{id:int}/document.{format}", async (int id, string format, string? lang, DocumentBuilder documents) =>
            File(await documents.PurchaseOrder(id, lang), format)).Requires(Permission.ViewPurchasePrices);
    }

    public static IResult File(PrintDocument? document, string format) => (document, format) switch
    {
        ({ } d, "pdf") => Results.File(Documents.Pdf(d), "application/pdf", $"{Name(d)}.pdf"),
        ({ } d, "docx") => Results.File(Documents.Word(d), Documents.WordType, $"{Name(d)}.docx"),
        _ => Results.NotFound(),
    };

    private static string Name(PrintDocument d) => d.Number == "" ? d.Title : d.Number;
}
