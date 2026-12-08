# Phase 7: cross-product integration and regression testing (report)

> **Phase 7.1 (final release blockers and acceptance) is §19 of this report.** Where §19 differs from earlier sections (AI Boost prices, research accounting, evidence classes), §19 wins.

**Date:** 2026-12-06. **Branch:** `feature/nexa-billing-integration` in every affected repository.

**Did not happen in Phase 7:**
* no PR, merge or deployment;
* no live Stripe use;
* no publication;
* no change to a real customer agreement (EX2 untouched).

**Scope:**
* NextHire;
* LeadSphere;
* Nexa-Api;
* Nexa-Web;
* Nexa-Messenger-Function;
* Nexa-Document-Function;
* Nexa-Automation-Workflow, inspected only, no change needed.

SocialMind is excluded.

**Additional authorization checks (§16, read-only, real API):**
* An org owner's user token gets 401 on `/v1/admin/billing/*`.
* No token gets 401 on `/v1/billing/org/*`.
* The owner's token returns only its own organization's subscriptions.
* An admin billing token gets 401 on `/v1/internal/billing/*`.
* Service keys are product-bound (403 `product_not_allowed`), and user tokens get 401 on internal endpoints (`p7_xprod`).

**Verdict:**
* The integration is technically sound and ready for coordinated PRs (Phase 8) once the owner authorizes them.
* It is **not** ready for production (Phase 9.1) until the blockers in `production-readiness-checklist.md` §1 are closed.
* LeadSphere Professional and Business stay unpublished because of the residual margin conflict (§5).

## 1. Changes made in Phase 7

| Repository | Commit | Change |
|---|---|---|
| Nexa-Api | e20a0f4 | Script **010**: LeadSphere AI Boost price v2 $25 / $75 / $249 / $499 (5M / 15M / 50M / 100M actual tokens). v1 is closed and kept, names follow the approved packages, and the search-pack descriptions state the restrictions. NextHire Boost untouched. **Publish guard:** an add-on that grants a feature with rollout `planned` cannot be published (`409 feature_not_available`) |
| Nexa-Api | (this commit) | Phase 7 documents; read-only ops scripts `scripts/billing/ops/observe-only-monitoring.sql` and `existing-customer-dry-run.sql` |
| Leadsphere-Api | 5f514c7 | **Defect fix:** a search pretest could be repeated without limit, giving unmetered gpt-5-mini research outside the search allowance, and SerpAPI calls although classic search is 0. Now one pretest per search (`409` after that), and a classic pretest requires an included classic allowance. `ai-credits` returns `packGrants` and `grantCount`. 4 new tests |
| Leadsphere-Web | 1ed199a | AI credits page: published search and e-mail packs with price, validity and a restrictions box (en / es: uses AI tokens from the balance; no extra tokens, depth, classic search or prospect capacity). The return page counts every grant type |
| Nexthire-Api | 9ea65bf, 71384a4 | Vendored `Nexa.Billing.Client` aligned to **1.2.0** (it was 1.1.0); client documentation updated |
| Nexa-Document-Function | d12ec33 | Vendored client aligned to 1.2.0 |
| Leadsphere-Web | 0da5322 | Browser-QA fix: search / e-mail pack card titles were the catalog's English names in Spanish; now translated |
| Nexa-Web | 5f006b8 | Browser-QA fix: Model pricing page overflowed at 390 px (deployments table not scrollable, calculator grid) |

Dev database:
* Script 010 was applied to NexaCoreDB-dev (twice; it is idempotent).
* The catalog sync created Stripe **test** prices:
  * `price_1Ujg3QEz6lKq3p4rklHRzSEE` ($25);
  * `price_1Ujg3REz6lKq3p4rKjDglu34` ($75);
  * `price_1Ujg3REz6lKq3p4r0utCZsYF` ($249);
  * `price_1Ujg3SEz6lKq3p4rqSSOSSwe` ($499).
* Public LeadSphere plans: 0. Public LeadSphere add-ons: 0.

## 2. Architecture audit (§6)

