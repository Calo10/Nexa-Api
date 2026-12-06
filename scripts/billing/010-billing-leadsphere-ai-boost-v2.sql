-- =====================================================================================================================
-- 010 — LeadSphere final commercial decisions (Phase 7). Additive and idempotent. dev only until approved.
--
-- * AI Boost (LeadSphere only; NextHire ai_boost_* are not touched): new immutable price version (v2) $25 / $75 / $249 / $499 for
--   5M / 15M / 50M / 100M actual tokens. The previous active version (v1 $19 / $49 / $149 / $249) is closed (is_active = 0,
--   effective_to) and kept with its Stripe test price id for history; purchases made on v1 keep their price. New Stripe TEST prices
--   for v2 are created by the catalog sync (POST /v1/admin/billing/stripe/sync?product=leadsphere&includeUnpublished=true).
--   Names follow the approved package names ("AI Boost 5M" ...), changed only from the exact previous value.
-- * Search packs: descriptions state the approved restrictions (they consume plan / purchased AI tokens; no extra tokens, depth,
--   classic search or prospect capacity). Prices unchanged ($39 / $129 / $349, v2 from script 009).
-- * Storage 25 GB stays configured at $15/month and unpublished. Its feature leadsphere.storage.bytes.max stays rollout 'planned';
--   Nexa-Api refuses to publish an add-on that grants a planned feature (BillingConsoleService.UpdateAddonAsync).
-- * Classic search stays 0 on every plan (script 009), rollout 'planned'. Nothing else changes.
--
-- Nothing is published. No subscription, purchase, credit grant, invoice or negotiated agreement is modified.
--
-- Rollback (dev): UPDATE addon_prices SET is_active = 1, effective_to = NULL WHERE version = 1 AND addon of leadsphere_ai_boost_*;
--   DELETE the version 2 rows of leadsphere_ai_boost_* that no credit_grants / checkout row references; restore names
--   (AI Boost S / M / L / XL) and the previous search-pack descriptions.
-- =====================================================================================================================
SET XACT_ABORT ON;
GO

-- 1) AI Boost price version 2 -----------------------------------------------------------------------------------------
DECLARE @p TABLE (code NVARCHAR(100), amount INT, old_name NVARCHAR(200), new_name NVARCHAR(200));
INSERT INTO @p VALUES
    (N'leadsphere_ai_boost_s',  2500,  N'AI Boost S',  N'AI Boost 5M'),
    (N'leadsphere_ai_boost_m',  7500,  N'AI Boost M',  N'AI Boost 15M'),
    (N'leadsphere_ai_boost_l',  24900, N'AI Boost L',  N'AI Boost 50M'),
    (N'leadsphere_ai_boost_xl', 49900, N'AI Boost XL', N'AI Boost 100M');
DECLARE @now DATETIMEOFFSET = SYSUTCDATETIME();
BEGIN TRAN;
UPDATE ap SET is_active = 0, effective_to = @now
FROM dbo.addon_prices ap JOIN dbo.addons a ON a.id = ap.addon_id JOIN @p p ON p.code = a.code
WHERE ap.is_active = 1 AND ap.unit_amount_minor <> p.amount AND ap.billing_interval = N'one_time' AND ap.currency = N'USD';
INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, stripe_price_id, lookup_key, effective_from)
SELECT a.id, ISNULL((SELECT MAX(version) FROM dbo.addon_prices x WHERE x.addon_id = a.id), 0) + 1, N'one_time', N'USD', p.amount, 1, NULL,
       a.code + N'_one_time_usd_v' + CAST(ISNULL((SELECT MAX(version) FROM dbo.addon_prices x WHERE x.addon_id = a.id), 0) + 1 AS NVARCHAR(10)), @now
FROM @p p JOIN dbo.addons a ON a.code = p.code
WHERE NOT EXISTS (SELECT 1 FROM dbo.addon_prices x WHERE x.addon_id = a.id AND x.is_active = 1 AND x.unit_amount_minor = p.amount AND x.currency = N'USD');
UPDATE a SET name = p.new_name, updated_at = @now
FROM dbo.addons a JOIN @p p ON p.code = a.code WHERE a.name = p.old_name;
COMMIT;
GO

-- 2) Search-pack descriptions (restrictions) --------------------------------------------------------------------------
DECLARE @d TABLE (code NVARCHAR(100), old_desc NVARCHAR(400), new_desc NVARCHAR(400));
INSERT INTO @d VALUES
    (N'leadsphere_searches_25',  N'25 additional AI market searches',
     N'25 additional AI market searches. Each search uses AI tokens from your available balance; no extra tokens, search depth, classic search or prospect capacity.'),
    (N'leadsphere_searches_100', N'100 additional AI market searches',
     N'100 additional AI market searches. Each search uses AI tokens from your available balance; no extra tokens, search depth, classic search or prospect capacity.'),
    (N'leadsphere_searches_300', N'300 additional AI market searches',
     N'300 additional AI market searches. Each search uses AI tokens from your available balance; no extra tokens, search depth, classic search or prospect capacity.');
UPDATE a SET description = d.new_desc, updated_at = SYSUTCDATETIME()
FROM dbo.addons a JOIN @d d ON d.code = a.code WHERE a.description = d.old_desc;
GO
