# LeadSphere feature availability and enforcement matrix (Phase 6)

**Audit date:** 2026-12-05. The audit covered Leadsphere-Api, Leadsphere-Prospecting and Leadsphere-Web at `develop`: c1f037b, 226a4c8 and 77eb72e.

The approved commercial matrix defines the **intended packaging**. It does not prove that a feature exists. Rollout status in Nexa follows this table:

* **available**: the capability exists in the LeadSphere code, Phase 6 enforces it, and it is advertised.
* **partial**, **planned** or **not implemented**: the feature stays `planned` in Nexa. It is not advertised, and no usage metric is shown as zero for it.

`LeadSphereCatalogTests.Available_features_are_sold_and_match_the_availability_audit` checks that this table and script 007 agree.

| Key | Commercial feature | Audit | Evidence in LeadSphere | Phase 6 enforcement |
|---|---|---|---|---|
| `users.max` | Licensed users | **available** | Users and memberships live in Nexa; LeadSphere has no team/invite endpoints. A LeadSphere seat is activated when a member first signs in (`FinishLoginAsync`) | Seat activation at sign-in (`ls_licensed_users`, app lock); release by an org admin |
| `prospects.stored.max` | Stored prospects | **available** | `ls_companies` (`CompaniesController` create, discovery inserts) | Manual create (`CompaniesController`). Discovery inserts are **not** capped: one run can overflow by up to its batch size (reported as over capacity; see `leadsphere-integration.md` §5) |
| `searches.saved.max` | Saved searches | **available** | `ls_searches` (`SearchesController` create/duplicate) | Create and duplicate |
| `monitors.active.max` | Active monitors | **available** | `ls_signals` (`SignalsController` create) | Create |
| `lists.max` | Prospect lists | **available** | `ls_saved_lists` (`SavedListsController` create) | Create |
| `icp.profiles.max` | ICP profiles | **partial** | ICP is JSON inside `ls_org_agents.context`; no ICP profile entity | Not enforced (no countable resource) |
| `signals.history.days` | Signal history | **partial** | `ls_signal_events`/snapshots exist; no retention or visibility window | Not enforced; history is never deleted |
| `email.accounts.max` | Connected email accounts | **partial** | One hosted sender identity per org (`ls_source_connections` code `email`); no mailbox OAuth | Not enforced (structurally 1) |
| `outreach.campaigns.max` | Outreach campaigns | **partial** | `ls_campaigns` are Meta/LinkedIn ad campaigns; email outreach runs through workflows | Not enforced (commercial definition pending) |
| `messaging.email_templates.max` | Email templates | **available** | `ls_message_templates` channel email (`TemplatesController` create) | Create (email channel) |
| `automation.workflows.active.max` | Custom workflows | **available** | `ls_wf_definitions` (`WorkflowDefinitionsController` create) | Create |
| `storage.bytes.max` | Storage | **not implemented** | No file storage; documents are external Nexa.Documents SAS links | Not enforced |
| `ai.tokens.monthly` | Monthly AI tokens | **available** | Azure OpenAI chat (`AzureOpenAIService` via `MeteredAIService`) and the discovery function (gpt-5-mini) | Nexa AI reservation before every call, confirmation with provider usage |
| `search.market.monthly` | Monthly AI market searches | **available** | Discovery jobs (`SearchService.QueueDiscoveryAsync` → Service Bus → `DiscoveryJobFunction`) | One unit per logical search run, reserved when the discovery job is queued (operation key `{searchId}:{runId}`; Nexa idempotency key `ls:{recordId}:…`), confirmed or released by the Leadsphere-Api reconciler from the job outcome. Pretests are free |
| `messaging.email.monthly` | Monthly outbound emails | **available** | `EmailService` → Messenger Function (SendGrid) | One unit per recipient, reserved before submit (`X-Message-Id`), confirmed on Messenger acceptance |
| `automation.executions.monthly` | Monthly workflow executions | **available** | `ls_wf_executions` (`WorkflowTriggerService`, executions API) | One unit per execution (manual and trigger), reserved before start, keyed by the execution id |
| `ai.budget.monthly` | Internal monthly AI budget | **available** | Internal cost budget enforced by Nexa AI reservations | Nexa (internal, never shown to customers) |
| `data_providers.budget.monthly` | Internal monthly external data budget | **planned** | SerpAPI / Google CSE / Bing calls have no cost ledger | Not enforced (provider costs not measured per org) |
| `infrastructure.budget.monthly` | Internal monthly infrastructure allocation | **planned** | Allocation target only | Not enforced |
| `ai.enabled` | AI features | **available** | AI chat, signal analysis, discovery extraction | AI gateway |
| `research.market.enabled` | AI Market Research | **available** | AIPoweredSearch / ClassicSearch discovery | Search queue |
| `signals.enabled` | Buying Signals | **available** | `SignalsController`, function timer + queue | Monitor create/evaluate |
| `pipeline.enabled` | Lead Pipeline | **available** | `ls_leads`, `LeadsController` | Access only |
| `research.company.enabled` | Company research | **available** | Discovery enrichment, `OpenAiExtractionService.ExtractAsync`, market data | Through search/AI metering |
| `research.contact.enabled` | Contact research | **available** | LinkedIn-via-search, email pattern + MX check (no paid enrichment provider) | Through search/AI metering |
| `ai.assistant.enabled` | Basic AI assistant | **available** | Agent chat (`POST /api/ai-agents/{id}/chat`) and signal chat | AI gateway |
| `export.enabled` | Prospect export | **not implemented** | No export/CSV code | — |
| `analytics.dashboard.enabled` | Commercial dashboard | **available** | `GET /api/dashboard/summary` | Access only |
| `analytics.search.enabled` | Search analytics | **partial** | Status counts in the dashboard only; no search analytics endpoint | — |
| `analytics.signals.enabled` | Signal analytics | **available** | Signal AI analysis, snapshots and events | AI gateway |
| `support.email.enabled` | Email support | **planned** | Commercial service, not code (same policy as NextHire) | — |
| `discovery.automated.enabled` | Automated discovery | **available** | Research agent on schedule (`EmmaResearchHostedService`) | Agent run gate |
| `ai.agents.enabled` | Autonomous AI agents | **available** | `AgentCatalog` (7 v1 agents) | Hire/run gate |
| `ai.agents.unlimited` | Unlimited configured agents | **available** | No agent count limit exists | No limit introduced (shared token pool) |
| `qualification.auto.enabled` | Automatic prospect qualification | **available** | Qualifier playbook (rule-based) + discovery fit scores | Agent run gate |
| `scoring.custom.enabled` | Custom scoring | **partial** | ICP/context fields only; no user-defined scoring model | — |
| `ai.agents.research.enabled` | Research Agent | **available** | Agent `research` (Emma) | Hire/run gate |
| `ai.agents.signal.enabled` | Signal Agent | **available** | Agent `signal` (Dex) | Hire/run gate |
| `ai.agents.qualifier.enabled` | Qualifier Agent | **available** | Agent `qualifier` (Maya) | Hire/run gate |
| `ai.agents.outreach.enabled` | Sales Outreach Agent | **available** | Agent `outreach` (Leo) | Hire/run gate |
| `ai.agents.followup.enabled` | Follow-up Agent | **available** | Agent `followup` (Sophie) | Hire/run gate |
| `ai.agents.meeting_booker.enabled` | Meeting Booker Agent | **available** | Agent `meeting` (Noah, Calendly) | Hire/run gate |
| `ai.agents.list_icp.enabled` | List & ICP Agent | **not implemented** | No List & ICP agent in `AgentCatalog` | — |
| `team.collaboration.enabled` | Team collaboration | **not implemented** | No invite/member endpoints or team UI | — |
| `automation.enabled` | Sales automation | **available** | Workflow automation + agent triggers | Workflow create/execute gate |
| `ai.agents.scheduled.enabled` | Scheduled agent executions | **available** | Hosted scheduler runs due agents every minute | Scheduler skips orgs without the entitlement |
| `ai.agents.analytics.enabled` | Agent statistics | **available** | `ls_org_agents` counters, `GET /api/ai-agents/usage` | Access only |
| `support.priority.enabled` | Priority support | **planned** | Commercial service, not code | — |
| `ai.agents.advanced_config.enabled` | Advanced agent configuration | **available** | Agent context/status configuration (`PATCH /api/ai-agents/{id}/context`) | Not gated (configuration is required for every agent; see limitations) |
| `integrations.crm.advanced.enabled` | Advanced CRM integrations | **not implemented** | No CRM integration | — |
| `api.rest.enabled` | REST API access | **partial** | MCP server at `/mcp` with the user JWT; no org API keys | — |
| `webhooks.enabled` | Webhooks | **not implemented** | Inbound email/WhatsApp webhooks only; no outbound webhooks | — |
| `roles.custom.enabled` | Custom roles | **not implemented** | No role claims or policies | — |
| `reports.custom.enabled` | Custom reports | **not implemented** | Dashboard summary only | — |
| `support.account_manager.enabled` | Dedicated account manager | **planned** | Commercial service, not code | — |

## Not implemented or partial (stay `planned`)

These are **not** built in Phase 6, following the instruction not to implement unrelated missing modules:
* prospect export
* the List & ICP agent
* team collaboration (invitations)
* advanced CRM integrations
* REST API keys
* outbound webhooks
* custom roles
* custom reports
* file storage
* search analytics
* custom scoring

The following are partial today, and their limits are configured but **not enforced**:
* ICP profiles
* signal history window
* connected email accounts
* outreach campaigns

A commercial definition is needed first, for example whether ad campaigns count as outreach campaigns.

Support services are commercial commitments, not code. They stay `planned`, as in NextHire.
