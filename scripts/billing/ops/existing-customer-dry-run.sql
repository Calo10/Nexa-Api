-- =====================================================================================================================
-- Existing-customer migration DRY RUN (Phase 7). READ ONLY. Aggregated counts only: no names, e-mails or ids are selected.
-- Classifies organizations for docs/billing/existing-customer-migration-plan.md. Changes nothing; creates no trial, plan or charge.
-- Test organizations are recognized by their slug markers (it-*) and reported separately.
-- =====================================================================================================================
WITH o AS (
  SELECT org.id,
         CASE WHEN org.slug LIKE N'it-%' THEN 1 ELSE 0 END AS is_test,
         org.status AS org_status
  FROM dbo.organizations org),
s AS (
  SELECT s.org_id, s.product_key, s.status, s.billing_mode, s.is_custom, p.[key] AS plan_key, p.is_public, p.is_custom AS plan_custom
  FROM dbo.product_subscriptions s JOIN dbo.plans p ON p.id = s.plan_id),
cls AS (
  SELECT o.id, o.is_test, pr.product_key,
         CASE
           WHEN s.org_id IS NULL THEN N'no_subscription'
           WHEN s.is_custom = 1 OR s.plan_custom = 1 OR EXISTS (SELECT 1 FROM dbo.custom_agreements a WHERE a.org_id = o.id AND a.product_key = pr.product_key) THEN N'negotiated_enterprise'
           WHEN s.plan_key IN (N'free', N'growth', N'pro', N'starter') OR (s.plan_key LIKE N'leadsphere%' AND s.plan_key NOT IN (N'leadsphere_starter', N'leadsphere_professional', N'leadsphere_business', N'leadsphere_trial'))
                THEN N'legacy_plan'
           WHEN s.billing_mode = N'stripe' AND s.status IN (N'active', N'past_due', N'trialing') THEN N'paid_stripe'
           WHEN s.billing_mode = N'manual' AND s.plan_key LIKE N'%trial%' THEN N'trial'
           WHEN s.billing_mode = N'manual' THEN N'manual_or_pilot'
           ELSE N'other_' + s.status
         END AS category
  FROM o CROSS JOIN (SELECT code AS product_key FROM dbo.products WHERE code IN (N'nexthire', N'leadsphere')) pr
  LEFT JOIN s ON s.org_id = o.id AND s.product_key = pr.product_key)
SELECT product_key, CASE WHEN is_test = 1 THEN N'test (it-*)' ELSE N'real or internal' END AS population, category, COUNT(*) AS organizations
FROM cls GROUP BY product_key, is_test, category ORDER BY product_key, population, category;

-- Organizations above a future capacity limit (latest snapshot > plan limit), aggregated per feature
WITH latest AS (
  SELECT org_id, product_key, feature_key, quantity, ROW_NUMBER() OVER (PARTITION BY org_id, product_key, feature_key ORDER BY reported_at DESC) rn
  FROM dbo.capacity_snapshots)
SELECT l.product_key, l.feature_key, COUNT(*) AS orgs_over_limit
FROM latest l JOIN dbo.product_subscriptions s ON s.org_id = l.org_id AND s.product_key = l.product_key
JOIN dbo.plan_features pf ON pf.plan_id = s.plan_id AND pf.feature_key = l.product_key + N'.' + l.feature_key
WHERE l.rn = 1 AND TRY_CAST(JSON_VALUE(pf.value_json, '$.limit') AS DECIMAL(18, 2)) < l.quantity
GROUP BY l.product_key, l.feature_key;
