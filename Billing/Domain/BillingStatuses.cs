namespace NexaApi.Billing.Domain;

/// <summary>Normalized subscription lifecycle states stored in product_subscriptions.status.</summary>
public static class SubscriptionStatus
{
    public const string Pending = "pending";
    public const string Trialing = "trialing";
    public const string Active = "active";
    public const string PastDue = "past_due";
    public const string Unpaid = "unpaid";
    public const string Paused = "paused";
    public const string Incomplete = "incomplete";
    public const string IncompleteExpired = "incomplete_expired";
    public const string Canceled = "canceled";
    public const string Expired = "expired";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    {
        Pending, Trialing, Active, PastDue, Unpaid, Paused, Incomplete, IncompleteExpired, Canceled, Expired
    };

    /// <summary>States in which the subscription is still alive (a new checkout for the product is not allowed).</summary>
    public static readonly IReadOnlySet<string> Live = new HashSet<string> { Trialing, Active, PastDue, Unpaid, Paused, Incomplete };

    /// <summary>Stripe subscription status → Nexa status. Unknown values map to pending (no access).</summary>
    public static string FromStripe(string? stripeStatus) => stripeStatus switch
    {
        "trialing" => Trialing,
        "active" => Active,
        "past_due" => PastDue,
        "unpaid" => Unpaid,
        "paused" => Paused,
        "incomplete" => Incomplete,
        "incomplete_expired" => IncompleteExpired,
        "canceled" => Canceled,
        _ => Pending
    };
}

public static class FeatureValueType
{
    public const string Boolean = "boolean";
    public const string Capacity = "capacity";
    public const string Consumption = "consumption";
    public const string Budget = "budget";
}

public static class RolloutStatus
{
    public const string Available = "available";
    public const string Beta = "beta";
    public const string Planned = "planned";
    public const string Disabled = "disabled";

    public static bool IsAdvertised(string? status) => status is Available or Beta;
}

public static class BillingInterval
{
    public const string Month = "month";
    public const string Year = "year";
    public const string OneTime = "one_time";
}

public static class CreditTypes
{
    public const string AiTokens = "ai_tokens";
    public const string MarketSearches = "market_searches";
    public const string OutboundEmails = "outbound_emails";

    /// <summary>
    /// Consumption feature whose overflow can be paid with a credit type. AI tokens apply to every product. Market-search and
    /// outbound-email credits are LeadSphere-only, and only exist once an add-on of that credit type is active and purchased
    /// (the LeadSphere packages are inactive until their expiration and consumption policy is approved).
    /// </summary>
    public static string? ForFeature(string shortKey, string? product = null) => shortKey switch
    {
        FeatureKeys.AiTokensMonthly => AiTokens,
        "search.market.monthly" when IsLeadSphere(product) => MarketSearches,
        "messaging.email.monthly" when IsLeadSphere(product) => OutboundEmails,
        _ => null,
    };

    private static bool IsLeadSphere(string? product) => string.Equals(product, "leadsphere", StringComparison.OrdinalIgnoreCase);
}

public static class FeatureKeys
{
    public const string AiTokensMonthly = "ai.tokens.monthly";
    public const string AiBudgetMonthly = "ai.budget.monthly";

    public static string Full(string productCode, string key) =>
        key.StartsWith(productCode + ".", StringComparison.OrdinalIgnoreCase) ? key : $"{productCode}.{key}";

    public static string Short(string productCode, string fullKey) =>
        fullKey.StartsWith(productCode + ".", StringComparison.OrdinalIgnoreCase) ? fullKey[(productCode.Length + 1)..] : fullKey;
}
