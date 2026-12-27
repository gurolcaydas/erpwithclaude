namespace Erp.Core;

/// <param name="Month">First day of the month.</param>
public sealed record ForecastMonth(int ItemId, DateOnly Month, decimal Quantity);

/// <summary>Expected sales that no order covers yet, on the day they are needed.</summary>
public sealed record ForecastDemand(int ItemId, decimal Quantity, DateOnly Date);

public static class Forecasting
{
    /// <summary>A month is spread over these days, so its parts do not all arrive on the first.</summary>
    private static readonly int[] Days = [1, 8, 15, 22];

    /// <summary>What is left of the forecast after the orders for the same product and month. An order uses up its part of the forecast, so nothing is counted twice.</summary>
    /// <param name="ordered">Quantity ordered for one product and month, by requested date.</param>
    public static List<ForecastDemand> Left(IEnumerable<ForecastMonth> forecast, IReadOnlyDictionary<(int ItemId, DateOnly Month), decimal> ordered, DateOnly today, IReadOnlySet<int> wholeUnits)
    {
        var result = new List<ForecastDemand>();
        foreach (var f in forecast.Where(f => f.Month.AddMonths(1) > today).OrderBy(f => f.Month).ThenBy(f => f.ItemId))
        {
            var left = f.Quantity - ordered.GetValueOrDefault((f.ItemId, f.Month));
            if (left <= 0) continue;
            var dates = Days.Select(d => f.Month.AddDays(d - 1)).Where(d => d >= today).DefaultIfEmpty(today).ToList();
            decimal given = 0;
            for (var i = 1; i <= dates.Count; i++)
            {
                var until = left * i / dates.Count;
                if (wholeUnits.Contains(f.ItemId)) until = Math.Ceiling(until);
                if (until > given) result.Add(new(f.ItemId, until - given, dates[i - 1]));
                given = until;
            }
        }
        return result;
    }
}
