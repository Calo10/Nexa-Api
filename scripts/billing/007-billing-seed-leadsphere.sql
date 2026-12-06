-- =====================================================================================================
-- NexaCore billing — Phase 6 (007): LeadSphere commercial catalog. GENERATED from one source table; do not edit by hand.
--
-- Source: commercial matrix approved for Phase 6 (docs/billing/leadsphere-commercial-matrix.md).
-- * Feature keys use the product prefix (leadsphere.<key>), like the NextHire catalog. Unlimited = {"limit":-1};
--   a missing value is NEVER unlimited. Storage in bytes. Internal budgets in USD (never customer visible).
-- * Every feature has an explicit value on the three public plans ({"enabled":false} / {"limit":0} when not included).
-- * Rollout status: 'available' only for capabilities verified in the LeadSphere code AND enforced by Phase 6
--   (docs/billing/leadsphere-feature-availability.md); everything else stays 'planned' and is not advertised.
-- * Plans and add-ons are created UNPUBLISHED (is_public = 0): Checkout refuses them until an administrator publishes
--   them from the Nexa console after the availability and profitability validation. Prices are monthly + annual, version 1.
-- * Additional search / email packages are INACTIVE and have no validity: their expiration and consumption policy is a
--   pending commercial decision (not invented). AI Boost follows the existing 12-month credit policy.
-- * Stripe products/prices are created by the Nexa catalog sync (admin console), never by hand; codes are LeadSphere's own.
-- * Model pricing: leadsphere-discovery = gpt-5-mini 2025-08-07 GlobalStandard (centralus), Azure Retail Prices API
--   2026-12-05, productName 'Azure OpenAI GPT5', meters 'GPT 5 Mini Inpt Glbl' 0.25, 'cchd Inpt Glbl' 0.025, 'outpt Glbl' 2.00 per 1M.
-- Additive and idempotent: no deletes, no renames, legacy plans untouched; re-running it changes nothing.
-- =====================================================================================================
SET XACT_ABORT ON;
BEGIN TRANSACTION;

