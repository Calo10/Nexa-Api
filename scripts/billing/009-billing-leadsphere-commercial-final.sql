-- =====================================================================================================================
-- 009 — LeadSphere commercial finalization (Phase 6.2). Additive and idempotent. dev only until approved.
--
-- * Approved capacity matrix: active monitors Professional 8, Business 20 (Starter 3 unchanged); weekly monitoring.
-- * New feature leadsphere.signals.interval_days.min (minimum days between paid monitor evaluations; 7 = weekly). Enterprise
--   agreements can override it (e.g. 1 = daily) through the existing negotiated overrides.
-- * New feature leadsphere.search.classic.monthly: classic web-search runs (SerpAPI / CSE) consume this allowance, separate from
--   AI Market Search (search.market.monthly). 0 on every plan and rollout 'planned' until the owner approves a classic allowance.
-- * Internal AI budgets sized so the advertised ACTUAL tokens are always deliverable even if every token is spent on gpt-5-mini
--   research (max observed $1.90 per 1M): Starter 9.50, Professional 38, Business 114. Trial 1.25 already covers 500k (0.95).
-- * Search packs: new price version (v2) $39 / $129 / $349; v1 is closed (effective_to) and kept for history. v1 had no Stripe price.
-- * AI Boost packs: explicit dedicated provider budget at $2.00 per 1M tokens (gpt-5-mini output price = the highest per-token
--   cost), so purchased tokens are always fundable: 5M $10, 15M $30, 50M $100, 100M $200.
--
-- Nothing is published. No subscription, purchase, credit grant, invoice or negotiated agreement is modified.
-- Plan values change only on the unpublished v1 plans and only from the exact previous value (re-running changes nothing).
--
-- Rollback (dev):
--   UPDATE plan_features SET value_json = N'{"limit":15}' / N'{"limit":50}' for monitors (Professional / Business);
--   UPDATE plan_features SET value_json = N'{"limit":8}' / 20 / 50 for leadsphere.ai.budget.monthly;
--   DELETE plan_features + features for leadsphere.signals.interval_days.min and leadsphere.search.classic.monthly;
--   UPDATE addon_prices SET is_active = 1, effective_to = NULL WHERE version = 1 (search packs); DELETE version 2 rows without purchases;
--   UPDATE addons SET cost_budget_usd = NULL WHERE code LIKE N'leadsphere_ai_boost_%'.
-- =====================================================================================================================
SET XACT_ABORT ON;
GO

-- 1) Features -------------------------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.signals.interval_days.min')
    INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order)
    VALUES (N'leadsphere.signals.interval_days.min', N'Monitoring frequency: minimum days between automatic checks of a signal monitor (7 = weekly)',
            N'leadsphere', N'Monitoring frequency (days)', N'prospecting', N'capacity', N'days', NULL, N'available', 1, 42);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.search.classic.monthly')
    INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order)
    VALUES (N'leadsphere.search.classic.monthly', N'Monthly classic web searches (external search providers), separate from AI market searches',
            N'leadsphere', N'Monthly classic web searches', N'prospecting', N'consumption', N'searches', N'month', N'planned', 1, 141);
GO

-- 2) Plan values -----------------------------------------------------------------------------------------------------
DECLARE @v TABLE (plan_key NVARCHAR(100), feature_key NVARCHAR(200), value_json NVARCHAR(100));
INSERT INTO @v VALUES
    (N'leadsphere_starter',      N'leadsphere.signals.interval_days.min', N'{"limit":7}'),
    (N'leadsphere_professional', N'leadsphere.signals.interval_days.min', N'{"limit":7}'),
    (N'leadsphere_business',     N'leadsphere.signals.interval_days.min', N'{"limit":7}'),
    (N'leadsphere_trial',        N'leadsphere.signals.interval_days.min', N'{"limit":7}'),
    (N'leadsphere_starter',      N'leadsphere.search.classic.monthly',    N'{"limit":0}'),
    (N'leadsphere_professional', N'leadsphere.search.classic.monthly',    N'{"limit":0}'),
    (N'leadsphere_business',     N'leadsphere.search.classic.monthly',    N'{"limit":0}'),
    (N'leadsphere_trial',        N'leadsphere.search.classic.monthly',    N'{"limit":0}');
