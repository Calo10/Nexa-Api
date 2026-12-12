using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Extensions.Options;
using NexaApi.Billing.Auth;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Billing.Services;
using NexaApi.Billing.Stripe;
using NexaApi.Data;

namespace NexaApi.Billing.Admin;

public sealed record MatrixChange(string PlanKey, string FeatureKey, JsonElement Value);

public sealed record FeatureMetadataUpdate(string? DisplayName, string? Description, string? Category, string? RolloutStatus, bool? IsCustomerVisible, int? SortOrder,
    string? Reason);

public sealed record AddonCreate(string ProductCode, string Code, string Name, string? Description, string Kind, long? CreditAmount, int? ValidityMonths,
    decimal? CostBudgetUsd, string? RequiresFeatureKey, bool IsProvisional, Dictionary<string, JsonElement>? Entitlements, string? Interval, long? AmountMinor,
    string? Currency, string Reason);

public sealed record AddonUpdate(string? Name, string? Description, bool? IsActive, bool? IsPublic, bool? IsProvisional, int? ValidityMonths, decimal? CostBudgetUsd,
    string? RequiresFeatureKey, int? SortOrder, bool ConfirmProvisional, string? Reason);

public sealed record CostEstimateRequest(string Provider, string Model, string? Deployment, long InputTokens, long OutputTokens, long CachedInputTokens, int Operations,
    string? PlanKey);

/// <summary>Orchestration of the billing administration console (aggregates, explanations and audited catalog mutations).</summary>
public class BillingConsoleService
{
    private static readonly Regex CodePattern = new("^[a-z][a-z0-9_]{1,62}$", RegexOptions.Compiled);

    private readonly BillingConsoleQueries _queries;
    private readonly BillingCatalogRepository _catalog;
    private readonly OrgBillingRepository _orgs;
    private readonly BillingAdminService _admin;
    private readonly BillingAccountService _account;
    private readonly EntitlementService _entitlements;
    private readonly AiUsageService _ai;
    private readonly CreditService _credits;
    private readonly IStripeGateway _stripe;
    private readonly IPlatformAdminDirectory _directory;
    private readonly IDbConnectionFactory _db;
    private readonly BillingOptions _options;
    private readonly IConfiguration _configuration;
    private readonly TimeProvider _clock;
    private readonly ILogger<BillingConsoleService> _logger;
    private readonly NexaApi.Billing.Agreements.AgreementService _agreements;

    public BillingConsoleService(BillingConsoleQueries queries, BillingCatalogRepository catalog, OrgBillingRepository orgs, BillingAdminService admin,
        BillingAccountService account, EntitlementService entitlements, AiUsageService ai, CreditService credits, IStripeGateway stripe,
        IPlatformAdminDirectory directory, IDbConnectionFactory db, IOptions<BillingOptions> options, IConfiguration configuration, TimeProvider clock,
        ILogger<BillingConsoleService> logger, NexaApi.Billing.Agreements.AgreementService agreements)
    {
        _queries = queries;
        _catalog = catalog;
        _orgs = orgs;
        _admin = admin;
        _account = account;
        _entitlements = entitlements;
        _ai = ai;
        _credits = credits;
        _stripe = stripe;
        _directory = directory;
        _db = db;
        _options = options.Value;
        _configuration = configuration;
        _clock = clock;
        _logger = logger;
        _agreements = agreements;
    }

    public DateTimeOffset Now => _clock.GetUtcNow();

    // ================================================================== identity
    public async Task<object> MeAsync(ClaimsPrincipal user)
    {
        if (BillingPermissionHandler.IsServiceAdmin(user))
            return new { kind = "service", id = user.FindFirst(ServiceAuth.ClientClaim)?.Value, email = (string?)null, name = (string?)null, role = "service",
                permissions = BillingPermissions.All };
        var admin = await BillingPermissionHandler.ResolveAdminAsync(user, _directory) ?? throw BillingException.Forbidden("Not a billing administrator.", "forbidden");
        return new { kind = "platform_admin", id = admin.Id.ToString(), email = admin.Email, name = admin.FullName, role = admin.Role,
            permissions = BillingPermissions.All.Where(admin.Permissions.Contains).ToArray() };
    }

    // ================================================================== dashboard
    public async Task<object> DashboardAsync(string? product, string? status, string? interval, DateRange range, CancellationToken ct)
    {
        var lines = await _queries.RecurringLinesAsync(product, status, interval, ct);
        var mrr = RevenueMath.Summarize(lines);
        var data = await _queries.DashboardAsync(product, status, interval, range, ct);
        var approaching = await ApproachingLimitsAsync(product, ct);
        // Standard contracted MRR stays as is; temporary agreement discounts are reported next to it (never subtracted from MRR).
        var counted = lines.Where(l => RevenueMath.Counts(l) && string.Equals(l.Currency, mrr.Currency, StringComparison.OrdinalIgnoreCase))
            .Select(l => (l.OrgId, l.ProductKey)).ToHashSet();
        var promo = await _agreements.PromotionRevenueAsync(counted, mrr.Currency, ct);
        return new
        {
            range = new { range.From, range.To },
            mrr = new
            {
                mrr.Currency, mrr.MrrMinor, mrr.ArrMinor, mrr.PlanMrrMinor, mrr.AddonMrrMinor, mrr.PayingOrganizations,
                byProduct = mrr.ByProduct.Select(b => new { key = b.Key, mrrMinor = b.MrrMinor, b.PlanMrrMinor, b.AddonMrrMinor, b.Subscriptions }),
                byPlan = mrr.ByPlan.Select(b => new { key = b.Key, mrrMinor = b.MrrMinor, b.PlanMrrMinor, b.AddonMrrMinor, b.Subscriptions }),
                mrr.OtherCurrencies,
                unpricedSubscriptions = await _queries.UnpricedLiveSubscriptionsAsync(product, ct),
                // Recurring revenue after the temporary discounts active in the cycle being billed (agreements only).
                temporaryDiscountMinor = promo.TemporaryDiscountMonthlyMinor,
                discountedMrrMinor = mrr.MrrMinor - promo.TemporaryDiscountMonthlyMinor,
                activePromotions = promo.ActivePromotions,
                discountByProduct = promo.DiscountByProduct.Select(kv => new { key = kv.Key, discountMinor = kv.Value }),
            },
            data,
            approachingLimits = approaching,
        };
    }

