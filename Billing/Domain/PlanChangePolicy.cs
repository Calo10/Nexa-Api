namespace NexaApi.Billing.Domain;

public enum PlanChangeKind { None, Upgrade, Downgrade }

public sealed record PlanChangeTarget(Guid PlanId, int TierRank, string Interval, long UnitAmountMinor);

/// <summary>
/// Classifies a plan / interval change. Upgrades apply immediately (charged with proration once paid);
/// downgrades apply at the end of the current billing period so the customer keeps what they already paid for.
///   * Higher tier rank → upgrade; lower → downgrade.
///   * Same tier: monthly → annual is an upgrade (commits to a longer term, paid now); annual → monthly is a downgrade.
///   * Same tier and interval but a different price version → compared by monthly-equivalent amount.
/// </summary>
public static class PlanChangePolicy
{
    public static PlanChangeKind Classify(PlanChangeTarget current, PlanChangeTarget target)
    {
        if (current.PlanId == target.PlanId && current.Interval == target.Interval && current.UnitAmountMinor == target.UnitAmountMinor)
            return PlanChangeKind.None;
        if (target.TierRank != current.TierRank)
            return target.TierRank > current.TierRank ? PlanChangeKind.Upgrade : PlanChangeKind.Downgrade;
        if (target.Interval != current.Interval)
            return target.Interval == BillingInterval.Year ? PlanChangeKind.Upgrade : PlanChangeKind.Downgrade;
        return MonthlyEquivalent(target) >= MonthlyEquivalent(current) ? PlanChangeKind.Upgrade : PlanChangeKind.Downgrade;
    }

    public static decimal MonthlyEquivalent(PlanChangeTarget t) => t.Interval == BillingInterval.Year ? t.UnitAmountMinor / 12m : t.UnitAmountMinor;
}
