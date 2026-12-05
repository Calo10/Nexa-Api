# Billing administration console (Phase 2)

Internal console for Nexa platform administrators to run billing for every product (NextHire, LeadSphere, SocialMind and
future products). It is **not** customer-facing.

| Part | Repo / path | Role |
|---|---|---|
| Console UI | `Nexa-Web` → `src/billing/**` (routes `/app/billing/*`) | React 18 + Vite + TS, es/en i18n |
| Token issuer | `Nexa-Web/server` (NexaAdminApi) → `POST /api/auth/billing-token` | Exchanges the admin's console session for a short-lived delegation token |
| Billing API | `Nexa-Api` → `Billing/Controllers/AdminConsoleController.cs` (`/v1/admin/billing/*`) plus the existing `AdminBillingController` routes | Every rule, calculation and permission check |
| Schema | `scripts/billing/005-billing-admin-console.sql` | `platform_admin_permissions`, `billing_mrr_snapshots` (additive, idempotent) |

The browser never sees Stripe keys, service keys or database credentials. It also never computes a financial figure or an
effective entitlement itself: those come from the backend.

## 1. Authentication and authorization

```
 Browser ──(console session JWT, aud nexa-admin-web)──► NexaAdminApi  POST /api/auth/billing-token
         ◄─────────── { token, expiresAt }  (aud nexa-api-billing, 10 min, max 30) ──┘
 Browser ──(Bearer delegation token)──► Nexa-Api /v1/admin/billing/*  (scheme NexaPlatformAdmin)
```

* The delegation token is HS256 and signed with a **separate key**: `BillingApi:SigningKey` on NexaAdminApi, which must
  equal `Billing:AdminAuth:SigningKey` on Nexa-Api.
  * The key must be at least 32 bytes and must differ from `JwtSettings:SecretKey`.
  * Issuer `nexa-admin-api`, audience `nexa-api-billing`. Nexa-Api rejects lifetimes above `MaxTokenLifetimeMinutes`
    (30).
  * Token issuance is rate-limited to 30 tokens per 5 minutes per admin. The SPA caches the token in memory and
    refreshes it once on a 401.
* The token carries only identity (admin id, email, role). Nexa-Api resolves **permissions server-side** from
  `dbo.platform_admins` (role and status) plus `dbo.platform_admin_permissions` (explicit grants), cached for 30
  seconds.
  * A disabled admin loses access within that window.
  * A console session token, a product (organization) JWT or a token with the wrong audience gets 401/403.
* Every mutation records the actor `admin:{email}`, taken from the token and never from the request body. Mutations
  also require a reason (≥ 3 chars), and plan changes require an `Idempotency-Key`.
* Service clients with scope `billing.admin` keep full access (existing behaviour).

### Permissions

The UI hides sections and actions the admin cannot use. The server enforces the same rules on every route; the
policy-coverage test fails if a route has no policy.

| Permission | Grants |
|---|---|
| `billing.dashboard.read` | Overview |
| `billing.products.read` / `.manage` | Products list / create & edit |
| `billing.plans.read` / `.manage` | Plans, prices, matrix (read) / price versions, plan edits, Stripe catalog sync |
| `billing.features.manage` | Feature matrix edits and feature metadata (rollout) |
| `billing.subscriptions.read` / `.manage` | Subscriptions, agreements list / plan change, cancel, reactivate, suspend, credits |
| `billing.organizations.read` | Organizations and their effective entitlements |
| `billing.overrides.manage` | Per-organization overrides |
| `billing.addons.manage` | Add-on catalog, publication, organization add-ons |
| `billing.custom_agreements.manage` | Custom agreement wizard and checkout links |
| `billing.invoices.read` | Invoices |
| `billing.ai_usage.read` / `billing.ai_pricing.manage` | AI usage, model pricing (read) / pricing versions |
| `billing.stripe_events.read` / `.replay` | Stripe events / replay |
| `billing.audit.read` | Audit logs |
| `billing.settings.manage` | Settings page (read-only content) |

Role defaults (`platform_admins.role`):

| Role | Billing permissions |
|---|---|
| `superadmin` | All |
| `admin` | Read-only (`*.read`) |
| `viewer` | Dashboard, products and plans read |

Grant bundles:

| Bundle | Permissions |
|---|---|
| `billing_admin` | All |
| `billing_operator` | Read-only, plus subscriptions, overrides and add-ons manage, plus event replay |
| `billing_readonly` | All `*.read` |

Admins can never grant permissions to themselves: there is no endpoint for it. Grants are made only from the server CLI
(below) by someone with server and database access, and each grant is audited (`billing.permissions_granted` /
`billing.permissions_revoked`, actor `cli:{os user}`). Existing organization administrators are **not** promoted.

## 2. First-admin provisioning (safe procedure)

No credential is stored in any repository. Run these steps on a trusted workstation against the target environment.

1. Apply `scripts/billing/005-billing-admin-console.sql`. It is additive and idempotent. In production it requires the
   normal change approval; it was not applied there as part of this phase.
2. Generate a signing key outside source control, for example `openssl rand -base64 48`. Store it in the secret store
   (Key Vault or app settings) of **both** services:
   * Nexa-Api: `Billing__AdminAuth__SigningKey`
   * NexaAdminApi: `BillingApi__SigningKey`

   Optionally set `BillingApi__TokenMinutes` (default 10, range 1–30).
3. Create the admin account if it doesn't exist. The password comes from an environment variable, never from an
   argument or a file:
   `NEXA_ADMIN_PASSWORD='…' dotnet run -- seed-admin person@company.com "Full Name" admin`
4. Grant billing permissions explicitly:
   `dotnet run -- grant-billing person@company.com billing_admin "Initial billing owner — ticket #123"`
   * `list-billing <email>` shows the effective grants.
   * `revoke-billing <email> <bundle|permission>` removes them.
   * Unknown permissions are rejected.
5. The admin signs in to the console. The Billing / AI / Operations groups appear according to the permissions.

## 3. Navigation

| Group | Page | Path |
|---|---|---|
| Billing | Overview | `/app/billing/overview` |
| | Products | `/products` |
| | Plans & pricing (+ detail) | `/plans`, `/plans/:planKey` |
| | Features (matrix) | `/features` |
| | Organizations (+ detail) | `/organizations`, `/organizations/:id` |
| | Subscriptions (+ detail) | `/subscriptions`, `/subscriptions/:id` |
| | Custom agreements | `/agreements` |
| | Add-ons | `/addons` |
| | Invoices | `/invoices` |
| AI management | AI usage | `/ai-usage` |
| | Model pricing | `/model-pricing` |
| Operations | Stripe events | `/stripe-events` |
| | Audit logs | `/audit` |
| | Settings | `/settings` |

When a section is not permitted, the page shows an explicit "access denied" state. When Nexa-Api is unreachable or the
signing key is not configured, it shows an explicit "unavailable" state.

## 4. Financial rules (implemented in `Billing/Admin/RevenueMath` and the console queries)