    /// <summary>Authoritative (resolver-based) usage warnings for a bounded set of subscriptions with current usage.</summary>
    public async Task<List<object>> ApproachingLimitsAsync(string? product, CancellationToken ct)
    {
        var threshold = _options.Console.UsageWarningRatio <= 0 ? 0.8m : _options.Console.UsageWarningRatio;
        var candidates = await _queries.UsageCandidatesAsync(product, Math.Clamp(_options.Console.UsageWarningScanLimit, 1, 500), ct);
        var result = new List<object>();
        foreach (var (orgId, productKey, orgName) in candidates)
        {
            try
            {
                var ent = await _entitlements.GetAsync(orgId, productKey, fresh: false, ct);
                foreach (var f in ent.Features.Values.Where(f => f.ValueType is FeatureValueType.Consumption or FeatureValueType.Capacity))
                {
                    var ratio = RevenueMath.UsageRatio(f.Unlimited ? null : (long?)f.Limit, f.Unlimited, f.Used ?? 0, f.Reserved ?? 0);
                    if (ratio is { } r && r >= threshold)
                        result.Add(new { orgId, orgName, product = productKey, feature = f.Key, kind = f.ValueType, limit = f.Limit, used = f.Used, reserved = f.Reserved, ratio = r });
                }
                var ai = await AiBudgetAsync(orgId, productKey, ct);
                if (ai is { BudgetUsd: > 0 } b && (b.UsedUsd + b.ReservedUsd) / b.BudgetUsd.Value >= threshold)
                    result.Add(new { orgId, orgName, product = productKey, feature = FeatureKeys.AiBudgetMonthly, kind = "budget", limit = b.BudgetUsd,
                        used = b.UsedUsd, reserved = b.ReservedUsd, ratio = Math.Round((b.UsedUsd + b.ReservedUsd) / b.BudgetUsd.Value, 4) });
            }
            catch (BillingException ex)
            {
                _logger.LogDebug("Skipping usage warning for {OrgId}/{Product}: {Code}", orgId, productKey, ex.Code);
            }
        }
        return result.OrderByDescending(x => (decimal)((dynamic)x).ratio).Take(50).ToList();
    }

    private sealed record AiBudget(decimal? BudgetUsd, decimal UsedUsd, decimal ReservedUsd);

    private async Task<AiBudget?> AiBudgetAsync(Guid orgId, string product, CancellationToken ct)
    {
        var summary = JsonSerializer.SerializeToElement(await _ai.GetSummaryAsync(orgId, product, ct));
        if (!summary.TryGetProperty("cost", out var cost)) return null;
        decimal? budget = cost.TryGetProperty("budgetUsd", out var b) && b.ValueKind == JsonValueKind.Number ? b.GetDecimal() : null;
        return new AiBudget(budget, cost.GetProperty("usedUsd").GetDecimal(), cost.GetProperty("reservedUsd").GetDecimal());
    }

    // ================================================================== products
    public async Task<object> CreateProductAsync(string code, string name, string? description, string reason, string actor, CancellationToken ct)
    {
        code = (code ?? "").Trim().ToLowerInvariant();
        if (!CodePattern.IsMatch(code)) throw BillingException.BadRequest("The product code must be lowercase letters, digits or underscores.", "invalid_code");
        if (string.IsNullOrWhiteSpace(name)) throw BillingException.BadRequest("A name is required.");
        RequireReason(reason);
        if (await _catalog.GetProductAsync(code, ct) is not null) throw BillingException.Conflict($"Product '{code}' already exists.", "product_exists");
        var row = await _catalog.CreateProductAsync(code, name.Trim(), description?.Trim(), null, ct);
        await _orgs.AddAuditAsync(null, "billing.product_created", "product", row.Id, actor, new { product = code, after = new { code, name, description }, reason }, ct);
        return row;
    }

    public async Task<object> UpdateProductAsync(string code, string? name, string? description, bool? isActive, string reason, string actor, CancellationToken ct)
    {
        RequireReason(reason);
        var before = await _catalog.GetProductAsync(code.ToLowerInvariant(), ct) ?? throw BillingException.NotFound("Product not found.");
        using (var c = _db.CreateConnection())
            await c.ExecuteAsync(new CommandDefinition(@"
                UPDATE products SET name = COALESCE(@Name, name), description = CASE WHEN @Description IS NULL THEN description ELSE @Description END,
                    is_active = COALESCE(@IsActive, is_active), updated_at = SYSUTCDATETIME() WHERE id = @Id",
                new { before.Id, Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim(), Description = description?.Trim(), IsActive = isActive }, cancellationToken: ct));
        var after = await _catalog.GetProductAsync(before.Code, ct);
        await _orgs.AddAuditAsync(null, "billing.product_updated", "product", before.Id, actor, new
        {
            product = before.Code, before = new { before.Name, before.Description, before.IsActive }, after = new { after!.Name, after.Description, after.IsActive }, reason,
        }, ct);
        return after;
    }

    // ================================================================== plans
    public async Task<object> PlanDetailAsync(string planKey, CancellationToken ct)
    {
        var plan = await _catalog.GetPlanByKeyAsync(planKey, ct) ?? throw BillingException.NotFound("Plan not found.");
        var summary = (await _queries.PlanSummariesAsync(plan.ProductKey, true, ct)).FirstOrDefault(p => (Guid)p.id == plan.Id);
        return new
        {
            plan = summary,
            prices = await _queries.PlanPriceHistoryAsync(plan.Id, ct),
            entitlements = await _catalog.GetPlanValuesAsync(plan.Id, ct),
            features = await _catalog.ListFeaturesAsync(plan.ProductKey ?? "", ct),
            subscribers = await _queries.PlanSubscribersAsync(plan.Id, 100, ct),
        };
    }

    /// <summary>Impact of a new price version, before it is created. Existing subscriptions keep their price version.</summary>
    public async Task<object> PricePreviewAsync(string planKey, string interval, long amountMinor, string currency, CancellationToken ct)
    {
        if (interval is not (BillingInterval.Month or BillingInterval.Year)) throw BillingException.BadRequest("Interval must be month or year.");
        if (amountMinor < 0) throw BillingException.BadRequest("The amount cannot be negative.");
        var plan = await _catalog.GetPlanByKeyAsync(planKey, ct) ?? throw BillingException.NotFound("Plan not found.");
        var current = await _catalog.GetCurrentPlanPriceAsync(plan.Id, interval, currency.ToUpperInvariant(), ct);
        var history = await _queries.PlanPriceHistoryAsync(plan.Id, ct);
        var onCurrent = current is null ? 0 : history.Where(h => (Guid)h.id == current.Id).Select(h => (int)h.liveSubscriptions).FirstOrDefault();
        var onInterval = history.Where(h => (string)h.interval == interval).Sum(h => (int)h.liveSubscriptions);
        return new
        {
            planKey, interval, currency = currency.ToUpperInvariant(),
            current = current is null ? null : new { current.Version, amountMinor = current.UnitAmountMinor, current.StripePriceId },
            proposed = new { version = (current?.Version ?? 0) + 1, amountMinor },
            deltaMinor = amountMinor - (current?.UnitAmountMinor ?? 0),
            deltaPercent = current is null || current.UnitAmountMinor == 0 ? (decimal?)null : Math.Round((amountMinor - current.UnitAmountMinor) * 100m / current.UnitAmountMinor, 2),
            liveSubscriptionsOnCurrentVersion = onCurrent,
            liveSubscriptionsOnInterval = onInterval,
            impact = "Existing subscriptions keep their agreed price version. The new version applies to new checkouts after it is synchronized with Stripe; "
                     + "the existing Stripe price is never modified. Migrating existing subscribers requires an explicit, authorized migration.",
            requiresStripeSync = true,
        };
    }

