# Production readiness checklist

# Phase 9.1.C: consolidated production checklist (prepared 2026-12-09, NOTHING executed)

Scope frozen by the owner: no active customers, so there is no migration, grandfathering or customer transition work. Nothing below runs until the owner gives the single final authorization. Production is untouched.

**Verdict: development is accepted; production is NOT configured.** `nexa-api-prod` has no billing configuration at all (no Stripe keys, no admin signing keys, no allowed origins, no rollout settings); `nexthire-api-prod` and `leadsphere-api-prod` have no `NexaBilling__*` or `BillingEnforcement__Mode` settings. That is why enforcement is off in production today.

## Execution record (2026-12-09, owner authorization: rotation and deployment with rollout Disabled)

Done: (1) production keys rotated (`Provisioning__ApiKey` in the three production APIs, `Nexa__ApiKey` in the two product APIs; the old values now answer 401); (2) restore point recorded 19:29 UTC (point-in-time restore, 7 days; no database copy was made, so no new resource); (3) `NexaCoreDB-prod`: Nexa-Web scripts 001 to 003 (script 002 applied **without** the legacy Starter backfill: the 53 existing organizations got no subscription and neither product gates access on the license key), then billing scripts 001 to 013; the production catalog equals development, 0 public LeadSphere plans; (4) `nexa-api-prod` configured (admin signing and JWT keys, redirect origins, per-product service clients stored as hashes, maintenance worker off) and `nexthire-api-prod` / `leadsphere-api-prod` given `NexaBilling__*` and `BillingEnforcement__Mode=Disabled`; (5) `develop` promoted to the default branch and deployed: Nexa-Api `e3b4be0`, Nexthire-Api `3978e63`, Leadsphere-Api `ddb8f2b`, Nexthire-Web `2a1cfa8`, Leadsphere-Web `aea090d`, Messenger `1ce8a46`, Document `b640bb8`, Prospecting `775c3a6`; startup created `nh_billing_usage`, `nh_trial_requests`, `ls_billing_usage`, `ls_trial_requests`, `ls_licensed_users`; every app answers.

**Not done (not authorized or needs a new resource):** Stripe Live and the webhook, the production admin site (Nexa-Web) and its CORS origin, the `leadsphere-signal-jobs-prod` queue, the real AI endpoint in `leadsphere-api-prod`, the Application Insights wiring (no production component exists for Nexa-Api), the internal smoke test (section D) and everything in step 8. Production rollout is Disabled everywhere and nothing is published. Legacy plans `free`, `starter`, `growth`, `pro` were deleted by script 013 (no subscription referenced them).

## A. Deployment sequence (each step has a stop condition)

| # | Step | Detail | Stop if |
|---|---|---|---|
| 0 | Owner authorization | One approval covering A1 to A10 below | not given |
| 1 | Backups | All three prod databases have point-in-time restore of **7 days** (Basic tier), no long-term retention. Before any change take a named copy of each of the three prod databases (`az sql db copy`, Basic tier, about $0.17 a day each; delete after the 7-day observation) | copy not Online |
| 2 | Rotate prod service keys | `Provisioning__ApiKey` in `nexa-api-prod`, `nexthire-api-prod`, `leadsphere-api-prod` (same new value, distinct from dev); `Nexa__ApiKey` in the two product APIs (nothing validates it today; give it its own value) | any app still holds the old value (the old value is public in git history) |
| 3 | Production configuration of `nexa-api-prod` | See section B | a required name is missing |
| 4 | SQL migrations | Run `scripts/billing/001` to `013` in order on `NexaCoreDB-prod` from a reviewed script (013 deletes the four obsolete NextHire test plans only if no subscription references them, else it stops). Product databases (`NexthireDB-prod`, `LeadsphereDB-prod`) create their additive tables at startup (accepted, T1) | a script errors; restore from the step-1 copy |
| 5 | Deploy `develop` to production | Existing Azure DevOps pipelines: `nexa-api-prod` first, then `nexthire-api-prod`, `leadsphere-api-prod`, the three function apps, then the webs. Rollout stays **Disabled** | health or `401` probes fail |
| 6 | Stripe Live | Section C | any item fails |
| 7 | Internal production smoke test | Section D (bounded, internal organizations only, instead of a 14-day ObserveOnly wait) | any scenario fails |
| 8 | Commercial activation | Separate owner authorization: enable Enforced and publish plans | not given |

## B. Production configuration (names only; values come from the owner or Key Vault later)

