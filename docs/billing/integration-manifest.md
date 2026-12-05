# Nexa billing integration manifest

Central inventory of every repository taking part in centralized billing (subscriptions, entitlements, Stripe, AI consumption and product billing integration).
**Update this file at the end of every implementation phase.**

* **Last update:** 2026-12-05. Phase 3: NextHire backend billing integration (Nexthire-Api joins; Nexa-Api adds one additive view field).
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
| Latest implementation commit | `9c46f44` (Phase 3) | `65496c9` |
| Implemented phases | 1 Foundation (4628716) · 1.1 Hardening (d1c983a) · 2 Admin console (f4c9d9b, ebdcb2f) · 2.1 Negotiated agreements (5e688c3, f59a2d9) · 3 `customerVisible` in the internal entitlements view (9c46f44). Also includes `feature/product-subscriptions` (af233a8) | 2 Admin console (b299b2b) · 2.1 Negotiated agreements (0bb382d, 65496c9) |
| Build | ✅ `dotnet build`: 0 errors, 0 warnings (.NET 10) | ✅ `npm run build` (tsc + Vite) · ✅ `server/` `dotnet build`: 0 errors, 0 warnings |
| Automated tests | ✅ `dotnet test`: 194 passed, 7 skipped (integration tests that need a database) | ✅ `vitest`: 29/29 · ✅ ESLint with `--max-warnings 0` |
| End-to-end | ✅ Negotiated agreements with Stripe test clocks: 53/53 (the original 44/44, plus 9 entitlement and revenue checks), 2026-12-05 | ✅ Browser smoke 18/18 (Playwright) against Nexa-Api dev |
| Database migrations | `scripts/billing/001`–`006` (additive, idempotent), applied to NexaCoreDB-dev only. See §3 | None. NexaAdminApi reads NexaCoreDB tables managed by Nexa-Api scripts |
| Deployment dependencies | NexaCoreDB (SQL Server). Stripe account and webhook endpoint. Key Vault or App Service settings. The products (NextHire, LeadSphere) consume `/v1/billing` and the internal entitlement API | Nexa-Api deployed with the same `Billing:AdminAuth:SigningKey` as `server/` (`BillingApi:SigningKey`); SPA routes `/nexa-api` → Nexa-Api; NexaCoreDB connection for `server/` |
| Pending validations | Live-mode Stripe setup (`stripe-setup-checklist.md`) · LeadSphere capacity features in the catalog · LeadSphere integration · issue the production NextHire service key (§4) · production webhook delivery | UI review by the product owner |
| PR readiness | 🟡 Code complete for phases 1–3; waiting for the coordinated integration | 🟡 Code complete; `develop` now exists as target |
| Intended PR target | `develop` | `develop` |

`main` in Nexa-Api is 3 commits ahead of `develop`. They are only the merge commits of PRs #1–#3 (develop → main), with no content difference, so `develop` is the correct base.

### 2.2 Nexthire-Api (joined in Phase 3)

| | **Nexthire-Api** |
|---|---|
| GitHub | https://github.com/Calo10/Nexthire-Api (**public** repository) |
| Purpose | NextHire backend: enforces Nexa Billing entitlements, capacities and access state server-side |
| Base branch | `develop` (245676b) |
| Canonical branch | `feature/nexa-billing-integration` (created from `develop`) |
| Commits | `ad38b7d` enforcement coverage matrix (audit) · `413ac52` implementation |
| Contents | `libs/Nexa.Billing.Client` (product-agnostic client) · `Billing/` (enforcement layer, rollout mode, capacity lock, counters, error contract, reconciliation) · guards in jobs, candidates, lead conversion, seats, campaigns, Meta, workflows, templates, AI agents, screening questions · `api/billing/*` customer endpoints · `docs/billing/enforcement-coverage-matrix.md`, `docs/billing/nexa-billing-integration.md` |
| Build | ✅ `dotnet build`: 0 errors; no new warnings (the 20 existing warnings are unchanged) |
| Automated tests | ✅ 397/397 (330 existing + 59 billing unit tests + 8 integration tests). The integration tests ran against Nexa-Api dev in **Enforced** mode on 2026-12-05 (8/8): dynamic entitlements, 9/10 race → 1 success, snapshot reporting, no subscription, boolean gates, cross-product 403, invalid key 401 |
| Database migrations | None. No NextHire table was added (locks use `sp_getapplock`) |
| Deployment dependencies | Nexa-Api with a NextHire service client (`ServiceAuth:Clients`, products = `nexthire`) · `NexaBilling:*` and `BillingEnforcement:*` settings (default `Mode = Disabled`) |
| Pending validations | HTTP smoke test against NexthireDB-dev (not reachable from the development machine; `SalesAccessMiddleware` needs it on every request) · SQL counters and `sp_getapplock` against SQL Server · commercial decision for organizations without a NextHire subscription before `Enforced` in QA/production |
| PR readiness | 🟡 Code complete; `Mode = Disabled` by default, so merging changes no behaviour |
| Intended PR target | `develop` |

### 2.3 Repositories not modified yet (no canonical branch created)

These are the actual repository names in `Calo10`. All of them have `develop`, which will be the base for `feature/nexa-billing-integration` once a phase needs changes there.

