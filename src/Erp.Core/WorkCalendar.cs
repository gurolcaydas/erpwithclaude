namespace Erp.Core;

/// <summary>Monday to Friday plus the Saturdays chosen to be worked, minus holidays.</summary>
/// <param name="exceptions">Hours on single days that differ for one production line. Zero means closed.</param>
public sealed class WorkCalendar(IReadOnlySet<DateOnly> holidays, IReadOnlySet<DateOnly> workingSaturdays, IReadOnlyDictionary<DateOnly, decimal>? exceptions = null)
{
    public bool IsWorkingDay(DateOnly d) => exceptions is not null && exceptions.TryGetValue(d, out var hours) ? hours > 0 :
        !holidays.Contains(d) && (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) || workingSaturdays.Contains(d));

    public decimal Hours(DateOnly d, decimal normal) => exceptions is not null && exceptions.TryGetValue(d, out var hours) ? hours : IsWorkingDay(d) ? normal : 0;

    public DateOnly NextWorkingDay(DateOnly d)
    {
        while (!IsWorkingDay(d)) d = d.AddDays(1);
        return d;
    }

    public DateOnly PreviousWorkingDay(DateOnly d)
    {
        while (!IsWorkingDay(d)) d = d.AddDays(-1);
        return d;
    }

    /// <summary>Moves by whole working days; negative moves back.</summary>
    public DateOnly Add(DateOnly d, int workingDays)
    {
        var step = Math.Sign(workingDays);
        d = step < 0 ? PreviousWorkingDay(d) : NextWorkingDay(d);
        for (var left = Math.Abs(workingDays); left > 0; left--)
        {
            d = d.AddDays(step);
            d = step < 0 ? PreviousWorkingDay(d) : NextWorkingDay(d);
        }
        return d;
    }
}
