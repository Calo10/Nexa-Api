namespace NexaApi.Billing.Domain;

public sealed record FeatureDefinition(
    string Key,            // full key, e.g. nexthire.ai.tokens.monthly
    string ProductKey,
    string ValueType,
    string? Unit,
    string? ResetPeriod,
    string RolloutStatus,
    bool IsCustomerVisible,
    string? DisplayName,
    string? Category);

public sealed record AddonContribution(string FeatureKey, EntitlementValue Value, int Quantity);

public sealed record OverrideValue(string FeatureKey, EntitlementValue Value, DateTimeOffset? EffectiveFrom, DateTimeOffset? ExpiresAt)
{
    public bool IsActive(DateTimeOffset now) => (EffectiveFrom is null || EffectiveFrom <= now) && (ExpiresAt is null || ExpiresAt > now);
}

public sealed record UsageSnapshot(string FeatureKey, long Used, long Reserved);

public sealed record EntitlementInputs(
    Guid OrganizationId,
    string ProductCode,
    string? SubscriptionStatus,
    string? PlanKey,
    string? PlanName,
    string? BillingInterval,
    AccessDecision Access,
    UsagePeriod? Period,
    IReadOnlyList<FeatureDefinition> Features,
    IReadOnlyDictionary<string, EntitlementValue> PlanValues,
    IReadOnlyList<AddonContribution> Addons,
    IReadOnlyList<OverrideValue> Overrides,
    IReadOnlyDictionary<string, UsageSnapshot> ConsumptionUsage,
    IReadOnlyDictionary<string, long> CapacityUsage);

public sealed record EffectiveFeature(
    string Key,
    string ValueType,
    bool Enabled,
    decimal? Limit,
    bool Unlimited,
    long? Used,
    long? Reserved,
    decimal? Remaining,
    string Source,
    string RolloutStatus,
    string? Unit,
    string? ResetPeriod,
    bool IsCustomerVisible);

public sealed record EffectiveEntitlements(
    Guid OrganizationId,
    string ProductCode,
    string? SubscriptionStatus,
    string? PlanKey,
    string? PlanName,
    string? BillingInterval,
    AccessLevel AccessLevel,
    string AccessReason,
    DateTimeOffset? GraceEndsAt,
    UsagePeriod? CurrentPeriod,
    IReadOnlyDictionary<string, EffectiveFeature> Features,
    DateTimeOffset ResolvedAt)
{
    public EffectiveFeature? Get(string shortKey) => Features.TryGetValue(shortKey, out var f) ? f : null;
}

public sealed record AddonExplanation(bool? Enabled, decimal? LimitPerUnit, int Quantity, decimal? Contribution);

public sealed record OverrideExplanation(bool? Enabled, decimal? Limit, DateTimeOffset? EffectiveFrom, DateTimeOffset? ExpiresAt);

public sealed record EntitlementExplanation(
    string Key,
    string ValueType,
    string? DisplayName,
    string? Category,
    string RolloutStatus,
    bool? PlanEnabled,
    decimal? PlanLimit,
    IReadOnlyList<AddonExplanation> Addons,
    OverrideExplanation? Override,
    string? Restriction,
    bool EffectiveEnabled,
    decimal? EffectiveLimit,
    bool Unlimited,
    long? Used,
    long? Reserved,
    decimal? Remaining,
    string Source);

public sealed record EntitlementDecision(
    bool Allowed,
    string Reason,
    string FeatureKey,
    decimal? Limit,
    long Current,
    long Requested,
    decimal? Remaining);