* **MRR** = active recurring plan prices + active recurring add-ons. For negotiated agreements the current standard line items replace the plan price, and temporary discounts are not subtracted. The Overview shows them separately as *discounted recurring revenue*, next to *collected revenue* (paid invoices); see [negotiated-agreements.md](negotiated-agreements.md#mrr-discounted-recurring-revenue-and-collected-revenue).
  * Annual prices are divided by 12.
  * Subscriptions with no price are excluded and counted separately (`unpricedSubscriptions`).
  * Other currencies are listed, never converted.
* **AI Boost** and other one-time purchases are **never** MRR. They are reported as one-time revenue.
* **ARR** = MRR × 12, labelled as run rate.
* **Collected revenue** = paid invoice amounts. Open or uncollectible invoices are *outstanding*, never revenue.
  Refunds are shown separately.
* **AI cost** is an *estimate* from versioned model pricing. It is not an Azure invoice. Nothing is ever called gross
  profit or margin.
* **MRR history** comes from `billing_mrr_snapshots`, written daily by the maintenance worker. There is no history
  before the first snapshot: the chart shows an empty state instead of back-filling.
* **Empty states, not fabricated values.** When data is missing, the UI shows "—" or an empty state.

## 5. Main workflows

* **Price versioning (plans and add-ons).**
  1. A new version is previewed (`/plans/{key}/prices/preview`) with its delta and subscribers on the current version.
  2. It is created as draft or published, after a confirmation with an acknowledgement.
  3. Stripe sync is a separate step: dry run, then apply.

  Existing Stripe prices are never modified: a change always creates a new Stripe price, and subscribers keep their
  version.
* **Feature matrix.** The matrix holds only the product's billing features, 97 for NextHire: 34 available and 63
  planned.
  * Each value type has a typed editor: on/off, capacity, consumption and budget. Unlimited is an explicit checkbox
    (`-1`).
  * The page shows an unsaved-changes indicator and warns before leaving.
  * Changes go through a server preview showing affected subscribers and reductions. Applying them needs a reason and
    an extra acknowledgement for reductions.
  * Rows can be exported to CSV. Legacy and custom plans are excluded.
  * Rollout is edited in the feature metadata drawer. Marking a feature `available` needs an explicit confirmation;
    nothing marks a feature available automatically.
* **Effective entitlements** come from `EntitlementResolver.Explain`. It uses the same resolver the products use, and
  shows the plan value, each add-on contribution (per unit × quantity), the active override and any access or rollout
  restriction.
* **Custom agreements: a six-step wizard.**
  1. Organization.
  2. Product, base plan and name.
  3. Entitlements.
  4. Price and contract dates.
  5. Billing mode, email and add-ons.
  6. Review.

  The billing mode decides how the agreement starts:
  * `checkout`: the result is a private Stripe Checkout link that the admin copies and sends. Nexa sends no email.
    Access starts only when payment succeeds (`nexa_custom=true` metadata), and the link can be regenerated.
  * `stripe` (invoice): billed by Stripe invoice.
  * `manual`: activates immediately without a Stripe charge.

  Custom plans are private to their organization.
* **Add-ons.**
  * AI Boost S/M/L/XL are one-time credit packs ($19 / $49 / $149 / $249, as seeded).
  * Recurring add-ons stay **unpublished**. Publishing one with a provisional price returns `409 confirmation_required`
    unless `confirmProvisional` is sent; the UI requires an acknowledgement for it.
  * There is no per-agent add-on.
* **Subscriptions.** Plan changes use the server preview: upgrades are prorated and take effect after payment;
  downgrades are scheduled for period end. Cancel happens at period end, and reactivate and cancel-scheduled-change are
  available. Manually billed subscriptions return 409 with an explanation, which the UI shows.
* **Model pricing.** The page lists the known deployments in Central US:
  * `whatsapp-bot`: gpt-4o-mini 2024-07-18.
  * `doc-analyzer`: gpt-4.1-mini 2025-04-14.
  * `leadsphere-discovery`: gpt-5-mini 2025-08-07. It shows **missing pricing** until a price from the official list is
    added.

  Prices are added as new versions, with a mandatory source and an acknowledgement. They can be deactivated. A cost
  calculator compares an operation against a plan's allowance and budget.
* **Stripe events.** The page shows KPIs, the event list and a sanitized payload: only whitelisted fields, with
  secrets and PII removed from errors. Replay requires a confirmation and is idempotent.
  * Webhook delivery is shown as **not verified** unless `Billing:Console:WebhookDeliveryVerified` is set after a real
    check.
  * Duplicate deliveries are shown as "not recorded".
* **Audit logs** are read-only, with filters and a metadata drawer.
* **Settings** are read-only and show the effective configuration:
  * Trials are disabled.
  * Adaptive Pricing is reported as an account setting to review in Stripe.
  * Nexa never changes Stripe account settings.

## 6. API contracts

All routes are under `/v1/admin/billing`. Errors use the envelope
`{ "error": { "code", "message", "details" }, "correlationId" }`.

| Area | Routes |
|---|---|
| Identity | `GET me` |
| Overview | `GET dashboard?from&to&product&plan&interval&currency` |
| Products | `GET/POST products`, `PATCH products/{code}` |
| Plans | `GET plans?product`, `GET plans/{key}`, `POST plans/{key}/prices/preview`, legacy `POST plans/{key}/prices`, `PATCH plans/{key}`, `POST catalog/sync?dryRun` |
| Matrix | `GET products/{p}/matrix`, `POST matrix/preview`, `PUT matrix`, `PATCH features/{key}/metadata` |
| Organizations | `GET organizations`, `GET organizations/{id}`, `GET organizations/{id}/products/{p}/usage`, `GET organizations/{id}/addons`, overrides / suspend / credits (legacy admin routes) |
| Subscriptions | `GET subscriptions`, `GET subscriptions/{id}`, `POST …/subscription/change/preview`, `POST …/subscription/change` (Idempotency-Key), `DELETE …/subscription/pending-change`, `POST …/subscription/cancel`, `POST …/subscription/reactivate` |
| Agreements | `GET custom-agreements`, `POST organizations/{id}/custom-agreements`, `POST organizations/{id}/custom-agreements/checkout-link` |
| Add-ons | `GET/POST addons`, `PATCH addons/{code}`, `POST addons/{code}/prices`, `PUT addons/{code}/entitlements` |
| Invoices | `GET invoices`, `GET invoices/{id}` |
| AI | `GET ai/usage`, `GET ai/usage/events`, `GET ai/pricing`, `POST ai/model-pricing`, `POST ai/model-pricing/{id}/deactivate`, `POST ai/cost-estimate` |
| Stripe | `GET stripe/summary`, `GET stripe/events`, `GET stripe/events/{id}`, `POST webhooks/events/{id}/replay` |
| Audit / settings | `GET audit`, `GET settings` |

The SPA wraps every route in a typed client (`src/billing/api/billingApi.ts`).
* Reads can be cancelled (`AbortController`) and are invalidated by tag after mutations.
* Mutations carry an automatic `Idempotency-Key` and are guarded against double submits.
* Financial data is never updated optimistically.

## 7. Local development

```bash
# Nexa-Api (Billing:AdminAuth:SigningKey set in user-secrets or appsettings.Development.json, never committed)
dotnet run                                    # http://127.0.0.1:5278
# Nexa-Web/server (BillingApi:SigningKey = same value)
cd ../Nexa-Web/server && dotnet run --launch-profile http   # http://127.0.0.1:5280
# Nexa-Web SPA
cd .. && npm run dev                           # http://localhost:5180 (proxies /api and /nexa-api)
```

| Variable | Where | Purpose |
|---|---|---|
| `Billing:AdminAuth:SigningKey` | Nexa-Api | Validates delegation tokens (required for the console) |
| `Billing:AdminAuth:Enabled`, `MaxTokenLifetimeMinutes`, `PermissionCacheSeconds` | Nexa-Api | Defaults `true`, 30, 30 |
| `Billing:Console:UsageWarningRatio`, `UsageWarningScanLimit` | Nexa-Api | "Approaching limits" (0.8, 100 orgs) |
| `Billing:Console:WebhookDeliveryVerified`, `WebhookEndpointApiVersion` | Nexa-Api | Set only after a real verification |
| `Billing:Ai:Deployments[]` | Nexa-Api | Known deployments (defaults to the three above) |
| `BillingApi:SigningKey`, `BillingApi:TokenMinutes` | NexaAdminApi | Issues delegation tokens |
| `VITE_NEXA_API_BASE_URL` | SPA build | Nexa-Api origin in deployed environments (default `/nexa-api`, dev proxy) |
| `NEXA_API_URL` | Vite dev server | Proxy target for `/nexa-api` (default `http://127.0.0.1:5278`) |

Tests:
* Nexa-Api: `dotnet test` (`AdminConsoleTests`). DB integration tests are opt-in with `NEXA_BILLING_IT_CONNECTION`.
* Nexa-Web: `npm test` (vitest), `npm run lint`, `npm run build`.

E2E and browser smoke runs create only records marked `it-console-<run>` and delete only those records.

## 8. Known limitations

* MRR history starts at the first daily snapshot. A snapshot taken while test data exists includes that data.
* Duplicate webhook deliveries are dropped idempotently but not counted.
* Webhook delivery from the Stripe Dashboard endpoint has not been verified in any environment.
* Add-ons for `checkout` and `stripe` agreements are assigned after the subscription becomes active.
* Adaptive Pricing is a Stripe account setting. Its status is unknown to Nexa and must be checked in the Dashboard.
* `leadsphere-discovery` (gpt-5-mini) has no official price loaded yet, so its cost cannot be estimated.
* 11 legacy features without `product_key` and the legacy plans (free / starter / growth / pro, no prices) are read-only
  and excluded from the matrix. Legacy subscriptions are not migrated.
* Every full page reload exchanges a new delegation token, so reloading more than 30 times in 5 minutes per admin hits
  the rate limit (HTTP 429). In-app navigation reuses the cached token.
