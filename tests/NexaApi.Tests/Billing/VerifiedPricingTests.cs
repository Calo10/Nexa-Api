using NexaApi.Billing.Domain;

namespace NexaApi.Tests.Billing;

/// <summary>Verified Azure OpenAI Global Standard prices seeded by 004 (Azure Retail Prices API, 2026-12-05).</summary>
public class VerifiedPricingTests
{
    private static readonly ModelPricing Gpt4oMini = new(Guid.NewGuid(), "azure-openai", "gpt-4o-mini", "USD", 0.15m, 0.60m, 0.075m, 1m, 1m, 1m);

    [Fact]
    public void Seed_004_contains_the_verified_prices_and_no_unverified_models()
    {
        var sql = CommercialCatalog.Script("004-billing-ai-model-pricing-azure.sql");
        Assert.Contains("VALUES (N'azure-openai', N'gpt-4o-mini', N'whatsapp-bot', 'USD', 0.15, 0.60, 0.075", sql);
        Assert.Contains("VALUES (N'azure-openai', N'gpt-4.1-mini', N'doc-analyzer', 'USD', 0.40, 1.60, 0.10", sql);
        Assert.DoesNotContain("VALUES (N'azure-openai', N'gpt-5-mini'", sql);
    }

    [Fact]
    public void Cached_input_is_counted_once_and_priced_at_the_cached_rate()
    {
        // Azure reports prompt_tokens INCLUDING cached tokens: 10,000 prompt (4,000 cached) + 2,000 completion.
        var r = TokenNormalizer.Normalize(new AiTokenUsage(10_000, 2_000, 4_000, null), Gpt4oMini, inputIncludesCached: true);
        Assert.Equal(12_000, r.BillableTokens); // raw tokens, cached not double counted
        Assert.Equal(6_000 * 0.15m / 1_000_000 + 4_000 * 0.075m / 1_000_000 + 2_000 * 0.60m / 1_000_000, r.EstimatedCost); // 0.0024
    }

    [Fact]
    public void Reasoning_tokens_are_part_of_output_and_not_added_twice()
    {
        var withReasoning = TokenNormalizer.Normalize(new AiTokenUsage(1_000, 3_000, 0, 2_000), Gpt4oMini, inputIncludesCached: true);
        var without = TokenNormalizer.Normalize(new AiTokenUsage(1_000, 3_000, 0, null), Gpt4oMini, inputIncludesCached: true);
        Assert.Equal(without.BillableTokens, withReasoning.BillableTokens);
        Assert.Equal(without.EstimatedCost, withReasoning.EstimatedCost);
    }
}
