using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

/// <summary>Reads the database into the engine's model.</summary>
public class PlanningService(ErpDb db, TimeProvider clock)
{
    public static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Istanbul).DateTime);
    public DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, Istanbul);
    public DateTime LocalNow => Local(Now);
    public DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<Plan> Plan(Scenario? scenario = null) => Planner.Run(await Load(), Today, scenario);

    /// <param name="work">Maintenance to count instead of what is on record, for a what-if.</param>
    public async Task<PlanningData> Load(IReadOnlyList<ExpectedWork>? work = null)
    {
        var downtime = (work ?? await MaintenanceWork.Load(db, Today)).Select(w => w.Downtime).ToLookup(d => d.LineId);
        var holidays = await db.Holidays.Select(h => h.Date).ToHashSetAsync();
        var saturdays = await db.WorkingSaturdays.Select(s => s.Date).ToHashSetAsync();
        var parts = await db.SupplierParts.AsNoTracking().Where(p => p.Preferred).Include(p => p.Supplier!.Routes).Include(p => p.Prices).ToListAsync();
        var settings = await db.Settings.AsNoTracking().SingleAsync();
        var versions = await db.BomVersions.AsNoTracking().Include(v => v.Lines).ToListAsync();
        var used = versions.ToDictionary(v => v.Id);
        var outside = (await db.Subcontracts.AsNoTracking().Where(s => s.ClosedOn == null && s.CancelledOn == null).ToListAsync()).ToLookup(s => s.JobStepId);
        return new PlanningData(
            await db.Items.AsNoTracking().OrderBy(i => i.Id).Select(i => new Item(i.Id, i.Code, i.Name, i.NameEn, i.Type, i.StockUnit, i.WholeUnits,
                i.PurchaseUnit, i.PurchaseToStock, i.WeightKg, i.InboundDays, i.JobLotSize, i.SafetyStock)).ToListAsync(),
            BomService.Lines(versions),
            await db.RoutingSteps.Select(r => new RoutingStep(r.ItemId, r.Sequence, r.Name, r.WorkCenterId, r.SetupHours, r.RunHoursPerUnit, r.SubcontractPriceTry, r.SubcontractDays)).ToListAsync(),
            (await db.WorkCenters.AsNoTracking().Include(w => w.Lines.Where(l => l.Active)).ThenInclude(l => l.Shifts).ThenInclude(s => s.Shift).Include(w => w.Lines.Where(l => l.Active)).ThenInclude(l => l.Days)
                .AsSplitQuery().OrderBy(w => w.Id).ToListAsync()).Select(w => new WorkCenter(w.Id, w.Code, w.Name,
                    w.Lines.Where(l => l.HoursPerDay > 0).OrderBy(l => l.Code).Select(l => new Line(l.Id, l.Code, l.HoursPerDay,
                        Downtime.Block(l.Days.ToDictionary(d => d.Date, d => d.Hours), l.HoursPerDay, holidays, saturdays, downtime[l.Id]))).ToList())).ToList(),
            await Rates(),
            parts.ToDictionary(p => p.ItemId, p => Option(p, p.Supplier!.Routes.Single(r => r.Id == p.PreferredRouteId))),
            await db.ExchangeRates.Select(r => new ExchangeRate(r.Currency, r.RateToTry, r.ValidFrom, r.ValidTo)).ToListAsync(),
            await StockAndHold(),
            await db.Shipments.Where(s => s.ArrivedOn == null && s.CancelledOn == null).Select(s => new OpenShipment(s.Id, s.Reference, s.Line!.ItemId, s.Quantity - s.ReceivedQuantity, s.Eta, s.CustomsDays, s.ExtraCostTry)).ToListAsync(),
            (await db.Jobs.AsNoTracking().Where(j => j.Status == JobStatus.Released).Include(j => j.Steps).ToListAsync()).Select(j => Open(j, j.BomVersionId is { } v ? used[v] : null, outside, new WorkCalendar(holidays, saturdays))).ToList(),
            await db.Orders.Where(o => o.DeliveredOn == null && o.CancelledOn == null).Select(o => new OrderDemand(o.Id, o.Number, o.Customer!.Name, o.ItemId, o.Quantity - o.DeliveredQuantity, o.UnitPrice, o.Currency,
                o.RequestedDate, o.PromisedDate, o.DeliveryDays, o.PenaltyPctPerDay, o.PenaltyCapPct,
                // The charges are for the whole order. What is still to be shipped carries its share.
                new DeliveryCharges(o.Terms, o.Currency, o.OriginCharges * (o.Quantity - o.DeliveredQuantity) / o.Quantity, o.Freight * (o.Quantity - o.DeliveredQuantity) / o.Quantity,
                    o.Insurance * (o.Quantity - o.DeliveredQuantity) / o.Quantity, o.ImportDutyPct, o.ImportFees * (o.Quantity - o.DeliveredQuantity) / o.Quantity))).ToListAsync(),
            holidays, saturdays,
            settings.OverheadPct) { Forecast = await Forecast(), ForecastLeadDays = settings.ForecastLeadDays, OverheadRates = await OverheadRates() };
    }

    private async Task<List<ForecastDemand>> Forecast()
    {
        var month = new DateOnly(Today.Year, Today.Month, 1);
        var rows = await db.Forecasts.Where(f => f.Month >= month).Select(f => new ForecastMonth(f.ItemId, f.Month, f.Quantity)).ToListAsync();
        if (rows.Count == 0) return [];
        var whole = await db.Items.Where(i => i.WholeUnits).Select(i => i.Id).ToHashSetAsync();
        return Forecasting.Left(rows, await Ordered(month), Today, whole);
    }

    /// <summary>Quantity ordered for each product and month, by the date the customer asked for. Shipped orders count too.</summary>
    public async Task<Dictionary<(int ItemId, DateOnly Month), decimal>> Ordered(DateOnly from) =>
        (await db.Orders.Where(o => o.CancelledOn == null && o.RequestedDate >= from).GroupBy(o => new { o.ItemId, o.RequestedDate.Year, o.RequestedDate.Month }).Select(g => new { g.Key, Quantity = g.Sum(o => o.Quantity) }).ToListAsync())
            .ToDictionary(x => (x.Key.ItemId, new DateOnly(x.Key.Year, x.Key.Month, 1)), x => x.Quantity);

    private OpenJob Open(Job j, BomVersion? version, ILookup<int, SubcontractOrder> outside, WorkCalendar calendar)
    {
        // Pieces that are already at a subcontractor come back on the agreed day, however long the step normally takes.
        int Days(JobStep s) => outside[s.Id].Select(x => (DateOnly?)x.DueOn).Max() is { } due ? Enumerable.Range(0, Math.Max(1, due.DayNumber - Today.DayNumber + 1)).Count(d => calendar.IsWorkingDay(Today.AddDays(d))) : s.SubcontractDays;
        var steps = j.Steps.OrderBy(s => s.Sequence).ToList();
        var lines = new Dictionary<int, int>();
        foreach (var s in steps.Where(s => s.DoneOn is null))
            if (s is { WorkCenterId: { } center, LineId: { } line }) lines.TryAdd(center, line);
        return new OpenJob(j.Id, j.Number, j.ItemId, steps.LastOrDefault(s => s.DoneOn != null)?.GoodQuantity ?? j.Quantity, j.PlannedStart, lines,
            steps.Where(s => s.DoneOn is null).Select(s => new RoutingStep(j.ItemId, s.Sequence, s.Name, s.WorkCenterId, s.SetupHours, s.RunHoursPerUnit, s.SubcontractPriceTry, Days(s))).ToList(), j.PartsTaken,
            version?.Lines.OrderBy(l => l.Id).Select(l => BomService.Line(l, j.ItemId, DateOnly.MinValue, null)).ToList(), j.Rank, Orders(j.MadeFor));
    }

    /// <summary>The order numbers in what a person typed, such as "SO-1001, SO-1002".</summary>
    public static List<string> Orders(string madeFor) => [.. madeFor.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    public Task<List<WorkCenterRate>> Rates() =>
        db.WorkCenterRates.Select(r => new WorkCenterRate(r.WorkCenterId, r.LabourPerHourTry, r.MachinePerHourTry, r.ValidFrom, r.ValidTo)).ToListAsync();

    /// <summary>Finance approves them for a department; the engine asks for them by work centre.</summary>
    public Task<List<OverheadRate>> OverheadRates() =>
        db.OverheadRates.SelectMany(r => db.WorkCenters.Where(w => w.DepartmentId == r.DepartmentId), (r, w) => new OverheadRate(w.Id, r.PerHourTry, r.ValidFrom, r.ValidTo)).ToListAsync();

    public static SupplyOption Option(SupplierPart p, SupplierRoute r) => new(
        p.ItemId, p.Id, r.Id, p.Supplier!.Code, p.Supplier.Name, r.Mode, p.LeadTimeDays, r.TransitDays, r.CustomsDays, p.MinOrderQty, p.LotSize,
        r.Terms, r.OriginCharges, r.FreightPerKg, r.Currency, r.InsurancePct, r.ForwardingFee, r.CustomsFeeTry, p.DutyPct, p.ImportVatPct,
        p.Prices.Select(x => new PriceTier(x.MinQuantity, x.Price, x.Currency, x.ValidFrom, x.ValidTo)).ToList());

    /// <summary>The plan counts goods that wait for a quality check, or it would buy them twice. Customer returns are not counted, because many fail.</summary>
    private async Task<Dictionary<int, decimal>> StockAndHold()
    {
        var stock = await db.StockMovements.GroupBy(m => m.ItemId).Select(g => new { g.Key, Quantity = g.Sum(m => m.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Quantity);
        foreach (var x in await db.Inspections.Where(i => i.DoneOn == null && i.Source != InspectionSource.Return).GroupBy(i => i.ItemId).Select(g => new { g.Key, Quantity = g.Sum(i => i.Quantity) }).ToListAsync())
            stock[x.Key] = stock.GetValueOrDefault(x.Key) + x.Quantity;
        return stock;
    }

    /// <summary>What can be used now, without goods on hold.</summary>
    public async Task<decimal> StockOf(int itemId) => await db.StockMovements.Where(m => m.ItemId == itemId).SumAsync(m => m.Quantity);
}