| Area | Finding |
|---|---|
| Source of truth | Nexa-Api / NexaCoreDB for catalog, subscriptions, entitlements, usage ledger, credits, invoices and webhooks. Products keep only local metering journals (`ls_billing_usage`, `nh_billing_usage`, Document `BillingUsageRecords`) for at-least-once settlement |
| Contracts | All products use `/v1/internal/billing/orgs/{org}/products/{product}/…` through the vendored client. Customer UIs use the product APIs, which proxy to `/v1/billing/org/…` with the user's token. No contract drift: every product calls endpoints that exist in the branch |
| Shared client | Copies had drifted (LeadSphere 1.2.0, NextHire and Document 1.1.0). **Fixed:** all four copies are now identical 1.2.0. 1.2.0 is additive, and the NextHire and Document suites stay green |
| Product isolation | Service keys are bound to products (`ServiceAuth:Clients:n:Products`). Organization ids come from the token or route, never from the frontend body. Nexa verifies the membership |
| Error contract | A shared `BILLING_*` code set (client `BillingErrors`). HTTP: 402 limit, 403 feature or suspension, 409 conflict / idempotency, 503 billing unavailable |
| Secrets | No secrets in any Phase 7 diff. Stripe and service keys are server-side only; the `VITE_*` variables carry URLs only |
| Duplicated logic | Enforcement guard and metering store are implemented per product (NextHire and LeadSphere have similar but separate code). Accepted: product-specific capacity rules. A future shared package would reduce drift |
| Startup DDL | Product APIs create billing tables at startup. Flagged as a production blocker (`production-deployment-runbook.md` §2.2) |
| Nexa-Automation-Workflow | Library only. Executions are metered by the hosts (NextHire, LeadSphere); no change |

## 3. Final LeadSphere decisions applied (§4)

| Decision | Implementation | State |
|---|---|---|
| Subscription prices unchanged; 6.2 matrix kept | No catalog change | ✅ |
| AI Boost $25 / $75 / $249 / $499, actual tokens 1:1, valid 12 months from payment, consumed after included tokens and earliest expiry first, dedicated provider budget, org and product specific | Script 010 (new versions, Stripe test prices). Consumption order and expiry are already in `CreditService` / `UsageLedger` (verified by `ls7_accept`) | ✅ unpublished |
| Classic search 0 / 0 / 0, infrastructure kept, not advertised | Unchanged from 6.2. Pretest bypass closed (LS-Api 5f514c7) | ✅ |
| Storage 25 GB at $15/mo, unpublished, not purchasable | Row kept, unpublished. Publish guard verified live on a marked test add-on (4/4). LS-Web shows no storage purchase; checkout of storage returns 404 (`ls7_accept`) | ✅ |
| Search packs $39 / $129 / $349 consume AI tokens; no tokens, depth, classic or capacity | Catalog descriptions and LS-Web restrictions box in en / es. Metering: a pack only adds `search.market` units | ✅ unpublished |
| E-mails 5,000 $19; additional user $49/mo | Unchanged, unpublished. User direct cost $1 [est.]: seat row plus Nexa identity; no per-seat provider cost found | ✅ |

## 4. Financial regression (§5)

Full tables: `leadsphere-profitability.md` §12.

* **AI Boost v2:**
  * at the highest measured research rate: 62.0 / 62.0 / 61.85 / 61.92 %, all passing;
  * at the $2.00 ceiling: 60.0 / 60.0 / **59.84 / 59.92 %**. 50M and 100M miss by $0.40 each, so the owner must confirm the reference rate.
  * Chat / agents: 88 %.
* **Plans, worst reachable with included searches:** Starter 87.8 / 84.7 %, Professional 82.2 / 77.7 %, Business 77.5 / 71.9 %. All pass.
* **1,008 add-on combinations:** 0 fail.
* **Search packs** at depth 200: 87.0 / 84.3 / 82.6 %. E-mails 93.4 %. Additional user 98.0 % [est.].
* **NextHire:** regression only. Its prices and Boost are unchanged, and Phase 3–5 margins stand (`ai-pricing-and-profitability.md`).

## 5. "All tokens on research" reachability and conflict (§5)

* **Reachable:**
  * through purchased search packs, which are paid and profitable in every combination;
  * **before Phase 7**, also through unlimited search pretests (defect, fixed);
  * **after the fix**, only through scripted create → pretest → delete loops, which takes thousands of pretests per month at about 2–7k tokens each [est.].
