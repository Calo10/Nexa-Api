# Billing API

Errors always have the shape `{ "error": { "code", "message", "details" }, "correlationId" }`. Every response carries `X-Correlation-Id`
(send your own to correlate logs). Mutations that may be retried take an `Idempotency-Key` header.

## Public — no auth (rate limit 120/min per IP)

| Method | Route | |
|---|---|---|
| GET | `v1/billing/products` | Active products |
| GET | `v1/billing/products/{product}` | Public plans with current prices (`purchasable` = synced to Stripe), advertised entitlements (rollout available/beta, customer-visible) and public add-ons |

## Organization — Nexa JWT (`org_id` from the token; 300/min per org)

Reads are open to every member. Purchases, changes, cancellation, invoices and the portal need an org role in `Billing:BillingAdminRoles` (owner, admin).

| Method | Route | |
|---|---|---|
| GET | `v1/billing/org/subscriptions` | All product subscriptions of the org |
| GET | `v1/billing/org/products/{p}/subscription` | One subscription (with pending change) |
| GET | `v1/billing/org/products/{p}/entitlements` | Effective entitlements (customer-visible only) |
| GET | `v1/billing/org/products/{p}/usage` | Current period usage, AI credit balance, 6 periods of history |
| GET | `v1/billing/org/products/{p}/ai/usage` | AI tokens of the period (shared pool) + `budgetBlocked`; never provider costs, models or the internal budget |
| GET | `v1/billing/org/products/{p}/addons` | Active recurring add-ons of the subscription (code, name, quantity) |
| POST | `v1/billing/org/products/{p}/subscription/addons/{code}/preview` | Billing role. `{quantity}` → unit price, interval, `amountDueNowMinor` (proration), lines, effective. Changes nothing |
| GET | `v1/billing/org/products/{p}/agreement` | Billing role. Customer view of the negotiated agreement (line items, discounts, promotional/standard totals, scheduled price changes, negotiated entitlements). 404 `no_agreement`. No internal notes, authors, audit or Stripe ids |
| GET | `v1/billing/org/products/{p}/credits` | Credit grants |
| GET | `v1/billing/org/invoices` | Invoices (billing role) |
| POST | `v1/billing/org/products/{p}/checkout/subscription` | `{planKey, interval, successUrl?, cancelUrl?}` → Stripe Checkout URL |
| POST | `v1/billing/org/products/{p}/checkout/addon` | `{addonCode, quantity, successUrl?, cancelUrl?}` → Stripe Checkout URL |
| POST | `v1/billing/org/portal-session` | `{returnUrl?}` → Stripe Customer Portal URL |
| POST | `v1/billing/org/products/{p}/subscription/change/preview` | `{planKey, interval}` → kind, when, amount due now |
| POST | `v1/billing/org/products/{p}/subscription/change` | Same body + `Idempotency-Key`. Upgrade = immediate after payment; downgrade = period end |
| DELETE | `v1/billing/org/products/{p}/subscription/pending-change` | Cancel a scheduled downgrade |
| POST | `v1/billing/org/products/{p}/subscription/cancel` | Cancel at period end |
| POST | `v1/billing/org/products/{p}/subscription/reactivate` | Undo a pending cancellation |
| PUT | `v1/billing/org/products/{p}/subscription/addons/{code}` | `{quantity, reason?}` + `Idempotency-Key`. Sets a **recurring** add-on quantity (0 removes it) on the Stripe subscription, prorated. Published add-ons only (an unpublished one returns `404`). The add-on price interval must match the plan (`409 addon_interval_not_supported`). Not allowed while a downgrade is pending (`409 pending_plan_change`). |

Redirect URLs must belong to `Billing:AllowedRedirectOrigins`.

## Internal — service key with scope `billing.internal` (6000/min per client)

Header `X-Nexa-Service-Key`. A client can be restricted to products (`ServiceAuth:Clients[].Products`).
Base: `v1/internal/billing/orgs/{orgId}/products/{product}`.

| Method | Route | |
|---|---|---|
| GET | `/entitlements[?fresh=true]` | All effective entitlements incl. internal ones and source; each feature carries `customerVisible` so products can filter what they show customers |
| GET | `/entitlements/{feature}/check?quantity=1&current=N` | Advisory decision `{allowed, reason, limit, current, remaining}` |
| POST | `/usage/reservations` | `{featureKey, quantity, ttlSeconds?}` + `Idempotency-Key` → reservation or `402 limit_exceeded / insufficient_balance / access_restricted / no_access` |
| POST | `/usage/reservations/{id}/commit` | `{actualQuantity}` (idempotent) |
| POST | `/usage/reservations/{id}/release` | Release unused reservation |
| POST | `/usage/events` | Usage that already happened `{featureKey, quantity, source?, occurredAt?}` + `Idempotency-Key` |
| PUT | `/capacity/{feature}` | `{quantity, reportedAt?, source?}` current quantity of a capacity feature |
| POST | `/ai/reserve` | `{provider, model, deployment?, estimatedInputTokens, estimatedOutputTokens, operation, agentId?, ttlSeconds?}` + `Idempotency-Key` |
| POST | `/ai/usage` | `{reservationId?, provider, model, inputTokens, outputTokens, cachedInputTokens, reasoningTokens?, operation, rawUsage?, occurredAt?}` + `Idempotency-Key` |
| GET | `/credits` | Credit balance and active grants |