    // ================================================================== feature matrix
    public async Task<object> MatrixAsync(string product, CancellationToken ct)
    {
        product = product.ToLowerInvariant();
        // Billing features only (legacy rows without product_key are not part of the commercial catalog); legacy plans (no price) are excluded.
        var features = (await _catalog.ListFeaturesAsync(product, ct)).Where(f => string.Equals(f.ProductKey, product, StringComparison.OrdinalIgnoreCase)).ToList();
        var plans = (await _queries.PlanSummariesAsync(product, false, ct)).Where(p => !(bool)p.isLegacy).ToList();
        var values = await _catalog.GetPlanValuesForPlansAsync(plans.Select(p => (Guid)p.id), ct);
        return new
        {
            product,
            features,
            plans,
            values = values.GroupBy(v => v.PlanId).ToDictionary(g => g.Key.ToString(), g => g.ToDictionary(v => v.FeatureKey, v => JsonSerializer.Deserialize<JsonElement>(v.ValueJson))),
            behavior = "Plan entitlements are not versioned: a change applies immediately to every subscription on that plan. "
                       + "Custom agreements use private plans and are not affected. Price changes are versioned separately.",
        };
    }

    private async Task<(List<object> Lines, Dictionary<string, Dictionary<string, string>> Merged)> PlanMatrixChangesAsync(string product, IReadOnlyList<MatrixChange> changes,
        CancellationToken ct)
    {
        if (changes.Count == 0) throw BillingException.BadRequest("No changes.");
        if (changes.Count > 500) throw BillingException.BadRequest("Too many changes in one request (max 500).");
        var features = (await _catalog.ListFeaturesAsync(product, ct)).Where(f => string.Equals(f.ProductKey, product, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(f => f.Key, StringComparer.OrdinalIgnoreCase);
        var lines = new List<object>();
        var merged = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        foreach (var group in changes.GroupBy(c => c.PlanKey, StringComparer.OrdinalIgnoreCase))
        {
            var plan = await _catalog.GetPlanByKeyAsync(group.Key, ct);
            if (plan is null || !string.Equals(plan.ProductKey, product, StringComparison.OrdinalIgnoreCase)) { errors.Add($"{group.Key}: plan not found"); continue; }
            if (plan.IsCustom) { errors.Add($"{group.Key}: custom agreements are edited from the agreement, not the public matrix"); continue; }
            if ((await _catalog.ListPlanPricesAsync(new[] { plan.Id }, ct)).Count == 0) { errors.Add($"{group.Key}: legacy plan (no billing price) is read-only"); continue; }
            var current = await _catalog.GetPlanValuesAsync(plan.Id, ct);
            var next = new Dictionary<string, string>(current, StringComparer.OrdinalIgnoreCase);
            var subscribers = await _queries.LiveSubscriptionsOnPlanAsync(plan.Id, ct);
            foreach (var change in group)
            {
                var key = FeatureKeys.Full(product, change.FeatureKey);
                if (!features.TryGetValue(key, out var feature)) { errors.Add($"{change.FeatureKey}: unknown feature"); continue; }
                var value = EntitlementValue.Parse(change.Value.GetRawText());
                var error = EntitlementValue.Validate(feature.ValueType ?? FeatureValueType.Boolean, value);
                if (error is not null) { errors.Add($"{plan.Key}/{change.FeatureKey}: {error}"); continue; }
                current.TryGetValue(key, out var beforeJson);
                var before = beforeJson is null ? (EntitlementValue?)null : EntitlementValue.Parse(beforeJson);
                next[key] = value.ToJson();
                var reduces = feature.ValueType == FeatureValueType.Boolean
                    ? before?.Enabled == true && value.Enabled != true
                    : before is { } bv && (bv.IsUnlimited ? !value.IsUnlimited : !value.IsUnlimited && (value.Limit ?? 0) < (bv.Limit ?? 0));
                lines.Add(new
                {
                    planKey = plan.Key, featureKey = FeatureKeys.Short(product, key), valueType = feature.ValueType,
                    before = beforeJson is null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(beforeJson),
                    after = JsonSerializer.Deserialize<JsonElement>(value.ToJson()),
                    affectedSubscriptions = subscribers, reducesEntitlement = reduces, highImpact = reduces && subscribers > 0,
                });
            }
            merged[plan.Key] = next;
        }
        if (errors.Count > 0) throw new BillingException(400, "invalid_entitlements", "Some changes are invalid.", errors);
        return (lines, merged);
    }

    public async Task<object> MatrixPreviewAsync(string product, IReadOnlyList<MatrixChange> changes, CancellationToken ct)
    {
        var (lines, _) = await PlanMatrixChangesAsync(product.ToLowerInvariant(), changes, ct);
        return new { changes = lines, appliesTo = "existing_and_new_subscriptions_on_each_plan" };
    }

    public async Task<object> MatrixApplyAsync(string product, IReadOnlyList<MatrixChange> changes, string reason, string actor, CancellationToken ct)
    {
        RequireReason(reason);
        product = product.ToLowerInvariant();
        var (lines, merged) = await PlanMatrixChangesAsync(product, changes, ct);
        foreach (var (planKey, values) in merged)
            await _admin.SetPlanEntitlementsAsync(planKey, values, actor, ct);
        await _orgs.AddAuditAsync(null, "billing.entitlement_matrix_updated", "plan_features", null, actor, new { product, changes = lines, reason }, ct);
        return new { applied = lines.Count, changes = lines };
    }

    public async Task<object> UpdateFeatureAsync(string featureKey, FeatureMetadataUpdate body, string actor, CancellationToken ct)
    {
        RequireReason(body.Reason);
        var before = await _catalog.GetFeatureAsync(featureKey, ct) ?? throw BillingException.NotFound("Feature not found.");
        if (body.RolloutStatus is { } rs && rs is not (RolloutStatus.Available or RolloutStatus.Beta or RolloutStatus.Planned or RolloutStatus.Disabled))
            throw BillingException.BadRequest("rolloutStatus must be available, beta, planned or disabled.");
        using (var c = _db.CreateConnection())
            await c.ExecuteAsync(new CommandDefinition(@"
                UPDATE features SET display_name = COALESCE(@DisplayName, display_name),
                    description = CASE WHEN @Description IS NULL THEN description ELSE @Description END,
                    category = COALESCE(@Category, category), rollout_status = COALESCE(@Rollout, rollout_status),
                    is_customer_visible = COALESCE(@Visible, is_customer_visible), sort_order = COALESCE(@SortOrder, sort_order), updated_at = SYSUTCDATETIME()
                WHERE [key] = @Key",
                new
                {
                    before.Key, DisplayName = Blank(body.DisplayName), Description = body.Description?.Trim(), Category = Blank(body.Category)?.ToLowerInvariant(),
                    Rollout = body.RolloutStatus, Visible = body.IsCustomerVisible, body.SortOrder,
                }, cancellationToken: ct));
        EntitlementService.InvalidateAll();
        var after = await _catalog.GetFeatureAsync(featureKey, ct);
        await _orgs.AddAuditAsync(null, body.RolloutStatus is not null && body.RolloutStatus != before.RolloutStatus ? "billing.feature_availability_changed" : "billing.feature_updated",
            "feature", null, actor, new
            {
                product = before.ProductKey, feature = before.Key,
                before = new { before.DisplayName, before.Description, before.Category, before.RolloutStatus, before.IsCustomerVisible, before.SortOrder },
                after = new { after!.DisplayName, after.Description, after.Category, after.RolloutStatus, after.IsCustomerVisible, after.SortOrder },
                reason = body.Reason,
            }, ct);
        return after;
    }

    // ================================================================== organizations
    public async Task<object> OrganizationAsync(Guid orgId, CancellationToken ct)
    {
        var overview = await _queries.OrganizationOverviewAsync(orgId, ct) ?? throw BillingException.NotFound("Organization not found.");
        var subscriptions = await _queries.OrganizationSubscriptionsAsync(orgId, ct);
        var lines = (await _queries.RecurringLinesAsync(null, null, null, ct)).Where(l => l.OrgId == orgId).ToList();
        return new
        {
            organization = overview,
            subscriptions = subscriptions.Select(s => new
            {
                subscription = s,
                mrrMinor = lines.Where(l => l.ProductKey == (string)s.productKey && RevenueMath.Counts(l))
                    .Sum(l => RevenueMath.MonthlyMinor(l.Interval, l.UnitAmountMinor, l.Quantity)),
            }),
            products = (await _catalog.ListProductsAsync(false, ct)).Select(p => new { p.Code, p.Name, p.IsActive }),
        };
    }

    public async Task<object> OrganizationUsageAsync(Guid orgId, string product, CancellationToken ct)
    {
        product = product.ToLowerInvariant();
        var (context, all) = await _entitlements.ExplainAsync(orgId, product, ct);
        // Commercial catalog only: legacy feature rows without product_key are not billing entitlements.
        var billingKeys = context.Features.Where(f => string.Equals(f.ProductKey, product, StringComparison.OrdinalIgnoreCase))
            .Select(f => FeatureKeys.Short(product, f.Key)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var explanations = all.Where(e => billingKeys.Contains(e.Key)).ToList();
        var credits = await _credits.GetBalanceAsync(orgId, product, CreditTypes.AiTokens, ct);
        return new
        {
            product,
            subscriptionStatus = context.Entitlements.SubscriptionStatus,
            plan = context.Entitlements.PlanKey is null ? null : new { key = context.Entitlements.PlanKey, name = context.Entitlements.PlanName, interval = context.Entitlements.BillingInterval },
            access = new { level = context.Entitlements.AccessLevel.ToString().ToLowerInvariant(), reason = context.Entitlements.AccessReason, context.Entitlements.GraceEndsAt },
            period = context.Period is { } p ? new { start = p.Start, end = p.End } : null,
            entitlements = explanations,
            ai = await _ai.GetSummaryAsync(orgId, product, ct),
            credits = new { available = credits.Available, reserved = credits.Reserved, remaining = credits.Remaining, nextExpiry = credits.NextExpiry },
        };
    }

    // ================================================================== add-ons
    public async Task<object> CreateAddonAsync(AddonCreate body, string actor, CancellationToken ct)
    {
        RequireReason(body.Reason);
        var product = body.ProductCode.Trim().ToLowerInvariant();
        var code = body.Code.Trim().ToLowerInvariant();
        if (!CodePattern.IsMatch(code)) throw BillingException.BadRequest("The add-on code must be lowercase letters, digits or underscores.", "invalid_code");
        if (body.Kind is not ("recurring" or "one_time_credit")) throw BillingException.BadRequest("kind must be recurring or one_time_credit.");
        if (await _catalog.GetProductAsync(product, ct) is null) throw BillingException.NotFound("Product not found.");
        if (await _catalog.GetAddonByCodeAsync(code, ct) is not null) throw BillingException.Conflict($"Add-on '{code}' already exists.", "addon_exists");
        if (body.Kind == "one_time_credit" && (body.CreditAmount is null or <= 0))
            throw BillingException.BadRequest("One-time credit add-ons need a positive token amount.");
        var entitlements = body.Kind == "recurring"
            ? await _admin.ValidateEntitlementsAsync(product, (body.Entitlements ?? new()).ToDictionary(kv => kv.Key, kv => kv.Value.GetRawText()), ct)
            : new Dictionary<string, string>();
        if (body.Kind == "recurring" && entitlements.Count == 0) throw BillingException.BadRequest("A recurring add-on must extend at least one entitlement.");

        var id = Guid.NewGuid();
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction();
        await c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO addons (id, code, product_key, name, description, kind, credit_type, credit_amount, cost_budget_usd, validity_months, requires_feature_key,
                is_active, is_public, is_provisional, sort_order, created_at, updated_at)
            VALUES (@Id, @Code, @Product, @Name, @Description, @Kind, @CreditType, @CreditAmount, @CostBudget, @Validity, @Requires, 1, 0, @Provisional,
                (SELECT ISNULL(MAX(sort_order), 0) + 10 FROM addons WHERE product_key = @Product), SYSUTCDATETIME(), SYSUTCDATETIME())",
            new
            {
                Id = id, Code = code, Product = product, Name = body.Name.Trim(), Description = body.Description?.Trim(), body.Kind,
                CreditType = body.Kind == "one_time_credit" ? CreditTypes.AiTokens : null, CreditAmount = body.Kind == "one_time_credit" ? body.CreditAmount : null,
                CostBudget = body.CostBudgetUsd, Validity = body.Kind == "one_time_credit" ? body.ValidityMonths ?? _options.PurchasedCreditValidityMonths : (int?)null,
                Requires = Blank(body.RequiresFeatureKey), Provisional = body.IsProvisional,
            }, tx, cancellationToken: ct));
        foreach (var (key, json) in entitlements)
            await c.ExecuteAsync(new CommandDefinition("INSERT INTO addon_entitlements (addon_id, feature_key, value_json) VALUES (@Id, @Key, @Json)",
                new { Id = id, Key = key, Json = json }, tx, cancellationToken: ct));
        tx.Commit();
        object? price = null;
        if (body.AmountMinor is { } amount)
            price = await AddAddonPriceAsync(code, body.Interval ?? (body.Kind == "recurring" ? BillingInterval.Month : BillingInterval.OneTime), amount, body.Currency ?? "USD",
                body.Reason, actor, ct);
        await _orgs.AddAuditAsync(null, "billing.addon_created", "addon", id, actor, new { product, after = new { code, body.Name, body.Kind, body.CreditAmount, entitlements, isPublic = false, body.IsProvisional }, reason = body.Reason }, ct);
        return new { id, code, price, isPublic = false };
    }

    public async Task<object> UpdateAddonAsync(string code, AddonUpdate body, string actor, CancellationToken ct)
    {
        RequireReason(body.Reason);
        var before = await _catalog.GetAddonByCodeAsync(code, ct) ?? throw BillingException.NotFound("Add-on not found.");
        var willBeProvisional = body.IsProvisional ?? before.IsProvisional;
        if (body.IsPublic == true && !before.IsPublic)
        {
            if (willBeProvisional && !body.ConfirmProvisional)
                throw BillingException.Conflict("This add-on has provisional pricing. Publishing requires explicit confirmation (confirmProvisional=true).", "confirmation_required");
            var prices = await _catalog.ListAddonPricesAsync(new[] { before.Id }, ct);
            if (!prices.Any(p => p.IsActive)) throw BillingException.Conflict("The add-on has no active price.", "price_not_available");
            // An add-on that grants a capacity the product does not enforce yet (rollout 'planned', e.g. storage) or one switched off globally ('disabled') cannot be sold:
            // publishing it would advertise a capacity that is not delivered. Product-independent rule (Phase 7).
            using var pc = _db.CreateConnection();
            var planned = (await pc.QueryAsync<string>(new CommandDefinition(@"
                SELECT ae.feature_key FROM addon_entitlements ae JOIN features f ON f.[key] = ae.feature_key
                WHERE ae.addon_id = @Id AND f.rollout_status IN (N'planned', N'disabled')", new { before.Id }, cancellationToken: ct))).ToList();
            if (planned.Count > 0)
                throw new BillingException(409, "feature_not_available",
                    "This add-on grants a capacity that is not enforced yet (rollout planned or disabled) and cannot be published.", new { features = planned });
        }
        using (var c = _db.CreateConnection())
            await c.ExecuteAsync(new CommandDefinition(@"
                UPDATE addons SET name = COALESCE(@Name, name), description = CASE WHEN @Description IS NULL THEN description ELSE @Description END,
                    is_active = COALESCE(@IsActive, is_active), is_public = COALESCE(@IsPublic, is_public), is_provisional = COALESCE(@IsProvisional, is_provisional),
                    validity_months = COALESCE(@Validity, validity_months), cost_budget_usd = COALESCE(@CostBudget, cost_budget_usd),
                    requires_feature_key = COALESCE(@Requires, requires_feature_key), sort_order = COALESCE(@SortOrder, sort_order), updated_at = SYSUTCDATETIME()
                WHERE id = @Id",
                new
                {
                    before.Id, Name = Blank(body.Name), Description = body.Description?.Trim(), body.IsActive, body.IsPublic, body.IsProvisional,
                    Validity = body.ValidityMonths, CostBudget = body.CostBudgetUsd, Requires = Blank(body.RequiresFeatureKey), body.SortOrder,
                }, cancellationToken: ct));
        var after = await _catalog.GetAddonByCodeAsync(code, ct);
        var action = body.IsPublic is { } pub && pub != before.IsPublic ? (pub ? "billing.addon_published" : "billing.addon_unpublished") : "billing.addon_updated";
        await _orgs.AddAuditAsync(null, action, "addon", before.Id, actor, new
        {
            product = before.ProductKey, addon = before.Code,
            before = new { before.Name, before.Description, before.IsActive, before.IsPublic, before.IsProvisional, before.ValidityMonths, before.CostBudgetUsd },
            after = new { after!.Name, after.Description, after.IsActive, after.IsPublic, after.IsProvisional, after.ValidityMonths, after.CostBudgetUsd },
            confirmedProvisional = body.ConfirmProvisional, reason = body.Reason,
        }, ct);
        return after;
    }

    /// <summary>New immutable add-on price version (previous active version of the same interval/currency is closed). Stripe prices are never edited.</summary>
    public async Task<object> AddAddonPriceAsync(string code, string interval, long amountMinor, string currency, string? reason, string actor, CancellationToken ct)
    {
        RequireReason(reason);
        var addon = await _catalog.GetAddonByCodeAsync(code, ct) ?? throw BillingException.NotFound("Add-on not found.");
        if (addon.Kind == "one_time_credit" && interval != BillingInterval.OneTime) throw BillingException.BadRequest("One-time add-ons use interval one_time.");
        if (addon.Kind == "recurring" && interval is not (BillingInterval.Month or BillingInterval.Year)) throw BillingException.BadRequest("Recurring add-ons use month or year.");
        if (amountMinor < 0) throw BillingException.BadRequest("The amount cannot be negative.");
        currency = NexaApi.Billing.Domain.BillingCurrency.Require(currency);
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction(System.Data.IsolationLevel.Serializable);
        var version = await c.ExecuteScalarAsync<int>(new CommandDefinition("SELECT ISNULL(MAX(version), 0) + 1 FROM addon_prices WHERE addon_id = @Id",
            new { addon.Id }, tx, cancellationToken: ct));
        var now = _clock.GetUtcNow();
        await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE addon_prices SET is_active = 0, effective_to = @Now WHERE addon_id = @Id AND billing_interval = @Interval AND currency = @Currency AND is_active = 1",
            new { addon.Id, Interval = interval, Currency = currency, Now = now }, tx, cancellationToken: ct));
        var id = Guid.NewGuid();
        var lookup = $"{addon.Code}_{interval}_{currency.ToLowerInvariant()}_v{version}";
        await c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO addon_prices (id, addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key, effective_from, created_at)
            VALUES (@PriceId, @Id, @Version, @Interval, @Currency, @Amount, 1, @Lookup, @Now, SYSUTCDATETIME())",
            new { PriceId = id, addon.Id, Version = version, Interval = interval, Currency = currency, Amount = amountMinor, Lookup = lookup, Now = now },
            tx, cancellationToken: ct));
        tx.Commit();
        await _orgs.AddAuditAsync(null, "billing.addon_price_added", "addon_price", id, actor,
            new { product = addon.ProductKey, addon = addon.Code, version, interval, currency, amountMinor, lookupKey = lookup, reason }, ct);
        return new { id, version, interval, currency, amountMinor, lookupKey = lookup, stripePriceId = (string?)null };
    }

