# NextHire commercial entitlement matrix

Approved on 2026-12-05. Applied by `scripts/billing/002-billing-seed-nexthire.sql` and `scripts/billing/003-billing-complete-nexthire-entitlements.sql`, which are generated from one source table. Tests in `tests/NexaApi.Tests/Billing/CommercialMatrixTests.cs` check these values against the SQL.

**Prices:**

| Plan | Monthly (USD) | Annual (USD) |
|---|---:|---:|
| Starter | 149 | 1,428 |
| Professional | 399 | 3,828 |
| Business | 799 | 7,668 |

**Rules:**
- Monthly allowances renew every month, including on annual plans.
- `Unlimited` is stored as `{"limit":-1}`. A feature that is not included is stored explicitly (`{"enabled":false}` / `{"limit":0}`).
- Autonomous AI agents have no commercial quantity limit; token allowances, the AI budget and technical safeguards still constrain them.
- **Rollout:** `available` means the NextHire audit verified the feature (see [nexthire-feature-availability.md](nexthire-feature-availability.md)). `planned` means it is sold but not yet advertised.


## Limits (capacity, consumption, budget)

| Key | Capability | Starter | Professional | Business | Rollout | New key |
|---|---|---|---|---|---|---|
| `users.recruiter.max` | Recruiter seats | 3 | 8 | 20 | available |  |
| `users.hiring_manager.max` | Hiring manager seats | 5 | 20 | 50 | planned |  |
| `jobs.active.max` | Active jobs | 10 | 30 | 75 | available |  |
| `candidates.total.max` | Candidates | 10,000 | 50,000 | 200,000 | available |  |
| `storage.bytes.max` | Storage — 5 / 25 / 100 GB | 5 GB | 25 GB | 100 GB | planned |  |
| `ai.tokens.monthly` | Monthly AI tokens | 5,000,000 | 25,000,000 | 75,000,000 | planned |  |
| `ai.budget.monthly` | Internal monthly AI budget — internal, not customer-visible | $10 | $35 | $80 | planned |  |
| `messaging.email.monthly` | Monthly emails | 2,000 | 10,000 | 30,000 | planned |  |
| `messaging.whatsapp.monthly` | Monthly WhatsApp messages — provider fees billed separately | 500 | 2,500 | 7,500 | available |  |
| `messaging.whatsapp.numbers.max` | WhatsApp numbers | 1 | 2 | 5 | planned |  |
| `sourcing.campaigns.active.max` | Active sourcing campaigns | 3 | 15 | 50 | available |  |
| `sourcing.landing_pages.max` | Landing pages | 3 | 15 | 50 | planned |  |
| `pipelines.custom.max` | Custom pipelines | 1 | 10 | Unlimited | planned |  |
| `fields.custom.max` | Custom fields | 10 | 50 | 200 | planned |  |
| `forms.application.max` | Application forms | 3 | 20 | Unlimited | planned |  |
| `talent_pools.max` | Talent pools | 3 | 20 | Unlimited | planned |  |
| `org.departments.max` | Departments | 3 | 10 | Unlimited | planned | yes |
| `org.locations.max` | Hiring locations | 3 | 15 | Unlimited | planned | yes |
| `messaging.email_templates.max` | Email templates | 20 | 100 | Unlimited | available | yes |
| `messaging.whatsapp_templates.max` | WhatsApp templates | 10 | 50 | Unlimited | planned | yes |
| `automation.workflows.active.max` | Automation workflows | 0 | 15 | 50 | available |  |
| `automation.executions.monthly` | Monthly automation executions | 0 | 5,000 | 25,000 | available |  |
| `analytics.custom_dashboards.max` | Custom dashboards | 0 | 3 | 20 | planned |  |
| `support.onboarding.hours` | Assisted onboarding hours | 0 | 1 | 3 | planned |  |

## Included in all plans

