-- =====================================================================================================================
-- 012 - LeadSphere AI Boost 5M final price (Phase 8). ADDITIVE and IDEMPOTENT. Dev first; production only when authorized (Phase 9.1).
--
-- Final approved commercial decision (product owner, 2026-12-07), LeadSphere only; NextHire ai_boost_* are not touched:
--   AI Boost 5M  $25 -> $29   (new immutable price version; the $25 version is closed and kept for history)
--   AI Boost 15M $79 · 50M $259 · 100M $519 are unchanged (they already carry the active version from script 011).
-- Reference cost for financial validation: $2.00 per 1M actual tokens. Token-only margins at the reference:
--   5M $10 cost -> 65.52 % · 15M $30 -> 62.03 % · 50M $100 -> 61.39 % · 100M $200 -> 61.46 %.
-- Tokens remain 1:1 with actual provider usage, 12-month validity, organization and product specific, included tokens consumed first, then
-- the earliest-expiring purchased balance. Existing purchases and their credit grants keep the price version they were bought at.
--
-- Price versions are immutable: the active version is closed (is_active = 0, effective_to) and a new version is added without Stripe price id;
-- its Stripe TEST price is created by the catalog sync (POST /v1/admin/billing/stripe/sync?product=leadsphere&includeUnpublished=true).
-- Names, credit terms, features and publication flags are not touched. Nothing is published. Script 011 is not modified.
--
-- Rollback (dev): UPDATE addon_prices SET is_active = 1, effective_to = NULL for the closed $25 row of leadsphere_ai_boost_s (the version
--   before the $29 one); then DELETE the $29 row only if no credit_grants / checkout row references it, and archive its Stripe test price.
-- =====================================================================================================================
SET XACT_ABORT ON;
GO

DECLARE @p TABLE (code NVARCHAR(100), amount INT);
INSERT INTO @p VALUES (N'leadsphere_ai_boost_s', 2900);
DECLARE @now DATETIMEOFFSET = SYSUTCDATETIME();
BEGIN TRAN;
-- Close an active one-time USD version only when its amount differs from the final one.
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
