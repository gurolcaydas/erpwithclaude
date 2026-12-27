using Erp.Core;

namespace Erp.Tests;

/// <summary>A small bike with round numbers, so every expected value can be checked by hand.</summary>
public class PlannerTests
{
    // Monday
    private static readonly DateOnly Today = new(2027, 1, 4);
    private const int Bike = 1, Wheel = 2, Rim = 3, Spoke = 4, Frame = 5;

    private static Item Make(int id, string code) => new(id, code, code, code, ItemType.Make, "pcs", true, "pcs", 1, 1, 0, 0, 0);
    private static Item Buy(int id, string code) => new(id, code, code, code, ItemType.Buy, "pcs", true, "pcs", 1, 1, 0, 0, 0);

    private static Line Line(int id, decimal hours, params (DateOnly Date, decimal Hours)[] exceptions) => new(id, $"L{id}", hours, exceptions.ToDictionary(e => e.Date, e => e.Hours));

    private static SupplyOption Local(int item, int lead, int transit, decimal price) => new(
        item, item, 1, "LOCAL", "Local", TransportMode.Road, lead, transit, 0, 0, 0, Incoterm.DAP, 0, 0, "TRY", 0, 0, 0, 0, 20,
        [new(0, price, "TRY", Today, null)]);

    /// <summary>1 USD freight per kg, 1% insurance, 100 USD forwarding, 2,000 TRY customs fees, 10% duty.</summary>
    private static readonly SupplyOption Sea = new(
        Frame, 5, 2, "SHANGHAI", "Shanghai", TransportMode.Sea, 10, 55, 5, 0, 0, Incoterm.FOB, 50, 1, "USD", 1, 100, 2000, 10, 20,
        [new(0, 10, "USD", Today, null), new(100, 8, "USD", Today, null)]);

    /// <summary>Bike = 2 wheels + frame; wheel = rim + 10 spokes. One working day per job.</summary>
    private static PlanningData Data() => new(
        [Make(Bike, "BIKE"), Make(Wheel, "WHEEL"), Buy(Rim, "RIM"), Buy(Spoke, "SPOKE"), Buy(Frame, "FRAME")],
        [new(1, Bike, Wheel, 2, 0, Today, null), new(2, Bike, Frame, 1, 0, Today, null), new(3, Wheel, Rim, 1, 0, Today, null), new(4, Wheel, Spoke, 10, 0, Today, null)],
        [new(Bike, 10, "Assemble", 1, 0, 0.1m, 0, 0), new(Wheel, 10, "Build", 1, 1, 0.1m, 0, 0)],
        [new(1, "WC", "Assembly", [Line(1, 8)])],
        [new(1, 200, 100, Today, null)],
        new Dictionary<int, SupplyOption> { [Rim] = Local(Rim, 3, 4, 100), [Spoke] = Local(Spoke, 2, 5, 1), [Frame] = Sea },
        [new("USD", 40, Today, null)],
        new Dictionary<int, decimal> { [Frame] = 10 },
        [], [], [Order(1, "SO-1", Bike, 10, new(2027, 3, 1))], new HashSet<DateOnly>(), new HashSet<DateOnly>(), 10);

    private static OrderDemand Order(int id, string no, int item, decimal qty, DateOnly due) => new(id, no, "Test", item, qty, 2000, "TRY", due, due, 0, 0.5m, 10, DeliveryCharges.None);

    private static OpenShipment Shipment(int id, int item, decimal qty, DateOnly eta) => new(id, $"PO-{id}", item, qty, eta, 0, 0);

    [Fact]
    public void Explodes_every_level_and_nets_stock_of_sub_parts()
    {
        var data = Data() with { Stock = new Dictionary<int, decimal> { [Frame] = 10, [Wheel] = 5 } };
        var plan = Planner.Run(data, Today);

        Assert.Equal(15, plan.Jobs.Single(j => j.ItemId == Wheel).Quantity);      // 10 x 2 - 5 in stock
        Assert.Equal(15, plan.Purchases.Single(p => p.ItemId == Rim).Quantity);
        Assert.Equal(150, plan.Purchases.Single(p => p.ItemId == Spoke).Quantity);
        Assert.All(plan.Purchases, p => Assert.Equal([new Peg("SO-1", p.Quantity)], p.Pegs));
    }

    [Fact]
    public void Orders_use_up_the_forecast_and_the_rest_is_spread_over_the_month()
    {
        var (march, whole) = (new DateOnly(2027, 3, 1), new HashSet<int> { Bike });
        var left = Forecasting.Left([new(Bike, march, 10), new(Bike, new(2027, 4, 1), 5)], new Dictionary<(int, DateOnly), decimal> { [(Bike, march)] = 3, [(Bike, new(2027, 4, 1))] = 9 }, Today, whole);
        // 7 are left in March: 1.75, 3.5 and 5.25 round up to 2, 4 and 6. April is sold out already.
        Assert.Equal([new(Bike, 2, new(2027, 3, 1)), new(Bike, 2, new(2027, 3, 8)), new(Bike, 2, new(2027, 3, 15)), new(Bike, 1, new(2027, 3, 22))], left);
        // Days that have passed are left out of the running month.
        Assert.Equal([new(Bike, 2, new(2027, 3, 15)), new(Bike, 2, new(2027, 3, 22))], Forecasting.Left([new(Bike, march, 4)], new Dictionary<(int, DateOnly), decimal>(), new(2027, 3, 10), whole));
    }

