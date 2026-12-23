namespace Erp.Core;

/// <summary>Time a production line loses, for example to maintenance.</summary>
/// <param name="From">When it starts. If the line has fewer hours that day, it goes on the next working day.</param>
public sealed record Downtime(int LineId, DateOnly From, decimal Hours)
{
    private const int LongestDays = 366;

    /// <summary>The line's own calendar with these hours taken out. A day that is used up counts as closed.</summary>
    public static IReadOnlyDictionary<DateOnly, decimal> Block(
        IReadOnlyDictionary<DateOnly, decimal> exceptions, decimal hoursPerDay, IReadOnlySet<DateOnly> holidays, IReadOnlySet<DateOnly> workingSaturdays, IEnumerable<Downtime> downtime)
    {
        var result = new Dictionary<DateOnly, decimal>(exceptions);
        var calendar = new WorkCalendar(holidays, workingSaturdays, result);
        foreach (var task in downtime.OrderBy(d => d.From))
        {
            var left = task.Hours;
            for (var day = task.From; left > 0 && day < task.From.AddDays(LongestDays); day = day.AddDays(1))
            {
                var open = calendar.Hours(day, hoursPerDay);
                if (open <= 0) continue;
                var lost = Math.Min(open, left);
                result[day] = open - lost;
                left -= lost;
            }
        }
        return result;
    }
}
