namespace Erp.Core;

/// <summary>What an employee costs the company in total for a month, wage and employer contributions included.</summary>
public sealed record EmployeeCost(int EmployeeId, decimal MonthlyCostTry, decimal WorkedHoursPerMonth, DateOnly ValidFrom, DateOnly? ValidTo)
{
    public decimal HourlyTry => MonthlyCostTry / WorkedHoursPerMonth;
}

/// <param name="ShiftExtraPct">Extra pay for the shift, such as a night shift, added on top of any overtime.</param>
public sealed record WorkedTime(int EmployeeId, int WorkCenterId, DateOnly Date, decimal Hours, bool Overtime, decimal ShiftExtraPct = 0);

public sealed record JobCostLine(int EmployeeId, decimal Hours, decimal CostTry);

public sealed record ActualJobCost(decimal Material, decimal Labour, decimal Machine, decimal Subcontract, decimal Overhead, decimal Hours, IReadOnlyList<JobCostLine> Employees)
{
    public decimal Total => Material + Labour + Machine + Subcontract + Overhead;
}

public static class JobCosting
{
    public static ActualJobCost Actual(
        IEnumerable<WorkedTime> times, IReadOnlyList<EmployeeCost> wages, IReadOnlyList<WorkCenterRate> rates,
        decimal materialTry, decimal subcontractTry, decimal overheadPct, decimal overtimePct, IReadOnlyList<OverheadRate>? overheadRates = null)
    {
        decimal machine = 0, overhead = 0;
        var lines = new List<JobCostLine>();
        foreach (var t in times)
        {
            var wage = wages.Where(w => w.EmployeeId == t.EmployeeId && Validity.Covers(w.ValidFrom, w.ValidTo, t.Date)).MaxBy(w => w.ValidFrom)
                ?? throw new MissingCostDataException($"No pay recorded for employee {t.EmployeeId} on {t.Date:yyyy-MM-dd}");
            var rate = rates.Where(r => r.WorkCenterId == t.WorkCenterId && Validity.Covers(r.ValidFrom, r.ValidTo, t.Date)).MaxBy(r => r.ValidFrom)
                ?? throw new MissingCostDataException($"No machine rate for work centre {t.WorkCenterId} on {t.Date:yyyy-MM-dd}");
            lines.Add(new JobCostLine(t.EmployeeId, t.Hours, t.Hours * wage.HourlyTry * (1 + ((t.Overtime ? overtimePct : 0) + t.ShiftExtraPct) / 100)));
            machine += t.Hours * rate.MachinePerHourTry;
            overhead += OverheadRate.Charge(overheadRates ?? [], overheadPct, t.WorkCenterId, t.Date, t.Hours, lines[^1].CostTry + t.Hours * rate.MachinePerHourTry);
        }
        var labour = lines.Sum(l => l.CostTry);
        return new ActualJobCost(materialTry, labour, machine, subcontractTry, overhead, lines.Sum(l => l.Hours),
            lines.GroupBy(l => l.EmployeeId).Select(g => new JobCostLine(g.Key, g.Sum(l => l.Hours), g.Sum(l => l.CostTry))).ToList());
    }
}
