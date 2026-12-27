using System.Security.Claims;
using Erp.Api.Data;
using Erp.Api.Endpoints;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

/// <summary>What one quote costs until the goods are in our warehouse.</summary>
/// <param name="GoodsTry">Without KDV and freight. Approval limits look at this.</param>
/// <param name="Unlisted">Items this supplier has no price list entry for, so the customs duty is counted as zero.</param>
public record OfferCost(decimal GoodsTry, decimal LandedTry, DateOnly Arrival, IReadOnlyList<int> Unlisted);

/// <summary>Writes purchase orders, from the price lists or from a quote, and knows who may approve which amount.</summary>
public class PurchaseService(ErpDb db, PlanningService planning)
{
    /// <summary>Highest amount this person may approve. Null means no limit.</summary>
    public async Task<decimal?> Limit(ClaimsPrincipal user)
    {
        var id = int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var x = await db.Users.Where(u => u.Id == id).Select(u => new { u.Role, u.ApprovalLimitTry }).SingleAsync();
        return x.Role == Role.Admin ? null : x.ApprovalLimitTry;
    }

    public async Task<bool> NeedsNobodyElse(ClaimsPrincipal user, decimal amountTry) =>
        await db.Settings.Select(s => s.ApprovalFromTry).SingleAsync() is not { } from || amountTry <= from || await Limit(user) is not { } limit || amountTry <= limit;

    /// <param name="offer">A quote that was approved already. Without one the price list is used, and a high amount is refused.</param>
    public async Task<PurchaseOrder> Order(int supplierId, int routeId, IReadOnlyList<PurchaseRequestLine> lines, SupplierOffer? offer, ClaimsPrincipal user)
    {
        if (lines.Count == 0 || lines.Any(l => l.Quantity <= 0) || lines.DistinctBy(l => l.ItemId).Count() != lines.Count) throw new RuleException("purchase_invalid");
        var route = await Route(supplierId, routeId);
        var costing = new Costing(await planning.Load(), planning.Today);
        var orders = await db.Orders.Where(o => o.DeliveredOn == null).ToDictionaryAsync(o => o.Number, o => o.Id);
        var number = $"PO-{await db.NextNumber("purchase_no")}";
        var order = new PurchaseOrder { Number = number, SupplierId = supplierId, Mode = route.Mode, Terms = route.Terms, OrderDate = planning.Today, CreatedBy = user.DisplayName() };
        var goods = 0m;
        foreach (var line in lines)
        {
            var part = await Part(supplierId, line.ItemId) ?? (offer is null ? throw new RuleException("supplier_does_not_sell") : null);
            var quoted = offer?.Lines.Single(l => l.ItemId == line.ItemId);
            var option = quoted is null ? PlanningService.Option(part!, route) : Quoted(part ?? await Unlisted(supplierId, line.ItemId), route, offer!, quoted);
            var quantity = quoted?.Quantity ?? option.OrderQuantity(line.Quantity);
            var price = Landed(costing, option, quantity);
            goods += price.Cost.Material;
            var etd = planning.Today.AddDays(option.LeadTimeDays);
            var eta = etd.AddDays(route.TransitDays);
            order.Lines.Add(new PurchaseOrderLine
            {
                ItemId = line.ItemId, SupplierItemCode = part?.SupplierItemCode ?? "", Quantity = quantity, UnitPrice = price.UnitPrice, Currency = price.Currency,
                BoughtFor = string.Join(", ", line.For.Select(p => p.OrderNumber).OfType<string>().Where(n => n != Peg.Forecast).Distinct()),
                Orders = line.For.Where(p => p.OrderNumber is not null && p.Quantity > 0 && orders.ContainsKey(p.OrderNumber)).GroupBy(p => orders[p.OrderNumber!])
                    .Select(g => new BoughtForOrder { OrderId = g.Key, Quantity = g.Sum(p => p.Quantity) }).ToList(),
                Shipments = [new Shipment { Reference = $"{number}/{order.Lines.Count + 1}", Quantity = quantity, Etd = etd, ConfirmedEta = eta, Eta = eta, CustomsDays = route.CustomsDays }],
            });
        }
        if (offer is null && !await NeedsNobodyElse(user, goods)) throw new RuleException("purchase_needs_approval");
        db.Add(order);
        return order;
    }

