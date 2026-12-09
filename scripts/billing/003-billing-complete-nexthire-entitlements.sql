-- =====================================================================================================
-- NexaCore billing — Phase 1.1 (003): complete NextHire commercial entitlements + recurring add-ons.
--
-- Source: commercial decisions approved 2026-12-05 (docs/billing/commercial-matrix.md). Generated from one table.
-- * Adds only capability keys that had no equivalent in the catalog (34). Platform guarantees (data encryption,
--   tenant isolation, data export & deletion) are not entitlements and get no key.
-- * Sets an explicit value for EVERY NextHire feature on the three public plans ({"enabled":false} / {"limit":0}
--   when not included, {"limit":-1} = unlimited). Existing values are updated only when they differ.
-- * Recurring add-ons (monthly, USD) extend capacity entitlements per unit; they are created UNPUBLISHED
--   (is_public = 0) until commercial release is approved. AI Boost add-ons are not touched.
-- * Rollout status changes only for features verified in the NextHire code (docs/billing/nexthire-feature-availability.md).
-- Additive and idempotent: no deletes, no schema changes; re-running it changes nothing.
-- =====================================================================================================
SET XACT_ABORT ON;
BEGIN TRANSACTION;

-- 1) New feature keys ----------------------------------------------------------------------------------
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.org.departments.max') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.org.departments.max', N'Departments', N'nexthire', N'Departments', N'core', N'capacity', N'departments', NULL, N'planned', 1, 1160);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.org.locations.max') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.org.locations.max', N'Hiring locations', N'nexthire', N'Hiring locations', N'core', N'capacity', N'locations', NULL, N'planned', 1, 1170);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.messaging.email_templates.max') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.messaging.email_templates.max', N'Email templates', N'nexthire', N'Email templates', N'messaging', N'capacity', N'templates', NULL, N'planned', 1, 1180);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.messaging.whatsapp_templates.max') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.messaging.whatsapp_templates.max', N'WhatsApp templates', N'nexthire', N'WhatsApp templates', N'messaging', N'capacity', N'templates', NULL, N'planned', 1, 1190);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.jobs.management.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.jobs.management.enabled', N'Job management', N'nexthire', N'Job management', N'core', N'boolean', NULL, NULL, N'planned', 1, 1250);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.hires.completed.unlimited') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.hires.completed.unlimited', N'Unlimited completed hires', N'nexthire', N'Unlimited completed hires', N'core', N'boolean', NULL, NULL, N'planned', 1, 1270);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.candidates.management.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.candidates.management.enabled', N'Candidate management', N'nexthire', N'Candidate management', N'core', N'boolean', NULL, NULL, N'planned', 1, 1280);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.pipelines.kanban.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.pipelines.kanban.enabled', N'Kanban pipelines', N'nexthire', N'Kanban pipelines', N'core', N'boolean', NULL, NULL, N'planned', 1, 1290);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.candidates.notes_history.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.candidates.notes_history.enabled', N'Candidate notes and history', N'nexthire', N'Candidate notes and history', N'core', N'boolean', NULL, NULL, N'planned', 1, 1300);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.tasks.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.tasks.enabled', N'Task management', N'nexthire', N'Task management', N'core', N'boolean', NULL, NULL, N'planned', 1, 1310);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.candidates.resume_import.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.candidates.resume_import.enabled', N'Resume import', N'nexthire', N'Resume import', N'core', N'boolean', NULL, NULL, N'planned', 1, 1320);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.candidates.export.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.candidates.export.enabled', N'Candidate export', N'nexthire', N'Candidate export', N'core', N'boolean', NULL, NULL, N'planned', 1, 1330);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.candidates.duplicate_detection.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.candidates.duplicate_detection.enabled', N'Duplicate candidate detection', N'nexthire', N'Duplicate candidate detection', N'core', N'boolean', NULL, NULL, N'planned', 1, 1340);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.messaging.inbox.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.messaging.inbox.enabled', N'Messaging inbox', N'nexthire', N'Messaging inbox', N'messaging', N'boolean', NULL, NULL, N'planned', 1, 1400);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.messaging.conversation_history.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.messaging.conversation_history.enabled', N'Conversation history', N'nexthire', N'Conversation history', N'messaging', N'boolean', NULL, NULL, N'planned', 1, 1410);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.sourcing.dashboard.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.sourcing.dashboard.enabled', N'Sourcing dashboard', N'nexthire', N'Sourcing dashboard', N'sourcing', N'boolean', NULL, NULL, N'planned', 1, 1420);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.sourcing.manual.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.sourcing.manual.enabled', N'Manual sourcing', N'nexthire', N'Manual sourcing', N'sourcing', N'boolean', NULL, NULL, N'planned', 1, 1450);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.notifications.basic.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.notifications.basic.enabled', N'Basic notifications', N'nexthire', N'Basic notifications', N'core', N'boolean', NULL, NULL, N'planned', 1, 1470);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.security.rbac.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.security.rbac.enabled', N'Role-based access control', N'nexthire', N'Role-based access control', N'security', N'boolean', NULL, NULL, N'planned', 1, 1490);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.security.audit_logs.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.security.audit_logs.enabled', N'Basic audit logs', N'nexthire', N'Basic audit logs', N'security', N'boolean', NULL, NULL, N'planned', 1, 1500);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.candidates.bulk_actions.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.candidates.bulk_actions.enabled', N'Bulk candidate actions', N'nexthire', N'Bulk candidate actions', N'core', N'boolean', NULL, NULL, N'planned', 1, 1520);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.jobs.approval_workflows.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.jobs.approval_workflows.enabled', N'Job approval workflows', N'nexthire', N'Job approval workflows', N'core', N'boolean', NULL, NULL, N'planned', 1, 1530);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.jobs.screening_questions.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.jobs.screening_questions.enabled', N'Custom screening questions per job', N'nexthire', N'Custom screening questions per job', N'core', N'boolean', NULL, NULL, N'planned', 1, 1540);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.ai.candidate_ranking.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.ai.candidate_ranking.enabled', N'AI candidate ranking', N'nexthire', N'AI candidate ranking', N'ai', N'boolean', NULL, NULL, N'planned', 1, 1580);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.messaging.advanced_analytics.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.messaging.advanced_analytics.enabled', N'Advanced messaging analytics', N'nexthire', N'Advanced messaging analytics', N'messaging', N'boolean', NULL, NULL, N'planned', 1, 1670);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.automation.stage_based.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.automation.stage_based.enabled', N'Stage-based automation', N'nexthire', N'Stage-based automation', N'automation', N'boolean', NULL, NULL, N'planned', 1, 1720);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.automation.task_creation.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.automation.task_creation.enabled', N'Automatic task creation', N'nexthire', N'Automatic task creation', N'automation', N'boolean', NULL, NULL, N'planned', 1, 1730);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.automation.candidate_communication.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.automation.candidate_communication.enabled', N'Automated candidate communication', N'nexthire', N'Automated candidate communication', N'automation', N'boolean', NULL, NULL, N'planned', 1, 1740);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.automation.recruiter_assignment.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.automation.recruiter_assignment.enabled', N'Automatic recruiter assignment', N'nexthire', N'Automatic recruiter assignment', N'automation', N'boolean', NULL, NULL, N'planned', 1, 1760);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.analytics.conversion_funnel.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.analytics.conversion_funnel.enabled', N'Conversion funnel analytics', N'nexthire', N'Conversion funnel analytics', N'analytics', N'boolean', NULL, NULL, N'planned', 1, 1790);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.ai.agents.advanced_analytics.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.ai.agents.advanced_analytics.enabled', N'Advanced AI agent analytics', N'nexthire', N'Advanced AI agent analytics', N'ai', N'boolean', NULL, NULL, N'planned', 1, 1840);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.analytics.cost_per_hire.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.analytics.cost_per_hire.enabled', N'Cost-per-hire analytics', N'nexthire', N'Cost-per-hire analytics', N'analytics', N'boolean', NULL, NULL, N'planned', 1, 1850);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.analytics.campaign_roi.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.analytics.campaign_roi.enabled', N'Campaign ROI analytics', N'nexthire', N'Campaign ROI analytics', N'analytics', N'boolean', NULL, NULL, N'planned', 1, 1860);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'nexthire.analytics.department_comparison.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'nexthire.analytics.department_comparison.enabled', N'Department comparison', N'nexthire', N'Department comparison', N'analytics', N'boolean', NULL, NULL, N'planned', 1, 1910);

