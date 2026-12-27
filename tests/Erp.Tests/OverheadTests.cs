using Erp.Core;

namespace Erp.Tests;

/// <summary>Hand-checked numbers for sharing costs, overhead rates and the reasons of a cost difference.</summary>
public class OverheadTests
{
    private static readonly DateOnly June = new(2027, 6, 1);

    [Fact]
    public void An_hourly_rate_replaces_the_percentage_from_its_first_day()
    {
        OverheadRate[] rates = [new(1, 100, June, June.AddMonths(1)), new(1, 120, June.AddMonths(1), null)];
        decimal On(int center, DateOnly day) => OverheadRate.Charge(rates, 10, center, day, 5, 2000);
        Assert.Equal(200, On(1, June.AddDays(-1))); // 10% of 2,000
        Assert.Equal(500, On(1, June));
        Assert.Equal(600, On(1, June.AddMonths(1)));
        Assert.Equal(200, On(2, June)); // no rate for this place
    }

    [Fact]
    public void Actual_job_cost_uses_the_rate_of_each_day()
    {
        var cost = JobCosting.Actual([new(1, 1, June.AddDays(-1), 4, false), new(1, 1, June, 6, false)], [new(1, 36000, 180, June.AddYears(-1), null)], [new(1, 0, 50, June.AddYears(-1), null)], 0, 0, 10, 50, [new(1, 90, June, null)]);
        // Labour 10 h x 200, machine 10 h x 50. Overhead: 10% of 4 h x 250, then 6 h x 90.
        Assert.Equal((2000m, 500m, 100m + 540m), (cost.Labour, cost.Machine, cost.Overhead));
    }

    [Fact]
    public void Support_costs_go_to_production_and_the_rest_stays_visible()
    {
        CostShare[] shares = [new(9, 1, 75, June, null), new(9, 2, 25, June, null)];
        var (moved, left) = Overheads.Share([new(9, June.AddMonths(-1), 500), new(9, June, 1000), new(8, June, 300)], shares);
        Assert.Equal([new(1, June, 750), new(2, June, 250)], moved);
        Assert.Equal([new(9, June.AddMonths(-1), 500), new(8, June, 300)], left);
    }

    [Fact]
    public void Wages_count_by_the_day_when_pay_changes_or_someone_leaves()
    {
        EmployeeCost[] pay = [new(1, 30000, 180, new(2027, 1, 1), new(2027, 6, 16)), new(1, 36000, 180, new(2027, 6, 16), null)];
        Assert.Equal(33000, Overheads.Wages(pay, June, new(2027, 6, 30))); // half of June at each pay
        Assert.Equal(10000, Overheads.Wages(pay, June, new(2027, 6, 10)));
        Assert.Equal(33000 + 36000, Overheads.Wages(pay, June, new(2027, 7, 31)));
        Assert.Equal(0, Overheads.Wages(pay, June, June.AddDays(-1)));
    }

    [Fact]
    public void Idle_wages_are_the_paid_hours_on_no_job()
    {
        Assert.Equal(27000, Overheads.IdleWages(36000, 180, 45)); // a quarter of the month was on jobs
        Assert.Equal(0, Overheads.IdleWages(36000, 180, 200));
        Assert.Equal(0, Overheads.IdleWages(0, 0, 8));
    }

    [Fact]
    public void A_corrected_amount_is_split_like_before_to_the_cent()
    {
        Assert.Equal([33.33m, 33.33m, 33.34m], Overheads.Split(100, [1, 1, 1]));
        Assert.Equal([150, 50], Overheads.Split(200, [75, 25]));
    }

    [Fact]
    public void Suggested_rate_leaves_out_what_the_machine_rate_brings_in()
    {
        var month = new OverheadBalance(Own: 40000, Shared: 20000, Hours: 200, Machine: 10000, Overhead: 30000);
        Assert.Equal(20000, month.NotCharged); // 60,000 spent, 40,000 in jobs
        Assert.Equal(250, month.SuggestedRate); // 50,000 / 200 h
        Assert.Equal(100, month.RateWhenFull(400)); // 60,000 / 400 h is 150, of which the machine rate brings 50
        Assert.Null(new OverheadBalance(1000, 0, 0, 0, 0).SuggestedRate);
        Assert.Equal(0, new OverheadBalance(1000, 0, 10, 5000, 0).SuggestedRate);
    }

    [Fact]
    public void Reasons_explain_the_whole_difference()
    {
        // Planned for 10 pieces: part 1 100 x 10, part 2 20 x 50, 20 h x 200, machine 1,000, subcontractor 500, overhead 2,000 = 9,500.
        var planned = new JobCostSide([new(1, 100, 1000), new(2, 20, 1000)], [new(1, 20, 4000)], 1000, 500, 2000);
        // Part 1 at 12 each, 25 of part 2 at 50, 2 of a part nobody planned for 80, 24 h for 5,280.
        var actual = new JobCostSide([new(1, 100, 1200), new(2, 25, 1250), new(3, 2, 80)], [new(1, 24, 5280)], 1200, 550, 2400);
        var why = JobReasons.Explain(planned, actual, 10, 9);
        Assert.Equal(new JobReasons(MaterialPrice: 200, MaterialUse: 250 + 80, LabourHours: 800, Pay: 480, Machine: 200, Subcontract: 50, Overhead: 400, Scrap: 950), why);
        Assert.Equal(actual.Total - planned.Total * 9 / 10, why.Total);
    }

    [Fact]
    public void Management_costs_follow_the_sales()
    {
        Assert.Equal(250, SaleResult.ManagementPart(1000, 25000, 100000));
        Assert.Equal(0, SaleResult.ManagementPart(1000, 0, 0));
        Assert.Equal(300, new SaleResult(1000, 600, 100).Before);
        Assert.Null(new SaleResult(1000, null, 100).Before);
    }
}
