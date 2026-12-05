# Pending commercial validation and open items

Nothing below was invented: these values were not in the specification and are left **without a plan value** (the feature is therefore
*not included* in any plan until CreativeOne decides). All 63 NextHire features are seeded with `rollout_status = planned`, so the
public catalog does not advertise any of them until they are switched to `available` / `beta`.

## Features without a commercial value (40)

| Area | Feature keys |
|---|---|
| Core | `jobs.archived.unlimited` |
| AI capabilities | `ai.resume_parsing.enabled`, `ai.candidate_scoring.enabled`, `ai.candidate_summary.enabled`, `ai.job_description.enabled`, `ai.candidate_matching.enabled` |
| AI agents | `ai.agents.whatsapp_screening.enabled`, `ai.agents.follow_up.enabled`, `ai.agents.interview_scheduling.enabled`, `ai.agents.contextual_memory.enabled`, `ai.agents.advanced_configuration.enabled`, `ai.agents.analytics.enabled` |
| Messaging | `messaging.bulk.enabled`, `messaging.scheduled.enabled`, `messaging.automated_followups.enabled`, `messaging.custom_email_domain.enabled` |
| Sourcing | `sourcing.qr.enabled`, `sourcing.whatsapp.enabled`, `sourcing.referrals.enabled`, `sourcing.meta_integration.enabled`, `sourcing.automatic_assignment.enabled`, `sourcing.advanced_analytics.enabled` |
| Automation | `automation.conditional.enabled`, `automation.external_triggers.enabled`, `automation.advanced_builder.enabled` |
| Analytics | `analytics.basic.enabled`, `analytics.recruiter_performance.enabled`, `analytics.source_performance.enabled`, `analytics.scheduled_reports.enabled`, `analytics.executive_reports.enabled` |
| Integrations | `integrations.microsoft365.enabled`, `integrations.google_workspace.enabled`, `integrations.api.enabled`, `integrations.webhooks.enabled` |
| Security | `security.custom_roles.enabled`, `security.advanced_audit_logs.enabled` |
| Support | `support.email.enabled`, `support.priority.enabled`, `support.account_manager.enabled`, `support.onboarding.hours` |

Set them with `PUT v1/admin/billing/plans/{key}/entitlements` (or a new seed script) once approved.

## Derived values (please confirm)

* `ai.enabled = true` on all three plans (every plan includes AI tokens).
* `automation.enabled` = Starter false / Professional true / Business true (derived from the automation limits table).

## Other decisions

* **AI model prices**: none seeded. Required before AI metering can be used (`422 model_pricing_missing`).
* **AI Boost** prices and sizes are flagged provisional (`addons.is_provisional = 1`).
* **AI Boost cost budget**: when `addons.cost_budget_usd` is NULL the budget is derived from the buyer's plan (budget per token × tokens).
  Set an explicit value per add-on if finance prefers a fixed budget.
* **Trial days**: plans are seeded with `trial_days = 0`.
* **Taxes** (Stripe Tax), **coupons/promotions**, **seat-based (per-user) pricing** and **multi-currency** are not configured (USD only).
* **Upgrade proration**: `always_invoice` (customer pays the difference immediately). Alternative: `create_prorations` (charged on the next invoice).
* **Legacy plans** (`free`, `starter`, `growth`, `pro`) and the legacy `v1/billing/*` endpoints remain for backward compatibility; plan a migration
  of existing organizations to the new NextHire plans and a deprecation date.
* **Product integration**: NextHire does not call the entitlement / metering APIs yet (out of scope: no feature gating in products).
