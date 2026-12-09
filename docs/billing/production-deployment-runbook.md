# Production deployment runbook (Phase 9.1 input; NOT executed)

**Status: prepared in Phase 7, not executed.**
* Nothing was deployed and no production database or live Stripe object was touched.
* Prerequisites: Phase 8 PRs merged into `develop`, a QA pass on the merged code, and the owner's authorization for Phase 9.1.

Use it together with:
* `production-readiness-checklist.md` (go / no-go);
* `production-rollback-runbook.md`;
* `coordinated-pr-plan.md`;
* `stripe-setup-checklist.md`.

## 1. Principles

* **Order:** dev → QA → production, always in that order. Each environment uses its own database, Stripe mode, keys and portal configuration.
* **Rollout modes:** every product ships with `BillingEnforcement__Mode = Disabled`. Moving to `ObserveOnly` (Phase 9.2) and then `Enforced` (Phase 9.3) is a configuration change, not a deployment.
* **Nothing published:** the deployment publishes no plan or add-on. Publication is a separate, owner-authorized console action (Phase 9.3).
* **No destructive migration:**
  * Every script and startup schema step is additive and idempotent.
  * Never run global maintenance (`POST /v1/admin/billing/maintenance/run`) as part of a deployment. Enable `Billing__Maintenance__Enabled` only once ObserveOnly starts.

## 2. Migration inventory (§21)

### 2.1 NexaCoreDB scripts (`Nexa-Api/scripts/billing`, run manually, in order)

| Script | Phase | Kind | Rollback | Applied to |
|---|---|---|---|---|
| `001-billing-schema.sql` | 1 | schema (tables, indexes) | leave in place (old code ignores the tables) | dev |
| `002-billing-seed-nexthire.sql` | 1 | catalog seed (NextHire) | delete seed rows if nothing references them | dev |
| `003-billing-complete-nexthire-entitlements.sql` | 1.1 | catalog seed | idem | dev |
| `004-billing-ai-model-pricing-azure.sql` | 1.1 | pricing seed | idem | dev |
| `005-billing-admin-console.sql` | 2 | schema (console, MRR snapshots) | leave in place | dev |
| `006-custom-agreement-terms.sql` | 2.1 | schema (agreement items, discounts, price changes) | leave in place | dev |
| `007-billing-seed-leadsphere.sql` | 6 | catalog seed (LeadSphere v1, **unpublished**) | delete if unreferenced | dev |
| `008-billing-leadsphere-hardening.sql` | 6.1 | schema + seed (provider pricing / counters, trials, search depth) | header of the script | dev |
| `009-billing-leadsphere-commercial-final.sql` | 6.2 | seed (approved matrix, search-pack price v2) | header of the script | dev |
| `010-billing-leadsphere-ai-boost-v2.sql` | 7 | seed (AI Boost price v2 $25 / $75 / $249 / $499, search-pack restriction text) | header of the script | dev |
| `011-billing-leadsphere-ai-boost-v3.sql` | 7.1 | seed (AI Boost final price v3 **$25 / $79 / $259 / $519**; closes v2, never mutates it) | header of the script: reopen v2, delete unreferenced v3 rows, archive their Stripe test prices | dev (applied twice: idempotent) |
| `012-billing-leadsphere-ai-boost-5m-v3.sql` | 8 | seed (AI Boost 5M final price **$29**: closes the $25 version, adds an immutable new one; 15M / 50M / 100M untouched) | header of the script: reopen the closed $25 row, delete the $29 row only if unreferenced, archive its Stripe price | dev (see the Phase 8 report for the run status); production: not applied; **apply after 011** and then run the catalog sync to create the Stripe price of the same mode |

* **Production:** none of them has been applied.
* **QA:** check what is already applied with `SELECT name FROM sys.tables WHERE name IN ('product_subscriptions', 'custom_agreements', 'provider_usage_events')` and the catalog rows per script.
* **Price ids:** the scripts insert prices without Stripe ids. The catalog sync (`POST /v1/admin/billing/catalog/sync`) creates the Stripe prices of the environment's own mode.

