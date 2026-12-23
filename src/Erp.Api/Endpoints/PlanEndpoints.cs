using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record SimulateRequest(int? ShipmentId, DateOnly? NewEta, decimal ExtraCostTry, decimal ExchangeRateChangePct);
public record NewOrder(string Customer, string Country, int ItemId, decimal Quantity, decimal UnitPrice, string Currency, DateOnly RequestedDate, int DeliveryDays,
    Incoterm Terms, decimal OriginCharges, decimal Freight, decimal Insurance, decimal ImportDutyPct, decimal ImportFees);
public record SaturdayChange(DateOnly Date, bool Working);

public static class PlanEndpoints
{
    public static void MapPlan(this IEndpointRouteBuilder app)
    {
        app.MapGet("/plan", async (PlanningService planning, ClaimsPrincipal user) =>
        {
            var data = await planning.Load();
            var plan = Planner.Run(data, planning.Today);
            return new { Plan = Visible(plan, user), WarehouseValue = user.Can(Permission.ViewPurchasePrices) ? WarehouseValue(data, plan) : null };
        });

        app.MapPost("/plan/simulate", async (SimulateRequest r, PlanningService planning, ClaimsPrincipal user) =>
        {
            if (r.ExtraCostTry < 0 || r.ExchangeRateChangePct is < -90 or > 1000) throw new RuleException("scenario_invalid");
            if (r.NewEta < planning.Today) throw new RuleException("eta_past");
            var data = await planning.Load();
            var scenario = new Scenario(
                r is { ShipmentId: { } s, NewEta: { } eta } ? new Dictionary<int, DateOnly> { [s] = eta } : null,
                r.ShipmentId is { } id ? new Dictionary<int, decimal> { [id] = r.ExtraCostTry } : null, r.ExchangeRateChangePct);
            var before = Planner.Run(data, planning.Today);
            var after = Planner.Run(data, planning.Today, scenario);
            return Impact(Visible(before, user), Visible(after, user));
        });

        app.MapGet("/orders", async (ErpDb db) => await db.Orders.OrderByDescending(o => o.Id).Select(o => new
        {
            o.Id, o.Number, o.Customer, o.Country, o.ItemId, o.Quantity, o.RequestedDate, o.PromisedDate, o.DeliveredOn, o.Terms,
        }).ToListAsync());

        app.MapPost("/orders", async (NewOrder r, ErpDb db, PlanningService planning) =>
        {
            if (string.IsNullOrWhiteSpace(r.Customer) || r.Quantity <= 0 || r.UnitPrice <= 0 || r.DeliveryDays is < 0 or > 365 || r.RequestedDate < planning.Today
                || r.OriginCharges < 0 || r.Freight < 0 || r.Insurance < 0 || r.ImportDutyPct < 0 || r.ImportFees < 0) throw new RuleException("order_invalid");
            if (!await db.Items.AnyAsync(i => i.Id == r.ItemId)) throw new RuleException("order_invalid");
            if (r.Currency != "TRY" && !await db.ExchangeRates.AnyAsync(x => x.Currency == r.Currency)) throw new RuleException("currency_unknown");
            var order = new CustomerOrder
            {
                Number = $"SO-{await db.NextNumber("order_no")}", Customer = r.Customer.Trim(), Country = r.Country.Trim(), ItemId = r.ItemId, Quantity = r.Quantity,
                UnitPrice = r.UnitPrice, Currency = r.Currency, RequestedDate = r.RequestedDate, PromisedDate = r.RequestedDate, DeliveryDays = r.DeliveryDays,
                Terms = r.Terms, OriginCharges = r.OriginCharges, Freight = r.Freight, Insurance = r.Insurance, ImportDutyPct = r.ImportDutyPct, ImportFees = r.ImportFees,
            };
            db.Add(order);
            await db.SaveChangesAsync();
            return new { order.Id, order.Number };
        }).Requires(Permission.CreateOrders);

        app.MapPost("/orders/{id:int}/deliver", async (int id, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var order = await db.Orders.SingleOrDefaultAsync(o => o.Id == id) ?? throw new NotFoundException();
            if (order.DeliveredOn is not null) throw new RuleException("order_delivered");
            if (await planning.StockOf(order.ItemId) < order.Quantity) throw new RuleException("stock_short");
            order.DeliveredOn = planning.Today;
            db.Add(new StockMovement { ItemId = order.ItemId, Quantity = -order.Quantity, Reason = "delivery", Reference = order.Number, CreatedBy = user.DisplayName(), At = planning.Now });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }).Requires(Permission.DeliverOrders);

        app.MapPost("/calendar/saturdays", async (SaturdayChange r, ErpDb db, PlanningService planning) =>
        {
            if (r.Date.DayOfWeek != DayOfWeek.Saturday || r.Date < planning.Today) throw new RuleException("not_saturday");
            var existing = await db.WorkingSaturdays.FindAsync(r.Date);
            if (r.Working && existing is null) db.Add(new WorkingSaturday { Date = r.Date });
            if (!r.Working && existing is not null) db.Remove(existing);
            await db.SaveChangesAsync();
        }).Requires(Permission.EditCalendar);

        app.MapGet("/calendar/holidays", async (ErpDb db) => await db.Holidays.OrderBy(h => h.Date).ToListAsync());
    }

