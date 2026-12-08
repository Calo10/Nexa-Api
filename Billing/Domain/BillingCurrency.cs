namespace NexaApi.Billing.Domain;

/// <summary>
/// CreativeOne bills every product in USD only (subscriptions, add-ons, enterprise agreements, invoices, refunds). Amounts are stored in minor units
/// of the stated currency, so a non-USD amount must never be reinterpreted as USD cents and nothing is converted silently.
/// </summary>
public static class BillingCurrency
{
    public const string Code = "USD";
    /// <summary>Stripe uses lowercase ISO codes.</summary>
    public const string StripeCode = "usd";

    public static bool IsUsd(string? currency) => string.Equals(currency?.Trim(), Code, StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns "USD" or throws 400 <c>unsupported_currency</c>.</summary>
    public static string Require(string? currency, string field = "currency") =>
        IsUsd(currency) ? Code : throw BillingException.BadRequest($"Only USD is supported ({field}: '{currency}'). All billing is in USD.", "unsupported_currency");
}