    [Fact]
    public void The_forecast_buys_only_parts_that_take_long_and_makes_nothing()
    {
        var before = Planner.Run(Data(), Today);
        var plan = Planner.Run(Data() with { Forecast = [new(Bike, 6, new(2027, 6, 1))] }, Today);

        // The frame takes 70 days, so 6 are bought now. Rims and spokes take a week and can wait for the order.
        var frame = Assert.Single(plan.Purchases, p => p.ItemId == Frame);
        Assert.Equal([new Peg(Peg.Forecast, 6)], frame.Pegs);
        Assert.Equal(before.Purchases.Where(p => p.ItemId != Frame).Select(p => (p.ItemId, p.Quantity)), plan.Purchases.Where(p => p.ItemId != Frame).Select(p => (p.ItemId, p.Quantity)));
        Assert.Equal(before.Jobs.Select(j => (j.ItemId, j.Quantity, j.Start)), plan.Jobs.Select(j => (j.ItemId, j.Quantity, j.Start)));

        // Too late to arrive by sea: nothing is bought for a guess that cannot come true.
        Assert.DoesNotContain(Planner.Run(Data() with { Forecast = [new(Bike, 6, new(2027, 2, 1))] }, Today).Purchases, p => p.ItemId == Frame);
    }

    [Fact]
    public void A_job_uses_the_parts_list_that_is_valid_when_it_starts()
    {
        var change = new DateOnly(2027, 2, 1);
        var data = Data() with
        {
            BomLines = [new(1, Bike, Wheel, 2, 0, Today, change), new(2, Bike, Frame, 1, 0, Today, change), new(3, Wheel, Rim, 1, 0, Today, null), new(5, Bike, Wheel, 3, 0, change, null), new(6, Bike, Frame, 1, 0, change, null)],
            Stock = new Dictionary<int, decimal> { [Frame] = 100 }, Orders = [Order(1, "SO-1", Bike, 10, new(2027, 1, 25)), Order(2, "SO-2", Bike, 10, new(2027, 3, 1))],
        };
        var wheels = Planner.Run(data, Today).Jobs.Where(j => j.ItemId == Wheel).SelectMany(j => j.Pegs).ToLookup(p => p.OrderNumber, p => p.Quantity);
        Assert.Equal((20, 30), (wheels["SO-1"].Sum(), wheels["SO-2"].Sum()));

        // A job that was released with the old list keeps it, even when it starts after the change.
        var open = new OpenJob(1, "WO-1", Bike, 10, new(2027, 2, 15), new Dictionary<int, int>(), [new(Bike, 10, "Assemble", 1, 0, 0.1m, 0, 0)], false, [new(1, Bike, Wheel, 2, 0, Today, null)]);
        Assert.Equal(20, Planner.Run(data with { Jobs = [open], Orders = [Order(2, "SO-2", Bike, 10, new(2027, 3, 1))] }, Today).Jobs.Where(j => j.ItemId == Wheel).Sum(j => j.Quantity));
    }

    [Fact]
    public void Maintenance_takes_hours_from_the_line_and_moves_the_job()
    {
        // 12 hours from Friday: 8 on Friday, the weekend is closed, 4 on Monday.
        var none = new HashSet<DateOnly>();
        var blocked = Downtime.Block(new Dictionary<DateOnly, decimal> { [new(2027, 1, 12)] = 0 }, 8, none, none, [new(1, new(2027, 1, 8), 12)]);
        Assert.Equal([new(new(2027, 1, 8), 0), new(new(2027, 1, 11), 4), new(new(2027, 1, 12), 0)], blocked.OrderBy(x => x.Key));

        // Without maintenance the bikes start on Fri 26 Feb. With that day lost they start a day earlier.
        var data = Data() with { WorkCenters = [new(1, "WC", "Assembly", [new Line(1, "L1", 8, Downtime.Block(new Dictionary<DateOnly, decimal>(), 8, none, none, [new(1, new(2027, 2, 26), 8)]))])] };
        var plan = Planner.Run(data, Today);
        Assert.Equal(new DateOnly(2027, 2, 25), plan.Jobs.Single(j => j.ItemId == Bike).Start);
        Assert.Equal(0, plan.Orders.Single().DaysLate);
    }

    [Fact]
    public void Sub_parts_can_be_sold_on_their_own()
    {
        var plan = Planner.Run(Data() with { Orders = [Order(1, "SO-1", Wheel, 4, new(2027, 3, 1))] }, Today);
        Assert.Equal(4, plan.Jobs.Single().Quantity);
        Assert.Equal(0, plan.Orders.Single().DaysLate);
    }

