# Nexa billing integration manifest

Central inventory of every repository taking part in centralized billing (subscriptions, entitlements, Stripe, AI consumption and product billing integration).
**Update this file at the end of every implementation phase.**

* **Last update:** 2026-12-07. **Phase 8: nine coordinated draft PRs into `develop`** (`phase-8-pr-coordination-report.md`), AI Boost 5M final price $29 (migration 012, unpublished), no merge, no deployment. Previous update 2026-12-06. Phase 7.1: final release blockers and acceptance (research accounting bypass closed, AI Boost v3 prices, Enterprise entitlement preview and acknowledgement, bounded SQL read retry, NextHire fixes, LS-Web ESLint, genuine Stripe CLI webhook delivery). Nothing published, no PR, no deployment. Phase 8 not started and waiting for explicit product owner authorization.
* **Canonical branch:** `feature/nexa-billing-integration`, in every affected repository.

## 1. Git rules (all remaining billing phases)

* **Where to work:**
  * Work only on `feature/nexa-billing-integration`; no per-phase feature branches.
  * Commit and push at the end of every phase.
* **History:**
  * Keep the history: no squash, no force push, no reset or overwrite of the canonical branch without explicit authorization.
  * Earlier feature branches stay as historical references; they are not deleted and receive no further billing work.
* **Integration (only on explicit authorization):**
  * No merges into `develop` or `main`, and no pull requests until the coordinated integration is authorized.
  * Then open exactly **one PR per repository**, `feature/nexa-billing-integration` → `develop`.
* **Limits:**
  * No production deployments.
  * No changes to repository default branches.
* **New repositories:** a repository that needs billing changes gets the canonical branch from its latest `develop`. If it has no `develop`, report its branching model before choosing a base. Repositories that need no change get no branch.

## 2. Repository inventory

### 2.1 Repositories with billing work

| | **Nexa-Api** | **Nexa-Web** |
|---|---|---|
| GitHub | https://github.com/Calo10/Nexa-Api (**public** repository) | https://github.com/Calo10/Nexa-Web (private) |
| Purpose | Central billing service: catalog, subscriptions, entitlement resolver, usage and AI metering, Stripe sync and webhooks, admin console API, negotiated agreements | Nexa platform admin console. React SPA (billing console) plus `server/` (NexaAdminApi, .NET: platform admins, session → short-lived billing token) |
| Base branch | `develop` (90c92d4) | `develop` (489c85c). `main` (489c85c) and `develop` were pushed on 2026-12-05 with authorization; `main` is now the GitHub default branch. The repository stays private |
| Canonical branch | `feature/nexa-billing-integration` | `feature/nexa-billing-integration` |
| Latest implementation commit | `e20a0f4` (Phase 7) | `5f006b8` (Phase 7) |
| Implemented phases | 1 Foundation (4628716) · 1.1 Hardening (d1c983a) · 2 Admin console (f4c9d9b, ebdcb2f) · 2.1 Negotiated agreements (5e688c3, f59a2d9) · 3 `customerVisible` in the internal entitlements view (9c46f44) · 5 customer billing APIs for product UIs (33e45f5) · 6 LeadSphere catalog and unpublished-price sync (a3c5a13, 8271ea3). Also includes `feature/product-subscriptions` (af233a8) | 2 Admin console (b299b2b) · 2.1 Negotiated agreements (0bb382d, 65496c9) |
| Build | ✅ `dotnet build`: 0 errors, 0 warnings (.NET 10) | ✅ `npm run build` (tsc + Vite) · ✅ `server/` `dotnet build`: 0 errors, 0 warnings |
| Automated tests | ✅ `dotnet test`: 195 passed, 7 skipped (integration tests that need a database) | ✅ `vitest`: 29/29 · ✅ ESLint with `--max-warnings 0` |
| End-to-end | ✅ Negotiated agreements with Stripe test clocks: 53/53 (the original 44/44, plus 9 entitlement and revenue checks), 2026-12-05 | ✅ Browser smoke 18/18 (Playwright) against Nexa-Api dev |
| Database migrations | `scripts/billing/001`–`006` (additive, idempotent), applied to NexaCoreDB-dev only. See §3 | None. NexaAdminApi reads NexaCoreDB tables managed by Nexa-Api scripts |
| Deployment dependencies | NexaCoreDB (SQL Server). Stripe account and webhook endpoint. Key Vault or App Service settings. The products (NextHire, LeadSphere) consume `/v1/billing` and the internal entitlement API | Nexa-Api deployed with the same `Billing:AdminAuth:SigningKey` as `server/` (`BillingApi:SigningKey`); SPA routes `/nexa-api` → Nexa-Api; NexaCoreDB connection for `server/` |
| Pending validations | Live-mode Stripe setup (`stripe-setup-checklist.md`) · LeadSphere profitability decision before publishing (§5.13) · issue the production NextHire service key (§4) · production webhook delivery | UI review by the product owner |
| PR readiness | 🟡 Code complete for phases 1–6; waiting for the coordinated integration | 🟡 Code complete; `develop` now exists as target |
| Intended PR target | `develop` | `develop` |

`main` in Nexa-Api is 3 commits ahead of `develop`. They are only the merge commits of PRs #1–#3 (develop → main), with no content difference, so `develop` is the correct base.

### 2.2 Nexthire-Api (joined in Phase 3)