    private static Plan Visible(Plan plan, ClaimsPrincipal user) => user.Can(Permission.ViewCosts) ? plan : plan with
    {
        Orders = plan.Orders.Select(o => o with
        {
            RevenueTry = null, Cost = null, SellingCost = null, LatePenaltyTry = null, ExtraCostTry = 0, MarginTry = null, MarginPct = null, CostProblem = null,
        }).ToList(),
    };

    /// <summary>Money tied up in stock at the end of each week, at today's cost. Items without a price are left out and named.</summary>
    private static object WarehouseValue(PlanningData data, Plan plan)
    {
        var costing = new Costing(data, plan.Date);
        var weeks = new SortedDictionary<DateOnly, decimal>();
        var missing = new List<string>();
        foreach (var item in plan.Stock)
        {
            var peak = item.Weeks.Max(w => w.Closing);
            if (peak <= 0) continue;
            try
            {
                var unit = costing.Cost(item.ItemId, peak).Total / peak;
                foreach (var w in item.Weeks) weeks[w.WeekStart] = weeks.GetValueOrDefault(w.WeekStart) + w.Closing * unit;
            }
            catch (MissingCostDataException) { missing.Add(item.ItemCode); }
        }
        return new { Weeks = weeks.Select(w => new { WeekStart = w.Key, ValueTry = w.Value }), Missing = missing };
    }

    /// <summary>Only what changed. Planned jobs are matched by item and order, because their numbers belong to one plan run.</summary>
    private static object Impact(Plan before, Plan after)
    {
        static Dictionary<(string, string), (DateOnly Start, DateOnly Finish)> Jobs(Plan p) => p.Jobs
            .SelectMany(j => j.Pegs.Where(x => x.OrderNumber is not null).Select(x => (Key: (j.ItemCode, x.OrderNumber!), j.Start, j.Finish)))
            .GroupBy(x => x.Key).ToDictionary(g => g.Key, g => (g.Min(x => x.Start), g.Max(x => x.Finish)));
        var oldJobs = Jobs(before);
        return new
        {
            Orders = before.Orders.Join(after.Orders, o => o.OrderId, o => o.OrderId, (b, a) => new { Before = b, After = a })
                .Where(x => x.Before.ExpectedDate != x.After.ExpectedDate || x.Before.MarginTry != x.After.MarginTry),
            Jobs = Jobs(after).Where(j => oldJobs.TryGetValue(j.Key, out var old) && old != j.Value).Select(j => new
            {
                ItemCode = j.Key.Item1, OrderNumber = j.Key.Item2, OldStart = oldJobs[j.Key].Start, NewStart = j.Value.Start, OldFinish = oldJobs[j.Key].Finish, NewFinish = j.Value.Finish,
            }),
            MarginBefore = before.Orders.Sum(o => o.MarginTry), MarginAfter = after.Orders.Sum(o => o.MarginTry),
        };
    }
}
