using NexaApi.Billing.Domain;

namespace NexaApi.Billing.Admin;

/// <summary>One recurring revenue line: a plan price or a recurring add-on of a subscription.</summary>
public sealed record RecurringLine(Guid OrgId, string ProductKey, string PlanKey, string SubscriptionStatus, string Interval, string Currency,
    long UnitAmountMinor, int Quantity, bool IsAddon);

public sealed record MrrBucket(string Key, long PlanMrrMinor, long AddonMrrMinor, int Subscriptions)
{
    public long MrrMinor => PlanMrrMinor + AddonMrrMinor;
}

public sealed record MrrSummary(string Currency, long MrrMinor, long ArrMinor, long PlanMrrMinor, long AddonMrrMinor, int PayingOrganizations,
    IReadOnlyList<MrrBucket> ByProduct, IReadOnlyList<MrrBucket> ByPlan, IReadOnlyList<string> OtherCurrencies);

/// <summary>
/// Contracted recurring revenue rules (documented in docs/billing/admin-console.md):
/// * MRR = Σ monthly-normalized recurring amounts of subscriptions in an MRR status (active, past_due): plan price + recurring add-ons.
/// * Monthly amounts count as is; annual amounts are divided by 12; one-time purchases (AI Boost) never count.
/// * Trialing subscriptions are excluded (nothing contracted is being charged yet); canceled / unpaid / incomplete are excluded.
///   A subscription set to cancel at period end still counts until it actually ends.
/// * ARR = MRR × 12. Amounts are kept in minor units; division by 12 is rounded half away from zero per line.
/// * Only the reporting currency is summed (USD); other currencies are reported separately, never converted.
/// </summary>
public static class RevenueMath
{
    public static readonly IReadOnlySet<string> MrrStatuses = new HashSet<string> { SubscriptionStatus.Active, SubscriptionStatus.PastDue };

    public static long MonthlyMinor(string interval, long unitAmountMinor, int quantity) => interval switch
    {
        BillingInterval.Month => unitAmountMinor * quantity,
        BillingInterval.Year => (long)Math.Round(unitAmountMinor * (decimal)quantity / 12m, MidpointRounding.AwayFromZero),
        _ => 0, // one_time and anything unknown is not recurring revenue
    };

    public static bool Counts(RecurringLine line) =>
        MrrStatuses.Contains(line.SubscriptionStatus) && line.Quantity > 0 && line.UnitAmountMinor > 0
        && line.Interval is BillingInterval.Month or BillingInterval.Year;

    public static MrrSummary Summarize(IEnumerable<RecurringLine> lines, string currency = "USD")
    {
        var all = lines.ToList();
        var counted = all.Where(Counts).ToList();
        var inCurrency = counted.Where(l => string.Equals(l.Currency, currency, StringComparison.OrdinalIgnoreCase)).ToList();
        var others = counted.Select(l => l.Currency.ToUpperInvariant()).Where(c => c != currency.ToUpperInvariant()).Distinct().OrderBy(c => c).ToList();

        long plan = inCurrency.Where(l => !l.IsAddon).Sum(l => MonthlyMinor(l.Interval, l.UnitAmountMinor, l.Quantity));
        long addon = inCurrency.Where(l => l.IsAddon).Sum(l => MonthlyMinor(l.Interval, l.UnitAmountMinor, l.Quantity));

        static List<MrrBucket> Group(IEnumerable<RecurringLine> src, Func<RecurringLine, string> key) => src.GroupBy(key).Select(g => new MrrBucket(g.Key,
                g.Where(l => !l.IsAddon).Sum(l => MonthlyMinor(l.Interval, l.UnitAmountMinor, l.Quantity)),
                g.Where(l => l.IsAddon).Sum(l => MonthlyMinor(l.Interval, l.UnitAmountMinor, l.Quantity)),
                g.Where(l => !l.IsAddon).Select(l => (l.OrgId, l.ProductKey)).Distinct().Count()))
            .OrderByDescending(b => b.MrrMinor).ToList();

        var paying = inCurrency.Where(l => MonthlyMinor(l.Interval, l.UnitAmountMinor, l.Quantity) > 0).Select(l => l.OrgId).Distinct().Count();
        return new MrrSummary(currency, plan + addon, (plan + addon) * 12, plan, addon, paying,
            Group(inCurrency, l => l.ProductKey), Group(inCurrency, l => $"{l.ProductKey}:{l.PlanKey}"), others);
    }

    /// <summary>Usage ratio used for "approaching limit" warnings; null when unlimited or no limit.</summary>
    public static decimal? UsageRatio(long? limit, bool unlimited, long used, long reserved) =>
        unlimited || limit is null or <= 0 ? null : Math.Round((used + reserved) / (decimal)limit.Value, 4);
}