-- 1) Features --------------------------------------------------------------------------------
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.users.max') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.users.max', N'Licensed users', N'leadsphere', N'Licensed users', N'core', N'capacity', N'seats', NULL, N'available', 1, 10);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.prospects.stored.max') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.prospects.stored.max', N'Stored prospects', N'leadsphere', N'Stored prospects', N'prospecting', N'capacity', N'prospects', NULL, N'available', 1, 20);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.searches.saved.max') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.searches.saved.max', N'Saved searches', N'leadsphere', N'Saved searches', N'prospecting', N'capacity', N'searches', NULL, N'available', 1, 30);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.monitors.active.max') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.monitors.active.max', N'Active monitors', N'leadsphere', N'Active monitors', N'prospecting', N'capacity', N'monitors', NULL, N'available', 1, 40);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.lists.max') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.lists.max', N'Prospect lists', N'leadsphere', N'Prospect lists', N'prospecting', N'capacity', N'lists', NULL, N'available', 1, 50);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.icp.profiles.max') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.icp.profiles.max', N'ICP profiles', N'leadsphere', N'ICP profiles', N'prospecting', N'capacity', N'profiles', NULL, N'planned', 1, 60);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.signals.history.days') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.signals.history.days', N'Signal history', N'leadsphere', N'Signal history', N'prospecting', N'capacity', N'days', NULL, N'planned', 1, 70);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.email.accounts.max') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.email.accounts.max', N'Connected email accounts', N'leadsphere', N'Connected email accounts', N'messaging', N'capacity', N'accounts', NULL, N'planned', 1, 80);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.outreach.campaigns.max') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.outreach.campaigns.max', N'Outreach campaigns', N'leadsphere', N'Outreach campaigns', N'messaging', N'capacity', N'campaigns', NULL, N'planned', 1, 90);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.messaging.email_templates.max') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.messaging.email_templates.max', N'Email templates', N'leadsphere', N'Email templates', N'messaging', N'capacity', N'templates', NULL, N'available', 1, 100);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.automation.workflows.active.max') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.automation.workflows.active.max', N'Custom workflows', N'leadsphere', N'Custom workflows', N'automation', N'capacity', N'workflows', NULL, N'available', 1, 110);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.storage.bytes.max') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.storage.bytes.max', N'Storage', N'leadsphere', N'Storage', N'core', N'capacity', N'bytes', NULL, N'planned', 1, 120);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.tokens.monthly') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.tokens.monthly', N'Monthly AI tokens', N'leadsphere', N'Monthly AI tokens', N'ai', N'consumption', N'tokens', N'month', N'available', 1, 130);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.search.market.monthly') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.search.market.monthly', N'Monthly AI market searches', N'leadsphere', N'Monthly AI market searches', N'prospecting', N'consumption', N'searches', N'month', N'available', 1, 140);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.messaging.email.monthly') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.messaging.email.monthly', N'Monthly outbound emails', N'leadsphere', N'Monthly outbound emails', N'messaging', N'consumption', N'emails', N'month', N'available', 1, 150);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.automation.executions.monthly') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.automation.executions.monthly', N'Monthly workflow executions', N'leadsphere', N'Monthly workflow executions', N'automation', N'consumption', N'executions', N'month', N'available', 1, 160);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.budget.monthly') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.budget.monthly', N'Internal monthly AI budget', N'leadsphere', N'Internal monthly AI budget', N'ai', N'budget', N'usd', N'month', N'available', 0, 170);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.data_providers.budget.monthly') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.data_providers.budget.monthly', N'Internal monthly external data budget', N'leadsphere', N'Internal monthly external data budget', N'prospecting', N'budget', N'usd', N'month', N'planned', 0, 180);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.infrastructure.budget.monthly') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.infrastructure.budget.monthly', N'Internal monthly infrastructure allocation', N'leadsphere', N'Internal monthly infrastructure allocation', N'core', N'budget', N'usd', N'month', N'planned', 0, 190);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.enabled', N'AI features', N'leadsphere', N'AI features', N'ai', N'boolean', NULL, NULL, N'available', 1, 200);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.research.market.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.research.market.enabled', N'AI Market Research', N'leadsphere', N'AI Market Research', N'prospecting', N'boolean', NULL, NULL, N'available', 1, 210);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.signals.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.signals.enabled', N'Buying Signals', N'leadsphere', N'Buying Signals', N'prospecting', N'boolean', NULL, NULL, N'available', 1, 220);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.pipeline.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.pipeline.enabled', N'Lead Pipeline', N'leadsphere', N'Lead Pipeline', N'core', N'boolean', NULL, NULL, N'available', 1, 230);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.research.company.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.research.company.enabled', N'Company research', N'leadsphere', N'Company research', N'prospecting', N'boolean', NULL, NULL, N'available', 1, 240);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.research.contact.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.research.contact.enabled', N'Contact research', N'leadsphere', N'Contact research', N'prospecting', N'boolean', NULL, NULL, N'available', 1, 250);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.assistant.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.assistant.enabled', N'Basic AI assistant', N'leadsphere', N'Basic AI assistant', N'ai', N'boolean', NULL, NULL, N'available', 1, 260);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.export.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.export.enabled', N'Prospect export', N'leadsphere', N'Prospect export', N'core', N'boolean', NULL, NULL, N'planned', 1, 270);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.analytics.dashboard.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.analytics.dashboard.enabled', N'Commercial dashboard', N'leadsphere', N'Commercial dashboard', N'analytics', N'boolean', NULL, NULL, N'available', 1, 280);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.analytics.search.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.analytics.search.enabled', N'Search analytics', N'leadsphere', N'Search analytics', N'analytics', N'boolean', NULL, NULL, N'planned', 1, 290);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.analytics.signals.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.analytics.signals.enabled', N'Signal analytics', N'leadsphere', N'Signal analytics', N'analytics', N'boolean', NULL, NULL, N'available', 1, 300);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.support.email.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.support.email.enabled', N'Email support', N'leadsphere', N'Email support', N'support', N'boolean', NULL, NULL, N'planned', 1, 310);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.discovery.automated.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.discovery.automated.enabled', N'Automated discovery', N'leadsphere', N'Automated discovery', N'prospecting', N'boolean', NULL, NULL, N'available', 1, 320);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.agents.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.agents.enabled', N'Autonomous AI agents', N'leadsphere', N'Autonomous AI agents', N'ai', N'boolean', NULL, NULL, N'available', 1, 330);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.agents.unlimited') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.agents.unlimited', N'Unlimited configured agents', N'leadsphere', N'Unlimited configured agents', N'ai', N'boolean', NULL, NULL, N'available', 1, 340);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.qualification.auto.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.qualification.auto.enabled', N'Automatic prospect qualification', N'leadsphere', N'Automatic prospect qualification', N'ai', N'boolean', NULL, NULL, N'available', 1, 350);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.scoring.custom.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.scoring.custom.enabled', N'Custom scoring', N'leadsphere', N'Custom scoring', N'ai', N'boolean', NULL, NULL, N'planned', 1, 360);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.agents.research.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.agents.research.enabled', N'Research Agent', N'leadsphere', N'Research Agent', N'ai', N'boolean', NULL, NULL, N'available', 1, 370);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.agents.signal.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.agents.signal.enabled', N'Signal Agent', N'leadsphere', N'Signal Agent', N'ai', N'boolean', NULL, NULL, N'available', 1, 380);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.agents.qualifier.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.agents.qualifier.enabled', N'Qualifier Agent', N'leadsphere', N'Qualifier Agent', N'ai', N'boolean', NULL, NULL, N'available', 1, 390);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.agents.outreach.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.agents.outreach.enabled', N'Sales Outreach Agent', N'leadsphere', N'Sales Outreach Agent', N'ai', N'boolean', NULL, NULL, N'available', 1, 400);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.agents.followup.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.agents.followup.enabled', N'Follow-up Agent', N'leadsphere', N'Follow-up Agent', N'ai', N'boolean', NULL, NULL, N'available', 1, 410);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.agents.meeting_booker.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.agents.meeting_booker.enabled', N'Meeting Booker Agent', N'leadsphere', N'Meeting Booker Agent', N'ai', N'boolean', NULL, NULL, N'available', 1, 420);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.agents.list_icp.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.agents.list_icp.enabled', N'List & ICP Agent', N'leadsphere', N'List & ICP Agent', N'ai', N'boolean', NULL, NULL, N'planned', 1, 430);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.team.collaboration.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.team.collaboration.enabled', N'Team collaboration', N'leadsphere', N'Team collaboration', N'core', N'boolean', NULL, NULL, N'planned', 1, 440);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.automation.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.automation.enabled', N'Sales automation', N'leadsphere', N'Sales automation', N'automation', N'boolean', NULL, NULL, N'available', 1, 450);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.agents.scheduled.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.agents.scheduled.enabled', N'Scheduled agent executions', N'leadsphere', N'Scheduled agent executions', N'ai', N'boolean', NULL, NULL, N'available', 1, 460);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.agents.analytics.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.agents.analytics.enabled', N'Agent statistics', N'leadsphere', N'Agent statistics', N'analytics', N'boolean', NULL, NULL, N'available', 1, 470);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.support.priority.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.support.priority.enabled', N'Priority support', N'leadsphere', N'Priority support', N'support', N'boolean', NULL, NULL, N'planned', 1, 480);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.ai.agents.advanced_config.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.ai.agents.advanced_config.enabled', N'Advanced agent configuration', N'leadsphere', N'Advanced agent configuration', N'ai', N'boolean', NULL, NULL, N'available', 1, 490);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.integrations.crm.advanced.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.integrations.crm.advanced.enabled', N'Advanced CRM integrations', N'leadsphere', N'Advanced CRM integrations', N'integrations', N'boolean', NULL, NULL, N'planned', 1, 500);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.api.rest.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.api.rest.enabled', N'REST API access', N'leadsphere', N'REST API access', N'integrations', N'boolean', NULL, NULL, N'planned', 1, 510);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.webhooks.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.webhooks.enabled', N'Webhooks', N'leadsphere', N'Webhooks', N'integrations', N'boolean', NULL, NULL, N'planned', 1, 520);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.roles.custom.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.roles.custom.enabled', N'Custom roles', N'leadsphere', N'Custom roles', N'core', N'boolean', NULL, NULL, N'planned', 1, 530);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.reports.custom.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.reports.custom.enabled', N'Custom reports', N'leadsphere', N'Custom reports', N'analytics', N'boolean', NULL, NULL, N'planned', 1, 540);
IF NOT EXISTS (SELECT 1 FROM dbo.features WHERE [key] = N'leadsphere.support.account_manager.enabled') INSERT INTO dbo.features ([key], description, product_key, display_name, category, value_type, unit, reset_period, rollout_status, is_customer_visible, sort_order) VALUES (N'leadsphere.support.account_manager.enabled', N'Dedicated account manager', N'leadsphere', N'Dedicated account manager', N'support', N'boolean', NULL, NULL, N'planned', 1, 550);

