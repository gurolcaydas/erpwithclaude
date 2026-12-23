namespace Erp.Core;

/// <summary>Links a supply to the customer order it serves. A null order means safety stock.</summary>
public sealed record Peg(string? OrderNumber, decimal Quantity);

/// <param name="OpenJobId">Set when the job is already released; null when it is only proposed.</param>
/// <param name="WaitingFor">The late shipment or purchase holding this job up, if any.</param>
public sealed record PlannedJob(
    string Reference, int ItemId, string ItemCode, decimal Quantity, DateOnly Start, DateOnly Finish,
    int? OpenJobId, string? WaitingFor, IReadOnlyList<Peg> Pegs);

/// <param name="Urgent">There is no slack left: it must be ordered today.</param>
public sealed record PlannedPurchase(
    string Reference, int ItemId, string ItemCode, decimal Quantity, DateOnly OrderDate, DateOnly Available,
    bool Urgent, IReadOnlyList<Peg> Pegs);

/// <param name="DaysEarly">How long the goods would wait in the warehouse before first use.</param>
/// <param name="Unassigned">Quantity no order needs.</param>
public sealed record ShipmentUse(
    int ShipmentId, string Reference, DateOnly Usable, DateOnly? NeededBy, int DaysEarly, IReadOnlyList<Peg> Pegs, decimal Unassigned);

public enum DelayReason { Shipment, PurchaseLeadTime, ProductionTime }

/// <param name="Path">Item codes from the finished product down to the item that causes the delay.</param>
public sealed record DelayCause(DelayReason Reason, string Reference, DateOnly Available, IReadOnlyList<string> Path);

public sealed record OrderPlan(
    int OrderId, string Number, string Customer, int ItemId, string ItemCode, decimal Quantity,
    DateOnly RequestedDate, DateOnly PromisedDate, DateOnly ExpectedDate, int DaysLate, DelayCause? Cause,
    decimal? RevenueTry, CostBreakdown? Cost, SellingCost? SellingCost, decimal? LatePenaltyTry, decimal ExtraCostTry, decimal? MarginTry, decimal? MarginPct,
    string? CostProblem);

public sealed record CapacityDay(DateOnly Date, bool Working, decimal PlannedHours, decimal AvailableHours);

public enum CapacityAdvice { Fits, WorkSaturday, SaturdayNotEnough }

/// <param name="SaturdayHours">Extra hours if the Saturday were worked. Zero if it already is, or is a holiday or past.</param>
public sealed record CapacityWeek(DateOnly WeekStart, decimal PlannedHours, decimal AvailableHours, decimal SaturdayHours)
{
    public CapacityAdvice Advice => PlannedHours <= AvailableHours ? CapacityAdvice.Fits
        : PlannedHours <= AvailableHours + SaturdayHours ? CapacityAdvice.WorkSaturday : CapacityAdvice.SaturdayNotEnough;
}

public sealed record CapacityLoad(int WorkCenterId, IReadOnlyList<CapacityDay> Days, IReadOnlyList<CapacityWeek> Weeks);

public sealed record StockWeek(DateOnly WeekStart, decimal In, decimal Out, decimal Closing);

/// <summary>Expected stock of one item at the end of each week if the plan is followed.</summary>
public sealed record StockProjection(int ItemId, string ItemCode, decimal OnHand, decimal SafetyStock, IReadOnlyList<StockWeek> Weeks);

public sealed record Plan(
    DateOnly Date, IReadOnlyList<OrderPlan> Orders, IReadOnlyList<PlannedJob> Jobs, IReadOnlyList<PlannedPurchase> Purchases,
    IReadOnlyList<ShipmentUse> Shipments, IReadOnlyList<CapacityLoad> Capacity, IReadOnlyList<StockProjection> Stock);

