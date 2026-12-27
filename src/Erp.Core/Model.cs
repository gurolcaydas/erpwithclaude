namespace Erp.Core;

public enum ItemType { Make, Buy }
public enum TransportMode { Road, Sea, Air }

/// <summary>Everything the engine needs, read once so that a plan is computed from one consistent picture.</summary>
public sealed record PlanningData(
    IReadOnlyList<Item> Items,
    IReadOnlyList<BomLine> BomLines,
    IReadOnlyList<RoutingStep> RoutingSteps,
    IReadOnlyList<WorkCenter> WorkCenters,
    IReadOnlyList<WorkCenterRate> WorkCenterRates,
    IReadOnlyDictionary<int, SupplyOption> Supply,
    IReadOnlyList<ExchangeRate> ExchangeRates,
    IReadOnlyDictionary<int, decimal> Stock,
    IReadOnlyList<OpenShipment> Shipments,
    IReadOnlyList<OpenJob> Jobs,
    IReadOnlyList<OrderDemand> Orders,
    IReadOnlySet<DateOnly> Holidays,
    IReadOnlySet<DateOnly> WorkingSaturdays,
    decimal OverheadPct)
{
    /// <summary>What we expect to sell on top of the orders. It only makes the plan buy parts with a long lead time.</summary>
    public IReadOnlyList<ForecastDemand> Forecast { get; init; } = [];

    /// <summary>Parts that take at least this many calendar days are bought for the forecast. The others wait for a real order.</summary>
    public int ForecastLeadDays { get; init; } = 30;

    /// <summary>Overhead by the hour. A work centre without a rate is charged <see cref="OverheadPct"/> of its labour and machine cost.</summary>
    public IReadOnlyList<OverheadRate> OverheadRates { get; init; } = [];
}

/// <param name="PurchaseToStock">Stock units in one purchase unit, e.g. 1.25 metres of tube per kg.</param>
/// <param name="WeightKg">Shipping weight of one stock unit, for freight.</param>
/// <param name="InboundDays">Calendar days for goods-in and quality checks after arrival.</param>
/// <param name="JobLotSize">Made items: job quantities are rounded up to a multiple of this. Zero means no rounding.</param>
public sealed record Item(
    int Id, string Code, string Name, string NameEn, ItemType Type,
    string StockUnit, bool WholeUnits, string PurchaseUnit, decimal PurchaseToStock, decimal WeightKg,
    int InboundDays, decimal JobLotSize, decimal SafetyStock);

/// <summary>
/// One way to buy an item: a supplier, a transport route and that supplier's price list.
/// The plan uses one option per item; the others are alternatives to compare.
/// </summary>
/// <param name="LeadTimeDays">Calendar days until the goods leave the supplier.</param>
/// <param name="TransitDays">Calendar days on the way, e.g. 60 from Shanghai by sea, 5 from Istanbul by road.</param>
/// <param name="MinOrderQty">In stock units, like <paramref name="LotSize"/>.</param>
/// <param name="Terms">What the price already includes, e.g. nothing under EXW, or freight and insurance under CIF.</param>
/// <param name="OriginCharges">Pick-up and export customs for one shipment, paid by us under EXW, in <paramref name="FreightCurrency"/>.</param>
/// <param name="ForwardingFee">Forwarder's charge for one shipment, in <paramref name="FreightCurrency"/>.</param>
/// <param name="CustomsFeeTry">Customs broker and clearance charges for one shipment.</param>
/// <param name="DutyPct">Customs duty and additional duties, on goods + freight + insurance.</param>
/// <param name="ImportVatPct">Import KDV. Reclaimed later, so it is shown as cash to pay and not as cost.</param>
public sealed record SupplyOption(
    int ItemId, int SupplierPartId, int RouteId, string SupplierCode, string SupplierName, TransportMode Mode,
    int LeadTimeDays, int TransitDays, int CustomsDays, decimal MinOrderQty, decimal LotSize,
    Incoterm Terms, decimal OriginCharges, decimal FreightPerKg, string FreightCurrency, decimal InsurancePct, decimal ForwardingFee, decimal CustomsFeeTry,
    decimal DutyPct, decimal ImportVatPct, IReadOnlyList<PriceTier> Prices)
{
    public decimal OrderQuantity(decimal needed)
    {
        var quantity = Math.Max(needed, MinOrderQty);
        return LotSize > 0 ? Math.Ceiling(quantity / LotSize) * LotSize : quantity;
    }
}

/// <param name="MinQuantity">In purchase units. The highest tier reached applies.</param>
/// <param name="Price">For one purchase unit.</param>
public sealed record PriceTier(decimal MinQuantity, decimal Price, string Currency, DateOnly ValidFrom, DateOnly? ValidTo);