### 2.2 Product databases: schema created at application startup (must be reviewed)

Some product APIs create their billing tables at startup (`EnsureSchemaAsync`) instead of shipping a script.
* The SQL is additive: `IF OBJECT_ID(...) IS NULL CREATE TABLE`, and column additions guarded by `COL_LENGTH`.
* Production must not rely on undocumented startup DDL. Before deploying:
  * apply the same DDL manually with a reviewed script, or
  * explicitly grant the application identity `CREATE TABLE` / `ALTER` on the product database for the first start, then revoke it.

| Product DB | Object | Created by | Phase |
|---|---|---|---|
| LeadsphereDB | `dbo.ls_billing_usage` (+ unique `operation_key`, 2 indexes) | Leadsphere-Api `Billing/Metering/MeteringStore.cs` | 6 |
| LeadsphereDB | `dbo.ls_licensed_users` | `Billing/SeatService.cs` | 6 |
| LeadsphereDB | `dbo.ls_trial_requests` | `Billing/TrialStarter.cs` | 6.1 |
| LeadsphereDB | `dbo.ls_system_emails` (+ dedupe index) | `Services/SystemEmailLog.cs` | 6.1 |
| LeadsphereDB | `ls_discovery_jobs.companies_analyzed` (nullable column) and other `ls_*` additions | `Repositories/MvpSchemaRepository.cs` | 6.2 |
| NexthireDB | `dbo.nh_billing_usage` (+ unique `operation_key`, 2 indexes) | Nexthire-Api `Billing/Metering/MeteringStore.cs` | 4 |
| NexthireDB | `nh_users.invite_expires_at` (nullable column) | `Repositories/UserRepository.cs` | 3 |
| Table Storage (Document Function) | `BillingUsageRecords` (name from `DocumentBilling__UsageTableName`) | Document Function, on demand | 4 |

* Leadsphere-Prospecting, Nexa-Messenger-Function and Nexa-Web create no schema. Prospecting uses `ls_billing_usage` **after** Leadsphere-Api has created it.
* **Action before Phase 9.1:**
  * Extract the DDL above into `scripts/billing/product-db/` scripts of each product, or record the owner's acceptance of startup DDL.
  * This is listed as a blocker in `production-readiness-checklist.md`.

### 2.3 Test data (§21)

* The suites only create marked records: organization slugs `it-*` and users `*@test.invalid`.
* Each suite has a cleanup script that removes only the records of its own run, from the state file.
* Phase 7 removed every record it created (`phase-7-integration-report.md` §15).
* No global cleanup or maintenance is part of any deployment.

## 3. Deployment dependencies (§22)

| Step | Component | Depends on | Verify |
|---|---|---|---|
| 0 | Backup of NexaCoreDB, NexthireDB and LeadsphereDB (point-in-time restore window confirmed) | — | restore point recorded |
| 1 | NexaCoreDB scripts 001 → 010 | backup | catalog row counts per script; **0 public LeadSphere plans / add-ons** |
| 2 | Product DB DDL (§2.2) | backup | `OBJECT_ID` checks |
| 3 | Nexa-Api | 1; Key Vault secrets; Stripe webhook endpoint (§5) | `/health`; `GET /v1/admin/billing/stripe/status` shows the correct mode; test event delivered |
| 4 | Catalog sync in the environment's Stripe mode (`dryRun=true` first) | 3 | the dry run lists only the expected products and prices |
| 5 | NexaAdminApi + Nexa-Web | 3; shared signing key | console login; overview loads |
| 6 | Nexa-Messenger-Function, Nexa-Document-Function | 3 | function health; document analysis in `Disabled` mode works unchanged |
| 7 | Nexthire-Api (`Mode=Disabled`) | 2, 3, 6 | `GET api/billing/entitlements` for an internal org; no behavior change |
| 8 | Nexthire-Web | 7 | billing pages render for an admin |
| 9 | Leadsphere-Api (`Mode=Disabled`) | 2, 3 | startup log shows schema ensured; `GET /api/public/pricing` returns **no plans** while nothing is published |
| 10 | Leadsphere-Prospecting (`Mode` equal to Leadsphere-Api) | 9 | a discovery job completes with `Disabled` mode |
| 11 | Leadsphere-Web | 9 | settings → billing renders; pricing section hidden or "contact" while nothing is published |