/// <summary>
/// Material planning across all BOM levels. Orders are served by promised date. Each need takes stock first, then
/// open shipments, then a new job or purchase. Needs are dated backwards from delivery, so nothing is ordered
/// earlier than it has to be; real dates then run forwards from when components arrive, so one late part moves
/// everything above it. The plan runs twice: the second pass aims at the dates the first pass found achievable,
/// so when an order is late anyway its other parts are not bought early and left waiting in the warehouse.
/// Capacity is reported but does not move dates.
/// </summary>
public sealed class Planner
{
    private sealed class Supply
    {
        public required string Reference;
        public required DateOnly Available;
        public required decimal Free;
        public OpenShipment? Shipment;
        public DelayCause? Cause;
        public bool Committed;
        public DateOnly? NeededBy;
        public readonly List<Peg> Pegs = [];
    }

    /// <param name="Cause">Null when the date could still be brought forward.</param>
    private readonly record struct Outcome(DateOnly Available, DelayCause? Cause);

    private readonly PlanningData _data;
    private readonly DateOnly _today;
    private readonly Scenario _scenario;
    private readonly WorkCalendar _calendar;
    private readonly Bom _bom;
    private readonly Dictionary<int, Item> _items;
    private readonly Dictionary<int, WorkCenter> _workCenters;
    private readonly ILookup<int, RoutingStep> _routing;
    private readonly Dictionary<int, List<Supply>> _supplies = [];
    private readonly List<(PlannedJob Job, Supply Supply)> _jobs = [];
    private readonly List<(PlannedPurchase Purchase, Supply Supply)> _purchases = [];
    private readonly List<(int ItemId, DateOnly Date, decimal Change)> _movements = [];

    private Planner(PlanningData data, DateOnly today, Scenario scenario)
    {
        (_data, _today, _scenario) = (data, today, scenario);
        _calendar = new WorkCalendar(data.Holidays, data.WorkingSaturdays);
        _bom = new Bom(data.BomLines, today);
        _items = data.Items.ToDictionary(i => i.Id);
        _workCenters = data.WorkCenters.ToDictionary(w => w.Id);
        _routing = data.RoutingSteps.OrderBy(s => s.Sequence).ToLookup(s => s.ItemId);
        foreach (var item in data.Items) _supplies[item.Id] = [];
        foreach (var (itemId, qty) in data.Stock.Where(s => s.Value > 0))
            AddSupply(itemId, new Supply { Reference = "STOCK", Available = today, Free = qty, Committed = true });
        foreach (var s in data.Shipments.Where(s => s.Quantity > 0))
            AddSupply(s.ItemId, new Supply { Reference = s.Reference, Available = Usable(s), Free = s.Quantity, Shipment = s, Committed = true });
    }

    public static Plan Run(PlanningData data, DateOnly today, Scenario? scenario = null)
    {
        scenario ??= Scenario.None;
        var promised = data.Orders.ToDictionary(o => o.Id, o => o.PromisedDate);
        var achievable = new Planner(data, today, scenario).Run(promised).Orders.ToDictionary(o => o.OrderId, o => o.ExpectedDate);
        return new Planner(data, today, scenario).Run(achievable);
    }

    private Plan Run(IReadOnlyDictionary<int, DateOnly> targets)
    {
        ScheduleOpenJobs();
        var outcomes = new List<(OrderDemand Order, DateOnly Expected, DelayCause? Cause)>();
        foreach (var order in _data.Orders.OrderBy(o => o.PromisedDate).ThenBy(o => o.Number, StringComparer.Ordinal))
        {
            var shipBy = targets[order.Id].AddDays(-order.DeliveryDays);
            var ready = Fulfil(_items[order.ItemId], order.Quantity, shipBy, order.Number, []);
            var ship = Max(ready.Available, shipBy);
            _movements.Add((order.ItemId, ship, -Rounded(_items[order.ItemId], order.Quantity)));
            outcomes.Add((order, ship.AddDays(order.DeliveryDays), ready.Cause));
        }
        ReplenishSafetyStock();

        var extraCosts = ExtraCostByOrder();
        var costing = new Costing(_data, _today, _scenario.ExchangeRateChangePct);
        var orders = outcomes.Select(o => PlanOrder(o.Order, o.Expected, o.Cause, costing, extraCosts.GetValueOrDefault(o.Order.Number))).ToList();
        return new Plan(_today, orders,
            _jobs.Select(j => j.Job with { Pegs = Pegs(j.Supply), WaitingFor = WaitingFor(j.Job, j.Supply, orders) })
                .OrderBy(j => j.Start).ThenBy(j => j.Reference, StringComparer.Ordinal).ToList(),
            _purchases.Select(p => p.Purchase with { Pegs = Pegs(p.Supply) })
                .OrderBy(p => p.OrderDate).ThenBy(p => p.Reference, StringComparer.Ordinal).ToList(),
            ShipmentUses(), CapacityLoads(), StockProjections());
    }

