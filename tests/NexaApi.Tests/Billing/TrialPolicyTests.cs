using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Billing.Services;

namespace NexaApi.Tests.Billing;

/// <summary>Phase 6.1: card-less product trials (access, period, identity canonicalization).</summary>
public class TrialPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    private static AccessDecision Eval(string status, DateTimeOffset? trialEnd, bool cardless = true, bool orgSuspended = false) =>
        AccessPolicy.Evaluate(new AccessInput(status, null, orgSuspended, null, null, null, cardless, trialEnd), Now, gracePeriodDays: 7);

    [Fact]
    public void Active_trial_has_full_access_until_its_end() =>
        Assert.Equal((AccessLevel.Full, "trialing"), (Eval("trialing", Now.AddDays(3)).Level, Eval("trialing", Now.AddDays(3)).Reason));

    [Fact]
    public void Trial_past_its_end_is_restricted_even_before_maintenance_runs()
    {
        var d = Eval("trialing", Now.AddSeconds(-1));
        Assert.Equal(AccessLevel.Restricted, d.Level);
        Assert.Equal("trial_expired", d.Reason);
    }

    [Fact]
    public void Expired_trial_keeps_read_access_unlike_an_expired_paid_subscription()
    {
        Assert.Equal(AccessLevel.Restricted, Eval("expired", Now.AddDays(-1)).Level);
        Assert.Equal(AccessLevel.None, Eval("expired", null, cardless: false).Level);
    }

    [Fact]
    public void Suspension_still_wins_over_a_trial() => Assert.Equal(AccessLevel.None, Eval("trialing", Now.AddDays(3), orgSuspended: true).Level);

    [Fact]
    public void Stripe_trialing_is_not_a_cardless_trial()
    {
        var s = new SubscriptionRow { Status = "trialing", BillingMode = "stripe", TrialEnd = Now.AddDays(5) };
        Assert.False(s.IsCardlessTrial);
        var t = new SubscriptionRow { Status = "trialing", BillingMode = "manual", TrialEnd = Now.AddDays(5) };
        Assert.True(t.IsCardlessTrial);
        var converted = new SubscriptionRow { Status = "active", BillingMode = "stripe", TrialEnd = null };
        Assert.False(converted.IsCardlessTrial);
    }

    [Theory]
    [InlineData("Jane.Doe+trial@Gmail.com", "janedoe@gmail.com")]
    [InlineData("jane.doe@googlemail.com", "janedoe@gmail.com")]
    [InlineData("ops+lead@acme.io", "ops@acme.io")]
    [InlineData("  OPS@ACME.IO ", "ops@acme.io")]
    public void Identity_hash_canonicalizes_aliases_of_the_same_mailbox(string email, string canonical) =>
        Assert.Equal(TrialService.IdentityHash(canonical), TrialService.IdentityHash(email));

    [Fact]
    public void Dots_are_significant_outside_gmail() =>
        Assert.NotEqual(TrialService.IdentityHash("jane.doe@acme.io"), TrialService.IdentityHash("janedoe@acme.io"));

    [Fact]
    public void Identity_hash_does_not_contain_the_email() =>
        Assert.DoesNotContain("acme", TrialService.IdentityHash("ops@acme.io"));
}
