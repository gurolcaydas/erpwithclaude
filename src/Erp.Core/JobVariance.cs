namespace Erp.Core;

/// <summary>One part of a job: how much of it, and its cost in TRY.</summary>
public sealed record PartCost(int ItemId, decimal Quantity, decimal CostTry);

/// <summary>The hours of a job at one work centre, and their cost in TRY.</summary>
public sealed record WorkCost(int WorkCenterId, decimal Hours, decimal LabourTry);

/// <param name="Machine">Machine cost of all work centres, like the two after it.</param>
public sealed record JobCostSide(IReadOnlyList<PartCost> Parts, IReadOnlyList<WorkCost> Work, decimal Machine, decimal Subcontract, decimal Overhead)
{
    public decimal Total => Parts.Sum(p => p.CostTry) + Work.Sum(w => w.LabourTry) + Machine + Subcontract + Overhead;
}

/// <summary>
/// Why a job cost more (positive) or less (negative) than planned, in TRY. The reasons add up to the actual cost less the planned cost of the good pieces.
/// </summary>
/// <param name="MaterialPrice">The parts that were used cost something else than planned.</param>
/// <param name="MaterialUse">More or fewer parts were used, or other ones, at the planned price.</param>
/// <param name="LabourHours">More or fewer hours, at the planned hourly rate.</param>
/// <param name="Pay">The people who did the work cost something else than the planned rate, overtime and shift pay included.</param>
/// <param name="Scrap">Planned cost of the pieces that were started and are not good.</param>
public sealed record JobReasons(decimal MaterialPrice, decimal MaterialUse, decimal LabourHours, decimal Pay, decimal Machine, decimal Subcontract, decimal Overhead, decimal Scrap)
{
    public decimal Total => MaterialPrice + MaterialUse + LabourHours + Pay + Machine + Subcontract + Overhead + Scrap;

    /// <param name="quantity">Pieces the plan was made for.</param>
    /// <param name="good">Pieces that came out well.</param>
    public static JobReasons Explain(JobCostSide planned, JobCostSide actual, decimal quantity, decimal good)
    {
        decimal price = 0, use = 0, hours = 0, pay = 0;
        foreach (var id in planned.Parts.Concat(actual.Parts).Select(p => p.ItemId).Distinct())
        {
            var (plan, real) = (Sum(planned.Parts, id), Sum(actual.Parts, id));
            // A part nobody planned has no planned price, so all of it is extra use.
            var expected = plan.Quantity > 0 ? real.Quantity * plan.Cost / plan.Quantity : real.Cost;
            use += expected - plan.Cost;
            price += real.Cost - expected;
        }
        foreach (var id in planned.Work.Concat(actual.Work).Select(w => w.WorkCenterId).Distinct())
        {
            var (plan, real) = (planned.Work.Where(w => w.WorkCenterId == id).ToList(), actual.Work.Where(w => w.WorkCenterId == id).ToList());
            var expected = plan.Sum(w => w.Hours) is > 0 and var h ? real.Sum(w => w.Hours) * plan.Sum(w => w.LabourTry) / h : real.Sum(w => w.LabourTry);
            hours += expected - plan.Sum(w => w.LabourTry);
            pay += real.Sum(w => w.LabourTry) - expected;
        }
        return new(price, use, hours, pay, actual.Machine - planned.Machine, actual.Subcontract - planned.Subcontract, actual.Overhead - planned.Overhead, quantity > 0 ? planned.Total * (quantity - good) / quantity : 0);

        static (decimal Quantity, decimal Cost) Sum(IReadOnlyList<PartCost> parts, int id) => (parts.Where(p => p.ItemId == id).Sum(p => p.Quantity), parts.Where(p => p.ItemId == id).Sum(p => p.CostTry));
    }
}
