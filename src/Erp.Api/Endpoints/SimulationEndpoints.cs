using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

/// <param name="SupplierPartId">Another supplier, always together with <paramref name="RouteId"/>. Empty keeps the one in the plan.</param>
/// <param name="Price">A new price for one purchase unit, in <paramref name="Currency"/>. Empty keeps the price list.</param>
public record SimulatedPart(int ItemId, int? SupplierPartId, int? RouteId, decimal? Price, string? Currency);
/// <param name="Rates">TRY for one unit, by currency. Currencies left out keep today's rate.</param>
public record SimulationInput(string Currency, Incoterm Terms, decimal OriginCharges, decimal Freight, decimal Insurance, decimal ImportDutyPct, decimal ImportFees, List<QuoteLineInput> Lines, decimal TargetMarginPct,
    Dictionary<string, decimal> Rates, List<SimulatedPart> Parts, decimal MaterialPct, decimal FreightPct, decimal LabourPct, decimal SubcontractPct, decimal OverheadPct = 0);

/// <summary>What a new exchange rate, supplier or price does to cost and margin. Nothing is saved.</summary>
public static class SimulationEndpoints
{
    public static void MapSimulation(this IEndpointRouteBuilder app)
    {
        app.MapPost("/cost-simulation", async (SimulationInput r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            var data = await planning.Load();
            var items = data.Items.ToDictionary(i => i.Id);
            if (r.Lines.Count is 0 or > 100 || r.Lines.Any(l => l.Quantity <= 0 || l.UnitPrice < 0 || !items.ContainsKey(l.ItemId)) || r.TargetMarginPct is < 0 or >= 100
                || r.OriginCharges < 0 || r.Freight < 0 || r.Insurance < 0 || r.ImportDutyPct < 0 || r.ImportFees < 0) throw new RuleException("simulation_invalid");
            if (new[] { r.MaterialPct, r.FreightPct, r.LabourPct, r.SubcontractPct, r.OverheadPct }.Any(p => p is < -100 or > 1000) || r.Rates.Any(x => x.Value is <= 0 or > 1_000_000)
                || r.Parts.Any(p => p.Price is <= 0 or > 1_000_000_000) || r.Parts.DistinctBy(p => p.ItemId).Count() != r.Parts.Count) throw new RuleException("simulation_invalid");
            foreach (var currency in r.Rates.Keys.Concat(r.Parts.Where(p => p.Price is not null).Select(p => p.Currency ?? "")).Append(r.Currency).Distinct())
                if (currency != "TRY" && data.ExchangeRates.All(x => x.Currency != currency)) throw new RuleException("currency_unknown", currency);
            if (r.Rates.ContainsKey("TRY")) throw new RuleException("simulation_invalid");
            var charges = new DeliveryCharges(r.Terms, r.Currency, r.OriginCharges, r.Freight, r.Insurance, r.ImportDutyPct, r.ImportFees);
            if (!QuoteCosting.Reachable(charges, r.TargetMarginPct)) throw new RuleException("quote_margin");

            var today = planning.Today;
            var bought = r.Lines.SelectMany(l => Leaves(Costing.Structure(data, today, l.ItemId, l.Quantity))).GroupBy(n => n.ItemId).ToDictionary(g => g.Key, g => g.Sum(n => n.Quantity));
            var options = (await db.SupplierParts.AsNoTracking().Where(p => bought.Keys.Contains(p.ItemId) && (p.Supplier!.Active || p.Preferred)).Include(p => p.Supplier!.Routes).Include(p => p.Prices).ToListAsync())
                .SelectMany(p => p.Supplier!.Routes.Select(route => PlanningService.Option(p, route))).ToLookup(o => o.ItemId);

            // A part that is no longer in the products asked for has nothing to change.
            var parts = r.Parts.Where(p => bought.ContainsKey(p.ItemId)).ToList();
            var supply = parts.Where(p => p.SupplierPartId is not null).ToDictionary(p => p.ItemId, p =>
                options[p.ItemId].SingleOrDefault(o => o.SupplierPartId == p.SupplierPartId && o.RouteId == p.RouteId) ?? throw new RuleException("route_invalid"));
            var assumed = new CostAssumptions(r.Rates, supply, parts.Where(p => p.Price is not null).ToDictionary(p => p.ItemId, p => new AssumedPrice(p.Price!.Value, p.Currency!)),
                r.MaterialPct, r.FreightPct, r.LabourPct, r.SubcontractPct, r.OverheadPct).Apply(data);

            var lines = r.Lines.Select(l => new QuoteItem(l.ItemId, l.Quantity, l.UnitPrice)).ToList();
            var (before, beforeProblem) = Price(data);
            var (after, afterProblem) = Price(assumed);
            var (costBefore, costAfter) = (PartCosts(before), PartCosts(after));
            var prices = user.Can(Permission.ViewPurchasePrices);
            return new
            {
                Today = Result(before), TodayProblem = beforeProblem, Simulated = Result(after), SimulatedProblem = afterProblem,
                Parts = bought.Select(b =>
                {
                    var used = data.Supply.GetValueOrDefault(b.Key);
                    return new
                    {
                        ItemId = b.Key, Quantity = b.Value, CostBefore = costBefore?[b.Key], CostAfter = costAfter?[b.Key], items[b.Key].PurchaseUnit,
                        Options = options[b.Key].Select(o => new
                        {
                            o.SupplierPartId, o.RouteId, o.SupplierName, o.Mode, TotalDays = o.LeadTimeDays + o.TransitDays + o.CustomsDays + items[b.Key].InboundDays,
                            InPlan = o.SupplierPartId == used?.SupplierPartId && o.RouteId == used.RouteId,
                            // The step for the quantity that would be ordered for this quote.
                            ListPrice = prices ? ListPrice(o, b.Value) : null, Currency = ListPrice(o, b.Value)?.Currency,
                        }).OrderByDescending(o => o.InPlan).ThenBy(o => o.SupplierName).ToList(),
                    };
                    // Not by the simulated cost, or the rows would move while someone types.
                }).OrderByDescending(p => p.CostBefore ?? 0).ThenBy(p => items[p.ItemId].Code).ToList(),
            };

            (IReadOnlyList<QuoteLineCost>?, string?) Price(PlanningData d)
            {
                try { return (QuoteCosting.Price(new Costing(d, today), lines, charges, r.TargetMarginPct), null); }
                catch (MissingCostDataException e) { return (null, e.Message); }
            }
            PriceTier? ListPrice(SupplyOption o, decimal quantity) => Costing.Tier(o, o.OrderQuantity(quantity) / items[o.ItemId].PurchaseToStock, today);
        }).Requires(Permission.ViewCosts);
    }