Hard ordering constraints:
* Nexa-Api must run before any product points `NexaBilling__BaseUrl` at it.
* Leadsphere-Api must run before Prospecting.
* Products move to ObserveOnly only after the reconciliation and the webhook delivery are verified.

## 4. Configuration checklist (§23, names only, never values)

Secrets live in Key Vault (App Service references). They are never committed, never printed in logs and never sent to a browser.

**Nexa-Api**
- [ ] `ConnectionStrings__Default` (NexaCoreDB of the environment)
- [ ] `Billing__Stripe__SecretKey`, `Billing__Stripe__WebhookSecret` (secret), `Billing__Stripe__PublishableKey`, `Billing__Stripe__ApiVersion = 2025-12-15.clover`
- [ ] `Billing__Stripe__AllowLiveMode` (`true` **only** in production)
- [ ] `Billing__Stripe__PortalConfigurationId` (restricted configuration of the same Stripe mode; portal fails closed without it)
- [ ] `Billing__Stripe__CheckoutSuccessUrl`, `CheckoutCancelUrl`, `PortalReturnUrl`, `UpgradeProrationBehavior`
- [ ] `Billing__AllowedRedirectOrigins__n`: every NextHire and LeadSphere web origin, nothing else
- [ ] `Billing__BillingAdminRoles__n`, `Billing__GracePeriodDays`, `Billing__PurchasedCreditValidityMonths` (12), `Billing__ReservationTtlMinutes`, `Billing__MaxReservationTtlMinutes`, `Billing__EntitlementCacheSeconds`
- [ ] `Billing__Ai__RequireModelPricing = true`, `Billing__Ai__Deployments__n__*` for `whatsapp-bot`, `doc-analyzer`, `leadsphere-discovery`
- [ ] `Billing__Maintenance__Enabled` (`false` at deploy, `true` from ObserveOnly), `Billing__Maintenance__IntervalSeconds`
- [ ] `Billing__AdminAuth__SigningKey` (secret, equal to NexaAdminApi `BillingApi__SigningKey`)
- [ ] `ServiceAuth__Clients__n__{Id, KeySha256, Scopes__0=billing.internal, Products__0, Enabled}`: one client per product (`nexthire`, `leadsphere`) plus Document; **hash only**
- [ ] `Cors__AllowedOrigins__n`

**Nexa-Web / NexaAdminApi:** `ConnectionStrings__Default`, `BillingApi__SigningKey`, `BillingApi__TokenMinutes`; SPA `VITE_API_BASE_URL`.

**Nexthire-Api:**
- [ ] `NexaBilling__{BaseUrl, ServiceKey (secret), Product=nexthire, TimeoutSeconds, MaxRetries, CacheSeconds}`
- [ ] `BillingEnforcement__{Mode=Disabled, Features__*, BlockPaidOperationsWhenRestricted, CountPendingInvitesAsSeats, CapacityLockTimeoutSeconds, ManageSubscriptionUrl, OperatorKeySha256}`
- [ ] `BillingMetering__*`, `BackgroundWorkers__Enabled`
- [ ] `Webhooks__InboundKeySha256`
- [ ] `Frontend__BaseUrl`, `Nexa__BaseUrl`
- [ ] Its **own** `ConnectionStrings__NextHireDb` (never NexaCoreDB credentials)

**Nexa-Web / NexaAdminApi (Phase 7.1, optional):** `SqlResilience__{Enabled, MaxAttempts, BaseDelayMilliseconds, MaxDelayMilliseconds}` (defaults: enabled, 3 attempts, 200 ms base, 2 s cap). Reads only; writes are never retried.

