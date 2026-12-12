using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Billing.Services;
using NexaApi.Billing.Stripe;
using Stripe;

namespace NexaApi.Billing.Agreements;

public sealed record AgreementItemInput(string Key, string Kind, string Description, long UnitAmountMinor, int Quantity, string? AddonCode);

public sealed record AgreementDiscountInput(string Key, string Type, long? AmountOffMinor, decimal? PercentOff, string Duration, int? Cycles, string? Start,
    DateTimeOffset? StartsAt, string? Description);

public sealed record AgreementPriceChangeInput(string Key, DateTimeOffset EffectiveAt, List<AgreementItemInput> Items);

/// <summary>An upcoming automatic change of what the customer pays (discount start / end, scheduled price change).</summary>
public sealed record PromotionRevenue(long AgreementStandardMonthlyMinor, long TemporaryDiscountMonthlyMinor, int ActivePromotions,
    IReadOnlyDictionary<string, long> DiscountByProduct);

public sealed record AgreementTransition(DateTimeOffset At, string Kind, string Key, long TotalAfterMinor);

public sealed record AgreementRequest(
    string ProductCode,
    string Name,
    string? BasePlanKey,
    Dictionary<string, string>? Entitlements,
    string Interval,
    string Currency,
    string BillingMode,
    DateTimeOffset? ContractStartsAt,
    DateTimeOffset? ContractEndsAt,
    int DaysUntilDue,
    string? BillingEmail,
    List<AgreementItemInput> Items,
    List<AgreementDiscountInput> Discounts,
    List<AgreementPriceChangeInput> PriceChanges,
    string Reason,
    /// <summary>Short keys of unspecified-but-advertised capabilities the administrator knowingly leaves off / at 0 (Phase 7.1).</summary>
    IReadOnlyList<string>? AcknowledgedEntitlements = null);

/// <summary>
/// Negotiated Enterprise agreements: several recurring line items, discounts (fixed / percentage; once, N cycles or forever; from the first paid
/// cycle or a date) and scheduled price changes, persisted in NexaCoreDB and synchronized with Stripe test/live (guarded by the gateway).
/// Stripe mapping:
/// * every line item is a private Stripe product + price (metadata nexa_agreement_id); the base item is the private plan's price, so subscription
///   sync and entitlements keep working unchanged;
/// * discounts starting with the first paid cycle are Stripe coupons with the native duration (once / repeating duration_in_months / forever),
///   redeemed by Checkout or the invoiced subscription — Stripe ends them and the customer keeps paying the standard total with the saved card;
/// * dated discounts and price changes are subscription-schedule phases (cycle-aligned, proration none) with phase-scoped "forever" coupons;
///   the schedule is released after its last phase.
/// Retries are safe: creation is keyed by the Idempotency-Key, Stripe objects use deterministic ids / idempotency keys, and ids are stored once created.
/// </summary>
public class AgreementService
{
    private readonly AgreementRepository _repo;
    private readonly BillingCatalogRepository _catalog;
    private readonly OrgBillingRepository _orgs;
    private readonly BillingAdminService _admin;
    private readonly BillingAccountService _account;
    private readonly IStripeGateway _stripe;
    private readonly BillingOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<AgreementService> _logger;

    public AgreementService(AgreementRepository repo, BillingCatalogRepository catalog, OrgBillingRepository orgs, BillingAdminService admin,
        BillingAccountService account, IStripeGateway stripe, IOptions<BillingOptions> options, TimeProvider clock, ILogger<AgreementService> logger)
    {
        _repo = repo;
        _catalog = catalog;
        _orgs = orgs;
        _admin = admin;
        _account = account;
        _stripe = stripe;
        _options = options.Value;
        _clock = clock;
        _logger = logger;
    }

    private DateTimeOffset Now => _clock.GetUtcNow();

    // ================================================================== terms
    public static AgreementTerms ToTerms(AgreementRequest r) => new(
        r.Interval, (r.Currency ?? "USD").ToUpperInvariant(),
        (r.Items ?? new()).Select(ToItem).ToList(),
        (r.Discounts ?? new()).Select(d => new AgreementDiscountTerm(d.Key, d.Type, d.AmountOffMinor, d.PercentOff, d.Duration, d.Cycles,
            string.IsNullOrWhiteSpace(d.Start) ? (d.StartsAt is null ? DiscountStart.FirstPaidCycle : DiscountStart.Date) : d.Start, d.StartsAt,
            string.IsNullOrWhiteSpace(d.Description) ? null : d.Description.Trim())).ToList(),
        (r.PriceChanges ?? new()).Select(c => new AgreementPriceChangeTerm(c.Key, c.EffectiveAt, (c.Items ?? new()).Select(ToItem).ToList())).ToList());

    private static AgreementItemTerm ToItem(AgreementItemInput i) =>
        new(i.Key, i.Kind, (i.Description ?? "").Trim(), i.UnitAmountMinor, i.Quantity, string.IsNullOrWhiteSpace(i.AddonCode) ? null : i.AddonCode.Trim());

    private static void ThrowIfInvalid(List<TermsError> errors)
    {
        if (errors.Count > 0)
            // details: one "field: message [code]" line per problem (the console lists them next to the form).
            throw new BillingException(400, "invalid_agreement_terms", errors[0].Message, errors.Select(e => $"{e.Field}: {e.Message} [{e.Code}]").ToArray());
    }

    private static void ValidateMode(string mode)
    {
        if (mode is not ("manual" or "stripe" or "checkout")) throw BillingException.BadRequest("billingMode must be manual, stripe or checkout.");
    }

    /// <summary>Billing preview before activation: validation + 12-month projection. Nothing is stored or sent to Stripe.</summary>
    public AgreementProjection Preview(AgreementRequest request, DateTimeOffset? startsAt)
    {
        ValidateMode(request.BillingMode);
        var terms = ToTerms(request);
        ThrowIfInvalid(AgreementMath.Validate(terms, request.BillingMode, Now));
        return AgreementMath.Project(terms, startsAt ?? Now);
    }

    /// <summary>
    /// What the negotiated plan would grant, feature by feature, resolved by the real entitlement resolver on the same values plan creation stores.
    /// Distinguishes a capability that is explicitly disabled / zero from one the agreement never mentions (which resolves to off / 0).
    /// </summary>
    public async Task<AgreementEntitlementPreview> PreviewEntitlementsAsync(string productCode, string? basePlanKey, Dictionary<string, string>? negotiated, CancellationToken ct)
    {
        var product = (productCode ?? "").Trim().ToLowerInvariant();
        if (await _catalog.GetProductAsync(product, ct) is null) throw BillingException.NotFound($"Product '{product}' not found.");
        var (values, _, baseValues, validated) = await _admin.BuildCustomEntitlementsAsync(product, string.IsNullOrWhiteSpace(basePlanKey) ? null : basePlanKey.Trim(), negotiated, ct);

        var features = (await _catalog.ListFeaturesAsync(product, ct))
            .Select(f => new FeatureDefinition(f.Key, f.ProductKey ?? product, f.ValueType ?? FeatureValueType.Boolean, f.Unit, f.ResetPeriod,
                f.RolloutStatus ?? RolloutStatus.Available, f.IsCustomerVisible, f.DisplayName, f.Category))
            .ToList();
        return BuildEntitlementPreview(product, basePlanKey, features, values, baseValues, validated, Now);
    }

