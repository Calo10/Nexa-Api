-- =====================================================================================================
-- NexaCore billing — Phase 6.1 (008): LeadSphere hardening.
--
-- * Search depth: leadsphere.search.companies.max (companies analyzed per logical AI market search; not a guaranteed number
--   of qualified prospects). Starter 100, Professional 150, Business 200. Enterprise agreements set their own value.
-- * Provider metering (generic, any product): versioned external provider pricing, per-org monthly provider cost counters
--   and an idempotent provider usage ledger. Budget feature: {product}.data_providers.budget.monthly (now enforced).
-- * Trials (generic, any product): one policy per product + one redemption per organization and per verified identity.
--   LeadSphere trial = 14 days, no card, no renewal, plan leadsphere_trial (never public, no price).
-- * Image generation: leadsphere.ai.images.enabled exists only to keep image generation unavailable (no approved plan
--   includes it; no verified image pricing). Every plan gets an explicit {"enabled":false}.
-- * Search / email packs: activated with the approved 12-month validity, still UNPUBLISHED (is_public = 0).
-- Additive and idempotent: no deletes, no renames, prices unchanged, existing subscriptions untouched.
-- Apply after 001–007, dev first. Rollback: the application ignores the new tables; do not drop them once used.
-- =====================================================================================================
SET NOCOUNT ON;
GO