| | **Nexthire-Api** |
|---|---|
| GitHub | https://github.com/Calo10/Nexthire-Api (**public** repository) |
| Purpose | NextHire backend: enforces Nexa Billing entitlements, capacities and access state server-side |
| Base branch | `develop` (245676b) |
| Canonical branch | `feature/nexa-billing-integration` (created from `develop`) |
| Commits | Phase 3: `ad38b7d` enforcement coverage matrix (audit) · `413ac52` implementation. Phase 5: `ba37d71` customer Subscription & Billing endpoints. Phase 4: `7a084cd` metering · `1bb6ced` uncertain Messenger outcome · `86fcbca` Documents 402 mapping · `e338e7f` scheduled agents stop on denial · `e6b4a88` docs + acceptance tests |
| Contents | **Phase 5:** `Billing/Account/` + `Controllers/BillingAccountController.cs`: customer `api/billing/*` endpoints proxied to Nexa with the user's own Nexa token (account, plan change preview/apply, scheduled change cancel, cancel/reactivate, add-ons, Checkout, portal, invoices, agreement, AI credits). Billing administrator (Nexa owner/admin) checked before any financial call; `docs/billing/customer-billing-ui.md`. **Phase 4:** `Billing/Metering/` (metered AI gateway, unit meter for email / WhatsApp / workflow executions, durable `nh_billing_usage`, reconciler, operator endpoints) · shared client 1.1.0 (`ai/reserve`, `ai/usage`, credits; net8 + net10) · customer usage status with 70/90/100 % thresholds · `docs/billing/usage-metering.md`, `docs/billing/shared-billing-client.md`. **Phase 3:** `libs/Nexa.Billing.Client` (product-agnostic client) · `Billing/` (enforcement layer, rollout mode, capacity lock, counters, error contract, reconciliation) · guards in jobs, candidates, lead conversion, seats, campaigns, Meta, workflows, templates, AI agents, screening questions · `api/billing/*` customer endpoints · `docs/billing/enforcement-coverage-matrix.md`, `docs/billing/nexa-billing-integration.md` |
| Build | ✅ `dotnet build`: 0 errors; no new warnings (the 20 existing warnings are unchanged) |
| Automated tests | ✅ Phase 5: **482/482** (17 new customer-billing tests). Phase 4: **465/465**. Real opt-in runs on 2026-12-05 against Nexa-Api dev and NexthireDB-dev, in Enforced mode:
* real gpt-4o-mini call reserved, priced and confirmed;
* email units counted once;
* no subscription denied;
* missing pricing blocked;
* executions at 0 blocked;
* SQL capacity counters.

Phase 3: 397/397 (330 existing + 59 billing unit tests + 8 integration tests). The integration tests ran against Nexa-Api dev in **Enforced** mode on 2026-12-05 (8/8): dynamic entitlements, 9/10 race → 1 success, snapshot reporting, no subscription, boolean gates, cross-product 403, invalid key 401 |
| Database migrations | Additive only, idempotent at startup:
* `dbo.nh_billing_usage` (Phase 4 metering records);
* `nh_users.invite_expires_at` (pending invitations hold seats until they expire).

Applied to NexthireDB-dev only. Locks use `sp_getapplock` |
| Deployment dependencies | Nexa-Api with a NextHire service client (`ServiceAuth:Clients`, products = `nexthire`) · `NexaBilling:*` and `BillingEnforcement:*` settings (default `Mode = Disabled`) |
| Pending validations | ~~HTTP smoke and SQL counters against NexthireDB-dev~~ done on 2026-12-05, using NextHire's own dev connection (16/16 HTTP checks; 3/3 SQL tests) · configure the inbound webhook key and the metering service keys per environment · commercial decision for organizations without a NextHire subscription before `Enforced` in QA/production |
| PR readiness | 🟡 Code complete; `Mode = Disabled` by default, so merging changes no behaviour |
| Intended PR target | `develop` |

### 2.3 Shared services (joined in Phase 4)

| | **Nexa-Messenger-Function** (private) | **Nexa-Document-Function** (private) |
|---|---|---|
| Base | `develop` (59c02e0); default branch `master` | `develop` (aabf72f); default branch `master` |
| Canonical branch | `feature/nexa-billing-integration`, created from `develop` | `feature/nexa-billing-integration`, created from `develop` |
| Commits | `9715807` implementation · `e29b5dd` docs | `721efa1` implementation · `e385704` docs |
| Contents | `X-Message-Id` idempotent submit (no second enqueue) · provider timeouts marked `Uncertain` and never resent · optional `X-Nexa-Webhook-Key` on inbound forwards (`Webhooks:ForwardKey`) · `docs/billing-metering.md`. The Messenger does not call Nexa: NextHire meters and confirms by status | Vendored `libs/Nexa.Billing.Client` 1.1.0 · document analysis metered (reserve → `max_tokens` = reservation → confirm provider usage) · `billing_restricted` status + 402 · durable `BillingUsageRecords` table + `BillingReconcile` timer · modes (default `Disabled`) · new test project · `docs/billing-metering.md` |
| Build / tests | ✅ 25/25 | ✅ 17/17 (16 mocked + 1 real: doc-analyzer gpt-4.1-mini against Nexa-Api dev, 198 tokens priced at $0.0001728) |
| Storage changes | Status enums gain `Uncertain` (stored as strings; additive) | New Azure Table `BillingUsageRecords` (created on demand) |
| PR target | `develop` | `develop` |

**Nexa-Automation-Workflow:**
* It is a library vendored into NextHire as a DLL. Its AI, email and WhatsApp activities call host providers, which NextHire meters.
* It needed no change, so **no canonical branch was created**. Validation of `develop` 7281566: 34/34 tests.

### 2.4 Nexthire-Web (joined in Phase 5)

| | **Nexthire-Web** |
|---|---|
| GitHub | https://github.com/Calo10/Nexthire-Web (**public** repository; default branch `main`) |
| Purpose | NextHire frontend: Settings → Subscription & Billing |
| Base branch | `develop` (fbcdf80) |
| Canonical branch | `feature/nexa-billing-integration` (created from `develop`, first pushed in Phase 5) |
| Commits | Phase 5: `55a14eb` |
| Contents | `src/pages/settings/billing/` (overview, plans & subscription with server previews, usage & limits with 70/90/100 % thresholds, AI credits with AI Boost, add-ons, invoices & payments, payment return page, enterprise agreement view) · `src/api/billingApi.ts` · `src/lib/billing.ts` · `src/components/billing/` (reusable `BILLING_*` error notice, usage meter) · en/es translations · Vitest added (`npm test`) |
| Build | ✅ `npm run build` (tsc + Vite) · ESLint clean on the changed files (the repository has 249 pre-existing problems elsewhere, unchanged) |
| Automated tests | ✅ `vitest`: 11/11 (money/quantity formatting, lifecycle states, thresholds, en/es parity, every `BILLING_*` code and state translated, no hardcoded prices) |
| End-to-end | ✅ Browser E2E with Stripe **test mode** on 2026-12-05 (details in Nexthire-Api `docs/billing/customer-billing-ui.md`): subscribe, upgrade with proration preview, scheduled downgrade + cancel, AI Boost, portal, invoices, cancel/reactivate, recruiter read-only, enterprise promotion $1,500 → $2,000, en/es, mobile 390 px |
| Database migrations | None |
| Deployment dependencies | Nexthire-Api with Phase 5 endpoints; `VITE_API_BASE_URL` |
| PR readiness | 🟡 Code complete |
| Intended PR target | `develop` |

