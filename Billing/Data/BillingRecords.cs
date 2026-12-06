using NexaApi.Billing.Domain;
namespace NexaApi.Billing.Data;

public class ProductRow
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsActive { get; set; }
    public string? StripeProductId { get; set; }
    public string? MetadataJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public class PlanRow
{
    public Guid Id { get; set; }
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? ProductKey { get; set; }
    public bool IsActive { get; set; }
    public bool IsPublic { get; set; }
    public bool IsCustom { get; set; }
    public Guid? CustomOrgId { get; set; }
    public int TierRank { get; set; }
    public int TrialDays { get; set; }
    public string? StripeProductId { get; set; }
}

public class PlanPriceRow
{
    public Guid Id { get; set; }
    public Guid PlanId { get; set; }
    public int Version { get; set; }
    public string BillingInterval { get; set; } = "";
    public string Currency { get; set; } = "";
    public long UnitAmountMinor { get; set; }
    public bool IsActive { get; set; }
    public bool IsPublic { get; set; }
    public string? StripePriceId { get; set; }
    public string LookupKey { get; set; } = "";
    public DateTimeOffset EffectiveFrom { get; set; }
    public DateTimeOffset? EffectiveTo { get; set; }

    /// <summary>Monthly-equivalent amount used to compare prices (annual / 12).</summary>
    public decimal MonthlyEquivalentMinor => BillingInterval == "year" ? UnitAmountMinor / 12m : UnitAmountMinor;
}

public class FeatureRow
{
    public string Key { get; set; } = "";
    public string? ProductKey { get; set; }
    public string? DisplayName { get; set; }
    public string? Description { get; set; }
    public string? Category { get; set; }
    public string? ValueType { get; set; }
    public string? Unit { get; set; }
    public string? ResetPeriod { get; set; }
    public string? RolloutStatus { get; set; }
    public bool IsCustomerVisible { get; set; }
    public int SortOrder { get; set; }
}

public class AddonRow
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string ProductKey { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string Kind { get; set; } = "";
    public string? CreditType { get; set; }
    public long? CreditAmount { get; set; }
    public decimal? CostBudgetUsd { get; set; }
    public int? ValidityMonths { get; set; }
    public string? RequiresFeatureKey { get; set; }
    public bool IsActive { get; set; }
    public bool IsPublic { get; set; }
    public bool IsProvisional { get; set; }
    public string? StripeProductId { get; set; }
}

public class AddonPriceRow
{
    public Guid Id { get; set; }
    public Guid AddonId { get; set; }
    public int Version { get; set; }
    public string BillingInterval { get; set; } = "";
    public string Currency { get; set; } = "";
    public long UnitAmountMinor { get; set; }
    public bool IsActive { get; set; }
    public string? StripePriceId { get; set; }
    public string LookupKey { get; set; } = "";
}

public class OrganizationRow
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTimeOffset? DeletedAt { get; set; }
}

public class SubscriptionRow
{
    public Guid Id { get; set; }
    public Guid OrgId { get; set; }
    public string ProductKey { get; set; } = "";
    public Guid PlanId { get; set; }
    public string PlanKey { get; set; } = "";
    public string PlanName { get; set; } = "";
    public int PlanTierRank { get; set; }
    public bool PlanIsCustom { get; set; }
    public Guid? PlanPriceId { get; set; }
    public string? BillingInterval { get; set; }
    public string? Currency { get; set; }
    public long? UnitAmountMinor { get; set; }
    public string Status { get; set; } = "";
    public string BillingMode { get; set; } = "manual";
    public bool IsCustom { get; set; }
    public string? StripeCustomerId { get; set; }
    public string? StripeSubscriptionId { get; set; }
    public string? StripeSubscriptionItemId { get; set; }
    public string? StripeScheduleId { get; set; }
    public DateTimeOffset? CurrentPeriodStart { get; set; }
    public DateTimeOffset? CurrentPeriodEnd { get; set; }
    public bool CancelAtPeriodEnd { get; set; }
    public DateTimeOffset? CanceledAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public DateTimeOffset? TrialEnd { get; set; }
    public DateTimeOffset? UsageAnchorAt { get; set; }
    public DateTimeOffset? PastDueSince { get; set; }
    public DateTimeOffset? SuspendedAt { get; set; }
    public string? SuspendedReason { get; set; }
    public Guid? PendingPlanPriceId { get; set; }
    public DateTimeOffset? PendingChangeAt { get; set; }
    public DateTimeOffset? ContractStartsAt { get; set; }
    public DateTimeOffset? ContractEndsAt { get; set; }
    public DateTimeOffset? LastStripeEventAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Anchor of the monthly usage cycle (falls back to the period start / creation date).</summary>
    public DateTimeOffset EffectiveUsageAnchor => UsageAnchorAt ?? ContractStartsAt ?? CurrentPeriodStart ?? CreatedAt;

    /// <summary>Card-less product trial (TrialService): manual, with a trial end, trialing or already expired. Never renews or charges.</summary>
    public bool IsCardlessTrial => BillingMode == "manual" && TrialEnd is not null
                                   && (Status == SubscriptionStatus.Trialing || Status == SubscriptionStatus.Expired);
}

public class BillingCustomerRow
{
    public Guid Id { get; set; }
    public Guid OrgId { get; set; }
    public string StripeCustomerId { get; set; } = "";
    public bool Livemode { get; set; }
    public string? Email { get; set; }
    public string? Name { get; set; }
}

