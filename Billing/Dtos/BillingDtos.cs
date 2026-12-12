using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;

namespace NexaApi.Billing.Dtos;

// ------------------------------------------------------------------ requests (organization)
public sealed record SubscriptionCheckoutRequest([Required] string PlanKey, [Required] string Interval, string? SuccessUrl, string? CancelUrl);
public sealed record RecurringAddonRequest([Range(0, 100)] int Quantity, string? Reason = null);

public sealed record AddonCheckoutRequest([Required] string AddonCode, int Quantity = 1, string? SuccessUrl = null, string? CancelUrl = null);
public sealed record AgreementCheckoutRequest(string? SuccessUrl, string? CancelUrl);
public sealed record PortalSessionRequest(string? ReturnUrl, string? Product = null);
public sealed record PlanChangeRequest([Required] string PlanKey, [Required] string Interval);

// ------------------------------------------------------------------ requests (internal)
public sealed record ReserveUsageRequest([Required] string FeatureKey, [Range(1, long.MaxValue)] long Quantity, int? TtlSeconds);
public sealed record CommitUsageRequest([Range(0, long.MaxValue)] long ActualQuantity);
public sealed record RecordUsageRequest([Required] string FeatureKey, [Range(1, long.MaxValue)] long Quantity, string? Source, DateTimeOffset? OccurredAt);
public sealed record CapacityReportRequest([Range(0, long.MaxValue)] long Quantity, DateTimeOffset? ReportedAt, string? Source);
public sealed record AiReserveBody([Required] string Provider, [Required] string Model, string? Deployment, long EstimatedInputTokens, long EstimatedOutputTokens,
    [Required] string Operation, string? AgentId, int? TtlSeconds);
public sealed record AiUsageBody(Guid? ReservationId, [Required] string Provider, [Required] string Model, string? Deployment, long InputTokens, long OutputTokens,
    long CachedInputTokens, long? ReasoningTokens, [Required] string Operation, string? AgentId, JsonElement? RawUsage, DateTimeOffset? OccurredAt);

// ------------------------------------------------------------------ requests (admin)
public sealed record CreatePlanRequest([Required] string ProductCode, [Required] string Key, [Required] string Name, string? Description, int TierRank,
    int TrialDays, bool IsPublic, Dictionary<string, JsonElement>? Entitlements);
public sealed record UpdatePlanRequest(string? Name, string? Description, bool? IsActive, bool? IsPublic, int? TierRank, int? TrialDays);
public sealed record PlanEntitlementsRequest([Required] Dictionary<string, JsonElement> Entitlements);
public sealed record AddPriceRequest([Required] string Interval, string Currency, [Range(0, long.MaxValue)] long AmountMinor, bool IsPublic = true);
public sealed record UpdateFeatureRequest(string? RolloutStatus, bool? IsCustomerVisible, string? DisplayName);
public sealed record OverrideRequest([Required] JsonElement Value, DateTimeOffset? EffectiveFrom, DateTimeOffset? ExpiresAt, [Required] string Reason);
public sealed record SuspendRequest(string? Reason);
public sealed record ManualPlanRequest([Required] string PlanKey, string Interval = "month", string Status = "active", DateTimeOffset? PeriodEnd = null,
    DateTimeOffset? ContractStartsAt = null, DateTimeOffset? ContractEndsAt = null, string Reason = "");
public sealed record CustomSubscriptionBody([Required] string ProductCode, [Required] string Name, string? BasePlanKey, Dictionary<string, JsonElement>? Entitlements,
    long AmountMinor, string Interval, string Currency, string BillingMode, DateTimeOffset? ContractStartsAt, DateTimeOffset? ContractEndsAt, int DaysUntilDue,
    [Required] string Reason);
public sealed record CreditGrantRequest([Range(1, long.MaxValue)] long Amount, string CreditType = CreditTypes.AiTokens, decimal CostBudgetUsd = 0,
    DateTimeOffset? ExpiresAt = null, string Reason = "");
public sealed record UsageAdjustRequest([Required] string FeatureKey, long Delta, [Required] string Reason);
public sealed record ModelPricingRequest([Required] string Provider, [Required] string Model, string? Deployment, string Currency, decimal InputPricePerMillion,
    decimal OutputPricePerMillion, decimal? CachedInputPricePerMillion, decimal InputWeight = 1, decimal OutputWeight = 1, decimal CachedInputWeight = 1,
    DateTimeOffset? EffectiveFrom = null, string? Notes = null);

