using NexaApi.Billing.Domain;

namespace NexaApi.Tests.Billing;

public class AccessPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private static AccessDecision Eval(string? status, DateTimeOffset? pastDueSince = null, bool orgSuspended = false, DateTimeOffset? subSuspended = null,
        DateTimeOffset? contractStart = null, DateTimeOffset? contractEnd = null) =>
        AccessPolicy.Evaluate(new AccessInput(status, pastDueSince, orgSuspended, subSuspended, contractStart, contractEnd), Now, gracePeriodDays: 7);

    [Theory]
    [InlineData("active", AccessLevel.Full)]
    [InlineData("trialing", AccessLevel.Full)]
    [InlineData("unpaid", AccessLevel.Restricted)]
    [InlineData("paused", AccessLevel.Restricted)]
    [InlineData("pending", AccessLevel.None)]
    [InlineData("incomplete", AccessLevel.None)]
    [InlineData("incomplete_expired", AccessLevel.None)]
    [InlineData("canceled", AccessLevel.None)]
    [InlineData("expired", AccessLevel.None)]
    [InlineData("something_new", AccessLevel.None)]
    public void Status_maps_to_access_level(string status, AccessLevel expected) => Assert.Equal(expected, Eval(status).Level);

    [Fact]
    public void No_subscription_means_no_access() => Assert.Equal("no_subscription", Eval(null).Reason);

    [Fact]
    public void Past_due_keeps_full_access_inside_grace_period()
    {
        var d = Eval("past_due", pastDueSince: Now.AddDays(-6.9));
        Assert.Equal(AccessLevel.Full, d.Level);
        Assert.Equal("past_due_grace_period", d.Reason);
        Assert.Equal(Now.AddDays(-6.9).AddDays(7), d.GraceEndsAt);
    }

    [Fact]
    public void Past_due_is_restricted_after_grace_period() =>
        Assert.Equal(AccessLevel.Restricted, Eval("past_due", pastDueSince: Now.AddDays(-7)).Level);

    [Fact]
    public void Administrative_suspension_wins_over_active_status()
    {
        Assert.Equal("organization_suspended", Eval("active", orgSuspended: true).Reason);
        Assert.Equal("subscription_suspended", Eval("active", subSuspended: Now.AddDays(-1)).Reason);
    }

    [Fact]
    public void Contract_window_is_enforced()
    {
        Assert.Equal("contract_not_started", Eval("active", contractStart: Now.AddDays(1)).Reason);
        Assert.Equal("contract_expired", Eval("active", contractEnd: Now).Reason);
        Assert.Equal(AccessLevel.Full, Eval("active", contractStart: Now.AddDays(-1), contractEnd: Now.AddDays(1)).Level);
    }

    [Theory]
    [InlineData("active", "active")]
    [InlineData("past_due", "past_due")]
    [InlineData("incomplete_expired", "incomplete_expired")]
    [InlineData("canceled", "canceled")]
    [InlineData("weird", "pending")]
    [InlineData(null, "pending")]
    public void Stripe_status_normalization(string? stripe, string expected) => Assert.Equal(expected, SubscriptionStatus.FromStripe(stripe));
}
