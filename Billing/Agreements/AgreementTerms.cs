using System.Text.RegularExpressions;
using NexaApi.Billing.Domain;

namespace NexaApi.Billing.Agreements;

public static class AgreementItemKind
{
    public const string Base = "base";
    public const string Seats = "seats";
    public const string Addon = "addon";
    public const string Other = "other";
    public static readonly IReadOnlySet<string> All = new HashSet<string> { Base, Seats, Addon, Other };
}

public static class DiscountType
{
    public const string Fixed = "fixed";
    public const string Percent = "percent";
}

public static class DiscountDuration
{
    public const string Once = "once";
    public const string Repeating = "repeating";
    public const string Forever = "forever";
}

public static class DiscountStart
{
    public const string FirstPaidCycle = "first_paid_cycle";
    public const string Date = "date";
}

/// <summary>One recurring line item. <see cref="Ref"/> is an opaque reference used by callers to map a version to its Stripe price.</summary>
public sealed record AgreementItemTerm(string ItemKey, string Kind, string Description, long UnitAmountMinor, int Quantity, string? AddonCode = null,
    string? Ref = null)
{
    public long AmountMinor => UnitAmountMinor * Quantity;
}

public sealed record AgreementDiscountTerm(string DiscountKey, string Type, long? AmountOffMinor, decimal? PercentOff, string Duration, int? Cycles,
    string Start, DateTimeOffset? StartsAt, string? Description = null);

/// <summary>Future pricing change: from the first billing cycle starting at or after <see cref="EffectiveAt"/> the listed items replace the
/// items with the same key (quantity 0 removes an item, a new key adds one).</summary>
public sealed record AgreementPriceChangeTerm(string ChangeKey, DateTimeOffset EffectiveAt, IReadOnlyList<AgreementItemTerm> Items);

public sealed record AgreementTerms(string Interval, string Currency, IReadOnlyList<AgreementItemTerm> Items, IReadOnlyList<AgreementDiscountTerm> Discounts,
    IReadOnlyList<AgreementPriceChangeTerm> PriceChanges);

public sealed record ProjectionDiscount(string DiscountKey, long AmountMinor);

public sealed record ProjectionCycle(int Cycle, DateTimeOffset StartsAt, DateTimeOffset EndsAt, long SubtotalMinor, long DiscountMinor, long TotalMinor,
    IReadOnlyList<ProjectionDiscount> Discounts, string? PriceChangeKey);

public sealed record DiscountWindow(string DiscountKey, int FirstCycle, int? LastCycle, DateTimeOffset StartsAt, DateTimeOffset? EndsAt);

public sealed record AgreementProjection(
    string Currency,
    string Interval,
    DateTimeOffset StartsAt,
    long StandardRecurringMinor,
    long? PromotionalTotalMinor,
    DateTimeOffset? PromotionStartsAt,
    DateTimeOffset? PromotionEndsAt,
    bool PromotionIsPermanent,
    long PostPromotionTotalMinor,
    IReadOnlyList<ProjectionCycle> Cycles,
    long FirstYearTotalMinor,
    long FirstYearStandardMinor,
    long FirstYearSavingsMinor,
    IReadOnlyList<DiscountWindow> DiscountWindows,
    bool RequiresSchedule,
    IReadOnlyList<string> Warnings);

/// <summary>A Stripe subscription-schedule phase: cycles [FromCycle, ToCycle) with one item set and one discount set.</summary>
public sealed record SchedulePhase(int FromCycle, int? ToCycle, DateTimeOffset StartsAt, DateTimeOffset? EndsAt, IReadOnlyList<AgreementItemTerm> Items,
    IReadOnlyList<string> DiscountKeys);

public sealed record TermsError(string Field, string Code, string Message);