    private static object? Result(IReadOnlyList<QuoteLineCost>? lines) => lines is null ? null : new
    {
        Lines = lines.Select(l => new { l.UnitCost, l.SuggestedPrice, l.MarginPct }), Cost = lines.Aggregate(CostBreakdown.Zero, (sum, l) => sum + l.Tree.Cost!), DeliveryTry = lines.Sum(l => l.CostTry - l.Tree.Cost!.Total),
        DutyTry = lines.Sum(l => l.RevenueTry - l.CostTry - l.ProfitTry), RevenueTry = lines.Sum(l => l.RevenueTry), ProfitTry = lines.Sum(l => l.ProfitTry),
        MarginPct = lines.Sum(l => l.RevenueTry) is var revenue and not 0 ? lines.Sum(l => l.ProfitTry) / revenue * 100 : (decimal?)null,
    };

    private static Dictionary<int, decimal>? PartCosts(IReadOnlyList<QuoteLineCost>? lines) =>
        lines?.SelectMany(l => Leaves(l.Tree)).GroupBy(n => n.ItemId).ToDictionary(g => g.Key, g => g.Sum(n => n.Cost!.Total));

    private static IEnumerable<BomNode> Leaves(BomNode n) => n.Type == ItemType.Buy ? [n] : n.Components.SelectMany(Leaves);
}