// ------------------------------------------------------------------ views
public static class BillingViews
{
    public static object Subscription(SubscriptionRow s, PlanPriceRow? pendingPrice = null, bool includeInternal = false, PlanRow? pendingPlan = null) => new
    {
        id = s.Id,
        product = s.ProductKey,
        plan = new { key = s.PlanKey, name = s.PlanName, tierRank = s.PlanTierRank, isCustom = s.PlanIsCustom },
        price = s.PlanPriceId is null ? null : new { id = s.PlanPriceId, interval = s.BillingInterval, currency = s.Currency, amountMinor = s.UnitAmountMinor },
        status = s.Status,
        billingMode = s.BillingMode,
        currentPeriodStart = s.CurrentPeriodStart,
        currentPeriodEnd = s.CurrentPeriodEnd,
        cancelAtPeriodEnd = s.CancelAtPeriodEnd,
        canceledAt = s.CanceledAt,
        endedAt = s.EndedAt,
        trialEnd = s.TrialEnd,
        isTrial = s.IsCardlessTrial,
        pastDueSince = s.PastDueSince,
        suspended = s.SuspendedAt is not null,
        pendingChange = s.PendingPlanPriceId is null ? null : new
        {
            priceId = s.PendingPlanPriceId,
            planKey = pendingPlan?.Key,
            planName = pendingPlan?.Name,
            interval = pendingPrice?.BillingInterval,
            amountMinor = pendingPrice?.UnitAmountMinor,
            effectiveAt = s.PendingChangeAt,
        },
        contract = s.ContractStartsAt is null && s.ContractEndsAt is null ? null : new { startsAt = s.ContractStartsAt, endsAt = s.ContractEndsAt },
        stripe = includeInternal ? new { customerId = s.StripeCustomerId, subscriptionId = s.StripeSubscriptionId, scheduleId = s.StripeScheduleId } : null,
        suspendedReason = includeInternal ? s.SuspendedReason : null,
        updatedAt = s.UpdatedAt,
    };

    public static object Entitlements(EffectiveEntitlements e, bool customerView) => new
    {
        organizationId = e.OrganizationId,
        product = e.ProductCode,
        subscriptionStatus = e.SubscriptionStatus,
        plan = e.PlanKey is null ? null : new { key = e.PlanKey, name = e.PlanName, interval = e.BillingInterval },
        access = new { level = e.AccessLevel.ToString().ToLowerInvariant(), reason = e.AccessReason, graceEndsAt = e.GraceEndsAt },
        currentPeriod = e.CurrentPeriod is { } p ? new { start = p.Start, end = p.End } : null,
        features = e.Features.Values
            .Where(f => !customerView || f.IsCustomerVisible)
            .OrderBy(f => f.Key)
            .ToDictionary(f => f.Key, f => (object)new
            {
                type = f.ValueType,
                enabled = f.Enabled,
                limit = f.ValueType == FeatureValueType.Boolean ? null : f.Unlimited ? null : f.Limit,
                unlimited = f.Unlimited,
                used = f.Used,
                reserved = f.Reserved,
                remaining = f.Remaining,
                unit = f.Unit,
                resetPeriod = f.ResetPeriod,
                rollout = f.RolloutStatus,
                source = customerView ? null : f.Source,
                customerVisible = f.IsCustomerVisible,
            }),
        resolvedAt = e.ResolvedAt,
    };

    public static object Reservation(ReservationRow r) => new
    {
        id = r.Id,
        feature = r.FeatureKey,
        quantity = r.Quantity,
        fromIncluded = r.FromIncluded,
        fromCredits = r.FromCredits,
        estimatedCostUsd = r.CostReservedUsd,
        status = r.Status,
        expiresAt = r.ExpiresAt,
        committedQuantity = r.CommittedQuantity,
        createdAt = r.CreatedAt,
    };

    public static object Grant(CreditGrantRow g) => new
    {
        id = g.Id,
        creditType = g.CreditType,
        source = g.Source,
        originalAmount = g.OriginalAmount,
        remainingAmount = g.RemainingAmount,
        reservedAmount = g.ReservedAmount,
        status = g.Status,
        grantedAt = g.GrantedAt,
        expiresAt = g.ExpiresAt,
    };

    public static Dictionary<string, string> ToJsonStrings(Dictionary<string, JsonElement>? values) =>
        values?.ToDictionary(kv => kv.Key, kv => kv.Value.GetRawText(), StringComparer.OrdinalIgnoreCase) ?? new();
}