public class OverrideRow
{
    public Guid OrgId { get; set; }
    public string FeatureKey { get; set; } = "";
    public string ValueJson { get; set; } = "{}";
    public DateTimeOffset? EffectiveFrom { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public string? Reason { get; set; }
    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class SubscriptionAddonRow
{
    public Guid Id { get; set; }
    public Guid OrgId { get; set; }
    public string ProductKey { get; set; } = "";
    public Guid AddonId { get; set; }
    public string AddonCode { get; set; } = "";
    public Guid? AddonPriceId { get; set; }
    public int Quantity { get; set; }
    public string Status { get; set; } = "";
    public string? StripeSubscriptionId { get; set; }
    public string? StripeSubscriptionItemId { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset? EndsAt { get; set; }
}

public class AddonEntitlementRow
{
    public Guid AddonId { get; set; }
    public string FeatureKey { get; set; } = "";
    public string ValueJson { get; set; } = "{}";
}

public class InvoiceRow
{
    public Guid Id { get; set; }
    public Guid OrgId { get; set; }
    public string? ProductKey { get; set; }
    public string StripeInvoiceId { get; set; } = "";
    public string? StripeSubscriptionId { get; set; }
    public string? Number { get; set; }
    public string Status { get; set; } = "";
    public string Currency { get; set; } = "";
    public long AmountDueMinor { get; set; }
    public long AmountPaidMinor { get; set; }
    public string? HostedInvoiceUrl { get; set; }
    public string? InvoicePdfUrl { get; set; }
    public DateTimeOffset? PeriodStart { get; set; }
    public DateTimeOffset? PeriodEnd { get; set; }
    public DateTimeOffset StripeCreatedAt { get; set; }
}

public class CheckoutSessionRow
{
    public Guid Id { get; set; }
    public Guid OrgId { get; set; }
    public string ProductKey { get; set; } = "";
    public string Kind { get; set; } = "";
    public Guid? PlanPriceId { get; set; }
    public Guid? AddonPriceId { get; set; }
    public int Quantity { get; set; }
    public string? StripeSessionId { get; set; }
    public string Status { get; set; } = "";
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public class StripeEventRow
{
    public Guid Id { get; set; }
    public string StripeEventId { get; set; } = "";
    public string Type { get; set; } = "";
    public bool Livemode { get; set; }
    public string? ApiVersion { get; set; }
    public DateTimeOffset StripeCreatedAt { get; set; }
    public string Payload { get; set; } = "";
    public string Status { get; set; } = "";
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public Guid? OrgId { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
}

public class CreditGrantRow
{
    public Guid Id { get; set; }
    public Guid OrgId { get; set; }
    public string ProductKey { get; set; } = "";
    public string CreditType { get; set; } = "";
    public string Source { get; set; } = "";
    public Guid? AddonId { get; set; }
    public string? CheckoutSessionId { get; set; }
    public string? StripePaymentIntentId { get; set; }
    public long OriginalAmount { get; set; }
    public long RemainingAmount { get; set; }
    public long ReservedAmount { get; set; }
    public decimal CostBudgetUsd { get; set; }
    public decimal CostRemainingUsd { get; set; }
    public decimal CostReservedUsd { get; set; }
    public string Status { get; set; } = "";
    public DateTimeOffset GrantedAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
}

public class ReservationRow
{
    public Guid Id { get; set; }
    public Guid OrgId { get; set; }
    public string ProductKey { get; set; } = "";
    public string FeatureKey { get; set; } = "";
    public DateTimeOffset PeriodStart { get; set; }
    public long Quantity { get; set; }
    public long FromIncluded { get; set; }
    public long FromCredits { get; set; }
    public string? CreditAllocationsJson { get; set; }
    public decimal CostReservedUsd { get; set; }
    public decimal CostFromIncludedUsd { get; set; }
    public long? CommittedQuantity { get; set; }
    public decimal? CommittedCostUsd { get; set; }
    public string Status { get; set; } = "";
    public string IdempotencyKey { get; set; } = "";
    public string? CorrelationId { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SettledAt { get; set; }
}

public class UsageCounterRow
{
    public Guid Id { get; set; }
    public string FeatureKey { get; set; } = "";
    public DateTimeOffset PeriodStart { get; set; }
    public DateTimeOffset PeriodEnd { get; set; }
    public long Used { get; set; }
    public long Reserved { get; set; }
}

public class UsageEventRow
{
    public Guid Id { get; set; }
    public string FeatureKey { get; set; } = "";
    public long Quantity { get; set; }
    public string Source { get; set; } = "";
    public DateTimeOffset? PeriodStart { get; set; }
    public Guid? ReservationId { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

public class ModelPricingRow
{
    public Guid Id { get; set; }
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public string? Deployment { get; set; }
    public string Currency { get; set; } = "";
    public decimal InputPricePerMillion { get; set; }
    public decimal OutputPricePerMillion { get; set; }
    public decimal? CachedInputPricePerMillion { get; set; }
    public decimal InputWeight { get; set; }
    public decimal OutputWeight { get; set; }
    public decimal CachedInputWeight { get; set; }
    public DateTimeOffset EffectiveFrom { get; set; }
    public DateTimeOffset? EffectiveTo { get; set; }
    public string? Notes { get; set; }
}