| App | Setting | Action |
|---|---|---|
| nexa-api-prod | `Billing__Stripe__SecretKey`, `Billing__Stripe__WebhookSecret`, `Billing__Stripe__AllowLiveMode=true`, `Billing__Stripe__PortalConfigurationId` | live values only here; never in dev |
| nexa-api-prod | `Billing__AdminAuth__SigningKey`, `AdminConsole__Jwt__SecretKey` | two distinct strong random values (the dev values must not be reused) |
| nexa-api-prod | Production CORS: the admin site origin (and the product web origins) in the allowed-origins settings | no wildcard |
| nexa-api-prod | `Billing__AdminAuth__PermissionCacheSeconds=0` (the default; do not raise it) | F1: a disabled administrator loses access on the next request. F6 needs nothing unless a proxy or Front Door is later put in front of the app (then configure `ForwardedHeaders` with known proxies) |
| nexa-api-prod | `APPLICATIONINSIGHTS_CONNECTION_STRING` of the production component | enables the `billing.*` meters (exporter merged, only active with this setting) |
| nexa-api-prod | `Billing__Maintenance__*` | worker already enabled by default (expires trials, reconciles) |
| nexthire-api-prod, leadsphere-api-prod | `NexaBilling__BaseUrl`, `NexaBilling__ServiceKey` (own value per product), `BillingEnforcement__Mode=Disabled` | Disabled until step 8 |
| leadsphere-api-prod | `AI__AzureOpenAI__Endpoint` | **currently a placeholder**: set the real Azure OpenAI endpoint, key and deployment names and the metering model map. Cost: usage only |
| leadsphere-prospecting-function-prod | `SignalJobsQueueName=leadsphere-signal-jobs-prod` and the queue itself | **queue does not exist**: create it in the production Service Bus namespace. Cost: negligible |
| leadsphere-prospecting-function-prod | `APPLICATIONINSIGHTS_CONNECTION_STRING` | **points to the development component**: set it to `leadsphere-prospecting-function-prod` |
| nexthire-api-prod and the other apps | production Application Insights connection | existing component, no new resource |
| Nexa-Web (admin) | **no production site exists** | create a Web App on the existing `NexaServicePlan` (no extra cost), build with the production API URL, owner seeded with the CLI (`seed-admin`), admin CORS as above |

## C. Stripe Live (USD only)

- [ ] Live keys only in production settings (above). Webhook endpoint `https://<nexa-api-prod host>/v1/integrations/stripe/webhook` (not the old `/v1/billing/webhooks/stripe`), API version `2025-12-15.clover`, the event list of `stripe-setup-checklist.md` §1; verify one signed delivery in the console.
- [ ] **Adaptive Pricing disabled** in the live Dashboard and no non-USD presentment currency enabled; sessions are created USD-only and foreign-currency events are ignored (already enforced in code and verified in development).
- [ ] Live Customer Portal configuration: payment methods, billing details, invoice history on; cancellation, pause and subscription update **off** (same as the tested test-mode configuration); set `PortalConfigurationId`.
- [ ] Catalog sync `dryRun=true`, review, then `dryRun=false`. Prices are versioned; the approved prices do not change.
- [ ] Tax, statement descriptor, receipts, dunning, Radar and dispute contact decided by the owner; payouts verified by finance.

## D. Bounded internal production smoke test (replaces the 14-day ObserveOnly period)

Internal organizations only, rollout `Enforced` on those organizations' path for the duration of the test, everything removed afterwards:

1. Health and 401 probes on all prod apps; admin sign-in per role; Admin and Viewer denied on the platform writes.
2. NextHire free trial: register an internal organization, first verified sign-in starts the 14-day trial (no card); a fourth job is refused; the trial is moved to its end and access stops.
3. LeadSphere trial and one search and one AI call: usage and tokens recorded once, no open reservation.
4. One real paid checkout with the smallest plan (or a $1 private agreement price) in Stripe Live, USD, webhook processed, invoice reconciled; refund it and confirm the grant is revoked; one dispute simulation is not possible in Live, rely on the test-mode evidence.
5. Customer Portal opens for the internal organization only.
6. Telemetry arrives in the production Application Insights component (`billing.*` metrics) and the production queue drains.
7. Messenger: one e-mail and one WhatsApp message to **owner-authorized recipients**.

## E. Rollback

`production-rollback-runbook.md` applies unchanged: set `BillingEnforcement__Mode=Disabled` in both product APIs (immediate, no deployment), disable the Stripe live webhook endpoint if needed, redeploy the previous artifact, and restore a database from the step-1 copy or point-in-time restore (7 days) only for a schema failure. Scripts 001 to 013 are additive except 013's deletion of unreferenced obsolete plans (restorable from the copy).