/// <summary>
/// Pure rules for negotiated agreement terms (no I/O; unit-tested):
/// * Billing cycles start at the anchor (first paid cycle) and repeat every interval (1 or 12 months, calendar arithmetic from the anchor).
/// * A discount starting with the first paid cycle begins at cycle 0; a dated discount begins at the first cycle starting at or after its date
///   (dates are snapped to cycle boundaries so Stripe never prorates a partial discount). once = 1 cycle, repeating = N cycles, forever = no end.
/// * Discounts apply in their listed order, each on what is left after the previous ones; a fixed amount never makes a cycle negative.
///   Percentages are rounded half away from zero to minor units.
/// * A price change applies from the first cycle starting at or after its effective date.
/// * The projection covers the first 12 months (12 monthly cycles or 1 annual cycle).
/// </summary>
public static class AgreementMath
{
    public const int MaxItems = 20;
    public const int MaxDiscounts = 10;
    public const int MaxCycles = 120;
    private static readonly Regex KeyPattern = new("^[a-z0-9][a-z0-9_]{0,63}$", RegexOptions.Compiled);

    public static int IntervalMonths(string interval) => interval == BillingInterval.Year ? 12 : 1;

    public static DateTimeOffset CycleStart(DateTimeOffset anchor, string interval, int cycle) => anchor.AddMonths(cycle * IntervalMonths(interval));

    /// <summary>Index of the first cycle starting at or after <paramref name="at"/> (0 when at is before the anchor).</summary>
    public static int FirstCycleAtOrAfter(DateTimeOffset anchor, string interval, DateTimeOffset at)
    {
        if (at <= anchor) return 0;
        var months = IntervalMonths(interval);
        var k = Math.Max(0, ((at.Year - anchor.Year) * 12 + at.Month - anchor.Month) / months - 1);
        while (CycleStart(anchor, interval, k) < at) k++;
        return k;
    }

    /// <summary>Index of the cycle that contains <paramref name="at"/>.</summary>
    public static int CycleContaining(DateTimeOffset anchor, string interval, DateTimeOffset at)
    {
        if (at <= anchor) return 0;
        var k = FirstCycleAtOrAfter(anchor, interval, at);
        return CycleStart(anchor, interval, k) == at ? k : k - 1;
    }

    /// <summary>Stripe coupon duration_in_months for a repeating discount of <paramref name="cycles"/> billing cycles.</summary>
    public static int StripeDurationInMonths(string interval, int cycles) => cycles * IntervalMonths(interval);

