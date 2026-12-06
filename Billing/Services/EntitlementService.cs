using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;

namespace NexaApi.Billing.Services;

/// <summary>Everything needed to evaluate billing for one organization and product, read fresh from the database.</summary>
public sealed record BillingContext(
    OrganizationRow Organization,
    string ProductCode,
    SubscriptionRow? Subscription,
    AccessDecision Access,
    UsagePeriod? Period,
    IReadOnlyList<FeatureRow> Features,
    EffectiveEntitlements Entitlements);

/// <summary>
/// Resolves effective entitlements (plan → add-ons → overrides → access → usage) for an organization and product.
/// Reads are cached for a short time; every write that changes billing state calls <see cref="Invalidate"/>,
/// which bumps a per-organization version so stale entries are never served by this instance.
/// Enforcement paths (reservations) always call <see cref="LoadContextAsync"/> with fresh data.
/// </summary>
public class EntitlementService
{
    private static readonly ConcurrentDictionary<Guid, long> Versions = new();

    private readonly BillingCatalogRepository _catalog;
    private readonly OrgBillingRepository _orgs;
    private readonly UsageLedger _ledger;
    private readonly IMemoryCache _cache;
    private readonly BillingOptions _options;
    private readonly TimeProvider _clock;

    public EntitlementService(BillingCatalogRepository catalog, OrgBillingRepository orgs, UsageLedger ledger, IMemoryCache cache,
        IOptions<BillingOptions> options, TimeProvider clock)
    {
        _catalog = catalog;
        _orgs = orgs;
        _ledger = ledger;
        _cache = cache;
        _options = options.Value;
        _clock = clock;
    }

    private static long _globalVersion;

    public static void Invalidate(Guid orgId) => Versions.AddOrUpdate(orgId, 1, (_, v) => v + 1);

    /// <summary>Catalog-wide change (plan entitlements, feature rollout): every cached entry becomes stale.</summary>
    public static void InvalidateAll() => Interlocked.Increment(ref _globalVersion);

    public async Task<EffectiveEntitlements> GetAsync(Guid orgId, string productCode, bool fresh, CancellationToken ct)
    {
        productCode = productCode.ToLowerInvariant();
        if (fresh || _options.EntitlementCacheSeconds <= 0)
            return (await LoadContextAsync(orgId, productCode, ct)).Entitlements;

        var version = Versions.GetValueOrDefault(orgId);
        var key = $"billing:ent:{orgId}:{productCode}:{version}:{Interlocked.Read(ref _globalVersion)}";
        if (_cache.TryGetValue(key, out EffectiveEntitlements? cached) && cached is not null) return cached;
        var resolved = (await LoadContextAsync(orgId, productCode, ct)).Entitlements;
        _cache.Set(key, resolved, TimeSpan.FromSeconds(_options.EntitlementCacheSeconds));
        return resolved;
    }

    public async Task<BillingContext> LoadContextAsync(Guid orgId, string productCode, CancellationToken ct) =>
        (await BuildAsync(orgId, productCode, ct)).Context;

    /// <summary>Per-feature explanation (base plan, add-ons, override, access, rollout) computed by the same resolver — for the admin console.</summary>
    public async Task<(BillingContext Context, IReadOnlyList<EntitlementExplanation> Explanations)> ExplainAsync(Guid orgId, string productCode, CancellationToken ct)
    {
        var (context, inputs) = await BuildAsync(orgId, productCode, ct);
        return (context, EntitlementResolver.Explain(inputs, context.Entitlements));
    }