**Leadsphere-Api (Phase 7.1, optional):** `SearchConfigValidation__{Enabled, AllowedModels__n, MaxOutputTokens, MaxInputCharacters, MaxCallsPerOrgPerHour, MaxConcurrentPerOrg, MaxConcurrentGlobal}` (defaults: enabled, gpt-4o-mini and gpt-4.1-mini, 700 tokens, 6,000 characters, 30 per hour per organization, 1 and 8 concurrent). The deployment that `AzureOpenAI__ChatDeployment` resolves to must map (in `BillingMetering__Deployments__n`) to an allowed model, otherwise the check answers 503.

**Leadsphere-Api:**
- [ ] `NexaBilling__{BaseUrl, ServiceKey (secret), Product=leadsphere}`
- [ ] `BillingEnforcement__{Mode=Disabled, Modes__trial, Features__*, BlockPaidOperationsWhenRestricted, CapacityLockTimeoutSeconds, ManageSubscriptionUrl}`
- [ ] `BillingMetering__*`, `SystemEmail__DedupeSeconds`, `BackgroundJobs__Enabled`
- [ ] `Frontend__BaseUrl`
- [ ] Its own `ConnectionStrings__LeadSphereDb`
- [ ] `OpenAi:ReasoningEffort` stays **unset**

**Leadsphere-Prospecting:** `NexaBilling__*` (the LeadSphere client), `BillingEnforcement__Mode` (equal to Leadsphere-Api) and the provider modes, `BillingMetering__Deployments__leadsphere-discovery = gpt-5-mini`.

**Web apps:** Nexthire-Web `VITE_API_BASE_URL`; Leadsphere-Web `VITE_API_BASE_URL`, `VITE_SALES_CONTACT_URL`. **No Stripe secret and no service key in any `VITE_*` variable.**

**Shared functions:**
* Messenger: `Webhooks__ForwardKey` (secret).
* Document: `DocumentBilling__{Mode, ProductMap__*, Deployments__*, UsageTableName}` and `NexaBilling__BaseUrl`, `NexaBilling__Products__{product}__ServiceKey` (secret).
* **Rotate** the keys committed to the Document Function history (manifest §5 item 9) before production.

## 5. Stripe (per environment)

For **live**, see `production-readiness-checklist.md` §4 (not executed).

1. Webhook endpoint `https://<nexa-api>/v1/integrations/stripe/webhook`, API version `2025-12-15.clover`, with the event list from `stripe-setup-checklist.md` §1. Its secret goes to Key Vault.
2. Catalog sync, dry run first: `POST /v1/admin/billing/catalog/sync?product=<p>&dryRun=true`, review, then `dryRun=false`. Prices are versioned and never mutated; unpublished prices are created only with `includeUnpublished=true`.
3. A restricted Customer Portal configuration: payment methods, billing details, invoices and cancellation; **no subscription update**. Set `PortalConfigurationId`.
4. Deliver one Stripe test event and check `GET /v1/admin/billing/webhooks/events`.

### 5.1 Public webhook endpoint and API version gate (Phase 9.1; not executed in Phase 8)

Open production gate. Phase 7.1 validated genuine Stripe test events forwarded **through the Stripe CLI**; that is not delivery to a public endpoint. The events carried `api_version` `2018-02-06` (the account default, which is what the CLI forwards) while the SDK is pinned to `2025-12-15.clover`. Nexa processes them because it re-reads authoritative state from Stripe, but production must not depend on that.