    public async Task<object> SetAddonEntitlementsAsync(string code, Dictionary<string, JsonElement> entitlements, string? reason, string actor, CancellationToken ct)
    {
        RequireReason(reason);
        var addon = await _catalog.GetAddonByCodeAsync(code, ct) ?? throw BillingException.NotFound("Add-on not found.");
        if (addon.Kind != "recurring") throw BillingException.BadRequest("Only recurring add-ons extend entitlements.");
        var values = await _admin.ValidateEntitlementsAsync(addon.ProductKey, entitlements.ToDictionary(kv => kv.Key, kv => kv.Value.GetRawText()), ct);
        if (values.Count == 0) throw BillingException.BadRequest("A recurring add-on must extend at least one entitlement.");
        var before = await _catalog.GetAddonEntitlementsAsync(new[] { addon.Id }, ct);
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction();
        await c.ExecuteAsync(new CommandDefinition("DELETE FROM addon_entitlements WHERE addon_id = @Id", new { addon.Id }, tx, cancellationToken: ct));
        foreach (var (key, json) in values)
            await c.ExecuteAsync(new CommandDefinition("INSERT INTO addon_entitlements (addon_id, feature_key, value_json) VALUES (@Id, @Key, @Json)",
                new { addon.Id, Key = key, Json = json }, tx, cancellationToken: ct));
        tx.Commit();
        EntitlementService.InvalidateAll();
        await _orgs.AddAuditAsync(null, "billing.addon_entitlements_replaced", "addon", addon.Id, actor, new
        {
            product = addon.ProductKey, addon = addon.Code, before = before.ToDictionary(b => b.FeatureKey, b => b.ValueJson), after = values, reason,
        }, ct);
        return values;
    }

