using NexaApi.Billing.Domain;

namespace NexaApi.Tests.Billing;

public class TokenNormalizerTests
{
    // Test fixture values only — not real provider prices.
    private static readonly ModelPricing Pricing = new(Guid.NewGuid(), "qa", "qa-model", "USD", 1m, 4m, 0.5m, 1m, 4m, 0.25m);

    [Fact]
    public void Weights_apply_to_uncached_input_cached_input_and_output()
    {
        var r = TokenNormalizer.Normalize(new AiTokenUsage(1200, 300, 200, null), Pricing, inputIncludesCached: true);
        Assert.Equal(1000 + 50 + 1200, r.BillableTokens);
        Assert.Equal(0.0023m, r.EstimatedCost);
        Assert.Equal("USD", r.Currency);
    }

    [Fact]
    public void Cached_tokens_are_added_when_provider_reports_them_separately()
    {
        var r = TokenNormalizer.Normalize(new AiTokenUsage(1000, 0, 200, null), Pricing, inputIncludesCached: false);
        Assert.Equal(1000 + 50, r.BillableTokens);
    }

    [Fact]
    public void Fractional_billable_tokens_round_up()
    {
        var r = TokenNormalizer.Normalize(new AiTokenUsage(1, 0, 1, null), Pricing with { CachedInputWeight = 0.3m }, inputIncludesCached: false);
        Assert.Equal(2, r.BillableTokens); // 1 + 0.3 → 2
    }

    [Fact]
    public void Without_pricing_raw_tokens_are_billed_and_cost_is_zero()
    {
        var r = TokenNormalizer.Normalize(new AiTokenUsage(100, 50, 0, 10), null);
        Assert.Equal(150, r.BillableTokens);
        Assert.Equal(0m, r.EstimatedCost);
    }

    [Fact]
    public void Cached_tokens_larger_than_input_never_go_negative()
    {
        var r = TokenNormalizer.Normalize(new AiTokenUsage(10, 0, 50, null), Pricing, inputIncludesCached: true);
        Assert.True(r.BillableTokens >= 0);
        Assert.True(r.EstimatedCost >= 0);
    }

    [Fact]
    public void ActualTokens_CountsProviderTokensOnce_IgnoresWeights_KeepsCost()
    {
        // 1,000 input of which 200 cached; 500 output of which 300 reasoning (already inside the output total).
        var usage = new AiTokenUsage(1000, 500, 200, 300);
        var weighted = TokenNormalizer.Normalize(usage, Pricing);
        var actual = TokenNormalizer.Normalize(usage, TokenNormalizer.ActualTokens(Pricing));
        Assert.Equal(1500, actual.BillableTokens);            // no multiplier, reasoning and cached not double counted
        Assert.NotEqual(weighted.BillableTokens, actual.BillableTokens);
        Assert.Equal(weighted.EstimatedCost, actual.EstimatedCost); // model prices still drive the internal cost
        Assert.Null(TokenNormalizer.ActualTokens(null));
    }

    [Fact]
    public void LeadSphere_IsAnActualTokenProduct_ByDefault_NextHireIsNot()
    {
        var o = new NexaApi.Billing.AiBillingOptions();
        Assert.Contains("leadsphere", o.ActualTokenProducts);
        Assert.DoesNotContain("nexthire", o.ActualTokenProducts);
    }
}