1. **Create the endpoint with an explicit version.** Create it through the Stripe API or Dashboard with `api_version = 2025-12-15.clover` (the version the SDK is pinned to), the URL `https://<nexa-api>/v1/integrations/stripe/webhook`, and the event list from `stripe-setup-checklist.md` §1. An endpoint created without a version uses the account default (`2018-02-06`). Do this first in **test mode** against the deployed dev App Service, then repeat in live mode.
2. **Secrets.** Each mode has its own signing secret (`whsec_…`). Store it in Key Vault as `Billing__Stripe__WebhookSecret` for that environment only. Never reuse the CLI listener secret, never commit it, never paste it in a ticket.
3. **Direct delivery check (dev App Service, test mode).** From the Stripe test dashboard "Send test webhook" and from one real Checkout in test mode, then read `GET /v1/admin/billing/webhooks/events`: the row must be `processed`, `livemode` false, and `api_version` equal to `2025-12-15.clover`. Check signature rejection (a bad secret answers 400) and idempotency (resend the same event: one row, no second effect).
4. **Live mode.** Only after the above, with `Billing__Stripe__AllowLiveMode=true` set in production only. Repeat step 1 with the live endpoint, send one live-mode event of a harmless type, confirm `livemode` true and `api_version` as pinned.
5. **Evidence label.** Record the result as class **WD** (actual delivery to a public endpoint) in `cross-product-acceptance-matrix.md`; until then the status is "CLI forwarding only".
6. **Rollback.** Disable the endpoint in Stripe (events queue and can be resent) and keep the previous secret until the new one is confirmed.

## 6. Smoke test after each environment (read-mostly)

* Nexa-Api:
  * `/health`;
  * stripe status (mode, webhook last event);
  * `GET /v1/admin/billing/catalog?product=leadsphere` shows 0 public plans until Phase 9.3.
* Products in `Disabled` mode:
  * a normal user flow behaves as before;
  * entitlement calls return 200;
  * `nh_billing_usage` / `ls_billing_usage` rows appear only when metering is on.
* Run the monitoring script `scripts/billing/ops/observe-only-monitoring.sql` once. It is read-only, and on a fresh environment it must return empty or only expected rows.

## 7. Stop conditions

Stop and roll back (`production-rollback-runbook.md`) when any of these happens:
* webhooks fail signature validation;
* `/health` fails;
* any customer-visible behavior changes while `Mode=Disabled`;
* a product cannot reach Nexa-Api;
* a published LeadSphere row appears without authorization.

## 8. Phase 9.1.B additions (development findings that production must repeat; 2026-12-09)

1. **USD only.** Stripe Adaptive Pricing is disabled per Checkout session by Nexa-Api; the account-level setting must also be verified in the live Dashboard. A non-USD presentment currency in live is a stop condition (readiness T16). Test and live keys, webhook secrets and catalogs stay separated (T17).
2. **Webhook endpoint.** Use `/v1/integrations/stripe/webhook` (not the legacy `/v1/billing/webhooks/stripe`), API version `2025-12-15.clover`, and create the endpoint on the host that really serves Nexa-Api. Check that it receives events without CLI forwarding.
3. **Azure OpenAI configuration per app.** `AI__AzureOpenAI__Endpoint` must be the real resource (it is the placeholder `https://your-resource.openai.azure.com` in `leadsphere-api-prod`), the deployment must exist in that resource, and `BillingMetering__Deployments__<deployment>` must map it to the priced model; otherwise chat and `validate-config` fail or Enforced refuses the call. Verify with one direct chat completion before enabling billing.
4. **Application Insights per app.** Every backend needs a connection string (`APPLICATIONINSIGHTS_CONNECTION_STRING`; on Windows App Service also `ApplicationInsightsAgent_EXTENSION_VERSION=~3`). In development the three APIs had none; ObserveOnly acceptance needs the `Billing would deny` traces. `leadsphere-prospecting-function-prod` currently sends telemetry to the *development* component: fix before relying on production monitoring.
5. **Service Bus queues.** Each function needs its own queue: `leadsphere-signal-jobs-prod` does not exist in `nexa-messenger` (the prod signal listener logs "queue was not found"). Creating it is a new Azure resource and needs approval. Dead letters from August (discovery dev 6 / prod 11) were not replayed.
6. **Document Function** has no automatic deployment for `develop`; it was deployed manually (zip deploy of `57e6539`). Decide the pipeline before production.
7. **Credentials.** `credential-rotation-plan.md` §6: a further accidental exposure was assessed privately; rotation is required before go-live and needs explicit owner authorization.
8. **No customer migration** is part of the deployment (no active customers). Organizations without a subscription are internal or test organizations.
9. **Nexa-Web** is deployed by the owner (`nexa-web-owner-deployment-checklist.md`); NexaAdminApi is a separate executable.