    // ================================================================== custom agreements
    public async Task<object> CreateCustomAgreementAsync(Guid orgId, CustomSubscriptionRequest request, IReadOnlyDictionary<string, int>? addons, string? billingEmail,
        string actor, CancellationToken ct)
    {
        var created = JsonSerializer.SerializeToElement(await _admin.CreateCustomSubscriptionAsync(orgId, request, actor, ct));
        var planKey = created.GetProperty("planKey").GetString()!;
        object? checkout = null;
        var addonResults = new List<object>();
        if (request.BillingMode == "checkout")
        {
            var session = await _account.StartCustomAgreementCheckoutAsync(orgId, request.ProductCode.ToLowerInvariant(), planKey, actor, billingEmail, ct);
            checkout = new { session.CheckoutId, url = session.Url, note = "Access is activated only after Stripe confirms the payment. Nexa does not e-mail this link." };
        }
        if (addons is { Count: > 0 })
        {
            if (request.BillingMode != "manual")
                addonResults.Add(new { status = "deferred", message = "Add-ons for Stripe-billed agreements are assigned after the subscription is active." });
            else
                foreach (var (code, qty) in addons.Where(a => a.Value > 0))
                    addonResults.Add(new
                    {
                        code, quantity = qty,
                        result = await _account.SetRecurringAddonAsync(orgId, actor, request.ProductCode.ToLowerInvariant(), code, qty, true, $"agreement-{planKey}-{code}", ct),
                    });
        }
        return new { agreement = created, checkout, addons = addonResults };
    }