## F. Status of earlier gates after Phase 9.1.B

T5 (metrics exporter) closed in development (Application Insights receives `billing.*` metrics), T18 rotated, T26 to T29 (F4, F1, F2, F3, F5, F6) fixed and accepted on Azure dev, the corrective PRs (Nexa-Api #12, Document-Function #14, Leadsphere-Api #18, Nexthire-Api #55) merged into `develop`; T22 minor items (Nexthire-Web raw i18n key, duplicate-template 500) were not re-verified in this phase. Still open for production: T19 and T20 (AI endpoint, signal queue), T23 production key rotation, T24 telemetry wiring, T4 and T17 (Stripe Live).

---

# Production readiness checklist (Phase 7)

**Verdict (2026-12-06): NOT ready for production.**
* The code is integration-ready for Phase 8 (PRs into `develop`).
* Production (Phase 9.1) needs the blockers in §1 closed.
* Publication (Phase 9.3) additionally needs the owner decisions in §2.

## Phase 8 status (2026-12-07)

* Nine coordinated draft PRs target `develop` (see `phase-8-pr-coordination-report.md`); none is merged, nothing is deployed or published, production enforcement stays disabled.
* Final commercial adjustment applied: AI Boost 5M **$29** (migration 012, unpublished). Professional / Business: prices and allowances unchanged by owner decision; margin issue (below the 75 % / 70 % subscription targets, **not** below 60 %) stays an open **commercial publication gate**.
* Open production gates for Phase 9.1: public webhook endpoint with a pinned supported API version and direct-delivery verification (`production-deployment-runbook.md` §5.1), Stripe live configuration, production migrations 001–012, credential rotation for the Document function history.

## 0. Three separate readiness verdicts (Phase 7.1 §22)

| Dimension | Verdict (2026-12-06) | Meaning |
|---|---|---|
| **Technical readiness for the PRs (Phase 8)** | ✅ **Ready** | Code complete in every repository, regression suites green, Stripe test-mode delivery verified, no known functional blocker. Remaining items in §1 are deployment prerequisites, not reasons to hold the PRs |
| **Commercial readiness (publication, Phase 9.3)** | ❌ **Not ready** | Owner decisions open: C1 (Professional and Business subscription margin), C6 (NextHire)); nothing is published |
| **Enforcement readiness (Phase 9.3 Enforced)** | ❌ **Not ready** | Needs production deployment (9.1), at least 14 days of ObserveOnly data (9.2), the exit criteria of `observe-only-monitoring-plan.md` §4 (the production customer inventory is no longer required). Default mode stays **Disabled** |

A green technical verdict does **not** imply that anything may be published or enforced.

Legend: ✅ done and verified in Phase 7 · 🟡 done, with a caveat · ❌ open blocker · ⏸ owner decision.

## 1. Technical blockers before Phase 9.1 (deployment)

| # | Item | Status | Reference |
|---|---|---|---|
| T1 | Product-database DDL created at startup (LeadsphereDB, NexthireDB) must be a reviewed script, or explicitly accepted | ❌ | `production-deployment-runbook.md` §2.2 |
| T2 | Rotate the Document Function keys committed to git history; move them to Key Vault | ❌ | manifest §5 item 9 |
| T3 | Configure the inbound webhook keys (`Webhooks__InboundKeySha256` NextHire, `Webhooks__ForwardKey` Messenger) | ❌ (configuration) | manifest §5 item 10 |
| T4 | Live Stripe setup (§4) | ❌ not executed | §4 |
| T5 | Metrics exporter for the `billing.*` / `nexa.billing.*` meters (or the owner accepts SQL-based monitoring) | ❌ | `observe-only-monitoring-plan.md` §1 |
| T6 | `ads-image-generator` has no AI price, so NextHire ad images stay blocked in Enforced | 🟡 accepted limitation (fail closed) | manifest §5 item 8 |
| T7 | Leadsphere-Api `appsettings.Development.json` is tracked in `develop` (pre-existing) | ❌ review for secrets | manifest §5 item 13 |
| T8 | Public repositories with billing code (Nexa-Api, Nexthire-Api, Nexthire-Web, Leadsphere-Prospecting) | ⏸ | manifest §5 item 2 |
| T9 | ~~Production inventory of existing organizations~~ | ➖ **removed**: no active customers (owner, 2026-12-08) | `existing-customer-migration-plan.md` (superseded) |
| T16 | **USD-only Stripe**: Adaptive Pricing disabled per session, currency guards, foreign-currency events ignored with 2xx (Nexa-Api PR 7). The account-level Adaptive Pricing setting must also be verified or disabled in the Stripe Dashboard before live; a live non-USD presentment currency is a stop condition | ✅ code, tested against Azure test mode; ❌ live Dashboard check | 9.1.B report §9 |
| T17 | Stripe **test and live separation**: test keys, webhook secret and catalog only in dev/QA; live only in production behind `AllowLiveMode`; separate webhook endpoints | ❌ production not configured | §4 |
| T10 | Shared client versions identical (1.2.0 everywhere) | ✅ | `coordinated-pr-plan.md` §2 |
| T11 | Regression suites green in every repository | ✅ (re-run in Phase 7.1) | `phase-7-integration-report.md` §19 |
| T12 | Research accounting bypass closed (create → test → delete); config checks never consume a search | ✅ | `leadsphere-ai-execution-inventory.md` |
| T13 | Transient SQL failures in NexaAdminApi retried (bounded, reads only) | ✅ | report §15 |
| T14 | Genuine Stripe test-mode webhook delivery through the Stripe CLI | ✅ (CLI forwarding of real events; direct public-endpoint delivery still only verified in Phase 1) | report §16 |
| T15 | Enterprise entitlement preview from the backend resolver and server-side acknowledgement | ✅ | report §11 |

