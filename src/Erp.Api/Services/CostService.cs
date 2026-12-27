using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

/// <summary>What one department cost in a month, in TRY.</summary>
/// <param name="Booked">Bills and expenses.</param>
/// <param name="Wages">Of support and management, without hours they worked on jobs. Production wages reach the products through the hours on jobs.</param>
/// <param name="Parts">Spare parts that maintenance took from stock for its machines.</param>
public record DepartmentMonth(int DepartmentId, DateOnly Month, decimal Booked, decimal Wages, decimal Parts)
{
    public decimal Total => Booked + Wages + Parts;
}

/// <param name="PaidHours">Hours the people of the department are paid for.</param>
/// <param name="IdleWages">Wages of the paid hours that nobody worked on a job. They are in no product.</param>
public record ProductionMonth(int DepartmentId, DateOnly Month, OverheadBalance Amounts, decimal PaidHours, decimal IdleWages);

/// <param name="NotShared">Support costs that no production department carries.</param>
/// <param name="Problems">Missing rates and wages. The amounts they belong to are not counted.</param>
public record CostPicture(DateOnly From, DateOnly To, List<DepartmentMonth> Departments, List<ProductionMonth> Production, List<DepartmentCost> NotShared, decimal ManagementTry, List<string> Problems)
{
    /// <summary>Spent on production and in no job. Negative when the jobs were charged more than was spent.</summary>
    public decimal NotCharged => Production.Sum(p => p.Amounts.NotCharged) + NotShared.Sum(n => n.AmountTry);
    public decimal IdleWages => Production.Sum(p => p.IdleWages);
}