    private async Task<(BillingContext Context, EntitlementInputs Inputs)> BuildAsync(Guid orgId, string productCode, CancellationToken ct)
    {
        productCode = productCode.ToLowerInvariant();
        var now = _clock.GetUtcNow();
        var org = await _orgs.GetOrganizationAsync(orgId, ct);
        if (org is null || org.DeletedAt is not null) throw BillingException.NotFound("Organization not found.");
        var product = await _catalog.GetProductAsync(productCode, ct);
        if (product is null) throw BillingException.NotFound($"Product '{productCode}' not found.");

        var subscription = await _orgs.GetSubscriptionAsync(orgId, productCode, ct);
        var access = AccessPolicy.Evaluate(new AccessInput(
            subscription?.Status, subscription?.PastDueSince, !string.Equals(org.Status, "active", StringComparison.OrdinalIgnoreCase),
            subscription?.SuspendedAt, subscription?.ContractStartsAt, subscription?.ContractEndsAt,
            subscription?.IsCardlessTrial ?? false, subscription?.TrialEnd), now, _options.GracePeriodDays);

        // Monthly allowances renew every month from the subscription anchor, also on annual plans. A card-less trial has ONE period:
        // its allowances cover the whole trial (start → authoritative end), never a monthly renewal.
        UsagePeriod? period = subscription is null ? null
            : subscription.IsCardlessTrial ? new UsagePeriod(subscription.EffectiveUsageAnchor, subscription.TrialEnd!.Value)
            : UsagePeriodCalculator.MonthlyPeriodContaining(subscription.EffectiveUsageAnchor, now);

        var features = await _catalog.ListFeaturesAsync(productCode, ct);
        var planValues = subscription is null
            ? new Dictionary<string, EntitlementValue>()
            : (await _catalog.GetPlanValuesAsync(subscription.PlanId, ct)).ToDictionary(kv => kv.Key, kv => EntitlementValue.Parse(kv.Value), StringComparer.OrdinalIgnoreCase);

        var addons = new List<AddonContribution>();
        if (subscription is not null)
        {
            var active = await _orgs.ListActiveAddonsAsync(orgId, productCode, now, ct);
            var ents = await _catalog.GetAddonEntitlementsAsync(active.Select(a => a.AddonId), ct);
            foreach (var a in active)
                addons.AddRange(ents.Where(e => e.AddonId == a.AddonId).Select(e => new AddonContribution(e.FeatureKey, EntitlementValue.Parse(e.ValueJson), a.Quantity)));
        }

        var overrides = (await _orgs.ListOverridesAsync(orgId, productCode, ct))
            .Select(o => new OverrideValue(o.FeatureKey, EntitlementValue.Parse(o.ValueJson), o.EffectiveFrom, o.ExpiresAt)).ToList();

        var consumption = new Dictionary<string, UsageSnapshot>(StringComparer.OrdinalIgnoreCase);
        if (period is { } p)
            foreach (var counter in await _ledger.GetCountersAsync(orgId, productCode, p.Start, ct))
                consumption[counter.FeatureKey] = new UsageSnapshot(counter.FeatureKey, counter.Used, counter.Reserved);
        var capacity = await _orgs.GetCapacitySnapshotsAsync(orgId, productCode, ct);

        var inputs = new EntitlementInputs(
            orgId, productCode, subscription?.Status, subscription?.PlanKey, subscription?.PlanName, subscription?.BillingInterval, access, period,
            features.Select(ToDefinition).ToList(), planValues, addons, overrides, consumption, capacity);
        var entitlements = EntitlementResolver.Resolve(inputs, now);
        return (new BillingContext(org, productCode, subscription, access, period, features, entitlements), inputs);
    }

    public async Task<EntitlementDecision> CheckAsync(Guid orgId, string productCode, string featureKey, long requested, long? currentQuantity, CancellationToken ct)
    {
        // Fresh read: a check is usually followed by a write in the product.
        var ent = await GetAsync(orgId, productCode, fresh: true, ct);
        return EntitlementResolver.Check(ent, featureKey, requested, currentQuantity);
    }

    internal static FeatureDefinition ToDefinition(FeatureRow f) => new(
        f.Key, f.ProductKey ?? "", f.ValueType ?? FeatureValueType.Boolean, f.Unit, f.ResetPeriod, f.RolloutStatus ?? RolloutStatus.Planned,
        f.IsCustomerVisible, f.DisplayName, f.Category);
}