    /// <summary>Pure classification of every feature (no I/O), on top of the real resolver.</summary>
    public static AgreementEntitlementPreview BuildEntitlementPreview(string product, string? basePlanKey, IReadOnlyList<FeatureDefinition> features,
        IReadOnlyDictionary<string, string> values, IReadOnlyDictionary<string, string> baseValues, IReadOnlyDictionary<string, string> negotiated, DateTimeOffset now)
    {
        var planValues = values.ToDictionary(kv => kv.Key, kv => EntitlementValue.Parse(kv.Value), StringComparer.OrdinalIgnoreCase);
        var resolved = EntitlementResolver.Resolve(new EntitlementInputs(Guid.Empty, product, "active", null, null, null, new AccessDecision(AccessLevel.Full, "preview"), null,
            features, planValues, Array.Empty<AddonContribution>(), Array.Empty<OverrideValue>(), new Dictionary<string, UsageSnapshot>(), new Dictionary<string, long>()), now);

        var rows = new List<EntitlementPreviewRow>();
        foreach (var f in features.OrderBy(x => x.Category).ThenBy(x => x.Key))
        {
            var shortKey = FeatureKeys.Short(product, f.Key);
            var eff = resolved.Get(shortKey)!;
            var specified = planValues.ContainsKey(f.Key);
            var origin = negotiated.ContainsKey(f.Key) ? "negotiated" : baseValues.ContainsKey(f.Key) ? "base_plan" : "unspecified";
            var isBool = f.ValueType == FeatureValueType.Boolean;
            var state = !specified ? "unspecified"
                : isBool ? (eff.Enabled ? "granted" : "disabled")
                : eff.Unlimited ? "unlimited" : (eff.Limit ?? 0m) > 0 ? "granted" : "zero";
            var material = !specified && RolloutStatus.IsAdvertised(f.RolloutStatus);
            rows.Add(new EntitlementPreviewRow(shortKey, f.Key, f.DisplayName, f.Category, f.ValueType, f.RolloutStatus, f.IsCustomerVisible, origin, state,
                eff.Enabled, eff.Limit, f.Unit, f.ResetPeriod, material));
        }
        var summary = new EntitlementPreviewSummary(rows.Count, rows.Count(r => r.State == "granted"), rows.Count(r => r.State == "unlimited"),
            rows.Count(r => r.State == "disabled"), rows.Count(r => r.State == "zero"), rows.Count(r => r.State == "unspecified"),
            rows.Count(r => r.Material), rows.Count(r => !RolloutStatus.IsAdvertised(r.RolloutStatus)));
        return new AgreementEntitlementPreview(product, string.IsNullOrWhiteSpace(basePlanKey) ? null : basePlanKey.Trim(), rows, summary,
            rows.Where(r => r.Material).Select(r => r.Key).ToList());
    }

    /// <summary>Server-side gate: activating an agreement that leaves advertised capabilities unspecified requires acknowledging each of them.</summary>
    private async Task RequireAcknowledgedEntitlementsAsync(AgreementRequest request, IReadOnlyCollection<string>? acknowledged, CancellationToken ct)
    {
        var preview = await PreviewEntitlementsAsync(request.ProductCode, request.BasePlanKey, request.Entitlements, ct);
        if (preview.RequiresAcknowledgement.Count == 0) return;
        var have = (acknowledged ?? Array.Empty<string>()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = preview.RequiresAcknowledgement.Where(k => !have.Contains(k)).ToList();
        if (missing.Count == 0) return;
        throw new BillingException(409, "entitlements_incomplete",
            $"The agreement does not define {missing.Count} capabilities customers use today; they would be off or 0 after activation. " +
            "Define them, choose a base plan, or acknowledge each one explicitly: " + string.Join(", ", missing.Take(12)) + (missing.Count > 12 ? ", …" : ""),
            new { missing });
    }

    // ================================================================== create / resume
    public async Task<object> CreateAsync(Guid orgId, AgreementRequest request, string idempotencyKey, string actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 150)
            throw BillingException.BadRequest("An Idempotency-Key header (max 150 characters) is required.", "idempotency_key_required");
        if (string.IsNullOrWhiteSpace(request.Reason)) throw BillingException.BadRequest("A reason is required.", "reason_required");
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 200) throw BillingException.BadRequest("A name (max 200) is required.");
        ValidateMode(request.BillingMode);
        var terms = ToTerms(request);
        ThrowIfInvalid(AgreementMath.Validate(terms, request.BillingMode, Now));
        if (request.ContractEndsAt is not null && request.ContractEndsAt <= (request.ContractStartsAt ?? Now))
            throw BillingException.BadRequest("contractEndsAt must be after contractStartsAt.");

        var key = $"{orgId:N}:{idempotencyKey.Trim()}";
        var hash = Hash(orgId, request);
        var existing = await _repo.GetByIdempotencyKeyAsync(key, ct);
        if (existing is not null) return await ReplayAsync(existing, hash, actor, ct);

        var org = await _orgs.GetOrganizationAsync(orgId, ct) ?? throw BillingException.NotFound("Organization not found.");
        if (org.DeletedAt is not null) throw BillingException.Conflict("The organization is deleted.", "organization_deleted");
        // Phase 7.1: never activate silently an incomplete set of entitlements (existing agreements and replays are not re-evaluated).
        await RequireAcknowledgedEntitlementsAsync(request, request.AcknowledgedEntitlements, ct);
        var product = request.ProductCode.Trim().ToLowerInvariant();
        if (await _catalog.GetProductAsync(product, ct) is null) throw BillingException.NotFound($"Product '{product}' not found.");
        foreach (var addonItem in terms.Items.Concat(terms.PriceChanges.SelectMany(c => c.Items)).Where(i => i.AddonCode is not null))
        {
            var addon = await _catalog.GetAddonByCodeAsync(addonItem.AddonCode!, ct);
            if (addon is null || !string.Equals(addon.ProductKey, product, StringComparison.OrdinalIgnoreCase))
                throw BillingException.NotFound($"Add-on '{addonItem.AddonCode}' not found for {product}.");
        }
        if (request.BillingMode != "manual")
        {
            var current = await _orgs.GetSubscriptionAsync(orgId, product, ct);
            if (current is not null && current.BillingMode == "stripe" && SubscriptionStatus.Live.Contains(current.Status)
                && current.Status != SubscriptionStatus.Incomplete)
                throw BillingException.Conflict("Cancel the current Stripe subscription before creating a Stripe-billed agreement.", "stripe_subscription_live");
        }

        var id = Guid.NewGuid();
        var row = new AgreementRow
        {
            Id = id, OrgId = orgId, ProductKey = product, Name = request.Name.Trim(), BillingMode = request.BillingMode, BillingInterval = terms.Interval,
            Currency = terms.Currency, Status = "draft", BasePlanKey = request.BasePlanKey,
            EntitlementsJson = request.Entitlements is { Count: > 0 } ? JsonSerializer.Serialize(request.Entitlements) : null,
            ContractStartsAt = request.ContractStartsAt, ContractEndsAt = request.ContractEndsAt, DaysUntilDue = Math.Clamp(request.DaysUntilDue <= 0 ? 30 : request.DaysUntilDue, 1, 90),
            BillingEmail = request.BillingEmail, IdempotencyKey = key, RequestHash = hash, Reason = request.Reason.Trim(), CreatedBy = actor,
        };
        var items = terms.Items.Select((t, i) => ItemRow(id, t, 1, i, null)).ToList();
        var discounts = terms.Discounts.Select((d, i) => new AgreementDiscountRow
        {
            Id = Guid.NewGuid(), AgreementId = id, DiscountKey = d.DiscountKey, Description = d.Description, DiscountType = d.Type,
            AmountOffMinor = d.AmountOffMinor, PercentOff = d.PercentOff, Duration = d.Duration, DurationCycles = d.Cycles, Starts = d.Start, StartsAt = d.StartsAt,
            SortOrder = i,
        }).ToList();
        var changes = new List<(AgreementPriceChangeRow, IReadOnlyList<AgreementItemRow>)>();
        var versions = items.ToDictionary(i => i.ItemKey, _ => 1);
        foreach (var c in terms.PriceChanges.OrderBy(c => c.EffectiveAt))
        {
            var change = new AgreementPriceChangeRow
            {
                Id = Guid.NewGuid(), AgreementId = id, ChangeKey = c.ChangeKey, EffectiveAt = c.EffectiveAt, Status = "pending", Reason = row.Reason, CreatedBy = actor,
            };
            var rows = c.Items.Select((t, i) =>
            {
                versions[t.ItemKey] = versions.GetValueOrDefault(t.ItemKey) + 1;
                return ItemRow(id, t, versions[t.ItemKey], SortOf(items, t.ItemKey, i), change.Id);
            }).ToList();
            changes.Add((change, rows));
        }

