using Dapper;
using NexaApi.Data;

namespace NexaApi.Billing.Data;

/// <summary>Products, plans, versioned prices, features, plan entitlements and add-ons.</summary>
public class BillingCatalogRepository
{
    private readonly IDbConnectionFactory _db;

    public BillingCatalogRepository(IDbConnectionFactory db) => _db = db;

    private const string PlanColumns = @"p.id AS Id, p.[key] AS [Key], p.name AS Name, p.description AS Description, p.product_key AS ProductKey,
        p.is_active AS IsActive, p.is_public AS IsPublic, p.is_custom AS IsCustom, p.custom_org_id AS CustomOrgId,
        p.tier_rank AS TierRank, p.trial_days AS TrialDays, p.stripe_product_id AS StripeProductId";

    private const string PriceColumns = @"pp.id AS Id, pp.plan_id AS PlanId, pp.version AS Version, pp.billing_interval AS BillingInterval,
        pp.currency AS Currency, pp.unit_amount_minor AS UnitAmountMinor, pp.is_active AS IsActive, pp.is_public AS IsPublic,
        pp.stripe_price_id AS StripePriceId, pp.lookup_key AS LookupKey, pp.effective_from AS EffectiveFrom, pp.effective_to AS EffectiveTo";

    private const string FeatureColumns = @"f.[key] AS [Key], f.product_key AS ProductKey, f.display_name AS DisplayName, f.description AS Description,
        f.category AS Category, f.value_type AS ValueType, f.unit AS Unit, f.reset_period AS ResetPeriod, f.rollout_status AS RolloutStatus,
        f.is_customer_visible AS IsCustomerVisible, f.sort_order AS SortOrder";

    private const string AddonColumns = @"a.id AS Id, a.code AS Code, a.product_key AS ProductKey, a.name AS Name, a.description AS Description,
        a.kind AS Kind, a.credit_type AS CreditType, a.credit_amount AS CreditAmount, a.cost_budget_usd AS CostBudgetUsd,
        a.validity_months AS ValidityMonths, a.requires_feature_key AS RequiresFeatureKey, a.is_active AS IsActive, a.is_public AS IsPublic,
        a.is_provisional AS IsProvisional, a.stripe_product_id AS StripeProductId";

    private const string AddonPriceColumns = @"ap.id AS Id, ap.addon_id AS AddonId, ap.version AS Version, ap.billing_interval AS BillingInterval,
        ap.currency AS Currency, ap.unit_amount_minor AS UnitAmountMinor, ap.is_active AS IsActive, ap.stripe_price_id AS StripePriceId,
        ap.lookup_key AS LookupKey";

    // ------------------------------------------------------------------ products
    public async Task<List<ProductRow>> ListProductsAsync(bool activeOnly, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<ProductRow>(new CommandDefinition(@"
            SELECT id AS Id, code AS Code, name AS Name, description AS Description, is_active AS IsActive,
                   stripe_product_id AS StripeProductId, metadata_json AS MetadataJson, created_at AS CreatedAt, updated_at AS UpdatedAt
            FROM products WHERE (@ActiveOnly = 0 OR is_active = 1) ORDER BY name", new { ActiveOnly = activeOnly }, cancellationToken: ct))).ToList();
    }

    public async Task<ProductRow?> GetProductAsync(string code, CancellationToken ct) =>
        (await ListProductsAsync(false, ct)).FirstOrDefault(p => string.Equals(p.Code, code, StringComparison.OrdinalIgnoreCase));

    public async Task<ProductRow> CreateProductAsync(string code, string name, string? description, string? metadataJson, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO products (id, code, name, description, is_active, metadata_json, created_at, updated_at)
            VALUES (NEWID(), @Code, @Name, @Description, 1, @MetadataJson, SYSUTCDATETIME(), SYSUTCDATETIME())",
            new { Code = code, Name = name, Description = description, MetadataJson = metadataJson }, cancellationToken: ct));
        return (await GetProductAsync(code, ct))!;
    }

