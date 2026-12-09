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