        if (!await _repo.InsertAsync(row, items, discounts, changes, ct))
        {
            // A concurrent request with the same Idempotency-Key won the race: replay it.
            var winner = await _repo.GetByIdempotencyKeyAsync(key, ct) ?? throw BillingException.Conflict("Retry the request.", "idempotency_conflict");
            return await ReplayAsync(winner, hash, actor, ct);
        }
        await _orgs.AddAuditAsync(orgId, "billing.custom_agreement_created", "custom_agreement", id, actor, new
        {
            product, row.Name, row.BillingMode, terms.Interval, terms.Currency, items = terms.Items, discounts = terms.Discounts, priceChanges = terms.PriceChanges,
            reason = row.Reason,
        }, ct);
        return await ResumeAsync(id, actor, ct);
    }

    private async Task<object> ReplayAsync(AgreementRow existing, string hash, string actor, CancellationToken ct)
    {
        if (!string.Equals(existing.RequestHash, hash, StringComparison.Ordinal))
            throw BillingException.Conflict("This Idempotency-Key was already used with different agreement terms.", "idempotency_key_reused");
        // Same request again (network retry, double click): finish whatever the first attempt did not complete. Nothing is duplicated.
        return await ResumeAsync(existing.Id, actor, ct);
    }

    private static int SortOf(IReadOnlyList<AgreementItemRow> initial, string key, int fallback)
    {
        var match = initial.FirstOrDefault(i => i.ItemKey == key);
        return match?.SortOrder ?? 100 + fallback;
    }

    private static AgreementItemRow ItemRow(Guid agreementId, AgreementItemTerm t, int version, int sort, Guid? changeId) => new()
    {
        Id = Guid.NewGuid(), AgreementId = agreementId, ItemKey = t.ItemKey, Version = version, Kind = t.Kind, Description = t.Description,
        UnitAmountMinor = t.UnitAmountMinor, Quantity = t.Quantity, AddonCode = t.AddonCode, SortOrder = sort, PriceChangeId = changeId,
    };

    private static string Hash(Guid orgId, AgreementRequest r)
    {
        var json = JsonSerializer.Serialize(new { orgId, r });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
    }

    /// <summary>Brings an agreement to its target state; every step is skipped when already done (safe to repeat).</summary>
    private async Task<object> ResumeAsync(Guid id, string actor, CancellationToken ct)
    {
        var b = await _repo.LoadAsync(id, ct) ?? throw BillingException.NotFound("Agreement not found.");
        var a = b.Agreement;
        if (a.PlanId is null)
        {
            var baseItem = b.Items.Single(i => i.Kind == AgreementItemKind.Base && i.PriceChangeId is null);
            var entitlements = string.IsNullOrEmpty(a.EntitlementsJson) ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(a.EntitlementsJson);
            try
            {
                var (_, _, _, planId, price) = await _admin.CreateCustomPlanAsync(a.OrgId, new CustomSubscriptionRequest(a.ProductKey, a.Name, a.BasePlanKey,
                        entitlements, baseItem.AmountMinor(), a.BillingInterval, a.Currency, a.BillingMode, a.ContractStartsAt, a.ContractEndsAt, a.DaysUntilDue,
                        a.Reason), actor, ct, $"custom_{a.ProductKey}_{a.Id.ToString("N")[..12]}");
                await _repo.SetItemPlanPriceAsync(baseItem.Id, price.Id, ct);
                await _repo.SetPlanAsync(a.Id, planId, ct);
            }
            catch (BillingException ex) when (ex.StatusCode is 400 or 404)
            {
                // Invalid entitlements / base plan: nothing was created for this draft, so remove it (the caller can fix and retry).
                await _repo.DeleteDraftAsync(a.Id, ct);
                throw;
            }
            await _repo.SetStatusAsync(a.Id, "pending_activation", ct);
            b = (await _repo.LoadAsync(id, ct))!;
            a = b.Agreement;
        }
        else if (a.Status == "draft")
        {
            await _repo.SetStatusAsync(a.Id, "pending_activation", ct);
            a.Status = "pending_activation";
        }

        if (a.BillingMode == "manual")
        {
            if (a.ActivatedAt is null)
            {
                var plan = await _catalog.GetPlanAsync(a.PlanId!.Value, ct);
                await _admin.AssignManualPlanAsync(a.OrgId, a.ProductKey, plan!.Key, a.BillingInterval, SubscriptionStatus.Active, null, a.ContractStartsAt,
                    a.ContractEndsAt, a.Reason, actor, ct);
                var anchor = a.ContractStartsAt ?? Now;
                if (await _repo.TryActivateAsync(a.Id, anchor, null, ct))
                    await AfterActivationAsync(b, anchor, actor, null, ct);
            }
            return await DetailAsync(id, ct);
        }

        await EnsureStripeAsync(b, ct);
        b = (await _repo.LoadAsync(id, ct))!;
        a = b.Agreement;
        if (a.BillingMode == "stripe" && a.StripeSubscriptionId is null)
        {
            var terms = b.Terms();
            var sub = await _stripe.CreateAgreementSubscriptionAsync(a.StripeCustomerId!, Lines(b, terms.Items), NativeCoupons(b), a.DaysUntilDue,
                SubscriptionMetadata(a), $"nexa-agr-sub-{a.Id}", ct);
            await _repo.SetSubscriptionAsync(a.Id, sub.Id, ct);
            await _orgs.AddBillingEventAsync(a.OrgId, a.ProductKey, "subscription.custom_created", null,
                new { agreementId = a.Id, stripeSubscriptionId = sub.Id, items = terms.Items.Count, discounts = terms.Discounts.Count }, actor, null, null, ct);
            await OnStripeSubscriptionAsync(sub, actor, ct);
        }
        return await DetailAsync(id, ct);
    }

    private static Dictionary<string, string> SubscriptionMetadata(AgreementRow a) => new()
    {
        ["nexa_org_id"] = a.OrgId.ToString(), ["nexa_product"] = a.ProductKey, ["nexa_custom"] = "true", ["nexa_agreement_id"] = a.Id.ToString(),
    };

    private static List<StripeLine> Lines(AgreementBundle b, IEnumerable<AgreementItemTerm> items) => items.Where(i => i.Quantity > 0).Select(i =>
        new StripeLine(b.ItemByRef(i.Ref)?.StripePriceId ?? throw new InvalidOperationException($"Item {i.ItemKey} has no Stripe price"), i.Quantity)).ToList();

    /// <summary>Coupons redeemed when the subscription starts: discounts that begin with the first paid cycle (native duration).</summary>
    private static List<string> NativeCoupons(AgreementBundle b) => b.Discounts.OrderBy(d => d.SortOrder)
        .Where(d => d.Starts == DiscountStart.FirstPaidCycle && d.StripeCouponId is not null).Select(d => d.StripeCouponId!).ToList();

    private static string CouponId(Guid agreementId, string discountKey, bool phase) => $"nexa_agr_{agreementId:N}_{discountKey}{(phase ? "_ph" : "")}";

    /// <summary>Stripe customer, private products / prices for every item version and the native coupons. Idempotent.</summary>
    private async Task EnsureStripeAsync(AgreementBundle b, CancellationToken ct)
    {
        var a = b.Agreement;
        var org = await _orgs.GetOrganizationAsync(a.OrgId, ct) ?? throw BillingException.NotFound("Organization not found.");
        if (a.StripeCustomerId is null)
        {
            var customer = await _account.EnsureCustomerAsync(a.OrgId, org.Name, a.BillingEmail, ct);
            await _repo.SetStripeCustomerAsync(a.Id, customer.StripeCustomerId, ct);
            a.StripeCustomerId = customer.StripeCustomerId;
        }
        var plan = await _catalog.GetPlanAsync(a.PlanId!.Value, ct) ?? throw BillingException.NotFound("Agreement plan not found.");
        var productName = (await _catalog.GetProductAsync(a.ProductKey, ct))?.Name ?? a.ProductKey;
        var agreementName = StripeNaming.AgreementProduct(productName, org.Name);
        var productIds = b.Items.Where(i => i.StripeProductId is not null).GroupBy(i => i.ItemKey).ToDictionary(g => g.Key, g => g.First().StripeProductId!);
        foreach (var item in b.Items.Where(i => i.StripePriceId is null && i.Quantity > 0).OrderBy(i => i.Version))
        {
            var isBase = item.Kind == AgreementItemKind.Base;
            if (!productIds.TryGetValue(item.ItemKey, out var productId))
            {
                var product = isBase
                    ? await _stripe.CreateProductAsync(agreementName, $"Negotiated agreement for {org.Name}",
                        new Dictionary<string, string>(StripeNaming.Metadata(_stripe.IsLiveKey, a.ProductKey, planKey: plan.Key, agreementId: a.Id, orgId: a.OrgId)) { ["nexa_custom"] = "true" },
                        $"nexa-plan-product-{plan.Id}", ct)
                    : await _stripe.CreateProductAsync(StripeNaming.AgreementItemProduct(productName, org.Name, item.Description), null,
                        new Dictionary<string, string>(StripeNaming.Metadata(_stripe.IsLiveKey, a.ProductKey, agreementId: a.Id, orgId: a.OrgId)) { ["nexa_item_key"] = item.ItemKey, ["nexa_custom"] = "true" },
                        $"nexa-agr-product-{a.Id}-{item.ItemKey}", ct);
                productId = product.Id;
                productIds[item.ItemKey] = productId;
                if (isBase) await _catalog.SetPlanStripeProductIdAsync(plan.Id, productId, ct);
            }
            Price price;
            Guid? planPriceId = null;
            if (isBase)
            {
                // Every base version is also a version of the private plan's price, so Stripe subscription sync maps it to the plan.
                if (item.PlanPriceId is null)
                {
                    var version = await _catalog.CreatePlanPriceVersionAsync(plan.Id, plan.Key, a.BillingInterval, a.Currency, item.UnitAmountMinor, false, null, ct);
                    await _repo.SetItemPlanPriceAsync(item.Id, version.Id, ct);
                    item.PlanPriceId = version.Id;
                }
                var planPrice = (await _catalog.ListPlanPricesAsync(new[] { plan.Id }, ct)).First(p => p.Id == item.PlanPriceId);
                price = await _stripe.CreatePriceAsync(productId, item.UnitAmountMinor, a.Currency, a.BillingInterval, planPrice.LookupKey,
                    new Dictionary<string, string>(StripeNaming.Metadata(_stripe.IsLiveKey, a.ProductKey, planKey: plan.Key, agreementId: a.Id, orgId: a.OrgId)) { ["nexa_plan_price_id"] = planPrice.Id.ToString() },
                    $"nexa-plan-price-{planPrice.Id}", ct, StripeNaming.PriceNickname(agreementName, a.BillingInterval));
                await _catalog.SetPlanPriceStripeIdAsync(planPrice.Id, price.Id, ct);
                planPriceId = planPrice.Id;
            }
            else
            {
                price = await _stripe.CreatePriceAsync(productId, item.UnitAmountMinor, a.Currency, a.BillingInterval,
                    $"nexa_agr_{a.Id:N}_{item.ItemKey}_v{item.Version}",
                    new Dictionary<string, string>(StripeNaming.Metadata(_stripe.IsLiveKey, a.ProductKey, agreementId: a.Id, orgId: a.OrgId)) { ["nexa_item_key"] = item.ItemKey, ["nexa_item_version"] = item.Version.ToString() },
                    $"nexa-agr-price-{item.Id}", ct, StripeNaming.PriceNickname(StripeNaming.AgreementItemProduct(productName, org.Name, item.Description), a.BillingInterval));
            }
            await _repo.SetItemStripeAsync(item.Id, productId, price.Id, planPriceId, ct);
            item.StripeProductId = productId;
            item.StripePriceId = price.Id;
        }
        foreach (var d in b.Discounts.Where(d => d.StripeCouponId is null))
        {
            // Native coupon: used when the discount starts with the first paid cycle and no schedule rewrites the discounts.
            var coupon = await EnsureCouponAsync(a, d, phase: false, ct);
            await _repo.SetCouponAsync(d.Id, coupon, ct);
            d.StripeCouponId = coupon;
        }
    }

    private async Task<string> EnsureCouponAsync(AgreementRow a, AgreementDiscountRow d, bool phase, CancellationToken ct)
    {
        var id = CouponId(a.Id, d.DiscountKey, phase);
        var name = d.Description ?? (d.DiscountType == DiscountType.Percent ? $"{d.PercentOff:0.##}% negotiated discount" : "Negotiated discount");
        // A phase coupon lasts "forever" inside its phase: the schedule's phase boundaries are what end it.
        var duration = phase ? DiscountDuration.Forever : d.Duration;
        int? months = !phase && d.Duration == DiscountDuration.Repeating ? AgreementMath.StripeDurationInMonths(a.BillingInterval, d.DurationCycles ?? 1) : null;
        var coupon = await _stripe.EnsureCouponAsync(id, name, d.DiscountType == DiscountType.Fixed ? d.AmountOffMinor : null,
            d.DiscountType == DiscountType.Percent ? d.PercentOff : null, a.Currency, duration, months,
            new Dictionary<string, string> { ["nexa_agreement_id"] = a.Id.ToString(), ["nexa_org_id"] = a.OrgId.ToString(), ["nexa_discount_key"] = d.DiscountKey,
                ["nexa_scope"] = phase ? "schedule_phase" : "subscription" }, ct);
        return coupon.Id;
    }

    // ================================================================== Stripe lifecycle
    /// <summary>Called for every synced Stripe subscription carrying nexa_agreement_id (webhooks) and after creating an invoiced one.</summary>
    public async Task OnStripeSubscriptionAsync(Subscription sub, string actor, CancellationToken ct)
    {
        if (sub.Metadata is null || !sub.Metadata.TryGetValue("nexa_agreement_id", out var raw) || !Guid.TryParse(raw, out var id)) return;
        var b = await _repo.LoadAsync(id, ct);
        if (b is null) return;
        var a = b.Agreement;
        if (a.StripeSubscriptionId is not null && a.StripeSubscriptionId != sub.Id)
        {
            _logger.LogWarning("Agreement {AgreementId} is linked to {Linked}; ignoring subscription {SubscriptionId}", a.Id, a.StripeSubscriptionId, sub.Id);
            return;
        }
        if (a.StripeSubscriptionId is null) await _repo.SetSubscriptionAsync(a.Id, sub.Id, ct);

        var status = SubscriptionStatus.FromStripe(sub.Status);
        if (a.ActivatedAt is null && status is SubscriptionStatus.Active or SubscriptionStatus.Trialing or SubscriptionStatus.PastDue)
        {
            var anchor = new DateTimeOffset(DateTime.SpecifyKind(sub.BillingCycleAnchor, DateTimeKind.Utc));
            if (await _repo.TryActivateAsync(a.Id, anchor, sub.Id, ct))
            {
                b = (await _repo.LoadAsync(id, ct))!;
                await AfterActivationAsync(b, anchor, actor, sub, ct);
            }
        }
        else if (a.ActivatedAt is not null && a.Status == "active" && a.BillingMode != "manual" && a.StripeScheduleId is null
                 && status is SubscriptionStatus.Active or SubscriptionStatus.Trialing or SubscriptionStatus.PastDue && AgreementMath.RequiresSchedule(b.Terms()))
        {
            // A previous delivery activated the agreement but could not create the schedule (Stripe error): catch up now.
            await SyncScheduleAsync(b, sub, actor, ct);
        }
        else if (a.Status == "active" && status is SubscriptionStatus.Canceled or SubscriptionStatus.Expired)
        {
            await _repo.SetStatusAsync(a.Id, "ended", ct);
            await _orgs.AddBillingEventAsync(a.OrgId, a.ProductKey, "agreement.ended", null, new { agreementId = a.Id, stripeSubscriptionId = sub.Id }, actor, null, null, ct);
        }
    }

    private async Task AfterActivationAsync(AgreementBundle b, DateTimeOffset anchor, string actor, Subscription? sub, CancellationToken ct)
    {
        var a = b.Agreement;
        a.ActivatedAt = anchor;
        foreach (var d in b.Discounts)
        {
            var w = AgreementMath.Window(d.ToTerm(), anchor, a.BillingInterval);
            await _repo.SetDiscountWindowAsync(d.Id, w.StartsAt, w.EndsAt, ct);
        }
        var projection = AgreementMath.Project(b.Terms(), anchor);
        await _orgs.AddAuditAsync(a.OrgId, "billing.custom_agreement_activated", "custom_agreement", a.Id, actor, new
        {
            anchor, stripeSubscriptionId = sub?.Id, projection.StandardRecurringMinor, projection.PromotionalTotalMinor, projection.PromotionEndsAt,
            projection.PostPromotionTotalMinor,
        }, ct);
        await _orgs.AddBillingEventAsync(a.OrgId, a.ProductKey, "agreement.activated", null,
            new { agreementId = a.Id, anchor, promotionEndsAt = projection.PromotionEndsAt, postPromotionTotalMinor = projection.PostPromotionTotalMinor },
            actor, null, null, ct);
        if (a.BillingMode == "manual")
        {
            await MarkChangesAsync(b, anchor, ct);
            return;
        }
        if (AgreementMath.RequiresSchedule(b.Terms())) await SyncScheduleAsync(b, sub, actor, ct);
    }

    private async Task MarkChangesAsync(AgreementBundle b, DateTimeOffset anchor, CancellationToken ct)
    {
        foreach (var c in b.Changes.Where(c => c.Status != "canceled"))
        {
            var appliesAt = AgreementMath.CycleStart(anchor, b.Agreement.BillingInterval,
                AgreementMath.FirstCycleAtOrAfter(anchor, b.Agreement.BillingInterval, c.EffectiveAt));
            await _repo.SetChangeScheduleAsync(c.Id, appliesAt, "scheduled", ct);
        }
    }

    /// <summary>Makes the Stripe subscription schedule match the agreement timeline from the current cycle on (or releases it when nothing is left).</summary>
    private async Task SyncScheduleAsync(AgreementBundle b, Subscription? sub, string actor, CancellationToken ct)
    {
        var a = b.Agreement;
        if (a.ActivatedAt is not { } anchor || a.StripeSubscriptionId is null) return;
        sub ??= await _stripe.GetSubscriptionAsync(a.StripeSubscriptionId, ct);
        if (sub.Status is "canceled" or "incomplete_expired") return;
        var terms = b.Terms();
        var firstItem = sub.Items?.Data?.FirstOrDefault();
        var periodStart = firstItem is null || firstItem.CurrentPeriodStart == default ? Now
            : new DateTimeOffset(DateTime.SpecifyKind(firstItem.CurrentPeriodStart, DateTimeKind.Utc));
        var current = AgreementMath.CycleContaining(anchor, a.BillingInterval, periodStart);
        var phases = AgreementMath.Phases(terms, anchor, current);
        await MarkChangesAsync(b, anchor, ct);

        if (phases.Count <= 1)
        {
            var scheduleId = sub.ScheduleId ?? a.StripeScheduleId;
            if (scheduleId is not null)
            {
                await _stripe.ReleaseScheduleAsync(scheduleId, ct);
                await _repo.SetScheduleAsync(a.Id, null, ct);
                await _orgs.AddAuditAsync(a.OrgId, "billing.custom_agreement_schedule_released", "custom_agreement", a.Id, actor, new { scheduleId }, ct);
            }
            return;
        }

        var phaseCoupons = new Dictionary<string, string>();
        foreach (var key in phases.SelectMany(p => p.DiscountKeys).Distinct())
            phaseCoupons[key] = await EnsureCouponAsync(a, b.Discounts.First(d => d.DiscountKey == key), phase: true, ct);
        var specs = phases.Select(p => new StripePhaseSpec(p.EndsAt, Lines(b, p.Items), p.DiscountKeys.Select(k => phaseCoupons[k]).ToList())).ToList();
        var id = await _stripe.UpsertAgreementScheduleAsync(sub, specs, a.BillingInterval,
            new Dictionary<string, string> { ["nexa_agreement_id"] = a.Id.ToString() }, $"nexa-agr-schedule-{a.Id}", ct);
        await _repo.SetScheduleAsync(a.Id, id, ct);
        await _orgs.AddAuditAsync(a.OrgId, "billing.custom_agreement_schedule_synced", "custom_agreement", a.Id, actor, new
        {
            scheduleId = id, phases = phases.Select(p => new { p.StartsAt, p.EndsAt, items = p.Items.Select(i => new { i.ItemKey, i.UnitAmountMinor, i.Quantity }), p.DiscountKeys }),
        }, ct);
    }

    // ================================================================== checkout link
    public async Task<object> CheckoutLinkAsync(Guid id, string? billingEmail, string actor, CancellationToken ct, string? successUrl = null, string? cancelUrl = null)
    {
        var b = await _repo.LoadAsync(id, ct) ?? throw BillingException.NotFound("Agreement not found.");
        var a = b.Agreement;
        if (a.BillingMode != "checkout") throw BillingException.Conflict("Only checkout agreements are activated through a payment link.", "not_checkout_agreement");
        if (a.Status is "active" or "ended" or "canceled" || a.ActivatedAt is not null)
            throw BillingException.Conflict("The agreement is already active or closed.", "agreement_not_pending");
        if (a.PlanId is null || b.Items.Any(i => i.PriceChangeId is null && i.StripePriceId is null) || b.Discounts.Any(d => d.StripeCouponId is null))
        {
            await ResumeAsync(id, actor, ct);
            b = (await _repo.LoadAsync(id, ct))!;
            a = b.Agreement;
        }
        var existing = await _orgs.GetSubscriptionAsync(a.OrgId, a.ProductKey, ct);
        if (existing is not null && existing.BillingMode == "stripe" && SubscriptionStatus.Live.Contains(existing.Status) && existing.Status != SubscriptionStatus.Incomplete)
            throw BillingException.Conflict("The organization already has a live Stripe subscription for this product.", "subscription_exists");

        if (!string.IsNullOrWhiteSpace(billingEmail) && a.StripeCustomerId is null)
            await _account.EnsureCustomerAsync(a.OrgId, (await _orgs.GetOrganizationAsync(a.OrgId, ct))!.Name, billingEmail, ct);
        var success = _account.ValidateRedirect(successUrl ?? _account.DefaultRedirect(a.ProductKey, r => r.CheckoutSuccessUrl, _options.Stripe.CheckoutSuccessUrl), "successUrl");
        var cancel = _account.ValidateRedirect(cancelUrl ?? _account.DefaultRedirect(a.ProductKey, r => r.CheckoutCancelUrl, _options.Stripe.CheckoutCancelUrl), "cancelUrl");
        // One payable session at a time per organization and product: an older link can no longer create a second subscription.
        foreach (var open in await _repo.ListOpenCheckoutsAsync(a.OrgId, a.ProductKey, ct))
        {
            await _stripe.ExpireCheckoutSessionAsync(open.StripeSessionId, ct);
            await _orgs.SetCheckoutStatusAsync(open.Id, "expired", ct);
        }
        var basePriceId = b.Items.Single(i => i.Kind == AgreementItemKind.Base && i.PriceChangeId is null).PlanPriceId;
        var checkoutId = await _orgs.CreateCheckoutSessionAsync(a.OrgId, a.ProductKey, "subscription", basePriceId, null, 1, null, ct);
        var metadata = SubscriptionMetadata(a);
        metadata["nexa_checkout_id"] = checkoutId.ToString();
        if (basePriceId is not null) metadata["nexa_plan_price_id"] = basePriceId.Value.ToString();
        var terms = b.Terms();
        var session = await _stripe.CreateAgreementCheckoutAsync(a.StripeCustomerId!, Lines(b, terms.Items), NativeCoupons(b), metadata, success, cancel,
            $"nexa-checkout-{checkoutId}", ct);
        await _orgs.SetCheckoutStripeIdAsync(checkoutId, session.Id, ct);
        await _orgs.AddBillingEventAsync(a.OrgId, a.ProductKey, "checkout.created", null, new { checkoutId, agreementId = a.Id, custom = true }, actor, null, null, ct);
        await _orgs.AddAuditAsync(a.OrgId, "billing.custom_agreement_link_created", "custom_agreement", a.Id, actor, new { checkoutId, stripeSessionId = session.Id }, ct);
        return new
        {
            checkoutId, url = session.Url,
            note = "Stripe-hosted Checkout bound to the organization's Stripe customer; it expires after 24 hours. Access starts when Stripe confirms the payment. Nexa does not e-mail this link.",
        };
    }

    // ================================================================== price changes
    public async Task<object> AddPriceChangeAsync(Guid id, AgreementPriceChangeInput input, string reason, string idempotencyKey, string actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 150)
            throw BillingException.BadRequest("An Idempotency-Key header (max 150 characters) is required.", "idempotency_key_required");
        if (string.IsNullOrWhiteSpace(reason)) throw BillingException.BadRequest("A reason is required.", "reason_required");
        var b = await _repo.LoadAsync(id, ct) ?? throw BillingException.NotFound("Agreement not found.");
        var a = b.Agreement;
        if (a.Status is "ended" or "canceled") throw BillingException.Conflict("The agreement is closed.", "agreement_closed");
        if (await _repo.GetPriceChangeByIdempotencyKeyAsync(id, idempotencyKey.Trim(), ct) is not null) return await DetailAsync(id, ct);

        var change = new AgreementPriceChangeTerm(input.Key, input.EffectiveAt, (input.Items ?? new()).Select(ToItem).ToList());
        var errors = new List<TermsError>();
        var known = b.Items.GroupBy(i => i.ItemKey).Select(g => g.OrderBy(i => i.Version).First().ToTerm()).ToList();
        AgreementMath.ValidatePriceChanges(new[] { change }, known, Now, (f, c, m) => errors.Add(new TermsError(f, c, m)));
        if (b.Changes.Any(c => c.ChangeKey == input.Key)) errors.Add(new TermsError("key", "duplicate_change", $"Price change '{input.Key}' already exists."));
        ThrowIfInvalid(errors);

        var row = new AgreementPriceChangeRow
        {
            Id = Guid.NewGuid(), AgreementId = id, ChangeKey = change.ChangeKey, EffectiveAt = change.EffectiveAt, Status = "pending",
            IdempotencyKey = idempotencyKey.Trim(), Reason = reason.Trim(), CreatedBy = actor,
        };
        var items = change.Items.Select((t, i) => ItemRow(id, t, 0, SortOf(b.Items, t.ItemKey, i), row.Id)).ToList();
        if (!await _repo.InsertPriceChangeAsync(row, items, ct))
        {
            if (await _repo.GetPriceChangeByIdempotencyKeyAsync(id, row.IdempotencyKey, ct) is not null) return await DetailAsync(id, ct);
            throw BillingException.Conflict($"Price change '{row.ChangeKey}' already exists.", "duplicate_change");
        }
        await _orgs.AddAuditAsync(a.OrgId, "billing.custom_agreement_price_change_scheduled", "custom_agreement", id, actor,
            new { changeId = row.Id, row.ChangeKey, row.EffectiveAt, items = change.Items, reason = row.Reason }, ct);
        await ApplyTimelineAsync(id, actor, ct);
        return await DetailAsync(id, ct);
    }

    public async Task<object> CancelPriceChangeAsync(Guid id, Guid changeId, string reason, string actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw BillingException.BadRequest("A reason is required.", "reason_required");
        var b = await _repo.LoadAsync(id, ct) ?? throw BillingException.NotFound("Agreement not found.");
        var change = b.Changes.FirstOrDefault(c => c.Id == changeId) ?? throw BillingException.NotFound("Price change not found.");
        if (change.Status == "canceled") return await DetailAsync(id, ct);
        if ((change.AppliesAt ?? change.EffectiveAt) <= Now) throw BillingException.Conflict("The price change already took effect.", "price_change_applied");
        if (await _repo.CancelPriceChangeAsync(changeId, ct))
        {
            await _orgs.AddAuditAsync(b.Agreement.OrgId, "billing.custom_agreement_price_change_canceled", "custom_agreement", id, actor,
                new { changeId, change.ChangeKey, reason = reason.Trim() }, ct);
            await ApplyTimelineAsync(id, actor, ct);
        }
        return await DetailAsync(id, ct);
    }

    private async Task ApplyTimelineAsync(Guid id, string actor, CancellationToken ct)
    {
        var b = (await _repo.LoadAsync(id, ct))!;
        var a = b.Agreement;
        if (a.ActivatedAt is not { } anchor) return; // pending agreements apply their timeline when activated
        if (a.BillingMode == "manual")
        {
            await MarkChangesAsync(b, anchor, ct);
            return;
        }
        await EnsureStripeAsync(b, ct);
        await SyncScheduleAsync((await _repo.LoadAsync(id, ct))!, null, actor, ct);
    }

    // ================================================================== revenue
    /// <summary>
    /// Temporary agreement discounts in the cycle currently billed, monthly-normalized, for the subscriptions counted in MRR
    /// (<paramref name="counted"/> = (org, product) pairs, already filtered like the dashboard). The agreed terms are only read.
    /// </summary>
    public async Task<PromotionRevenue> PromotionRevenueAsync(IReadOnlySet<(Guid OrgId, string ProductKey)> counted, string currency, CancellationToken ct)
    {
        long standard = 0, discount = 0;
        var promotions = 0;
        var byProduct = new Dictionary<string, long>();
        foreach (var id in await _repo.ListActiveIdsAsync(ct))
        {
            var b = await _repo.LoadAsync(id, ct);
            if (b?.Agreement is not { ActivatedAt: { } anchor } a || !counted.Contains((a.OrgId, a.ProductKey))
                || !string.Equals(a.Currency, currency, StringComparison.OrdinalIgnoreCase)) continue;
            var sub = await _orgs.GetSubscriptionAsync(a.OrgId, a.ProductKey, ct);
            if (sub is null || sub.PlanId != a.PlanId) continue;
            var (std, disc) = AgreementMath.CurrentMonthly(b.Terms(), anchor, AgreementMath.BillingNow(Now, sub.CurrentPeriodStart));
            standard += std;
            if (disc <= 0) continue;
            discount += disc;
            promotions++;
            byProduct[a.ProductKey] = byProduct.GetValueOrDefault(a.ProductKey) + disc;
        }
        return new PromotionRevenue(standard, discount, promotions, byProduct);
    }

    // ================================================================== read model
    public async Task<object> DetailAsync(Guid id, CancellationToken ct)
    {
        var b = await _repo.LoadAsync(id, ct) ?? throw BillingException.NotFound("Agreement not found.");
        var a = b.Agreement;
        var sub = await _orgs.GetSubscriptionAsync(a.OrgId, a.ProductKey, ct);
        if (sub is not null && sub.PlanId != a.PlanId) sub = null;
        var now = AgreementMath.BillingNow(Now, sub?.CurrentPeriodStart);
        var terms = b.Terms();
        var anchor = a.ActivatedAt ?? now;
        var projection = AgreementMath.Project(terms, anchor);
        var activated = a.ActivatedAt is not null;
        var cycle = activated ? AgreementMath.CycleContaining(anchor, a.BillingInterval, now) : 0;
        var currentItems = AgreementMath.ItemsAt(terms, anchor, cycle);
        // Before the first payment the view is a projection as if the customer paid now (cycle 1 of the contract), flagged as projected.
        var currentDiscounts = AgreementMath.DiscountsAt(terms, anchor, cycle);
        var (subtotal, applied, total) = AgreementMath.PriceCycle(currentItems, currentDiscounts);
        var org = await _orgs.GetOrganizationAsync(a.OrgId, ct);
        var plan = a.PlanId is null ? null : await _catalog.GetPlanAsync(a.PlanId.Value, ct);

        string DiscountStatus(AgreementDiscountRow d)
        {
            if (!activated) return "pending_activation";
            var w = AgreementMath.Window(d.ToTerm(), anchor, a.BillingInterval);
            if (now < w.StartsAt) return "scheduled";
            return w.EndsAt is null || now < w.EndsAt ? "active" : "expired";
        }
        string ChangeStatus(AgreementPriceChangeRow c) =>
            c.Status == "canceled" ? "canceled" : activated && (c.AppliesAt ?? c.EffectiveAt) <= now ? "applied" : c.Status;

        var transitions = new List<AgreementTransition>();
        {
            foreach (var w in projection.DiscountWindows)
            {
                if (w.StartsAt > now) transitions.Add(new AgreementTransition(w.StartsAt, "discount_starts", w.DiscountKey, TotalAt(terms, anchor, w.FirstCycle)));
                if (w.EndsAt is { } end && end > now)
                    transitions.Add(new AgreementTransition(end, "discount_ends", w.DiscountKey, TotalAt(terms, anchor, w.LastCycle!.Value + 1)));
            }
            foreach (var c in b.Changes.Where(c => c.Status != "canceled"))
            {
                var k = AgreementMath.FirstCycleAtOrAfter(anchor, a.BillingInterval, c.EffectiveAt);
                var at = AgreementMath.CycleStart(anchor, a.BillingInterval, k);
                if (at > now) transitions.Add(new AgreementTransition(at, "price_change", c.ChangeKey, TotalAt(terms, anchor, k)));
            }
        }

        var promotionStatus = projection.DiscountWindows.Count == 0 ? "none"
            : !activated ? "pending_activation"
            : currentDiscounts.Count > 0 ? "active"
            : projection.DiscountWindows.Any(w => w.StartsAt > now) ? "scheduled" : "ended";
        var remainingCycles = activated
            ? projection.DiscountWindows.Where(w => w.LastCycle is not null).Select(w => Math.Max(0, w.LastCycle!.Value - Math.Max(cycle, w.FirstCycle) + 1)).DefaultIfEmpty(0).Max()
            : (int?)null;

        // Commercial entitlements are granted explicitly by the agreement (private plan values); line items never grant access by themselves.
        var negotiated = (string.IsNullOrEmpty(a.EntitlementsJson) ? new Dictionary<string, string>()
                : JsonSerializer.Deserialize<Dictionary<string, string>>(a.EntitlementsJson) ?? new())
            .Keys.Select(k => FeatureKeys.Full(a.ProductKey, k)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var planValues = a.PlanId is null ? new Dictionary<string, string>() : await _catalog.GetPlanValuesAsync(a.PlanId.Value, ct);
        return new
        {
            entitlements = planValues.OrderBy(kv => kv.Key).Select(kv => new { featureKey = kv.Key, valueJson = kv.Value, negotiated = negotiated.Contains(kv.Key) }),
            agreement = new
            {
                a.Id, a.OrgId, orgName = org?.Name, a.ProductKey, a.Name, a.BillingMode, interval = a.BillingInterval, a.Currency, a.Status, a.ActivatedAt,
                a.ContractStartsAt, a.ContractEndsAt, a.DaysUntilDue, a.BillingEmail, a.CreatedBy, a.CreatedAt, a.UpdatedAt, a.Reason, a.BasePlanKey,
                planId = a.PlanId, planKey = plan?.Key, a.StripeCustomerId, a.StripeSubscriptionId, a.StripeScheduleId,
                subscriptionId = sub?.Id, subscriptionStatus = sub?.Status,
                billingDates = BillingDatesNote(a),
            },
            items = b.Items.OrderBy(i => i.SortOrder).ThenBy(i => i.Version).Select(i => new
            {
                i.Id, key = i.ItemKey, i.Version, i.Kind, i.Description, i.UnitAmountMinor, i.Quantity, amountMinor = i.AmountMinor(), i.AddonCode,
                priceChangeId = i.PriceChangeId, i.StripePriceId,
            }),
            discounts = b.Discounts.OrderBy(d => d.SortOrder).Select(d => new
            {
                d.Id, key = d.DiscountKey, d.Description, type = d.DiscountType, d.AmountOffMinor, d.PercentOff, d.Duration, cycles = d.DurationCycles, start = d.Starts,
                d.StartsAt, d.EffectiveFrom, d.EffectiveUntil, d.StripeCouponId, status = DiscountStatus(d),
            }),
            priceChanges = b.Changes.Select(c => new
            {
                c.Id, key = c.ChangeKey, c.EffectiveAt, c.AppliesAt, status = ChangeStatus(c), c.Reason, c.CreatedBy, c.CreatedAt, c.CanceledAt,
                items = b.Items.Where(i => i.PriceChangeId == c.Id).Select(i => new { key = i.ItemKey, i.Description, i.UnitAmountMinor, i.Quantity }),
            }),
            current = new
            {
                cycle = activated ? cycle + 1 : (int?)null,
                periodStartsAt = activated ? AgreementMath.CycleStart(anchor, a.BillingInterval, cycle) : (DateTimeOffset?)null,
                periodEndsAt = activated ? AgreementMath.CycleStart(anchor, a.BillingInterval, cycle + 1) : (DateTimeOffset?)null,
                subtotalMinor = subtotal, discountMinor = subtotal - total, totalMinor = total, discounts = applied, projected = !activated,
            },
            promotion = new
            {
                status = promotionStatus, startsAt = projection.PromotionStartsAt, endsAt = projection.PromotionEndsAt, permanent = projection.PromotionIsPermanent,
                promotionalTotalMinor = projection.PromotionalTotalMinor, postPromotionTotalMinor = projection.PostPromotionTotalMinor, remainingCycles,
            },
            transitions = transitions.OrderBy(t => t.At).ThenBy(t => t.Kind).ToList(),
            projection,
            audit = await _repo.ListAuditAsync(id, ct),
        };
    }

    private static long TotalAt(AgreementTerms terms, DateTimeOffset anchor, int cycle) =>
        AgreementMath.PriceCycle(AgreementMath.ItemsAt(terms, anchor, cycle), AgreementMath.DiscountsAt(terms, anchor, cycle)).Total;

    public Task<List<dynamic>> ListAsync(Guid? orgId, string? product, CancellationToken ct) => _repo.ListAsync(orgId, product, ct);

    /// <summary>
    /// Customer-facing view of the organization's negotiated agreement for a product (null when its current plan has no agreement).
    /// Built from the same computation as the admin detail, then whitelisted: no internal reason, author, audit, Stripe ids or notes.
    /// </summary>
    public async Task<object?> CustomerViewAsync(Guid orgId, string product, CancellationToken ct)
    {
        var sub = await _orgs.GetSubscriptionAsync(orgId, product, ct);
        var a = sub is null || sub.PlanId == Guid.Empty ? null : await _repo.GetByPlanAsync(sub.PlanId, ct);
        // Before the first payment there is no subscription: the customer sees the agreement that is waiting for activation.
        if (a is null || a.OrgId != orgId) a = await _repo.GetPendingAsync(orgId, product, ct);
        if (a is null || a.OrgId != orgId) return null;
        var d = JsonSerializer.SerializeToNode(await DetailAsync(a.Id, ct), CustomerJson)!.AsObject();
        static System.Text.Json.Nodes.JsonObject Pick(System.Text.Json.Nodes.JsonNode? n, params string[] keys)
        {
            var o = new System.Text.Json.Nodes.JsonObject();
            if (n is System.Text.Json.Nodes.JsonObject src)
                foreach (var k in keys) o[k] = src[k]?.DeepClone();
            return o;
        }
        static System.Text.Json.Nodes.JsonArray PickAll(System.Text.Json.Nodes.JsonNode? n, params string[] keys) =>
            new((n as System.Text.Json.Nodes.JsonArray ?? new()).Select(x => (System.Text.Json.Nodes.JsonNode?)Pick(x, keys)).ToArray());
        var agreement = Pick(d["agreement"], "name", "productKey", "interval", "currency", "status", "activatedAt", "contractStartsAt", "contractEndsAt",
            "billingEmail", "planKey");
        var changes = new System.Text.Json.Nodes.JsonArray((d["priceChanges"] as System.Text.Json.Nodes.JsonArray ?? new())
            .Where(c => c?["status"]?.GetValue<string>() is not "canceled")
            .Select(c =>
            {
                var o = Pick(c, "effectiveAt", "appliesAt", "status");
                o["items"] = PickAll(c?["items"], "description", "unitAmountMinor", "quantity");
                return (System.Text.Json.Nodes.JsonNode?)o;
            }).ToArray());
        return new System.Text.Json.Nodes.JsonObject
        {
            ["agreement"] = agreement,
            ["items"] = PickAll(d["items"], "description", "kind", "unitAmountMinor", "quantity", "amountMinor", "addonCode"),
            ["discounts"] = PickAll(d["discounts"], "description", "type", "amountOffMinor", "percentOff", "duration", "cycles", "effectiveFrom", "effectiveUntil", "status"),
            ["priceChanges"] = changes,
            ["current"] = Pick(d["current"], "cycle", "periodStartsAt", "periodEndsAt", "subtotalMinor", "discountMinor", "totalMinor", "projected"),
            ["promotion"] = Pick(d["promotion"], "status", "startsAt", "endsAt", "permanent", "promotionalTotalMinor", "postPromotionTotalMinor", "remainingCycles"),
            ["transitions"] = PickAll(d["transitions"], "at", "kind", "totalAfterMinor"),
            ["negotiatedEntitlements"] = new System.Text.Json.Nodes.JsonArray((d["entitlements"] as System.Text.Json.Nodes.JsonArray ?? new())
                .Where(e => e?["negotiated"]?.GetValue<bool>() == true)
                .Select(e => (System.Text.Json.Nodes.JsonNode?)Pick(e, "featureKey", "valueJson")).ToArray()),
            // Everything the organization gets once the agreement is active (negotiated values and the inherited base-plan values).
            ["effectiveEntitlements"] = PickAll(d["entitlements"], "featureKey", "valueJson", "negotiated"),
            ["activation"] = new System.Text.Json.Nodes.JsonObject
            {
                ["pending"] = a.Status == "pending_activation" && a.ActivatedAt is null,
                ["canActivate"] = a.BillingMode == "checkout" && a.Status == "pending_activation" && a.ActivatedAt is null,
            },
            ["billingDates"] = BillingDatesNote(a),
        };
    }

    /// <summary>
    /// Contract dates are informational. In Checkout mode the first charge happens when the customer pays and the Stripe billing cycle starts
    /// at that payment; contractStartsAt neither delays the payment nor schedules it, and contractEndsAt does not end the Stripe subscription.
    /// </summary>
    private static System.Text.Json.Nodes.JsonObject BillingDatesNote(AgreementRow a) => new()
    {
        ["firstChargeOn"] = a.ActivatedAt is null ? "payment" : "activated",
        ["billingCycleStartsAt"] = a.ActivatedAt is null ? null : a.ActivatedAt?.ToString("o"),
        ["contractDatesAreInformational"] = a.BillingMode == "checkout",
        ["contractStartsAt"] = a.ContractStartsAt?.ToString("o"),
        ["contractEndsAt"] = a.ContractEndsAt?.ToString("o"),
    };

    /// <summary>
    /// Customer-initiated activation: creates a fresh private Checkout session on demand for the organization's pending agreement of the product.
    /// The agreement is resolved from the caller's organization only, so another organization's agreement can never be reached.
    /// </summary>
    public async Task<object> CustomerCheckoutAsync(Guid orgId, string product, string actor, string? successUrl, string? cancelUrl, CancellationToken ct)
    {
        var a = await _repo.GetPendingAsync(orgId, product, ct) ?? throw BillingException.NotFound("There is no agreement waiting for activation for this product.");
        if (a.OrgId != orgId || !string.Equals(a.ProductKey, product, StringComparison.OrdinalIgnoreCase)) throw BillingException.NotFound("There is no agreement waiting for activation for this product.");
        if (a.BillingMode != "checkout") throw BillingException.Conflict("This agreement is activated by your account manager.", "not_checkout_agreement");
        return await CheckoutLinkAsync(a.Id, null, actor, ct, successUrl, cancelUrl);
    }

    private static readonly JsonSerializerOptions CustomerJson = new(JsonSerializerDefaults.Web);

    /// <summary>Compact agreement block for the subscription detail screen (null when the subscription's plan has no agreement).</summary>
    public async Task<object?> ForPlanAsync(Guid planId, CancellationToken ct)
    {
        var a = await _repo.GetByPlanAsync(planId, ct);
        return a is null ? null : await DetailAsync(a.Id, ct);
    }
}

internal static class AgreementItemRowExtensions
{
    public static long AmountMinor(this AgreementItemRow i) => i.UnitAmountMinor * i.Quantity;
}
