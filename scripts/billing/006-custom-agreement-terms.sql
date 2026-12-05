-- =====================================================================================================
-- NexaCore billing — Phase 2.1 (006): negotiated Enterprise agreement terms.
--   * dbo.custom_agreements: one negotiated agreement for one organization and product (the private plan created for it
--     carries entitlements; the base line item is its plan price). idempotency_key makes creation retry-safe.
--   * dbo.custom_agreement_items: recurring line items (base license, additional users, add-ons, other), versioned per item_key.
--     Version 1 rows are the initial terms; later versions belong to a scheduled price change.
--   * dbo.custom_agreement_discounts: fixed / percentage discounts (once, N billing cycles or forever) starting with the first paid
--     cycle or at an explicit date. stripe_coupon_id is deterministic, so retries never create a second coupon.
--   * dbo.custom_agreement_price_changes: future pricing changes, applied by a Stripe subscription schedule.
-- Additive and idempotent: re-running changes nothing. No existing data is modified.
-- =====================================================================================================
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.custom_agreements', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.custom_agreements
    (
        id                      UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_custom_agreements PRIMARY KEY,
        org_id                  UNIQUEIDENTIFIER NOT NULL,
        product_key             NVARCHAR(50)     NOT NULL,
        plan_id                 UNIQUEIDENTIFIER NULL,
        name                    NVARCHAR(200)    NOT NULL,
        billing_mode            NVARCHAR(20)     NOT NULL,
        billing_interval        NVARCHAR(10)     NOT NULL,
        currency                CHAR(3)          NOT NULL,
        status                  NVARCHAR(30)     NOT NULL,
        base_plan_key           NVARCHAR(100)    NULL,
        entitlements_json       NVARCHAR(MAX)    NULL,
        contract_starts_at      DATETIMEOFFSET   NULL,
        contract_ends_at        DATETIMEOFFSET   NULL,
        days_until_due          INT              NOT NULL CONSTRAINT DF_custom_agreements_due DEFAULT (30),
        billing_email           NVARCHAR(320)    NULL,
        activated_at            DATETIMEOFFSET   NULL,
        stripe_customer_id      NVARCHAR(100)    NULL,
        stripe_subscription_id  NVARCHAR(100)    NULL,
        stripe_schedule_id      NVARCHAR(100)    NULL,
        idempotency_key         NVARCHAR(200)    NOT NULL,
        request_hash            CHAR(64)         NOT NULL,
        reason                  NVARCHAR(400)    NOT NULL,
        created_by              NVARCHAR(320)    NOT NULL,
        created_at              DATETIMEOFFSET   NOT NULL CONSTRAINT DF_custom_agreements_created DEFAULT (SYSUTCDATETIME()),
        updated_at              DATETIMEOFFSET   NOT NULL CONSTRAINT DF_custom_agreements_updated DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT UQ_custom_agreements_idempotency UNIQUE (idempotency_key),
        CONSTRAINT CK_custom_agreements_mode CHECK (billing_mode IN (N'manual', N'stripe', N'checkout')),
        CONSTRAINT CK_custom_agreements_interval CHECK (billing_interval IN (N'month', N'year')),
        CONSTRAINT CK_custom_agreements_status CHECK (status IN (N'draft', N'pending_activation', N'active', N'canceled', N'ended'))
    );
    CREATE INDEX IX_custom_agreements_org ON dbo.custom_agreements (org_id, product_key);
    CREATE INDEX IX_custom_agreements_plan ON dbo.custom_agreements (plan_id);
    CREATE INDEX IX_custom_agreements_subscription ON dbo.custom_agreements (stripe_subscription_id) WHERE stripe_subscription_id IS NOT NULL;
END
GO