-- 1) Provider pricing, counters and ledger ----------------------------------------------------------
IF OBJECT_ID(N'dbo.provider_usage_pricing', N'U') IS NULL
CREATE TABLE dbo.provider_usage_pricing
(
    id              UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_provider_usage_pricing PRIMARY KEY DEFAULT NEWID(),
    provider        NVARCHAR(50)     NOT NULL,   -- serpapi | google_cse | ...
    operation       NVARCHAR(50)     NOT NULL,   -- google_search | web_search | ...
    unit            NVARCHAR(30)     NOT NULL,   -- search | query | request
    currency        CHAR(3)          NOT NULL,
    unit_cost       DECIMAL(19, 8)   NOT NULL CONSTRAINT CK_provider_usage_pricing_cost CHECK (unit_cost >= 0),
    effective_from  DATETIMEOFFSET   NOT NULL,
    effective_to    DATETIMEOFFSET   NULL,
    source          NVARCHAR(400)    NOT NULL,   -- where the price comes from (URL / contract)
    verified_at     DATETIMEOFFSET   NOT NULL,
    notes           NVARCHAR(400)    NULL,
    created_by      NVARCHAR(200)    NULL,
    created_at      DATETIMEOFFSET   NOT NULL CONSTRAINT DF_provider_usage_pricing_created DEFAULT (SYSUTCDATETIME())
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_provider_usage_pricing_lookup')
    CREATE INDEX IX_provider_usage_pricing_lookup ON dbo.provider_usage_pricing (provider, operation, effective_from);
GO
IF OBJECT_ID(N'dbo.provider_cost_counters', N'U') IS NULL
CREATE TABLE dbo.provider_cost_counters
(
    id            UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_provider_cost_counters PRIMARY KEY DEFAULT NEWID(),
    org_id        UNIQUEIDENTIFIER NOT NULL,
    product_key   NVARCHAR(50)     NOT NULL,
    period_start  DATETIMEOFFSET   NOT NULL,
    period_end    DATETIMEOFFSET   NOT NULL,
    cost_used     DECIMAL(19, 8)   NOT NULL CONSTRAINT DF_provider_cost_counters_used DEFAULT (0),
    cost_reserved DECIMAL(19, 8)   NOT NULL CONSTRAINT DF_provider_cost_counters_reserved DEFAULT (0),
    units_used    BIGINT           NOT NULL CONSTRAINT DF_provider_cost_counters_units DEFAULT (0),
    updated_at    DATETIMEOFFSET   NOT NULL CONSTRAINT DF_provider_cost_counters_updated DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT UQ_provider_cost_counters UNIQUE (org_id, product_key, period_start),
    CONSTRAINT CK_provider_cost_counters CHECK (cost_used >= 0 AND cost_reserved >= 0)
);
GO
IF OBJECT_ID(N'dbo.provider_usage_events', N'U') IS NULL
CREATE TABLE dbo.provider_usage_events
(
    id               UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_provider_usage_events PRIMARY KEY DEFAULT NEWID(),
    org_id           UNIQUEIDENTIFIER NOT NULL,
    product_key      NVARCHAR(50)     NOT NULL,
    provider         NVARCHAR(50)     NOT NULL,
    operation        NVARCHAR(50)     NOT NULL,
    unit             NVARCHAR(30)     NOT NULL,
    pricing_id       UNIQUEIDENTIFIER NULL,
    -- reserved | confirmed | released | recorded | expired
    status           NVARCHAR(20)     NOT NULL,
    units_reserved   BIGINT           NOT NULL CONSTRAINT DF_provider_usage_events_ur DEFAULT (0),
    units            BIGINT           NOT NULL CONSTRAINT DF_provider_usage_events_u DEFAULT (0),
    unit_cost        DECIMAL(19, 8)   NOT NULL,
    cost_reserved    DECIMAL(19, 8)   NOT NULL CONSTRAINT DF_provider_usage_events_cr DEFAULT (0),
    cost             DECIMAL(19, 8)   NOT NULL CONSTRAINT DF_provider_usage_events_c DEFAULT (0),
    -- cost beyond the internal budget, recorded (never hidden) when the provider already charged us
    cost_over_budget DECIMAL(19, 8)   NOT NULL CONSTRAINT DF_provider_usage_events_cob DEFAULT (0),
    period_start     DATETIMEOFFSET   NOT NULL,
    execution_id     NVARCHAR(200)    NULL,      -- logical execution (search run, signal evaluation...)
    idempotency_key  NVARCHAR(200)    NOT NULL CONSTRAINT UQ_provider_usage_events_idem UNIQUE,
    correlation_id   NVARCHAR(200)    NULL,
    metadata_json    NVARCHAR(MAX)    NULL CONSTRAINT CK_provider_usage_events_meta CHECK (metadata_json IS NULL OR ISJSON(metadata_json) = 1),
    expires_at       DATETIMEOFFSET   NULL,
    created_at       DATETIMEOFFSET   NOT NULL CONSTRAINT DF_provider_usage_events_created DEFAULT (SYSUTCDATETIME()),
    updated_at       DATETIMEOFFSET   NOT NULL CONSTRAINT DF_provider_usage_events_updated DEFAULT (SYSUTCDATETIME())
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_provider_usage_events_org')
    CREATE INDEX IX_provider_usage_events_org ON dbo.provider_usage_events (org_id, product_key, period_start, provider);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_provider_usage_events_open')
    CREATE INDEX IX_provider_usage_events_open ON dbo.provider_usage_events (status, expires_at) WHERE status = N'reserved';
GO

-- 2) Trials ---------------------------------------------------------------------------------------------
IF OBJECT_ID(N'dbo.product_trial_policies', N'U') IS NULL
CREATE TABLE dbo.product_trial_policies
(
    product_key              NVARCHAR(50)   NOT NULL CONSTRAINT PK_product_trial_policies PRIMARY KEY,
    plan_key                 NVARCHAR(100)  NOT NULL,
    duration_days            INT            NOT NULL CONSTRAINT CK_product_trial_policies_days CHECK (duration_days BETWEEN 1 AND 90),
    is_enabled               BIT            NOT NULL CONSTRAINT DF_product_trial_policies_enabled DEFAULT (0),
    require_verified_email   BIT            NOT NULL CONSTRAINT DF_product_trial_policies_verified DEFAULT (1),
    max_trials_per_identity  INT            NOT NULL CONSTRAINT DF_product_trial_policies_identity DEFAULT (1),
    notes                    NVARCHAR(400)  NULL,
    updated_by               NVARCHAR(200)  NULL,
    updated_at               DATETIMEOFFSET NOT NULL CONSTRAINT DF_product_trial_policies_updated DEFAULT (SYSUTCDATETIME())
);
GO
IF OBJECT_ID(N'dbo.product_trials', N'U') IS NULL
CREATE TABLE dbo.product_trials
(
    id               UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_product_trials PRIMARY KEY DEFAULT NEWID(),
    product_key      NVARCHAR(50)     NOT NULL,
    org_id           UNIQUEIDENTIFIER NOT NULL,
    user_id          UNIQUEIDENTIFIER NOT NULL,
    -- SHA-256 of the canonical verified e-mail (lower case, +tag removed, gmail dots removed). Survives org deletion.
    identity_hash    CHAR(64)         NOT NULL,
    plan_key         NVARCHAR(100)    NOT NULL,
    -- active | expired | converted | revoked
    status           NVARCHAR(20)     NOT NULL,
    started_at       DATETIMEOFFSET   NOT NULL,
    ends_at          DATETIMEOFFSET   NOT NULL,
    ended_at         DATETIMEOFFSET   NULL,
    is_override      BIT              NOT NULL CONSTRAINT DF_product_trials_override DEFAULT (0),
    override_reason  NVARCHAR(400)    NULL,
    created_by       NVARCHAR(200)    NOT NULL,
    created_at       DATETIMEOFFSET   NOT NULL CONSTRAINT DF_product_trials_created DEFAULT (SYSUTCDATETIME()),
    updated_at       DATETIMEOFFSET   NOT NULL CONSTRAINT DF_product_trials_updated DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT CK_product_trials_status CHECK (status IN (N'active', N'expired', N'converted', N'revoked'))
);
-- One trial per organization and product, ever (organization deletion does not delete this row: no FK on purpose).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_product_trials_org')
    CREATE UNIQUE INDEX UX_product_trials_org ON dbo.product_trials (product_key, org_id);
-- One non-override trial per verified identity and per user (deleting / recreating organizations cannot reset it).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_product_trials_identity')
    CREATE UNIQUE INDEX UX_product_trials_identity ON dbo.product_trials (product_key, identity_hash) WHERE is_override = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_product_trials_user')
    CREATE UNIQUE INDEX UX_product_trials_user ON dbo.product_trials (product_key, user_id) WHERE is_override = 0;
GO

-- 3) Features ----------------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.search.companies.max')
    INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order)
    VALUES (N'leadsphere.search.companies.max', N'Maximum companies analyzed per AI market search (not a guaranteed number of qualified prospects)',
            N'leadsphere', N'Companies analyzed per search', N'prospecting', N'capacity', N'companies', NULL, N'available', 1, 145);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.images.enabled')
    INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order)
    VALUES (N'leadsphere.ai.images.enabled', N'AI image generation (Meta ads). Not included in any approved plan; no verified pricing.',
            N'leadsphere', N'AI image generation', N'ai', N'boolean', NULL, NULL, N'planned', 1, 205);