-- 2) Public plans (unpublished), versioned prices and entitlements ------------------------------
IF NOT EXISTS (SELECT 1 FROM dbo.plans WHERE [key] = N'leadsphere_starter')
    INSERT INTO dbo.plans ([key], name, interval, currency, price_cents, trial_days, is_active, product_key, is_public, is_custom, tier_rank, description, updated_at)
    VALUES (N'leadsphere_starter', N'Starter', N'month', 'USD', 7900, 0, 1, N'leadsphere', 0, 0, 1, N'LeadSphere Starter', SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM dbo.plan_prices WHERE lookup_key = N'leadsphere_starter_month_usd_v1')
    INSERT INTO dbo.plan_prices (plan_id, version, billing_interval, currency, unit_amount_minor, is_active, is_public, lookup_key)
    SELECT id, 1, N'month', 'USD', 7900, 1, 1, N'leadsphere_starter_month_usd_v1' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_prices WHERE lookup_key = N'leadsphere_starter_year_usd_v1')
    INSERT INTO dbo.plan_prices (plan_id, version, billing_interval, currency, unit_amount_minor, is_active, is_public, lookup_key)
    SELECT id, 1, N'year', 'USD', 75600, 1, 1, N'leadsphere_starter_year_usd_v1' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.users.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.users.max', N'{"limit":1}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.prospects.stored.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.prospects.stored.max', N'{"limit":2500}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.searches.saved.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.searches.saved.max', N'{"limit":5}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.monitors.active.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.monitors.active.max', N'{"limit":3}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.lists.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.lists.max', N'{"limit":5}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.icp.profiles.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.icp.profiles.max', N'{"limit":1}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.signals.history.days')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.signals.history.days', N'{"limit":30}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.email.accounts.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.email.accounts.max', N'{"limit":1}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.outreach.campaigns.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.outreach.campaigns.max', N'{"limit":3}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.messaging.email_templates.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.messaging.email_templates.max', N'{"limit":10}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.automation.workflows.active.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.automation.workflows.active.max', N'{"limit":0}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.storage.bytes.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.storage.bytes.max', N'{"limit":5368709120}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.tokens.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.tokens.monthly', N'{"limit":5000000}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.search.market.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.search.market.monthly', N'{"limit":25}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.messaging.email.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.messaging.email.monthly', N'{"limit":500}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.automation.executions.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.automation.executions.monthly', N'{"limit":0}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.budget.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.budget.monthly', N'{"limit":8}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.data_providers.budget.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.data_providers.budget.monthly', N'{"limit":5}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.infrastructure.budget.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.infrastructure.budget.monthly', N'{"limit":3}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.research.market.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.research.market.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.signals.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.signals.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.pipeline.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.pipeline.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.research.company.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.research.company.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.research.contact.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.research.contact.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.assistant.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.assistant.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.export.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.export.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.analytics.dashboard.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.analytics.dashboard.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.analytics.search.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.analytics.search.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.analytics.signals.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.analytics.signals.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.support.email.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.support.email.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.discovery.automated.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.discovery.automated.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.agents.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.agents.unlimited')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.unlimited', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.qualification.auto.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.qualification.auto.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.scoring.custom.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.scoring.custom.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.agents.research.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.research.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.agents.signal.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.signal.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.agents.qualifier.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.qualifier.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.agents.outreach.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.outreach.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.agents.followup.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.followup.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.agents.meeting_booker.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.meeting_booker.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.agents.list_icp.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.list_icp.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.team.collaboration.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.team.collaboration.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.automation.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.automation.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.agents.scheduled.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.scheduled.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.agents.analytics.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.analytics.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.support.priority.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.support.priority.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.ai.agents.advanced_config.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.advanced_config.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.integrations.crm.advanced.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.integrations.crm.advanced.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.api.rest.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.api.rest.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.webhooks.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.webhooks.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.roles.custom.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.roles.custom.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.reports.custom.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.reports.custom.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_starter' AND pf.feature_key = N'leadsphere.support.account_manager.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.support.account_manager.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_starter';