## 2. Commercial decisions before Phase 9.3 (publication)

| # | Item | Status |
|---|---|---|
| C1 | **LeadSphere Professional / Business: subscription-only margin on the extreme path** (Phase 8: owner keeps prices and allowances; margins are below the approved *subscription* targets of 75 % / 70 %, not below 60 %; not resolved, evaluated with ObserveOnly evidence before publication; ObserveOnly does not prove that maximum permitted use is profitable) (all tokens on research funded by search packs). Professional 74.1 % monthly (needs 75 %, short $1.72; minimum price $205.87) and 67.6 % annual (needs 70 %, short $3.77; $171.56 per month). Business 70.2 % / 62.8 % (short $23.72 / $28.77; $593.87 / $494.89). The *combination* with the packs passes in all 4,032 scenarios. Professional and Business stay **unpublished** until the owner picks: raise the price, lower the token allowance (≈ 19.1M / 18.0M Professional, 47.5M / 44.8M Business), or accept (`leadsphere-profitability.md` §13) | ⏸ |
| C2 | AI Boost final prices (Phase 8) **$29 / $79 / $259 / $519**: token-only margins 65.52 % / 62.03 % / 61.39 % / 61.46 % at the $2.00 per 1M ceiling rate. The 5M pack no longer sits at the limit. Disclosed separately: deducting the Stripe fee would put 15M / 50M / 100M at about 58.4–58.8 % (`leadsphere-profitability.md` §14.1); the approved threshold definition does not deduct fees | ✅ resolved by the approved prices (still unpublished; migration 012 applies the $29 version) |
| C3 | Starter, AI Boost 5M / 15M, search packs, e-mails 5,000, additional user: pass every threshold | ✅ ready, publication not authorized |
| C4 | Storage 25 GB: unpublished, not purchasable; publishing is blocked by the API while its feature is planned | ✅ (stays unavailable) |
| C5 | Classic search: 0 / 0 / 0, not advertised | ✅ |
| C6 | NextHire: publication blockers (`phase-7-integration-report.md` §14) | ⏸ |
| C7 | ~~Existing-customer commercial mapping~~ | ➖ removed: no active customers |

## 3. Rollout modes (§18)

| Mode | Behavior | Evidence |
|---|---|---|
| `Disabled` (default) | No billing call; legacy behavior | Unit tests in both products; the Phase 3–6 live runs started in Disabled |
| `ObserveOnly` | Evaluates, logs `Billing would deny …`, meters; never blocks. An outage does not block | LS-Api `BillingGuardTests.ObserveOnly_logs_but_never_blocks`, `Outage_in_observe_mode_does_not_block`; NextHire equivalents; Phase 4 `nexthire-ObserveOnly` live run; Phase 7 live check (`phase-7-integration-report.md` §16) |
| `Enforced` | Blocks with `402/403 BILLING_*`. On a Nexa outage it **fails closed** for new paid resources (`503 BILLING_SERVICE_UNAVAILABLE`), never treats an outage as unlimited, and keeps reads | `Outage_fails_closed_for_new_paid_resources_when_enforced`, `Outage_never_means_unlimited_for_boolean_gates`; metering `Confirmation_outage_is_retried_by_the_reconciler_once`; Phase 7 live check |
| Per feature | `BillingEnforcement__Features__{key}` overrides the global mode | `BillingGuardTests` (prospects in ObserveOnly under global Enforced) |