-- External provider cost is now metered and enforced (Phase 6.1).
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME()
WHERE [key] = N'leadsphere.data_providers.budget.monthly' AND rollout_status = N'planned';
GO

-- 4) Search depth and image values on the public plans -----------------------------------------------------
DECLARE @depth TABLE (plan_key NVARCHAR(100), value_json NVARCHAR(100));
INSERT INTO @depth VALUES (N'leadsphere_starter', N'{"limit":100}'), (N'leadsphere_professional', N'{"limit":150}'), (N'leadsphere_business', N'{"limit":200}');
INSERT INTO dbo.plan_features (plan_id, feature_key, value_json)
SELECT p.id, N'leadsphere.search.companies.max', d.value_json
FROM @depth d JOIN dbo.plans p ON p.[key] = d.plan_key
WHERE NOT EXISTS (SELECT 1 FROM dbo.plan_features pf WHERE pf.plan_id = p.id AND pf.feature_key = N'leadsphere.search.companies.max');
INSERT INTO dbo.plan_features (plan_id, feature_key, value_json)
SELECT p.id, N'leadsphere.ai.images.enabled', N'{"enabled":false}'
FROM dbo.plans p WHERE p.[key] IN (N'leadsphere_starter', N'leadsphere_professional', N'leadsphere_business')
  AND NOT EXISTS (SELECT 1 FROM dbo.plan_features pf WHERE pf.plan_id = p.id AND pf.feature_key = N'leadsphere.ai.images.enabled');
GO

-- 5) Trial plan (never public, no price) and policy ---------------------------------------------------------
IF NOT EXISTS (SELECT 1 FROM dbo.plans WHERE [key] = N'leadsphere_trial')
    INSERT INTO dbo.plans ([key], name, interval, currency, price_cents, trial_days, is_active, product_key, is_public, is_custom, tier_rank, description, updated_at)
    VALUES (N'leadsphere_trial', N'Free trial', N'month', 'USD', 0, 14, 1, N'leadsphere', 0, 0, 0,
            N'LeadSphere 14-day free trial (no card, no renewal). Allowances cover the whole trial.', SYSUTCDATETIME());
