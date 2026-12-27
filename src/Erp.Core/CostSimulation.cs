namespace Erp.Core;

/// <summary>A price we were told but did not enter in the price list. It replaces every quantity step of the list.</summary>
/// <param name="Price">For one purchase unit.</param>
public sealed record AssumedPrice(decimal Price, string Currency);

/// <summary>What could be different from today. Nothing here is saved.</summary>
/// <param name="Rates">New exchange rates to TRY, by currency.</param>
/// <param name="Supply">Another supplier or route for an item.</param>
/// <param name="Prices">New purchase prices, by item. The general material change does not touch them.</param>
/// <param name="MaterialPct">Change of all other purchase prices.</param>
/// <param name="FreightPct">Change of freight, origin charges and forwarding fees on purchases.</param>
/// <param name="LabourPct">Change of the labour part of the hourly rates. Overhead follows only where it is a percentage and not an hourly rate.</param>
/// <param name="OverheadChangePct">Change of overhead, by the hour or as a percentage.</param>
public sealed record CostAssumptions(
    IReadOnlyDictionary<string, decimal> Rates, IReadOnlyDictionary<int, SupplyOption> Supply, IReadOnlyDictionary<int, AssumedPrice> Prices,
    decimal MaterialPct = 0, decimal FreightPct = 0, decimal LabourPct = 0, decimal SubcontractPct = 0, decimal OverheadChangePct = 0)
{
    /// <summary>The same factory under these assumptions, so that every cost is worked out by the usual rules.</summary>
    public PlanningData Apply(PlanningData data)
    {
        static decimal Up(decimal amount, decimal pct) => amount * (1 + pct / 100);
        var supply = data.Supply.ToDictionary();
        foreach (var (item, option) in Supply) supply[item] = option;
        // A new part may have a price before it has a supplier. Then the price is taken as delivered to our door.
        foreach (var item in Prices.Keys.Where(i => !supply.ContainsKey(i)))
            supply[item] = new SupplyOption(item, 0, 0, "", "", TransportMode.Road, 0, 0, 0, 0, 0, Incoterm.DDP, 0, 0, "TRY", 0, 0, 0, 0, 0, []);
        return data with
        {
            ExchangeRates = [.. data.ExchangeRates.Where(r => !Rates.ContainsKey(r.Currency)), .. Rates.Select(r => new ExchangeRate(r.Key, r.Value, DateOnly.MinValue, null))],
            Supply = supply.ToDictionary(s => s.Key, s => s.Value with
            {
                OriginCharges = Up(s.Value.OriginCharges, FreightPct), FreightPerKg = Up(s.Value.FreightPerKg, FreightPct), ForwardingFee = Up(s.Value.ForwardingFee, FreightPct),
                Prices = Prices.TryGetValue(s.Key, out var p) ? [new PriceTier(0, p.Price, p.Currency, DateOnly.MinValue, null)] : s.Value.Prices.Select(x => x with { Price = Up(x.Price, MaterialPct) }).ToList(),
            }),
            WorkCenterRates = data.WorkCenterRates.Select(r => r with { LabourPerHourTry = Up(r.LabourPerHourTry, LabourPct) }).ToList(),
            OverheadRates = data.OverheadRates.Select(r => r with { PerHourTry = Up(r.PerHourTry, OverheadChangePct) }).ToList(), OverheadPct = Up(data.OverheadPct, OverheadChangePct),
            RoutingSteps = data.RoutingSteps.Select(s => s with { SubcontractPriceTry = Up(s.SubcontractPriceTry, SubcontractPct) }).ToList(),
        };
    }
}
