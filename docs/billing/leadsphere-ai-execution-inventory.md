# LeadSphere AI execution inventory (Phase 7.1 §6)

Date: 2026-12-06. Scope: every code path in Leadsphere-Api and Leadsphere-Prospecting that can call an AI model or a search provider. Built from the code at the Phase 7.1 commits; counts and behaviours below were read from source and exercised by the tests listed in the last column. SocialMind is out of scope.

**Accounting rules (unchanged commercial decisions).** Tokens are counted 1:1 from the provider's reported usage (no weights, no AI Credits). A *search* is consumed once per logical research execution, reserved **before** the paid work and settled from the discovery job outcome. Lightweight configuration checks consume tokens and **never** a search.

## 1. Inventory

| # | Entry point | Service | Model / deployment | Tokens metered | Entitlement checked | Search consumed | Reservation | Retries | Background |
|---|---|---|---|---|---|---|---|---|---|
| 1 | `POST api/searches/validate-config` (new, Phase 7.1) | `SearchConfigAdvisor` → `IAIService` | `whatsapp-bot` = gpt-4o-mini. Gate: the resolved model must be in `SearchConfigValidation:AllowedModels` (gpt-4o-mini, gpt-4.1-mini), else 503 `config_validation_model_not_allowed` | Yes, actual usage (cap 700 output tokens, 6,000 input characters) | `ai.enabled`, `research.market.enabled` | **No** | AI token reservation only (`BillingMeteredAIService`) | None in the app; the client may repeat the request and each call is new consumption, bounded by the per-org rolling quota (30/hour), 1 concurrent per org and 8 globally | No |
| 2 | `POST api/searches/{id}/pretest` | `SearchService.QueueDiscoveryAsync` → Discovery queue | `leadsphere-discovery` = gpt-5-mini (Discovery Function) | Yes, by the Discovery Function (`DiscoveryAiMetering`, reservation then settlement) | `research.market.enabled` + monthly search limit | **Yes, 1** (operation `search.<id>.preview`) | Search unit reserved before enqueue; the AI reservation is made by the function | The queue may redeliver; the unit is keyed by the job id and settled once | Yes (Service Bus) |
| 3 | `POST api/searches/{id}/run`, `/run-from-feedback` | `SearchService.QueueDiscoveryAsync` | gpt-5-mini | Yes | same as 2 | **Yes, 1 per logical run** | Reserved before enqueue | A failed run releases the unit; a run that produced results or started confirms it | Yes |
| 4 | Agents, scheduled runs and MCP tools that start a search | the same `QueueDiscoveryAsync` (single entry point) | gpt-5-mini | Yes | same | Yes, same rules | Same | Same | Scheduled: by the timer or agent; the search path is identical |
| 5 | `DELETE api/searches/{id}` | `SearchService.DeleteAsync` | none | No | search ownership | **Never refunds**: each active job is settled (confirmed if any work was performed) before deletion | n/a | n/a | No |
| 6 | `POST api/searches` / `PUT api/searches/{id}` | `SearchService` | none | No | — | No (creating or editing does not research) | none | none | No |
| 7 | `POST api/ai-agents/...` (assistant chat) and MCP tools that delegate to `IAiAgentService` | `AiAgentService` → `IAIService` | `whatsapp-bot` (gpt-4o-mini) | Yes | `ai.enabled`, `ai.assistant.enabled` | No | AI token reservation | none | No |
| 8 | `POST api/signals/{id}/analysis` | `SignalAiService` → `IAIService` | `whatsapp-bot` | Yes | `ai.enabled` | No | AI token reservation | none | No |
| 9 | Workflow automation activities that call AI | `WorkflowAIService` → `IAIService` | `whatsapp-bot` | Yes | `ai.enabled` (+ the activity's feature) | No | AI token reservation per call | per the workflow engine's activity retry; each invocation is metered | Yes (workflow runner) |
| 10 | Discovery job (the research itself) | `LeadSphere.Discovery.Function`: `OpenAiExtractionService`, `AiPoweredDiscoveryService`, SerpAPI web search | gpt-5-mini (`leadsphere-discovery`) in dev; prod currently points at `whatsapp-bot` (see §3) | Yes (`DiscoveryAiMetering`) | enforced upstream by the API at enqueue | The unit was already reserved at enqueue | AI reservation inside the function | Service Bus redelivery; AI and search units keyed per job | Yes |
| 11 | Signal evaluation timer and `SignalJobFunction` | monitoring and scoring | no AI call found in these paths | No | — | No | — | — | Yes (timer, queue) |

## 2. What changed in Phase 7.1 (the bypass)

Before: `create` → `pretest` → `delete` could be repeated without consuming a search, because pre-tests and deletion paths bypassed the reservation. Now:

* `QueueDiscoveryAsync` is the **only** way to start research and always reserves a search unit first. The search status is claimed atomically (`TryClaimRunningAsync`): the loser of a concurrent run gets a conflict and never reserves.
* If the reservation fails the previous status is restored (`TryRestoreStatusAsync`).
* `DeleteAsync` cancels active jobs, lists their outcomes and settles each unit. Deleting never refunds consumed work. A recreated identical search is a new logical execution and a new unit.
* The reconciler treats a job that vanished (`not_found`) as consumed (confirms) and a failed job as not performed (releases).
* The default rollout mode stays **Disabled**; with Disabled no billing call is made and nothing changes for current customers.

## 3. Open points and risks (not changed here)

* **Prod Prospecting deployment.** `leadsphere-prospecting-function-prod` is configured with `OpenAI__Deployment=whatsapp-bot` (gpt-4o-mini) while dev uses `leadsphere-discovery` (gpt-5-mini). The metering map handles both, but cost projections assume gpt-5-mini. Align before enforcement.
* **Client repeats.** Check-configuration calls are metered tokens, not searches: a user can run up to 30 per hour per org (configurable). The reference cost is a small fraction of a cent per call; it is bounded, not free.
* **Workflow retries** (row 9) rely on the workflow engine; a retried activity is a new provider call and is metered as such.

## 4. Test evidence

* Leadsphere-Api: `LeadSphereMeteringTests` (4 new accounting tests), `SearchConfigAdvisorTests` (6 tests: model gate, no search consumed, quota, concurrency, output cap, no company or contact produced). Suite 319/319 at commit e2b08c6.
* Live regression scenarios (create→test→delete loop, concurrent run/delete, recreate, retries, billing outage, three rollout modes) are listed in `phase-7-integration-report.md` (Phase 7.1 section).
