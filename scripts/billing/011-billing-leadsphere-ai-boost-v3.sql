-- =====================================================================================================================
-- 011 — LeadSphere AI Boost final prices (Phase 7.1). Additive and idempotent. dev only until approved.
--
-- Final approved prices (LeadSphere only; NextHire ai_boost_* are not touched), actual tokens 1:1, 12-month validity (unchanged):
--   AI Boost 5M $25 · 15M $79 · 50M $259 · 100M $519.
-- Reference cost for financial validation: $2.00 per 1M actual tokens = the highest per-token rate any permitted deployment can charge
--   (gpt-5-mini output; gpt-4.1-mini output is $1.60, gpt-4o-mini $0.60). Token-only margin at the reference: 60.0 / 62.0 / 61.4 / 61.5 %.
--
-- Price versions are immutable: the active version (v2 $25 / $75 / $249 / $499 from script 010) is closed (is_active = 0, effective_to) and
-- kept with its Stripe test price id; v1 stays as it was. Purchases keep the price they were bought at. The new version gets its Stripe TEST
-- price from the catalog sync (POST /v1/admin/billing/stripe/sync?product=leadsphere&includeUnpublished=true). Names, credit terms
-- (token amounts, 12-month validity, dedicated provider budget), features and publication flags are not touched. Nothing is published.
--
-- Rollback (dev): UPDATE addon_prices SET is_active = 1, effective_to = NULL WHERE version = 2 AND addon is leadsphere_ai_boost_*;
--   then DELETE the version 3 rows that no credit_grants / checkout row references (and archive their Stripe test prices).
-- =====================================================================================================================
SET XACT_ABORT ON;
GO

DECLARE @p TABLE (code NVARCHAR(100), amount INT);
INSERT INTO @p VALUES
    (N'leadsphere_ai_boost_s',  2500),
    (N'leadsphere_ai_boost_m',  7900),
    (N'leadsphere_ai_boost_l',  25900),
    (N'leadsphere_ai_boost_xl', 51900);
DECLARE @now DATETIMEOFFSET = SYSUTCDATETIME();
BEGIN TRAN;
-- Close an active one-time USD version only when its amount differs from the final one (the $25 pack keeps v2).
UPDATE ap SET is_active = 0, effective_to = @now
FROM dbo.addon_prices ap JOIN dbo.addons a ON a.id = ap.addon_id JOIN @p p ON p.code = a.code
WHERE ap.is_active = 1 AND ap.unit_amount_minor <> p.amount AND ap.billing_interval = N'one_time' AND ap.currency = N'USD';
INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, stripe_price_id, lookup_key, effective_from)
SELECT a.id, ISNULL((SELECT MAX(version) FROM dbo.addon_prices x WHERE x.addon_id = a.id), 0) + 1, N'one_time', N'USD', p.amount, 1, NULL,
       a.code + N'_one_time_usd_v' + CAST(ISNULL((SELECT MAX(version) FROM dbo.addon_prices x WHERE x.addon_id = a.id), 0) + 1 AS NVARCHAR(10)), @now
FROM @p p JOIN dbo.addons a ON a.code = p.code
WHERE NOT EXISTS (SELECT 1 FROM dbo.addon_prices x WHERE x.addon_id = a.id AND x.is_active = 1 AND x.unit_amount_minor = p.amount AND x.currency = N'USD');
COMMIT;
GO