| Repository | Visibility | Default branch | Purpose (expected billing role) |
|---|---|---|---|
| [Nexthire-Web](https://github.com/Calo10/Nexthire-Web) | public | main | NextHire frontend: plan, limits and upgrade UX |
| [Leadsphere-Api](https://github.com/Calo10/Leadsphere-Api) | private | master | LeadSphere backend: entitlements and AI usage metering |
| [Leadsphere-Web](https://github.com/Calo10/Leadsphere-Web) | private | master | LeadSphere frontend |
| [Leadsphere-Prospecting](https://github.com/Calo10/Leadsphere-Prospecting) | public | master | LeadSphere prospecting / AI workflows: AI consumption metering |
| [Nexa-Messenger-Function](https://github.com/Calo10/Nexa-Messenger-Function) | private | master | Messaging service (email / WhatsApp): possible usage metering |
| [Nexa-Document-Function](https://github.com/Calo10/Nexa-Document-Function) | private | master | AI document processing: AI and usage metering |
| [Nexa-Automation-Workflow](https://github.com/Calo10/Nexa-Automation-Workflow) | private | main | Automation workflows / AI agents: AI consumption metering |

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

* All scripts are additive and idempotent: no destructive statements.
* Apply them in numeric order. They are applied to **dev only**; production has none.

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

**Nexthire-Api:** `NexaBilling__BaseUrl`, `NexaBilling__ServiceKey` (secret), `NexaBilling__Product`, `NexaBilling__TimeoutSeconds`, `NexaBilling__MaxRetries`, `NexaBilling__CacheSeconds`.
Also `BillingEnforcement__Mode` (`Disabled` / `ObserveOnly` / `Enforced`), `BillingEnforcement__Features__{key}`, `BillingEnforcement__BlockPaidOperationsWhenRestricted`, `BillingEnforcement__CountPendingInvitesAsSeats`, `BillingEnforcement__CapacityLockTimeoutSeconds`, `BillingEnforcement__ManageSubscriptionUrl` and `BillingEnforcement__OperatorKeySha256`.

## 5. Blockers and open decisions

1. ~~Nexa-Web has no `develop` or `main` on GitHub.~~ **Resolved 2026-12-05:** `main` and `develop` (489c85c) were pushed and `main` is the default branch, with authorization.
2. **Public repositories (owner review):** Nexa-Api, Nexthire-Api, Nexthire-Web and Leadsphere-Prospecting are public.
   * Nexa-Api and Nexthire-Api now contain billing code and documentation (no secrets: they come from configuration).
   * **Decision needed:** whether they should be private before the integration. Visibility was not changed.
3. **NextHire organizations without a NextHire subscription in Nexa** (or with only a legacy onboarding / Core HR plan) would be blocked in `Enforced` mode.
   * **Decision needed:** a commercial mapping per organization (`legacy-migration.md`) before `Enforced` in QA or production.
   * Use the NextHire reconciliation dry run to list them.
4. **Read-only policy:** Nexa defines access levels, but no explicit product read-only policy.
   * NextHire implements a conservative, configurable one: restricted access blocks paid creation and keeps reads, edits and exports.
   * Confirm it commercially.
5. **NexthireDB-dev was not reachable** from the development machine. NextHire's SQL counters, `sp_getapplock` and a full HTTP smoke test must be validated in the dev environment.
6. **LeadSphere's feature catalog** only has `leadsphere.enabled`. Capacity features (for example licensed users) must be defined before LeadSphere agreements or plans can grant them.
7. **SocialMind** has no repository yet.

## 6. Recommended integration order (PRs into `develop`, after authorization)

1. **Nexa-Api:** schema scripts 001–006, then the billing API. Every other repository depends on its contracts.
2. **Nexa-Web:** the console depends on the `/v1/admin/billing` contracts and on the shared signing key.
3. **Product backends:** Nexthire-Api, then Leadsphere-Api and Leadsphere-Prospecting (entitlements, usage reservations, AI metering).
4. **Product frontends:** Nexthire-Web and Leadsphere-Web.
5. **Shared services:** Nexa-Messenger-Function, Nexa-Document-Function and Nexa-Automation-Workflow (usage and AI metering).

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

| Date | Phase | Repositories | Commits | Notes |
|---|---|---|---|---|
| 2026-12-05 | Consolidation | Nexa-Api, Nexa-Web | Nexa-Api f59a2d9 → this manifest commit; Nexa-Web 65496c9 | Created `feature/nexa-billing-integration` from `feature/custom-agreement-terms` in both repositories. No functional changes |
| 2026-12-05 | 3 NextHire backend integration | Nexa-Api, Nexthire-Api, Nexa-Web (branches only) | Nexa-Api 9c46f44 + this manifest update; Nexthire-Api ad38b7d, 413ac52; Nexa-Web `main`/`develop` 489c85c | Nexthire-Api canonical branch created from `develop`. Enforcement layer, product-agnostic client, customer endpoints and reconciliation added, with `Mode = Disabled` by default. Nexa-Api: additive `customerVisible` field in the internal entitlements view. Specification received truncated at §26 "Testing" |
