namespace NexaApi.Billing;

/// <summary>Billing configuration (section "Billing"). Secrets come from environment / Key Vault, never from source control.</summary>
public class BillingOptions
{
    public const string SectionName = "Billing";

    /// <summary>Days a past_due subscription keeps full access before paid operations are restricted.</summary>
    public int GracePeriodDays { get; set; } = 7;

    /// <summary>Default validity of purchased credits when the add-on does not define one.</summary>
    public int PurchasedCreditValidityMonths { get; set; } = 12;

    /// <summary>Default lifetime of a usage reservation before it is released automatically.</summary>
    public int ReservationTtlMinutes { get; set; } = 15;

    /// <summary>Hard ceiling for a reservation lifetime requested by a product.</summary>
    public int MaxReservationTtlMinutes { get; set; } = 120;

    /// <summary>Cache lifetime of resolved entitlements (only for reads; reservations always read fresh data).</summary>
    public int EntitlementCacheSeconds { get; set; } = 60;

    /// <summary>Origins allowed in client-supplied success / cancel / return URLs.</summary>
    public List<string> AllowedRedirectOrigins { get; set; } = new();

    /// <summary>Org roles allowed to manage billing (checkout, changes, cancellation, invoices, portal).</summary>
    public List<string> BillingAdminRoles { get; set; } = new() { "owner", "admin" };

    public StripeBillingOptions Stripe { get; set; } = new();
    public AiBillingOptions Ai { get; set; } = new();
    public MaintenanceOptions Maintenance { get; set; } = new();
}

public class StripeBillingOptions
{
    /// <summary>Falls back to the legacy "Stripe:SecretKey" when empty.</summary>
    public string? SecretKey { get; set; }
    public string? PublishableKey { get; set; }
    /// <summary>Signing secret of the v1/integrations/stripe/webhook endpoint. Falls back to "Stripe:WebhookSecret".</summary>
    public string? WebhookSecret { get; set; }
    /// <summary>Optional pinned API version sent with requests; empty = SDK default.</summary>
    public string? ApiVersion { get; set; }
    public string? CheckoutSuccessUrl { get; set; }
    public string? CheckoutCancelUrl { get; set; }
    public string? PortalReturnUrl { get; set; }
    /// <summary>Optional Customer Portal configuration id (bpc_...).</summary>
    public string? PortalConfigurationId { get; set; }
    /// <summary>create_prorations | always_invoice | none — used for immediate upgrades.</summary>
    public string UpgradeProrationBehavior { get; set; } = "always_invoice";
    /// <summary>Allow catalog sync / customer creation against a live key. Off by default.</summary>
    public bool AllowLiveMode { get; set; }
}

public class AiBillingOptions
{
    /// <summary>Reject AI reservations for models without a pricing record (keeps spend measurable).</summary>
    public bool RequireModelPricing { get; set; } = true;
    /// <summary>Provider token totals include cached input tokens (OpenAI/Azure OpenAI semantics).</summary>
    public bool InputTokensIncludeCached { get; set; } = true;
}

public class MaintenanceOptions
{
    public bool Enabled { get; set; } = true;
    public int IntervalSeconds { get; set; } = 60;
}
