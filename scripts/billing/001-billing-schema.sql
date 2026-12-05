-- =====================================================================================================
-- NexaCore billing foundation — schema (001)
--
-- Additive and idempotent: every statement checks for existence first. No table is dropped, no data
-- is deleted. Existing tables are REUSED and extended instead of duplicated:
--
--   spec name                         -> NexaCoreDB table
--   products                          -> products                     (new)
--   subscription_plans                -> plans                        (extended)
--   plan_prices                       -> plan_prices                  (new, versioned)
--   features                          -> features                     (extended)
--   plan_entitlements                 -> plan_features                (reused as is: value_json)
--   organization_subscriptions        -> product_subscriptions        (extended; one per org + product)
--   organization_entitlement_overrides-> org_feature_overrides        (extended with effective dates)
--   subscription_items                -> product_subscriptions.stripe_subscription_item_id + subscription_addons
--   usage_periods                     -> derived from product_subscriptions.usage_anchor_at (stored on counters)
--   credit_balances                   -> credit_grants (one balance row per grant/purchase)
--
-- Prerequisite: Nexa-Web server/sql/002-product-subscriptions.sql (creates product_subscriptions,
-- plans.product_key). The script stops with an error if it was not applied.
--
-- Money: integer minor units (BIGINT). Tokens and counters: BIGINT. AI provider costs: DECIMAL(19,8).
-- Timestamps: DATETIMEOFFSET written in UTC.
-- Ledger tables (usage_events, ai_usage_events, credit_transactions, billing_invoices, billing_events,
-- stripe_webhook_events) intentionally have NO foreign key to organizations so financial history is
-- kept even if an organization is deleted. Live-state tables cascade with the organization.
-- =====================================================================================================

IF OBJECT_ID(N'dbo.product_subscriptions', N'U') IS NULL
    THROW 50001, 'Apply Nexa-Web server/sql/002-product-subscriptions.sql first (product_subscriptions is missing).', 1;
GO

-- ---------------------------------------------------------------- products
IF OBJECT_ID(N'dbo.products', N'U') IS NULL
CREATE TABLE dbo.products
(
    id            UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_products PRIMARY KEY DEFAULT NEWID(),
    code          NVARCHAR(50)     NOT NULL CONSTRAINT UQ_products_code UNIQUE,
    name          NVARCHAR(100)    NOT NULL,
    description   NVARCHAR(400)    NULL,
    is_active     BIT              NOT NULL CONSTRAINT DF_products_active DEFAULT (1),
    stripe_product_id NVARCHAR(255) NULL,
    metadata_json NVARCHAR(MAX)    NULL CONSTRAINT CK_products_metadata CHECK (metadata_json IS NULL OR ISJSON(metadata_json) = 1),
    created_at    DATETIMEOFFSET   NOT NULL CONSTRAINT DF_products_created DEFAULT (SYSUTCDATETIME()),
    updated_at    DATETIMEOFFSET   NOT NULL CONSTRAINT DF_products_updated DEFAULT (SYSUTCDATETIME())
);
GO

-- ---------------------------------------------------------------- features (extended)
IF COL_LENGTH(N'dbo.features', N'product_key') IS NULL ALTER TABLE dbo.features ADD product_key NVARCHAR(50) NULL;
IF COL_LENGTH(N'dbo.features', N'display_name') IS NULL ALTER TABLE dbo.features ADD display_name NVARCHAR(200) NULL;
IF COL_LENGTH(N'dbo.features', N'category') IS NULL ALTER TABLE dbo.features ADD category NVARCHAR(50) NULL;
-- boolean | capacity | consumption | budget
IF COL_LENGTH(N'dbo.features', N'value_type') IS NULL ALTER TABLE dbo.features ADD value_type NVARCHAR(20) NULL;
IF COL_LENGTH(N'dbo.features', N'unit') IS NULL ALTER TABLE dbo.features ADD unit NVARCHAR(30) NULL;
-- none | month (consumption allowances renew monthly)
IF COL_LENGTH(N'dbo.features', N'reset_period') IS NULL ALTER TABLE dbo.features ADD reset_period NVARCHAR(10) NULL;
-- available | beta | planned | disabled  (commercial access is independent from rollout)
IF COL_LENGTH(N'dbo.features', N'rollout_status') IS NULL ALTER TABLE dbo.features ADD rollout_status NVARCHAR(20) NULL;
IF COL_LENGTH(N'dbo.features', N'is_customer_visible') IS NULL ALTER TABLE dbo.features ADD is_customer_visible BIT NOT NULL CONSTRAINT DF_features_visible DEFAULT (1);
IF COL_LENGTH(N'dbo.features', N'sort_order') IS NULL ALTER TABLE dbo.features ADD sort_order INT NOT NULL CONSTRAINT DF_features_sort DEFAULT (0);
IF COL_LENGTH(N'dbo.features', N'updated_at') IS NULL ALTER TABLE dbo.features ADD updated_at DATETIMEOFFSET NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_features_value_type')
    ALTER TABLE dbo.features ADD CONSTRAINT CK_features_value_type
        CHECK (value_type IS NULL OR value_type IN (N'boolean', N'capacity', N'consumption', N'budget'));
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_features_rollout')
    ALTER TABLE dbo.features ADD CONSTRAINT CK_features_rollout
        CHECK (rollout_status IS NULL OR rollout_status IN (N'available', N'beta', N'planned', N'disabled'));
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_features_product' AND object_id = OBJECT_ID(N'dbo.features'))
    CREATE INDEX IX_features_product ON dbo.features (product_key);
