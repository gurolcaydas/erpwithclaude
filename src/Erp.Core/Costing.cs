namespace Erp.Core;

/// <summary>Amounts in TRY.</summary>
/// <param name="Freight">Transport and insurance.</param>
/// <param name="Fees">Forwarding and customs clearance.</param>
public sealed record CostBreakdown(
    decimal Material, decimal Freight, decimal Duty, decimal Fees, decimal Labour, decimal Machine, decimal Subcontract, decimal Overhead)
{
    public static readonly CostBreakdown Zero = new(0, 0, 0, 0, 0, 0, 0, 0);
    public decimal Total => Material + Freight + Duty + Fees + Labour + Machine + Subcontract + Overhead;

    public static CostBreakdown operator +(CostBreakdown a, CostBreakdown b) => new(
        a.Material + b.Material, a.Freight + b.Freight, a.Duty + b.Duty, a.Fees + b.Fees, a.Labour + b.Labour,
        a.Machine + b.Machine, a.Subcontract + b.Subcontract, a.Overhead + b.Overhead);

    public static CostBreakdown operator *(CostBreakdown a, decimal f) => new(
        a.Material * f, a.Freight * f, a.Duty * f, a.Fees * f, a.Labour * f, a.Machine * f, a.Subcontract * f, a.Overhead * f);
}

/// <summary>What one purchase costs at our door.</summary>
/// <param name="UnitPrice">For one purchase unit, in <paramref name="Currency"/>.</param>
/// <param name="ImportVat">KDV to pay at customs. Not part of the cost, because it is reclaimed.</param>
public sealed record LandedCost(decimal UnitPrice, string Currency, CostBreakdown Cost, decimal ImportVat);

/// <summary>One line of an exploded, costed BOM. Quantity and cost are for the whole quantity asked for; cost is null when it was not calculated.</summary>
public sealed record BomNode(
    int? BomLineId, int ItemId, string Code, string Name, string NameEn, ItemType Type, string Unit,
    decimal QuantityPerParent, decimal ScrapPct, decimal Quantity, CostBreakdown? Cost, IReadOnlyList<BomNode> Components);

public sealed class MissingCostDataException(string message) : Exception(message);

/// <summary>Rolls cost up through every BOM level using the prices, wages and rates valid on one date.</summary>
public sealed class Costing(PlanningData data, DateOnly date, decimal exchangeRateChangePct = 0)
{
    private readonly Bom _bom = new(data.BomLines, date);
    private readonly Dictionary<int, Item> _items = data.Items.ToDictionary(i => i.Id);
    private readonly ILookup<int, RoutingStep> _routing = data.RoutingSteps.OrderBy(s => s.Sequence).ToLookup(s => s.ItemId);

    /// <summary>Setup time is spread over <paramref name="quantity"/>, so small orders cost more per piece.</summary>
    public BomNode Explode(int itemId, decimal quantity) => Explode(_items[itemId], quantity, null);

    public CostBreakdown Cost(int itemId, decimal quantity) => Explode(itemId, quantity).Cost!;

    /// <summary>The same tree without any prices, for people who may not see cost or when a price is missing.</summary>
    public static BomNode Structure(PlanningData data, DateOnly date, int itemId, decimal quantity)
    {
        var bom = new Bom(data.BomLines, date);
        var items = data.Items.ToDictionary(i => i.Id);
        BomNode Walk(Item item, decimal qty, BomLine? line) => new(line?.Id, item.Id, item.Code, item.Name, item.NameEn, item.Type, item.StockUnit,
            line?.Quantity ?? 1, line?.ScrapPct ?? 0, qty, null,
            item.Type == ItemType.Buy ? [] : bom.Components(item.Id).Select(l => Walk(items[l.ComponentId], qty * l.Quantity * (1 + l.ScrapPct / 100), l)).ToList());
        return Walk(items[itemId], quantity, null);
    }

    public decimal ToTry(decimal amount, string currency)
    {
        if (currency == "TRY") return amount;
        var rate = data.ExchangeRates.Where(r => r.Currency == currency && Validity.Covers(r.ValidFrom, r.ValidTo, date))
            .MaxBy(r => r.ValidFrom) ?? throw new MissingCostDataException($"No {currency} exchange rate valid on {date:yyyy-MM-dd}");
        return amount * rate.RateToTry * (1 + exchangeRateChangePct / 100);
    }

    private BomNode Explode(Item item, decimal quantity, BomLine? line)
    {
        var components = new List<BomNode>();
        CostBreakdown cost;
        if (item.Type == ItemType.Buy)
        {
            cost = PurchaseCost(item, quantity);
        }
        else
        {
            cost = ConversionCost(item, quantity);
            foreach (var l in _bom.Components(item.Id))
            {
                var child = Explode(_items[l.ComponentId], quantity * l.Quantity * (1 + l.ScrapPct / 100), l);
                components.Add(child);
                cost += child.Cost!;
            }
        }
        return new BomNode(line?.Id, item.Id, item.Code, item.Name, item.NameEn, item.Type, item.StockUnit,
            line?.Quantity ?? 1, line?.ScrapPct ?? 0, quantity, cost, components);
    }

