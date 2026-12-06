namespace NexaApi.Billing.Domain;

public sealed record ModelPricing(
    Guid Id,
    string Provider,
    string Model,
    string Currency,
    decimal InputPricePerMillion,
    decimal OutputPricePerMillion,
    decimal? CachedInputPricePerMillion,
    decimal InputWeight,
    decimal OutputWeight,
    decimal CachedInputWeight);

public sealed record AiTokenUsage(long InputTokens, long OutputTokens, long CachedInputTokens, long? ReasoningTokens);

public sealed record NormalizedAiUsage(long BillableTokens, decimal EstimatedCost, string Currency);

/// <summary>
/// Converts raw provider tokens into the customer-facing billing unit ("normalized tokens") and an estimated
/// provider cost. Raw tokens are stored separately; weights come from the pricing version used, so changing
/// weights never re-rates past events.
///
/// Provider totals already include cached input tokens (in input) and reasoning tokens (in output) for
/// OpenAI / Azure OpenAI, so they are not added again.
/// </summary>
public static class TokenNormalizer
{
    public static NormalizedAiUsage Normalize(AiTokenUsage usage, ModelPricing? pricing, bool inputIncludesCached = true)
    {
        if (usage.InputTokens < 0 || usage.OutputTokens < 0 || usage.CachedInputTokens < 0)
            throw new ArgumentOutOfRangeException(nameof(usage), "Token counts cannot be negative.");

        var cached = usage.CachedInputTokens;
        var uncachedInput = inputIncludesCached ? Math.Max(0, usage.InputTokens - cached) : usage.InputTokens;

        if (pricing is null)
            return new NormalizedAiUsage(uncachedInput + cached + usage.OutputTokens, 0m, "USD");

        var billable = uncachedInput * pricing.InputWeight + cached * pricing.CachedInputWeight + usage.OutputTokens * pricing.OutputWeight;
        var cost = (uncachedInput * pricing.InputPricePerMillion
                    + cached * (pricing.CachedInputPricePerMillion ?? pricing.InputPricePerMillion)
                    + usage.OutputTokens * pricing.OutputPricePerMillion) / 1_000_000m;

        return new NormalizedAiUsage((long)Math.Ceiling(billable), decimal.Round(cost, 8, MidpointRounding.AwayFromZero), pricing.Currency);
    }

    /// <summary>The same pricing with every weight at 1: the allowance counts actual tokens; prices (cost) are unchanged.</summary>
    public static ModelPricing? ActualTokens(ModelPricing? pricing) =>
        pricing is null ? null : pricing with { InputWeight = 1m, OutputWeight = 1m, CachedInputWeight = 1m };
}