    [Fact]
    public void Orders_material_at_the_latest_date_that_still_works()
    {
        var plan = Planner.Run(Data(), Today);
        // Due Mon 1 Mar. Bike starts Fri 26 Feb, wheels Thu 25 Feb, 7 days for rims: order Thu 18 Feb.
        Assert.Equal(new DateOnly(2027, 2, 26), plan.Jobs.Single(j => j.ItemId == Bike).Start);
        Assert.Equal(new DateOnly(2027, 2, 25), plan.Jobs.Single(j => j.ItemId == Wheel).Start);
        var rim = plan.Purchases.Single(p => p.ItemId == Rim);
        Assert.Equal((new DateOnly(2027, 2, 18), new DateOnly(2027, 2, 25), false), (rim.OrderDate, rim.Available, rim.Urgent));
        Assert.Equal(0, plan.Orders.Single().DaysLate);
    }

    [Fact]
    public void Delivery_time_to_the_customer_moves_everything_earlier()
    {
        var data = Data();
        var plan = Planner.Run(data with { Orders = [data.Orders[0] with { DeliveryDays = 7 }] }, Today);
        Assert.Equal(new DateOnly(2027, 2, 22), plan.Jobs.Single(j => j.ItemId == Bike).Finish);
        Assert.Equal(new DateOnly(2027, 3, 1), plan.Orders.Single().ExpectedDate);
    }

    [Fact]
    public void Two_week_shipment_delay_moves_the_order_and_its_cost()
    {
        // Rims arrive on the day they are needed: Thu 25 Feb.
        var data = Data() with { Shipments = [Shipment(7, Rim, 20, new(2027, 2, 25))] };
        var before = Planner.Run(data, Today).Orders.Single();
        var plan = Planner.Run(data, Today, new Scenario(new Dictionary<int, DateOnly> { [7] = new(2027, 3, 11) }));
        var after = plan.Orders.Single();

        Assert.Equal((new DateOnly(2027, 3, 1), 0), (before.ExpectedDate, before.DaysLate));
        Assert.Equal((new DateOnly(2027, 3, 15), 14), (after.ExpectedDate, after.DaysLate));
        Assert.Equal(DelayReason.Shipment, after.Cause!.Reason);
        Assert.Equal("PO-7", after.Cause.Reference);
        Assert.Equal(["BIKE", "WHEEL", "RIM"], after.Cause.Path);
        Assert.Equal(1400, after.LatePenaltyTry);                                // 14 x 0.5% of 20,000
        Assert.Equal(before.MarginTry - 1400, after.MarginTry);
        Assert.All(plan.Jobs, j => Assert.Equal("PO-7", j.WaitingFor));
        // Spokes are bought for the new date, not left in the warehouse for two weeks.
        Assert.Equal(new DateOnly(2027, 3, 11), plan.Purchases.Single(p => p.ItemId == Spoke).Available);
    }

    [Fact]
    public void Delay_inside_the_slack_changes_nothing()
    {
        var data = Data() with { Shipments = [Shipment(7, Rim, 20, new(2027, 2, 1))] };
        var plan = Planner.Run(data, Today, new Scenario(new Dictionary<int, DateOnly> { [7] = new(2027, 2, 15) }));
        Assert.Equal(0, plan.Orders.Single().DaysLate);
        Assert.Equal(10, plan.Shipments.Single().DaysEarly);
    }

    [Fact]
    public void Expedite_cost_is_shared_by_the_orders_the_shipment_serves()
    {
        var data = Data() with
        {
            Shipments = [Shipment(7, Rim, 40, new(2027, 2, 1))],
            Orders = [Order(1, "SO-1", Bike, 15, new(2027, 3, 1)), Order(2, "SO-2", Bike, 5, new(2027, 3, 8))],
            Stock = new Dictionary<int, decimal> { [Frame] = 20 },
        };
        var plan = Planner.Run(data, Today, new Scenario(ShipmentExtraCostTry: new Dictionary<int, decimal> { [7] = 1000 }));
        Assert.Equal([750, 250], plan.Orders.Select(o => o.ExtraCostTry));
    }

    [Fact]
    public void Long_lead_time_makes_the_order_late_and_says_why()
    {
        var plan = Planner.Run(Data() with { Stock = new Dictionary<int, decimal>() }, Today);
        // Frame: 70 days from Mon 4 Jan = Mon 15 Mar, one day to assemble.
        var order = plan.Orders.Single();
        Assert.Equal(new DateOnly(2027, 3, 16), order.ExpectedDate);
        Assert.Equal(DelayReason.PurchaseLeadTime, order.Cause!.Reason);
        Assert.Equal(["BIKE", "FRAME"], order.Cause.Path);
        Assert.True(plan.Purchases.Single(p => p.ItemId == Frame).Urgent);
    }

    [Fact]
    public void Partial_receipt_replans_only_the_missing_part()
    {
        var data = Data() with
        {
            Stock = new Dictionary<int, decimal> { [Frame] = 10, [Rim] = 10 },
            Shipments = [Shipment(7, Rim, 5, new(2027, 2, 1))],
        };
        Assert.Equal(5, Planner.Run(data, Today).Purchases.Single(p => p.ItemId == Rim).Quantity);
    }

