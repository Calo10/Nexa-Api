-- =====================================================================================================
-- NexaCore billing — Phase 2 (005): billing administration console.
--   * dbo.platform_admin_permissions: explicit billing grants for platform administrators (dbo.platform_admins, owned by the
--     Nexa admin console). Role defaults live in code (superadmin = all billing permissions; admin = read-only; viewer = dashboard/catalog).
--     Grants are only written by an operator (Nexa-Web/server CLI `grant-billing`), never by the API, so nobody can grant themselves.
--   * dbo.billing_mrr_snapshots: daily contracted MRR per product/plan/interval, written by the billing maintenance worker, so the
--     console can show MRR evolution from the first snapshot onwards (no history is fabricated).
--   * Indexes for the console's server-side filtering/pagination.
-- Additive and idempotent: re-running changes nothing. No existing data is modified.
-- =====================================================================================================
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.platform_admins', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.platform_admin_permissions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.platform_admin_permissions
    (
        admin_id    UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_platform_admin_permissions_admin REFERENCES dbo.platform_admins (id) ON DELETE CASCADE,
        permission  NVARCHAR(100)    NOT NULL,
        granted_by  NVARCHAR(320)    NOT NULL,
        reason      NVARCHAR(400)    NULL,
        granted_at  DATETIMEOFFSET   NOT NULL CONSTRAINT DF_platform_admin_permissions_granted DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_platform_admin_permissions PRIMARY KEY (admin_id, permission),
        CONSTRAINT CK_platform_admin_permissions_billing CHECK (permission LIKE N'billing.%')
    );
END
GO

IF OBJECT_ID(N'dbo.billing_mrr_snapshots', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.billing_mrr_snapshots
    (
        snapshot_date      DATE             NOT NULL,
        product_key        NVARCHAR(50)     NOT NULL,
        plan_key           NVARCHAR(100)    NOT NULL,
        billing_interval   NVARCHAR(10)     NOT NULL,
        currency           CHAR(3)          NOT NULL,
        subscriptions      INT              NOT NULL,
        plan_mrr_minor     BIGINT           NOT NULL,
        addon_mrr_minor    BIGINT           NOT NULL,
        created_at         DATETIMEOFFSET   NOT NULL CONSTRAINT DF_billing_mrr_snapshots_created DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_billing_mrr_snapshots PRIMARY KEY (snapshot_date, product_key, plan_key, billing_interval, currency)
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_billing_invoices_created' AND object_id = OBJECT_ID(N'dbo.billing_invoices'))
    CREATE INDEX IX_billing_invoices_created ON dbo.billing_invoices (stripe_created_at) INCLUDE (org_id, product_key, status, currency, amount_due_minor, amount_paid_minor);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_usage_events_occurred' AND object_id = OBJECT_ID(N'dbo.ai_usage_events'))
    CREATE INDEX IX_ai_usage_events_occurred ON dbo.ai_usage_events (occurred_at) INCLUDE (org_id, product_key, provider, model, deployment, agent_id, operation,
        input_tokens, output_tokens, cached_input_tokens, billable_tokens, estimated_cost);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_stripe_webhook_events_received' AND object_id = OBJECT_ID(N'dbo.stripe_webhook_events'))
    CREATE INDEX IX_stripe_webhook_events_received ON dbo.stripe_webhook_events (received_at) INCLUDE (type, status, attempts, processed_at);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_billing_events_type_created' AND object_id = OBJECT_ID(N'dbo.billing_events'))
    CREATE INDEX IX_billing_events_type_created ON dbo.billing_events (type, created_at) INCLUDE (org_id, product_key);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_audit_log_created' AND object_id = OBJECT_ID(N'dbo.audit_log'))
    CREATE INDEX IX_audit_log_created ON dbo.audit_log (created_at) INCLUDE (org_id, action, entity_type);
GO
