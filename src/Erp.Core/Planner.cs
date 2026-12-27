namespace Erp.Core;

/// <summary>Links a supply to the customer order it serves. A null order means safety stock.</summary>
public sealed record Peg(string? OrderNumber, decimal Quantity)
{
    /// <summary>Stands in for an order number when something is bought for expected sales.</summary>
    public const string Forecast = "FORECAST";
}

/// <param name="OpenJobId">Set when the job is already released; null when it is only proposed.</param>
/// <param name="Stages">Where the job is, and when, in the order of its steps.</param>
/// <param name="WaitingFor">The late shipment or purchase holding this job up, if any.</param>
public sealed record PlannedJob(
    string Reference, int ItemId, string ItemCode, decimal Quantity, DateOnly Start, DateOnly Finish,
    int? OpenJobId, string? WaitingFor, IReadOnlyList<JobStage> Stages, IReadOnlyList<Peg> Pegs);

/// <param name="LineId">Null while the job is at a subcontractor.</param>
/// <param name="To">Last day at this place.</param>
public sealed record JobStage(int? LineId, DateOnly From, DateOnly To);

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

/// <summary>How busy one production line is.</summary>
public sealed record CapacityLoad(int WorkCenterId, int LineId, IReadOnlyList<CapacityDay> Days, IReadOnlyList<CapacityWeek> Weeks);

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
/// Each job goes to the line where it fits best at that moment, unless a person chose the line. How busy a line is
/// is reported but does not move dates. Expected sales come last: they use what is left over and only buy parts with a long lead time.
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
    private readonly Dictionary<DateOnly, Bom> _boms = [];
    private readonly Dictionary<int, Item> _items;
    private readonly Dictionary<int, WorkCenter> _workCenters;
    private readonly Dictionary<int, WorkCalendar> _lineCalendars;
    private readonly Dictionary<(int LineId, DateOnly Date), decimal> _lineLoad = [];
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
        _lineCalendars = data.WorkCenters.SelectMany(w => w.Lines).ToDictionary(l => l.Id, l => new WorkCalendar(data.Holidays, data.WorkingSaturdays, l.Exceptions));
        _routing = data.RoutingSteps.OrderBy(s => s.Sequence).ToLookup(s => s.ItemId);
        // Without a line that has hours, a step could never end.
        foreach (var center in data.RoutingSteps.Concat(data.Jobs.SelectMany(j => j.StepsLeft ?? [])).Select(s => s.WorkCenterId).OfType<int>().Distinct().Select(id => _workCenters[id]))
            if (center.Lines.Count == 0 || center.Lines.Any(l => l.HoursPerDay <= 0)) throw new InvalidOperationException($"Work centre {center.Code} has no line with working hours");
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
        BuyForForecast();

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
        var steps = _routing[item.Id].ToList();
        var lines = ChooseLines(steps, lot, neededBy, null, null);
        return Make(item, lot, LatestStart(steps, lot, lines, neededBy), steps, lines, order, path);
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
            var start = Max(_today, job.PlannedStart);
            var steps = job.StepsLeft ?? _routing[item.Id].ToList();
            Make(item, job.Quantity, start, steps, ChooseLines(steps, job.Quantity, null, start, job.Lines), job.Reference, [item.Code], job);
        }
    }

    private Supply Make(Item item, decimal quantity, DateOnly latestStart, IReadOnlyList<RoutingStep> steps, IReadOnlyDictionary<int, Line> lines, string? order, IReadOnlyList<string> path, OpenJob? open = null)
    {
        var earliestStart = Schedule(steps, quantity, lines, _today).Start;
        var start = Max(earliestStart, latestStart);
        DelayCause? cause = null;
        var used = new List<(int ItemId, decimal Quantity)>();
        foreach (var line in open is { PartsTaken: true } ? [] : open?.Components ?? BomOn(Max(_today, latestStart)).Components(item.Id))
        {
            var component = _items[line.ComponentId];
            var needed = Rounded(component, quantity * line.Quantity * (1 + line.ScrapPct / 100));
            var ready = Fulfil(component, needed, latestStart, order, path);
            used.Add((component.Id, needed));
            if (ready.Available > start || ready.Available == start && cause is null) cause = ready.Cause;
            start = Max(start, ready.Available);
        }
        var schedule = Schedule(steps, quantity, lines, start);
        (start, var finish) = (schedule.Start, schedule.Finish);
        foreach (var (key, hours) in schedule.Load) _lineLoad[key] = _lineLoad.GetValueOrDefault(key) + hours;
        var reference = open?.Reference ?? $"PJ-{_jobs.Count(j => j.Job.OpenJobId is null) + 1:000}";
        if (cause is null && start == earliestStart) cause = new DelayCause(DelayReason.ProductionTime, reference, finish, path);
        var supply = new Supply { Reference = reference, Available = finish, Free = quantity, Cause = cause, Committed = open is not null };
        _jobs.Add((new PlannedJob(reference, item.Id, item.Code, quantity, start, finish, open?.Id, null, schedule.Stages, []), supply));
        AddSupply(item.Id, supply);
        foreach (var (itemId, qty) in used) _movements.Add((itemId, start, -qty));
        return supply;
    }

    /// <summary>A job uses the BOM version that is valid when it starts, not the one valid today.</summary>
    private Bom BomOn(DateOnly date) => _boms.TryGetValue(date, out var bom) ? bom : _boms[date] = new Bom(_data.BomLines, date);

    private DateOnly NewPurchaseAvailable(Item item, DateOnly orderDate) =>
        _calendar.NextWorkingDay(orderDate.AddDays(ReplenishmentDays(item)));

    private int ReplenishmentDays(Item item) => item.InboundDays +
        (_data.Supply.GetValueOrDefault(item.Id) is { } o ? o.LeadTimeDays + o.TransitDays + o.CustomsDays : 0);

    private sealed record JobSchedule(DateOnly Start, DateOnly Finish, IReadOnlyList<JobStage> Stages, IReadOnlyDictionary<(int LineId, DateOnly Date), decimal> Load);

    /// <summary>
    /// Walks through the steps in order. Each uses the free hours of its line, day by day, on the line's own calendar;
    /// the next step goes on the same day if there is time left. The finish is the first working day after the last step.
    /// </summary>
    private JobSchedule Schedule(IReadOnlyList<RoutingStep> steps, decimal quantity, IReadOnlyDictionary<int, Line> lines, DateOnly from)
    {
        var stages = new List<JobStage>();
        var load = new Dictionary<(int LineId, DateOnly Date), decimal>();
        DateOnly? start = null;
        var day = from;
        var dayUsed = 0m; // part of the day that has passed
        void NextDay() => (day, dayUsed) = (day.AddDays(1), 0);
        foreach (var step in steps)
        {
            DateOnly begin;
            DateOnly end;
            if (step.WorkCenterId is not { } center)
            {
                if (step.SubcontractDays == 0) continue;
                if (dayUsed > 0) NextDay();
                begin = day = _calendar.NextWorkingDay(day);
                end = _calendar.Add(begin, step.SubcontractDays - 1);
                day = end.AddDays(1);
                stages.Add(new JobStage(null, begin, end));
                start ??= begin;
                continue;
            }
            var line = lines[center];
            var calendar = _lineCalendars[line.Id];
            var left = Hours(step, quantity);
            if (left <= 0) continue;
            if (!calendar.IsWorkingDay(day)) (day, dayUsed) = (calendar.NextWorkingDay(day), 0);
            begin = end = day;
            while (left > 0)
            {
                if (!calendar.IsWorkingDay(day)) (day, dayUsed) = (calendar.NextWorkingDay(day), 0);
                var open = calendar.Hours(day, line.HoursPerDay);
                var take = Math.Min(left, open * (1 - dayUsed));
                load[(line.Id, day)] = load.GetValueOrDefault((line.Id, day)) + take;
                left -= take;
                end = day;
                dayUsed = left > 0 ? 1 : dayUsed + take / open;
                if (dayUsed >= 0.9999m) NextDay();
            }
            start ??= begin;
            if (stages.Count > 0 && stages[^1].LineId == line.Id) stages[^1] = stages[^1] with { To = end };
            else stages.Add(new JobStage(line.Id, begin, end));
        }
        if (start is null) // nothing to do still takes a day
        {
            start = day = _calendar.NextWorkingDay(day);
            NextDay();
        }
        if (dayUsed > 0) NextDay();
        return new JobSchedule(start.Value, _calendar.NextWorkingDay(day), stages, load);
    }

    private DateOnly LatestStart(IReadOnlyList<RoutingStep> steps, decimal quantity, IReadOnlyDictionary<int, Line> lines, DateOnly neededBy)
    {
        var start = _calendar.PreviousWorkingDay(neededBy);
        neededBy = start;
        do start = start.AddDays(-1);
        while (Schedule(steps, quantity, lines, start) is var s && (s.Start != start || s.Finish > neededBy));
        return start;
    }

    /// <summary>For every work centre the item needs, the line that would be overloaded least; then the one that finishes first.</summary>
    private Dictionary<int, Line> ChooseLines(IReadOnlyList<RoutingStep> steps, decimal quantity, DateOnly? finishBy, DateOnly? startAt, IReadOnlyDictionary<int, int>? chosen)
    {
        var centers = steps.Select(s => s.WorkCenterId).OfType<int>().Distinct().ToList();
        var result = centers.ToDictionary(c => c, c => _workCenters[c].Lines.FirstOrDefault(l => l.Id == chosen?.GetValueOrDefault(c)) ?? _workCenters[c].Lines[0]);
        foreach (var center in centers.Where(c => _workCenters[c].Lines.Count > 1 && result[c].Id != chosen?.GetValueOrDefault(c)))
        {
            result[center] = _workCenters[center].Lines.Select(line =>
            {
                var trial = new Dictionary<int, Line>(result) { [center] = line };
                var schedule = Schedule(steps, quantity, trial, Max(_today, startAt ?? LatestStart(steps, quantity, trial, finishBy!.Value)));
                var overload = schedule.Load.Where(l => l.Key.LineId == line.Id)
                    .Sum(l => Math.Max(0, _lineLoad.GetValueOrDefault(l.Key) + l.Value - _lineCalendars[line.Id].Hours(l.Key.Date, line.HoursPerDay)));
                return (Line: line, Overload: overload, schedule.Finish, Start: schedule.Start.DayNumber);
            }).OrderBy(x => x.Overload).ThenBy(x => x.Finish).ThenByDescending(x => x.Start).ThenBy(x => x.Line.Code, StringComparer.Ordinal).First().Line;
        }
        return result;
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

    /// <summary>
    /// Expected sales take what no order needs, above the safety stock, and buy only parts with a long lead time.
    /// They release no jobs and load no line, because nobody has ordered yet. If a part can no longer arrive in time it is left out:
    /// that sale can only be made from stock.
    /// </summary>
    private void BuyForForecast()
    {
        if (_data.Forecast.Count == 0) return;
        var reserve = _data.Items.ToDictionary(i => i.Id, i => Math.Max(0, i.SafetyStock - _supplies[i.Id].SelectMany(s => s.Pegs).Where(p => p.OrderNumber is null).Sum(p => p.Quantity)));
        void Expect(Item item, decimal quantity, DateOnly neededBy)
        {
            var left = Rounded(item, quantity);
            var used = 0m;
            void Use(Supply supply, decimal most)
            {
                var take = Math.Min(most, Math.Min(left, supply.Free));
                if (take <= 0) return;
                Take(supply, take, neededBy, Peg.Forecast);
                (left, used) = (left - take, used + take);
            }
            var spare = _supplies[item.Id].Sum(s => s.Free) - reserve[item.Id];
            foreach (var supply in _supplies[item.Id].Where(s => s.Free > 0 && s.Available <= neededBy).OrderBy(s => s.Available).ToList())
            {
                var before = used;
                Use(supply, spare);
                spare -= used - before;
            }
            if (left > 0 && item.Type == ItemType.Buy)
            {
                if (ReplenishmentDays(item) >= _data.ForecastLeadDays && NewPurchaseAvailable(item, _today) <= neededBy)
                    Use(Buy(item, _data.Supply.GetValueOrDefault(item.Id)?.OrderQuantity(left) ?? left, neededBy, [item.Code]), left);
            }
            else if (left > 0)
            {
                var steps = _routing[item.Id].ToList();
                var start = LatestStart(steps, left, ChooseLines(steps, left, neededBy, null, null), neededBy);
                if (start >= _today)
                    foreach (var line in BomOn(start).Components(item.Id)) Expect(_items[line.ComponentId], left * line.Quantity * (1 + line.ScrapPct / 100), start);
            }
            if (used > 0) _movements.Add((item.Id, neededBy, -used));
        }
        foreach (var f in _data.Forecast.OrderBy(f => f.Date)) Expect(_items[f.ItemId], f.Quantity, f.Date);
    }

    private Dictionary<string, decimal> ExtraCostByOrder()
    {
        var result = new Dictionary<string, decimal>();
        foreach (var supply in _supplies.Values.SelectMany(s => s))
        {
            if (supply.Shipment is not { } shipment) continue;
            var extra = shipment.ExtraCostTry + (_scenario.ShipmentExtraCostTry?.GetValueOrDefault(shipment.Id) ?? 0);
            var pegs = Pegs(supply).Where(p => p.OrderNumber is not (null or Peg.Forecast)).ToList();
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

    private List<CapacityLoad> CapacityLoads()
    {
        var lastWeek = WeekStart(_jobs.Count == 0 ? _today : _jobs.Max(j => j.Job.Finish));
        return _data.WorkCenters.SelectMany(center => center.Lines.Select(line =>
        {
            var calendar = _lineCalendars[line.Id];
            var days = new List<CapacityDay>();
            for (var d = _today; d < lastWeek.AddDays(7); d = d.AddDays(1))
                days.Add(new CapacityDay(d, calendar.IsWorkingDay(d), _lineLoad.GetValueOrDefault((line.Id, d)), calendar.Hours(d, line.HoursPerDay)));
            var weeks = days.GroupBy(d => WeekStart(d.Date)).Select(w =>
            {
                var saturday = w.FirstOrDefault(d => d.Date.DayOfWeek == DayOfWeek.Saturday);
                var canAdd = saturday is { Working: false } && !_data.Holidays.Contains(saturday.Date);
                return new CapacityWeek(w.Key, w.Sum(d => d.PlannedHours), w.Sum(d => d.AvailableHours), canAdd ? line.HoursPerDay : 0);
            }).ToList();
            return new CapacityLoad(center.Id, line.Id, days, weeks);
        })).ToList();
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