IF NOT EXISTS (SELECT 1 FROM dbo.plans WHERE [key] = N'leadsphere_professional')
    INSERT INTO dbo.plans ([key], name, interval, currency, price_cents, trial_days, is_active, product_key, is_public, is_custom, tier_rank, description, updated_at)
    VALUES (N'leadsphere_professional', N'Professional', N'month', 'USD', 19900, 0, 1, N'leadsphere', 0, 0, 2, N'LeadSphere Professional', SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM dbo.plan_prices WHERE lookup_key = N'leadsphere_professional_month_usd_v1')
    INSERT INTO dbo.plan_prices (plan_id, version, billing_interval, currency, unit_amount_minor, is_active, is_public, lookup_key)
    SELECT id, 1, N'month', 'USD', 19900, 1, 1, N'leadsphere_professional_month_usd_v1' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_prices WHERE lookup_key = N'leadsphere_professional_year_usd_v1')
    INSERT INTO dbo.plan_prices (plan_id, version, billing_interval, currency, unit_amount_minor, is_active, is_public, lookup_key)
    SELECT id, 1, N'year', 'USD', 190800, 1, 1, N'leadsphere_professional_year_usd_v1' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.users.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.users.max', N'{"limit":3}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.prospects.stored.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.prospects.stored.max', N'{"limit":15000}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.searches.saved.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.searches.saved.max', N'{"limit":25}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.monitors.active.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.monitors.active.max', N'{"limit":15}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.lists.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.lists.max', N'{"limit":25}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.icp.profiles.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.icp.profiles.max', N'{"limit":5}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.signals.history.days')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.signals.history.days', N'{"limit":90}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.email.accounts.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.email.accounts.max', N'{"limit":3}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.outreach.campaigns.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.outreach.campaigns.max', N'{"limit":15}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.messaging.email_templates.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.messaging.email_templates.max', N'{"limit":50}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.automation.workflows.active.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.automation.workflows.active.max', N'{"limit":10}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.storage.bytes.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.storage.bytes.max', N'{"limit":16106127360}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.tokens.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.tokens.monthly', N'{"limit":20000000}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.search.market.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.search.market.monthly', N'{"limit":100}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.messaging.email.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.messaging.email.monthly', N'{"limit":3000}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.automation.executions.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.automation.executions.monthly', N'{"limit":2500}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.budget.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.budget.monthly', N'{"limit":20}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.data_providers.budget.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.data_providers.budget.monthly', N'{"limit":12}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.infrastructure.budget.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.infrastructure.budget.monthly', N'{"limit":8}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.research.market.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.research.market.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.signals.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.signals.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.pipeline.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.pipeline.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.research.company.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.research.company.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.research.contact.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.research.contact.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.assistant.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.assistant.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.export.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.export.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.analytics.dashboard.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.analytics.dashboard.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.analytics.search.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.analytics.search.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.analytics.signals.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.analytics.signals.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.support.email.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.support.email.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.discovery.automated.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.discovery.automated.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.agents.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.agents.unlimited')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.unlimited', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.qualification.auto.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.qualification.auto.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.scoring.custom.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.scoring.custom.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.agents.research.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.research.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.agents.signal.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.signal.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.agents.qualifier.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.qualifier.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.agents.outreach.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.outreach.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.agents.followup.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.followup.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.agents.meeting_booker.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.meeting_booker.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.agents.list_icp.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.list_icp.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.team.collaboration.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.team.collaboration.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.automation.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.automation.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.agents.scheduled.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.scheduled.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.agents.analytics.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.analytics.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.support.priority.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.support.priority.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.ai.agents.advanced_config.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.advanced_config.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.integrations.crm.advanced.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.integrations.crm.advanced.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.api.rest.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.api.rest.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.webhooks.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.webhooks.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.roles.custom.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.roles.custom.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.reports.custom.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.reports.custom.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_professional' AND pf.feature_key = N'leadsphere.support.account_manager.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.support.account_manager.enabled', N'{"enabled":false}' FROM dbo.plans WHERE [key] = N'leadsphere_professional';