GO

-- ---------------------------------------------------------------- plans (extended)
IF COL_LENGTH(N'dbo.plans', N'description') IS NULL ALTER TABLE dbo.plans ADD description NVARCHAR(400) NULL;
-- Public plans appear in the public catalog. Private (custom) plans never do.
IF COL_LENGTH(N'dbo.plans', N'is_public') IS NULL ALTER TABLE dbo.plans ADD is_public BIT NOT NULL CONSTRAINT DF_plans_public DEFAULT (0);
IF COL_LENGTH(N'dbo.plans', N'is_custom') IS NULL ALTER TABLE dbo.plans ADD is_custom BIT NOT NULL CONSTRAINT DF_plans_custom DEFAULT (0);
IF COL_LENGTH(N'dbo.plans', N'custom_org_id') IS NULL ALTER TABLE dbo.plans ADD custom_org_id UNIQUEIDENTIFIER NULL;
IF COL_LENGTH(N'dbo.plans', N'tier_rank') IS NULL ALTER TABLE dbo.plans ADD tier_rank INT NOT NULL CONSTRAINT DF_plans_tier DEFAULT (0);
IF COL_LENGTH(N'dbo.plans', N'stripe_product_id') IS NULL ALTER TABLE dbo.plans ADD stripe_product_id NVARCHAR(255) NULL;
IF COL_LENGTH(N'dbo.plans', N'updated_at') IS NULL ALTER TABLE dbo.plans ADD updated_at DATETIMEOFFSET NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_plans_custom_org')
    ALTER TABLE dbo.plans ADD CONSTRAINT FK_plans_custom_org FOREIGN KEY (custom_org_id) REFERENCES dbo.organizations (id) ON DELETE CASCADE;
GO