/// <summary>
/// Pure entitlement resolution. Precedence (each step applies on top of the previous one):
///   1. Base plan values (missing = not included: false / 0).
///   2. Active add-ons: limits are added per unit (unlimited wins), booleans are OR-ed.
///   3. Organization overrides inside their effective window replace the value.
///   4. Access policy: with no access everything is disabled; administrative suspension cannot be bypassed by
///      overrides because access is evaluated after them. Rollout 'disabled' switches a feature off.
///   5. Current usage is attached (consumption: current period; capacity: last product-reported quantity).
/// </summary>
public static class EntitlementResolver
{
    public static EffectiveEntitlements Resolve(EntitlementInputs input, DateTimeOffset now)
    {
        var result = new Dictionary<string, EffectiveFeature>(StringComparer.OrdinalIgnoreCase);
        foreach (var feature in input.Features)
        {
            var source = "none";
            EntitlementValue value = default;
            if (input.PlanValues.TryGetValue(feature.Key, out var planValue))
            {
                value = planValue;
                source = "plan";
            }

            foreach (var addon in input.Addons.Where(a => string.Equals(a.FeatureKey, feature.Key, StringComparison.OrdinalIgnoreCase)))
            {
                value = Combine(feature.ValueType, value, addon.Value, addon.Quantity);
                source = source == "none" ? "addon" : source + "+addon";
            }

            var activeOverride = input.Overrides.FirstOrDefault(o =>
                string.Equals(o.FeatureKey, feature.Key, StringComparison.OrdinalIgnoreCase) && o.IsActive(now));
            if (activeOverride is not null)
            {
                value = activeOverride.Value;
                source = "override";
            }

            var shortKey = FeatureKeys.Short(input.ProductCode, feature.Key);
            var isBoolean = feature.ValueType == FeatureValueType.Boolean;
            var limit = isBoolean ? (decimal?)null : value.Limit ?? 0m;
            var unlimited = !isBoolean && limit == EntitlementValue.Unlimited;
            var commercial = isBoolean ? value.Enabled == true : unlimited || limit > 0;
            var gated = input.Access.Level != AccessLevel.None && feature.RolloutStatus != RolloutStatus.Disabled;

            long? used = null, reserved = null;
            decimal? remaining = null;
            if (feature.ValueType == FeatureValueType.Consumption)
            {
                input.ConsumptionUsage.TryGetValue(feature.Key, out var u);
                used = u?.Used ?? 0;
                reserved = u?.Reserved ?? 0;
                remaining = input.Access.IsFull ? (unlimited ? null : Math.Max(0, limit!.Value - used.Value - reserved.Value)) : 0;
            }
            else if (feature.ValueType == FeatureValueType.Capacity)
            {
                used = input.CapacityUsage.TryGetValue(feature.Key, out var q) ? q : null;
                remaining = !input.Access.IsFull ? 0 : unlimited || used is null ? null : Math.Max(0, limit!.Value - used.Value);
            }
            else if (feature.ValueType == FeatureValueType.Budget)
            {
                remaining = null; // budgets are internal; spend is tracked in ai_cost_counters
            }

            result[shortKey] = new EffectiveFeature(
                shortKey, feature.ValueType, commercial && gated, limit, unlimited, used, reserved, remaining, source,
                feature.RolloutStatus, feature.Unit, feature.ResetPeriod, feature.IsCustomerVisible);
        }

        return new EffectiveEntitlements(
            input.OrganizationId, input.ProductCode, input.SubscriptionStatus, input.PlanKey, input.PlanName, input.BillingInterval,
            input.Access.Level, input.Access.Reason, input.Access.GraceEndsAt, input.Period, result, now);
    }

