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
    public ConsoleOptions Console { get; set; } = new();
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
    /// <summary>
    /// Per-product redirect URLs (key = product key, e.g. "leadsphere", "nexthire"). They take precedence over the global
    /// CheckoutSuccessUrl / CheckoutCancelUrl / PortalReturnUrl, which remain the fallback. All of them are validated against
    /// Billing:AllowedRedirectOrigins before use.
    /// </summary>
    public Dictionary<string, ProductRedirectOptions> Products { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Customer Portal configuration id (bpc_...). Required to open the portal: the configuration must disable subscription updates and
    /// cancellation so plan changes always go through Nexa's policy (previews, downgrade scheduling, entitlements). Without it Stripe would
    /// apply the account's default portal, whose features Nexa does not control, so portal sessions are refused (fail closed).
    /// </summary>
    public string? PortalConfigurationId { get; set; }
    /// <summary>create_prorations | always_invoice | none — used for immediate upgrades.</summary>
    public string UpgradeProrationBehavior { get; set; } = "always_invoice";
    /// <summary>Allow catalog sync / customer creation against a live key. Off by default.</summary>
    public bool AllowLiveMode { get; set; }
}

public class ProductRedirectOptions
{
    public string? CheckoutSuccessUrl { get; set; }
    public string? CheckoutCancelUrl { get; set; }
    public string? PortalReturnUrl { get; set; }
}

public class AiBillingOptions
{
    /// <summary>Reject AI reservations for models without a pricing record (keeps spend measurable).</summary>
    public bool RequireModelPricing { get; set; } = true;
    /// <summary>Provider token totals include cached input tokens (OpenAI/Azure OpenAI semantics).</summary>
    public bool InputTokensIncludeCached { get; set; } = true;
    /// <summary>
    /// Products whose customer allowance counts ACTUAL provider tokens: 1 provider token = 1 consumed token, whatever the model. For them
    /// pricing weights are ignored when deducting (they still never affect cost, which always uses the model's prices). LeadSphere by owner
    /// decision (Phase 6.2): no multipliers, no AI-credit conversion. Other products keep their configured weights.
    /// </summary>
    public List<string> ActualTokenProducts { get; set; } = new() { "leadsphere" };
    /// <summary>Known provider deployments (inventory, not secrets) so the console can flag deployments without pricing.</summary>
    public List<AiDeploymentInfo> Deployments { get; set; } = new();
}

public class AiDeploymentInfo
{
    public string Provider { get; set; } = "azure-openai";
    public string Deployment { get; set; } = "";
    public string Model { get; set; } = "";
    public string? ModelVersion { get; set; }
    public string? Region { get; set; }
    public string? DeploymentType { get; set; }
    public string? Notes { get; set; }

    /// <summary>Inventory verified in the Azure NEXA subscription (resource nexa-open-ai, Central US). Override with Billing:Ai:Deployments.</summary>
    public static IEnumerable<AiDeploymentInfo> KnownDefaults() => new[]
    {
        new AiDeploymentInfo { Deployment = "whatsapp-bot", Model = "gpt-4o-mini", ModelVersion = "2024-07-18", Region = "centralus", DeploymentType = "GlobalStandard",
            Notes = "NextHire agents / WhatsApp; LeadSphere prospecting (prod)" },
        new AiDeploymentInfo { Deployment = "doc-analyzer", Model = "gpt-4.1-mini", ModelVersion = "2025-04-14", Region = "centralus", DeploymentType = "GlobalStandard",
            Notes = "Document analysis" },
        new AiDeploymentInfo { Deployment = "leadsphere-discovery", Model = "gpt-5-mini", ModelVersion = "2025-08-07", Region = "centralus", DeploymentType = "GlobalStandard",
            Notes = "LeadSphere prospecting (dev). Reasoning model: pricing must be added before metering is enforced." },
    };
}

/// <summary>Administration console behaviour.</summary>
public class ConsoleOptions
{
    /// <summary>Usage ratio (used + reserved) / limit from which an organization is "approaching" a limit.</summary>
    public decimal UsageWarningRatio { get; set; } = 0.8m;
    /// <summary>Max subscriptions evaluated for limit warnings per request (bounded work).</summary>
    public int UsageWarningScanLimit { get; set; } = 100;
    /// <summary>
    /// Set to true only after an operator has observed real Stripe-delivered webhooks on the configured endpoint
    /// (see docs/billing/stripe-setup-checklist.md). The console never infers it.
    /// </summary>
    public bool WebhookDeliveryVerified { get; set; }
    /// <summary>API version configured on the Stripe webhook endpoint (informational; Stripe does not expose it to the receiver).</summary>
    public string? WebhookEndpointApiVersion { get; set; }
}

public class MaintenanceOptions
{
    public bool Enabled { get; set; } = true;
    public int IntervalSeconds { get; set; } = 60;
}