IF NOT EXISTS (SELECT 1 FROM dbo.plans WHERE [key] = N'leadsphere_business')
    INSERT INTO dbo.plans ([key], name, interval, currency, price_cents, trial_days, is_active, product_key, is_public, is_custom, tier_rank, description, updated_at)
    VALUES (N'leadsphere_business', N'Business', N'month', 'USD', 49900, 0, 1, N'leadsphere', 0, 0, 3, N'LeadSphere Business', SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM dbo.plan_prices WHERE lookup_key = N'leadsphere_business_month_usd_v1')
    INSERT INTO dbo.plan_prices (plan_id, version, billing_interval, currency, unit_amount_minor, is_active, is_public, lookup_key)
    SELECT id, 1, N'month', 'USD', 49900, 1, 1, N'leadsphere_business_month_usd_v1' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_prices WHERE lookup_key = N'leadsphere_business_year_usd_v1')
    INSERT INTO dbo.plan_prices (plan_id, version, billing_interval, currency, unit_amount_minor, is_active, is_public, lookup_key)
    SELECT id, 1, N'year', 'USD', 478800, 1, 1, N'leadsphere_business_year_usd_v1' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.users.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.users.max', N'{"limit":5}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.prospects.stored.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.prospects.stored.max', N'{"limit":50000}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.searches.saved.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.searches.saved.max', N'{"limit":100}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.monitors.active.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.monitors.active.max', N'{"limit":50}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.lists.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.lists.max', N'{"limit":-1}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.icp.profiles.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.icp.profiles.max', N'{"limit":20}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.signals.history.days')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.signals.history.days', N'{"limit":365}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.email.accounts.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.email.accounts.max', N'{"limit":5}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.outreach.campaigns.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.outreach.campaigns.max', N'{"limit":50}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.messaging.email_templates.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.messaging.email_templates.max', N'{"limit":-1}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.automation.workflows.active.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.automation.workflows.active.max', N'{"limit":30}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.storage.bytes.max')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.storage.bytes.max', N'{"limit":53687091200}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.tokens.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.tokens.monthly', N'{"limit":60000000}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.search.market.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.search.market.monthly', N'{"limit":300}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.messaging.email.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.messaging.email.monthly', N'{"limit":10000}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.automation.executions.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.automation.executions.monthly', N'{"limit":10000}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.budget.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.budget.monthly', N'{"limit":50}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.data_providers.budget.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.data_providers.budget.monthly', N'{"limit":30}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.infrastructure.budget.monthly')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.infrastructure.budget.monthly', N'{"limit":20}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.research.market.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.research.market.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.signals.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.signals.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.pipeline.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.pipeline.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.research.company.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.research.company.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.research.contact.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.research.contact.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.assistant.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.assistant.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.export.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.export.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.analytics.dashboard.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.analytics.dashboard.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.analytics.search.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.analytics.search.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.analytics.signals.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.analytics.signals.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.support.email.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.support.email.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.discovery.automated.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.discovery.automated.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.agents.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.agents.unlimited')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.unlimited', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.qualification.auto.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.qualification.auto.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.scoring.custom.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.scoring.custom.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.agents.research.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.research.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.agents.signal.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.signal.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.agents.qualifier.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.qualifier.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.agents.outreach.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.outreach.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.agents.followup.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.followup.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.agents.meeting_booker.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.meeting_booker.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.agents.list_icp.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.list_icp.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.team.collaboration.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.team.collaboration.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.automation.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.automation.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.agents.scheduled.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.scheduled.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.agents.analytics.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.analytics.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.support.priority.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.support.priority.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.ai.agents.advanced_config.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.ai.agents.advanced_config.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.integrations.crm.advanced.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.integrations.crm.advanced.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.api.rest.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.api.rest.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.webhooks.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.webhooks.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.roles.custom.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.roles.custom.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.reports.custom.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.reports.custom.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';