    /// <summary>
    /// Explains each effective value: base plan value, every add-on contribution (per unit × quantity), the active override and the
    /// access / rollout restriction, using the same inputs and combination rules as <see cref="Resolve"/>.
    /// </summary>
    public static IReadOnlyList<EntitlementExplanation> Explain(EntitlementInputs input, EffectiveEntitlements resolved)
    {
        var list = new List<EntitlementExplanation>();
        var now = resolved.ResolvedAt;
        foreach (var feature in input.Features)
        {
            var shortKey = FeatureKeys.Short(input.ProductCode, feature.Key);
            if (!resolved.Features.TryGetValue(shortKey, out var effective)) continue;
            input.PlanValues.TryGetValue(feature.Key, out var planValue);
            var addons = input.Addons.Where(a => string.Equals(a.FeatureKey, feature.Key, StringComparison.OrdinalIgnoreCase))
                .Select(a => new AddonExplanation(a.Value.Enabled, a.Value.Limit, a.Quantity,
                    feature.ValueType == FeatureValueType.Boolean ? null
                    : a.Value.Limit == EntitlementValue.Unlimited ? EntitlementValue.Unlimited : (a.Value.Limit ?? 0m) * Math.Max(1, a.Quantity)))
                .ToList();
            var ov = input.Overrides.FirstOrDefault(o => string.Equals(o.FeatureKey, feature.Key, StringComparison.OrdinalIgnoreCase) && o.IsActive(now));
            string? restriction = input.Access.Level == AccessLevel.None ? $"access:{input.Access.Reason}"
                : feature.RolloutStatus == RolloutStatus.Disabled ? "rollout:disabled"
                : input.Access.Level != AccessLevel.Full ? $"restricted:{input.Access.Reason}" : null;
            list.Add(new EntitlementExplanation(shortKey, feature.ValueType, feature.DisplayName, feature.Category, feature.RolloutStatus,
                input.PlanValues.ContainsKey(feature.Key) ? planValue.Enabled : null,
                input.PlanValues.ContainsKey(feature.Key) ? planValue.Limit : null,
                addons, ov is null ? null : new OverrideExplanation(ov.Value.Enabled, ov.Value.Limit, ov.EffectiveFrom, ov.ExpiresAt),
                restriction, effective.Enabled, effective.Limit, effective.Unlimited, effective.Used, effective.Reserved, effective.Remaining, effective.Source));
        }
        return list;
    }

    internal static EntitlementValue Combine(string valueType, EntitlementValue current, EntitlementValue addon, int quantity)
    {
        if (valueType == FeatureValueType.Boolean)
            return new EntitlementValue((current.Enabled ?? false) || (addon.Enabled ?? false), null);
        var baseLimit = current.Limit ?? 0m;
        var delta = addon.Limit ?? 0m;
        if (baseLimit == EntitlementValue.Unlimited || delta == EntitlementValue.Unlimited)
            return new EntitlementValue(null, EntitlementValue.Unlimited);
        return new EntitlementValue(null, baseLimit + delta * Math.Max(1, quantity));
    }

    /// <summary>
    /// Advisory limit check. Capacity: current = quantity reported by the product (it owns its resources).
    /// Consumption: current = used + reserved in the period — real enforcement of consumption goes through reservations.
    /// </summary>
    public static EntitlementDecision Check(EffectiveEntitlements entitlements, string shortKey, long requested, long? currentQuantity = null)
    {
        var feature = entitlements.Get(shortKey);
        if (feature is null) return new(false, "unknown_feature", shortKey, null, 0, requested, null);

        if (entitlements.AccessLevel == AccessLevel.None)
            return new(false, entitlements.AccessReason is "organization_suspended" or "subscription_suspended" ? "access_suspended" : "no_access",
                shortKey, feature.Limit, 0, requested, 0);
        if (feature.RolloutStatus == RolloutStatus.Disabled) return new(false, "feature_disabled", shortKey, feature.Limit, 0, requested, 0);

        if (feature.ValueType == FeatureValueType.Boolean)
        {
            if (!feature.Enabled) return new(false, "feature_not_included", shortKey, null, 0, requested, null);
            return entitlements.AccessLevel == AccessLevel.Full
                ? new(true, "ok", shortKey, null, 0, requested, null)
                : new(false, "access_restricted", shortKey, null, 0, requested, null);
        }

        var current = feature.ValueType == FeatureValueType.Consumption
            ? (feature.Used ?? 0) + (feature.Reserved ?? 0)
            : currentQuantity ?? feature.Used ?? 0;

        // Restricted access keeps existing data but blocks new paid capacity / consumption.
        if (entitlements.AccessLevel != AccessLevel.Full && requested > 0)
            return new(false, "access_restricted", shortKey, feature.Limit, current, requested, 0);
        if (feature.Unlimited) return new(true, "unlimited", shortKey, feature.Limit, current, requested, null);

        var limit = feature.Limit ?? 0m;
        if (limit <= 0 && requested > 0) return new(false, "feature_not_included", shortKey, limit, current, requested, 0);
        var remaining = Math.Max(0, limit - current);
        return current + requested <= limit
            ? new(true, "ok", shortKey, limit, current, requested, remaining - requested)
            : new(false, "limit_exceeded", shortKey, limit, current, requested, remaining);
    }
}