## 4. Stripe live checklist (§24, NOT executed: requires authorization in Phase 9.1)

- [ ] Live secret, publishable and webhook keys in Key Vault only. Set `Billing__Stripe__AllowLiveMode=true` only in production; test keys never in production, live keys never in dev or QA.
- [ ] Live webhook endpoint `/v1/integrations/stripe/webhook`, API version `2025-12-15.clover`, with the event list from `stripe-setup-checklist.md` §1. Send one event and verify it in the console.
- [ ] Live catalog: catalog sync `dryRun=true`, review, then `dryRun=false` for NextHire and LeadSphere. Prices are versioned and never mutated. Unpublished items get live prices only when the owner approves them.
- [ ] Live restricted Customer Portal configuration: payment methods, billing details, invoices, cancellation; **no subscription update**. Set `Billing__Stripe__PortalConfigurationId`.
- [ ] Tax (Stripe Tax or not), statement descriptor, receipt and invoice e-mails, Smart Retries and dunning, all as owner decisions.
- [ ] Payment methods and currencies: **USD only** (explicit 9.1.C/9.1.D requirement). Verify in the live Dashboard that Adaptive Pricing is off or that sessions override it, that no non-USD presentment currency is enabled and that a Costa Rica billing address still shows USD; card at minimum.
- [ ] Radar rules and the dispute contact.
- [ ] A first live payment by an internal organization (smallest plan or a $1 private agreement price), then refund it; check that the grant is revoked and the invoice reconciles.
- [ ] Payouts and bank account verified by finance.

## 5. Go / no-go for each later phase

* **Phase 8 (PRs):** go when the owner authorizes it. Code is complete and green.
* **Phase 9.1 (deployment + live Stripe):** T1–T5, T7, T16 and T17 closed; owner authorization.
* **Phase 9.2 (ObserveOnly, 14 days or more):** 9.1 verified; maintenance job enabled; monitoring script scheduled.
* **Phase 9.3 (Enforced + publication):** `observe-only-monitoring-plan.md` §4 exit criteria met; C1, C2 and C6 decided; publication explicitly authorized by the owner.

## Phase 9.1.B status update (2026-12-09)

* **Mandatory acceptance still pending (phase not complete):** Messenger provider path (needs authorized recipients), Nexa-Web administration browser acceptance (owner deploys), minor corrective PRs.
* **New gates from this phase:**

| # | Item | Status |
|---|---|---|
| T18 | Rotate the exposed Document Function credentials (`credential-rotation-plan.md` §7) | ✅ rotated 2026-12-08; follow-up: Key Vault references, placeholder cleanup |
| T19 | Production AI configuration: replace the placeholder `AI__AzureOpenAI__Endpoint` and the nonexistent deployment in `leadsphere-api-prod`; add the metering map | ❌ |
| T20 | Production `leadsphere-signal-jobs-prod` queue (new Azure resource) and correct telemetry wiring of the prod Prospecting function | ❌ needs approval |
| T21 | Application Insights connection on every backend (done in development with existing components) | 🟡 dev only |
| T22 | Corrective PRs: Nexthire-Web raw i18n key; Nexthire-Api duplicate template 500 | ❌ minor |

* **Removed from the gates:** existing-customer migration and inventory (T9, C7): no active customers.
* Default rollout mode stays Disabled; nothing is published.


### Additional gates (9.1.B follow-up, 2026-12-08)

| # | Item | Status |
|---|---|---|
| T23 | Service-to-service API keys committed in application settings files: rotate (distinct per environment) after owner authorization, then merge the corrective draft PRs | ❌ needs explicit authorization |
| T24 | Production Prospecting telemetry is wired to the development Application Insights component and its signal queue is missing (T20): correct before publishing LeadSphere signals; no production change made in 9.1.B | ❌ gate |
| T25 | Key Vault references for all secrets (documented improvement; no resources created in 9.1.B) | 🟡 recommended |
| T26 | **Console write endpoints under `/api` ignore the role matrix** (F4): a viewer and an admin can create organizations, assign subscriptions, set overrides and suspend organizations. Owner decision and code change required before Phase 9.1.C | 🔴 blocks 9.1.C |
| T27 | Disabled administrator keeps billing access up to 30 s (F1): set `PermissionCacheSeconds=0` in production or evict on disable | 🟠 before production |
| T28 | Override without a value answers 500 (F2) and Stripe events page overflows on mobile (F3) | 🟡 recommended |
| T29 | Administrator sign-ins are not audited and the login limiter may see the proxy address (F5, F6) | 🟠 before production |