IF NOT EXISTS (SELECT 1 FROM dbo.plan_features pf JOIN dbo.plans p ON p.id = pf.plan_id WHERE p.[key] = N'leadsphere_business' AND pf.feature_key = N'leadsphere.support.account_manager.enabled')
    INSERT INTO dbo.plan_features (plan_id, feature_key, value_json) SELECT id, N'leadsphere.support.account_manager.enabled', N'{"enabled":true}' FROM dbo.plans WHERE [key] = N'leadsphere_business';

-- 3) Add-ons (unpublished; search/email packages inactive) ----------------------------------------
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'leadsphere_extra_user')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'leadsphere_extra_user', N'leadsphere', N'Additional user', N'1 additional licensed user', N'recurring', NULL, NULL, NULL, NULL, 1, 0, 1, 0);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'leadsphere_extra_user_month_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'month', 'USD', 4900, 1, N'leadsphere_extra_user_month_usd_v1' FROM dbo.addons WHERE code = N'leadsphere_extra_user';
IF NOT EXISTS (SELECT 1 FROM dbo.addon_entitlements ae JOIN dbo.addons a ON a.id = ae.addon_id WHERE a.code = N'leadsphere_extra_user' AND ae.feature_key = N'leadsphere.users.max')
    INSERT INTO dbo.addon_entitlements (addon_id, feature_key, value_json) SELECT id, N'leadsphere.users.max', N'{"limit":1}' FROM dbo.addons WHERE code = N'leadsphere_extra_user';
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'leadsphere_storage_25gb')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'leadsphere_storage_25gb', N'leadsphere', N'Additional 25 GB storage', N'25 GB of additional storage', N'recurring', NULL, NULL, NULL, NULL, 1, 0, 1, 10);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'leadsphere_storage_25gb_month_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'month', 'USD', 1500, 1, N'leadsphere_storage_25gb_month_usd_v1' FROM dbo.addons WHERE code = N'leadsphere_storage_25gb';
IF NOT EXISTS (SELECT 1 FROM dbo.addon_entitlements ae JOIN dbo.addons a ON a.id = ae.addon_id WHERE a.code = N'leadsphere_storage_25gb' AND ae.feature_key = N'leadsphere.storage.bytes.max')
    INSERT INTO dbo.addon_entitlements (addon_id, feature_key, value_json) SELECT id, N'leadsphere.storage.bytes.max', N'{"limit":26843545600}' FROM dbo.addons WHERE code = N'leadsphere_storage_25gb';
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'leadsphere_ai_boost_s')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'leadsphere_ai_boost_s', N'leadsphere', N'AI Boost S', N'5,000,000 additional AI tokens', N'one_time_credit', N'ai_tokens', 5000000, 12, N'leadsphere.ai.enabled', 1, 0, 1, 20);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'leadsphere_ai_boost_s_one_time_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'one_time', 'USD', 1900, 1, N'leadsphere_ai_boost_s_one_time_usd_v1' FROM dbo.addons WHERE code = N'leadsphere_ai_boost_s';
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'leadsphere_ai_boost_m')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'leadsphere_ai_boost_m', N'leadsphere', N'AI Boost M', N'15,000,000 additional AI tokens', N'one_time_credit', N'ai_tokens', 15000000, 12, N'leadsphere.ai.enabled', 1, 0, 1, 30);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'leadsphere_ai_boost_m_one_time_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'one_time', 'USD', 4900, 1, N'leadsphere_ai_boost_m_one_time_usd_v1' FROM dbo.addons WHERE code = N'leadsphere_ai_boost_m';
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'leadsphere_ai_boost_l')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'leadsphere_ai_boost_l', N'leadsphere', N'AI Boost L', N'50,000,000 additional AI tokens', N'one_time_credit', N'ai_tokens', 50000000, 12, N'leadsphere.ai.enabled', 1, 0, 1, 40);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'leadsphere_ai_boost_l_one_time_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'one_time', 'USD', 14900, 1, N'leadsphere_ai_boost_l_one_time_usd_v1' FROM dbo.addons WHERE code = N'leadsphere_ai_boost_l';
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'leadsphere_ai_boost_xl')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'leadsphere_ai_boost_xl', N'leadsphere', N'AI Boost XL', N'100,000,000 additional AI tokens', N'one_time_credit', N'ai_tokens', 100000000, 12, N'leadsphere.ai.enabled', 1, 0, 1, 50);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'leadsphere_ai_boost_xl_one_time_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'one_time', 'USD', 24900, 1, N'leadsphere_ai_boost_xl_one_time_usd_v1' FROM dbo.addons WHERE code = N'leadsphere_ai_boost_xl';
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'leadsphere_searches_25')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'leadsphere_searches_25', N'leadsphere', N'25 additional AI searches', N'25 additional AI market searches', N'one_time_credit', N'market_searches', 25, NULL, N'leadsphere.research.market.enabled', 0, 0, 1, 60);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'leadsphere_searches_25_one_time_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'one_time', 'USD', 1900, 1, N'leadsphere_searches_25_one_time_usd_v1' FROM dbo.addons WHERE code = N'leadsphere_searches_25';
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'leadsphere_searches_100')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'leadsphere_searches_100', N'leadsphere', N'100 additional AI searches', N'100 additional AI market searches', N'one_time_credit', N'market_searches', 100, NULL, N'leadsphere.research.market.enabled', 0, 0, 1, 70);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'leadsphere_searches_100_one_time_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'one_time', 'USD', 5900, 1, N'leadsphere_searches_100_one_time_usd_v1' FROM dbo.addons WHERE code = N'leadsphere_searches_100';
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'leadsphere_searches_300')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'leadsphere_searches_300', N'leadsphere', N'300 additional AI searches', N'300 additional AI market searches', N'one_time_credit', N'market_searches', 300, NULL, N'leadsphere.research.market.enabled', 0, 0, 1, 80);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'leadsphere_searches_300_one_time_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'one_time', 'USD', 14900, 1, N'leadsphere_searches_300_one_time_usd_v1' FROM dbo.addons WHERE code = N'leadsphere_searches_300';
IF NOT EXISTS (SELECT 1 FROM dbo.addons WHERE code = N'leadsphere_emails_5000')
    INSERT INTO dbo.addons (code, product_key, name, description, kind, credit_type, credit_amount, validity_months, requires_feature_key, is_active, is_public, is_provisional, sort_order)
    VALUES (N'leadsphere_emails_5000', N'leadsphere', N'5,000 additional emails', N'5,000 additional outbound emails', N'one_time_credit', N'outbound_emails', 5000, NULL, NULL, 0, 0, 1, 90);