    [Fact]
    public void Minimum_and_lot_quantities_round_up_and_the_rest_serves_the_next_order()
    {
        var data = Data();
        data = data with
        {
            Supply = new Dictionary<int, SupplyOption>(data.Supply) { [Rim] = data.Supply[Rim] with { MinOrderQty = 25, LotSize = 10 } },
            Orders = [Order(1, "SO-1", Bike, 10, new(2027, 3, 1)), Order(2, "SO-2", Wheel, 5, new(2027, 3, 8))],
        };
        var rim = Planner.Run(data, Today).Purchases.Single(p => p.ItemId == Rim);
        Assert.Equal(30, rim.Quantity);
        Assert.Equal([new Peg("SO-1", 20), new Peg("SO-2", 5)], rim.Pegs);
    }

    [Fact]
    public void Safety_stock_is_refilled()
    {
        var data = Data();
        data = data with { Items = data.Items.Select(i => i.Id == Wheel ? i with { SafetyStock = 6 } : i).ToList() };
        var plan = Planner.Run(data, Today);
        Assert.Equal(26, plan.Jobs.Where(j => j.ItemId == Wheel).Sum(j => j.Quantity));
        Assert.Contains(plan.Jobs, j => j.Pegs.Contains(new Peg(null, 6)));
        Assert.Equal(6, plan.Stock.Single(s => s.ItemId == Wheel).Weeks[^1].Closing);
    }

    [Fact]
    public void Projected_stock_never_goes_negative_and_ends_empty()
    {
        var data = Data() with { Shipments = [Shipment(7, Rim, 12, new(2027, 3, 11))], Orders = [Order(1, "SO-1", Bike, 10, new(2027, 3, 1)), Order(2, "SO-2", Wheel, 3, new(2027, 2, 9))] };
        var plan = Planner.Run(data, Today);
        Assert.All(plan.Stock.SelectMany(s => s.Weeks), w => Assert.True(w.Closing >= 0));
        Assert.All(plan.Stock, s => Assert.Equal(0, s.Weeks[^1].Closing));
    }

    [Fact]
    public void Cost_rolls_up_through_all_levels()
    {
        var node = new Costing(Data(), Today).Explode(Bike, 10);
        // Material: 20 rims x 100 + 200 spokes x 1 + 10 frames x 10 USD x 40 = 6,200.
        // Frames: freight 10 kg x 1 USD x 40 + 1% of 4,000 = 440; duty 10% of 4,440 = 444; fees 100 USD x 40 + 2,000.
        // Hours: wheels 1 + 20 x 0.1 = 3, bikes 10 x 0.1 = 1.
        Assert.Equal(new CostBreakdown(6200, 440, 444, 6000, 800, 400, 0, 120), node.Cost);
        Assert.Equal(14404, node.Cost!.Total);
    }

    [Fact]
    public void Exchange_rate_rise_only_touches_foreign_material()
    {
        var before = Planner.Run(Data(), Today).Orders.Single();
        var after = Planner.Run(Data(), Today, new Scenario(ExchangeRateChangePct: 10)).Orders.Single();
        Assert.Equal(888.4m, after.Cost!.Total - before.Cost!.Total);           // 10% of 4,000 + 440 + 444 + 4,000 forwarding
    }

    private static CostAssumptions Assume(Dictionary<string, decimal>? rates = null, Dictionary<int, SupplyOption>? supply = null, Dictionary<int, AssumedPrice>? prices = null) => new(rates ?? [], supply ?? [], prices ?? []);
    private static CostBreakdown Simulated(CostAssumptions a, PlanningData? data = null) => new Costing(a.Apply(data ?? Data()), Today).Cost(Bike, 10);

    // Today it is 6,200 material, 440 freight, 444 duty, 6,000 fees, 800 labour, 400 machine, 120 overhead: see Cost_rolls_up_through_all_levels.
    [Fact]
    public void A_simulated_exchange_rate_changes_only_what_is_paid_in_that_currency()
    {
        // 50 instead of 40: goods 5,000, freight 500 + 50, duty 10% of 5,550, forwarding 5,000 + 2,000 in TRY.
        Assert.Equal(new CostBreakdown(7200, 550, 555, 7000, 800, 400, 0, 120), Simulated(Assume(new() { ["USD"] = 50 })));
    }

    [Fact]
    public void Simulated_percentages_reach_their_own_part_of_the_cost()
    {
        Assert.Equal(new CostBreakdown(6200, 440, 444, 6000, 1000, 400, 0, 140), Simulated(Assume() with { LabourPct = 25 }));
        // Freight 400 becomes 600 and forwarding 4,000 becomes 6,000. Insurance (40) and the broker (2,000) stay. Duty is 10% of 4,640.
        Assert.Equal(new CostBreakdown(6200, 640, 464, 8000, 800, 400, 0, 120), Simulated(Assume() with { FreightPct = 50 }));
        // Rims 2,200, spokes 220, frames 4,400. Insurance and duty follow the frames.
        Assert.Equal(new CostBreakdown(6820, 444, 484.4m, 6000, 800, 400, 0, 120), Simulated(Assume() with { MaterialPct = 10 }));
        var fason = Data() with { RoutingSteps = [new(Bike, 10, "Paint", null, 0, 0, 30, 2)] };
        Assert.Equal(360, Simulated(Assume() with { SubcontractPct = 20 }, fason).Subcontract); // 10 x 30 + 20%
    }

