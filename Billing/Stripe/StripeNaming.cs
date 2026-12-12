namespace NexaApi.Billing.Stripe;

/// <summary>
/// Single source of the names and metadata of every Stripe object Nexa creates, so that products of different SaaS products never share a
/// display name in Stripe, Checkout or invoices. The SaaS product display name always comes from the Nexa product catalog (never hardcoded):
///   plan product   "{Product} – {Plan}"                      price nickname "{Product} – {Plan} – Monthly|Annual"
///   add-on product "{Product} – {Add-on}"                    price nickname "{Product} – {Add-on} – Monthly|Annual|One-time"
///   agreement      "{Product} – Enterprise – {Organization}" (+ " – {Item}" for additional line items)
/// Customer-facing names inside each SaaS product (Starter, Professional…) are NOT changed: only the Stripe objects carry the prefix.
/// </summary>
public static class StripeNaming
{
    public const string Separator = " – ";

    public static string PlanProduct(string productName, string planName) => Join(productName, planName);
    public static string AddonProduct(string productName, string addonName) => Join(productName, TitleCase(addonName));
    public static string AgreementProduct(string productName, string organizationName) => Join(productName, "Enterprise", organizationName);
    public static string AgreementItemProduct(string productName, string organizationName, string itemDescription) => Join(productName, "Enterprise", organizationName, TitleCase(itemDescription));

    /// <summary>Price nickname: the owning product name plus the billing interval label.</summary>
    public static string PriceNickname(string productDisplayName, string interval) => Join(productDisplayName, IntervalLabel(interval));

    public static string IntervalLabel(string? interval) => interval?.ToLowerInvariant() switch
    {
        "month" => "Monthly",
        "year" => "Annual",
        "week" => "Weekly",
        "day" => "Daily",
        null or "" or "one_time" => "One-time",
        var other => other,
    };

    public static string Environment(bool isLiveKey) => isLiveKey ? "live" : "test";

    /// <summary>Canonical metadata keys shared by every Stripe object. Values are Nexa identifiers (product code, plan key, add-on code, agreement id).</summary>
    public static Dictionary<string, string> Metadata(bool isLiveKey, string productCode, string? planKey = null, string? addonCode = null,
        Guid? agreementId = null, Guid? orgId = null)
    {
        var m = new Dictionary<string, string> { ["nexa_managed"] = "true", ["nexa_environment"] = Environment(isLiveKey), ["nexa_product"] = productCode };
        if (planKey is not null) m["nexa_plan"] = planKey;
        if (addonCode is not null) m["nexa_addon"] = addonCode;
        if (agreementId is not null) m["nexa_agreement_id"] = agreementId.Value.ToString();
        if (orgId is not null) m["nexa_org_id"] = orgId.Value.ToString();
        return m;
    }

    /// <summary>
    /// Display capitalization for Stripe names only: every word starts with a capital letter. Words that already carry capitals or digits
    /// (AI, GB, 5M, WhatsApp, 25, 5,000) are kept exactly, so quantities and identifiers never change; the catalog name itself is untouched.
    /// </summary>
    public static string TitleCase(string name) => string.Join(' ', name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w =>
        w.Any(char.IsDigit) || w.Skip(1).Any(char.IsUpper) || !char.IsLower(w[0]) ? w : char.ToUpperInvariant(w[0]) + w[1..]));

    private static string Join(params string[] parts) => string.Join(Separator, parts.Select(p => p.Trim()).Where(p => p.Length > 0));
}