    // ------------------------------------------------------------------ validation
    public static List<TermsError> Validate(AgreementTerms terms, string billingMode, DateTimeOffset now)
    {
        var errors = new List<TermsError>();
        void Add(string field, string code, string message) => errors.Add(new TermsError(field, code, message));

        if (terms.Interval is not (BillingInterval.Month or BillingInterval.Year)) Add("interval", "invalid_interval", "Interval must be month or year.");
        if (terms.Currency is null || !Regex.IsMatch(terms.Currency, "^[A-Za-z]{3}$")) Add("currency", "invalid_currency", "Currency must be a 3-letter ISO code.");
        else if (!NexaApi.Billing.Domain.BillingCurrency.IsUsd(terms.Currency)) Add("currency", "unsupported_currency", "Only USD is supported. All billing is in USD.");

        var items = terms.Items ?? Array.Empty<AgreementItemTerm>();
        if (items.Count == 0) Add("items", "items_required", "At least one line item is required.");
        if (items.Count > MaxItems) Add("items", "too_many_items", $"At most {MaxItems} line items are allowed.");
        if (items.Count(i => i.Kind == AgreementItemKind.Base) != 1) Add("items", "base_item_required", "Exactly one base license item is required.");
        foreach (var dup in items.GroupBy(i => i.ItemKey).Where(g => g.Count() > 1))
            Add("items", "duplicate_item", $"Line item '{dup.Key}' is defined more than once.");
        for (var i = 0; i < items.Count; i++) ValidateItem(items[i], $"items[{i}]", false, Add);
        if (billingMode != "manual" && items.Sum(i => i.AmountMinor) <= 0)
            Add("items", "amount_required", "A Stripe-billed agreement needs a recurring total greater than zero.");

        var discounts = terms.Discounts ?? Array.Empty<AgreementDiscountTerm>();
        if (discounts.Count > MaxDiscounts) Add("discounts", "too_many_discounts", $"At most {MaxDiscounts} discounts are allowed.");
        foreach (var dup in discounts.GroupBy(d => d.DiscountKey).Where(g => g.Count() > 1))
            Add("discounts", "duplicate_discount", $"Discount '{dup.Key}' is defined more than once.");
        foreach (var dup in discounts.GroupBy(d => (d.Type, d.AmountOffMinor, d.PercentOff, d.Duration, d.Cycles, d.Start, d.StartsAt)).Where(g => g.Count() > 1))
            Add("discounts", "duplicate_discount", "The same discount is defined more than once.");
        for (var i = 0; i < discounts.Count; i++)
        {
            var d = discounts[i];
            var f = $"discounts[{i}]";
            if (d.DiscountKey is null || !KeyPattern.IsMatch(d.DiscountKey)) Add(f + ".key", "invalid_key", "Keys use lowercase letters, digits and underscores.");
            if (d.Type == DiscountType.Fixed)
            {
                if (d.AmountOffMinor is null or <= 0) Add(f + ".amountOff", "invalid_amount", "A fixed discount needs an amount greater than zero.");
                if (d.PercentOff is not null) Add(f + ".percentOff", "invalid_discount", "A fixed discount cannot have a percentage.");
            }
            else if (d.Type == DiscountType.Percent)
            {
                if (d.PercentOff is null or <= 0 or > 100 || decimal.Round(d.PercentOff.Value, 2) != d.PercentOff.Value)
                    Add(f + ".percentOff", "invalid_percent", "A percentage must be greater than 0 and at most 100, with up to 2 decimals.");
                if (d.AmountOffMinor is not null) Add(f + ".amountOff", "invalid_discount", "A percentage discount cannot have an amount.");
            }
            else Add(f + ".type", "invalid_type", "Discount type must be fixed or percent.");

            if (d.Duration == DiscountDuration.Repeating)
            {
                if (d.Cycles is null or < 1 or > MaxCycles) Add(f + ".cycles", "invalid_cycles", $"A repeating discount lasts 1 to {MaxCycles} billing cycles.");
            }
            else if (d.Duration is DiscountDuration.Once or DiscountDuration.Forever)
            {
                if (d.Cycles is not null) Add(f + ".cycles", "invalid_cycles", "Only repeating discounts have a number of cycles.");
            }
            else Add(f + ".duration", "invalid_duration", "Duration must be once, repeating or forever.");

            if (d.Start == DiscountStart.Date)
            {
                if (d.StartsAt is null) Add(f + ".startsAt", "start_date_required", "A dated discount needs a start date.");
                else if (d.StartsAt <= now) Add(f + ".startsAt", "start_date_past", "The discount start date must be in the future.");
            }
            else if (d.Start == DiscountStart.FirstPaidCycle)
            {
                if (d.StartsAt is not null) Add(f + ".startsAt", "invalid_start", "A discount starting with the first paid cycle has no date.");
            }
            else Add(f + ".start", "invalid_start", "Start must be first_paid_cycle or date.");
        }
        if (billingMode == "checkout" && discounts.Count(d => d.Start == DiscountStart.FirstPaidCycle) > 1)
            Add("discounts", "checkout_single_discount", "Stripe Checkout accepts one discount on the first payment; give the others an explicit start date.");

        ValidatePriceChanges(terms.PriceChanges ?? Array.Empty<AgreementPriceChangeTerm>(), items, now, Add);
        return errors;
    }