    private void AddSupply(int itemId, Supply supply)
    {
        _supplies[itemId].Add(supply);
        _movements.Add((itemId, supply.Available, supply.Free));
    }

    private DateOnly Usable(OpenShipment s)
    {
        var eta = _scenario.ShipmentEta?.GetValueOrDefault(s.Id, s.Eta) ?? s.Eta;
        if (eta < _today) eta = _today; // overdue but not received: it cannot arrive in the past
        return _calendar.NextWorkingDay(eta.AddDays(s.CustomsDays + _items[s.ItemId].InboundDays));
    }

    private static decimal Rounded(Item item, decimal quantity) => item.WholeUnits ? Math.Ceiling(quantity) : quantity;

    private Outcome Fulfil(Item item, decimal quantity, DateOnly neededBy, string? order, IReadOnlyList<string> path)
    {
        path = [.. path, item.Code];
        var result = new Outcome(_today, null);
        void Consider(DateOnly available, DelayCause? cause)
        {
            if (available > result.Available || result.Cause is null && available == result.Available) result = new Outcome(available, cause);
        }

        var left = Rounded(item, quantity);
        // A new purchase cannot arrive before this, so waiting for a planned one until then costs nothing.
        var latestUseful = item.Type == ItemType.Buy ? Max(neededBy, NewPurchaseAvailable(item, _today)) : neededBy;
        foreach (var supply in _supplies[item.Id].Where(s => s.Free > 0 && (s.Committed || s.Available <= latestUseful))
                     .OrderByDescending(s => s.Committed).ThenBy(s => s.Available).ToList())
        {
            if (left <= 0) break;
            var take = Math.Min(left, supply.Free);
            Take(supply, take, neededBy, order);
            left -= take;
            Consider(supply.Available, supply.Shipment is null
                ? supply.Cause is { } c ? c with { Path = [.. path, .. c.Path.Skip(c.Path.ToList().IndexOf(item.Code) + 1)] } : null
                : new DelayCause(DelayReason.Shipment, supply.Reference, supply.Available, path));
        }
        if (left > 0)
        {
            var supply = CreateSupply(item, left, neededBy, order, path);
            Take(supply, left, neededBy, order);
            Consider(supply.Available, supply.Cause);
        }
        return result;
    }

    private static void Take(Supply supply, decimal quantity, DateOnly neededBy, string? order)
    {
        supply.Free -= quantity;
        supply.Pegs.Add(new Peg(order, quantity));
        if (supply.NeededBy is not { } earliest || neededBy < earliest) supply.NeededBy = neededBy;
    }

    private Supply CreateSupply(Item item, decimal quantity, DateOnly neededBy, string? order, IReadOnlyList<string> path)
    {
        if (item.Type == ItemType.Buy)
            return Buy(item, _data.Supply.GetValueOrDefault(item.Id)?.OrderQuantity(quantity) ?? quantity, neededBy, path);
        var lot = item.JobLotSize > 0 ? Math.Ceiling(quantity / item.JobLotSize) * item.JobLotSize : quantity;
        return Make(item, lot, _calendar.Add(neededBy, -ProductionDays(item, lot)), order, path);
    }

