using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

/// <summary>Reads the database into the engine's model.</summary>
public class PlanningService(ErpDb db, TimeProvider clock)
{
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Istanbul).DateTime);
    public DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<Plan> Plan(Scenario? scenario = null) => Planner.Run(await Load(), Today, scenario);

    public async Task<PlanningData> Load()
    {
        var parts = await db.SupplierParts.AsNoTracking().Where(p => p.Preferred).Include(p => p.Supplier!.Routes).Include(p => p.Prices).ToListAsync();
        var overhead = await db.Settings.Select(s => s.OverheadPct).SingleAsync();
        return new PlanningData(
            await db.Items.AsNoTracking().OrderBy(i => i.Id).Select(i => new Item(i.Id, i.Code, i.Name, i.NameEn, i.Type, i.StockUnit, i.WholeUnits,
                i.PurchaseUnit, i.PurchaseToStock, i.WeightKg, i.InboundDays, i.JobLotSize, i.SafetyStock)).ToListAsync(),
            await db.BomLines.Select(b => new BomLine(b.Id, b.ParentId, b.ComponentId, b.Quantity, b.ScrapPct, b.ValidFrom, b.ValidTo)).ToListAsync(),
            await db.RoutingSteps.Select(r => new RoutingStep(r.ItemId, r.Sequence, r.Name, r.WorkCenterId, r.SetupHours, r.RunHoursPerUnit, r.SubcontractPriceTry, r.SubcontractDays)).ToListAsync(),
            await db.WorkCenters.OrderBy(w => w.Id).Select(w => new WorkCenter(w.Id, w.Code, w.Name, w.HoursPerDay)).ToListAsync(),
            await Rates(),
            parts.ToDictionary(p => p.ItemId, p => Option(p, p.Supplier!.Routes.Single(r => r.Id == p.PreferredRouteId))),
            await db.ExchangeRates.Select(r => new ExchangeRate(r.Currency, r.RateToTry, r.ValidFrom, r.ValidTo)).ToListAsync(),
            await db.StockMovements.GroupBy(m => m.ItemId).Select(g => new { g.Key, Quantity = g.Sum(m => m.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Quantity),
            await db.Shipments.Where(s => s.ArrivedOn == null).Select(s => new OpenShipment(s.Id, s.Reference, s.Line!.ItemId, s.Quantity - s.ReceivedQuantity, s.Eta, s.CustomsDays, s.ExtraCostTry)).ToListAsync(),
            await db.Jobs.Where(j => j.Status == JobStatus.Released).Select(j => new OpenJob(j.Id, j.Number, j.ItemId, j.Quantity, j.PlannedStart)).ToListAsync(),
            await db.Orders.Where(o => o.DeliveredOn == null).Select(o => new OrderDemand(o.Id, o.Number, o.Customer, o.ItemId, o.Quantity, o.UnitPrice, o.Currency,
                o.RequestedDate, o.PromisedDate, o.DeliveryDays, o.PenaltyPctPerDay, o.PenaltyCapPct,
                new DeliveryCharges(o.Terms, o.Currency, o.OriginCharges, o.Freight, o.Insurance, o.ImportDutyPct, o.ImportFees))).ToListAsync(),
            await db.Holidays.Select(h => h.Date).ToHashSetAsync(),
            await db.WorkingSaturdays.Select(s => s.Date).ToHashSetAsync(),
            overhead);
    }

    public Task<List<WorkCenterRate>> Rates() =>
        db.WorkCenterRates.Select(r => new WorkCenterRate(r.WorkCenterId, r.LabourPerHourTry, r.MachinePerHourTry, r.ValidFrom, r.ValidTo)).ToListAsync();

    public static SupplyOption Option(SupplierPart p, SupplierRoute r) => new(
        p.ItemId, p.Id, r.Id, p.Supplier!.Code, p.Supplier.Name, r.Mode, p.LeadTimeDays, r.TransitDays, r.CustomsDays, p.MinOrderQty, p.LotSize,
        r.Terms, r.OriginCharges, r.FreightPerKg, r.Currency, r.InsurancePct, r.ForwardingFee, r.CustomsFeeTry, p.DutyPct, p.ImportVatPct,
        p.Prices.Select(x => new PriceTier(x.MinQuantity, x.Price, x.Currency, x.ValidFrom, x.ValidTo)).ToList());

    public async Task<decimal> StockOf(int itemId) => await db.StockMovements.Where(m => m.ItemId == itemId).SumAsync(m => m.Quantity);
}