-- 2) Plan entitlements: every feature x every public plan ----------------------------------------------
DECLARE @pf TABLE (plan_key NVARCHAR(100) NOT NULL, feature_key NVARCHAR(200) NOT NULL, value_json NVARCHAR(200) NOT NULL);
INSERT INTO @pf (plan_key, feature_key, value_json) VALUES
    (N'nexthire_starter', N'nexthire.users.recruiter.max', N'{"limit":3}'),
    (N'nexthire_professional', N'nexthire.users.recruiter.max', N'{"limit":8}'),
    (N'nexthire_business', N'nexthire.users.recruiter.max', N'{"limit":20}'),
    (N'nexthire_starter', N'nexthire.users.hiring_manager.max', N'{"limit":5}'),
    (N'nexthire_professional', N'nexthire.users.hiring_manager.max', N'{"limit":20}'),
    (N'nexthire_business', N'nexthire.users.hiring_manager.max', N'{"limit":50}'),
    (N'nexthire_starter', N'nexthire.jobs.active.max', N'{"limit":10}'),
    (N'nexthire_professional', N'nexthire.jobs.active.max', N'{"limit":30}'),
    (N'nexthire_business', N'nexthire.jobs.active.max', N'{"limit":75}'),
    (N'nexthire_starter', N'nexthire.candidates.total.max', N'{"limit":10000}'),
    (N'nexthire_professional', N'nexthire.candidates.total.max', N'{"limit":50000}'),
    (N'nexthire_business', N'nexthire.candidates.total.max', N'{"limit":200000}'),
    (N'nexthire_starter', N'nexthire.storage.bytes.max', N'{"limit":5368709120}'),
    (N'nexthire_professional', N'nexthire.storage.bytes.max', N'{"limit":26843545600}'),
    (N'nexthire_business', N'nexthire.storage.bytes.max', N'{"limit":107374182400}'),
    (N'nexthire_starter', N'nexthire.ai.tokens.monthly', N'{"limit":5000000}'),
    (N'nexthire_professional', N'nexthire.ai.tokens.monthly', N'{"limit":25000000}'),
    (N'nexthire_business', N'nexthire.ai.tokens.monthly', N'{"limit":75000000}'),
    (N'nexthire_starter', N'nexthire.ai.budget.monthly', N'{"limit":10}'),
    (N'nexthire_professional', N'nexthire.ai.budget.monthly', N'{"limit":35}'),
    (N'nexthire_business', N'nexthire.ai.budget.monthly', N'{"limit":80}'),
    (N'nexthire_starter', N'nexthire.messaging.email.monthly', N'{"limit":2000}'),
    (N'nexthire_professional', N'nexthire.messaging.email.monthly', N'{"limit":10000}'),
    (N'nexthire_business', N'nexthire.messaging.email.monthly', N'{"limit":30000}'),
    (N'nexthire_starter', N'nexthire.messaging.whatsapp.monthly', N'{"limit":500}'),
    (N'nexthire_professional', N'nexthire.messaging.whatsapp.monthly', N'{"limit":2500}'),
    (N'nexthire_business', N'nexthire.messaging.whatsapp.monthly', N'{"limit":7500}'),
    (N'nexthire_starter', N'nexthire.messaging.whatsapp.numbers.max', N'{"limit":1}'),
    (N'nexthire_professional', N'nexthire.messaging.whatsapp.numbers.max', N'{"limit":2}'),
    (N'nexthire_business', N'nexthire.messaging.whatsapp.numbers.max', N'{"limit":5}'),
    (N'nexthire_starter', N'nexthire.sourcing.campaigns.active.max', N'{"limit":3}'),
    (N'nexthire_professional', N'nexthire.sourcing.campaigns.active.max', N'{"limit":15}'),
    (N'nexthire_business', N'nexthire.sourcing.campaigns.active.max', N'{"limit":50}'),
    (N'nexthire_starter', N'nexthire.sourcing.landing_pages.max', N'{"limit":3}'),
    (N'nexthire_professional', N'nexthire.sourcing.landing_pages.max', N'{"limit":15}'),
    (N'nexthire_business', N'nexthire.sourcing.landing_pages.max', N'{"limit":50}'),
    (N'nexthire_starter', N'nexthire.pipelines.custom.max', N'{"limit":1}'),
    (N'nexthire_professional', N'nexthire.pipelines.custom.max', N'{"limit":10}'),
    (N'nexthire_business', N'nexthire.pipelines.custom.max', N'{"limit":-1}'),
    (N'nexthire_starter', N'nexthire.fields.custom.max', N'{"limit":10}'),
    (N'nexthire_professional', N'nexthire.fields.custom.max', N'{"limit":50}'),
    (N'nexthire_business', N'nexthire.fields.custom.max', N'{"limit":200}'),
    (N'nexthire_starter', N'nexthire.forms.application.max', N'{"limit":3}'),
    (N'nexthire_professional', N'nexthire.forms.application.max', N'{"limit":20}'),
    (N'nexthire_business', N'nexthire.forms.application.max', N'{"limit":-1}'),
    (N'nexthire_starter', N'nexthire.talent_pools.max', N'{"limit":3}'),
    (N'nexthire_professional', N'nexthire.talent_pools.max', N'{"limit":20}'),
    (N'nexthire_business', N'nexthire.talent_pools.max', N'{"limit":-1}'),
    (N'nexthire_starter', N'nexthire.org.departments.max', N'{"limit":3}'),
    (N'nexthire_professional', N'nexthire.org.departments.max', N'{"limit":10}'),
    (N'nexthire_business', N'nexthire.org.departments.max', N'{"limit":-1}'),
    (N'nexthire_starter', N'nexthire.org.locations.max', N'{"limit":3}'),
    (N'nexthire_professional', N'nexthire.org.locations.max', N'{"limit":15}'),
    (N'nexthire_business', N'nexthire.org.locations.max', N'{"limit":-1}'),
    (N'nexthire_starter', N'nexthire.messaging.email_templates.max', N'{"limit":20}'),
    (N'nexthire_professional', N'nexthire.messaging.email_templates.max', N'{"limit":100}'),
    (N'nexthire_business', N'nexthire.messaging.email_templates.max', N'{"limit":-1}'),
    (N'nexthire_starter', N'nexthire.messaging.whatsapp_templates.max', N'{"limit":10}'),
    (N'nexthire_professional', N'nexthire.messaging.whatsapp_templates.max', N'{"limit":50}'),
    (N'nexthire_business', N'nexthire.messaging.whatsapp_templates.max', N'{"limit":-1}'),
    (N'nexthire_starter', N'nexthire.automation.workflows.active.max', N'{"limit":0}'),
    (N'nexthire_professional', N'nexthire.automation.workflows.active.max', N'{"limit":15}'),
    (N'nexthire_business', N'nexthire.automation.workflows.active.max', N'{"limit":50}'),
    (N'nexthire_starter', N'nexthire.automation.executions.monthly', N'{"limit":0}'),
    (N'nexthire_professional', N'nexthire.automation.executions.monthly', N'{"limit":5000}'),
    (N'nexthire_business', N'nexthire.automation.executions.monthly', N'{"limit":25000}'),
    (N'nexthire_starter', N'nexthire.analytics.custom_dashboards.max', N'{"limit":0}'),
    (N'nexthire_professional', N'nexthire.analytics.custom_dashboards.max', N'{"limit":3}'),
    (N'nexthire_business', N'nexthire.analytics.custom_dashboards.max', N'{"limit":20}'),
    (N'nexthire_starter', N'nexthire.support.onboarding.hours', N'{"limit":0}'),
    (N'nexthire_professional', N'nexthire.support.onboarding.hours', N'{"limit":1}'),
    (N'nexthire_business', N'nexthire.support.onboarding.hours', N'{"limit":3}'),
    (N'nexthire_starter', N'nexthire.ai.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.ai.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.ai.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.jobs.management.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.jobs.management.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.jobs.management.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.jobs.archived.unlimited', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.jobs.archived.unlimited', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.jobs.archived.unlimited', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.hires.completed.unlimited', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.hires.completed.unlimited', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.hires.completed.unlimited', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.candidates.management.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.candidates.management.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.candidates.management.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.pipelines.kanban.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.pipelines.kanban.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.pipelines.kanban.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.candidates.notes_history.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.candidates.notes_history.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.candidates.notes_history.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.tasks.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.tasks.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.tasks.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.candidates.resume_import.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.candidates.resume_import.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.candidates.resume_import.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.candidates.export.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.candidates.export.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.candidates.export.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.candidates.duplicate_detection.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.candidates.duplicate_detection.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.candidates.duplicate_detection.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.ai.resume_parsing.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.ai.resume_parsing.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.ai.resume_parsing.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.ai.candidate_scoring.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.ai.candidate_scoring.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.ai.candidate_scoring.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.ai.candidate_summary.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.ai.candidate_summary.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.ai.candidate_summary.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.ai.job_description.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.ai.job_description.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.ai.job_description.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.ai.candidate_matching.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.ai.candidate_matching.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.ai.candidate_matching.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.messaging.inbox.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.messaging.inbox.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.messaging.inbox.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.messaging.conversation_history.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.messaging.conversation_history.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.messaging.conversation_history.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.sourcing.dashboard.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.sourcing.dashboard.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.sourcing.dashboard.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.sourcing.qr.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.sourcing.qr.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.sourcing.qr.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.sourcing.whatsapp.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.sourcing.whatsapp.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.sourcing.whatsapp.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.sourcing.manual.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.sourcing.manual.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.sourcing.manual.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.sourcing.referrals.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.sourcing.referrals.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.sourcing.referrals.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.notifications.basic.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.notifications.basic.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.notifications.basic.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.analytics.basic.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.analytics.basic.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.analytics.basic.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.security.rbac.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.security.rbac.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.security.rbac.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.security.audit_logs.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.security.audit_logs.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.security.audit_logs.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.support.email.enabled', N'{"enabled":true}'),
    (N'nexthire_professional', N'nexthire.support.email.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.support.email.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.candidates.bulk_actions.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.candidates.bulk_actions.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.candidates.bulk_actions.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.jobs.approval_workflows.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.jobs.approval_workflows.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.jobs.approval_workflows.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.jobs.screening_questions.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.jobs.screening_questions.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.jobs.screening_questions.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.ai.agents.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.ai.agents.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.ai.agents.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.ai.agents.unlimited', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.ai.agents.unlimited', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.ai.agents.unlimited', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.ai.agents.whatsapp_screening.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.ai.agents.whatsapp_screening.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.ai.agents.whatsapp_screening.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.ai.candidate_ranking.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.ai.candidate_ranking.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.ai.candidate_ranking.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.ai.agents.follow_up.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.ai.agents.follow_up.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.ai.agents.follow_up.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.ai.agents.interview_scheduling.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.ai.agents.interview_scheduling.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.ai.agents.interview_scheduling.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.ai.agents.contextual_memory.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.ai.agents.contextual_memory.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.ai.agents.contextual_memory.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.ai.agents.analytics.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.ai.agents.analytics.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.ai.agents.analytics.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.messaging.bulk.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.messaging.bulk.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.messaging.bulk.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.messaging.scheduled.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.messaging.scheduled.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.messaging.scheduled.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.messaging.automated_followups.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.messaging.automated_followups.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.messaging.automated_followups.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.messaging.custom_email_domain.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.messaging.custom_email_domain.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.messaging.custom_email_domain.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.messaging.advanced_analytics.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.messaging.advanced_analytics.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.messaging.advanced_analytics.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.sourcing.meta_integration.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.sourcing.meta_integration.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.sourcing.meta_integration.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.sourcing.automatic_assignment.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.sourcing.automatic_assignment.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.sourcing.automatic_assignment.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.sourcing.advanced_analytics.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.sourcing.advanced_analytics.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.sourcing.advanced_analytics.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.automation.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.automation.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.automation.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.automation.stage_based.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.automation.stage_based.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.automation.stage_based.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.automation.task_creation.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.automation.task_creation.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.automation.task_creation.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.automation.candidate_communication.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.automation.candidate_communication.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.automation.candidate_communication.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.automation.conditional.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.automation.conditional.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.automation.conditional.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.automation.recruiter_assignment.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.automation.recruiter_assignment.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.automation.recruiter_assignment.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.analytics.recruiter_performance.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.analytics.recruiter_performance.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.analytics.recruiter_performance.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.analytics.source_performance.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.analytics.source_performance.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.analytics.source_performance.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.analytics.conversion_funnel.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.analytics.conversion_funnel.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.analytics.conversion_funnel.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.integrations.microsoft365.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.integrations.microsoft365.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.integrations.microsoft365.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.integrations.google_workspace.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.integrations.google_workspace.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.integrations.google_workspace.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.support.priority.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.support.priority.enabled', N'{"enabled":true}'),
    (N'nexthire_business', N'nexthire.support.priority.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.ai.agents.advanced_configuration.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.ai.agents.advanced_configuration.enabled', N'{"enabled":false}'),
    (N'nexthire_business', N'nexthire.ai.agents.advanced_configuration.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.ai.agents.advanced_analytics.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.ai.agents.advanced_analytics.enabled', N'{"enabled":false}'),
    (N'nexthire_business', N'nexthire.ai.agents.advanced_analytics.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.analytics.cost_per_hire.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.analytics.cost_per_hire.enabled', N'{"enabled":false}'),
    (N'nexthire_business', N'nexthire.analytics.cost_per_hire.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.analytics.campaign_roi.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.analytics.campaign_roi.enabled', N'{"enabled":false}'),
    (N'nexthire_business', N'nexthire.analytics.campaign_roi.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.automation.external_triggers.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.automation.external_triggers.enabled', N'{"enabled":false}'),
    (N'nexthire_business', N'nexthire.automation.external_triggers.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.automation.advanced_builder.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.automation.advanced_builder.enabled', N'{"enabled":false}'),
    (N'nexthire_business', N'nexthire.automation.advanced_builder.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.analytics.scheduled_reports.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.analytics.scheduled_reports.enabled', N'{"enabled":false}'),
    (N'nexthire_business', N'nexthire.analytics.scheduled_reports.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.analytics.executive_reports.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.analytics.executive_reports.enabled', N'{"enabled":false}'),
    (N'nexthire_business', N'nexthire.analytics.executive_reports.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.analytics.department_comparison.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.analytics.department_comparison.enabled', N'{"enabled":false}'),
    (N'nexthire_business', N'nexthire.analytics.department_comparison.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.integrations.api.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.integrations.api.enabled', N'{"enabled":false}'),
    (N'nexthire_business', N'nexthire.integrations.api.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.integrations.webhooks.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.integrations.webhooks.enabled', N'{"enabled":false}'),
    (N'nexthire_business', N'nexthire.integrations.webhooks.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.security.custom_roles.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.security.custom_roles.enabled', N'{"enabled":false}'),
    (N'nexthire_business', N'nexthire.security.custom_roles.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.security.advanced_audit_logs.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.security.advanced_audit_logs.enabled', N'{"enabled":false}'),
    (N'nexthire_business', N'nexthire.security.advanced_audit_logs.enabled', N'{"enabled":true}'),
    (N'nexthire_starter', N'nexthire.support.account_manager.enabled', N'{"enabled":false}'),
    (N'nexthire_professional', N'nexthire.support.account_manager.enabled', N'{"enabled":false}'),
    (N'nexthire_business', N'nexthire.support.account_manager.enabled', N'{"enabled":true}');

UPDATE pf SET value_json = x.value_json
FROM dbo.plan_features pf
JOIN dbo.plans p ON p.id = pf.plan_id
JOIN @pf x ON x.plan_key = p.[key] AND x.feature_key = pf.feature_key
WHERE pf.value_json <> x.value_json;

INSERT INTO dbo.plan_features (plan_id, feature_key, value_json)
SELECT p.id, x.feature_key, x.value_json
FROM @pf x
JOIN dbo.plans p ON p.[key] = x.plan_key
WHERE NOT EXISTS (SELECT 1 FROM dbo.plan_features pf WHERE pf.plan_id = p.id AND pf.feature_key = x.feature_key);

-- 3) Recurring add-ons (unpublished) -------------------------------------------------------------------
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'extra_recruiter')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'extra_recruiter', N'nexthire', N'Additional Recruiter', N'+1 recruiter seat', N'recurring', NULL, NULL, NULL, NULL, 1, 0, 0, 100);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'extra_recruiter_month_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'month', 'USD', 3900, 1, N'extra_recruiter_month_usd_v1' FROM dbo.addons WHERE code = N'extra_recruiter';
IF NOT EXISTS (SELECT 1 FROM dbo.addon_entitlements ae JOIN dbo.addons a ON a.id = ae.addon_id WHERE a.code = N'extra_recruiter' AND ae.feature_key = N'nexthire.users.recruiter.max')
    INSERT INTO dbo.addon_entitlements (addon_id, feature_key, value_json) SELECT id, N'nexthire.users.recruiter.max', N'{"limit":1}' FROM dbo.addons WHERE code = N'extra_recruiter';
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'extra_hiring_managers')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'extra_hiring_managers', N'nexthire', N'Additional Hiring Managers', N'+5 hiring manager seats', N'recurring', NULL, NULL, NULL, NULL, 1, 0, 0, 110);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'extra_hiring_managers_month_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'month', 'USD', 1900, 1, N'extra_hiring_managers_month_usd_v1' FROM dbo.addons WHERE code = N'extra_hiring_managers';
IF NOT EXISTS (SELECT 1 FROM dbo.addon_entitlements ae JOIN dbo.addons a ON a.id = ae.addon_id WHERE a.code = N'extra_hiring_managers' AND ae.feature_key = N'nexthire.users.hiring_manager.max')
    INSERT INTO dbo.addon_entitlements (addon_id, feature_key, value_json) SELECT id, N'nexthire.users.hiring_manager.max', N'{"limit":5}' FROM dbo.addons WHERE code = N'extra_hiring_managers';
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'extra_jobs')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'extra_jobs', N'nexthire', N'Additional Jobs', N'+10 active jobs', N'recurring', NULL, NULL, NULL, NULL, 1, 0, 0, 120);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'extra_jobs_month_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'month', 'USD', 4900, 1, N'extra_jobs_month_usd_v1' FROM dbo.addons WHERE code = N'extra_jobs';
IF NOT EXISTS (SELECT 1 FROM dbo.addon_entitlements ae JOIN dbo.addons a ON a.id = ae.addon_id WHERE a.code = N'extra_jobs' AND ae.feature_key = N'nexthire.jobs.active.max')
    INSERT INTO dbo.addon_entitlements (addon_id, feature_key, value_json) SELECT id, N'nexthire.jobs.active.max', N'{"limit":10}' FROM dbo.addons WHERE code = N'extra_jobs';
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'extra_storage')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'extra_storage', N'nexthire', N'Additional Storage', N'+25 GB storage', N'recurring', NULL, NULL, NULL, NULL, 1, 0, 0, 130);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'extra_storage_month_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'month', 'USD', 1500, 1, N'extra_storage_month_usd_v1' FROM dbo.addons WHERE code = N'extra_storage';
IF NOT EXISTS (SELECT 1 FROM dbo.addon_entitlements ae JOIN dbo.addons a ON a.id = ae.addon_id WHERE a.code = N'extra_storage' AND ae.feature_key = N'nexthire.storage.bytes.max')
    INSERT INTO dbo.addon_entitlements (addon_id, feature_key, value_json) SELECT id, N'nexthire.storage.bytes.max', N'{"limit":26843545600}' FROM dbo.addons WHERE code = N'extra_storage';
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'extra_candidates')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'extra_candidates', N'nexthire', N'Additional Candidates', N'+25,000 candidates', N'recurring', NULL, NULL, NULL, NULL, 1, 0, 0, 140);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'extra_candidates_month_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'month', 'USD', 1900, 1, N'extra_candidates_month_usd_v1' FROM dbo.addons WHERE code = N'extra_candidates';
IF NOT EXISTS (SELECT 1 FROM dbo.addon_entitlements ae JOIN dbo.addons a ON a.id = ae.addon_id WHERE a.code = N'extra_candidates' AND ae.feature_key = N'nexthire.candidates.total.max')
    INSERT INTO dbo.addon_entitlements (addon_id, feature_key, value_json) SELECT id, N'nexthire.candidates.total.max', N'{"limit":25000}' FROM dbo.addons WHERE code = N'extra_candidates';
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'extra_whatsapp_number')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'extra_whatsapp_number', N'nexthire', N'Additional WhatsApp Number', N'+1 WhatsApp number (provider fees billed separately)', N'recurring', NULL, NULL, NULL, NULL, 1, 0, 0, 150);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'extra_whatsapp_number_month_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'month', 'USD', 2500, 1, N'extra_whatsapp_number_month_usd_v1' FROM dbo.addons WHERE code = N'extra_whatsapp_number';
IF NOT EXISTS (SELECT 1 FROM dbo.addon_entitlements ae JOIN dbo.addons a ON a.id = ae.addon_id WHERE a.code = N'extra_whatsapp_number' AND ae.feature_key = N'nexthire.messaging.whatsapp.numbers.max')
    INSERT INTO dbo.addon_entitlements (addon_id, feature_key, value_json) SELECT id, N'nexthire.messaging.whatsapp.numbers.max', N'{"limit":1}' FROM dbo.addons WHERE code = N'extra_whatsapp_number';