    [Fact]
    public void A_simulated_supplier_or_price_replaces_the_one_in_the_plan()
    {
        // Frames from a local supplier for 700 TRY: 2,000 + 200 + 7,000, and no import costs.
        Assert.Equal(new CostBreakdown(9200, 0, 0, 0, 800, 400, 0, 120), Simulated(Assume(supply: new() { [Frame] = Local(Frame, 3, 4, 700) })));
        // A typed price is not raised again by the general change: rims 20 x 90, spokes 220, frames 4,400.
        Assert.Equal(6420, Simulated(Assume(prices: new() { [Rim] = new(90, "TRY") }) with { MaterialPct = 10 }).Material);
        // A part without a supplier can be tried with a price.
        var data = Data();
        Assert.Equal(6200, Simulated(Assume(prices: new() { [Rim] = new(100, "TRY") }), data with { Supply = data.Supply.Where(s => s.Key != Rim).ToDictionary() }).Material);
    }

    [Fact]
    public void A_quote_carries_its_delivery_charges_and_destination_duty()
    {
        // 10 bikes at 50 USD x 40 = 20,000. Cost 14,404 + 40 USD freight = 16,004. Destination duty 5% = 1,000. Left: 2,996.
        var charges = new DeliveryCharges(Incoterm.DDP, "USD", 0, 40, 0, 5, 0);
        var line = QuoteCosting.Price(new Costing(Data(), Today), [new(Bike, 10, 50)], charges, 20).Single();
        Assert.Equal((16004, 20000, 2996), (line.CostTry, line.RevenueTry, line.ProfitTry));
        Assert.Equal(14.98m, line.MarginPct);
        Assert.Equal((40.01m, 53.35m), (line.UnitCost, line.SuggestedPrice)); // 16,004 / 75% / 10 / 40 = 53.347, rounded up
        Assert.False(QuoteCosting.Reachable(charges, 95));
    }

    [Fact]
    public void Missing_price_is_reported_and_not_treated_as_zero()
    {
        var data = Data();
        var order = Planner.Run(data with { Supply = data.Supply.Where(s => s.Key != Rim).ToDictionary() }, Today).Orders.Single();
        Assert.Null(order.MarginTry);
        Assert.Contains("RIM", order.CostProblem);
    }

    [Fact]
    public void Holidays_and_weekends_are_skipped()
    {
        var calendar = new WorkCalendar(new HashSet<DateOnly> { new(2027, 4, 23) }, new HashSet<DateOnly>());
        Assert.Equal(new DateOnly(2027, 4, 26), calendar.Add(new(2027, 4, 22), 1));
        Assert.Equal(new DateOnly(2027, 4, 22), calendar.Add(new(2027, 4, 26), -1));
    }

    [Fact]
    public void Bom_cycles_are_found_at_any_depth()
    {
        var bom = new Bom(Data().BomLines, Today);
        Assert.True(bom.WouldCreateCycle(Rim, Bike));
        Assert.True(bom.WouldCreateCycle(Bike, Bike));
        Assert.False(bom.WouldCreateCycle(Bike, Rim));
    }

    [Fact]
    public void Price_tier_and_import_vat_follow_the_ordered_quantity()
    {
        var landed = new Costing(Data(), Today).Landed(Sea, 100);
        Assert.Equal(8, landed.UnitPrice);
        // Goods 32,000; freight 4,000 + 320; duty 3,632; fees 6,000. VAT is 20% of the sum and stays out of the cost.
        Assert.Equal(45952, landed.Cost.Total);
        Assert.Equal(9190.4m, landed.ImportVat);
    }

    [Fact]
    public void Shipment_fees_are_spread_over_the_minimum_order()
    {
        var data = Data();
        data = data with { Supply = new Dictionary<int, SupplyOption>(data.Supply) { [Frame] = Sea with { MinOrderQty = 50 } } };
        Assert.Equal(600, new Costing(data, Today).Cost(Frame, 5).Fees);  // 6,000 x 5 / 50
    }

    [Fact]
    public void Released_job_reserves_its_parts_and_is_not_planned_twice()
    {
        var data = Data() with
        {
            Stock = new Dictionary<int, decimal> { [Frame] = 10, [Rim] = 20 },
            Jobs = [new OpenJob(9, "WO-9", Wheel, 20, new(2027, 2, 25))],
        };
        var plan = Planner.Run(data, Today);
        var wheel = plan.Jobs.Single(j => j.ItemId == Wheel);
        Assert.Equal(("WO-9", (int?)9), (wheel.Reference, wheel.OpenJobId));
        Assert.DoesNotContain(plan.Purchases, p => p.ItemId == Rim);
        Assert.Equal([new Peg("SO-1", 200)], plan.Purchases.Single(p => p.ItemId == Spoke).Pegs); // through the job, back to the order
        Assert.Equal(0, plan.Orders.Single().DaysLate);
    }