Denial reasons: `unknown_feature`, `no_access`, `access_suspended`, `access_restricted`, `feature_disabled`, `feature_not_included`,
`limit_exceeded`, `insufficient_balance`, `ai_budget_exceeded`, `model_pricing_missing` (422).

### Recommended product flow (AI)

```
POST /ai/reserve  (estimate)         → 200 {reservation.id} | 402 → show "upgrade / buy AI Boost"
call the model
POST /ai/usage {reservationId, actual tokens}   (same Idempotency-Key on retries)
on failure before the call: POST /usage/reservations/{id}/release
```

## Admin — service key with scope `billing.admin` (600/min per client)

Pass the human operator in `X-Nexa-Actor` (recorded in `audit_log` and `billing_events`). Base: `v1/admin/billing`.

| Method | Route | |
|---|---|---|
| GET | `/catalog[?product=]` | Products, all plans (incl. private), price versions, entitlements, add-ons |
| GET | `/products/{p}/features` | Feature catalog |
| PATCH | `/features/{fullKey}` | `{rolloutStatus?, isCustomerVisible?, displayName?}` |
| POST | `/plans` | Create plan `{productCode, key, name, tierRank, trialDays, isPublic, entitlements}` |
| PATCH | `/plans/{key}` | Update plan metadata / visibility |
| PUT | `/plans/{key}/entitlements` | Replace plan entitlements (validated against feature types) |
| POST | `/plans/{key}/prices` | New immutable price version `{interval, currency, amountMinor, isPublic}` |
| POST | `/catalog/sync?product=&dryRun=true` | Push plans / add-ons to Stripe (dry run by default) |
| GET | `/orgs/{org}` | Billing overview (customer, subscriptions, overrides, invoices, events) |
| GET | `/orgs/{org}/products/{p}/entitlements` | Effective entitlements with sources |
| PUT / DELETE | `/orgs/{org}/products/{p}/overrides/{feature}` | `{value, effectiveFrom?, expiresAt?, reason}` |
| POST | `/orgs/{org}/products/{p}/suspend` · `/unsuspend` | Administrative suspension `{reason}` |
| PUT | `/orgs/{org}/products/{p}/addons/{code}` | `{quantity, reason?}` + `Idempotency-Key`. Same as the org endpoint, but unpublished add-ons are allowed, and orgs without Stripe get a manual add-on. |
| POST | `/orgs/{org}/products/{p}/manual-plan` | Assign a plan without Stripe `{planKey, interval, status, contractStartsAt?, contractEndsAt?, reason}` |
| POST | `/orgs/{org}/custom-subscriptions` | Private commercial agreement (manual or Stripe-invoiced) |
| GET / POST | `/orgs/{org}/products/{p}/credits` | Grants + ledger / administrative grant (`Idempotency-Key`) |
| POST | `/orgs/{org}/products/{p}/usage/adjust` | Audited counter correction `{featureKey, delta, reason}` |
| POST | `/orgs/{org}/products/{p}/usage/reconcile[?fix=true]` | Counter vs ledger reconciliation |
| GET | `/orgs/{org}/events` | Billing event log |
| GET / POST | `/ai/model-pricing` | Model pricing versions (official provider prices only) |
| GET | `/webhooks/events?status=&type=` | Stored Stripe events |
| POST | `/webhooks/events/{evt}/replay` | Re-process a stored event |
| POST | `/maintenance/run` | Run the maintenance cycle now |

## Stripe webhook

`POST v1/integrations/stripe/webhook` — signature verified on the raw body (`Stripe-Signature`). Handled events:
`checkout.session.completed|async_payment_succeeded|async_payment_failed|expired`,
`customer.subscription.created|updated|deleted|paused|resumed|pending_update_applied|pending_update_expired|trial_will_end`,
`subscription_schedule.updated|released|completed|canceled`,
`invoice.created|finalized|updated|paid|payment_succeeded|payment_failed|voided|marked_uncollectible`,
`charge.refunded`, `charge.dispute.created|updated|closed`, `customer.updated`. Other types are stored as `ignored`.
