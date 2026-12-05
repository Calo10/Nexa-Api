using NexaApi.Billing.Domain;

namespace NexaApi.Tests.Billing;

public class UsagePeriodTests
{
    private static DateTimeOffset D(int y, int m, int d, int h = 0) => new(y, m, d, h, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Period_containing_instant_starts_on_anchor_day()
    {
        var p = UsagePeriodCalculator.MonthlyPeriodContaining(D(2026, 1, 15, 10), D(2026, 3, 20));
        Assert.Equal(D(2026, 3, 15, 10), p.Start);
        Assert.Equal(D(2026, 4, 15, 10), p.End);
    }

    [Fact]
    public void Instant_before_anchor_day_belongs_to_previous_period()
    {
        var p = UsagePeriodCalculator.MonthlyPeriodContaining(D(2026, 1, 15), D(2026, 3, 10));
        Assert.Equal(D(2026, 2, 15), p.Start);
        Assert.Equal(D(2026, 3, 15), p.End);
    }

    [Fact]
    public void End_of_month_anchor_is_clamped_and_not_drifting()
    {
        var anchor = D(2026, 1, 31);
        Assert.Equal(D(2026, 2, 28), UsagePeriodCalculator.AddMonthsAnchored(anchor, 1));
        Assert.Equal(D(2026, 3, 31), UsagePeriodCalculator.AddMonthsAnchored(anchor, 2));
        var feb = UsagePeriodCalculator.MonthlyPeriodContaining(anchor, D(2026, 3, 1));
        Assert.Equal(D(2026, 2, 28), feb.Start);
        Assert.Equal(D(2026, 3, 31), feb.End);
    }

    [Fact]
    public void Annual_subscription_allowances_renew_every_month()
    {
        // An annual plan bought on 2026-06-10 gets 12 distinct monthly allowance periods.
        var anchor = D(2026, 6, 10);
        var starts = Enumerable.Range(0, 12).Select(i => UsagePeriodCalculator.MonthlyPeriodContaining(anchor, anchor.AddMonths(i).AddDays(3)).Start).Distinct().ToList();
        Assert.Equal(12, starts.Count);
    }

    [Fact]
    public void Instant_at_period_boundary_starts_new_period()
    {
        var p = UsagePeriodCalculator.MonthlyPeriodContaining(D(2026, 1, 15), D(2026, 2, 15));
        Assert.Equal(D(2026, 2, 15), p.Start);
        Assert.True(p.Contains(D(2026, 2, 15)));
        Assert.False(p.Contains(D(2026, 3, 15)));
    }
}
