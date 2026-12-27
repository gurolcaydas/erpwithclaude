namespace Erp.Core;

/// <summary>The part of a support department's costs that a production department carries.</summary>
/// <param name="ValidTo">Exclusive. Null means still valid.</param>
public sealed record CostShare(int FromDepartmentId, int ToDepartmentId, decimal Pct, DateOnly ValidFrom, DateOnly? ValidTo);

public sealed record DepartmentCost(int DepartmentId, DateOnly Month, decimal AmountTry);

/// <summary>What one production department cost in some months, and what the jobs were charged for it.</summary>
/// <param name="Own">Booked to the department itself.</param>
/// <param name="Shared">Its part of the support departments.</param>
/// <param name="Hours">Worked on jobs.</param>
/// <param name="Machine">Charged through the machine rate. The costs above include the machines, so this covers part of them.</param>
/// <param name="Overhead">Charged through the overhead rate.</param>
public sealed record OverheadBalance(decimal Own, decimal Shared, decimal Hours, decimal Machine, decimal Overhead)
{
    public decimal Spent => Own + Shared;
    public decimal Charged => Machine + Overhead;
    /// <summary>Positive: this much was spent and is in no job.</summary>
    public decimal NotCharged => Spent - Charged;

    /// <summary>The overhead rate that would have charged everything. Null when nobody worked on a job.</summary>
    public decimal? SuggestedRate => Hours > 0 ? Math.Round(Math.Max(0, Spent - Machine) / Hours, 2) : null;

    /// <summary>The same if the lines had worked all their hours. A quiet month then does not make every product look expensive.</summary>
    public decimal? RateWhenFull(decimal lineHours) => Hours > 0 && lineHours > 0 ? Math.Round(Math.Max(0, Spent / lineHours - Machine / Hours), 2) : null;
}

public static class Overheads
{
    /// <summary>Moves the costs of support departments to production. What has no share stays where it is, in <c>Left</c>.</summary>
    public static (List<DepartmentCost> Moved, List<DepartmentCost> Left) Share(IEnumerable<DepartmentCost> support, IReadOnlyList<CostShare> shares)
    {
        var (moved, left) = (new List<DepartmentCost>(), new List<DepartmentCost>());
        foreach (var c in support)
        {
            var own = shares.Where(s => s.FromDepartmentId == c.DepartmentId && Validity.Covers(s.ValidFrom, s.ValidTo, c.Month)).ToList();
            moved.AddRange(own.Select(s => new DepartmentCost(s.ToDepartmentId, c.Month, c.AmountTry * s.Pct / 100)));
            if (own.Sum(s => s.Pct) is < 100 and var pct) left.Add(c with { AmountTry = c.AmountTry * (100 - pct) / 100 });
        }
        return (moved, left);
    }

    /// <summary>What a wage that is paid by the month costs between two days, both included.</summary>
    public static decimal Wages(IEnumerable<EmployeeCost> pay, DateOnly from, DateOnly to)
    {
        var sum = 0m;
        foreach (var p in pay)
            for (var month = new DateOnly(from.Year, from.Month, 1); month <= to; month = month.AddMonths(1))
            {
                var first = new[] { month, from, p.ValidFrom }.Max();
                var last = new[] { month.AddMonths(1).AddDays(-1), to, p.ValidTo?.AddDays(-1) ?? DateOnly.MaxValue }.Min();
                if (first <= last) sum += p.MonthlyCostTry * (last.DayNumber - first.DayNumber + 1) / DateTime.DaysInMonth(month.Year, month.Month);
            }
        return sum;
    }

    /// <summary>The part of a wage that is paid for hours on no job. Overtime is paid on top of the wage, so it does not count as worked here.</summary>
    public static decimal IdleWages(decimal wage, decimal paidHours, decimal workedHours) => paidHours > 0 ? wage * Math.Max(0, 1 - workedHours / paidHours) : wage;

    /// <summary>Divides an amount in the same proportions as the parts, to the cent. The last part takes the rounding.</summary>
    public static List<decimal> Split(decimal amount, IReadOnlyList<decimal> parts)
    {
        var whole = parts.Sum();
        var result = parts.Select(p => Math.Round(amount * p / whole, 2)).ToList();
        result[^1] += amount - result.Sum();
        return result;
    }
}

/// <summary>What one order brought in and cost, in TRY.</summary>
/// <param name="Product">Full cost of the product: parts, labour, machines, subcontractors and overhead. Null when a price or rate is missing.</param>
/// <param name="Delivery">Transport and customs we paid for the customer.</param>
public sealed record SaleResult(decimal Revenue, decimal? Product, decimal Delivery)
{
    public decimal? Before => Revenue - Product - Delivery;

    /// <summary>Management and sales departments make no product, so each sale carries them in proportion to its revenue.</summary>
    public static decimal ManagementPart(decimal managementTry, decimal revenue, decimal allRevenue) => allRevenue > 0 ? managementTry * revenue / allRevenue : 0;
}