IF NOT EXISTS (SELECT 1 FROM dbo.addon_prices WHERE lookup_key = N'leadsphere_emails_5000_one_time_usd_v1')
    INSERT INTO dbo.addon_prices (addon_id, version, billing_interval, currency, unit_amount_minor, is_active, lookup_key)
    SELECT id, 1, N'one_time', 'USD', 1900, 1, N'leadsphere_emails_5000_one_time_usd_v1' FROM dbo.addons WHERE code = N'leadsphere_emails_5000';

-- 4) Verified model pricing for the LeadSphere discovery deployment ------------------------------
IF NOT EXISTS (SELECT 1 FROM dbo.ai_model_pricing WHERE provider = N'azure-openai' AND model = N'gpt-5-mini' AND ISNULL(deployment, N'') = N'' AND effective_from = '2025-11-01T00:00:00+00:00')
    INSERT INTO dbo.ai_model_pricing (provider, model, deployment, currency, input_price_per_million, output_price_per_million, cached_input_price_per_million,
        input_weight, output_weight, cached_input_weight, effective_from, effective_to, notes)
    VALUES (N'azure-openai', N'gpt-5-mini', NULL, 'USD', 0.25, 2.00, 0.025, 1, 1, 1, '2025-11-01T00:00:00+00:00', NULL, N'gpt-5-mini 2025-08-07, Global Standard; source Azure Retail Prices API 2026-12-05');
IF NOT EXISTS (SELECT 1 FROM dbo.ai_model_pricing WHERE provider = N'azure-openai' AND model = N'gpt-5-mini' AND ISNULL(deployment, N'') = N'leadsphere-discovery' AND effective_from = '2025-11-01T00:00:00+00:00')
    INSERT INTO dbo.ai_model_pricing (provider, model, deployment, currency, input_price_per_million, output_price_per_million, cached_input_price_per_million,
        input_weight, output_weight, cached_input_weight, effective_from, effective_to, notes)
    VALUES (N'azure-openai', N'gpt-5-mini', N'leadsphere-discovery', 'USD', 0.25, 2.00, 0.025, 1, 1, 1, '2025-11-01T00:00:00+00:00', NULL, N'nexa-open-ai/leadsphere-discovery = gpt-5-mini 2025-08-07, GlobalStandard, centralus; source Azure Retail Prices API 2026-12-05');

COMMIT TRANSACTION;
GO