    [Fact]
    public void Busy_week_suggests_the_saturday_and_working_it_solves_it()
    {
        // 420 bikes = 42 hours, and a week has 40.
        var data = Data() with { Orders = [Order(1, "SO-1", Bike, 420, new(2027, 3, 1))], Stock = new Dictionary<int, decimal> { [Frame] = 420, [Wheel] = 840 } };
        data = data with { Orders = [data.Orders[0] with { Quantity = 200 }, Order(2, "SO-2", Bike, 220, new(2027, 3, 1))] };
        var week = Planner.Run(data, Today).Capacity.Single().Weeks.Single(w => w.PlannedHours > 0);
        Assert.Equal((42m, 40m, 8m, CapacityAdvice.WorkSaturday), (week.PlannedHours, week.AvailableHours, week.SaturdayHours, week.Advice));

        data = data with { WorkingSaturdays = new HashSet<DateOnly> { new(2027, 2, 27) } };
        week = Planner.Run(data, Today).Capacity.Single().Weeks.Single(w => w.PlannedHours > 0);
        Assert.Equal((48m, CapacityAdvice.Fits), (week.AvailableHours, week.Advice));
    }

    [Theory]
    // Goods 32,000. EXW adds 50 USD origin charges, CIF drops freight, insurance and the forwarder, DDP drops everything.
    [InlineData(Incoterm.EXW, 6320, 3832, 6000)]
    [InlineData(Incoterm.FOB, 4320, 3632, 6000)]
    [InlineData(Incoterm.CIF, 0, 3200, 2000)]
    [InlineData(Incoterm.DDP, 0, 0, 0)]
    public void Purchase_terms_decide_which_costs_come_on_top(Incoterm terms, decimal freight, decimal duty, decimal fees)
    {
        var cost = new Costing(Data(), Today).Landed(Sea with { Terms = terms }, 100).Cost;
        Assert.Equal((32000, freight, duty, fees), (cost.Material, cost.Freight, cost.Duty, cost.Fees));
    }

    [Theory]
    [InlineData(Incoterm.EXW, 0)]
    [InlineData(Incoterm.FOB, 400)]
    [InlineData(Incoterm.CIF, 2800)]
    [InlineData(Incoterm.DDP, 2800 + 1200 + 800)]
    public void Export_terms_decide_which_costs_reduce_our_margin(Incoterm terms, decimal expected)
    {
        var charges = new DeliveryCharges(terms, "USD", 10, 50, 10, 6, 20);
        Assert.Equal(expected, new Costing(Data(), Today).Selling(charges, 20000).Total);
    }

    private static PlanningData WithLines(params Line[] lines) => Data() with
    {
        WorkCenters = [new(1, "WC", "Assembly", lines)], Stock = new Dictionary<int, decimal> { [Rim] = 1000, [Spoke] = 10000 },
        // 1 h setup + 390 x 0.1 h = 40 h
        Orders = [Order(1, "SO-1", Wheel, 390, new(2027, 3, 1)), Order(2, "SO-2", Wheel, 390, new(2027, 3, 1)), Order(3, "SO-3", Wheel, 390, new(2027, 3, 1))],
    };

    [Fact]
    public void Jobs_are_shared_over_as_many_lines_as_there_are()
    {
        var one = Planner.Run(WithLines(Line(1, 8)), Today);
        Assert.Equal(120, one.Capacity.Single().Weeks.Max(w => w.PlannedHours)); // everything on one line, 80 h too much

        var three = Planner.Run(WithLines(Line(1, 8), Line(2, 8), Line(3, 8)), Today);
        Assert.Equal([1, 2, 3], three.Jobs.Select(j => j.Stages.Single().LineId!.Value).Order());
        Assert.All(three.Capacity, c => Assert.All(c.Weeks, w => Assert.Equal(CapacityAdvice.Fits, w.Advice)));
    }

    [Fact]
    public void A_job_takes_as_long_as_its_own_line_needs()
    {
        var data = WithLines(Line(1, 4), Line(2, 8)) with { Orders = [], Jobs = [new(1, "WO-1", Wheel, 390, Today, new Dictionary<int, int> { [1] = 1 }), new(2, "WO-2", Wheel, 390, Today, new Dictionary<int, int> { [1] = 2 })] };
        var plan = Planner.Run(data, Today);
        Assert.Equal(new DateOnly(2027, 1, 18), plan.Jobs.Single(j => j.Reference == "WO-1").Finish); // 40 h at 4 h a day
        Assert.Equal(new DateOnly(2027, 1, 11), plan.Jobs.Single(j => j.Reference == "WO-2").Finish);
    }

