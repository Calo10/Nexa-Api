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
}