    private Supply Buy(Item item, decimal quantity, DateOnly neededBy, IReadOnlyList<string> path)
    {
        var latest = _calendar.PreviousWorkingDay(_calendar.PreviousWorkingDay(neededBy).AddDays(-ReplenishmentDays(item)));
        var urgent = latest <= _today;
        var orderDate = Max(_today, latest);
        var available = NewPurchaseAvailable(item, orderDate);
        var reference = $"PP-{_purchases.Count + 1:000}";
        var supply = new Supply
        {
            Reference = reference, Available = available, Free = quantity,
            Cause = urgent ? new DelayCause(DelayReason.PurchaseLeadTime, reference, available, path) : null,
        };
        _purchases.Add((new PlannedPurchase(reference, item.Id, item.Code, quantity, orderDate, available, urgent, []), supply));
        AddSupply(item.Id, supply);
        return supply;
    }

    /// <summary>Released jobs come first: their components are spoken for. Component jobs go before the jobs that use them.</summary>
    private void ScheduleOpenJobs()
    {
        var depth = _bom.ParentsFirst(_data.Items.Select(i => i.Id)).Select((id, index) => (id, index)).ToDictionary(x => x.id, x => -x.index);
        foreach (var job in _data.Jobs.OrderBy(j => depth[j.ItemId]).ThenBy(j => j.PlannedStart).ThenBy(j => j.Id))
        {
            var item = _items[job.ItemId];
            Make(item, job.Quantity, Max(_today, job.PlannedStart), job.Reference, [item.Code], job);
        }
    }

    private Supply Make(Item item, decimal quantity, DateOnly latestStart, string? order, IReadOnlyList<string> path, OpenJob? open = null)
    {
        var duration = ProductionDays(item, quantity);
        var earliestStart = _calendar.NextWorkingDay(_today);
        var start = Max(earliestStart, latestStart);
        DelayCause? cause = null;
        var used = new List<(int ItemId, decimal Quantity)>();
        foreach (var line in _bom.Components(item.Id))
        {
            var component = _items[line.ComponentId];
            var needed = Rounded(component, quantity * line.Quantity * (1 + line.ScrapPct / 100));
            var ready = Fulfil(component, needed, latestStart, order, path);
            used.Add((component.Id, needed));
            if (ready.Available > start || ready.Available == start && cause is null) cause = ready.Cause;
            start = Max(start, ready.Available);
        }
        start = _calendar.NextWorkingDay(start);
        var finish = _calendar.Add(start, duration);
        var reference = open?.Reference ?? $"PJ-{_jobs.Count(j => j.Job.OpenJobId is null) + 1:000}";
        if (cause is null && start == earliestStart) cause = new DelayCause(DelayReason.ProductionTime, reference, finish, path);
        var supply = new Supply { Reference = reference, Available = finish, Free = quantity, Cause = cause, Committed = open is not null };
        _jobs.Add((new PlannedJob(reference, item.Id, item.Code, quantity, start, finish, open?.Id, null, []), supply));
        AddSupply(item.Id, supply);
        foreach (var (itemId, qty) in used) _movements.Add((itemId, start, -qty));
        return supply;
    }

    private DateOnly NewPurchaseAvailable(Item item, DateOnly orderDate) =>
        _calendar.NextWorkingDay(orderDate.AddDays(ReplenishmentDays(item)));

    private int ReplenishmentDays(Item item) => item.InboundDays +
        (_data.Supply.GetValueOrDefault(item.Id) is { } o ? o.LeadTimeDays + o.TransitDays + o.CustomsDays : 0);

    private int ProductionDays(Item item, decimal quantity)
    {
        decimal inHouse = 0;
        var subcontract = 0;
        foreach (var s in _routing[item.Id])
        {
            if (s.WorkCenterId is { } wc) inHouse += Hours(s, quantity) / _workCenters[wc].HoursPerDay;
            else subcontract += s.SubcontractDays;
        }
        return Math.Max(1, (int)Math.Ceiling(inHouse) + subcontract);
    }

    private static decimal Hours(RoutingStep step, decimal quantity) => step.SetupHours + step.RunHoursPerUnit * quantity;