    [Fact]
    public void In_a_detailed_schedule_a_line_does_one_job_after_another()
    {
        // Three jobs of 40 h for the same day: the last three weeks before it, instead of 120 h in one week.
        var plan = Planner.Run(WithLines(Line(1, 8)), Today, oneByOne: true);
        Assert.Equal([new(2027, 2, 8), new(2027, 2, 15), new(2027, 2, 22)], plan.Jobs.Select(j => j.Start));
        Assert.All(plan.Capacity.Single().Days, d => Assert.True(d.PlannedHours <= d.AvailableHours));
        Assert.All(plan.Orders, o => Assert.Equal(0, o.DaysLate));

        // Two weeks earlier there is no room left: only one of the three can be on time.
        var soon = WithLines(Line(1, 8));
        soon = soon with { Stock = new Dictionary<int, decimal> { [Rim] = 2000, [Spoke] = 20000 }, Orders = soon.Orders.Select(o => o with { PromisedDate = new(2027, 1, 11) }).ToList() };
        Assert.Equal([0, 7, 14], Planner.Run(soon, Today, oneByOne: true).Orders.Select(o => o.DaysLate));
        Assert.Equal([0, 0, 0], Planner.Run(soon, Today).Orders.Select(o => o.DaysLate));
    }

    [Fact]
    public void A_moved_job_goes_in_front_of_the_others_on_its_day()
    {
        // 12 h and 4 h: together two days. Whoever goes second waits for the first.
        OpenJob first = new(1, "WO-1", Wheel, 110, Today), second = new(2, "WO-2", Wheel, 30, Today);
        IEnumerable<(string, DateOnly, DateOnly)> Run(params OpenJob[] jobs) =>
            Planner.Run(WithLines(Line(1, 8)) with { Orders = [], Jobs = jobs }, Today, oneByOne: true).Jobs.OrderBy(j => j.Reference).Select(j => (j.Reference, j.Stages[0].From, j.Stages[0].To));
        DateOnly monday = Today, tuesday = Today.AddDays(1);
        Assert.Equal([("WO-1", monday, tuesday), ("WO-2", tuesday, tuesday)], Run(first, second));
        Assert.Equal([("WO-1", monday, tuesday), ("WO-2", monday, monday)], Run(first, second with { Rank = -1 }));
    }

    [Fact]
    public void A_job_serves_the_order_it_was_made_for()
    {
        // 30 wheels = 4 h. The job for the later order was moved to March; the earlier order must not wait for it.
        var data = WithLines(Line(1, 8)) with
        {
            Orders = [Order(1, "SO-1", Wheel, 30, new(2027, 1, 18)), Order(2, "SO-2", Wheel, 30, new(2027, 2, 1))],
            Jobs = [new(1, "WO-1", Wheel, 30, new(2027, 3, 1), MadeFor: ["SO-2"])],
        };
        var plan = Planner.Run(data, Today, oneByOne: true);
        Assert.Equal([0, 29], plan.Orders.Select(o => o.DaysLate)); // 1 March is one day of work, so it is ready on 2 March
        Assert.Equal([new Peg("SO-1", 30)], plan.Jobs.Single(j => j.OpenJobId is null).Pegs);
        // Once the order it was made for is gone, anybody may have it.
        Assert.Single(Planner.Run(data with { Orders = [data.Orders[0]] }, Today, oneByOne: true).Jobs);
    }

    [Fact]
    public void A_job_leaves_parts_in_stock_to_an_order_that_needs_them_earlier()
    {
        // 20 wheels in stock. SO-1 sells them in January; the bikes of WO-1 need 20 in March, so new ones are made.
        var data = Data() with
        {
            Stock = new Dictionary<int, decimal> { [Wheel] = 20, [Frame] = 10, [Rim] = 100, [Spoke] = 1000 },
            Orders = [Order(1, "SO-1", Wheel, 20, new(2027, 1, 11))], Jobs = [new(1, "WO-1", Bike, 10, new(2027, 3, 1))],
        };
        var plan = Planner.Run(data, Today);
        Assert.Equal(0, plan.Orders.Single().DaysLate);
        Assert.Equal((20m, (string?)null), plan.Jobs.Where(j => j.ItemId == Wheel).Select(j => (j.Quantity, j.Pegs.Single().OrderNumber)).Single());
        // It was put on today, but its frames only come in March: it still leaves the wheels alone.
        var waiting = data with { Stock = new Dictionary<int, decimal> { [Wheel] = 20, [Rim] = 100, [Spoke] = 1000 }, Jobs = [data.Jobs[0] with { PlannedStart = Today }] };
        Assert.Equal(0, Planner.Run(waiting, Today).Orders.Single().DaysLate);
        // A job that really starts first takes them, and the order waits.
        Assert.Equal("SO-1", Planner.Run(data with { Jobs = [data.Jobs[0] with { PlannedStart = Today }] }, Today).Jobs.Single(j => j.ItemId == Wheel).Pegs.Single().OrderNumber);
    }

    [Fact]
    public void A_job_says_which_part_it_waits_for()
    {
        var data = WithLines(Line(1, 8)) with { Orders = [], Stock = new Dictionary<int, decimal> { [Spoke] = 10000 }, Jobs = [new(1, "WO-1", Wheel, 30, Today)] };
        var job = Planner.Run(data, Today, oneByOne: true).Jobs.Single();
        Assert.Equal((Rim, new DateOnly(2027, 1, 11), new DateOnly(2027, 1, 11)), (job.LastPartId, job.PartsReady, job.Start)); // rims take 3 + 4 days
    }