    /// <summary>
    /// Fees are per shipment, so they are spread over the quantity that would really be ordered,
    /// including minimum and lot quantities. The price tier follows from the same quantity.
    /// </summary>
    private CostBreakdown PurchaseCost(Item item, decimal quantity)
    {
        if (quantity == 0) return CostBreakdown.Zero;
        if (!data.Supply.TryGetValue(item.Id, out var option)) throw new MissingCostDataException($"No supplier for {item.Code}");
        var ordered = option.OrderQuantity(quantity);
        return Landed(option, ordered).Cost * (quantity / ordered);
    }

    /// <summary>The line of the price list that applies to an order of this many purchase units.</summary>
    public static PriceTier? Tier(SupplyOption option, decimal purchaseQuantity, DateOnly date) =>
        option.Prices.Where(p => Validity.Covers(p.ValidFrom, p.ValidTo, date) && p.MinQuantity <= purchaseQuantity).OrderByDescending(p => p.MinQuantity).ThenByDescending(p => p.ValidFrom).FirstOrDefault();

    public LandedCost Landed(SupplyOption option, decimal quantity)
    {
        var item = _items[option.ItemId];
        var purchaseQuantity = quantity / item.PurchaseToStock;
        var price = Tier(option, purchaseQuantity, date)
            ?? throw new MissingCostDataException($"No price for {item.Code} from {option.SupplierCode} valid on {date:yyyy-MM-dd}");
        var goods = ToTry(purchaseQuantity * price.Price, price.Currency);
        decimal freight = 0, duty = 0, fees = 0;
        if (!option.Terms.SellerPaysOrigin()) freight += ToTry(option.OriginCharges, option.FreightCurrency);
        if (!option.Terms.SellerPaysFreight())
        {
            freight += ToTry(quantity * item.WeightKg * option.FreightPerKg, option.FreightCurrency);
            fees += ToTry(option.ForwardingFee, option.FreightCurrency);
        }
        if (!option.Terms.SellerPaysInsurance()) freight += goods * option.InsurancePct / 100;
        if (!option.Terms.SellerPaysImport())
        {
            duty = (goods + freight) * option.DutyPct / 100;
            fees += option.CustomsFeeTry;
        }
        var cost = CostBreakdown.Zero with { Material = goods, Freight = freight, Duty = duty, Fees = fees };
        return new LandedCost(price.Price, price.Currency, cost, cost.Total * option.ImportVatPct / 100);
    }

    public SellingCost Selling(DeliveryCharges d, decimal goodsValueTry)
    {
        decimal If(bool wePay, decimal amount) => wePay ? ToTry(amount, d.Currency) : 0;
        return new SellingCost(
            If(d.Terms.SellerPaysOrigin(), d.Origin), If(d.Terms.SellerPaysFreight(), d.Freight), If(d.Terms.SellerPaysInsurance(), d.Insurance),
            d.Terms.SellerPaysImport() ? goodsValueTry * d.ImportDutyPct / 100 : 0, If(d.Terms.SellerPaysImport(), d.ImportFees));
    }

    private CostBreakdown ConversionCost(Item item, decimal quantity)
    {
        var cost = CostBreakdown.Zero;
        foreach (var step in _routing[item.Id])
        {
            if (step.WorkCenterId is not { } wc)
            {
                cost += CostBreakdown.Zero with { Subcontract = step.SubcontractPriceTry * quantity };
                continue;
            }
            cost += Work(wc, step.SetupHours + step.RunHoursPerUnit * quantity) ?? throw new MissingCostDataException($"No hourly rate for step '{step.Name}' of {item.Code} valid on {date:yyyy-MM-dd}");
        }
        return cost;
    }

    /// <summary>Labour, machine and overhead of some hours at a work centre. Null when it has no hourly rate on that day.</summary>
    public CostBreakdown? Work(int workCenter, decimal hours)
    {
        if (data.WorkCenterRates.Where(r => r.WorkCenterId == workCenter && Validity.Covers(r.ValidFrom, r.ValidTo, date)).MaxBy(r => r.ValidFrom) is not { } rate) return null;
        var (labour, machine) = (hours * rate.LabourPerHourTry, hours * rate.MachinePerHourTry);
        return CostBreakdown.Zero with { Labour = labour, Machine = machine, Overhead = OverheadRate.Charge(data.OverheadRates, data.OverheadPct, workCenter, date, hours, labour + machine) };
    }
}