### 2.5 LeadSphere repositories (joined in Phase 6)

Canonical branch `feature/nexa-billing-integration` created from `develop` in each repository (worktrees), first pushed in Phase 6. Details: `leadsphere-integration.md`.

| | **Leadsphere-Api** (private) | **Leadsphere-Prospecting** (**public**) | **Leadsphere-Web** (private) |
|---|---|---|---|
| Base | `develop` (c1f037b) | `develop` (226a4c8) | `develop` (77eb72e) |
| Commits | b46790f, 2ebe9d4, 454c7b3, 25066ea, 2cf1627, ea99dfd (+ doc reference fix); **6.1:** 4c1008d; **6.2:** ae0df50; **7:** 5f514c7 | 03373e6; **6.1:** 70f1b02, 81775da; **6.2:** 6f618a5, 0a2e06b, 10c5255 | 0e3b3c1, 7558733; **6.1:** ae2f04e + trial-visibility fix; **6.2:** 88bfdbb, 68238b6, b11d790; **7:** 1ed199a, 0da5322 |
| Contents | Vendored `Nexa.Billing.Client` 1.2.0 (Phase 7: identical in all four consumers); guards and capacity checks under a SQL app lock; seats at sign-in; search, AI, email and workflow-execution metering with reconciler; customer billing API; `GET /api/public/pricing`; `BackgroundJobs:Enabled` gate | Vendored client; `DiscoveryAiMeter` (reserve → call → confirm/release, unresolved kept) for every gpt-5-mini call | Settings → Subscription & Billing (8 tabs + Seats), `BillingRestrictionHost`, dynamic pricing section, en/es, Vitest |
| Build | ✅ `dotnet build` | ✅ `dotnet build` | ✅ `npm run build`; ESLint clean on the changed files (`api.ts` keeps pre-existing `any` errors) |
| Tests | ✅ 292 passed (6.1: `GetHired_*` fixed, the fixtures predated the weak-yield recovery; no test weakened); live seat E2E 7/7 (env-gated) | ✅ 37/37 | ✅ vitest 23/23 |
| Database | Additive, created at startup if missing: `dbo.ls_licensed_users`, `dbo.ls_billing_usage` (LeadsphereDB). No destructive change | Uses `dbo.ls_billing_usage` (created by Leadsphere-Api) | None |
| PR readiness | 🟡 Code complete; enforcement `Disabled` by default | 🟡 Code complete | 🟡 Code complete |
| Intended PR target | `develop` | `develop` | `develop` |

### 2.5.1 Roadmap (§28 of the Phase 7 specification; SocialMind excluded, numbering fixed)

| Phase | Scope | Status |
|---|---|---|
| 1 | Billing schema, NextHire catalog, AI pricing | done |
| 2 – 2.2 | Admin console, negotiated agreements, consolidation | done |
| 3 | NextHire backend enforcement | done |
| 4 | Usage metering | done |
| 5 | NextHire customer billing UI | done |
| 6 | LeadSphere billing integration | done |
| 6.1 | LeadSphere hardening and cost | done |
| 6.2 | LeadSphere commercial finalization and acceptance | done |
| 7 | Cross-product integration and regression testing, production readiness | **done (2026-12-06); publication decisions pending** |
| 8 | Coordinated PRs `feature/nexa-billing-integration` → `develop` (one per repository) | not started; needs owner authorization |
| 9.1 | Deployment dev → QA → production, live Stripe | not started |
| 9.2 | ObserveOnly in production, at least 14 days and until the exit criteria hold | not started |
| 9.3 | Enforced and publication | not started |

### 2.7 Phase 7.1 status per repository (2026-12-06)

| Repository | Latest commit on `feature/nexa-billing-integration` | Phase 7.1 change | Tests |
|---|---|---|---|
| Nexa-Api | `fb22ae8` (code: `f8b4c25`, `cfde6ee`) | Script 011 (AI Boost v3); entitlement preview endpoint `POST v1/admin/billing/agreements/entitlement-preview` and acknowledgement gate (409 `entitlements_incomplete`); publication guard also refuses `disabled` features; AI execution inventory and profitability section 13 | 267 passed, 7 env-gated skips |
| Nexa-Web | `10eca57` | Wizard shows the backend-resolved entitlements and requires acknowledgement; blank undefined capacity fields; NexaAdminApi bounded SQL read retry (`server/Options/SqlResilienceOptions.cs`, `server/Data/SqlTransient.cs`); new `server.Tests` xUnit project; two layout fixes | vitest 32, server 12 |
| Leadsphere-Api | `956cc77` | Research accounting bypass closed (`e2b08c6`), configuration check endpoint `POST api/searches/validate-config` (gpt-4o-mini, tokens only, never a search), six accounting regression tests | 325 |
| Leadsphere-Web | `a3ff5fa` | Configuration check UI and cost wording (en/es); 16 ESLint errors fixed without disabling rules | vitest 26, ESLint 0 errors / 32 warnings |
| Nexthire-Api | `6326c2e` | `/api/org/users/me` returns 403 `nexthire_membership_required` instead of 404 | 485 |
| Nexthire-Web | `73d9911` | Settings header and branding upload no longer overflow on mobile; the 403 state is handled | vitest 11 |
| Leadsphere-Prospecting, Nexa-Messenger-Function, Nexa-Document-Function | unchanged (`10c5255`, `e29b5dd`, `d12ec33`) | none (regression only) | 48 / 25 / 18 |

New configuration (names only): `SqlResilience__*` (NexaAdminApi), `SearchConfigValidation__*` (Leadsphere-Api). Details in `production-deployment-runbook.md` §4.

