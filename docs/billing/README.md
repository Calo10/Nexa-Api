# NexaCore billing & subscriptions

Centralized billing for every Nexa product (NextHire first, LeadSphere / SocialMind later). Products never talk to
Stripe: they ask Nexa-Api what an organization may do (entitlements) and report what it consumed (usage).

```
                 ┌──────────── Nexa-Api (this repo) ─────────────┐
 Customer UI ──► │ v1/billing/products        public catalog      │
 (JWT)       ──► │ v1/billing/org/...         org billing         │──► Stripe (Checkout, Portal,
 Products    ──► │ v1/internal/billing/...    entitlements/usage  │     Subscriptions, Schedules)
 (service key)   │ v1/admin/billing/...       CreativeOne admin   │◄── Stripe webhooks
 Console     ──► │ v1/integrations/stripe/webhook                 │    (v1/integrations/stripe/webhook)
 (service key)   └───────────────────── NexaCoreDB ───────────────┘
```

Code lives in `Billing/` (namespaces `NexaApi.Billing.*`), registered with `builder.Services.AddNexaBilling(...)`.
The legacy `v1/billing/subscription|checkout|cancel|webhooks/stripe` endpoints and the `subscriptions` table are untouched.

| Folder | Content |
|---|---|
| `Billing/Domain` | Pure rules: access policy, entitlement resolution, usage periods, token normalization, plan-change classification. Fully unit-tested. |
| `Billing/Data` | Dapper repositories (catalog, per-org billing state). |
| `Billing/Services` | Entitlements (+cache), atomic usage ledger, usage/AI/credit services, account (checkout/portal/changes), admin, maintenance worker, metrics. |
| `Billing/Stripe` | Stripe gateway (single place for outbound calls), subscription sync, webhook store + processor, catalog sync. |
| `Billing/Auth` | Service-key authentication, correlation ids, error mapping. |
| `Billing/Controllers` | Public, org, internal, admin and webhook endpoints. |
| `scripts/billing` | `001-billing-schema.sql` (additive, idempotent), `002-billing-seed-nexthire.sql` (catalog seed, idempotent). |
| `tests/NexaApi.Tests` | xUnit: domain unit tests + opt-in DB integration tests for the ledger. |

Other documents: [Admin console](admin-console.md) · [Negotiated Enterprise agreements](negotiated-agreements.md) · [Integration manifest](integration-manifest.md) · [API](api.md) · [Operations](operations.md) · [Pending decisions](pending-decisions.md) · [Commercial matrix](commercial-matrix.md) · [NextHire feature availability](nexthire-feature-availability.md) · [AI pricing and profitability](ai-pricing-and-profitability.md) · [Stripe setup checklist](stripe-setup-checklist.md) · [Legacy migration](legacy-migration.md).

## Data model

All money is integer minor units (`BIGINT`), tokens are `BIGINT`, provider costs are `DECIMAL(19,8)`, timestamps UTC.

| Table | Purpose |
|---|---|
| `products` | Product catalog (`nexthire`, `leadsphere`, `socialmind`). |
| `features` (extended) | Feature catalog: `value_type` (boolean / capacity / consumption / budget), unit, reset period, `rollout_status` (available / beta / planned / disabled), customer visibility. Keys are stored with the product prefix (`nexthire.ai.tokens.monthly`); APIs use the short key. |
| `plans` (extended) | Plans per product with `tier_rank`, `is_public`, custom private plans (`is_custom`, `custom_org_id`). |
| `plan_prices` | **Immutable, versioned** prices per plan / interval / currency with Stripe price id and lookup key (`nexthire_professional_month_usd_v1`). A new version closes the previous one for new sales; existing subscriptions keep their version (grandfathering). |
| `plan_features` | Plan entitlements (`{"enabled":true}` / `{"limit":n}`, `-1` = unlimited). |
| `org_feature_overrides` (extended) | Per-org overrides with effective window, reason and author. |
| `product_subscriptions` (extended) | One row per org and product: plan, price version, normalized status, billing mode (`stripe` / `manual`), Stripe ids, periods, past-due start, suspension, pending downgrade, contract window, usage anchor. |
| `billing_customers` | One Stripe customer per org. |
| `addons`, `addon_prices`, `addon_entitlements`, `subscription_addons` | Add-on catalog (one-time credits like AI Boost, or recurring add-ons that add entitlements). |
| `usage_counters`, `usage_reservations`, `usage_events` | Consumption metering: counters per monthly period (`used`, `reserved`), reservations with TTL, immutable usage ledger. |
| `capacity_snapshots` | Latest quantity reported by the product for capacity features (seats, active jobs, storage…). |
| `credit_grants`, `credit_transactions` | Purchased / granted credits (one grant per purchase, own expiry) and their ledger. |
| `ai_model_pricing`, `ai_usage_events`, `ai_cost_counters` | Versioned model prices and normalization weights, raw AI usage ledger, monthly internal cost budget counters. |
| `stripe_webhook_events`, `billing_events`, `billing_invoices`, `billing_checkout_sessions` | Every Stripe event (dedupe/replay), domain event log, invoice snapshots, checkout tracking. |

Ledger tables (`usage_events`, `ai_usage_events`, `credit_transactions`, `billing_invoices`, `billing_events`,
`stripe_webhook_events`) have no FK to `organizations`, so financial history survives an org deletion.

## Subscription lifecycle

| Stripe status | Nexa status | Access |
|---|---|---|
| trialing / active | trialing / active | Full |
| past_due | past_due | Full during `GracePeriodDays` (7) from the first failed payment, then **Restricted** |
| unpaid / paused | unpaid / paused | Restricted |
| incomplete | incomplete | None (awaiting payment) |
| incomplete_expired / canceled | same | None |
| (manual contract ended) | expired | None |