    /// <summary>
    /// Orders may use safety stock; this proposes refilling it for the day it would run short.
    /// Parents go first, so the components they use are counted.
    /// </summary>
    private void ReplenishSafetyStock()
    {
        foreach (var item in _bom.ParentsFirst(_data.Items.Select(i => i.Id)).Select(id => _items[id]).Where(i => i.SafetyStock > 0))
        {
            var missing = item.SafetyStock - _supplies[item.Id].Sum(s => s.Free);
            if (missing <= 0) continue;
            decimal balance = 0;
            var shortFrom = _today;
            foreach (var day in _movements.Where(m => m.ItemId == item.Id).GroupBy(m => m.Date).OrderBy(g => g.Key))
            {
                balance += day.Sum(m => m.Change);
                shortFrom = day.Key;
                if (balance < item.SafetyStock) break;
            }
            Take(CreateSupply(item, missing, shortFrom, null, [item.Code]), missing, shortFrom, null);
        }
    }

    private Dictionary<string, decimal> ExtraCostByOrder()
    {
        var result = new Dictionary<string, decimal>();
        foreach (var supply in _supplies.Values.SelectMany(s => s))
        {
            if (supply.Shipment is not { } shipment) continue;
            var extra = shipment.ExtraCostTry + (_scenario.ShipmentExtraCostTry?.GetValueOrDefault(shipment.Id) ?? 0);
            var pegs = Pegs(supply).Where(p => p.OrderNumber is not null).ToList();
            if (extra == 0 || pegs.Count == 0) continue;
            var total = pegs.Sum(p => p.Quantity);
            foreach (var peg in pegs)
                result[peg.OrderNumber!] = result.GetValueOrDefault(peg.OrderNumber!) + extra * peg.Quantity / total;
        }
        return result;
    }

    private OrderPlan PlanOrder(OrderDemand o, DateOnly expected, DelayCause? cause, Costing costing, decimal extraCost)
    {
        var late = Math.Max(0, expected.DayNumber - o.PromisedDate.DayNumber);
        decimal? revenue = null, penalty = null, margin = null, marginPct = null;
        CostBreakdown? cost = null;
        SellingCost? selling = null;
        string? problem = null;
        try
        {
            revenue = costing.ToTry(o.Quantity * o.UnitPrice, o.Currency);
            penalty = revenue * Math.Min(late * o.PenaltyPctPerDay, o.PenaltyCapPct) / 100;
            cost = costing.Cost(o.ItemId, o.Quantity);
            selling = costing.Selling(o.Delivery, revenue.Value);
            margin = revenue - cost.Total - selling.Total - penalty - extraCost;
            marginPct = revenue == 0 ? null : margin / revenue * 100;
        }
        catch (MissingCostDataException e)
        {
            problem = e.Message;
        }
        return new OrderPlan(o.Id, o.Number, o.Customer, o.ItemId, _items[o.ItemId].Code, o.Quantity, o.RequestedDate, o.PromisedDate,
            expected, late, late > 0 ? cause : null, revenue, cost, selling, penalty, extraCost, margin, marginPct, problem);
    }

    private string? WaitingFor(PlannedJob job, Supply supply, List<OrderPlan> orders) => orders
        .Where(o => Pegs(supply).Any(p => p.OrderNumber == o.Number))
        .Select(o => o.Cause)
        .FirstOrDefault(c => c is not null && c.Reason != DelayReason.ProductionTime && c.Path.Contains(job.ItemCode))?.Reference;

    private List<ShipmentUse> ShipmentUses() => _supplies.Values.SelectMany(s => s).Where(s => s.Shipment is not null)
        .Select(s => new ShipmentUse(s.Shipment!.Id, s.Reference, s.Available, s.NeededBy,
            s.NeededBy is { } n ? Math.Max(0, n.DayNumber - s.Available.DayNumber) : 0, Pegs(s), s.Free))
        .OrderBy(s => s.Usable).ThenBy(s => s.Reference, StringComparer.Ordinal).ToList();