    public static void ValidatePriceChanges(IReadOnlyList<AgreementPriceChangeTerm> changes, IReadOnlyList<AgreementItemTerm> items, DateTimeOffset now,
        Action<string, string, string> add)
    {
        foreach (var dup in changes.GroupBy(c => c.ChangeKey).Where(g => g.Count() > 1))
            add("priceChanges", "duplicate_change", $"Price change '{dup.Key}' is defined more than once.");
        var known = items.GroupBy(i => i.ItemKey).ToDictionary(g => g.Key, g => g.First().Kind);
        for (var i = 0; i < changes.Count; i++)
        {
            var c = changes[i];
            var f = $"priceChanges[{i}]";
            if (c.ChangeKey is null || !KeyPattern.IsMatch(c.ChangeKey)) add(f + ".key", "invalid_key", "Keys use lowercase letters, digits and underscores.");
            if (c.EffectiveAt <= now) add(f + ".effectiveAt", "effective_date_past", "A price change must take effect in the future.");
            if (c.Items is null || c.Items.Count == 0) { add(f + ".items", "items_required", "A price change needs at least one item."); continue; }
            foreach (var dup in c.Items.GroupBy(x => x.ItemKey).Where(g => g.Count() > 1))
                add(f + ".items", "duplicate_item", $"Line item '{dup.Key}' is changed more than once.");
            for (var j = 0; j < c.Items.Count; j++)
            {
                var it = c.Items[j];
                ValidateItem(it, $"{f}.items[{j}]", true, add);
                if (known.TryGetValue(it.ItemKey, out var kind))
                {
                    if (kind != it.Kind) add($"{f}.items[{j}].kind", "kind_mismatch", "A price change cannot change the kind of a line item.");
                    if (kind == AgreementItemKind.Base && it.Quantity == 0) add($"{f}.items[{j}].quantity", "base_item_required", "The base license cannot be removed.");
                }
                else if (it.Kind == AgreementItemKind.Base) add($"{f}.items[{j}].kind", "base_item_required", "An agreement has exactly one base license item.");
            }
        }
    }

    private static void ValidateItem(AgreementItemTerm it, string f, bool allowZeroQuantity, Action<string, string, string> add)
    {
        if (it.ItemKey is null || !KeyPattern.IsMatch(it.ItemKey)) add(f + ".key", "invalid_key", "Keys use lowercase letters, digits and underscores.");
        if (it.Kind is null || !AgreementItemKind.All.Contains(it.Kind)) add(f + ".kind", "invalid_kind", "Kind must be base, seats, addon or other.");
        if (string.IsNullOrWhiteSpace(it.Description) || it.Description.Length > 200) add(f + ".description", "description_required", "A description (max 200) is required.");
        if (it.UnitAmountMinor < 0) add(f + ".unitAmount", "invalid_amount", "Unit amounts cannot be negative.");
        if (it.Quantity < (allowZeroQuantity ? 0 : 1) || it.Quantity > 10_000) add(f + ".quantity", "invalid_quantity", "Quantity must be between 1 and 10000.");
        if (it.Kind == AgreementItemKind.Base && it.Quantity != 1 && !(allowZeroQuantity && it.Quantity == 0))
            add(f + ".quantity", "invalid_quantity", "The base license has quantity 1.");
    }

    // ------------------------------------------------------------------ timeline
    public static bool RequiresSchedule(AgreementTerms terms) =>
        (terms.PriceChanges?.Count ?? 0) > 0 || (terms.Discounts ?? Array.Empty<AgreementDiscountTerm>()).Any(d => d.Start == DiscountStart.Date);

    public static DiscountWindow Window(AgreementDiscountTerm d, DateTimeOffset anchor, string interval)
    {
        var first = d.Start == DiscountStart.Date && d.StartsAt is { } s ? FirstCycleAtOrAfter(anchor, interval, s) : 0;
        int? last = d.Duration switch
        {
            DiscountDuration.Once => first,
            DiscountDuration.Repeating => first + Math.Max(1, d.Cycles ?? 1) - 1,
            _ => null,
        };
        return new DiscountWindow(d.DiscountKey, first, last, CycleStart(anchor, interval, first), last is null ? null : CycleStart(anchor, interval, last.Value + 1));
    }

    public static int? ChangeCycle(AgreementPriceChangeTerm c, DateTimeOffset anchor, string interval) => FirstCycleAtOrAfter(anchor, interval, c.EffectiveAt);

    public static IReadOnlyList<AgreementItemTerm> ItemsAt(AgreementTerms terms, DateTimeOffset anchor, int cycle)
    {
        var current = terms.Items.ToList();
        foreach (var change in (terms.PriceChanges ?? Array.Empty<AgreementPriceChangeTerm>())
                     .Select(c => (c, k: FirstCycleAtOrAfter(anchor, terms.Interval, c.EffectiveAt))).Where(x => x.k <= cycle).OrderBy(x => x.k)
                     .ThenBy(x => x.c.EffectiveAt).Select(x => x.c))
            foreach (var it in change.Items)
            {
                var idx = current.FindIndex(x => x.ItemKey == it.ItemKey);
                if (idx >= 0) current.RemoveAt(idx);
                if (it.Quantity > 0) current.Insert(idx >= 0 ? idx : current.Count, it);
            }
        return current;
    }