/// <summary>Collects the costs of the departments and compares them with what the jobs were charged. Everything is counted from the records.</summary>
public class CostService(ErpDb db, JobCostService jobs)
{
    /// <param name="from">The first day of a month.</param>
    public async Task<CostPicture> Load(DateOnly from, DateOnly to, PlanningData data)
    {
        var months = new List<DateOnly>();
        for (var m = from; m <= to; m = m.AddMonths(1)) months.Add(m);
        var problems = new List<string>();
        var departments = await db.Departments.AsNoTracking().OrderBy(d => d.Id).ToListAsync();
        var rates = await db.ExchangeRates.AsNoTracking().ToListAsync();

        var booked = (await db.CostEntries.AsNoTracking().Include(c => c.Bill).Where(c => c.Date >= from && c.Date <= to && (c.Bill == null || c.Bill.CancelledOn == null)).ToListAsync())
            .Select(c => new DepartmentCost(c.DepartmentId, Month(c.Date), Try(c.Amount, c.Bill?.Currency ?? "TRY", c.Date, rates, problems))).ToLookup(c => (c.DepartmentId, c.Month), c => c.AmountTry);
        var spares = (await db.MaintenanceJobs.Where(m => m.Status == MaintenanceStatus.Done && m.DoneOn >= from && m.DoneOn <= to && m.PartsCostTry > 0)
            .Select(m => new { DoneOn = m.DoneOn!.Value, m.PartsCostTry, Department = db.WorkCenters.Where(w => w.Id == m.Machine!.Line!.WorkCenterId).Select(w => w.DepartmentId).First() }).ToListAsync()).ToLookup(m => (m.Department, Month(m.DoneOn)), m => m.PartsCostTry);

        var pay = await jobs.Pay();
        var people = (await db.Employees.AsNoTracking().ToListAsync()).Where(e => e.Active || e.LeftOn is not null).ToLookup(e => e.DepartmentId);
        // Someone who left is paid until that day.
        decimal Paid(Employee e, DateOnly month, Func<EmployeeCost, EmployeeCost> of) =>
            Overheads.Wages(pay.Where(p => p.EmployeeId == e.Id).Select(of), month, new[] { month.AddMonths(1).AddDays(-1), to, e.LeftOn ?? to }.Min());
        decimal PaidHours(Employee e, DateOnly month) => Paid(e, month, p => p with { MonthlyCostTry = p.WorkedHoursPerMonth });

        var times = await db.TimeEntries.AsNoTracking().Where(t => t.Date >= from && t.Date <= to).ToListAsync();
        var worked = times.Where(t => !t.Overtime).ToLookup(t => (t.EmployeeId, Month(t.Date)), t => t.Hours);
        // The jobs already carry the wages of the hours worked on them, whichever department the person belongs to.
        decimal Idle(int department, DateOnly month) => people[department].Sum(e => Overheads.IdleWages(Paid(e, month, p => p), PaidHours(e, month), worked[(e.Id, month)].Sum()));

        var costs = (from d in departments from m in months
                     select new DepartmentMonth(d.Id, m, booked[(d.Id, m)].Sum(), d.Type == DepartmentType.Production ? 0 : Idle(d.Id, m), spares[(d.Id, m)].Sum())).ToList();

        var type = departments.ToDictionary(d => d.Id, d => d.Type);
        var shares = await db.CostShares.Select(s => new CostShare(s.FromDepartmentId, s.ToDepartmentId, s.Pct, s.ValidFrom, s.ValidTo)).ToListAsync();
        var (moved, left) = Overheads.Share(costs.Where(c => type[c.DepartmentId] == DepartmentType.Support && c.Total != 0).Select(c => new DepartmentCost(c.DepartmentId, c.Month, c.Total)), shares);

        var overtime = await db.Settings.Select(s => s.OvertimePct).SingleAsync();
        var shifts = await db.Shifts.ToDictionaryAsync(s => s.Id, s => s.ExtraPayPct);
        var departmentOf = await db.WorkCenters.ToDictionaryAsync(w => w.Id, w => w.DepartmentId);
        var charged = new Dictionary<(int, DateOnly), (decimal Hours, decimal Machine, decimal Overhead)>();
        foreach (var g in times.GroupBy(t => (Department: departmentOf[t.WorkCenterId], Month: Month(t.Date), t.EmployeeId, t.WorkCenterId)))
        {
            var key = (g.Key.Department, g.Key.Month);
            var sum = charged.GetValueOrDefault(key);
            try
            {
                var cost = JobCosting.Actual(g.Select(t => JobCostService.Worked(t, shifts)), pay, data.WorkCenterRates, 0, 0, data.OverheadPct, overtime, data.OverheadRates);
                charged[key] = (sum.Hours + cost.Hours, sum.Machine + cost.Machine, sum.Overhead + cost.Overhead);
            }
            catch (MissingCostDataException e) { problems.Add(e.Message); }
        }
        var production = costs.Where(c => type[c.DepartmentId] == DepartmentType.Production).Select(c =>
        {
            var (hours, machine, overhead) = charged.GetValueOrDefault((c.DepartmentId, c.Month));
            return new ProductionMonth(c.DepartmentId, c.Month, new(c.Total, moved.Where(m => m.DepartmentId == c.DepartmentId && m.Month == c.Month).Sum(m => m.AmountTry), hours, machine, overhead),
                people[c.DepartmentId].Sum(e => PaidHours(e, c.Month)), Idle(c.DepartmentId, c.Month));
        }).ToList();
        return new(from, to, costs, production, left, costs.Where(c => type[c.DepartmentId] == DepartmentType.Management).Sum(c => c.Total), problems.Distinct().ToList());
    }

    public static DateOnly Month(DateOnly d) => new(d.Year, d.Month, 1);

    /// <summary>At the rate of that day.</summary>
    public static decimal Try(decimal amount, string currency, DateOnly on, IEnumerable<ExchangeRateRow> rates, List<string> problems)
    {
        if (currency == "TRY") return amount;
        if (rates.Where(r => r.Currency == currency && Validity.Covers(r.ValidFrom, r.ValidTo, on)).MaxBy(r => r.ValidFrom) is { } rate) return amount * rate.RateToTry;
        problems.Add($"{currency} · {on:yyyy-MM-dd}");
        return 0;
    }
}
