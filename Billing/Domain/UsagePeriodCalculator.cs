namespace NexaApi.Billing.Domain;

public readonly record struct UsagePeriod(DateTimeOffset Start, DateTimeOffset End)
{
    public bool Contains(DateTimeOffset instant) => instant >= Start && instant < End;
}

/// <summary>
/// Monthly usage cycles anchored on the subscription's usage anchor (first activation), for monthly AND annual
/// subscriptions. The anchor day is kept on every cycle and clamped to the month length
/// (anchor Jan 31 → Feb 28/29 → Mar 31), so cycles never drift.
/// </summary>
public static class UsagePeriodCalculator
{
    public static UsagePeriod MonthlyPeriodContaining(DateTimeOffset anchor, DateTimeOffset instant)
    {
        anchor = anchor.ToUniversalTime();
        instant = instant.ToUniversalTime();
        var months = (instant.Year - anchor.Year) * 12 + instant.Month - anchor.Month;
        var start = AddMonthsAnchored(anchor, months);
        if (start > instant)
        {
            months--;
            start = AddMonthsAnchored(anchor, months);
        }
        var end = AddMonthsAnchored(anchor, months + 1);
        if (end <= instant) // defensive, cannot happen with the clamping above
        {
            start = end;
            end = AddMonthsAnchored(anchor, months + 2);
        }
        return new UsagePeriod(start, end);
    }

    public static DateTimeOffset AddMonthsAnchored(DateTimeOffset anchor, int months)
    {
        var firstOfMonth = new DateTimeOffset(anchor.Year, anchor.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(months);
        var day = Math.Min(anchor.Day, DateTime.DaysInMonth(firstOfMonth.Year, firstOfMonth.Month));
        return new DateTimeOffset(firstOfMonth.Year, firstOfMonth.Month, day, anchor.Hour, anchor.Minute, anchor.Second, TimeSpan.Zero)
            .AddTicks(anchor.TimeOfDay.Ticks % TimeSpan.TicksPerSecond);
    }
}
