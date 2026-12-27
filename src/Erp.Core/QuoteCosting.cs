namespace Erp.Core;

/// <param name="UnitPrice">In the currency of the quote.</param>
public sealed record QuoteItem(int ItemId, decimal Quantity, decimal UnitPrice);

/// <param name="Tree">The product and its parts with their cost.</param>
/// <param name="CostTry">Product cost and this line's share of the delivery charges, without destination duty.</param>
/// <param name="UnitCost">In the currency of the quote, like <paramref name="SuggestedPrice"/>.</param>
/// <param name="SuggestedPrice">The lowest price that reaches the target margin.</param>
/// <param name="ProfitTry">What is left of the revenue after cost and destination duty.</param>
public sealed record QuoteLineCost(BomNode Tree, decimal CostTry, decimal RevenueTry, decimal ProfitTry, decimal UnitCost, decimal SuggestedPrice)
{
    public decimal? MarginPct => RevenueTry == 0 ? null : ProfitTry / RevenueTry * 100;
}

public static class QuoteCosting
{
    /// <summary>Destination duty is a share of the price, so together with the margin it must leave something for the cost.</summary>
    public static bool Reachable(DeliveryCharges d, decimal targetMarginPct) => 1 - targetMarginPct / 100 - Duty(d) > 0;

    /// <summary>Costs each line on its own. The delivery charges are shared by cost.</summary>
    public static IReadOnlyList<QuoteLineCost> Price(Costing costing, IReadOnlyList<QuoteItem> lines, DeliveryCharges d, decimal targetMarginPct)
    {
        var rate = costing.ToTry(1, d.Currency);
        var trees = lines.Select(l => costing.Explode(l.ItemId, l.Quantity)).ToList();
        var total = trees.Sum(t => t.Cost!.Total);
        var charges = costing.Selling(d with { ImportDutyPct = 0 }, 0).Total;
        var duty = Duty(d);
        return lines.Select((l, i) =>
        {
            var own = trees[i].Cost!.Total;
            var cost = own + (total == 0 ? 0 : charges * own / total);
            var revenue = l.Quantity * l.UnitPrice * rate;
            return new QuoteLineCost(trees[i], cost, revenue, revenue * (1 - duty) - cost, Math.Round(cost / l.Quantity / rate, 2),
                Math.Ceiling(cost / (1 - targetMarginPct / 100 - duty) / l.Quantity / rate * 100) / 100);
        }).ToList();
    }

    private static decimal Duty(DeliveryCharges d) => d.Terms.SellerPaysImport() ? d.ImportDutyPct / 100 : 0;
}