    public async Task<object> CustomAgreementLinkAsync(Guid orgId, string product, string planKey, string? billingEmail, string actor, CancellationToken ct)
    {
        var session = await _account.StartCustomAgreementCheckoutAsync(orgId, product.ToLowerInvariant(), planKey, actor, billingEmail, ct);
        await _orgs.AddAuditAsync(orgId, "billing.custom_agreement_link_created", "plan", null, actor, new { product, planKey, session.CheckoutId }, ct);
        return new { session.CheckoutId, url = session.Url };
    }

    // ================================================================== AI pricing
    public async Task<object> ModelPricingAsync(CancellationToken ct)
    {
        var rows = await _catalog.ListModelPricingAsync(ct);
        var now = _clock.GetUtcNow();
        var deployments = _options.Ai.Deployments.Select(d =>
        {
            var active = rows.Where(r => r.Provider == d.Provider && r.Model == d.Model && (r.Deployment is null || r.Deployment == d.Deployment)
                                         && r.EffectiveFrom <= now && (r.EffectiveTo is null || r.EffectiveTo > now))
                .OrderBy(r => r.Deployment == d.Deployment ? 0 : 1).ThenByDescending(r => r.EffectiveFrom).FirstOrDefault();
            return new
            {
                d.Provider, d.Deployment, d.Model, d.ModelVersion, d.Region, d.DeploymentType, d.Notes,
                pricingId = active?.Id, pricingSource = active is null ? null : active.Deployment is null ? "model" : "deployment",
                missingPricing = active is null,
            };
        }).ToList();
        return new
        {
            pricing = rows.Select(r => new
            {
                r.Id, r.Provider, r.Model, r.Deployment, r.Currency, r.InputPricePerMillion, r.OutputPricePerMillion, r.CachedInputPricePerMillion, r.InputWeight,
                r.OutputWeight, r.CachedInputWeight, r.EffectiveFrom, r.EffectiveTo, r.Notes,
                isActive = r.EffectiveFrom <= now && (r.EffectiveTo is null || r.EffectiveTo > now),
                version = rows.Count(x => x.Provider == r.Provider && x.Model == r.Model && x.Deployment == r.Deployment && x.EffectiveFrom <= r.EffectiveFrom),
            }),
            deployments,
            requireModelPricing = _options.Ai.RequireModelPricing,
            inputTokensIncludeCached = _options.Ai.InputTokensIncludeCached,
        };
    }

