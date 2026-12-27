using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

/// <summary>How the factory has done in the last months, and where it stands today. Everything is counted from the records, nothing is stored.</summary>
public static class ReportEndpoints
{
    public static void MapReports(this IEndpointRouteBuilder app)
    {
        app.MapGet("/reports", async (int months, ErpDb db, PlanningService planning, MoneyService money, ClaimsPrincipal user) =>
        {
            if (months is < 1 or > 24) throw new RuleException("quantity_invalid");
            var today = planning.Today;
            var from = new DateOnly(today.Year, today.Month, 1).AddMonths(1 - months);
            var rates = await db.ExchangeRates.AsNoTracking().ToListAsync();
            decimal Try(decimal amount, string currency, DateOnly on) => currency == "TRY" ? amount
                : amount * (rates.Where(r => r.Currency == currency && r.ValidFrom <= on).OrderByDescending(r => r.ValidFrom).FirstOrDefault()?.RateToTry ?? 0);

            // Delivered on time means at the customer by the promised day, so the days on the road count too.
            // An order shipped in parts counts once for each part. Orders from before despatch notes were kept count as one delivery.
            var since = TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), PlanningService.Istanbul);
            var delivered = (await db.Despatches.AsNoTracking().Include(d => d.Order!.Customer).Where(d => d.Status != EDocumentStatus.Cancelled && d.IssuedAt >= since).ToListAsync())
                .Select(d => (Order: d.Order!, d.Quantity, On: DateOnly.FromDateTime(planning.Local(d.IssuedAt))))
                .Concat((await db.Orders.AsNoTracking().Include(o => o.Customer).Where(o => o.DeliveredOn >= from && !db.Despatches.Any(d => d.OrderId == o.Id && d.Status != EDocumentStatus.Cancelled)).ToListAsync()).Select(o => (Order: o, o.Quantity, On: o.DeliveredOn!.Value)))
                .Select(d => (d.Order, d.Quantity, d.On, Sales: Try(d.Quantity * d.Order.UnitPrice, d.Order.Currency, d.On), OnTime: d.On.AddDays(d.Order.DeliveryDays) <= d.Order.PromisedDate)).ToList();
            var returned = await db.Returns.Where(r => r.Date >= from).SumAsync(r => r.Quantity);

            var shipments = await db.Shipments.AsNoTrackingWithIdentityResolution().Include(s => s.Line!.PurchaseOrder!.Supplier).Include(s => s.Line!.Item).Where(s => s.ArrivedOn >= from).ToListAsync();
            var checks = await db.Inspections.AsNoTracking().Where(i => i.DoneOn >= from).ToListAsync();
            var supplierOf = await db.Set<PurchaseOrderLine>().Select(l => new { l.Id, l.PurchaseOrder!.SupplierId }).ToDictionaryAsync(l => l.Id, l => l.SupplierId);
            var prices = user.Can(Permission.ViewPurchasePrices);

            var jobs = await db.Jobs.AsNoTracking().Include(j => j.Steps).Include(j => j.Times).AsSplitQuery().Where(j => j.CompletedOn >= from).ToListAsync();
            var plannedHours = jobs.SelectMany(j => j.Steps.Where(s => s.WorkCenterId is not null).Select(s => (Center: s.WorkCenterId!.Value, Hours: s.SetupHours + s.RunHoursPerUnit * j.Quantity))).GroupBy(x => x.Center).ToDictionary(g => g.Key, g => g.Sum(x => x.Hours));
            var workedHours = jobs.SelectMany(j => j.Times).GroupBy(t => t.WorkCenterId).ToDictionary(g => g.Key, g => g.Sum(t => t.Hours));

            var data = await planning.Load();
            var plan = Planner.Run(data, today);
            var book = user.Can(Permission.ManageMoney) ? (await money.Load()).Documents.Where(d => d.DaysLate > 0).ToList() : null;
            return new
            {
                From = from, To = today,
                Now = new
                {
                    OpenOrders = plan.Orders.Count, LateOrders = plan.Orders.Count(o => o.DaysLate > 0), OrderBookTry = plan.Orders.Sum(o => o.RevenueTry ?? 0), MarginTry = plan.Orders.Sum(o => o.MarginTry ?? 0),
                    // An order without a cost would make the margin look better than it is.
                    MarginMissing = plan.Orders.Where(o => o.MarginTry is null).Select(o => o.Number),
                    StockValueTry = prices ? PlanEndpoints.StockValue(data, today) : (decimal?)null,
                    OnHold = await db.Inspections.CountAsync(i => i.DoneOn == null),
                    CustomersOverdueTry = book?.Where(d => d.CustomerId is not null).Sum(d => Try(d.Open, d.Currency, today)), SuppliersOverdueTry = book?.Where(d => d.SupplierId is not null).Sum(d => Try(d.Open, d.Currency, today)),
                },
                Months = Enumerable.Range(0, months).Select(n => from.AddMonths(n)).Select(m =>
                {
                    var own = delivered.Where(d => d.On.Year == m.Year && d.On.Month == m.Month).ToList();
                    return new { Month = m, SalesTry = own.Sum(d => d.Sales), Deliveries = own.Count, OnTime = own.Count(d => d.OnTime) };
                }),
                Customers = delivered.GroupBy(d => (d.Order.CustomerId, d.Order.Customer!.Name)).Select(g => new { Id = g.Key.CustomerId, g.Key.Name, SalesTry = g.Sum(d => d.Sales), Deliveries = g.Count(), OnTime = g.Count(d => d.OnTime) }).OrderByDescending(x => x.SalesTry),
                Products = delivered.GroupBy(d => d.Order.ItemId).Select(g => new { ItemId = g.Key, SalesTry = g.Sum(d => d.Sales), Quantity = g.Sum(d => d.Quantity) }).OrderByDescending(x => x.SalesTry),
                Suppliers = shipments.GroupBy(s => s.Line!.PurchaseOrder!.Supplier!).Select(g => new
                {
                    g.Key.Name, Shipments = g.Count(), OnTime = g.Count(s => s.ArrivedOn <= s.ConfirmedEta), AverageDaysLate = Math.Round(g.Average(s => (decimal)Math.Max(0, s.ArrivedOn!.Value.DayNumber - s.ConfirmedEta.DayNumber)), 1),
                    Checked = checks.Where(i => i.PurchaseOrderLineId is { } l && supplierOf[l] == g.Key.Id).Sum(i => i.Quantity), Rejected = checks.Where(i => i.PurchaseOrderLineId is { } l && supplierOf[l] == g.Key.Id).Sum(i => i.Rejected),
                    BoughtTry = prices ? g.Sum(s => Try(s.ReceivedQuantity / s.Line!.Item!.PurchaseToStock * s.Line.UnitPrice, s.Line.Currency, s.ArrivedOn!.Value)) : (decimal?)null,
                }).OrderByDescending(x => x.BoughtTry ?? x.Shipments),
                Quality = checks.GroupBy(i => (i.ItemId, i.Source)).Select(g => new { g.Key.ItemId, g.Key.Source, Checked = g.Sum(i => i.Quantity), Rejected = g.Sum(i => i.Rejected) }).OrderByDescending(x => x.Rejected / x.Checked),
                Returns = new { Quantity = returned, Delivered = delivered.Sum(d => d.Quantity) },
                Production = new { Jobs = jobs.Count, OnTime = jobs.Count(j => j.CompletedOn <= j.PlannedFinish), Started = jobs.Sum(j => j.Quantity), Good = jobs.Sum(j => j.CompletedQuantity) },
                Hours = plannedHours.Keys.Union(workedHours.Keys).Order().Select(c => new { WorkCenterId = c, Planned = plannedHours.GetValueOrDefault(c), Worked = workedHours.GetValueOrDefault(c) }),
            };
        }).Requires(Permission.ViewCosts);
    }
}
