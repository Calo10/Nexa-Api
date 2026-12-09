-- 013: NextHire 14-day free trial + permanent removal of the obsolete NextHire test plans (Phase 9.1.B scope freeze).
-- * Trial = generic Nexa product trial (TrialService): manual, card-less, status trialing, never renews, never converts automatically.
--   Plan nexthire_trial is never public and has no price. Every feature is explicit (restrictive default), nothing is inherited from paid plans.
-- * The approved plans nexthire_starter / nexthire_professional / nexthire_business and their prices are NOT touched.
-- * Legacy test plans free / starter / growth / pro are deleted only if nothing references them (the script stops otherwise).
SET XACT_ABORT ON;
GO

-- 1) Trial plan -----------------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT 1 FROM dbo.plans WHERE [key] = N'nexthire_trial')
    INSERT INTO dbo.plans ([key], name, interval, currency, price_cents, trial_days, is_active, product_key, is_public, is_custom, tier_rank, description, updated_at)
    VALUES (N'nexthire_trial', N'Free trial', N'month', 'USD', 0, 14, 1, N'nexthire', 0, 0, 0,
            N'NextHire 14-day free trial (no card, no renewal, no automatic conversion). Allowances cover the whole trial.', SYSUTCDATETIME());
GO

DECLARE @trial TABLE (feature_key NVARCHAR(200), value_json NVARCHAR(100));
INSERT INTO @trial VALUES
    -- Approved allowances
    (N'nexthire.users.recruiter.max',                N'{"limit":1}'),
    (N'nexthire.jobs.active.max',                    N'{"limit":3}'),
    (N'nexthire.candidates.total.max',               N'{"limit":100}'),
    (N'nexthire.ai.tokens.monthly',                  N'{"limit":500000}'),
    (N'nexthire.messaging.email.monthly',            N'{"limit":100}'),
    (N'nexthire.messaging.whatsapp.monthly',         N'{"limit":25}'),
    -- Included: recruitment pipeline, resume analysis, messaging templates, and the core recruiting screens they need
    (N'nexthire.pipelines.kanban.enabled',           N'{"enabled":true}'),
    (N'nexthire.jobs.management.enabled',            N'{"enabled":true}'),
    (N'nexthire.candidates.management.enabled',      N'{"enabled":true}'),
    (N'nexthire.candidates.notes_history.enabled',   N'{"enabled":true}'),
    (N'nexthire.candidates.resume_import.enabled',   N'{"enabled":true}'),
    (N'nexthire.candidates.export.enabled',          N'{"enabled":true}'),
    (N'nexthire.tasks.enabled',                      N'{"enabled":true}'),
    (N'nexthire.analytics.basic.enabled',            N'{"enabled":true}'),
    (N'nexthire.ai.enabled',                         N'{"enabled":true}'),
    (N'nexthire.ai.resume_parsing.enabled',          N'{"enabled":true}'),
    (N'nexthire.ai.candidate_scoring.enabled',       N'{"enabled":true}'),
    (N'nexthire.ai.candidate_summary.enabled',       N'{"enabled":true}'),
    (N'nexthire.messaging.email_templates.max',      N'{"limit":5}'),
    (N'nexthire.messaging.whatsapp_templates.max',   N'{"limit":3}'),
    (N'nexthire.messaging.whatsapp.numbers.max',     N'{"limit":1}'),
    (N'nexthire.jobs.archived.unlimited',            N'{"enabled":true}'),
    (N'nexthire.hires.completed.unlimited',          N'{"enabled":true}'),
    -- Excluded: automated workflows (and AI agents, which run automated conversations)
    (N'nexthire.automation.enabled',                 N'{"enabled":false}'),
    (N'nexthire.automation.workflows.active.max',    N'{"limit":0}'),
    (N'nexthire.automation.executions.monthly',      N'{"limit":0}'),
    (N'nexthire.ai.agents.enabled',                  N'{"enabled":false}'),
    -- Internal cost protection: 500k tokens of gpt-5-mini output cost at most $1.00 (see the report for the full estimate)
    (N'nexthire.ai.budget.monthly',                  N'{"limit":1.25}');
INSERT INTO dbo.plan_features (plan_id, feature_key, value_json)
SELECT p.id, f.[key],
       COALESCE(t.value_json, CASE WHEN f.value_type = N'boolean' THEN N'{"enabled":false}' ELSE N'{"limit":0}' END)
FROM dbo.plans p
JOIN dbo.features f ON f.product_key = N'nexthire'
LEFT JOIN @trial t ON t.feature_key = f.[key]
WHERE p.[key] = N'nexthire_trial'
  AND NOT EXISTS (SELECT 1 FROM dbo.plan_features pf WHERE pf.plan_id = p.id AND pf.feature_key = f.[key]);
GO

IF NOT EXISTS (SELECT 1 FROM dbo.product_trial_policies WHERE product_key = N'nexthire')
    INSERT INTO dbo.product_trial_policies (product_key, plan_key, duration_days, is_enabled, require_verified_email, max_trials_per_identity, notes, updated_by)
    VALUES (N'nexthire', N'nexthire_trial', 14, 1, 1, 1, N'Approved 14-day trial: 1 recruiter, 3 jobs, 100 candidates, 500k AI tokens, 100 emails, 25 WhatsApp; no card, no renewal.', N'script:013');
GO

-- 2) Remove the obsolete NextHire test plans ----------------------------------------------------------------
IF EXISTS (SELECT 1 FROM dbo.plans p WHERE p.product_key = N'nexthire' AND p.[key] IN (N'free', N'starter', N'growth', N'pro')
           AND (EXISTS (SELECT 1 FROM dbo.product_subscriptions s WHERE s.plan_id = p.id) OR EXISTS (SELECT 1 FROM dbo.subscriptions s WHERE s.plan_id = p.id)))
    THROW 51013, 'A legacy NextHire plan is still referenced by a subscription; nothing was deleted.', 1;
GO
BEGIN TRAN;
DELETE pf FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.product_key = N'nexthire' AND p.[key] IN (N'free', N'starter', N'growth', N'pro');
DELETE pp FROM dbo.plan_prices pp JOIN dbo.plans p ON p.id = pp.plan_id WHERE p.product_key = N'nexthire' AND p.[key] IN (N'free', N'starter', N'growth', N'pro');
DELETE FROM dbo.plans WHERE product_key = N'nexthire' AND [key] IN (N'free', N'starter', N'growth', N'pro');
COMMIT;
GO
