-- =====================================================================================================================
-- ObserveOnly monitoring queries (Phase 7). READ ONLY: SELECT statements only, safe on production (NOLOCK not used on purpose).
-- Run daily during the 14-day ObserveOnly period (docs/billing/observe-only-monitoring-plan.md). Every query is aggregated by organization id
-- and product; no names, e-mails or payloads are selected. @days = look-back window.
-- =====================================================================================================================
DECLARE @days INT = 1;
DECLARE @since DATETIMEOFFSET = DATEADD(day, -@days, SYSUTCDATETIME());

-- M1 Actual usage by organization and product (metered consumption features)
SELECT org_id, product_key, feature_key, SUM(quantity) AS quantity, COUNT(*) AS events
FROM dbo.usage_events WHERE created_at >= @since
GROUP BY org_id, product_key, feature_key ORDER BY product_key, quantity DESC;

-- M2 AI tokens and provider cost by organization and product (actual provider tokens; estimated cost from ai_model_pricing)
SELECT org_id, product_key, model, SUM(input_tokens + output_tokens) AS provider_tokens, SUM(billable_tokens) AS billable_tokens,
       SUM(estimated_cost) AS estimated_cost_usd, SUM(CASE WHEN pricing_id IS NULL THEN 1 ELSE 0 END) AS events_without_price
FROM dbo.ai_usage_events WHERE created_at >= @since
GROUP BY org_id, product_key, model ORDER BY estimated_cost_usd DESC;

-- M3 Missing AI model prices (any row > 0 is an alert)
SELECT product_key, model, deployment, COUNT(*) AS events FROM dbo.ai_usage_events
WHERE created_at >= @since AND pricing_id IS NULL GROUP BY product_key, model, deployment;

-- M4 External-provider usage, missing provider prices and over-budget cost
SELECT product_key, provider, operation, status, COUNT(*) AS calls, SUM(units) AS units, SUM(cost) AS cost_usd, SUM(cost_over_budget) AS over_budget_usd,
       SUM(CASE WHEN pricing_id IS NULL THEN 1 ELSE 0 END) AS without_price
FROM dbo.provider_usage_events WHERE created_at >= @since GROUP BY product_key, provider, operation, status;

-- M5 Unresolved reservations (still reserved after their expiry, or older than 1 hour)
SELECT product_key, feature_key, COUNT(*) AS stuck, MIN(created_at) AS oldest
FROM dbo.usage_reservations
WHERE status = N'reserved' AND (expires_at < SYSUTCDATETIME() OR created_at < DATEADD(hour, -1, SYSUTCDATETIME()))
GROUP BY product_key, feature_key;
SELECT product_key, provider, COUNT(*) AS stuck, MIN(created_at) AS oldest FROM dbo.provider_usage_events
WHERE status = N'reserved' AND expires_at < SYSUTCDATETIME() GROUP BY product_key, provider;

-- M6 Webhook processing (failed / stuck), by type
SELECT type, status, COUNT(*) AS events, MAX(attempts) AS max_attempts, MIN(received_at) AS oldest
FROM dbo.stripe_webhook_events WHERE received_at >= @since OR status IN (N'failed', N'processing', N'received')
GROUP BY type, status ORDER BY status, events DESC;

-- M7 Missing subscription mappings: active Stripe-billed subscriptions without a Stripe id, Stripe customers without an org,
--    and organizations using a product without any subscription row (usage recorded, no subscription)
SELECT product_key, COUNT(*) AS stripe_mode_without_stripe_id FROM dbo.product_subscriptions
WHERE billing_mode = N'stripe' AND stripe_subscription_id IS NULL AND status IN (N'active', N'trialing', N'past_due') GROUP BY product_key;
SELECT u.product_key, COUNT(DISTINCT u.org_id) AS orgs_with_usage_but_no_subscription
FROM dbo.usage_events u WHERE u.created_at >= @since
  AND NOT EXISTS (SELECT 1 FROM dbo.product_subscriptions s WHERE s.org_id = u.org_id AND s.product_key = u.product_key)
GROUP BY u.product_key;

-- M8 Capacity above the plan limit (latest snapshot vs the resolved plan value; overrides / add-ons are checked in the console)
WITH latest AS (
  SELECT org_id, product_key, feature_key, quantity, ROW_NUMBER() OVER (PARTITION BY org_id, product_key, feature_key ORDER BY reported_at DESC) AS rn
  FROM dbo.capacity_snapshots)
SELECT l.product_key, l.feature_key, COUNT(*) AS orgs_over_plan_limit
FROM latest l
JOIN dbo.product_subscriptions s ON s.org_id = l.org_id AND s.product_key = l.product_key
JOIN dbo.plan_features pf ON pf.plan_id = s.plan_id AND pf.feature_key = l.product_key + N'.' + l.feature_key
WHERE l.rn = 1 AND ISJSON(pf.value_json) = 1 AND JSON_VALUE(pf.value_json, '$.limit') IS NOT NULL
  AND l.quantity > TRY_CAST(JSON_VALUE(pf.value_json, '$.limit') AS DECIMAL(18, 2))
GROUP BY l.product_key, l.feature_key;

-- M9 Payment failures and restricted subscriptions by product
SELECT product_key, status, COUNT(*) AS subscriptions FROM dbo.product_subscriptions
WHERE status IN (N'past_due', N'unpaid', N'incomplete', N'paused') OR suspended_at IS NOT NULL GROUP BY product_key, status;
SELECT product_key, type, COUNT(*) AS events FROM dbo.billing_events
WHERE created_at >= @since AND type IN (N'invoice.payment_failed', N'charge.refunded', N'credits.revoked', N'credits.disputed')
GROUP BY product_key, type;

-- M10 AI budget pressure (internal cost counters near the plan budget: allowance still advertised, budget must never block it)
SELECT c.product_key, COUNT(*) AS orgs_over_80pct_budget
FROM dbo.ai_cost_counters c
JOIN dbo.product_subscriptions s ON s.org_id = c.org_id AND s.product_key = c.product_key
JOIN dbo.plan_features pf ON pf.plan_id = s.plan_id AND pf.feature_key = c.product_key + N'.ai.budget.monthly'
WHERE c.period_end > SYSUTCDATETIME() AND TRY_CAST(JSON_VALUE(pf.value_json, '$.limit') AS DECIMAL(18, 4)) > 0
  AND c.cost_used >= 0.8 * TRY_CAST(JSON_VALUE(pf.value_json, '$.limit') AS DECIMAL(18, 4))
GROUP BY c.product_key;