INSERT INTO dbo.plan_features (plan_id, feature_key, value_json)
SELECT p.id, v.feature_key, v.value_json
FROM @v v JOIN dbo.plans p ON p.[key] = v.plan_key
WHERE NOT EXISTS (SELECT 1 FROM dbo.plan_features pf WHERE pf.plan_id = p.id AND pf.feature_key = v.feature_key);

DECLARE @c TABLE (plan_key NVARCHAR(100), feature_key NVARCHAR(200), old_json NVARCHAR(100), new_json NVARCHAR(100));
INSERT INTO @c VALUES
    (N'leadsphere_professional', N'leadsphere.monitors.active.max', N'{"limit":15}', N'{"limit":8}'),
    (N'leadsphere_business',     N'leadsphere.monitors.active.max', N'{"limit":50}', N'{"limit":20}'),
    (N'leadsphere_starter',      N'leadsphere.ai.budget.monthly',   N'{"limit":8}',  N'{"limit":9.5}'),
    (N'leadsphere_professional', N'leadsphere.ai.budget.monthly',   N'{"limit":20}', N'{"limit":38}'),
    (N'leadsphere_business',     N'leadsphere.ai.budget.monthly',   N'{"limit":50}', N'{"limit":114}');
UPDATE pf SET value_json = c.new_json
FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id
JOIN @c c ON c.plan_key = p.[key] AND c.feature_key = pf.feature_key AND pf.value_json = c.old_json
WHERE p.is_public = 0;
GO

-- 3) Search packs: price version 2 ------------------------------------------------------------------------------------
DECLARE @p TABLE (code NVARCHAR(100), amount INT);
INSERT INTO @p VALUES (N'leadsphere_searches_25', 3900), (N'leadsphere_searches_100', 12900), (N'leadsphere_searches_300', 34900);
DECLARE @now DATETIMEOFFSET = SYSUTCDATETIME();
UPDATE ap SET is_active = 0, effective_to = @now
FROM dbo.addon_prices ap JOIN dbo.addons a ON a.id = ap.addon_id JOIN @p p ON p.code = a.code
WHERE ap.is_active = 1 AND ap.unit_amount_minor <> p.amount AND ap.billing_interval = N'one_time' AND ap.currency = N'USD';
INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, stripe_price_id, lookup_key, effective_from)
SELECT a.id, ISNULL((SELECT MAX(version) FROM dbo.addon_prices x WHERE x.addon_id = a.id), 0) + 1, N'one_time', N'USD', p.amount, 1, NULL,
       a.code + N'_one_time_usd_v' + CAST(ISNULL((SELECT MAX(version) FROM dbo.addon_prices x WHERE x.addon_id = a.id), 0) + 1 AS NVARCHAR(10)), @now
FROM @p p JOIN dbo.addons a ON a.code = p.code
WHERE NOT EXISTS (SELECT 1 FROM dbo.addon_prices x WHERE x.addon_id = a.id AND x.is_active = 1 AND x.unit_amount_minor = p.amount AND x.currency = N'USD');
GO

-- 4) AI Boost dedicated provider budget ------------------------------------------------------------------------------
UPDATE dbo.addons SET cost_budget_usd = CAST(credit_amount AS DECIMAL(18, 4)) * 2.00 / 1000000, updated_at = SYSUTCDATETIME()
WHERE code IN (N'leadsphere_ai_boost_s', N'leadsphere_ai_boost_m', N'leadsphere_ai_boost_l', N'leadsphere_ai_boost_xl') AND cost_budget_usd IS NULL;
GO