* **Not reachable** through agents, automated discovery (metered as searches) or monitor evaluation (no AI).
* **Conflict (quantified):**

| Plan | All-research margin (monthly / annual) | Shortfall (monthly / annual) |
|---|---|---|
| Professional | 74.1 % / 67.6 % | $1.80 / $3.85 |
| Business | 70.2 % / 62.8 % | $23.75 / $28.80 |

* **Execution path:** `SearchService.QueueDiscoveryAsync(pretest=true)` → discovery worker → gpt-5-mini batch, metered as AI tokens but not as a search.
* **Alternatives:**
  * (a) cap pretests per month at the included searches;
  * (b) a pretest consumes a search;
  * (c) pretests run on gpt-4o-mini;
  * (d) reprice ($206.20 / $171.83 and $594 / $495 per month equivalents).
* Prices and allowances were **not** changed. Professional and Business stay unpublished.

## 6. Shared services (§14)

| Service | Result |
|---|---|
| Nexa-Messenger-Function | 25/25. Idempotent sends (`X-Message-Id`) and the `Uncertain` outcome used by NextHire metering. No product-specific logic |
| Nexa-Document-Function | 18/18 after client 1.2.0. Product resolved from the route (`DocumentBilling:ProductMap`); reconcile timer only in Enforced |
| Nexa-Automation-Workflow | No change; executions metered by the hosts |
| Nexa-Web / NexaAdminApi | Vitest and build green; console verified in the browser (§12) |

## 7. Cross-product organizations A–G (§7)

**Suite:** `p7_xprod.py` (job harness). Local Nexa-Api with two service clients, each bound to one product; NexaCoreDB-dev; Stripe test mode with test clocks; real Checkout pages paid with the 4242 card.

**Results:**
* **Run 1: 65/68.** The 3 failures were harness assertions, not product behavior:
  * the trial-eligibility field is `available`, not `eligible`;
  * suspend returns `204`, not `200`.
  * In all three, the recorded payload already showed the correct isolation.
* **Run 2** (assertions corrected, nothing weakened): **68/68**. Its records were removed by `p7_xprod_cleanup.py`.

| Org | Verified |
|---|---|
| G | No access in either product. Trial eligible; trial started (LeadSphere `trialing`, 5 searches); a second request starts no second trial; the trial grants nothing in NextHire |
| A | NextHire Starter bought through Checkout → active; LeadSphere `none / no_subscription`, features disabled |
| B | LeadSphere Professional bought through Checkout → active, 20M tokens; NextHire `none` |
| C | NextHire Professional (monthly) and LeadSphere Business (annual) on **one** Stripe customer: 2 independent subscriptions with org and product metadata; every invoice mapped to its subscription's product; plans resolved per product (NextHire 25M, LeadSphere 60M tokens); monthly allowance windows for both, so annual LeadSphere renews allowances monthly |
| D | Negotiated agreements in both products, each on its own private plan. Explicit rights per product (NextHire 12 recruiters / 90M; LeadSphere 2 users / 80M / 50 classic). Suspending the NextHire agreement leaves LeadSphere full with 80M tokens |
| E | NextHire active + expired LeadSphere trial (test-clock simulated): LeadSphere `restricted / trial_expired`, its paid operation denied (`access_restricted`); NextHire full and its operation allowed |
| F | LeadSphere active + NextHire suspended: only NextHire is denied (`subscription_suspended`); the LeadSphere search check is still allowed |

## 8. Usage isolation (§8)