    public async Task<OfferCost> Cost(SupplierOffer offer, PlanningData data)
    {
        var route = await Route(offer.SupplierId, offer.RouteId);
        var costing = new Costing(data, planning.Today);
        var (goods, landed, unlisted, first) = (0m, 0m, new List<int>(), true);
        foreach (var line in offer.Lines.OrderBy(l => l.Id))
        {
            var part = await Part(offer.SupplierId, line.ItemId);
            if (part is null) unlisted.Add(line.ItemId);
            var option = Quoted(part ?? await Unlisted(offer.SupplierId, line.ItemId), route, offer, line);
            // One shipment pays its fixed charges once, however many items are in it.
            if (!first) option = option with { OriginCharges = 0, ForwardingFee = 0, CustomsFeeTry = 0 };
            first = false;
            var cost = Landed(costing, option, line.Quantity).Cost;
            (goods, landed) = (goods + cost.Material, landed + cost.Total);
        }
        return new(goods, landed, planning.Today.AddDays(offer.LeadTimeDays + route.TransitDays + route.CustomsDays), unlisted);
    }

    /// <summary>A quote filled from the supplier's price list, to compare it with the others.</summary>
    public async Task<SupplierOffer> FromPriceList(PurchaseRequest request, int supplierId, int routeId)
    {
        var route = await Route(supplierId, routeId);
        var costing = new Costing(await planning.Load(), planning.Today);
        var offer = new SupplierOffer { SupplierId = supplierId, RouteId = routeId, Currency = "" };
        foreach (var line in request.Lines)
        {
            var part = await Part(supplierId, line.ItemId) ?? throw new RuleException("supplier_does_not_sell");
            var option = PlanningService.Option(part, route);
            var quantity = option.OrderQuantity(line.Quantity);
            var price = Landed(costing, option, quantity);
            if (offer.Currency != "" && offer.Currency != price.Currency) throw new RuleException("offer_currency");
            (offer.Currency, offer.LeadTimeDays) = (price.Currency, Math.Max(offer.LeadTimeDays, part.LeadTimeDays));
            offer.Lines.Add(new SupplierOfferLine { ItemId = line.ItemId, Quantity = quantity, UnitPrice = price.UnitPrice });
        }
        return offer;
    }

    public async Task<SupplierRoute> Route(int supplierId, int routeId) =>
        await db.Set<SupplierRoute>().SingleOrDefaultAsync(x => x.Id == routeId && x.SupplierId == supplierId) ?? throw new RuleException("route_invalid");

    private Task<SupplierPart?> Part(int supplierId, int itemId) =>
        db.SupplierParts.Include(p => p.Supplier).Include(p => p.Prices).SingleOrDefaultAsync(p => p.ItemId == itemId && p.SupplierId == supplierId);

    private async Task<SupplierPart> Unlisted(int supplierId, int itemId) => new() { ItemId = itemId, SupplierId = supplierId, Supplier = await db.Suppliers.FindAsync(supplierId), SupplierItemCode = "" };

    private static SupplyOption Quoted(SupplierPart part, SupplierRoute route, SupplierOffer offer, SupplierOfferLine line) => PlanningService.Option(part, route) with
    {
        LeadTimeDays = offer.LeadTimeDays, MinOrderQty = 0, LotSize = 0, Prices = [new PriceTier(0, line.UnitPrice, offer.Currency, DateOnly.MinValue, null)],
    };

    private static LandedCost Landed(Costing costing, SupplyOption option, decimal quantity)
    {
        try { return costing.Landed(option, quantity); }
        catch (MissingCostDataException e) { throw new RuleException("price_missing", e.Message); }
    }
}