    public static IReadOnlyList<AgreementDiscountTerm> DiscountsAt(AgreementTerms terms, DateTimeOffset anchor, int cycle) =>
        (terms.Discounts ?? Array.Empty<AgreementDiscountTerm>()).Where(d =>
        {
            var w = Window(d, anchor, terms.Interval);
            return cycle >= w.FirstCycle && (w.LastCycle is null || cycle <= w.LastCycle);
        }).ToList();

    /// <summary>
    /// Billing time of an agreement: the synced Stripe period start when it is ahead of the wall clock (Stripe test clocks, clock skew),
    /// otherwise now. Stripe is the source of truth for the cycle being billed.
    /// </summary>
    public static DateTimeOffset BillingNow(DateTimeOffset now, DateTimeOffset? syncedPeriodStart) =>
        syncedPeriodStart is { } ps && ps > now ? ps : now;

    /// <summary>
    /// Standard amount and temporary discount of the cycle being billed at <paramref name="at"/>, normalized to one month
    /// (annual / 12, rounded half away from zero). Used for "discounted recurring revenue"; MRR itself keeps the standard amount.
    /// </summary>
    public static (long StandardMonthlyMinor, long DiscountMonthlyMinor) CurrentMonthly(AgreementTerms terms, DateTimeOffset anchor, DateTimeOffset at)
    {
        var cycle = CycleContaining(anchor, terms.Interval, at);
        var (subtotal, _, total) = PriceCycle(ItemsAt(terms, anchor, cycle), DiscountsAt(terms, anchor, cycle));
        long Monthly(long v) => terms.Interval == "year" ? (long)Math.Round(v / 12m, MidpointRounding.AwayFromZero) : v;
        return (Monthly(subtotal), Monthly(subtotal) - Monthly(total));
    }

    public static (long Subtotal, List<ProjectionDiscount> Discounts, long Total) PriceCycle(IReadOnlyList<AgreementItemTerm> items,
        IReadOnlyList<AgreementDiscountTerm> discounts)
    {
        var subtotal = items.Sum(i => i.AmountMinor);
        var remaining = subtotal;
        var applied = new List<ProjectionDiscount>();
        foreach (var d in discounts)
        {
            var off = d.Type == DiscountType.Percent
                ? (long)Math.Round(remaining * (d.PercentOff ?? 0m) / 100m, MidpointRounding.AwayFromZero)
                : d.AmountOffMinor ?? 0;
            off = Math.Clamp(off, 0, remaining);
            remaining -= off;
            applied.Add(new ProjectionDiscount(d.DiscountKey, off));
        }
        return (subtotal, applied, remaining);
    }