* **AI Boost:**
  * one grant per product;
  * NextHire usage past its allowance consumes only the NextHire Boost (LeadSphere's stays at 5,000,000), and the reverse holds;
  * LeadSphere included tokens are untouched by NextHire usage.
* **Features:** NextHire cannot record a LeadSphere feature (404 unknown feature for the product).
* **Usage counters:** e-mail (7 / 0), WhatsApp (NextHire only), workflow executions (2 / 0) and capacity snapshots are counted per product.
* **Idempotency:** keys are scoped by org and product. The same key in another product or org is counted separately, and a replay is counted once.
* **Concurrency:**
  * 12 parallel LeadSphere reservations at 295/300 → exactly 5 granted, the rest 402;
  * 12 parallel NextHire events at the same time are each counted once.
* **Reservations:** releasing a reservation from another tenant or another product returns 404; a duplicate release is idempotent (Nexa-Api ledger tests and the dev integration tests 7/7).
* **Customer usage view:** contains no internal cost, budget or margin field.

## 9. Independent lifecycles (§9) and Stripe (§10)

On organization C, with one customer and two subscriptions:

| Action | Effect on the acted-on product | Effect on the other product |
|---|---|---|
| NextHire upgrade to Business | applied immediately (proration invoice) | LeadSphere untouched |
| LeadSphere downgrade to Professional | scheduled for the period end; Business rights kept until then | NextHire unaffected |
| NextHire renewal failure (test clock + 32 days) | NextHire `past_due`, failure recorded against NextHire only | LeadSphere annual stays active with full access |
| NextHire recovery | NextHire active again | — |
| NextHire cancellation at period end | cancellation applied | LeadSphere not touched |

* **Stripe event handling:**
  * a stale older subscription event delivered late does not overwrite the newer state (the state is re-read from Stripe);
  * 5 concurrent duplicate deliveries → still 2 subscriptions, 2 grants and one row per event;
  * no failed webhook events in the run.
* **Evidence class:** Stripe-generated events, **manually forwarded** with a locally computed signature to the real webhook path. This is not Stripe's own delivery.

## 10. Enterprise regression (§12)

* $1,500 base + 1 additional user at $500, with $500 off for 4 cycles: $1,500 for 4 months, then $2,000.
* 2 licensed users; $22,000 first year.
* Test clocks, real Checkout with the 4242 card, events manually forwarded with a locally computed signature.

| Product | Result |
|---|---|
| NextHire | **53/53** |
| LeadSphere | Run 1: 53/55. The two failing checks were revenue-dashboard deltas inflated by exactly $199, one Professional subscription created by the concurrent `ls7` run (dev-wide aggregates). **Serial re-run: 55/55** |

* Negotiated LeadSphere rights (tokens, depth, monitoring interval, users) are explicit.
* The real EX2 agreement was not touched.
* All test records were removed.

## 11. Portal isolation (§11)

* The portal session is created only for the caller's organization, with the restricted configuration (no plan change or cancellation in the portal), and only for billing admins.
* Members get 403; unknown origins are refused.
* Evidence: `p7_xprod` C (portal session created server-side with the restricted configuration; `redirect_origin_not_allowed` for foreign `returnUrl` / `successUrl`; member 403 `billing_role_required` on checkout, cancel and portal, 200 on entitlements) and `ls7_accept`.
* The Stripe test portal configuration is kept **inactive** outside test windows.

## 12. Browser QA (§17)

**Setup:** local frontends against the real local APIs and the dev databases, Stripe test mode, real password sign-in. Marked QA organizations:
* **P:** LeadSphere Professional bought through Checkout, plus AI Boost 5M bought at **$25** (v2), plus a scheduled downgrade to Starter.
* **E:** LeadSphere Enterprise agreement ($1,500 + $500 user, $500 off for 4 cycles), paid through the agreement Checkout link.
* **T:** LeadSphere trial.
* **N:** NextHire Professional.

The LeadSphere plans and the purchasable packs were published **only for the QA window** (prior flags recorded and restored); storage was never published.

| App | Personas × languages × viewports | Checks | Result |
|---|---|---|---|
| Leadsphere-Web (7 billing tabs) | owner P (en/es × desktop/mobile), member P, owner E (en/es), owner T (en desktop, es mobile) | no raw i18n keys, no horizontal page overflow, no console errors / 5xx, screenshots. Content: $199 plan; scheduled downgrade; AI Boost cards $25 / $75 / $249 / $499 with no v1 price; purchased 5M balance and expiry; search-pack price and restrictions box; storage not purchasable; classic not sold; real paid invoices; no internal cost / margin; member read-only; Enterprise overview with "promotional price $1,500 until 6 Apr 2027 (4 cycles left), then $2,000"; trial days left and conversion prices from the API | **110/110** (after fix 0da5322) |
| Nexthire-Web (6 billing tabs) | owner N (en desktop, es desktop, es mobile), member N | same checks; NextHire AI Boost keeps its own prices ($19 / $49 / $149 / $249); no LeadSphere packs or prices in NextHire; member: billing-admin calls refused, UI read-only | **40/40** (pre-existing items below) |
| Nexa-Web console (16 billing pages + org details) | platform admin, en / es, desktop / mobile | all pages render; AI Boost v2 names and prices in the catalog; storage still listed but unpublished; QA organizations show their LeadSphere billing | **63/63** (after fix 5f006b8) |

**Found and fixed:**
1. Leadsphere-Web, Spanish: the search and e-mail pack cards showed the catalog's English names ("25 additional AI searches"). Titles are now translated (0da5322).
2. Nexa-Web, Model pricing at 390 px: the page overflowed horizontally. The deployments table is now in a scroll container, and the calculator is one column on mobile (5f006b8).

**Found, not fixed (outside the billing changes, documented):**
* **Nexthire-Web, mobile:** the Settings header block (language switcher and avatar) overflows by 37 px on every settings page, including the non-billing Profile page. The files are unchanged by the billing branch, so this is pre-existing.
* **Nexthire-Web:** the app shell calls `GET /api/org/users/me` (404 for an organization created in Nexa but never onboarded in NextHire), and the settings shell calls `/api/org/settings` (403 for members). Neither is a billing call.
* **NexaAdminApi:** two intermittent `500` responses on `POST /api/auth/billing-token`, caused by a SQL transport timeout on an idle pooled connection to the dev database, which the user sees as "Server error. Please try again." NexaAdminApi has no transient-fault retry around its 61 database calls. **Recommendation:** add a retry policy for transient `SqlException`s before production.
* **NexaAdminApi:** the `billing-token` rate limit (30 per 5 minutes per admin) is reached by an automated QA run that reloads the full page about 50 times; real in-app navigation stays far below it. No change.

**Enterprise configuration risk (observation):**
* An agreement that lists only some rights (the QA agreement listed tokens, depth and users) resolves the unlisted capacities (lists, workflows, monitors, prospects) to **0**, which would block them in Enforced.
* This is intended behavior (negotiated rights are explicit), but the agreement wizard should warn about unset capacities, or sales must use a base plan. To be reviewed before Enforced.

**Not run in the browser:**
* Paying a checkout through the in-app button (covered by real Checkout payments in the setup and in `ls7_accept`).
* Cancellation and recovery flows (covered at the API level with test clocks in `p7_xprod` C and `ls7_accept`).
* The NextHire Stripe flows (covered by the Phase 5 browser E2E; Phase 7 is regression only).

## 13. Regression results (§13)

| Repository | Result |
|---|---|
| Nexa-Api | 262 passed, 7 skipped (env-gated). The 7 integration tests run against dev: 7/7 |
| Leadsphere-Api | 309/309 |
| Leadsphere-Prospecting | 48/48 |
| Nexthire-Api | 482/482 (before and after client 1.2.0) |
| Nexa-Messenger-Function | 25/25 |
| Nexa-Document-Function | 18/18 (before and after client 1.2.0) |
| Leadsphere-Web | tsc ✅, vitest 24/24, build ✅. ESLint: 5 errors, **all pre-existing in `develop`** (`src/lib/api.ts` lines 50, 100, 222; `src/lib/csvExport.ts:45`); billing files clean |
| Nexa-Web | tsc, vitest and build ✅ |
| Nexthire-Web | vitest and build ✅ |
| NexaAdminApi | build ✅ |

## 14. NextHire regression and publication blockers (§13)

* **Regression:**
  * 482/482;
  * Enterprise 53/53;
  * cross-product organizations A, C, D, E, F (NextHire side);
  * NextHire Boost prices untouched.
* **Publication blockers:**
  1. Existing NextHire organizations without a Nexa subscription (dev: 2 organizations, 5 users) need a commercial mapping (`existing-customer-migration-plan.md`), or they will be restricted in Enforced.
  2. The legacy plan keys (`free` / `starter` / `growth` / `pro`) need the mapping decision (`legacy-migration.md` §3).
  3. `ads-image-generator` has no AI price, so ad images stay blocked in Enforced.
  4. NextHire recurring add-ons (`extra_storage`, `extra_hiring_managers`, `extra_whatsapp_number`) grant planned features; the publish guard now refuses them.
  5. Inbound webhook keys must be configured.
  6. Catalog features still `planned` (analytics, several AI features) must not be advertised as available.
  7. The NextHire AI Boost prices are provisional (`is_provisional`).

## 15. Test data and cleanup (§21)

* Every Phase 7 run used marked records:
  * `it-p7x-*`, `it-agr-*`, `it-ls62-*` (ls7), `it-qa7-*`, `it-p7g-*`;
  * `@test.invalid` / `@example.test` e-mails;
  * Stripe test clocks named after the run.
* Each was removed by its own cleanup script, from its state file.
* No global maintenance run was used in Phase 7; expiry was checked through the credits API.
* Publication flags were restored after each window, and the test portal configuration was deactivated.

Final sweep after all Phase 7 runs (2026-12-06):

| Where | Result |
|---|---|
| NexaCoreDB-dev | 0 `it-*` organizations, 0 test users, 0 test features or add-ons, 0 open reservations, 0 public LeadSphere plans and add-ons |
| Stripe test mode | 0 `it-*` test clocks; the test portal configuration is inactive; agreement private products archived and coupons deleted |
| LeadsphereDB-dev | 0 QA seats, 0 QA saved lists, 0 billing usage rows |
| NexthireDB-dev | 0 rows for the QA organization |

* Records created by the Phase 7 runs: `p7_xprod` (2 runs), `agreement_e2e_v62` (3 runs), `ls7_accept` (1 run), `p7_publish_guard`, `p7_modes`, `qa7_*` (including 2 partial setups cleaned by marker).

## 16. Rollout modes and billing outage (§18)

**Live check** `p7_modes.py`: real Leadsphere-Api (branch code) on LeadsphereDB-dev. The guarded operation is creating a saved list, which goes through the `lists` capacity check. For the outage cases a second API instance points `NexaBilling__BaseUrl` at an unreachable address.

| Situation | Result |
|---|---|
| Billing healthy, Enforced | 201 (capacity check passed) |
| Billing unreachable, Enforced | **503 `BILLING_SERVICE_UNAVAILABLE`**: fails closed for a new resource, never treated as unlimited; reads continue (GET 200) |
| Billing unreachable, ObserveOnly | 201; logged `Billing would deny lists.max: BILLING_SERVICE_UNAVAILABLE (unreachable) [ObserveOnly]` |
| Billing unreachable, Disabled | 201 (no billing call) |

* **Result: 6/6.** The created lists were deleted.
* Unit coverage in both products: `BillingGuardTests` (ObserveOnly never blocks, outage fails closed, booleans never unlimited, per-feature modes) and metering outage retry by the reconciler.

## 17. Not executed (explicit)

* An API-level negative test that tried to publish the real storage add-on with a non-admin token. The tool's safety policy blocked it; it was **not** retried. The publish guard is covered on a marked test add-on (§3), and admin endpoints reject org-user tokens (401, checked read-only).

* Actual Stripe webhook delivery to a public endpoint. Events were generated by Stripe and **manually forwarded** with a locally computed signature; WD was verified in Phase 1 only.
* Production inventory, live Stripe, deployment and PRs: not authorized.
* A live search pretest after the fix: it would publish to the dev Service Bus, where the deployed worker can incur AI costs. Covered by unit tests (`PreviewAllowanceGuardTests`) and code review.
* Metrics exporter: none wired (`observe-only-monitoring-plan.md` §1).

## 18. Documents

* `cross-product-acceptance-matrix.md`
* `production-readiness-checklist.md`
* `production-deployment-runbook.md`
* `production-rollback-runbook.md`
* `existing-customer-migration-plan.md`
* `observe-only-monitoring-plan.md`
* `coordinated-pr-plan.md`
* Updated: `integration-manifest.md`, `leadsphere-profitability.md` §12, `leadsphere-publication-readiness.md`

## 19. Phase 7.1: final release blockers and acceptance (2026-12-06)

**Did not happen:** no PR, merge, deployment or production migration; no Stripe live mode; nothing published (catalog `is_public` back to 0 plans and 0 add-ons for LeadSphere); EX2 and every real agreement untouched; production enforcement not enabled; SocialMind excluded.

### 19.1 Research accounting bypass (§4–7)
* **Cause.** Pre-tests and runs could be repeated through create → test → delete loops, because the search unit was tied to the search record and deleting it released the unit.
* **Fix (Leadsphere-Api `e2b08c6`).** `SearchService.QueueDiscoveryAsync` is the single entry point: atomic claim, reserve before work, `MarkSubmittedAsync`, reconciler. Deleting a search that started settles it and never refunds.
* **Configuration check.** `POST api/searches/validate-config` uses gpt-4o-mini, bills actual tokens and never consumes a search (allowed models, output cap, input cap, hourly quota, concurrency caps). The UI labels the result "not research" and explains the cost.
* **Evidence.** Six new accounting tests (loop, cap, recreate, concurrent, race, cross-tenant); Leadsphere-Api 325/325. Browser run with the real model: 4 checks, 2,128 billable tokens, 0 searches.
* **Inventory.** `leadsphere-ai-execution-inventory.md` lists all 11 AI execution paths with model, metering, entitlement, search consumption and reservation.
* **Default.** Rollout mode stays `Disabled`.

### 19.2 AI Boost prices and financials (§8–10)
* **Prices (script 011, version 3, LeadSphere only):** $25 / $79 / $259 / $519 for 5M / 15M / 50M / 100M tokens. Reference cost $2.00 per 1M tokens. Boost margins: **60.0 / 62.0 / 61.4 / 61.5 %** at 25 / 50 / 75 / 100 % utilization (token-only margin does not change with utilization; the plan combinations do, see `leadsphere-profitability.md` §13).
* **Caveat:** the 5M pack sits exactly at the 60 % floor. Any rate above $2.00 per 1M tokens takes it under.
* **Subscriptions judged on their own:** Starter passes. Professional misses at the extreme path (74.1 % monthly, 67.6 % annual) and Business too (70.2 % / 62.8 %). Minimum prices are $205.87 / $171.56 per month and $593.87 / $494.89 per month. The alternative is fewer tokens (≈ 19.1M / 18.0M and 47.5M / 44.8M). **Owner decision, nothing changed.**
* **Combined view (plans plus add-ons across 4,032 combinations): 0 failing.** Configuration checks cost at most $28.51 per month at the hourly cap.

### 19.3 Enterprise entitlement preview and acknowledgement (§11)
* New backend endpoint `POST v1/admin/billing/agreements/entitlement-preview` (the same `EntitlementResolver` the products use). The wizard shows states (negotiated, plan, unlimited, explicit zero, disabled, undefined) with no raw keys.
* **Server-side gate:** creating an agreement without acknowledging every material undefined capability answers 409 `entitlements_incomplete`; a partial acknowledgement is refused; nothing is persisted on refusal. The UI is a convenience, not the control.
* **Defect found by browser QA:** undefined capacity inputs rendered "0", so an explicit zero could not be told apart or typed. Fixed (blank placeholder, null when empty).
* Evidence: Nexa-Api tests; wizard browser 36/36; Enterprise regression NextHire 61/61 and LeadSphere 63/63 including the synthetic $22,000 first-year case.

### 19.4 SQL retry in NexaAdminApi (§12)
* Reads only (26 repository methods) through `IDbConnectionFactory.ReadAsync<T>`: 3 attempts, exponential backoff with equal jitter, `ClearPool` between attempts, cancellation always wins, writes never retried. Configurable (`SqlResilience__*`), logged.
* New `server.Tests` (12 tests, SqlException built by reflection). A real transient transport error (error 35) was seen again in the dev database during this phase's QA setup, in a Nexa-Api path, which is why the bounded retry matters.

### 19.5 NextHire (§13, §14)
* `/api/org/users/me`: 403 `nexthire_membership_required` (state `no_nexthire_membership`) instead of 404; no membership is created; the web app treats it as a state. Nexthire-Api 485/485; real-session browser 60/60.
* Settings mobile overflow (37 px at 390 px, Spanish): fixed in `SettingsPage` and the branding file input. Before: 37 / 45 / 107 / 52 px at four widths. After: 0 px at 320, 375, 390, 768 and 1366, en/es.
* Not changed: the pre-existing React duplicate-key warning in the branding palette.

### 19.6 Leadsphere-Web ESLint (§15)
16 errors fixed without disabling rules. 0 errors remain; 32 pre-existing warnings remain, so `--max-warnings 0` still fails.

### 19.7 Stripe webhook delivery (§16): evidence classes
| Class | What it proves here | Not proved |
|---|---|---|
| **CLI** (real Stripe test-mode events, delivered by Stripe to the Stripe CLI and forwarded with Stripe's own signature to the local webhook path) | `p71_webhook_delivery.py` **21/21**: checkout, subscription, invoice, AI Boost M v3 ($79, 15M tokens) grant after the webhook, search pack 25, refund revokes the grant, payment failed → past_due, cancellation, no failed or pending events | Delivery to a public endpoint |
| **MF** (locally signed replay of a stored event) | Duplicate replay processed once; wrong secret rejected; altered payload rejected | Stripe's own delivery |
| **WD** (public endpoint) | Not run in Phase 7.1 (no public endpoint for the local API); verified in Phase 1 against the dev App Service | |

* All events carried `api_version` 2018-02-06 (the account default) while the SDK is pinned to 2025-12-15.clover; Nexa re-reads Stripe state, and all events processed. Production must pin the endpoint version (monitoring plan §6).
* Credits are granted only after the webhook, never on a browser redirect.

### 19.8 Publication guard (§17)
`p71_publish_guard.py` **16/16** with synthetic marked rows only: planned feature, globally disabled feature, storage-like unimplemented capacity, no active price, unconfirmed provisional price → 409 with specific codes; stays unpublished; a complete priced add-on can be published (the guard is specific) and unpublished again; refused attempts leave no "published" audit entry. The guard now also covers `disabled` features (`cfde6ee`). Plans have no equivalent guard on purpose: real plans legitimately include planned features that are not advertised.

### 19.9 Browser QA (§19) and regression (§18)
See `cross-product-acceptance-matrix.md` §10. Summary: LS-Web 60/60, NH-Web 60/60, Nexa console 61/61, wizard 36/36, p7_xprod 68/68, ls7_accept 52/52, p7_modes 6/6; every unit suite green. Two console layout defects were found and fixed (overview bar list 4 px; AI usage table 163 px).

**Harness defects found during QA (not product defects):** wrong column names in first delivery runs; the NextHire Enterprise revenue check counts the whole dev database, so it must run alone (61/61 isolated); the QA trial setup needs a verified e-mail on the synthetic user; the local worktree key for Azure OpenAI was rejected (401), so QA used the main checkout's local key via environment variables (never printed or committed).

### 19.10 Test data and cleanup (§20, §21)
Script 011 is additive and idempotent, applied to dev only. Every run used marked records and its own cleanup script; final check: 0 organizations, users, billing customers; 0 public LeadSphere plans and add-ons; publication window closed; Stripe test clocks deleted.

### 19.11 Readiness (§22), evaluated separately
| Dimension | Verdict | Why |
|---|---|---|
| **Technical** | ✅ Ready for coordinated PRs once the owner authorizes Phase 8 | Blockers T1–T15 closed; all suites green; evidence classes labelled |
| **Commercial** | ❌ Not ready | Professional and Business fall below the approved subscription targets (75 % monthly, 70 % annual; not below 60 %) on the extreme path (Phase 8 wording correction); the 5M Boost sat exactly at 60 % at $25 (Phase 8 moved it to $29); nothing is published and publication needs explicit owner authorization |
| **Enforcement** | ❌ Not ready | Enforced mode needs ObserveOnly evidence in production (≥ 14 days), the existing-customer migration dry run, a production webhook endpoint with a pinned API version, and live-mode Stripe setup |

**Next step (not started):** Phase 8, coordinated PRs, only after explicit product owner authorization.