### 2.8 Phase 8 pull requests (2026-12-07)

| Repository | PR | Draft | Head at creation |
|---|---|---|---|
| Nexa-Api | https://github.com/Calo10/Nexa-Api/pull/4 | yes | branch head (docs commits keep updating it) |
| Nexa-Web | https://github.com/Calo10/Nexa-Web/pull/1 | yes | `10eca57` |
| Nexthire-Api | https://github.com/Calo10/Nexthire-Api/pull/54 | yes | `6326c2e` |
| Nexthire-Web | https://github.com/Calo10/Nexthire-Web/pull/50 | yes | `73d9911` |
| Leadsphere-Api | https://github.com/Calo10/Leadsphere-Api/pull/17 | yes | `956cc77` |
| Leadsphere-Web | https://github.com/Calo10/Leadsphere-Web/pull/24 | yes | `a3ff5fa` |
| Leadsphere-Prospecting | https://github.com/Calo10/Leadsphere-Prospecting/pull/18 | yes | `10c5255` |
| Nexa-Messenger-Function | https://github.com/Calo10/Nexa-Messenger-Function/pull/35 | yes | `e29b5dd` |
| Nexa-Document-Function | https://github.com/Calo10/Nexa-Document-Function/pull/13 | yes | `d12ec33` |

The repository commit ids in §2.7 are unchanged by Phase 8 except Nexa-Api (documentation and migration 012). Migration 012 is listed in §3.

### 2.6 Repositories not modified yet

