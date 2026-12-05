using NexaApi.Billing.Agreements;

namespace NexaApi.Tests.Billing;

/// <summary>Negotiated agreement rules: projection, discount windows, price changes, validation and schedule phases.
/// The data below is generic test data, not a real customer agreement.</summary>
public class AgreementTermsTests
{
    private static readonly DateTimeOffset Anchor = new(2027, 1, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = Anchor.AddDays(-1);

    private static AgreementItemTerm Item(string key, string kind, long unit, int qty = 1) => new(key, kind, key, unit, qty, null, key + "-v1");

    private static AgreementDiscountTerm Discount(string key, string type, long? amount, decimal? pct, string duration, int? cycles = null,
        DateTimeOffset? startsAt = null) =>
        new(key, type, amount, pct, duration, cycles, startsAt is null ? DiscountStart.FirstPaidCycle : DiscountStart.Date, startsAt);

    /// <summary>Base license 1,500 + one additional user 500 = 2,000 / month; 500 off for the first 4 monthly cycles.</summary>
    private static AgreementTerms Promotion(params AgreementPriceChangeTerm[] changes) => new("month", "USD",
        new[] { Item("base", AgreementItemKind.Base, 150_000), Item("users", AgreementItemKind.Seats, 50_000) },
        new[] { Discount("intro", DiscountType.Fixed, 50_000, null, DiscountDuration.Repeating, 4) }, changes);

    [Fact]
    public void Discounted_recurring_revenue_follows_the_billed_cycle_and_keeps_the_standard_amount()
    {
        var t = Promotion();
        // Cycles 1-4: standard 2,000, temporary discount 500 (MRR keeps 2,000; discounted recurring revenue = 1,500).
        Assert.Equal((200_000L, 50_000L), AgreementMath.CurrentMonthly(t, Anchor, Anchor));
        Assert.Equal((200_000L, 50_000L), AgreementMath.CurrentMonthly(t, Anchor, Anchor.AddMonths(4).AddSeconds(-1)));
        // Cycle 5 onwards: promotion over.
        Assert.Equal((200_000L, 0L), AgreementMath.CurrentMonthly(t, Anchor, Anchor.AddMonths(4)));
        // Annual terms are normalized to one month.
        var annual = t with { Interval = "year", Discounts = new[] { Discount("y", DiscountType.Percent, null, 10m, DiscountDuration.Once) } };
        Assert.Equal((16_667L, 1_667L), AgreementMath.CurrentMonthly(annual, Anchor, Anchor.AddDays(10)));
    }

    [Fact]
    public void Billing_time_uses_the_synced_Stripe_period_when_it_is_ahead_of_the_clock()
    {
        Assert.Equal(Now, AgreementMath.BillingNow(Now, null));
        Assert.Equal(Now, AgreementMath.BillingNow(Now, Now.AddDays(-20)));          // normal: period started in the past
        Assert.Equal(Now.AddMonths(5), AgreementMath.BillingNow(Now, Now.AddMonths(5))); // Stripe test clock advanced
    }

    [Fact]
    public void Four_cycle_fixed_promotion_then_standard_total()
    {
        var p = AgreementMath.Project(Promotion(), Anchor);
        Assert.Equal(200_000, p.StandardRecurringMinor);
        Assert.Equal(150_000, p.PromotionalTotalMinor);
        Assert.Equal(Anchor, p.PromotionStartsAt);
        Assert.Equal(Anchor.AddMonths(4), p.PromotionEndsAt);
        Assert.False(p.PromotionIsPermanent);
        Assert.Equal(200_000, p.PostPromotionTotalMinor);
        Assert.Equal(12, p.Cycles.Count);
        Assert.All(p.Cycles.Take(4), c => Assert.Equal(150_000, c.TotalMinor));
        Assert.All(p.Cycles.Skip(4), c => Assert.Equal(200_000, c.TotalMinor));
        Assert.Equal(Anchor.AddMonths(4), p.Cycles[4].StartsAt);
        Assert.Equal(4 * 150_000 + 8 * 200_000, p.FirstYearTotalMinor);
        Assert.Equal(12 * 200_000, p.FirstYearStandardMinor);
        Assert.Equal(200_000, p.FirstYearSavingsMinor);
        Assert.False(p.RequiresSchedule);           // native repeating coupon, no schedule
        Assert.Empty(p.Warnings);
        Assert.Equal(4, AgreementMath.StripeDurationInMonths("month", 4));
    }

    [Fact]
    public void Percentage_forever_and_once_discounts()
    {
        var forever = new AgreementTerms("month", "USD", new[] { Item("base", AgreementItemKind.Base, 100_000) },
            new[] { Discount("loyal", DiscountType.Percent, null, 12.5m, DiscountDuration.Forever) }, Array.Empty<AgreementPriceChangeTerm>());
        var p = AgreementMath.Project(forever, Anchor);
        Assert.True(p.PromotionIsPermanent);
        Assert.Null(p.PromotionEndsAt);
        Assert.All(p.Cycles, c => Assert.Equal(87_500, c.TotalMinor));
        Assert.Equal(87_500, p.PostPromotionTotalMinor);

        var once = forever with { Discounts = new[] { Discount("welcome", DiscountType.Percent, null, 33.33m, DiscountDuration.Once) } };
        var o = AgreementMath.Project(once, Anchor);
        Assert.Equal(66_670, o.Cycles[0].TotalMinor); // 33,330 off (half away from zero)
        Assert.All(o.Cycles.Skip(1), c => Assert.Equal(100_000, c.TotalMinor));
        Assert.Equal(Anchor.AddMonths(1), o.PromotionEndsAt);
    }

    [Fact]
    public void Discounts_apply_in_order_and_never_go_negative()
    {
        var terms = new AgreementTerms("month", "USD", new[] { Item("base", AgreementItemKind.Base, 10_000) },
            new[] { Discount("pct", DiscountType.Percent, null, 10m, DiscountDuration.Forever), Discount("fix", DiscountType.Fixed, 50_000, null, DiscountDuration.Once) },
            Array.Empty<AgreementPriceChangeTerm>());
        var p = AgreementMath.Project(terms, Anchor);
        Assert.Equal(0, p.Cycles[0].TotalMinor);
        Assert.Equal(new[] { 1_000L, 9_000L }, p.Cycles[0].Discounts.Select(d => d.AmountMinor));
        Assert.Equal(9_000, p.Cycles[1].TotalMinor);
        Assert.Contains("discount_exceeds_subtotal:fix", p.Warnings);
    }

    [Fact]
    public void Dated_discount_snaps_to_the_next_billing_cycle()
    {
        var starts = Anchor.AddMonths(2).AddDays(5); // inside cycle 3 → starts with cycle 4
        var terms = new AgreementTerms("month", "USD", new[] { Item("base", AgreementItemKind.Base, 100_000) },
            new[] { Discount("summer", DiscountType.Fixed, 20_000, null, DiscountDuration.Repeating, 2, starts) }, Array.Empty<AgreementPriceChangeTerm>());
        var p = AgreementMath.Project(terms, Anchor);
        Assert.Equal(new long[] { 100_000, 100_000, 100_000, 80_000, 80_000, 100_000 }, p.Cycles.Take(6).Select(c => c.TotalMinor));
        Assert.Equal(Anchor.AddMonths(3), p.PromotionStartsAt);
        Assert.Equal(Anchor.AddMonths(5), p.PromotionEndsAt);
        Assert.True(p.RequiresSchedule);
    }

    [Fact]
    public void Scheduled_price_change_applies_from_its_cycle()
    {
        var change = new AgreementPriceChangeTerm("renewal", Anchor.AddMonths(6),
            new[] { new AgreementItemTerm("base", AgreementItemKind.Base, "base", 175_000, 1, null, "base-v2"), new AgreementItemTerm("users", AgreementItemKind.Seats, "users", 50_000, 2, null, "users-v2") });
        var p = AgreementMath.Project(Promotion(change), Anchor);
        Assert.Equal(150_000, p.Cycles[3].TotalMinor);
        Assert.Equal(200_000, p.Cycles[5].TotalMinor);
        Assert.Equal(275_000, p.Cycles[6].TotalMinor);
        Assert.Equal("renewal", p.Cycles[6].PriceChangeKey);
        Assert.Equal(200_000, p.PostPromotionTotalMinor);
        Assert.True(p.RequiresSchedule);

        // Removing an item (quantity 0) and adding a new one.
        var remove = new AgreementPriceChangeTerm("trim", Anchor.AddMonths(2), new[]
        {
            new AgreementItemTerm("users", AgreementItemKind.Seats, "users", 50_000, 0, null, "users-v2"),
            new AgreementItemTerm("support", AgreementItemKind.Other, "Premium support", 30_000, 1, null, "support-v1"),
        });
        var items = AgreementMath.ItemsAt(Promotion(remove), Anchor, 2);
        Assert.Equal(new[] { "base", "support" }, items.Select(i => i.ItemKey));
    }

    [Fact]
    public void Annual_agreements_project_one_cycle_and_convert_cycles_to_months()
    {
        var terms = new AgreementTerms("year", "USD", new[] { Item("base", AgreementItemKind.Base, 1_200_000) },
            new[] { Discount("y1", DiscountType.Percent, null, 20m, DiscountDuration.Repeating, 2) }, Array.Empty<AgreementPriceChangeTerm>());
        var p = AgreementMath.Project(terms, Anchor);
        Assert.Single(p.Cycles);
        Assert.Equal(960_000, p.FirstYearTotalMinor);
        Assert.Equal(Anchor.AddYears(2), p.PromotionEndsAt);
        Assert.Equal(24, AgreementMath.StripeDurationInMonths("year", 2));
    }

    [Theory]
    [InlineData(2027, 1, 31, 2027, 3, 1, 2)]    // Jan 31 anchor: Feb 28 is cycle 1, Mar 31 is cycle 2
    [InlineData(2027, 1, 15, 2027, 1, 15, 0)]
    [InlineData(2027, 1, 15, 2027, 1, 15, 0)]
    [InlineData(2027, 1, 15, 2027, 2, 15, 1)]
    [InlineData(2027, 1, 15, 2027, 2, 16, 2)]
    public void Cycle_boundaries_use_calendar_months_from_the_anchor(int ay, int am, int ad, int y, int m, int d, int expected)
    {
        var anchor = new DateTimeOffset(ay, am, ad, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(expected, AgreementMath.FirstCycleAtOrAfter(anchor, "month", new DateTimeOffset(y, m, d, 0, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Cycle_containing_a_date()
    {
        Assert.Equal(0, AgreementMath.CycleContaining(Anchor, "month", Anchor.AddDays(3)));
        Assert.Equal(1, AgreementMath.CycleContaining(Anchor, "month", Anchor.AddMonths(1)));
        Assert.Equal(4, AgreementMath.CycleContaining(Anchor, "month", Anchor.AddMonths(4).AddDays(29)));
    }

    [Fact]
    public void Schedule_phases_follow_discount_and_price_change_boundaries()
    {
        var dated = Discount("q3", DiscountType.Percent, null, 10m, DiscountDuration.Repeating, 2, Anchor.AddMonths(6).AddHours(1));
        var change = new AgreementPriceChangeTerm("increase", Anchor.AddMonths(9),
            new[] { new AgreementItemTerm("base", AgreementItemKind.Base, "base", 160_000, 1, null, "base-v2") });
        var terms = Promotion(change) with { Discounts = new[] { Promotion().Discounts[0], dated } };
        var phases = AgreementMath.Phases(terms, Anchor, 0);
        // cycles 0-3 intro, 4-6 standard, 7-8 q3, 9 standard, 10+ increased price
        Assert.Equal(new[] { 0, 4, 7, 9 }, phases.Select(p => p.FromCycle));
        Assert.Equal(new[] { "intro" }, phases[0].DiscountKeys);
        Assert.Empty(phases[1].DiscountKeys);
        Assert.Equal(new[] { "q3" }, phases[2].DiscountKeys);
        Assert.Equal("base-v2", phases[3].Items.First(i => i.ItemKey == "base").Ref);
        Assert.Null(phases[^1].EndsAt);
        Assert.Equal(Anchor.AddMonths(4), phases[0].EndsAt);

        // From cycle 5 on, earlier boundaries disappear.
        var later = AgreementMath.Phases(terms, Anchor, 5);
        Assert.Equal(new[] { 5, 7, 9 }, later.Select(p => p.FromCycle));

        // Nothing left to change → one phase (the caller releases the schedule).
        Assert.Single(AgreementMath.Phases(Promotion(), Anchor, 4));
    }

    [Fact]
    public void Valid_terms_pass_validation()
    {
        Assert.Empty(AgreementMath.Validate(Promotion(), "checkout", Now));
        Assert.Empty(AgreementMath.Validate(Promotion(), "manual", Now));
    }

    [Theory]
    [InlineData("no_base", "base_item_required")]
    [InlineData("two_base", "base_item_required")]
    [InlineData("dup_item", "duplicate_item")]
    [InlineData("dup_discount_key", "duplicate_discount")]
    [InlineData("dup_discount_terms", "duplicate_discount")]
    [InlineData("checkout_two_first_cycle", "checkout_single_discount")]
    [InlineData("percent_over_100", "invalid_percent")]
    [InlineData("percent_decimals", "invalid_percent")]
    [InlineData("fixed_without_amount", "invalid_amount")]
    [InlineData("repeating_without_cycles", "invalid_cycles")]
    [InlineData("forever_with_cycles", "invalid_cycles")]
    [InlineData("dated_in_past", "start_date_past")]
    [InlineData("dated_without_date", "start_date_required")]
    [InlineData("zero_quantity", "invalid_quantity")]
    [InlineData("base_quantity", "invalid_quantity")]
    [InlineData("negative_amount", "invalid_amount")]
    [InlineData("bad_key", "invalid_key")]
    [InlineData("zero_total", "amount_required")]
    [InlineData("change_removes_base", "base_item_required")]
    [InlineData("change_in_past", "effective_date_past")]
    [InlineData("change_kind", "kind_mismatch")]
    [InlineData("bad_interval", "invalid_interval")]
    public void Invalid_terms_are_rejected(string scenario, string code)
    {
        var t = Promotion();
        var b = t.Items[0];
        var u = t.Items[1];
        var d = t.Discounts[0];
        AgreementPriceChangeTerm Change(DateTimeOffset at, params AgreementItemTerm[] items) => new("c1", at, items);
        t = scenario switch
        {
            "no_base" => t with { Items = new[] { u } },
            "two_base" => t with { Items = new[] { b, b with { ItemKey = "base2" } } },
            "dup_item" => t with { Items = new[] { b, u, u } },
            "dup_discount_key" => t with { Discounts = new[] { d, d with { AmountOffMinor = 100 } } },
            "dup_discount_terms" => t with { Discounts = new[] { d, d with { DiscountKey = "intro2" } } },
            "checkout_two_first_cycle" => t with { Discounts = new[] { d, d with { DiscountKey = "x", AmountOffMinor = 1 } } },
            "percent_over_100" => t with { Discounts = new[] { d with { Type = DiscountType.Percent, AmountOffMinor = null, PercentOff = 101m } } },
            "percent_decimals" => t with { Discounts = new[] { d with { Type = DiscountType.Percent, AmountOffMinor = null, PercentOff = 10.555m } } },
            "fixed_without_amount" => t with { Discounts = new[] { d with { AmountOffMinor = null } } },
            "repeating_without_cycles" => t with { Discounts = new[] { d with { Cycles = null } } },
            "forever_with_cycles" => t with { Discounts = new[] { d with { Duration = DiscountDuration.Forever } } },
            "dated_in_past" => t with { Discounts = new[] { d with { Start = DiscountStart.Date, StartsAt = Now.AddDays(-1) } } },
            "dated_without_date" => t with { Discounts = new[] { d with { Start = DiscountStart.Date } } },
            "zero_quantity" => t with { Items = new[] { b, u with { Quantity = 0 } } },
            "base_quantity" => t with { Items = new[] { b with { Quantity = 2 }, u } },
            "negative_amount" => t with { Items = new[] { b, u with { UnitAmountMinor = -1 } } },
            "bad_key" => t with { Items = new[] { b, u with { ItemKey = "Users Extra" } } },
            "zero_total" => t with { Items = new[] { b with { UnitAmountMinor = 0 } }, Discounts = Array.Empty<AgreementDiscountTerm>() },
            "change_removes_base" => t with { PriceChanges = new[] { Change(Now.AddMonths(3), b with { Quantity = 0 }) } },
            "change_in_past" => t with { PriceChanges = new[] { Change(Now.AddDays(-1), b with { UnitAmountMinor = 1 }) } },
            "change_kind" => t with { PriceChanges = new[] { Change(Now.AddMonths(3), u with { Kind = AgreementItemKind.Addon }) } },
            "bad_interval" => t with { Interval = "week" },
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };
        var errors = AgreementMath.Validate(t, "checkout", Now);
        Assert.Contains(errors, e => e.Code == code);
    }

    [Fact]
    public void Terms_are_rebuilt_from_stored_rows_without_canceled_changes()
    {
        var a = new AgreementRow { Id = Guid.NewGuid(), BillingInterval = "month", Currency = "USD" };
        var change = new AgreementPriceChangeRow { Id = Guid.NewGuid(), ChangeKey = "up", EffectiveAt = Anchor.AddMonths(3), Status = "scheduled" };
        var canceled = new AgreementPriceChangeRow { Id = Guid.NewGuid(), ChangeKey = "old", EffectiveAt = Anchor.AddMonths(2), Status = "canceled" };
        var items = new List<AgreementItemRow>
        {
            new() { Id = Guid.NewGuid(), ItemKey = "base", Kind = "base", Description = "Base", UnitAmountMinor = 100, Quantity = 1, Version = 1 },
            new() { Id = Guid.NewGuid(), ItemKey = "base", Kind = "base", Description = "Base", UnitAmountMinor = 120, Quantity = 1, Version = 2, PriceChangeId = canceled.Id },
            new() { Id = Guid.NewGuid(), ItemKey = "base", Kind = "base", Description = "Base", UnitAmountMinor = 150, Quantity = 1, Version = 3, PriceChangeId = change.Id },
        };
        var bundle = new AgreementBundle(a, items, new List<AgreementDiscountRow>(), new List<AgreementPriceChangeRow> { change, canceled });
        var terms = bundle.Terms();
        Assert.Single(terms.Items);
        Assert.Single(terms.PriceChanges);
        var p = AgreementMath.Project(terms, Anchor);
        Assert.Equal(100, p.Cycles[2].TotalMinor);
        Assert.Equal(150, p.Cycles[3].TotalMinor);
        Assert.Equal(items[2].Id, bundle.ItemByRef(terms.PriceChanges[0].Items[0].Ref)!.Id);
    }
}