GO
-- Approved trial capacities; every other feature is explicitly restrictive (no inheritance from paid plans).
DECLARE @trial TABLE (feature_key NVARCHAR(200), value_json NVARCHAR(100));
INSERT INTO @trial VALUES
    (N'leadsphere.users.max',                       N'{"limit":1}'),
    (N'leadsphere.search.market.monthly',           N'{"limit":5}'),
    (N'leadsphere.search.companies.max',            N'{"limit":100}'),
    (N'leadsphere.ai.tokens.monthly',               N'{"limit":500000}'),
    (N'leadsphere.prospects.stored.max',            N'{"limit":250}'),
    (N'leadsphere.monitors.active.max',             N'{"limit":1}'),
    (N'leadsphere.ai.agents.enabled',               N'{"enabled":false}'),
    -- Restrictive defaults for capacities the approval does not name (docs/billing/leadsphere-trial.md):
    (N'leadsphere.searches.saved.max',              N'{"limit":5}'),
    (N'leadsphere.lists.max',                       N'{"limit":2}'),
    (N'leadsphere.messaging.email_templates.max',   N'{"limit":2}'),
    (N'leadsphere.messaging.email.monthly',         N'{"limit":0}'),
    (N'leadsphere.automation.workflows.active.max', N'{"limit":0}'),
    (N'leadsphere.automation.executions.monthly',   N'{"limit":0}'),
    (N'leadsphere.ai.enabled',                      N'{"enabled":true}'),
    (N'leadsphere.research.market.enabled',         N'{"enabled":true}'),
    (N'leadsphere.research.company.enabled',        N'{"enabled":true}'),
    (N'leadsphere.signals.enabled',                 N'{"enabled":true}'),
    (N'leadsphere.pipeline.enabled',                N'{"enabled":true}'),
    (N'leadsphere.ai.assistant.enabled',            N'{"enabled":true}'),
    (N'leadsphere.analytics.dashboard.enabled',     N'{"enabled":true}'),
    -- Internal cost protection (configurable from the console): 500k tokens of gpt-5-mini output cost at most $1.00.
    (N'leadsphere.ai.budget.monthly',               N'{"limit":1.25}'),
    (N'leadsphere.data_providers.budget.monthly',   N'{"limit":5}'),
    (N'leadsphere.infrastructure.budget.monthly',   N'{"limit":0}');
INSERT INTO dbo.plan_features (plan_id, feature_key, value_json)
SELECT p.id, f.[key],
       COALESCE(t.value_json, CASE WHEN f.value_type = N'boolean' THEN N'{"enabled":false}' ELSE N'{"limit":0}' END)
FROM dbo.plans p
JOIN dbo.features f ON f.product_key = N'leadsphere'
LEFT JOIN @trial t ON t.feature_key = f.[key]
WHERE p.[key] = N'leadsphere_trial'
  AND NOT EXISTS (SELECT 1 FROM dbo.plan_features pf WHERE pf.plan_id = p.id AND pf.feature_key = f.[key]);
GO
IF NOT EXISTS (SELECT 1 FROM dbo.product_trial_policies WHERE product_key = N'leadsphere')
    INSERT INTO dbo.product_trial_policies (product_key, plan_key, duration_days, is_enabled, require_verified_email, max_trials_per_identity, notes, updated_by)
    VALUES (N'leadsphere', N'leadsphere_trial', 14, 1, 1, 1, N'Approved Phase 6.1 trial: 14 days, no card, no automatic renewal.', N'script:008');
GO

-- 6) Search / email packs: approved 12-month validity; still unpublished -------------------------------------
UPDATE dbo.addons SET is_active = 1, validity_months = 12, updated_at = SYSUTCDATETIME()
WHERE code IN (N'leadsphere_searches_25', N'leadsphere_searches_100', N'leadsphere_searches_300', N'leadsphere_emails_5000')
  AND validity_months IS NULL;
GO

-- 7) External provider pricing (verified 2026-12-06; editable from the console, versioned by effective_from) ----
-- SerpApi bills per successful search on a monthly plan; the marginal cost depends on the account plan, which was NOT
-- verified (no account access). The public Developer plan rate is used until the operator records the real plan.
IF NOT EXISTS (SELECT 1 FROM dbo.provider_usage_pricing WHERE provider = N'serpapi' AND operation = N'google_search')
    INSERT INTO dbo.provider_usage_pricing (provider, operation, unit, currency, unit_cost, effective_from, effective_to, source, verified_at, notes, created_by)
    VALUES (N'serpapi', N'google_search', N'search', 'USD', 0.015, '2026-01-01T00:00:00+00:00', NULL,
            N'https://serpapi.com/pricing — Developer plan USD 75 / 5,000 searches per month', '2026-12-06T00:00:00+00:00',
            N'Public list rate; account plan not verified. Cached / errored searches are not billed by SerpApi. Locations API is free.', N'script:008');
-- Google Custom Search JSON API: closed to new customers, discontinued 2027-01-01. Priced until then; no row after.
IF NOT EXISTS (SELECT 1 FROM dbo.provider_usage_pricing WHERE provider = N'google_cse' AND operation = N'web_search')
    INSERT INTO dbo.provider_usage_pricing (provider, operation, unit, currency, unit_cost, effective_from, effective_to, source, verified_at, notes, created_by)
    VALUES (N'google_cse', N'web_search', N'query', 'USD', 0.005, '2026-01-01T00:00:00+00:00', '2027-01-01T00:00:00+00:00',
            N'https://developers.google.com/custom-search/v1/overview — USD 5 per 1,000 queries after 100 free queries/day', '2026-12-06T00:00:00+00:00',
            N'Free daily quota ignored (conservative). Service ends 2027-01-01.', N'script:008');
-- Bing Web Search API: retired by Microsoft on 2025-08-11. No price on purpose: Enforced mode blocks it.
GO