    public async Task<object> DeactivateModelPricingAsync(Guid id, string? reason, string actor, CancellationToken ct)
    {
        RequireReason(reason);
        var row = (await _catalog.ListModelPricingAsync(ct)).FirstOrDefault(r => r.Id == id) ?? throw BillingException.NotFound("Pricing version not found.");
        var now = _clock.GetUtcNow();
        if (row.EffectiveTo is not null && row.EffectiveTo <= now) throw BillingException.Conflict("This pricing version is already inactive.", "already_inactive");
        using (var c = _db.CreateConnection())
            await c.ExecuteAsync(new CommandDefinition("UPDATE ai_model_pricing SET effective_to = @Now WHERE id = @Id AND (effective_to IS NULL OR effective_to > @Now)",
                new { Id = id, Now = now }, cancellationToken: ct));
        await _orgs.AddAuditAsync(null, "billing.ai_pricing_deactivated", "ai_model_pricing", id, actor,
            new { row.Provider, row.Model, row.Deployment, before = new { row.EffectiveTo }, after = new { effectiveTo = now }, reason }, ct);
        return new { id, effectiveTo = now, note = "Historical usage keeps the pricing version it was rated with. New usage of this model needs an active version." };
    }

    /// <summary>Uses the same pricing lookup and TokenNormalizer as metering, so estimates cannot diverge from billing.</summary>
    public async Task<object> EstimateCostAsync(CostEstimateRequest req, CancellationToken ct)
    {
        if (req.InputTokens < 0 || req.OutputTokens < 0 || req.CachedInputTokens < 0 || req.Operations is < 1 or > 10_000_000)
            throw BillingException.BadRequest("Token counts must be ≥ 0 and operations between 1 and 10,000,000.");
        if (_options.Ai.InputTokensIncludeCached && req.CachedInputTokens > req.InputTokens)
            throw BillingException.BadRequest("Cached input tokens are part of the input tokens and cannot exceed them.");
        var row = await _catalog.GetModelPricingAsync(req.Provider.Trim().ToLowerInvariant(), req.Model.Trim(), Blank(req.Deployment), _clock.GetUtcNow(), ct)
                  ?? throw new BillingException(422, "model_pricing_missing", $"No active pricing for {req.Provider}/{req.Model}.");
        var pricing = new ModelPricing(row.Id, row.Provider, row.Model, row.Currency, row.InputPricePerMillion, row.OutputPricePerMillion, row.CachedInputPricePerMillion,
            row.InputWeight, row.OutputWeight, row.CachedInputWeight);
        var one = TokenNormalizer.Normalize(new AiTokenUsage(req.InputTokens, req.OutputTokens, req.CachedInputTokens, null), pricing, _options.Ai.InputTokensIncludeCached);
        var billable = one.BillableTokens * (long)req.Operations;
        var cost = one.EstimatedCost * req.Operations;
        object? plan = null;
        if (!string.IsNullOrWhiteSpace(req.PlanKey))
        {
            var p = await _catalog.GetPlanByKeyAsync(req.PlanKey, ct) ?? throw BillingException.NotFound("Plan not found.");
            var values = await _catalog.GetPlanValuesAsync(p.Id, ct);
            values.TryGetValue(FeatureKeys.Full(p.ProductKey ?? "", FeatureKeys.AiTokensMonthly), out var tokensJson);
            values.TryGetValue(FeatureKeys.Full(p.ProductKey ?? "", FeatureKeys.AiBudgetMonthly), out var budgetJson);
            var tokens = tokensJson is null ? (EntitlementValue?)null : EntitlementValue.Parse(tokensJson);
            var budget = budgetJson is null ? (EntitlementValue?)null : EntitlementValue.Parse(budgetJson);
            plan = new
            {
                planKey = p.Key, planName = p.Name,
                monthlyTokens = tokens?.IsUnlimited == true ? null : tokens?.Limit, tokensUnlimited = tokens?.IsUnlimited == true,
                monthlyBudgetUsd = budget?.IsUnlimited == true ? null : budget?.Limit, budgetUnlimited = budget?.IsUnlimited == true,
                tokenAllowanceShare = tokens is { IsUnlimited: false, Limit: > 0 } t ? Math.Round(billable / t.Limit!.Value, 6) : (decimal?)null,
                budgetShare = budget is { IsUnlimited: false, Limit: > 0 } b ? Math.Round(cost / b.Limit!.Value, 6) : (decimal?)null,
            };
        }
        return new
        {
            pricing = new { row.Id, row.Provider, row.Model, row.Deployment, row.Currency, row.InputPricePerMillion, row.OutputPricePerMillion, row.CachedInputPricePerMillion,
                row.InputWeight, row.OutputWeight, row.CachedInputWeight, row.EffectiveFrom },
            perOperation = new { billableTokens = one.BillableTokens, estimatedCost = one.EstimatedCost },
            operations = req.Operations, billableTokens = billable, estimatedCost = cost, currency = one.Currency, plan,
            inputTokensIncludeCached = _options.Ai.InputTokensIncludeCached,
        };
    }

    // ================================================================== invoices
    public async Task<object> InvoiceAsync(Guid id, CancellationToken ct)
    {
        var row = await _queries.InvoiceAsync(id, ct) ?? throw BillingException.NotFound("Invoice not found.");
        string stripeId = row.stripeInvoiceId;
        object? stripe = null;
        string? stripeError = null;
        try
        {
            var inv = await _stripe.GetInvoiceAsync(stripeId, ct);
            stripe = new
            {
                subtotalMinor = inv.Subtotal, totalMinor = inv.Total, amountRemainingMinor = inv.AmountRemaining, amountPaidMinor = inv.AmountPaid,
                discountsMinor = inv.TotalDiscountAmounts?.Sum(d => d.Amount) ?? 0,
                taxMinor = inv.TotalTaxes?.Sum(t => t.Amount) ?? 0,
                billingReason = inv.BillingReason, attemptCount = inv.AttemptCount, dueDate = inv.DueDate,
                paidAt = inv.StatusTransitions?.PaidAt, finalizedAt = inv.StatusTransitions?.FinalizedAt, voidedAt = inv.StatusTransitions?.VoidedAt,
                lines = inv.Lines?.Data?.Select(l => new
                {
                    l.Id, l.Description, amountMinor = l.Amount, l.Currency, quantity = l.Quantity,
                    periodStart = l.Period?.Start, periodEnd = l.Period?.End,
                }),
            };
        }
        catch (Exception ex) when (ex is global::Stripe.StripeException or InvalidOperationException)
        {
            stripeError = "Stripe details are unavailable for this invoice.";
            _logger.LogWarning("Could not load Stripe invoice {InvoiceId}: {Message}", stripeId, ex.Message);
        }
        return new { invoice = row, stripe, stripeError, events = await _queries.InvoiceEventsAsync(stripeId, ct) };
    }