* **Restricted** keeps existing data readable but denies new paid capacity and consumption.
* **Administrative suspension** (org status ≠ active, or subscription suspended by an admin) always means **None** and cannot be bypassed by overrides.
* **Upgrades** (higher tier, or monthly → annual) apply immediately: Stripe is updated with `proration_behavior=always_invoice` and
  `payment_behavior=pending_if_incomplete`, so the new plan only takes effect once the proration invoice is paid.
* **Downgrades** (lower tier, or annual → monthly) are scheduled at period end with a Stripe Subscription Schedule (`end_behavior=release`);
  `pending_plan_price_id` / `pending_change_at` show it. Manual subscriptions apply them through the maintenance worker.
* **Cancellation** is always at period end (`cancel_at_period_end`) and can be reactivated before it ends.
* Stripe is the source of truth for Stripe-billed subscriptions: webhook handlers **re-fetch** the subscription and apply its current state, so
  out-of-order or duplicated deliveries are harmless. A canceled subscription never overwrites a different live subscription of the same product.

## Entitlement resolution

`plan values → active add-ons (limits add per unit, unlimited wins, booleans OR) → active override (replaces) → access policy → rollout (disabled switches off) → usage`.

Results are cached per org/product for `EntitlementCacheSeconds` (60 s) with explicit invalidation on every billing write;
enforcement paths (reservations, checks) always read fresh data.

## Usage metering

* **Capacity** features (seats, active jobs, storage…): the product owns the resource, reports the current quantity
  (`PUT …/capacity/{feature}`) and asks before creating (`GET …/entitlements/{feature}/check?quantity=1&current=N`).
* **Consumption** features (AI tokens, emails, WhatsApp, executions): `reserve → commit (actual) / release`, or direct usage events.
  Monthly allowances renew **every month from the subscription anchor, also on annual plans**.
* Reservations are atomic in SQL Server (row locks on the period counter, credit grants and cost counter): concurrent requests can never
  exceed allowance + credits + budget (covered by an integration test with 40 parallel reservations).
* Reservations expire after `ReservationTtlMinutes` (max `MaxReservationTtlMinutes`) and are released by the maintenance worker.
* Committing more than reserved is recorded, never lost; whatever cannot be covered is stored as overage for review.
* `POST v1/admin/billing/orgs/{org}/products/{p}/usage/reconcile[?fix=true]` compares counters with the ledger and active reservations.

## AI tokens and cost

* Billable (normalized) tokens = `ceil(uncached_input × w_in + cached_input × w_cached + output × w_out)`; estimated provider cost from
  `ai_model_pricing` (per-million prices). Weights and prices are versioned by `effective_from`, so past events are never re-rated.
* Verified Azure OpenAI prices for gpt-4o-mini and gpt-4.1-mini are seeded by `004`. Products must send the **base model** plus the
  deployment name. With `Billing:Ai:RequireModelPricing=true` (the default), AI reservations for a model without pricing are rejected with
  `422 model_pricing_missing` until an admin adds the provider's official prices.
* A plan without `ai.budget.monthly` has a cost budget of **0**, which blocks cost-bearing AI. Only an explicitly unlimited budget is unlimited.
* Monthly internal cost budget = plan feature `ai.budget.monthly` (USD, not customer-visible). AI reservations must fit both token allowance
  and cost budget. Purchased AI credits carry a budget extension: the add-on's `cost_budget_usd`, or — when not set — the plan's budget per
  token × purchased tokens (e.g. Starter: 10 USD / 5M tokens).
* Consumption order: included monthly allowance first, then purchased credits by earliest expiry.

## Recurring add-ons (unpublished)

| Code | Adds | Monthly USD |
|---|---|---:|
| `extra_recruiter` | +1 recruiter seat | 39 |
| `extra_hiring_managers` | +5 hiring manager seats | 19 |
| `extra_jobs` | +10 active jobs | 49 |
| `extra_storage` | +25 GB storage | 15 |
| `extra_candidates` | +25,000 candidates | 19 |
| `extra_whatsapp_number` | +1 WhatsApp number | 25 |

- Each add-on is a Stripe subscription item on the plan's subscription. Entitlement = plan limit + Σ(units × quantity); unlimited stays unlimited.
- Removing an add-on lowers the limit but **never deletes data**: usage above the limit only blocks new creations.
- A scheduled downgrade carries the add-ons whose interval matches the new price into the new phase.
- They are created with `is_public = 0`: admins can assign them, and customers cannot buy them until they are published.
- See [commercial-matrix.md](commercial-matrix.md).

## AI Boost add-ons (provisional)

`ai_boost_s` 5M / 19 USD · `ai_boost_m` 15M / 49 USD · `ai_boost_l` 50M / 149 USD · `ai_boost_xl` 100M / 249 USD — one-time purchases,
12-month expiry, require `ai.enabled`, flagged `is_provisional`. Refunds revoke the refunded share of the **unused** credits (consumed tokens
cannot be taken back; the shortfall is logged). Disputes freeze the grant; a lost dispute revokes it, a won dispute restores it.

## Custom commercial subscriptions

`POST v1/admin/billing/orgs/{org}/custom-subscriptions` creates a private plan (`is_custom`, visible only to that org) with negotiated
entitlements (optionally based on a public plan) and a private price version, then either:
* `billingMode=manual` — active immediately, invoiced outside Stripe, optional contract window; or
* `billingMode=stripe` — a Stripe subscription with `collection_method=send_invoice` that becomes active through webhooks.
- [Phase 9.1.B administrative security corrections](phase-9.1b-security-corrections.md): policy, F1 to F6, key rotation, corrective PR review.