| Key | Capability | Starter | Professional | Business | Rollout | New key |
|---|---|---|---|---|---|---|
| `ai.enabled` | AI features | ✓ | ✓ | ✓ | available |  |
| `jobs.management.enabled` | Job management | ✓ | ✓ | ✓ | available | yes |
| `jobs.archived.unlimited` | Unlimited archived jobs | ✓ | ✓ | ✓ | planned |  |
| `hires.completed.unlimited` | Unlimited completed hires | ✓ | ✓ | ✓ | planned | yes |
| `candidates.management.enabled` | Candidate management | ✓ | ✓ | ✓ | available | yes |
| `pipelines.kanban.enabled` | Kanban pipelines | ✓ | ✓ | ✓ | available | yes |
| `candidates.notes_history.enabled` | Candidate notes and history | ✓ | ✓ | ✓ | available | yes |
| `tasks.enabled` | Task management | ✓ | ✓ | ✓ | available | yes |
| `candidates.resume_import.enabled` | Resume import | ✓ | ✓ | ✓ | available | yes |
| `candidates.export.enabled` | Candidate export | ✓ | ✓ | ✓ | available | yes |
| `candidates.duplicate_detection.enabled` | Duplicate candidate detection | ✓ | ✓ | ✓ | planned | yes |
| `ai.resume_parsing.enabled` | AI resume parsing | ✓ | ✓ | ✓ | planned |  |
| `ai.candidate_scoring.enabled` | AI candidate scoring | ✓ | ✓ | ✓ | available |  |
| `ai.candidate_summary.enabled` | AI candidate summaries | ✓ | ✓ | ✓ | available |  |
| `ai.job_description.enabled` | AI job description generation | ✓ | ✓ | ✓ | planned |  |
| `ai.candidate_matching.enabled` | AI candidate matching | ✓ | ✓ | ✓ | planned |  |
| `messaging.inbox.enabled` | Messaging inbox | ✓ | ✓ | ✓ | planned | yes |
| `messaging.conversation_history.enabled` | Conversation history | ✓ | ✓ | ✓ | planned | yes |
| `sourcing.dashboard.enabled` | Sourcing dashboard | ✓ | ✓ | ✓ | available | yes |
| `sourcing.qr.enabled` | QR recruiting | ✓ | ✓ | ✓ | planned |  |
| `sourcing.whatsapp.enabled` | WhatsApp sourcing | ✓ | ✓ | ✓ | available |  |
| `sourcing.manual.enabled` | Manual sourcing | ✓ | ✓ | ✓ | available | yes |
| `sourcing.referrals.enabled` | Employee referrals | ✓ | ✓ | ✓ | planned |  |
| `notifications.basic.enabled` | Basic notifications | ✓ | ✓ | ✓ | planned | yes |
| `analytics.basic.enabled` | Recruitment analytics — recruitment dashboard, job performance, pipeline and time-to-hire analytics | ✓ | ✓ | ✓ | planned |  |
| `security.rbac.enabled` | Role-based access control | ✓ | ✓ | ✓ | planned | yes |
| `security.audit_logs.enabled` | Basic audit logs | ✓ | ✓ | ✓ | planned | yes |
| `support.email.enabled` | Email support | ✓ | ✓ | ✓ | planned |  |

## Professional and Business

| Key | Capability | Starter | Professional | Business | Rollout | New key |
|---|---|---|---|---|---|---|
| `candidates.bulk_actions.enabled` | Bulk candidate actions | — | ✓ | ✓ | planned | yes |
| `jobs.approval_workflows.enabled` | Job approval workflows | — | ✓ | ✓ | planned | yes |
| `jobs.screening_questions.enabled` | Custom screening questions per job | — | ✓ | ✓ | available | yes |
| `ai.agents.enabled` | Autonomous AI agents | — | ✓ | ✓ | available |  |
| `ai.agents.unlimited` | Unlimited AI agents — no commercial quantity limit; execution limited by tokens and budget | — | ✓ | ✓ | available |  |
| `ai.agents.whatsapp_screening.enabled` | AI WhatsApp screening | — | ✓ | ✓ | planned |  |
| `ai.candidate_ranking.enabled` | AI candidate ranking | — | ✓ | ✓ | planned | yes |
| `ai.agents.follow_up.enabled` | AI follow-up agents | — | ✓ | ✓ | available |  |
| `ai.agents.interview_scheduling.enabled` | AI interview scheduling | — | ✓ | ✓ | planned |  |
| `ai.agents.contextual_memory.enabled` | Contextual memory per job | — | ✓ | ✓ | planned |  |
| `ai.agents.analytics.enabled` | AI agent analytics | — | ✓ | ✓ | available |  |
| `messaging.bulk.enabled` | Bulk messaging | — | ✓ | ✓ | planned |  |
| `messaging.scheduled.enabled` | Scheduled messaging | — | ✓ | ✓ | planned |  |
| `messaging.automated_followups.enabled` | Automated follow-ups | — | ✓ | ✓ | available |  |
| `messaging.custom_email_domain.enabled` | Custom email domains | — | ✓ | ✓ | planned |  |
| `messaging.advanced_analytics.enabled` | Advanced messaging analytics | — | ✓ | ✓ | planned | yes |
| `sourcing.meta_integration.enabled` | Facebook and Instagram lead integration | — | ✓ | ✓ | available |  |
| `sourcing.automatic_assignment.enabled` | Automatic lead assignment | — | ✓ | ✓ | planned |  |
| `sourcing.advanced_analytics.enabled` | Source conversion and cost-per-applicant analytics — source conversion analytics, cost-per-applicant analytics | — | ✓ | ✓ | planned |  |
| `automation.enabled` | Workflow automation | — | ✓ | ✓ | available |  |
| `automation.stage_based.enabled` | Stage-based automation | — | ✓ | ✓ | available | yes |
| `automation.task_creation.enabled` | Automatic task creation | — | ✓ | ✓ | available | yes |
| `automation.candidate_communication.enabled` | Automated candidate communication | — | ✓ | ✓ | available | yes |
| `automation.conditional.enabled` | Conditional workflows | — | ✓ | ✓ | available |  |
| `automation.recruiter_assignment.enabled` | Automatic recruiter assignment | — | ✓ | ✓ | planned | yes |
| `analytics.recruiter_performance.enabled` | Recruiter performance analytics | — | ✓ | ✓ | planned |  |
| `analytics.source_performance.enabled` | Source performance analytics | — | ✓ | ✓ | planned |  |
| `analytics.conversion_funnel.enabled` | Conversion funnel analytics | — | ✓ | ✓ | planned | yes |
| `integrations.microsoft365.enabled` | Microsoft 365 integration | — | ✓ | ✓ | planned |  |
| `integrations.google_workspace.enabled` | Google Workspace integration | — | ✓ | ✓ | planned |  |
| `support.priority.enabled` | Priority support | — | ✓ | ✓ | planned |  |