    // ================================================================== Stripe events
    public async Task<object> WebhookEventAsync(string stripeEventId, CancellationToken ct)
    {
        var (row, payload) = await _queries.WebhookEventAsync(stripeEventId, ct);
        if (row is null) throw BillingException.NotFound("Event not found.");
        return new { @event = row, payloadPreview = SanitizePayload(payload), lastError = SanitizeError((string?)row.lastError) };
    }

    private static readonly HashSet<string> SafeObjectFields = new(StringComparer.Ordinal)
    {
        "id", "object", "status", "amount", "amount_due", "amount_paid", "amount_remaining", "amount_refunded", "amount_total", "currency", "customer", "subscription",
        "invoice", "billing_reason", "mode", "payment_status", "cancel_at_period_end", "current_period_start", "current_period_end", "created", "livemode",
        "number", "attempt_count", "collection_method", "paid", "refunded", "reason", "payment_intent",
    };

    /// <summary>Whitelist preview: event envelope + safe scalar fields of data.object + nexa_* metadata. Names, e-mails, addresses and card data are dropped.</summary>
    public static object? SanitizePayload(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return null;
        try
        {
            var root = JsonNode.Parse(payload) as JsonObject;
            if (root is null) return null;
            var obj = root["data"]?["object"] as JsonObject;
            var safe = new JsonObject();
            if (obj is not null)
            {
                foreach (var (key, value) in obj)
                {
                    if (!SafeObjectFields.Contains(key)) continue;
                    if (value is JsonValue) safe[key] = value.DeepClone();
                    else if (value is JsonObject nested && nested["id"] is JsonValue nestedId) safe[key] = nestedId.DeepClone();
                }
                if (obj["metadata"] is JsonObject meta)
                {
                    var m = new JsonObject();
                    foreach (var (k, v) in meta) if (k.StartsWith("nexa_", StringComparison.Ordinal) && v is JsonValue) m[k] = v.DeepClone();
                    if (m.Count > 0) safe["metadata"] = m;
                }
            }
            return new JsonObject
            {
                ["id"] = root["id"]?.DeepClone(), ["type"] = root["type"]?.DeepClone(), ["api_version"] = root["api_version"]?.DeepClone(),
                ["created"] = root["created"]?.DeepClone(), ["livemode"] = root["livemode"]?.DeepClone(), ["data_object"] = safe,
                ["redacted"] = "Only whitelisted fields are shown. Customer names, e-mails, addresses and payment method details are never displayed.",
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static readonly Regex SecretLike = new(@"(sk|rk|pk|whsec)_(test|live)?_?[A-Za-z0-9]{6,}|[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.Compiled);

    public static string? SanitizeError(string? error) => error is null ? null : SecretLike.Replace(error.Length > 1000 ? error[..1000] : error, "[redacted]");

    // ================================================================== settings
    public async Task<object> SettingsAsync(CancellationToken ct)
    {
        var key = _options.Stripe.SecretKey;
        if (string.IsNullOrWhiteSpace(key)) key = _configuration["Stripe:SecretKey"];
        var mode = string.IsNullOrWhiteSpace(key) ? "not_configured" : key.Contains("_live_", StringComparison.Ordinal) ? "live" : key.Contains("_test_", StringComparison.Ordinal) ? "test" : "unknown";
        var webhookSecret = _options.Stripe.WebhookSecret;
        if (string.IsNullOrWhiteSpace(webhookSecret)) webhookSecret = _configuration["Stripe:WebhookSecret"];
        var plans = await _queries.PlanSummariesAsync(null, false, ct);
        var products = await _queries.ProductSummariesAsync(ct);
        return new
        {
            currency = "USD",
            gracePeriodDays = _options.GracePeriodDays,
            purchasedCreditValidityMonths = _options.PurchasedCreditValidityMonths,
            usageRenewal = "monthly (allowances renew every month from the subscription anchor, also on annual plans)",
            usageWarningRatio = _options.Console.UsageWarningRatio,
            trials = new
            {
                enabled = plans.Any(p => (bool)p.isPublic && (int)p.trialDays > 0),
                plansWithTrial = plans.Where(p => (int)p.trialDays > 0).Select(p => new { key = (string)p.key, trialDays = (int)p.trialDays }),
                note = "Trials stay disabled until trial length, quotas and activation policy are approved (proposal: 14 days of Professional with restricted consumption).",
            },
            stripe = new
            {
                mode,
                allowLiveMode = _options.Stripe.AllowLiveMode,
                sdkApiVersion = global::Stripe.StripeConfiguration.ApiVersion,
                webhookSecretConfigured = !string.IsNullOrWhiteSpace(webhookSecret),
                webhookEndpointApiVersion = _options.Console.WebhookEndpointApiVersion,
                webhookDeliveryVerified = _options.Console.WebhookDeliveryVerified,
                portalConfigured = !string.IsNullOrWhiteSpace(_options.Stripe.PortalConfigurationId) ? "custom_configuration" : "not_configured_portal_disabled",
                checkoutSuccessUrlConfigured = !string.IsNullOrWhiteSpace(_options.Stripe.CheckoutSuccessUrl)
                    || (_options.Stripe.Products.Count > 0 && _options.Stripe.Products.Values.All(r => !string.IsNullOrWhiteSpace(r.CheckoutSuccessUrl))),
                upgradeProrationBehavior = _options.Stripe.UpgradeProrationBehavior,
                adaptivePricing = "unknown — Stripe account setting (Dashboard → Settings → Payments → Adaptive Pricing). Recommended: disabled for USD pricing.",
                unsyncedPrices = products.Sum(p => (int)p.unsyncedPrices),
            },
            ai = new { _options.Ai.RequireModelPricing, _options.Ai.InputTokensIncludeCached, deployments = _options.Ai.Deployments.Count },
            maintenance = new { _options.Maintenance.Enabled, _options.Maintenance.IntervalSeconds },
            policies = new
            {
                recurringAddonsPublished = false,
                enterpriseAgreements = "private (custom agreements only)",
                legacyMigration = "manual only — no automatic migration of legacy subscriptions",
            },
            editable = false,
            howToChange = "These values come from Nexa-Api configuration (appsettings / App Service settings / Key Vault, section Billing). "
                          + "Changing them requires a configuration change and an app restart; the console never edits Stripe account-wide settings.",
        };
    }

    // ================================================================== maintenance
    public async Task<int> SnapshotMrrIfDueAsync(CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);
        if (await _queries.HasMrrSnapshotAsync(today, ct)) return 0;
        return await _queries.WriteMrrSnapshotAsync(today, await _queries.RecurringLinesAsync(null, null, null, ct), ct);
    }

    private static void RequireReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3) throw BillingException.BadRequest("A reason is required for audited changes.", "reason_required");
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