    /// <summary>Rough check: each job's hours are spread evenly over its working days.</summary>
    private List<CapacityLoad> CapacityLoads()
    {
        var load = new Dictionary<(int WorkCenter, DateOnly Date), decimal>();
        foreach (var (job, _) in _jobs)
        {
            var days = new List<DateOnly>();
            for (var d = job.Start; d < job.Finish; d = d.AddDays(1))
                if (_calendar.IsWorkingDay(d)) days.Add(d);
            foreach (var step in _routing[job.ItemId])
            {
                if (step.WorkCenterId is not { } wc) continue;
                foreach (var day in days)
                    load[(wc, day)] = load.GetValueOrDefault((wc, day)) + Hours(step, job.Quantity) / days.Count;
            }
        }
        var lastWeek = WeekStart(_jobs.Count == 0 ? _today : _jobs.Max(j => j.Job.Finish));
        return _data.WorkCenters.Select(center =>
        {
            var days = new List<CapacityDay>();
            for (var d = _today; d < lastWeek.AddDays(7); d = d.AddDays(1))
            {
                var working = _calendar.IsWorkingDay(d);
                days.Add(new CapacityDay(d, working, load.GetValueOrDefault((center.Id, d)), working ? center.HoursPerDay : 0));
            }
            var weeks = days.GroupBy(d => WeekStart(d.Date)).Select(w =>
            {
                var saturday = w.FirstOrDefault(d => d.Date.DayOfWeek == DayOfWeek.Saturday);
                var canAdd = saturday is { Working: false } && !_data.Holidays.Contains(saturday.Date);
                return new CapacityWeek(w.Key, w.Sum(d => d.PlannedHours), w.Sum(d => d.AvailableHours), canAdd ? center.HoursPerDay : 0);
            }).ToList();
            return new CapacityLoad(center.Id, days, weeks);
        }).ToList();
    }

    private List<StockProjection> StockProjections()
    {
        var last = WeekStart(_movements.Count == 0 ? _today : _movements.Max(m => m.Date));
        var byItem = _movements.ToLookup(m => m.ItemId);
        var result = new List<StockProjection>();
        foreach (var item in _data.Items)
        {
            var onHand = Math.Max(0, _data.Stock.GetValueOrDefault(item.Id));
            var balance = 0m;
            var weeks = new List<StockWeek>();
            for (var week = WeekStart(_today); week <= last; week = week.AddDays(7))
            {
                var changes = byItem[item.Id].Where(m => WeekStart(m.Date) == week).Select(m => m.Change).ToList();
                balance += changes.Sum();
                var opening = week == WeekStart(_today) ? onHand : 0; // recorded as a movement today, but not a receipt
                weeks.Add(new StockWeek(week, changes.Where(c => c > 0).Sum() - opening, -changes.Where(c => c < 0).Sum(), balance));
            }
            result.Add(new StockProjection(item.Id, item.Code, onHand, item.SafetyStock, weeks));
        }
        return result;
    }

    private static DateOnly WeekStart(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));
    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    /// <summary>
    /// The orders a supply serves. A released job stands in for its orders when it takes components,
    /// so its share is passed on to the orders that take the job's output.
    /// </summary>
    private List<Peg> Pegs(Supply supply) => Resolve(supply.Pegs)
        .GroupBy(p => p.OrderNumber).Select(g => new Peg(g.Key, g.Sum(p => p.Quantity))).ToList();

    private IEnumerable<Peg> Resolve(IEnumerable<Peg> pegs)
    {
        foreach (var peg in pegs)
        {
            var job = peg.OrderNumber is null ? default : _jobs.FirstOrDefault(j => j.Job.OpenJobId is not null && j.Job.Reference == peg.OrderNumber);
            if (job.Supply is null)
            {
                yield return peg;
                continue;
            }
            foreach (var p in Resolve(job.Supply.Pegs)) yield return p with { Quantity = peg.Quantity * p.Quantity / job.Job.Quantity };
            if (job.Supply.Free > 0) yield return new Peg(null, peg.Quantity * job.Supply.Free / job.Job.Quantity);
        }
    }
}