IF OBJECT_ID(N'dbo.custom_agreement_price_changes', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.custom_agreement_price_changes
    (
        id               UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_custom_agreement_price_changes PRIMARY KEY,
        agreement_id     UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_custom_agreement_price_changes_agreement REFERENCES dbo.custom_agreements (id),
        change_key       NVARCHAR(64)     NOT NULL,
        effective_at     DATETIMEOFFSET   NOT NULL,
        applies_at       DATETIMEOFFSET   NULL,
        status           NVARCHAR(20)     NOT NULL,
        idempotency_key  NVARCHAR(200)    NULL,
        reason           NVARCHAR(400)    NOT NULL,
        created_by       NVARCHAR(320)    NOT NULL,
        created_at       DATETIMEOFFSET   NOT NULL CONSTRAINT DF_custom_agreement_price_changes_created DEFAULT (SYSUTCDATETIME()),
        canceled_at      DATETIMEOFFSET   NULL,
        CONSTRAINT UQ_custom_agreement_price_changes_key UNIQUE (agreement_id, change_key),
        CONSTRAINT CK_custom_agreement_price_changes_status CHECK (status IN (N'pending', N'scheduled', N'canceled'))
    );
    CREATE UNIQUE INDEX UX_custom_agreement_price_changes_idem ON dbo.custom_agreement_price_changes (agreement_id, idempotency_key) WHERE idempotency_key IS NOT NULL;
END
GO

IF OBJECT_ID(N'dbo.custom_agreement_items', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.custom_agreement_items
    (
        id                 UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_custom_agreement_items PRIMARY KEY,
        agreement_id       UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_custom_agreement_items_agreement REFERENCES dbo.custom_agreements (id),
        item_key           NVARCHAR(64)     NOT NULL,
        version            INT              NOT NULL,
        kind               NVARCHAR(20)     NOT NULL,
        description        NVARCHAR(200)    NOT NULL,
        unit_amount_minor  BIGINT           NOT NULL,
        quantity           INT              NOT NULL,
        addon_code         NVARCHAR(100)    NULL,
        sort_order         INT              NOT NULL CONSTRAINT DF_custom_agreement_items_sort DEFAULT (0),
        price_change_id    UNIQUEIDENTIFIER NULL CONSTRAINT FK_custom_agreement_items_change REFERENCES dbo.custom_agreement_price_changes (id),
        plan_price_id      UNIQUEIDENTIFIER NULL,
        stripe_product_id  NVARCHAR(100)    NULL,
        stripe_price_id    NVARCHAR(100)    NULL,
        created_at         DATETIMEOFFSET   NOT NULL CONSTRAINT DF_custom_agreement_items_created DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT UQ_custom_agreement_items_version UNIQUE (agreement_id, item_key, version),
        CONSTRAINT CK_custom_agreement_items_kind CHECK (kind IN (N'base', N'seats', N'addon', N'other')),
        CONSTRAINT CK_custom_agreement_items_amount CHECK (unit_amount_minor >= 0 AND quantity >= 0)
    );
END
GO

IF OBJECT_ID(N'dbo.custom_agreement_discounts', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.custom_agreement_discounts
    (
        id                 UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_custom_agreement_discounts PRIMARY KEY,
        agreement_id       UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_custom_agreement_discounts_agreement REFERENCES dbo.custom_agreements (id),
        discount_key       NVARCHAR(64)     NOT NULL,
        description        NVARCHAR(200)    NULL,
        discount_type      NVARCHAR(10)     NOT NULL,
        amount_off_minor   BIGINT           NULL,
        percent_off        DECIMAL(5,2)     NULL,
        duration           NVARCHAR(10)     NOT NULL,
        duration_cycles    INT              NULL,
        starts             NVARCHAR(20)     NOT NULL,
        starts_at          DATETIMEOFFSET   NULL,
        sort_order         INT              NOT NULL CONSTRAINT DF_custom_agreement_discounts_sort DEFAULT (0),
        stripe_coupon_id   NVARCHAR(100)    NULL,
        effective_from     DATETIMEOFFSET   NULL,
        effective_until    DATETIMEOFFSET   NULL,
        created_at         DATETIMEOFFSET   NOT NULL CONSTRAINT DF_custom_agreement_discounts_created DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT UQ_custom_agreement_discounts_key UNIQUE (agreement_id, discount_key),
        CONSTRAINT CK_custom_agreement_discounts_type CHECK (discount_type IN (N'fixed', N'percent')),
        CONSTRAINT CK_custom_agreement_discounts_duration CHECK (duration IN (N'once', N'repeating', N'forever')),
        CONSTRAINT CK_custom_agreement_discounts_starts CHECK (starts IN (N'first_paid_cycle', N'date'))
    );
END
GO