/// <param name="Quantity">Component stock units for one parent.</param>
/// <param name="ScrapPct">Extra material consumed, as a percentage.</param>
/// <param name="ValidTo">Exclusive. Null means still valid.</param>
public sealed record BomLine(int Id, int ParentId, int ComponentId, decimal Quantity, decimal ScrapPct, DateOnly ValidFrom, DateOnly? ValidTo);

/// <summary>An in-house step has a work centre and hours; a subcontracted (fason) step has a price and days.</summary>
public sealed record RoutingStep(
    int ItemId, int Sequence, string Name, int? WorkCenterId, decimal SetupHours, decimal RunHoursPerUnit,
    decimal SubcontractPriceTry, int SubcontractDays);

/// <summary>A kind of work, such as assembly, done on one or more production lines.</summary>
public sealed record WorkCenter(int Id, string Code, string Name, IReadOnlyList<Line> Lines);

/// <summary>One production line. A job runs on one line of each work centre it needs.</summary>
/// <param name="Exceptions">Its own calendar: hours on days that differ from the factory calendar, zero for closed.</param>
public sealed record Line(int Id, string Code, decimal HoursPerDay, IReadOnlyDictionary<DateOnly, decimal> Exceptions);

public sealed record WorkCenterRate(int WorkCenterId, decimal LabourPerHourTry, decimal MachinePerHourTry, DateOnly ValidFrom, DateOnly? ValidTo);

/// <summary>Rent, energy, office wages and the like for one hour of work, approved by finance for the department the work centre belongs to.</summary>
public sealed record OverheadRate(int WorkCenterId, decimal PerHourTry, DateOnly ValidFrom, DateOnly? ValidTo)
{
    /// <param name="conversionTry">Labour and machine cost of the same hours.</param>
    /// <param name="pct">Used where no hourly rate was approved.</param>
    public static decimal Charge(IReadOnlyList<OverheadRate> rates, decimal pct, int workCenter, DateOnly date, decimal hours, decimal conversionTry) =>
        rates.Where(r => r.WorkCenterId == workCenter && Validity.Covers(r.ValidFrom, r.ValidTo, date)).MaxBy(r => r.ValidFrom) is { } rate ? hours * rate.PerHourTry : conversionTry * pct / 100;
}

public sealed record ExchangeRate(string Currency, decimal RateToTry, DateOnly ValidFrom, DateOnly? ValidTo);

/// <param name="Quantity">Still to be received, in stock units.</param>
/// <param name="ExtraCostTry">One-off cost such as air freight, charged to the orders this shipment serves.</param>
public sealed record OpenShipment(int Id, string Reference, int ItemId, decimal Quantity, DateOnly Eta, int CustomsDays, decimal ExtraCostTry);

/// <summary>A job released to a department and not yet finished. Its components are still in stock or on order.</summary>
/// <param name="Quantity">Good pieces still in the job.</param>
/// <param name="Lines">The line chosen for a work centre. The plan chooses where nothing is given.</param>
/// <param name="StepsLeft">The sub-jobs not finished yet. Null means all steps of the product.</param>
/// <param name="PartsTaken">The parts have left the stock already.</param>
/// <param name="Rank">Jobs that start on the same day are planned in this order, lowest first.</param>
/// <param name="MadeFor">The orders it was released for. Other orders only get what these leave over.</param>
/// <param name="Components">The parts of the BOM version the job was released with. Null means the one valid when it starts.</param>
public sealed record OpenJob(int Id, string Reference, int ItemId, decimal Quantity, DateOnly PlannedStart,
    IReadOnlyDictionary<int, int>? Lines = null, IReadOnlyList<RoutingStep>? StepsLeft = null, bool PartsTaken = false,
    IReadOnlyList<BomLine>? Components = null, int Rank = 0, IReadOnlyList<string>? MadeFor = null);

/// <param name="DeliveryDays">Calendar days from our door to the customer. The dates are arrival dates.</param>
public sealed record OrderDemand(
    int Id, string Number, string Customer, int ItemId, decimal Quantity, decimal UnitPrice, string Currency,
    DateOnly RequestedDate, DateOnly PromisedDate, int DeliveryDays, decimal PenaltyPctPerDay, decimal PenaltyCapPct,
    DeliveryCharges Delivery);

/// <summary>A what-if. Nothing here is saved.</summary>
public sealed record Scenario(
    IReadOnlyDictionary<int, DateOnly>? ShipmentEta = null,
    IReadOnlyDictionary<int, decimal>? ShipmentExtraCostTry = null,
    decimal ExchangeRateChangePct = 0)
{
    public static readonly Scenario None = new();
}

public static class Validity
{
    public static bool Covers(DateOnly from, DateOnly? to, DateOnly date) => from <= date && (to is null || date < to);
}