-- ---------------------------------------------------------------- plan_prices (versioned, immutable amounts)
IF OBJECT_ID(N'dbo.plan_prices', N'U') IS NULL
CREATE TABLE dbo.plan_prices
(
    id                UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_plan_prices PRIMARY KEY DEFAULT NEWID(),
    plan_id           UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_plan_prices_plan REFERENCES dbo.plans (id) ON DELETE CASCADE,
    version           INT              NOT NULL,
    billing_interval  NVARCHAR(10)     NOT NULL CONSTRAINT CK_plan_prices_interval CHECK (billing_interval IN (N'month', N'year')),
    currency          CHAR(3)          NOT NULL,
    unit_amount_minor BIGINT           NOT NULL CONSTRAINT CK_plan_prices_amount CHECK (unit_amount_minor >= 0),
    is_active         BIT              NOT NULL CONSTRAINT DF_plan_prices_active DEFAULT (1),
    is_public         BIT              NOT NULL CONSTRAINT DF_plan_prices_public DEFAULT (1),
    stripe_price_id   NVARCHAR(255)    NULL,
    lookup_key        NVARCHAR(200)    NOT NULL,
    effective_from    DATETIMEOFFSET   NOT NULL CONSTRAINT DF_plan_prices_from DEFAULT (SYSUTCDATETIME()),
    effective_to      DATETIMEOFFSET   NULL,
    created_at        DATETIMEOFFSET   NOT NULL CONSTRAINT DF_plan_prices_created DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT UQ_plan_prices_version UNIQUE (plan_id, billing_interval, currency, version),
    CONSTRAINT UQ_plan_prices_lookup UNIQUE (lookup_key)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_plan_prices_stripe' AND object_id = OBJECT_ID(N'dbo.plan_prices'))
    CREATE UNIQUE INDEX UX_plan_prices_stripe ON dbo.plan_prices (stripe_price_id) WHERE stripe_price_id IS NOT NULL;
GO

-- ---------------------------------------------------------------- org_feature_overrides (extended)
IF COL_LENGTH(N'dbo.org_feature_overrides', N'effective_from') IS NULL ALTER TABLE dbo.org_feature_overrides ADD effective_from DATETIMEOFFSET NULL;
IF COL_LENGTH(N'dbo.org_feature_overrides', N'expires_at') IS NULL ALTER TABLE dbo.org_feature_overrides ADD expires_at DATETIMEOFFSET NULL;
IF COL_LENGTH(N'dbo.org_feature_overrides', N'reason') IS NULL ALTER TABLE dbo.org_feature_overrides ADD reason NVARCHAR(400) NULL;
IF COL_LENGTH(N'dbo.org_feature_overrides', N'created_by') IS NULL ALTER TABLE dbo.org_feature_overrides ADD created_by NVARCHAR(200) NULL;
IF COL_LENGTH(N'dbo.org_feature_overrides', N'updated_at') IS NULL ALTER TABLE dbo.org_feature_overrides ADD updated_at DATETIMEOFFSET NULL;
GO

-- ---------------------------------------------------------------- billing_customers (one Stripe customer per org)
IF OBJECT_ID(N'dbo.billing_customers', N'U') IS NULL
CREATE TABLE dbo.billing_customers
(
    id                 UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_billing_customers PRIMARY KEY DEFAULT NEWID(),
    org_id             UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_billing_customers_org REFERENCES dbo.organizations (id) ON DELETE CASCADE,
    stripe_customer_id NVARCHAR(255)    NOT NULL,
    livemode           BIT              NOT NULL CONSTRAINT DF_billing_customers_live DEFAULT (0),
    email              NVARCHAR(320)    NULL,
    name               NVARCHAR(200)    NULL,
    created_at         DATETIMEOFFSET   NOT NULL CONSTRAINT DF_billing_customers_created DEFAULT (SYSUTCDATETIME()),
    updated_at         DATETIMEOFFSET   NOT NULL CONSTRAINT DF_billing_customers_updated DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT UQ_billing_customers_org UNIQUE (org_id),
    CONSTRAINT UQ_billing_customers_stripe UNIQUE (stripe_customer_id)
);
GO

-- ---------------------------------------------------------------- product_subscriptions (extended)
IF COL_LENGTH(N'dbo.product_subscriptions', N'plan_price_id') IS NULL ALTER TABLE dbo.product_subscriptions ADD plan_price_id UNIQUEIDENTIFIER NULL;
IF COL_LENGTH(N'dbo.product_subscriptions', N'billing_interval') IS NULL ALTER TABLE dbo.product_subscriptions ADD billing_interval NVARCHAR(10) NULL;
IF COL_LENGTH(N'dbo.product_subscriptions', N'stripe_subscription_item_id') IS NULL ALTER TABLE dbo.product_subscriptions ADD stripe_subscription_item_id NVARCHAR(255) NULL;
IF COL_LENGTH(N'dbo.product_subscriptions', N'stripe_schedule_id') IS NULL ALTER TABLE dbo.product_subscriptions ADD stripe_schedule_id NVARCHAR(255) NULL;
IF COL_LENGTH(N'dbo.product_subscriptions', N'billing_mode') IS NULL ALTER TABLE dbo.product_subscriptions ADD billing_mode NVARCHAR(20) NOT NULL CONSTRAINT DF_ps_billing_mode DEFAULT (N'manual');
IF COL_LENGTH(N'dbo.product_subscriptions', N'is_custom') IS NULL ALTER TABLE dbo.product_subscriptions ADD is_custom BIT NOT NULL CONSTRAINT DF_ps_custom DEFAULT (0);
IF COL_LENGTH(N'dbo.product_subscriptions', N'trial_end') IS NULL ALTER TABLE dbo.product_subscriptions ADD trial_end DATETIMEOFFSET NULL;
IF COL_LENGTH(N'dbo.product_subscriptions', N'usage_anchor_at') IS NULL ALTER TABLE dbo.product_subscriptions ADD usage_anchor_at DATETIMEOFFSET NULL;
IF COL_LENGTH(N'dbo.product_subscriptions', N'past_due_since') IS NULL ALTER TABLE dbo.product_subscriptions ADD past_due_since DATETIMEOFFSET NULL;
IF COL_LENGTH(N'dbo.product_subscriptions', N'suspended_at') IS NULL ALTER TABLE dbo.product_subscriptions ADD suspended_at DATETIMEOFFSET NULL;
IF COL_LENGTH(N'dbo.product_subscriptions', N'suspended_reason') IS NULL ALTER TABLE dbo.product_subscriptions ADD suspended_reason NVARCHAR(400) NULL;
IF COL_LENGTH(N'dbo.product_subscriptions', N'pending_plan_price_id') IS NULL ALTER TABLE dbo.product_subscriptions ADD pending_plan_price_id UNIQUEIDENTIFIER NULL;
IF COL_LENGTH(N'dbo.product_subscriptions', N'pending_change_at') IS NULL ALTER TABLE dbo.product_subscriptions ADD pending_change_at DATETIMEOFFSET NULL;
IF COL_LENGTH(N'dbo.product_subscriptions', N'contract_starts_at') IS NULL ALTER TABLE dbo.product_subscriptions ADD contract_starts_at DATETIMEOFFSET NULL;
IF COL_LENGTH(N'dbo.product_subscriptions', N'contract_ends_at') IS NULL ALTER TABLE dbo.product_subscriptions ADD contract_ends_at DATETIMEOFFSET NULL;
IF COL_LENGTH(N'dbo.product_subscriptions', N'ended_at') IS NULL ALTER TABLE dbo.product_subscriptions ADD ended_at DATETIMEOFFSET NULL;
IF COL_LENGTH(N'dbo.product_subscriptions', N'last_stripe_event_at') IS NULL ALTER TABLE dbo.product_subscriptions ADD last_stripe_event_at DATETIMEOFFSET NULL;
IF COL_LENGTH(N'dbo.product_subscriptions', N'row_version') IS NULL ALTER TABLE dbo.product_subscriptions ADD row_version ROWVERSION;
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_ps_plan_price')
    ALTER TABLE dbo.product_subscriptions ADD CONSTRAINT FK_ps_plan_price FOREIGN KEY (plan_price_id) REFERENCES dbo.plan_prices (id);
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_ps_pending_price')
    ALTER TABLE dbo.product_subscriptions ADD CONSTRAINT FK_ps_pending_price FOREIGN KEY (pending_plan_price_id) REFERENCES dbo.plan_prices (id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ps_stripe_subscription' AND object_id = OBJECT_ID(N'dbo.product_subscriptions'))
    CREATE UNIQUE INDEX UX_ps_stripe_subscription ON dbo.product_subscriptions (stripe_subscription_id) WHERE stripe_subscription_id IS NOT NULL;
GO
-- Normalized lifecycle states (superset of the previous five; existing rows stay valid).
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_product_subscriptions_status'
           AND definition NOT LIKE N'%incomplete_expired%')
    ALTER TABLE dbo.product_subscriptions DROP CONSTRAINT CK_product_subscriptions_status;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_product_subscriptions_status')
    ALTER TABLE dbo.product_subscriptions ADD CONSTRAINT CK_product_subscriptions_status CHECK (status IN
        (N'pending', N'trialing', N'active', N'past_due', N'unpaid', N'paused', N'incomplete', N'incomplete_expired', N'canceled', N'expired'));
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ps_billing_mode')
    ALTER TABLE dbo.product_subscriptions ADD CONSTRAINT CK_ps_billing_mode CHECK (billing_mode IN (N'stripe', N'manual'));
GO

-- ---------------------------------------------------------------- add-ons
IF OBJECT_ID(N'dbo.addons', N'U') IS NULL
CREATE TABLE dbo.addons
(
    id                    UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_addons PRIMARY KEY DEFAULT NEWID(),
    code                  NVARCHAR(50)     NOT NULL CONSTRAINT UQ_addons_code UNIQUE,
    product_key           NVARCHAR(50)     NOT NULL,
    name                  NVARCHAR(100)    NOT NULL,
    description           NVARCHAR(400)    NULL,
    -- one_time_credit: grants a credit balance (e.g. AI tokens). recurring: extends entitlements while active.
    kind                  NVARCHAR(20)     NOT NULL CONSTRAINT CK_addons_kind CHECK (kind IN (N'one_time_credit', N'recurring')),
    credit_type           NVARCHAR(30)     NULL,
    credit_amount         BIGINT           NULL,
    -- Internal AI cost budget granted with the credits. NULL = derived from the org's plan ratio (budget / tokens).
    cost_budget_usd       DECIMAL(19, 8)   NULL,
    validity_months       INT              NULL,
    requires_feature_key  NVARCHAR(200)    NULL,
    is_active             BIT              NOT NULL CONSTRAINT DF_addons_active DEFAULT (1),
    is_public             BIT              NOT NULL CONSTRAINT DF_addons_public DEFAULT (1),
    is_provisional        BIT              NOT NULL CONSTRAINT DF_addons_provisional DEFAULT (0),
    stripe_product_id     NVARCHAR(255)    NULL,
    sort_order            INT              NOT NULL CONSTRAINT DF_addons_sort DEFAULT (0),
    created_at            DATETIMEOFFSET   NOT NULL CONSTRAINT DF_addons_created DEFAULT (SYSUTCDATETIME()),
    updated_at            DATETIMEOFFSET   NOT NULL CONSTRAINT DF_addons_updated DEFAULT (SYSUTCDATETIME())
);
GO
IF OBJECT_ID(N'dbo.addon_prices', N'U') IS NULL
CREATE TABLE dbo.addon_prices
(
    id                UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_addon_prices PRIMARY KEY DEFAULT NEWID(),
    addon_id          UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_addon_prices_addon REFERENCES dbo.addons (id) ON DELETE CASCADE,
    version           INT              NOT NULL,
    billing_interval  NVARCHAR(10)     NOT NULL CONSTRAINT CK_addon_prices_interval CHECK (billing_interval IN (N'one_time', N'month', N'year')),
    currency          CHAR(3)          NOT NULL,
    unit_amount_minor BIGINT           NOT NULL CONSTRAINT CK_addon_prices_amount CHECK (unit_amount_minor >= 0),
    is_active         BIT              NOT NULL CONSTRAINT DF_addon_prices_active DEFAULT (1),
    stripe_price_id   NVARCHAR(255)    NULL,
    lookup_key        NVARCHAR(200)    NOT NULL,
    effective_from    DATETIMEOFFSET   NOT NULL CONSTRAINT DF_addon_prices_from DEFAULT (SYSUTCDATETIME()),
    effective_to      DATETIMEOFFSET   NULL,
    created_at        DATETIMEOFFSET   NOT NULL CONSTRAINT DF_addon_prices_created DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT UQ_addon_prices_version UNIQUE (addon_id, billing_interval, currency, version),
    CONSTRAINT UQ_addon_prices_lookup UNIQUE (lookup_key)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_addon_prices_stripe' AND object_id = OBJECT_ID(N'dbo.addon_prices'))
    CREATE UNIQUE INDEX UX_addon_prices_stripe ON dbo.addon_prices (stripe_price_id) WHERE stripe_price_id IS NOT NULL;
GO
IF OBJECT_ID(N'dbo.addon_entitlements', N'U') IS NULL
CREATE TABLE dbo.addon_entitlements
(
    addon_id    UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_addon_entitlements_addon REFERENCES dbo.addons (id) ON DELETE CASCADE,
    feature_key NVARCHAR(200)    NOT NULL CONSTRAINT FK_addon_entitlements_feature REFERENCES dbo.features ([key]),
    -- {"enabled":true} or {"limit":n} added per unit of quantity
    value_json  NVARCHAR(MAX)    NOT NULL CONSTRAINT CK_addon_entitlements_json CHECK (ISJSON(value_json) = 1),
    CONSTRAINT PK_addon_entitlements PRIMARY KEY (addon_id, feature_key)
);
GO
IF OBJECT_ID(N'dbo.subscription_addons', N'U') IS NULL
CREATE TABLE dbo.subscription_addons
(
    id                          UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_subscription_addons PRIMARY KEY DEFAULT NEWID(),
    org_id                      UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_subscription_addons_org REFERENCES dbo.organizations (id) ON DELETE CASCADE,
    product_key                 NVARCHAR(50)     NOT NULL,
    addon_id                    UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_subscription_addons_addon REFERENCES dbo.addons (id),
    addon_price_id              UNIQUEIDENTIFIER NULL CONSTRAINT FK_subscription_addons_price REFERENCES dbo.addon_prices (id),
    quantity                    INT              NOT NULL CONSTRAINT DF_subscription_addons_qty DEFAULT (1) CONSTRAINT CK_subscription_addons_qty CHECK (quantity > 0),
    status                      NVARCHAR(20)     NOT NULL CONSTRAINT CK_subscription_addons_status CHECK (status IN (N'active', N'canceled', N'expired')),
    stripe_subscription_id      NVARCHAR(255)    NULL,
    stripe_subscription_item_id NVARCHAR(255)    NULL,
    starts_at                   DATETIMEOFFSET   NOT NULL,
    ends_at                     DATETIMEOFFSET   NULL,
    created_at                  DATETIMEOFFSET   NOT NULL CONSTRAINT DF_subscription_addons_created DEFAULT (SYSUTCDATETIME()),
    updated_at                  DATETIMEOFFSET   NOT NULL CONSTRAINT DF_subscription_addons_updated DEFAULT (SYSUTCDATETIME())
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_subscription_addons_org')
    CREATE INDEX IX_subscription_addons_org ON dbo.subscription_addons (org_id, product_key, status);
GO

-- ---------------------------------------------------------------- usage metering
IF OBJECT_ID(N'dbo.usage_counters', N'U') IS NULL
CREATE TABLE dbo.usage_counters
(
    id           UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_usage_counters PRIMARY KEY DEFAULT NEWID(),
    org_id       UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_usage_counters_org REFERENCES dbo.organizations (id) ON DELETE CASCADE,
    product_key  NVARCHAR(50)     NOT NULL,
    feature_key  NVARCHAR(200)    NOT NULL,
    period_start DATETIMEOFFSET   NOT NULL,
    period_end   DATETIMEOFFSET   NOT NULL,
    used         BIGINT           NOT NULL CONSTRAINT DF_usage_counters_used DEFAULT (0),
    reserved     BIGINT           NOT NULL CONSTRAINT DF_usage_counters_reserved DEFAULT (0),
    updated_at   DATETIMEOFFSET   NOT NULL CONSTRAINT DF_usage_counters_updated DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT UQ_usage_counters UNIQUE (org_id, product_key, feature_key, period_start),
    CONSTRAINT CK_usage_counters_nonneg CHECK (used >= 0 AND reserved >= 0)
);
GO
IF OBJECT_ID(N'dbo.usage_reservations', N'U') IS NULL
CREATE TABLE dbo.usage_reservations
(
    id                     UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_usage_reservations PRIMARY KEY DEFAULT NEWID(),
    org_id                 UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_usage_reservations_org REFERENCES dbo.organizations (id) ON DELETE CASCADE,
    product_key            NVARCHAR(50)     NOT NULL,
    feature_key            NVARCHAR(200)    NOT NULL,
    period_start           DATETIMEOFFSET   NOT NULL,
    quantity               BIGINT           NOT NULL CONSTRAINT CK_usage_reservations_qty CHECK (quantity > 0),
    from_included          BIGINT           NOT NULL CONSTRAINT DF_usage_reservations_incl DEFAULT (0),
    from_credits           BIGINT           NOT NULL CONSTRAINT DF_usage_reservations_cred DEFAULT (0),
    credit_allocations_json NVARCHAR(MAX)   NULL,
    cost_reserved_usd      DECIMAL(19, 8)   NOT NULL CONSTRAINT DF_usage_reservations_cost DEFAULT (0),
    cost_from_included_usd DECIMAL(19, 8)   NOT NULL CONSTRAINT DF_usage_reservations_cost_incl DEFAULT (0),
    committed_quantity     BIGINT           NULL,
    committed_cost_usd     DECIMAL(19, 8)   NULL,
    status                 NVARCHAR(20)     NOT NULL CONSTRAINT CK_usage_reservations_status CHECK (status IN (N'active', N'committed', N'released', N'expired')),
    idempotency_key        NVARCHAR(200)    NOT NULL,
    correlation_id         NVARCHAR(100)    NULL,
    expires_at             DATETIMEOFFSET   NOT NULL,
    created_at             DATETIMEOFFSET   NOT NULL CONSTRAINT DF_usage_reservations_created DEFAULT (SYSUTCDATETIME()),
    settled_at             DATETIMEOFFSET   NULL,
    CONSTRAINT UQ_usage_reservations_idem UNIQUE (org_id, product_key, idempotency_key)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_usage_reservations_expiry')
    CREATE INDEX IX_usage_reservations_expiry ON dbo.usage_reservations (status, expires_at);
GO
IF OBJECT_ID(N'dbo.usage_events', N'U') IS NULL
CREATE TABLE dbo.usage_events
(
    id              UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_usage_events PRIMARY KEY DEFAULT NEWID(),
    org_id          UNIQUEIDENTIFIER NOT NULL,
    product_key     NVARCHAR(50)     NOT NULL,
    feature_key     NVARCHAR(200)    NOT NULL,
    quantity        BIGINT           NOT NULL,
    -- usage | reservation_commit | adjustment
    source          NVARCHAR(30)     NOT NULL,
    period_start    DATETIMEOFFSET   NULL,
    reservation_id  UNIQUEIDENTIFIER NULL,
    idempotency_key NVARCHAR(200)    NOT NULL,
    correlation_id  NVARCHAR(100)    NULL,
    reason          NVARCHAR(400)    NULL,
    actor           NVARCHAR(200)    NULL,
    metadata_json   NVARCHAR(MAX)    NULL CONSTRAINT CK_usage_events_meta CHECK (metadata_json IS NULL OR ISJSON(metadata_json) = 1),
    occurred_at     DATETIMEOFFSET   NOT NULL,
    created_at      DATETIMEOFFSET   NOT NULL CONSTRAINT DF_usage_events_created DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT UQ_usage_events_idem UNIQUE (org_id, product_key, idempotency_key)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_usage_events_history')
    CREATE INDEX IX_usage_events_history ON dbo.usage_events (org_id, product_key, feature_key, occurred_at);
GO
-- Capacity quantities are owned by each product; it reports them here so limits can be checked and reconciled.
IF OBJECT_ID(N'dbo.capacity_snapshots', N'U') IS NULL
CREATE TABLE dbo.capacity_snapshots
(
    org_id      UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_capacity_snapshots_org REFERENCES dbo.organizations (id) ON DELETE CASCADE,
    product_key NVARCHAR(50)     NOT NULL,
    feature_key NVARCHAR(200)    NOT NULL,
    quantity    BIGINT           NOT NULL CONSTRAINT CK_capacity_snapshots_qty CHECK (quantity >= 0),
    reported_at DATETIMEOFFSET   NOT NULL,
    source      NVARCHAR(50)     NULL,
    CONSTRAINT PK_capacity_snapshots PRIMARY KEY (org_id, product_key, feature_key)
);
GO

-- ---------------------------------------------------------------- credits (purchased balances)
IF OBJECT_ID(N'dbo.credit_grants', N'U') IS NULL
CREATE TABLE dbo.credit_grants
(
    id                      UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_credit_grants PRIMARY KEY DEFAULT NEWID(),
    org_id                  UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_credit_grants_org REFERENCES dbo.organizations (id) ON DELETE CASCADE,
    product_key             NVARCHAR(50)     NOT NULL,
    credit_type             NVARCHAR(30)     NOT NULL,
    -- purchase | adjustment
    source                  NVARCHAR(20)     NOT NULL,
    addon_id                UNIQUEIDENTIFIER NULL CONSTRAINT FK_credit_grants_addon REFERENCES dbo.addons (id),
    checkout_session_id     NVARCHAR(255)    NULL,
    stripe_payment_intent_id NVARCHAR(255)   NULL,
    original_amount         BIGINT           NOT NULL CONSTRAINT CK_credit_grants_orig CHECK (original_amount > 0),
    remaining_amount        BIGINT           NOT NULL,
    reserved_amount         BIGINT           NOT NULL CONSTRAINT DF_credit_grants_reserved DEFAULT (0),
    cost_budget_usd         DECIMAL(19, 8)   NOT NULL CONSTRAINT DF_credit_grants_budget DEFAULT (0),
    cost_remaining_usd      DECIMAL(19, 8)   NOT NULL CONSTRAINT DF_credit_grants_budget_rem DEFAULT (0),
    cost_reserved_usd       DECIMAL(19, 8)   NOT NULL CONSTRAINT DF_credit_grants_budget_res DEFAULT (0),
    -- active | exhausted | expired | revoked | disputed
    status                  NVARCHAR(20)     NOT NULL,
    granted_at              DATETIMEOFFSET   NOT NULL,
    expires_at              DATETIMEOFFSET   NULL,
    idempotency_key         NVARCHAR(200)    NOT NULL CONSTRAINT UQ_credit_grants_idem UNIQUE,
    created_at              DATETIMEOFFSET   NOT NULL CONSTRAINT DF_credit_grants_created DEFAULT (SYSUTCDATETIME()),
    updated_at              DATETIMEOFFSET   NOT NULL CONSTRAINT DF_credit_grants_updated DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT CK_credit_grants_balance CHECK (remaining_amount >= 0 AND reserved_amount >= 0 AND reserved_amount <= remaining_amount),
    CONSTRAINT CK_credit_grants_cost CHECK (cost_remaining_usd >= 0 AND cost_reserved_usd >= 0)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_credit_grants_org')
    CREATE INDEX IX_credit_grants_org ON dbo.credit_grants (org_id, product_key, credit_type, status, expires_at);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_credit_grants_payment')
    CREATE INDEX IX_credit_grants_payment ON dbo.credit_grants (stripe_payment_intent_id) WHERE stripe_payment_intent_id IS NOT NULL;
GO
IF OBJECT_ID(N'dbo.credit_transactions', N'U') IS NULL
CREATE TABLE dbo.credit_transactions
(
    id              UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_credit_transactions PRIMARY KEY DEFAULT NEWID(),
    org_id          UNIQUEIDENTIFIER NOT NULL,
    product_key     NVARCHAR(50)     NOT NULL,
    grant_id        UNIQUEIDENTIFIER NULL,
    -- grant | consume | expire | refund_revoke | dispute_revoke | dispute_restore | adjustment
    type            NVARCHAR(30)     NOT NULL,
    amount          BIGINT           NOT NULL,
    cost_usd        DECIMAL(19, 8)   NULL,
    reference_type  NVARCHAR(50)     NULL,
    reference_id    NVARCHAR(255)    NULL,
    idempotency_key NVARCHAR(200)    NULL,
    metadata_json   NVARCHAR(MAX)    NULL CONSTRAINT CK_credit_transactions_meta CHECK (metadata_json IS NULL OR ISJSON(metadata_json) = 1),
    created_at      DATETIMEOFFSET   NOT NULL CONSTRAINT DF_credit_transactions_created DEFAULT (SYSUTCDATETIME())
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_credit_transactions_org')
    CREATE INDEX IX_credit_transactions_org ON dbo.credit_transactions (org_id, product_key, created_at);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_credit_transactions_idem')
    CREATE UNIQUE INDEX UX_credit_transactions_idem ON dbo.credit_transactions (idempotency_key) WHERE idempotency_key IS NOT NULL;
GO

-- ---------------------------------------------------------------- AI cost management
IF OBJECT_ID(N'dbo.ai_model_pricing', N'U') IS NULL
CREATE TABLE dbo.ai_model_pricing
(
    id                           UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ai_model_pricing PRIMARY KEY DEFAULT NEWID(),
    provider                     NVARCHAR(50)     NOT NULL,
    model                        NVARCHAR(100)    NOT NULL,
    deployment                   NVARCHAR(100)    NULL,
    currency                     CHAR(3)          NOT NULL,
    input_price_per_million      DECIMAL(19, 8)   NOT NULL,
    output_price_per_million     DECIMAL(19, 8)   NOT NULL,
    cached_input_price_per_million DECIMAL(19, 8) NULL,
    extra_pricing_json           NVARCHAR(MAX)    NULL CONSTRAINT CK_ai_model_pricing_extra CHECK (extra_pricing_json IS NULL OR ISJSON(extra_pricing_json) = 1),
    -- Normalization: billable tokens = input*w_in + output*w_out + cached*w_cached (rounded up).
    input_weight                 DECIMAL(9, 4)    NOT NULL CONSTRAINT DF_ai_model_pricing_w_in DEFAULT (1),
    output_weight                DECIMAL(9, 4)    NOT NULL CONSTRAINT DF_ai_model_pricing_w_out DEFAULT (1),
    cached_input_weight          DECIMAL(9, 4)    NOT NULL CONSTRAINT DF_ai_model_pricing_w_cached DEFAULT (1),
    effective_from               DATETIMEOFFSET   NOT NULL,
    effective_to                 DATETIMEOFFSET   NULL,
    notes                        NVARCHAR(400)    NULL,
    created_at                   DATETIMEOFFSET   NOT NULL CONSTRAINT DF_ai_model_pricing_created DEFAULT (SYSUTCDATETIME())
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_model_pricing_model')
    CREATE INDEX IX_ai_model_pricing_model ON dbo.ai_model_pricing (provider, model, effective_from);
GO
IF OBJECT_ID(N'dbo.ai_usage_events', N'U') IS NULL
CREATE TABLE dbo.ai_usage_events
(
    id                  UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ai_usage_events PRIMARY KEY DEFAULT NEWID(),
    org_id              UNIQUEIDENTIFIER NOT NULL,
    product_key         NVARCHAR(50)     NOT NULL,
    agent_id            NVARCHAR(100)    NULL,
    operation           NVARCHAR(100)    NOT NULL,
    provider            NVARCHAR(50)     NOT NULL,
    model               NVARCHAR(100)    NOT NULL,
    deployment          NVARCHAR(100)    NULL,
    input_tokens        BIGINT           NOT NULL,
    output_tokens       BIGINT           NOT NULL,
    cached_input_tokens BIGINT           NOT NULL CONSTRAINT DF_ai_usage_cached DEFAULT (0),
    reasoning_tokens    BIGINT           NULL,
    raw_usage_json      NVARCHAR(MAX)    NULL CONSTRAINT CK_ai_usage_raw CHECK (raw_usage_json IS NULL OR ISJSON(raw_usage_json) = 1),
    billable_tokens     BIGINT           NOT NULL,
    estimated_cost      DECIMAL(19, 8)   NULL,
    currency            CHAR(3)          NULL,
    pricing_id          UNIQUEIDENTIFIER NULL,
    reservation_id      UNIQUEIDENTIFIER NULL,
    correlation_id      NVARCHAR(100)    NULL,
    idempotency_key     NVARCHAR(200)    NOT NULL,
    occurred_at         DATETIMEOFFSET   NOT NULL,
    created_at          DATETIMEOFFSET   NOT NULL CONSTRAINT DF_ai_usage_created DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT UQ_ai_usage_idem UNIQUE (org_id, product_key, idempotency_key)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_usage_org')
    CREATE INDEX IX_ai_usage_org ON dbo.ai_usage_events (org_id, product_key, occurred_at);
GO
IF OBJECT_ID(N'dbo.ai_cost_counters', N'U') IS NULL
CREATE TABLE dbo.ai_cost_counters
(
    id            UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ai_cost_counters PRIMARY KEY DEFAULT NEWID(),
    org_id        UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_ai_cost_counters_org REFERENCES dbo.organizations (id) ON DELETE CASCADE,
    product_key   NVARCHAR(50)     NOT NULL,
    period_start  DATETIMEOFFSET   NOT NULL,
    period_end    DATETIMEOFFSET   NOT NULL,
    cost_used     DECIMAL(19, 8)   NOT NULL CONSTRAINT DF_ai_cost_used DEFAULT (0),
    cost_reserved DECIMAL(19, 8)   NOT NULL CONSTRAINT DF_ai_cost_reserved DEFAULT (0),
    updated_at    DATETIMEOFFSET   NOT NULL CONSTRAINT DF_ai_cost_updated DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT UQ_ai_cost_counters UNIQUE (org_id, product_key, period_start),
    CONSTRAINT CK_ai_cost_nonneg CHECK (cost_used >= 0 AND cost_reserved >= 0)
);
GO

-- ---------------------------------------------------------------- Stripe integration
IF OBJECT_ID(N'dbo.stripe_webhook_events', N'U') IS NULL
CREATE TABLE dbo.stripe_webhook_events
(
    id                UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_stripe_webhook_events PRIMARY KEY DEFAULT NEWID(),
    stripe_event_id   NVARCHAR(255)    NOT NULL CONSTRAINT UQ_stripe_webhook_events_event UNIQUE,
    type              NVARCHAR(100)    NOT NULL,
    livemode          BIT              NOT NULL,
    api_version       NVARCHAR(50)     NULL,
    stripe_created_at DATETIMEOFFSET   NOT NULL,
    payload           NVARCHAR(MAX)    NOT NULL,
    -- received | processing | processed | ignored | failed
    status            NVARCHAR(20)     NOT NULL,
    attempts          INT              NOT NULL CONSTRAINT DF_stripe_webhook_attempts DEFAULT (0),
    last_error        NVARCHAR(2000)   NULL,
    org_id            UNIQUEIDENTIFIER NULL,
    received_at       DATETIMEOFFSET   NOT NULL CONSTRAINT DF_stripe_webhook_received DEFAULT (SYSUTCDATETIME()),
    processed_at      DATETIMEOFFSET   NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_stripe_webhook_events_status')
    CREATE INDEX IX_stripe_webhook_events_status ON dbo.stripe_webhook_events (status, received_at);
GO
IF OBJECT_ID(N'dbo.billing_events', N'U') IS NULL
CREATE TABLE dbo.billing_events
(
    id              UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_billing_events PRIMARY KEY DEFAULT NEWID(),
    org_id          UNIQUEIDENTIFIER NULL,
    product_key     NVARCHAR(50)     NULL,
    type            NVARCHAR(100)    NOT NULL,
    subscription_id UNIQUEIDENTIFIER NULL,
    actor           NVARCHAR(200)    NULL,
    stripe_event_id NVARCHAR(255)    NULL,
    correlation_id  NVARCHAR(100)    NULL,
    data_json       NVARCHAR(MAX)    NOT NULL CONSTRAINT CK_billing_events_data CHECK (ISJSON(data_json) = 1),
    created_at      DATETIMEOFFSET   NOT NULL CONSTRAINT DF_billing_events_created DEFAULT (SYSUTCDATETIME())
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_billing_events_org')
    CREATE INDEX IX_billing_events_org ON dbo.billing_events (org_id, created_at);
GO
IF OBJECT_ID(N'dbo.billing_invoices', N'U') IS NULL
CREATE TABLE dbo.billing_invoices
(
    id                     UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_billing_invoices PRIMARY KEY DEFAULT NEWID(),
    org_id                 UNIQUEIDENTIFIER NOT NULL,
    product_key            NVARCHAR(50)     NULL,
    stripe_invoice_id      NVARCHAR(255)    NOT NULL CONSTRAINT UQ_billing_invoices_stripe UNIQUE,
    stripe_subscription_id NVARCHAR(255)    NULL,
    number                 NVARCHAR(100)    NULL,
    status                 NVARCHAR(30)     NOT NULL,
    currency               CHAR(3)          NOT NULL,
    amount_due_minor       BIGINT           NOT NULL,
    amount_paid_minor      BIGINT           NOT NULL,
    hosted_invoice_url     NVARCHAR(1000)   NULL,
    invoice_pdf_url        NVARCHAR(1000)   NULL,
    period_start           DATETIMEOFFSET   NULL,
    period_end             DATETIMEOFFSET   NULL,
    stripe_created_at      DATETIMEOFFSET   NOT NULL,
    created_at             DATETIMEOFFSET   NOT NULL CONSTRAINT DF_billing_invoices_created DEFAULT (SYSUTCDATETIME()),
    updated_at             DATETIMEOFFSET   NOT NULL CONSTRAINT DF_billing_invoices_updated DEFAULT (SYSUTCDATETIME())
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_billing_invoices_org')
    CREATE INDEX IX_billing_invoices_org ON dbo.billing_invoices (org_id, stripe_created_at);
GO
IF OBJECT_ID(N'dbo.billing_checkout_sessions', N'U') IS NULL
CREATE TABLE dbo.billing_checkout_sessions
(
    id                 UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_billing_checkout_sessions PRIMARY KEY DEFAULT NEWID(),
    org_id             UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_billing_checkout_org REFERENCES dbo.organizations (id) ON DELETE CASCADE,
    product_key        NVARCHAR(50)     NOT NULL,
    -- subscription | addon
    kind               NVARCHAR(20)     NOT NULL,
    plan_price_id      UNIQUEIDENTIFIER NULL CONSTRAINT FK_billing_checkout_plan_price REFERENCES dbo.plan_prices (id),
    addon_price_id     UNIQUEIDENTIFIER NULL CONSTRAINT FK_billing_checkout_addon_price REFERENCES dbo.addon_prices (id),
    quantity           INT              NOT NULL CONSTRAINT DF_billing_checkout_qty DEFAULT (1),
    stripe_session_id  NVARCHAR(255)    NULL,
    -- open | completed | expired | failed
    status             NVARCHAR(20)     NOT NULL,
    created_by_user_id UNIQUEIDENTIFIER NULL,
    created_at         DATETIMEOFFSET   NOT NULL CONSTRAINT DF_billing_checkout_created DEFAULT (SYSUTCDATETIME()),
    completed_at       DATETIMEOFFSET   NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_billing_checkout_stripe')
    CREATE UNIQUE INDEX UX_billing_checkout_stripe ON dbo.billing_checkout_sessions (stripe_session_id) WHERE stripe_session_id IS NOT NULL;
GO