| Repository | Visibility | Default branch | Purpose |
|---|---|---|---|
| [Nexa-Automation-Workflow](https://github.com/Calo10/Nexa-Automation-Workflow) | private | main | Workflow engine library. Metering happens in the hosts; no change needed |

**Not found:** no **SocialMind** backend or frontend, and no shared billing SDK or internal integration library exists in `Calo10` (the organizations `HealthPals` and `Digital-Dash-App` were also checked).

## 3. Database migrations (NexaCoreDB)

| Script | Phase | Content |
|---|---|---|
| `001-billing-schema.sql` | 1 | Billing schema: catalog, prices, subscriptions, add-ons, usage, credits, invoices, webhooks, audit |
| `002-billing-seed-nexthire.sql` | 1 | NextHire products, plans and features |
| `003-billing-complete-nexthire-entitlements.sql` | 1.1 | Complete NextHire entitlement matrix |
| `004-billing-ai-model-pricing-azure.sql` | 1.1 | Azure AI model pricing |
| `005-billing-admin-console.sql` | 2 | Admin console tables, MRR snapshots |
| `006-custom-agreement-terms.sql` | 2.1 | Negotiated agreements: items, discounts, price changes |
| `008-billing-leadsphere-hardening.sql` | 6.1 | Search depth `leadsphere.search.companies.max` (100 / 150 / 200), provider pricing / counters / events, trial policies and trials, the `leadsphere_trial` plan (never public), SerpAPI and CSE verified pricing. Rollback: drop the 5 new tables and delete the new features and plan rows (no customer data is touched) |
| `007-billing-seed-leadsphere.sql` | 6 | LeadSphere v1 catalog (Starter / Professional / Business, legacy plans kept), features with rollout status, add-ons and AI Boost, internal budgets, gpt-5-mini pricing for `leadsphere-discovery`. Plans and add-ons inserted **unpublished** |
| `010-billing-leadsphere-ai-boost-v2.sql` | 7 | LeadSphere AI Boost price version 2 ($25 / $75 / $249 / $499 for 5M / 15M / 50M / 100M; v1 closed, kept for history; names "AI Boost 5M" …), search-pack restriction descriptions. NextHire `ai_boost_*` untouched. Nothing published. Stripe test prices created by the catalog sync. Rollback in the script header |
| `009-billing-leadsphere-commercial-final.sql` | 6.2 | Weekly monitoring feature `leadsphere.signals.interval_days.min` (7), classic-search allowance `leadsphere.search.classic.monthly` (0, planned), monitors Pro 8 / Business 20, AI budgets 9.5 / 38 / 114, search-pack price v2 ($39 / $129 / $349, v1 closed), AI Boost provider budget $2 / 1M. Nothing published. Rollback in the script header |

| `011-billing-leadsphere-ai-boost-v3.sql` | 7.1 | LeadSphere AI Boost price version 3 ($25 / $79 / $259 / $519 for 5M / 15M / 50M / 100M tokens); v2 closed and kept for history; applied to dev only; Stripe test prices created lazily by the console |
| `012-billing-leadsphere-ai-boost-5m-v3.sql` | 8 | AI Boost 5M final price $29 (new immutable version; the $25 version is closed and kept); the other packs are untouched; dev only; Stripe test price created by the catalog sync |

* All scripts are additive and idempotent: no destructive statements.
* Apply them in numeric order. They are applied to **dev only**; production has none.
* **Product databases** also receive additive DDL at application startup (LeadsphereDB `ls_billing_usage`, `ls_licensed_users`, `ls_trial_requests`, `ls_system_emails`, new `ls_*` columns; NexthireDB `nh_billing_usage`, `nh_users.invite_expires_at`). Inventory and production treatment: `production-deployment-runbook.md` §2.
* **Read-only operations scripts** (`scripts/billing/ops/`): `observe-only-monitoring.sql`, `existing-customer-dry-run.sql` (SELECT only).

## 4. Configuration (names only; values come from Key Vault or App Service settings, never from source control)

**Nexa-Api** (section `Billing`, environment form `Billing__…`):
* **General:** `GracePeriodDays`, `PurchasedCreditValidityMonths`, `ReservationTtlMinutes`, `MaxReservationTtlMinutes`, `EntitlementCacheSeconds`, `AllowedRedirectOrigins__n`, `BillingAdminRoles__n`.
* **Stripe** (`Stripe__…`):
  * keys: `SecretKey`, `PublishableKey`, `WebhookSecret`, `ApiVersion`;
  * redirect URLs: `CheckoutSuccessUrl`, `CheckoutCancelUrl`, `PortalReturnUrl`;
  * portal and billing: `PortalConfigurationId`, `UpgradeProrationBehavior`;
  * `AllowLiveMode`: must be `true` in production only.
* **AI** (`Ai__…`): `RequireModelPricing`, `InputTokensIncludeCached`, `Deployments__n__{Provider,Deployment,Model,ModelVersion,Region,DeploymentType}`.
* **Maintenance:** `Maintenance__Enabled`, `Maintenance__IntervalSeconds`.
* **Console:** `Console__UsageWarningRatio`, `Console__UsageWarningScanLimit`, `Console__WebhookDeliveryVerified`, `Console__WebhookEndpointApiVersion`.
* **Admin auth:** `Billing__AdminAuth__SigningKey` (shared with NexaAdminApi).
* **Other:** `ConnectionStrings__Default` (NexaCoreDB) and `Cors__AllowedOrigins__n`.

**Nexa-Web:**
* `server/` (NexaAdminApi): `ConnectionStrings__Default`, `BillingApi__SigningKey` (equal to Nexa-Api's `Billing:AdminAuth:SigningKey`), `BillingApi__TokenMinutes`.
* SPA: `VITE_API_BASE_URL` (empty in dev); dev proxy `NEXA_API_URL`.

**Nexa-Api service clients** (`ServiceAuth__Clients__n__…`): `Id`, `KeySha256` (hash only), `Scopes__0 = billing.internal`, `Products__0 = nexthire`, `Enabled`.
One client per product. A NextHire key cannot read another product's billing (`403 product_not_allowed`).

**Phase 4 metering:**
* **Nexthire-Api:**
  * `BillingMetering__*`: `Deployments__{deployment}`, `DefaultMaxOutputTokens`, `MaxOutputTokensCap`, `CharsPerTokenEstimate`, `ImageOutputTokensEstimate`, the reservation TTLs, `ReconcileIntervalSeconds`, `MaxReconcileAttempts`, `StaleInFlightMinutes`, `MessageAcceptanceTimeoutHours`.
  * `BackgroundWorkers__Enabled`.
  * `Webhooks__InboundKeySha256`.
* **Messenger:** `Webhooks__ForwardKey` (secret).
* **Document Function:**
  * `DocumentBilling__Mode`, `DocumentBilling__ProductMap__{Route}`, `DocumentBilling__Deployments__{deployment}`, `DocumentBilling__UsageTableName`.
  * `NexaBilling__BaseUrl`, `NexaBilling__Products__{product}__ServiceKey` (secret).
* **Nexa-Api:** a service client for the Document Function with `Products__0 = nexthire`. It can reuse NextHire's client; a dedicated client is recommended.

**Phase 5 customer billing UI:**
* **Nexa-Api:** `Billing__Stripe__PortalConfigurationId` is now **required**: portal sessions fail closed (`409 portal_not_configured`) without it, because Stripe's default configuration can allow plan switching that would bypass Nexa's plan policy. Create a restricted configuration per Stripe mode (payment methods, billing details, invoice history, cancellation; no subscription update). A test-mode configuration exists in the dev Stripe account; **live mode needs its own**. `Billing__AllowedRedirectOrigins__n` must include each NextHire web origin. `Billing__Stripe__CheckoutSuccessUrl` / `CheckoutCancelUrl` are used for agreement Checkout links.
* **Nexthire-Api:** `Frontend__BaseUrl` (origin for server-built return URLs) and `Nexa__BaseUrl`.

**Phase 6 LeadSphere:**
* **Leadsphere-Api:** `NexaBilling__BaseUrl`, `NexaBilling__ServiceKey` (secret), `NexaBilling__Product = leadsphere`; `BillingEnforcement__{Mode, Features__{key}, BlockPaidOperationsWhenRestricted, CapacityLockTimeoutSeconds, ManageSubscriptionUrl}`; `BillingMetering__{AiProvider, Deployments__{deployment}, DefaultMaxOutputTokens, MaxOutputTokensCap, CharsPerTokenEstimate, AiReservationTtlSeconds, MessageReservationTtlSeconds, ExecutionReservationTtlSeconds, ReconcileIntervalSeconds, MaxReconcileAttempts, StaleInFlightMinutes, MessageAcceptanceTimeoutHours}`; `Frontend__BaseUrl`; `BackgroundJobs__Enabled` (default true).
* **Discovery function (Prospecting):** `NexaBilling__*` (same service client), `BillingEnforcement__Mode` (must equal Leadsphere-Api), `BillingMetering__{AiProvider, Deployments__leadsphere-discovery = gpt-5-mini, AiReservationTtlSeconds, CharsPerTokenEstimate}`.
* **Leadsphere-Web:** `VITE_API_BASE_URL`, `VITE_SALES_CONTACT_URL` (Enterprise "Talk to sales"; no address is hardcoded).
* **Nexa-Api:** a service client with `Products__0 = leadsphere`; `Billing__AllowedRedirectOrigins__n` must include each LeadSphere web origin.

**Nexthire-Api:** `NexaBilling__BaseUrl`, `NexaBilling__ServiceKey` (secret), `NexaBilling__Product`, `NexaBilling__TimeoutSeconds`, `NexaBilling__MaxRetries`, `NexaBilling__CacheSeconds`.
Also `BillingEnforcement__Mode` (`Disabled` / `ObserveOnly` / `Enforced`), `BillingEnforcement__Features__{key}`, `BillingEnforcement__BlockPaidOperationsWhenRestricted`, `BillingEnforcement__CountPendingInvitesAsSeats`, `BillingEnforcement__CapacityLockTimeoutSeconds`, `BillingEnforcement__ManageSubscriptionUrl` and `BillingEnforcement__OperatorKeySha256`.

## 5. Blockers and open decisions

1. ~~Nexa-Web has no `develop` or `main` on GitHub.~~ **Resolved 2026-12-05:** `main` and `develop` (489c85c) were pushed and `main` is the default branch, with authorization.
2. **Public repositories (owner review):** Nexa-Api, Nexthire-Api, Nexthire-Web and Leadsphere-Prospecting are public.
   * Nexa-Api and Nexthire-Api now contain billing code and documentation (no secrets: they come from configuration).
   * **Decision needed:** whether they should be private before the integration. Visibility was not changed.
3. **NextHire organizations without a NextHire subscription in Nexa** (or with only a legacy onboarding / Core HR plan) would be blocked in `Enforced` mode.
   * **Superseded (2026-12-08):** there are no active customers, so no commercial mapping or migration is required. Such organizations are internal or test organizations and receive test subscriptions when needed.
4. **Read-only policy:** Nexa defines access levels, but no explicit product read-only policy.
   * NextHire implements a conservative, configurable one: restricted access blocks paid creation and keeps reads, edits and exports.
   * Confirm it commercially.
5. ~~NexthireDB-dev was not reachable.~~ **Resolved 2026-12-05:** validated using NextHire's own dev connection string. NexaCoreDB credentials were never reused.
6. ~~LeadSphere's feature catalog only has `leadsphere.enabled`.~~ **Resolved in Phase 6** (script 007).
7. **SocialMind** has no repository yet.
8. **Missing AI pricing (Phase 4):**
   * `ads-image-generator` (NextHire Meta ad images) has no `ai_model_pricing` row. `leadsphere-discovery` (gpt-5-mini) was priced in Phase 6.
   * In `Enforced` mode, image generation is blocked until it is priced. LeadSphere metering is out of scope.
   * No price was invented.
9. **Secrets committed before Phase 4 (security):**
   * `Nexa-Document-Function/DocumentService.Functions/appsettings.json` contains a storage account key and an Azure OpenAI key in git history.
   * **Rotate both** and move them to app settings or Key Vault. Phase 4 did not touch the file.
10. **Inbound webhooks:**
    * The NextHire inbound WhatsApp and email webhooks were anonymous before Phase 4. They now accept an optional shared key, and `POST /api/v1/email/send` now requires authentication.
    * Configure `Webhooks:InboundKeySha256` (NextHire) and `Webhooks:ForwardKey` (Messenger) before production.
11. **Phase 4 unresolved usage:**
    * Product-local `unresolved` records (NextHire `nh_billing_usage`, Document `BillingUsageRecords`) are inspected through the product operator endpoints.
    * The Nexa admin console does not list them yet (Phase 5 optional item §17, not implemented).
12. **Phase 5 customer billing UI:**
    * No recurring add-ons are published for NextHire, so the Add-ons page shows its empty state; AI Boost packages (one-time) are live in test mode with provisional prices.
    * Invoices are read from the last 100 Nexa invoices of the product (the page says when the list is truncated).
    * `past_due` / grace / `suspended` / `canceled` / `expired` presentations are covered by unit tests and code review, not by a browser run with a real Stripe failure.
    * Hiring-manager seats and several capacity metrics are shown as "not measured yet" until NextHire counts them.

13. **Phase 6 LeadSphere (decisions before publishing any LeadSphere plan):**
    * **Profitability:** at full search depth the internal AI budget allows only ≈ 16 / 41 / 104 of the 25 / 100 / 300 advertised searches (`leadsphere-profitability.md`). Choose reasoning effort / search depth or budgets.
    * **Data-provider costs** (SerpAPI, Google CSE, Bing) are not metered; `data_providers.budget.monthly` is planned.
    * **Unmetered or partial paths:** DALL·E in `MetaAdsService` (blocked in Enforced), discovery inserts not capacity-checked per insert, template re-activation and signal renew not capacity-checked, system emails not metered.
    * **Landing hero** still advertises the legacy "14-day free trial", but the v1 catalog has no trial. Decide and align the copy.
    * Add-ons, search packs and the email pack stay unpublished (packs have no Stripe price: expiration rules not defined).
    * LeadSphere has no invitation flow: seats are taken at first sign-in (see `leadsphere-integration.md` §3).
    * `appsettings.Development.json` is tracked in Leadsphere-Api `develop` (pre-existing, not changed); review it for secrets.

14. **Phase 6.1 (2026-12-06), decisions before publishing; see `leadsphere-publication-readiness.md`:**
    * **External-data budget versus monitors and classic searches.** Not deliverable at high use: the data budget funds ≈ 0.7 / 1.7 / 4.2 daily monitors against 3 / 15 / 50 advertised. Proposed: weekly cadence, fewer monitors, AI-powered search by default.
    * **Token allowance versus AI budget.** Only 12.2M of 20M and 30.4M of 60M tokens are fundable at the gpt-5-mini rate. Proposed: 2× model weight for research.
    * **Search packs:** 22 % / 2 % / −16 % margin at worst-case classic depth 200. AI Boost: 31–52 %. All stay unpublished.
    * **Reasoning effort `low` rejected** by the pre-set benchmark criteria. `OpenAi:ReasoningEffort` stays unset.
    * **Not executed:** Stripe test-clock E2E for trial conversion and credit-pack purchase/expiry; browser QA of the authenticated LS-Web pages (trial banner, usage, search modal).
    * **Messenger** has no e-mail category field; LeadSphere system e-mail is attributed through its own sender and log (`ls_system_emails`). Messenger is unchanged.
    * Items 13 resolved by 6.1: discovery inserts, template re-activation and signal renewal are now capacity-checked under the lock; DALL·E is gated by `ai.images.enabled` (in no plan) and metered per image; provider calls are metered with `data_providers.budget.monthly`; system e-mail is deduplicated and never deducted. The landing trial copy is now backed by the Nexa trial policy.

15. **Phase 6.2 (2026-12-06), commercial finalization — NOT complete, owner decisions pending:**
    * **AI Boost** fails the 60 % target when its tokens are spent on research (50 / 42 / 36 / 24 %): reprice, reduce tokens or restrict to chat. Unpublished.
    * **Classic search allowance:** 0 on every plan until the owner approves one.
    * **Storage add-on:** feature `storage.bytes.max` is planned; not deliverable yet.
    * **Publication** of plans and add-ons needs explicit owner authorization; rollout modes stay `Disabled` by default.
    * **Stripe acceptance suite** (`ls62_accept.py`): run 2 passed 45/49 (failures were harness timing, fixed); run 4 hit a harness false positive in the payment script (fixed: payment now confirmed by Stripe session status); **run 5: 51/51 passed**, all test records removed. Browser QA records removed; the test portal configuration was deactivated.
    * Two dev-wide `maintenance/run` calls were triggered during testing: they expired only test grants and wrote 1 MRR snapshot row.
    * Margins pass for all plans in the worst reachable case (`leadsphere-profitability.md` §10).

16. **Phase 7 (2026-12-06), integration and production readiness:**
    * **LeadSphere Professional / Business** keep a residual margin conflict in the all-research pattern. It was reachable through unlimited pretests (fixed: one pretest per search) and is still reachable through scripted create → pretest → delete loops. Professional is short $1.80 / $3.85 (m / y), Business $23.75 / $28.80. Plans stay unpublished; owner decision (`leadsphere-profitability.md` §12).
    * **AI Boost 50M / 100M** pass at the measured research rate (61.85 / 61.92 %) and miss by $0.40 at the $2.00 ceiling. Owner confirms the reference rate.
    * **Storage add-on** cannot be published while its feature is planned (`409 feature_not_available`). Verified live on a run-marked test add-on (`p7_publish_guard.py`, 4/4: 409 while planned, publishable once available, rows removed); the real storage add-on was not touched.
    * **Production blockers** (`production-readiness-checklist.md` §1): product-DB startup DDL, Document key rotation, webhook keys, live Stripe setup, metrics exporter, production inventory.
    * Vendored `Nexa.Billing.Client` aligned to 1.2.0 in Nexthire-Api and Nexa-Document-Function.

## 6. Recommended integration order (PRs into `develop`, after authorization)

1. **Nexa-Api:** schema scripts 001–010, then the billing API. Every other repository depends on its contracts.
2. **Nexa-Web:** the console depends on the `/v1/admin/billing` contracts and on the shared signing key.
3. **Product backends:** Nexthire-Api, then Leadsphere-Api (creates `ls_billing_usage`) before Leadsphere-Prospecting.
4. **Product frontends:** Nexthire-Web and Leadsphere-Web.
5. **Shared services:** Nexa-Messenger-Function (before NextHire metering is Enforced: NextHire relies on `X-Message-Id` and the `Uncertain` status) and Nexa-Document-Function. Nexa-Automation-Workflow needs no PR.

Before integrating, check that all repositories agree on API contracts (`docs/billing/api.md`), the migration level, configuration names and the shared signing keys.

## 7. Recommended deployment order (per environment: dev → QA → production)

1. NexaCoreDB scripts, in order (additive). Back up the database first.
2. Nexa-Api, with Stripe in the correct mode and the webhook endpoint registered (`stripe-setup-checklist.md`). Verify `/health` and webhook delivery.
3. NexaAdminApi + Nexa-Web SPA, with the same signing key.
4. Product backends with billing enforcement behind configuration, then product frontends.
5. Functions and services that report usage.

## 8. Rollback considerations

* **Database:** the scripts only add objects. Rolling back the application does not require dropping them, and old code ignores the new tables. Never drop billing tables that already hold Stripe-linked data.
* **Nexa-Api:**
  * Redeploy the previous build.
  * Stripe objects (products, prices, coupons, schedules) stay valid.
  * Webhooks received during the rollback are stored and can be replayed. Event processing is idempotent (`stripe_webhook_events`).
* **Nexa-Web:** redeploy the previous SPA or server. The console is admin-only and customers are not affected.
* **Products:** roll back enforcement first, through configuration flags, before rolling back Nexa-Api, so that products never call missing endpoints.
* **Stripe:** subscriptions created by the new code keep billing during an application rollback. To stop charging, cancel or pause the subscriptions in Stripe explicitly.

## 9. Change log

### 9.1.B deployed state and changes (2026-12-09)

| Item | State |
|---|---|
| Deployed commits (development) | Nexa-Api `713f3b1` (includes PRs 5, 7 and 8), Nexthire-Api `9fda71b`, Nexthire-Web `4736d68`, Leadsphere-Api `958bb61`, Leadsphere-Web `7605c42`, Leadsphere-Prospecting `84aa733`, Messenger `44a358d`, Document Function `57e6539` (manual zip deploy) |
| New dev configuration | billing clients on the Document and Prospecting functions (mode Disabled), `AI__AzureOpenAI__*` and `BillingMetering__Deployments__whatsapp-bot` on `leadsphere-api-dev`, Application Insights wiring of `nexa-api-dev`, `nexthire-api-dev`, `leadsphere-api-dev`, `nexa-documents-function-dev` |
| Production findings (not changed) | placeholder `AI__AzureOpenAI__Endpoint` and missing deployment in `leadsphere-api-prod`; `leadsphere-signal-jobs-prod` queue missing; prod Prospecting telemetry goes to the dev component; credential rotation required (`credential-rotation-plan.md`) |
| Open corrective PRs (not created) | Nexthire-Web raw i18n key on Workflow Automation; Nexthire-Api duplicate template name returns 500 |
| Customers | none active; no migration or legacy compatibility work |


| Date | Phase | Repositories | Commits | Notes |
|---|---|---|---|---|
| 2026-12-05 | Consolidation | Nexa-Api, Nexa-Web | Nexa-Api f59a2d9 → this manifest commit; Nexa-Web 65496c9 | Created `feature/nexa-billing-integration` from `feature/custom-agreement-terms` in both repositories. No functional changes |
| 2026-12-05 | 3 NextHire backend integration | Nexa-Api, Nexthire-Api, Nexa-Web (branches only) | Nexa-Api 9c46f44 + this manifest update; Nexthire-Api ad38b7d, 413ac52; Nexa-Web `main`/`develop` 489c85c | Nexthire-Api canonical branch created from `develop`. Enforcement layer, product-agnostic client, customer endpoints and reconciliation added, with `Mode = Disabled` by default. Nexa-Api: additive `customerVisible` field in the internal entitlements view. Specification received truncated at §26 "Testing" |
| 2026-12-05 | 5 NextHire customer Subscription & Billing UI | Nexa-Api, Nexthire-Api, Nexthire-Web | Nexa-Api 33e45f5 + this manifest update; Nexthire-Api ba37d71; Nexthire-Web 55a14eb | Nexthire-Web canonical branch created from `develop` and pushed. Customer billing UI with server previews and webhook-confirmed returns; Nexa: agreement customer view, add-on preview, AI usage without costs, portal fails closed. Stripe test-mode browser E2E passed; all test records removed. LeadSphere not started |
| 2026-12-05 | 4 Usage metering (AI, messaging, automation) | Nexthire-Api, Nexa-Messenger-Function, Nexa-Document-Function, Nexa-Api (manifest only) | Nexthire-Api 7a084cd, 1bb6ced, 86fcbca, e338e7f, e6b4a88; Messenger 9715807, e29b5dd; Document 721efa1, e385704 | Canonical branches created from `develop` in Messenger and Document. Every AI, email, WhatsApp and workflow-execution path is metered (`docs/billing/usage-metering.md` in Nexthire-Api), with default modes `Disabled`. Phase 3 closure: invitation expiry and NexthireDB-dev validation. Nexa-Web: console verified against real metered data, no change. Not metered: LeadSphere (out of scope); ad images blocked until priced |
| 2026-12-06 | 6 LeadSphere billing & subscription | Nexa-Api, Leadsphere-Api, Leadsphere-Prospecting, Leadsphere-Web | Nexa-Api a3c5a13, 8271ea3 + docs; Leadsphere-Api b46790f…ea99dfd; Prospecting 03373e6; Leadsphere-Web 0e3b3c1, 7558733 | LeadSphere canonical branches created from `develop` and pushed. Catalog v1 (unpublished), Stripe test prices synced (12/12), enforcement + seats + metering (`Disabled` by default), customer billing UI, dynamic pricing. Enterprise E2E 53/53, live seat E2E 7/7, browser E2E with Stripe test; test records removed. Measured gpt-5-mini cost per search; profitability decision pending. Nexa-Web: no change needed |
| 2026-12-06 | 6.1 LeadSphere billing hardening & cost optimization | Nexa-Api, Nexa-Web, Leadsphere-Api, Leadsphere-Prospecting, Leadsphere-Web | Nexa-Api 7e90bf7, 5a7e18d + this docs commit; Nexa-Web 1f8f48e; Leadsphere-Api 4c1008d; Prospecting 70f1b02, 81775da; Leadsphere-Web ae2f04e + fix | Script 008 applied to dev only. Search depth, atomic capacity, provider metering (SerpAPI / CSE; Bing retired, no price → blocked), card-less trial with abuse protection, system e-mail log, image gating, admin pages, customer trial / credits / depth UI. Benchmark: `low` rejected. Trial and provider E2E 18/18 (local API + dev DB), test records removed. **Not ready to publish** (`leadsphere-publication-readiness.md`). New config: `BillingEnforcement:Modes:trial`, Prospecting modes `search.companies.max` / `prospects.stored.max` / `data_providers.budget.monthly`, `OpenAi:ReasoningEffort` (unset), `SystemEmail:DedupeSeconds` (60); all Disabled by default |
| 2026-12-06 | 6.2 LeadSphere commercial finalization & acceptance | Nexa-Api, Nexa-Web, Leadsphere-Api, Leadsphere-Prospecting, Leadsphere-Web | Nexa-Api 0bed1ee, 6a930f9 + this docs commit; Nexa-Web 8388810; Leadsphere-Api ae0df50; Prospecting 10c5255; Leadsphere-Web 88bfdbb, 68238b6, b11d790 | Script 009 applied to dev only. Approved matrix and prices, actual tokens 1:1, weekly monitoring, AI search default, classic separated, bounded discovery recovery, admin credit terms. Enterprise regression 55/55; regression suites green; browser QA (owner / member, desktop / mobile, en / es) found and fixed terminology, trial overview and pricing issues. **Not publishable yet** (§5 item 15) |
| 2026-12-06 | 7 Cross-product integration & regression | Nexa-Api, Nexa-Web, Leadsphere-Api, Leadsphere-Web, Nexthire-Api, Nexa-Document-Function (Prospecting, Nexthire-Web, Messenger: regression only) | Nexa-Api e20a0f4 + this docs/ops commit; Nexa-Web 5f006b8; Leadsphere-Api 5f514c7; Leadsphere-Web 1ed199a, 0da5322; Nexthire-Api 9ea65bf, 71384a4; Document d12ec33 | Script 010 (AI Boost v2 versioned prices $25/$75/$249/$499, never mutating v1) and publish guard for planned features; shared client 1.2.0 everywhere; search packs with en/es restrictions; 1,008-combination margin regression; A–G 68/68, Enterprise 53/53 + 55/55, modes 6/6, guard 4/4, browser LS 110/110, NH 40/40, console 63/63; runbooks, ObserveOnly plan, customer migration plan, PR plan; read-only ops SQL. Nothing published, nothing deployed, no merge |
| 2026-12-06 | 7.1 Final release blockers & acceptance | Nexa-Api, Nexa-Web, Leadsphere-Api, Leadsphere-Web, Nexthire-Api, Nexthire-Web (Prospecting, Messenger, Document: regression only) | Nexa-Api f8b4c25, cfde6ee + this docs commit; Nexa-Web b2244c6, 4a0b858, 10eca57; Leadsphere-Api e2b08c6, 956cc77; Leadsphere-Web a3ff5fa; Nexthire-Api 6326c2e; Nexthire-Web 73d9911 | Research bypass closed; AI Boost v3 prices; Enterprise preview and acknowledgement; SQL read retry; NextHire 403 and mobile overflow; LS-Web ESLint; genuine Stripe CLI webhook delivery 21/21; technical readiness ✅, commercial ❌ (Professional and Business margin), enforcement ❌. Nothing published. Phase 8 not started |
| 2026-12-07 | 8 Coordinated pull requests | Nexa-Api (migration 012 + docs); the other eight repositories unchanged | Nexa-Api 5ad2e29 and later docs commits; PRs #4, #1, #54, #50, #17, #24, #18, #35, #13 | Nine draft PRs into `develop`; AI Boost 5M $29 (new immutable version, Stripe test price, unpublished); the 7 skipped Nexa-Api integration tests run 7/7 against dev; Phase 7.1 acceptance rerun green; 362 browser checks; no merge, no deployment, no publication. Commercial gate (Professional / Business below the 75 % / 70 % subscription targets) still open |