-- 4) Rollout status: only features whose implementation was verified in the NextHire code -------------
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.jobs.management.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.candidates.management.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.pipelines.kanban.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.candidates.notes_history.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.tasks.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.candidates.resume_import.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.candidates.export.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.ai.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.ai.candidate_scoring.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.ai.candidate_summary.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.messaging.email_templates.max' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.sourcing.dashboard.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.sourcing.whatsapp.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.sourcing.manual.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.users.recruiter.max' AND rollout_status = N'planned'; -- verified in NextHire code (countable)
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.jobs.active.max' AND rollout_status = N'planned'; -- verified in NextHire code (countable)
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.candidates.total.max' AND rollout_status = N'planned'; -- verified in NextHire code (countable)
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.sourcing.campaigns.active.max' AND rollout_status = N'planned'; -- verified in NextHire code (countable)
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.automation.workflows.active.max' AND rollout_status = N'planned'; -- verified in NextHire code (countable)
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.messaging.whatsapp.monthly' AND rollout_status = N'planned'; -- verified in NextHire code (countable)
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.automation.executions.monthly' AND rollout_status = N'planned'; -- verified in NextHire code (countable)
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.ai.agents.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.ai.agents.unlimited' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.jobs.screening_questions.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.ai.agents.follow_up.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.ai.agents.analytics.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.messaging.automated_followups.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.sourcing.meta_integration.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.automation.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.automation.stage_based.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.automation.task_creation.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.automation.candidate_communication.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.automation.conditional.enabled' AND rollout_status = N'planned'; -- verified in NextHire code
UPDATE dbo.features SET rollout_status = N'available', updated_at = SYSUTCDATETIME() WHERE [key] = N'nexthire.automation.advanced_builder.enabled' AND rollout_status = N'planned'; -- verified in NextHire code

COMMIT TRANSACTION;
GO