    public async Task SetProductStripeIdAsync(Guid productId, string stripeProductId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition("UPDATE products SET stripe_product_id = @S, updated_at = SYSUTCDATETIME() WHERE id = @Id",
            new { Id = productId, S = stripeProductId }, cancellationToken: ct));
    }

    // ------------------------------------------------------------------ plans
    public async Task<List<PlanRow>> ListPlansAsync(string? productCode, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<PlanRow>(new CommandDefinition($@"
            SELECT {PlanColumns} FROM plans p
            WHERE (@Product IS NULL OR p.product_key = @Product)
            ORDER BY p.product_key, p.tier_rank, p.[key]", new { Product = productCode }, cancellationToken: ct))).ToList();
    }

    public async Task<PlanRow?> GetPlanAsync(Guid planId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<PlanRow>(new CommandDefinition($"SELECT {PlanColumns} FROM plans p WHERE p.id = @Id",
            new { Id = planId }, cancellationToken: ct));
    }

    public async Task<PlanRow?> GetPlanByKeyAsync(string key, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<PlanRow>(new CommandDefinition($"SELECT {PlanColumns} FROM plans p WHERE p.[key] = @Key",
            new { Key = key }, cancellationToken: ct));
    }

    public async Task<Guid> CreatePlanAsync(string productCode, string key, string name, string? description, bool isPublic, bool isCustom,
        Guid? customOrgId, int tierRank, int trialDays, long referenceMonthlyMinor, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        using var c = _db.CreateConnection();
        // interval / price_cents are legacy columns kept for the existing plan readers (monthly reference).
        await c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO plans (id, [key], name, interval, currency, price_cents, trial_days, is_active, created_at,
                               product_key, description, is_public, is_custom, custom_org_id, tier_rank, updated_at)
            VALUES (@Id, @Key, @Name, 'month', 'USD', @Price, @TrialDays, 1, SYSUTCDATETIME(),
                    @Product, @Description, @IsPublic, @IsCustom, @CustomOrgId, @TierRank, SYSUTCDATETIME())",
            new
            {
                Id = id, Key = key, Name = name, Price = (int)Math.Min(int.MaxValue, referenceMonthlyMinor), TrialDays = trialDays,
                Product = productCode, Description = description, IsPublic = isPublic, IsCustom = isCustom, CustomOrgId = customOrgId, TierRank = tierRank
            }, cancellationToken: ct));
        return id;
    }

    public async Task UpdatePlanAsync(Guid planId, string? name, string? description, bool? isActive, bool? isPublic, int? tierRank, int? trialDays, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE plans SET name = COALESCE(@Name, name), description = COALESCE(@Description, description),
                is_active = COALESCE(@IsActive, is_active), is_public = COALESCE(@IsPublic, is_public),
                tier_rank = COALESCE(@TierRank, tier_rank), trial_days = COALESCE(@TrialDays, trial_days), updated_at = SYSUTCDATETIME()
            WHERE id = @Id",
            new { Id = planId, Name = name, Description = description, IsActive = isActive, IsPublic = isPublic, TierRank = tierRank, TrialDays = trialDays },
            cancellationToken: ct));
    }

    public async Task SetPlanStripeProductIdAsync(Guid planId, string stripeProductId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition("UPDATE plans SET stripe_product_id = @S, updated_at = SYSUTCDATETIME() WHERE id = @Id",
            new { Id = planId, S = stripeProductId }, cancellationToken: ct));
    }

    // ------------------------------------------------------------------ plan prices
    public async Task<List<PlanPriceRow>> ListPlanPricesAsync(IEnumerable<Guid> planIds, CancellationToken ct)
    {
        var ids = planIds.Distinct().ToArray();
        if (ids.Length == 0) return new();
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<PlanPriceRow>(new CommandDefinition($@"
            SELECT {PriceColumns} FROM plan_prices pp WHERE pp.plan_id IN @Ids
            ORDER BY pp.plan_id, pp.billing_interval, pp.version DESC", new { Ids = ids }, cancellationToken: ct))).ToList();
    }

    public async Task<PlanPriceRow?> GetPlanPriceAsync(Guid priceId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<PlanPriceRow>(new CommandDefinition($"SELECT {PriceColumns} FROM plan_prices pp WHERE pp.id = @Id",
            new { Id = priceId }, cancellationToken: ct));
    }

    public async Task<PlanPriceRow?> GetPlanPriceByStripeIdAsync(string stripePriceId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<PlanPriceRow>(new CommandDefinition($"SELECT {PriceColumns} FROM plan_prices pp WHERE pp.stripe_price_id = @S",
            new { S = stripePriceId }, cancellationToken: ct));
    }

    /// <summary>Latest active price version for a plan, interval and currency that is in effect now.</summary>
    public async Task<PlanPriceRow?> GetCurrentPlanPriceAsync(Guid planId, string interval, string currency, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<PlanPriceRow>(new CommandDefinition($@"
            SELECT TOP 1 {PriceColumns} FROM plan_prices pp
            WHERE pp.plan_id = @PlanId AND pp.billing_interval = @Interval AND pp.currency = @Currency AND pp.is_active = 1
              AND pp.effective_from <= SYSUTCDATETIME() AND (pp.effective_to IS NULL OR pp.effective_to > SYSUTCDATETIME())
            ORDER BY pp.version DESC", new { PlanId = planId, Interval = interval, Currency = currency }, cancellationToken: ct));
    }

    /// <summary>
    /// Adds a new immutable price version. The previous active version of the same interval/currency stops being offered
    /// (effective_to = now) but stays attached to the subscriptions that already use it.
    /// </summary>
    public async Task<PlanPriceRow> CreatePlanPriceVersionAsync(Guid planId, string planKey, string interval, string currency, long amountMinor,
        bool isPublic, string? stripePriceId, CancellationToken ct)
    {
        currency = NexaApi.Billing.Domain.BillingCurrency.Require(currency);
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction(System.Data.IsolationLevel.Serializable);
        var version = await c.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT ISNULL(MAX(version), 0) + 1 FROM plan_prices WITH (UPDLOCK, HOLDLOCK) WHERE plan_id = @PlanId AND billing_interval = @Interval AND currency = @Currency",
            new { PlanId = planId, Interval = interval, Currency = currency }, tx, cancellationToken: ct));
        await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE plan_prices SET effective_to = SYSUTCDATETIME()
            WHERE plan_id = @PlanId AND billing_interval = @Interval AND currency = @Currency AND effective_to IS NULL",
            new { PlanId = planId, Interval = interval, Currency = currency }, tx, cancellationToken: ct));
        var id = Guid.NewGuid();
        await c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO plan_prices (id, plan_id, version, billing_interval, currency, unit_amount_minor, is_active, is_public, stripe_price_id, lookup_key, effective_from, created_at)
            VALUES (@Id, @PlanId, @Version, @Interval, @Currency, @Amount, 1, @IsPublic, @Stripe, @Lookup, SYSUTCDATETIME(), SYSUTCDATETIME())",
            new
            {
                Id = id, PlanId = planId, Version = version, Interval = interval, Currency = currency, Amount = amountMinor, IsPublic = isPublic,
                Stripe = stripePriceId, Lookup = $"{planKey}_{interval}_{currency.ToLowerInvariant()}_v{version}"
            }, tx, cancellationToken: ct));
        tx.Commit();
        return (await GetPlanPriceAsync(id, ct))!;
    }

    public async Task SetPlanPriceStripeIdAsync(Guid priceId, string stripePriceId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition("UPDATE plan_prices SET stripe_price_id = @S WHERE id = @Id AND (stripe_price_id IS NULL OR stripe_price_id = @S)",
            new { Id = priceId, S = stripePriceId }, cancellationToken: ct));
    }

    // ------------------------------------------------------------------ features & plan entitlements
    public async Task<List<FeatureRow>> ListFeaturesAsync(string productCode, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<FeatureRow>(new CommandDefinition($@"
            SELECT {FeatureColumns} FROM features f
            WHERE f.product_key = @Product OR (f.product_key IS NULL AND f.[key] LIKE @Prefix)
            ORDER BY f.sort_order, f.[key]", new { Product = productCode, Prefix = productCode + ".%" }, cancellationToken: ct))).ToList();
    }

    public async Task<FeatureRow?> GetFeatureAsync(string key, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<FeatureRow>(new CommandDefinition($"SELECT {FeatureColumns} FROM features f WHERE f.[key] = @Key",
            new { Key = key }, cancellationToken: ct));
    }

    public async Task UpdateFeatureAsync(string key, string? rolloutStatus, bool? isCustomerVisible, string? displayName, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE features SET rollout_status = COALESCE(@Rollout, rollout_status), is_customer_visible = COALESCE(@Visible, is_customer_visible),
                display_name = COALESCE(@Display, display_name), updated_at = SYSUTCDATETIME()
            WHERE [key] = @Key", new { Key = key, Rollout = rolloutStatus, Visible = isCustomerVisible, Display = displayName }, cancellationToken: ct));
    }

    public async Task<Dictionary<string, string>> GetPlanValuesAsync(Guid planId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        var rows = await c.QueryAsync<(string FeatureKey, string ValueJson)>(new CommandDefinition(
            "SELECT feature_key, value_json FROM plan_features WHERE plan_id = @Id", new { Id = planId }, cancellationToken: ct));
        return rows.ToDictionary(r => r.FeatureKey, r => r.ValueJson, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<List<(Guid PlanId, string FeatureKey, string ValueJson)>> GetPlanValuesForPlansAsync(IEnumerable<Guid> planIds, CancellationToken ct)
    {
        var ids = planIds.Distinct().ToArray();
        if (ids.Length == 0) return new();
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<(Guid, string, string)>(new CommandDefinition(
            "SELECT plan_id, feature_key, value_json FROM plan_features WHERE plan_id IN @Ids", new { Ids = ids }, cancellationToken: ct))).ToList();
    }

    public async Task ReplacePlanEntitlementsAsync(Guid planId, IReadOnlyDictionary<string, string> values, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction();
        await c.ExecuteAsync(new CommandDefinition("DELETE FROM plan_features WHERE plan_id = @Id", new { Id = planId }, tx, cancellationToken: ct));
        foreach (var (key, json) in values)
            await c.ExecuteAsync(new CommandDefinition("INSERT INTO plan_features (plan_id, feature_key, value_json) VALUES (@Id, @Key, @Json)",
                new { Id = planId, Key = key, Json = json }, tx, cancellationToken: ct));
        tx.Commit();
    }

    // ------------------------------------------------------------------ add-ons
    public async Task<List<AddonRow>> ListAddonsAsync(string? productCode, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<AddonRow>(new CommandDefinition($@"
            SELECT {AddonColumns} FROM addons a WHERE (@Product IS NULL OR a.product_key = @Product) ORDER BY a.product_key, a.sort_order",
            new { Product = productCode }, cancellationToken: ct))).ToList();
    }

    public async Task<AddonRow?> GetAddonAsync(Guid id, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<AddonRow>(new CommandDefinition($"SELECT {AddonColumns} FROM addons a WHERE a.id = @Id",
            new { Id = id }, cancellationToken: ct));
    }

    public async Task<AddonRow?> GetAddonByCodeAsync(string code, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<AddonRow>(new CommandDefinition($"SELECT {AddonColumns} FROM addons a WHERE a.code = @Code",
            new { Code = code }, cancellationToken: ct));
    }

    public async Task<List<AddonPriceRow>> ListAddonPricesAsync(IEnumerable<Guid> addonIds, CancellationToken ct)
    {
        var ids = addonIds.Distinct().ToArray();
        if (ids.Length == 0) return new();
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<AddonPriceRow>(new CommandDefinition($@"
            SELECT {AddonPriceColumns} FROM addon_prices ap
            WHERE ap.addon_id IN @Ids AND ap.is_active = 1 AND ap.effective_from <= SYSUTCDATETIME()
              AND (ap.effective_to IS NULL OR ap.effective_to > SYSUTCDATETIME())
            ORDER BY ap.addon_id, ap.version DESC", new { Ids = ids }, cancellationToken: ct))).ToList();
    }

    public async Task<AddonPriceRow?> GetAddonPriceAsync(Guid id, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<AddonPriceRow>(new CommandDefinition($"SELECT {AddonPriceColumns} FROM addon_prices ap WHERE ap.id = @Id",
            new { Id = id }, cancellationToken: ct));
    }

    public async Task<AddonPriceRow?> GetAddonPriceByStripeIdAsync(string stripePriceId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<AddonPriceRow>(new CommandDefinition($"SELECT {AddonPriceColumns} FROM addon_prices ap WHERE ap.stripe_price_id = @S",
            new { S = stripePriceId }, cancellationToken: ct));
    }

    public async Task SetAddonPriceStripeIdAsync(Guid priceId, string stripePriceId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition("UPDATE addon_prices SET stripe_price_id = @S WHERE id = @Id AND (stripe_price_id IS NULL OR stripe_price_id = @S)",
            new { Id = priceId, S = stripePriceId }, cancellationToken: ct));
    }

    public async Task SetAddonStripeProductIdAsync(Guid addonId, string stripeProductId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition("UPDATE addons SET stripe_product_id = @S, updated_at = SYSUTCDATETIME() WHERE id = @Id",
            new { Id = addonId, S = stripeProductId }, cancellationToken: ct));
    }

    public async Task<List<AddonEntitlementRow>> GetAddonEntitlementsAsync(IEnumerable<Guid> addonIds, CancellationToken ct)
    {
        var ids = addonIds.Distinct().ToArray();
        if (ids.Length == 0) return new();
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<AddonEntitlementRow>(new CommandDefinition(
            "SELECT addon_id AS AddonId, feature_key AS FeatureKey, value_json AS ValueJson FROM addon_entitlements WHERE addon_id IN @Ids",
            new { Ids = ids }, cancellationToken: ct))).ToList();
    }

    // ------------------------------------------------------------------ AI model pricing
    public async Task<List<ModelPricingRow>> ListModelPricingAsync(CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<ModelPricingRow>(new CommandDefinition(ModelPricingSelect + " ORDER BY provider, model, effective_from DESC",
            cancellationToken: ct))).ToList();
    }

    /// <summary>Pricing version in effect at the given instant (deployment-specific first, then model-wide).</summary>
    public async Task<ModelPricingRow?> GetModelPricingAsync(string provider, string model, string? deployment, DateTimeOffset at, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync<ModelPricingRow>(new CommandDefinition(ModelPricingSelect + @"
            WHERE provider = @Provider AND model = @Model AND (deployment IS NULL OR deployment = @Deployment)
              AND effective_from <= @At AND (effective_to IS NULL OR effective_to > @At)
            ORDER BY CASE WHEN deployment = @Deployment THEN 0 ELSE 1 END, effective_from DESC",
            new { Provider = provider, Model = model, Deployment = deployment, At = at }, cancellationToken: ct));
    }

    public async Task<Guid> AddModelPricingAsync(ModelPricingRow row, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction(System.Data.IsolationLevel.Serializable);
        // Close the previous open version of the same provider/model/deployment at the new effective date.
        await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE ai_model_pricing SET effective_to = @From
            WHERE provider = @Provider AND model = @Model AND ISNULL(deployment, '') = ISNULL(@Deployment, '')
              AND effective_to IS NULL AND effective_from < @From",
            new { row.Provider, row.Model, row.Deployment, From = row.EffectiveFrom }, tx, cancellationToken: ct));
        var id = Guid.NewGuid();
        await c.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO ai_model_pricing (id, provider, model, deployment, currency, input_price_per_million, output_price_per_million,
                cached_input_price_per_million, input_weight, output_weight, cached_input_weight, effective_from, effective_to, notes, created_at)
            VALUES (@Id, @Provider, @Model, @Deployment, @Currency, @InputPricePerMillion, @OutputPricePerMillion, @CachedInputPricePerMillion,
                @InputWeight, @OutputWeight, @CachedInputWeight, @EffectiveFrom, @EffectiveTo, @Notes, SYSUTCDATETIME())",
            new
            {
                Id = id, row.Provider, row.Model, row.Deployment, row.Currency, row.InputPricePerMillion, row.OutputPricePerMillion,
                row.CachedInputPricePerMillion, row.InputWeight, row.OutputWeight, row.CachedInputWeight, row.EffectiveFrom, row.EffectiveTo, row.Notes
            }, tx, cancellationToken: ct));
        tx.Commit();
        return id;
    }

    private const string ModelPricingSelect = @"
        SELECT id AS Id, provider AS Provider, model AS Model, deployment AS Deployment, currency AS Currency,
               input_price_per_million AS InputPricePerMillion, output_price_per_million AS OutputPricePerMillion,
               cached_input_price_per_million AS CachedInputPricePerMillion, input_weight AS InputWeight, output_weight AS OutputWeight,
               cached_input_weight AS CachedInputWeight, effective_from AS EffectiveFrom, effective_to AS EffectiveTo, notes AS Notes
        FROM ai_model_pricing";
}