## Business only

| Key | Capability | Starter | Professional | Business | Rollout | New key |
|---|---|---|---|---|---|---|
| `ai.agents.advanced_configuration.enabled` | Advanced AI agent configuration | — | — | ✓ | planned |  |
| `ai.agents.advanced_analytics.enabled` | Advanced AI agent analytics | — | — | ✓ | planned | yes |
| `analytics.cost_per_hire.enabled` | Cost-per-hire analytics | — | — | ✓ | planned | yes |
| `analytics.campaign_roi.enabled` | Campaign ROI analytics | — | — | ✓ | planned | yes |
| `automation.external_triggers.enabled` | External webhook triggers | — | — | ✓ | planned |  |
| `automation.advanced_builder.enabled` | Advanced workflow builder | — | — | ✓ | available |  |
| `analytics.scheduled_reports.enabled` | Scheduled reports | — | — | ✓ | planned |  |
| `analytics.executive_reports.enabled` | Executive reports | — | — | ✓ | planned |  |
| `analytics.department_comparison.enabled` | Department comparison | — | — | ✓ | planned | yes |
| `integrations.api.enabled` | REST API access | — | — | ✓ | planned |  |
| `integrations.webhooks.enabled` | Webhooks | — | — | ✓ | planned |  |
| `security.custom_roles.enabled` | Custom roles | — | — | ✓ | planned |  |
| `security.advanced_audit_logs.enabled` | Advanced audit logs | — | — | ✓ | planned |  |
| `support.account_manager.enabled` | Dedicated account manager | — | — | ✓ | planned |  |

## Platform guarantees (no key)

Data encryption, tenant isolation, and data export and deletion apply to every plan. They are not features that can be switched on or off per plan, so they have no entitlement key.

## Recurring add-ons (approved proposal, unpublished)

Created with `is_public = 0`. Customers cannot buy them until commercial release is approved, but admins can assign them (`PUT v1/admin/billing/orgs/{org}/products/nexthire/addons/{code}`).

| Code | Adds per unit | Monthly USD | Extends |
|---|---|---:|---|
| `extra_recruiter` | +1 recruiter seat | 39 | `users.recruiter.max` |
| `extra_hiring_managers` | +5 hiring manager seats | 19 | `users.hiring_manager.max` |
| `extra_jobs` | +10 active jobs | 49 | `jobs.active.max` |
| `extra_storage` | +25 GB storage | 15 | `storage.bytes.max` |
| `extra_candidates` | +25,000 candidates | 19 | `candidates.total.max` |
| `extra_whatsapp_number` | +1 WhatsApp number (provider fees billed separately) | 25 | `messaging.whatsapp.numbers.max` |

- WhatsApp provider fees are billed separately.
- There is no "additional agent" add-on, because agents have no quantity limit.
- Removing an add-on or cancelling never deletes business data. NextHire only stops creating new resources above the limit.
- Monthly add-on prices can only be combined with monthly plans, because Stripe requires a single billing interval per subscription. Annual prices for add-ons are an open decision.

## AI Boost (one-time, provisional, unchanged)

| Code | Tokens | USD |
|---|---:|---:|
| `ai_boost_s` | 5,000,000 | 19 |
| `ai_boost_m` | 15,000,000 | 49 |
| `ai_boost_l` | 50,000,000 | 149 |
| `ai_boost_xl` | 100,000,000 | 249 |

Each pack expires after 12 months.
