using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record ForecastInput(int ItemId, List<ForecastCell> Months);
public record ForecastCell(DateOnly Month, decimal Quantity);

/// <summary>What we expect to sell. The plan buys slow parts for it before the orders are there.</summary>
public static class ForecastEndpoints
{
    private const int Months = 12, History = 6;

    public static void MapForecast(this IEndpointRouteBuilder app)
    {
        app.MapGet("/forecast", async (ErpDb db, PlanningService planning) =>
        {
            var first = new DateOnly(planning.Today.Year, planning.Today.Month, 1);
            var months = Enumerable.Range(0, Months).Select(first.AddMonths).ToList();
            var expected = (await db.Forecasts.Where(f => f.Month >= first).ToListAsync()).ToDictionary(f => (f.ItemId, f.Month), f => f.Quantity);
            var ordered = await planning.Ordered(first.AddMonths(-History));
            var items = await db.Items.Where(i => i.Active && i.Type == ItemType.Make).OrderBy(i => i.Id).Select(i => i.Id).ToListAsync();
            var sold = ordered.Keys.Select(k => k.ItemId).ToHashSet();
            return new
            {
                Months = months, LeadDays = await db.Settings.Select(s => s.ForecastLeadDays).SingleAsync(),
                Items = items.Select(id => new
                {
                    ItemId = id, Sold = sold.Contains(id) || expected.Keys.Any(k => k.ItemId == id),
                    // The last six full months, by the day the customer wanted the goods.
                    AveragePerMonth = Math.Round(Enumerable.Range(1, History).Sum(m => ordered.GetValueOrDefault((id, first.AddMonths(-m)))) / History, 1),
                    Months = months.Select(m => new { Month = m, Quantity = expected.GetValueOrDefault((id, m)), Ordered = ordered.GetValueOrDefault((id, m)) }),
                }),
            };
        });

        app.MapPut("/forecast", async (ForecastInput r, ErpDb db, PlanningService planning) =>
        {
            var item = await db.Items.FindAsync(r.ItemId) ?? throw new NotFoundException();
            var first = new DateOnly(planning.Today.Year, planning.Today.Month, 1);
            if (item.Type != ItemType.Make || r.Months.DistinctBy(m => m.Month).Count() != r.Months.Count
                || r.Months.Any(m => m.Quantity < 0 || m.Month.Day != 1 || m.Month < first || m.Month > first.AddMonths(36) || item.WholeUnits && m.Quantity % 1 != 0)) throw new RuleException("forecast_invalid");
            var old = await db.Forecasts.Where(f => f.ItemId == r.ItemId && f.Month >= first).ToListAsync();
            foreach (var m in r.Months)
            {
                var row = old.SingleOrDefault(f => f.Month == m.Month);
                if (m.Quantity == 0) { if (row is not null) db.Remove(row); }
                else if (row is null) db.Add(new SalesForecast { ItemId = r.ItemId, Month = m.Month, Quantity = m.Quantity });
                else row.Quantity = m.Quantity;
            }
            await db.SaveChangesAsync();
        }).Requires(Permission.ManageForecast);
    }
}