    [Fact]
    public void Each_line_has_its_own_calendar()
    {
        // Line 1 is closed on Tuesday for maintenance and works on Saturday; line 2 follows the factory.
        var data = WithLines(Line(1, 8, (new(2027, 1, 5), 0), (new(2027, 1, 9), 6)), Line(2, 8)) with { Orders = [], Jobs = [new(1, "WO-1", Wheel, 390, Today, new Dictionary<int, int> { [1] = 1 })] };
        var plan = Planner.Run(data, Today);
        Assert.Equal(new DateOnly(2027, 1, 12), plan.Jobs.Single().Finish); // Mon, Wed, Thu, Fri 8 h, Sat 6 h, and the last 2 h on Monday
        var weeks = plan.Capacity.ToDictionary(c => c.LineId, c => c.Weeks[0]);
        Assert.Equal((38m, 40m), (weeks[1].AvailableHours, weeks[2].AvailableHours));
        Assert.Equal((38m, 0m), (weeks[1].PlannedHours, weeks[2].PlannedHours));
    }

    [Fact]
    public void Actual_job_cost_uses_hours_worked_and_real_pay()
    {
        var cost = JobCosting.Actual(
            [new(1, 1, Today, 8, false), new(1, 1, Today.AddDays(5), 4, true), new(2, 1, Today, 5, false)],
            [new(1, 60000, 200, Today, null), new(2, 80000, 200, Today, null)],
            Data().WorkCenterRates, 5000, 700, 10, 50);
        // Employee 1: 300/h, 8 h + 4 h at time and a half = 4,200. Employee 2: 400/h x 5 = 2,000. Machine 17 h x 100.
        Assert.Equal([new(1, 12, 4200), new(2, 5, 2000)], cost.Employees);
        Assert.Equal((6200, 1700, 790, 17), (cost.Labour, cost.Machine, cost.Overhead, cost.Hours));
        Assert.Equal(14390, cost.Total);
    }

    [Fact]
    public void A_job_passes_through_the_facilities_in_order()
    {
        // 12 h on the line, 2 days at a subcontractor, 4 h paint, 2 h packing. Paint is closed on Friday.
        var data = Data() with
        {
            WorkCenters = [new(1, "WC", "Assembly", [Line(1, 8)]), new(2, "PAINT", "Paint shop", [Line(2, 8, (new(2027, 1, 8), 0))]), new(3, "PACK", "Packaging", [Line(3, 8)])],
            RoutingSteps = [new(Wheel, 10, "Build", 1, 2, 1, 0, 0), new(Wheel, 20, "Blast", null, 0, 0, 50, 2), new(Wheel, 30, "Paint", 2, 0, 0.4m, 0, 0), new(Wheel, 40, "Pack", 3, 0, 0.2m, 0, 0)],
            Stock = new Dictionary<int, decimal> { [Rim] = 1000, [Spoke] = 10000 }, Orders = [], Jobs = [new(1, "WO-1", Wheel, 10, Today)],
        };
        var job = Planner.Run(data, Today).Jobs.Single();
        Assert.Equal(
            [new(1, new(2027, 1, 4), new(2027, 1, 5)), new(null, new(2027, 1, 6), new(2027, 1, 7)), new(2, new(2027, 1, 11), new(2027, 1, 11)), new(3, new(2027, 1, 11), new(2027, 1, 11))], job.Stages);
        Assert.Equal(new DateOnly(2027, 1, 12), job.Finish);
    }

    [Fact]
    public void Finished_sub_jobs_are_not_planned_again()
    {
        var steps = new RoutingStep[] { new(Wheel, 10, "Build", 1, 0, 4, 0, 0), new(Wheel, 20, "Paint", 1, 0, 1, 0, 0) };
        var all = Data() with { RoutingSteps = steps, Stock = new Dictionary<int, decimal>(), Orders = [], Jobs = [new(1, "WO-1", Wheel, 8, Today)] };
        Assert.Equal(2, Planner.Run(all, Today).Purchases.Count);

        var plan = Planner.Run(all with { Jobs = [new(1, "WO-1", Wheel, 7, Today, null, [steps[1]], true)] }, Today);
        Assert.Empty(plan.Purchases); // the parts were used in the first step
        Assert.Equal((Today.AddDays(1), 7m), (plan.Jobs.Single().Finish, plan.Capacity.Single().Weeks.Sum(w => w.PlannedHours)));
    }

    [Theory]
    [InlineData("1234567890", true)]
    [InlineData("1460415308", true)]
    [InlineData("1234567891", false)]
    [InlineData("10000000146", true)]
    [InlineData("10000000147", false)]
    [InlineData("12345", false)]
    [InlineData("12345678a0", false)]
    public void Tax_numbers_are_checked_by_their_last_digits(string number, bool valid) => Assert.Equal(valid, TaxNumbers.IsValid(number));
}