    public static AgreementProjection Project(AgreementTerms terms, DateTimeOffset anchor)
    {
        var interval = terms.Interval;
        var horizon = interval == BillingInterval.Year ? 1 : 12;
        var changeAt = (terms.PriceChanges ?? Array.Empty<AgreementPriceChangeTerm>())
            .GroupBy(c => FirstCycleAtOrAfter(anchor, interval, c.EffectiveAt)).ToDictionary(g => g.Key, g => string.Join(",", g.Select(c => c.ChangeKey)));

        ProjectionCycle Cycle(int k)
        {
            var (subtotal, applied, total) = PriceCycle(ItemsAt(terms, anchor, k), DiscountsAt(terms, anchor, k));
            return new ProjectionCycle(k + 1, CycleStart(anchor, interval, k), CycleStart(anchor, interval, k + 1), subtotal, subtotal - total, total,
                applied.Where(a => a.AmountMinor > 0).ToList(), changeAt.GetValueOrDefault(k));
        }

        var cycles = Enumerable.Range(0, horizon).Select(Cycle).ToList();
        var windows = (terms.Discounts ?? Array.Empty<AgreementDiscountTerm>()).Select(d => Window(d, anchor, interval)).ToList();
        var warnings = new List<string>();

        long? promotional = null;
        DateTimeOffset? promoStart = null, promoEnd = null;
        var permanent = windows.Any(w => w.LastCycle is null);
        long post;
        if (windows.Count == 0)
        {
            post = cycles[0].TotalMinor;
        }
        else
        {
            var firstPromo = windows.Min(w => w.FirstCycle);
            promotional = Cycle(firstPromo).TotalMinor;
            promoStart = CycleStart(anchor, interval, firstPromo);
            if (permanent)
            {
                promoEnd = null;
                post = promotional.Value;
            }
            else
            {
                var afterLast = windows.Max(w => w.LastCycle!.Value) + 1;
                promoEnd = CycleStart(anchor, interval, afterLast);
                post = Cycle(afterLast).TotalMinor;
            }
            foreach (var d in terms.Discounts!)
            {
                var w = Window(d, anchor, interval);
                var c = Cycle(w.FirstCycle);
                if (d.Type == DiscountType.Fixed && d.AmountOffMinor > c.SubtotalMinor)
                    warnings.Add($"discount_exceeds_subtotal:{d.DiscountKey}");
            }
            if (windows.Any(w => w.FirstCycle >= horizon)) warnings.Add("discount_starts_after_first_year");
        }

        var firstYear = cycles.Sum(c => c.TotalMinor);
        var firstYearStandard = cycles.Sum(c => c.SubtotalMinor);
        return new AgreementProjection(terms.Currency.ToUpperInvariant(), interval, anchor, terms.Items.Sum(i => i.AmountMinor), promotional, promoStart, promoEnd,
            permanent, post, cycles, firstYear, firstYearStandard, firstYearStandard - firstYear, windows, RequiresSchedule(terms), warnings);
    }

    /// <summary>
    /// Subscription-schedule phases from the current cycle on: a new phase starts whenever the item set or the discount set changes.
    /// The last phase is open (the caller releases the schedule after it, so the subscription keeps its final terms).
    /// Returns a single phase when nothing changes any more.
    /// </summary>
    public static IReadOnlyList<SchedulePhase> Phases(AgreementTerms terms, DateTimeOffset anchor, int currentCycle)
    {
        var interval = terms.Interval;
        var points = new SortedSet<int> { currentCycle };
        foreach (var d in terms.Discounts ?? Array.Empty<AgreementDiscountTerm>())
        {
            var w = Window(d, anchor, interval);
            if (w.FirstCycle > currentCycle) points.Add(w.FirstCycle);
            if (w.LastCycle is { } last && last + 1 > currentCycle) points.Add(last + 1);
        }
        foreach (var c in terms.PriceChanges ?? Array.Empty<AgreementPriceChangeTerm>())
        {
            var k = FirstCycleAtOrAfter(anchor, interval, c.EffectiveAt);
            if (k > currentCycle) points.Add(k);
        }

        string Signature(int k) =>
            string.Join("|", ItemsAt(terms, anchor, k).Select(i => $"{i.ItemKey}:{i.Ref}:{i.UnitAmountMinor}:{i.Quantity}")) + "#"
            + string.Join("|", DiscountsAt(terms, anchor, k).Select(d => d.DiscountKey));

        var starts = new List<int>();
        string? previous = null;
        foreach (var k in points)
        {
            var sig = Signature(k);
            if (sig == previous) continue;
            starts.Add(k);
            previous = sig;
        }
        var phases = new List<SchedulePhase>();
        for (var i = 0; i < starts.Count; i++)
        {
            var from = starts[i];
            int? to = i + 1 < starts.Count ? starts[i + 1] : null;
            phases.Add(new SchedulePhase(from, to, CycleStart(anchor, interval, from), to is null ? null : CycleStart(anchor, interval, to.Value),
                ItemsAt(terms, anchor, from), DiscountsAt(terms, anchor, from).Select(d => d.DiscountKey).ToList()));
        }
        return phases;
    }
}
