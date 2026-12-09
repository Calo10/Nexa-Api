# ObserveOnly monitoring plan (Phase 9.2; NOT started)

**Purpose:** run every product with `BillingEnforcement__Mode=ObserveOnly` in production long enough to prove that `Enforced` would block only what it should, and that metering, costs and Stripe state are right.
* In ObserveOnly the products evaluate every entitlement, log the decision and meter usage, but never block.
* **Duration:** at least **14 days, and 14 days alone is not enough.** Exit only when every criterion in §4 holds over the last 7 consecutive days, **and** at least one full monthly billing cycle has renewed (renewal invoice, allowance reset, credit expiry) for real or pilot customers.

## 1. Data sources (only what exists)

No dashboard was created in Phase 7. These are the sources that exist today:

| Source | What it gives |
|---|---|
| NexaCoreDB tables (`usage_events`, `ai_usage_events`, `provider_usage_events`, `usage_reservations`, `stripe_webhook_events`, `product_subscriptions`, `capacity_snapshots`, `ai_cost_counters`, `billing_events`) | Ground truth, queried with **`scripts/billing/ops/observe-only-monitoring.sql`** (read-only, aggregated per org and product; validated against NexaCoreDB-dev in Phase 7) |
| Nexa admin console | Overview, approaching-limits list, organizations, webhooks, AI usage and costs, revenue (`admin-console.md`) |
| Product operator endpoints | NextHire and LeadSphere local `unresolved` / `pending_*` metering records; Document `BillingUsageRecords` |
| .NET meters (`System.Diagnostics.Metrics`) | Nexa-Api `billing.*` counters (webhooks, entitlements denied, reservations, reconciliation discrepancies, AI tokens and estimated cost, payments failed). Client `nexa.billing.*` counters in every product (enforcement decisions, client failures and retries, cache, confirmation failures, reconciliation diffs) |
| Application logs | Each would-be denial is logged as a warning: `Billing would deny {Feature}: {Code} ({Reason}) [ObserveOnly], correlation {CorrelationId}` (NextHire and LeadSphere `BillingGuard`); no personal data |

**Gap:** the meters are emitted, but no exporter (Application Insights or OpenTelemetry) is wired in the billing branches.
* Until an exporter is configured, monitoring relies on the SQL script, the console and the logs.
* Wiring an exporter is a Phase 9.1 task. It must not be assumed to exist.

## 2. Daily review (owner: billing operator)

Run `observe-only-monitoring.sql` with `@days = 1`, plus a weekly run with `@days = 7`.

| # | Signal | Query | Alert condition |
|---|---|---|---|
| M1 | Actual usage per org / product / feature | M1 | Usage for a product the org has no subscription for (also M7) |
| M2 | AI tokens and estimated provider cost per org / product / model | M2 | Cost per org above the plan's AI budget trajectory; LeadSphere research share above the model assumption (`leadsphere-profitability.md` §12) |
| M3 | Missing AI model price | M3 | Any row |
| M4 | External provider calls, missing prices, cost over budget | M4 | Any `without_price` > 0; `over_budget_usd` growing |
| M5 | Unresolved reservations (Nexa) and provider reservations | M5 | Any row older than the TTL after the maintenance job has run |
| M6 | Webhook processing | M6 | Any `failed`, or `received` / `processing` older than 15 minutes |
| M7 | Missing subscription mappings | M7 | Stripe-billed rows without a Stripe id; usage without any subscription |
| M8 | Capacity above the plan limit | M8 | Each org counted here would be blocked in Enforced: review before Enforced |
| M9 | Payment failures, restricted subscriptions | M9 | Any new `past_due` / `unpaid`; check the dunning e-mail and grace |
| M10 | AI budget pressure | M10 | Orgs above 80 % of the internal AI budget (the advertised allowance must still be deliverable) |
| P1 | Product local metering | operator endpoints | Any `unresolved` record older than 24 h |
| P2 | Would-be denials | logs: `Billing would deny … [ObserveOnly]` and the `nexa.billing.enforcement.decisions` counter | Each denial is either a legitimate limit or a catalog / mapping bug; classify all of them |
| P3 | Duplicate charges | M1 per `idempotency_key` / Stripe invoices per subscription per period | Any duplicate |

Each finding gets a line in the ObserveOnly log, with date, signal, organization id (no names), cause and action.

## 3. Weekly review (owner + engineering)

* Profitability:
  * actual cost per plan versus the model (`leadsphere-profitability.md` §12, `ai-pricing-and-profitability.md`);
  * research versus chat token share;
  * pretest count per organization: the residual risk found in Phase 7.
* Would-be denials by feature: are the limits right?
* Organizations without a subscription, trial or agreement: internal or test only (no active customers; migration is not required).

## 4. Exit criteria to move to Enforced (Phase 9.3)

All of these must hold over the last 7 consecutive days:

- [ ] 0 failed webhooks; 0 webhooks stuck over 15 minutes.
- [ ] 0 AI or provider usage without a price.
- [ ] 0 reservations stuck beyond TTL after maintenance; 0 product `unresolved` records older than 24 h.
- [ ] 0 duplicate charges or grants.
- [ ] Every would-be denial reviewed and classified as legitimate. No denial for an organization that has a valid subscription or agreement.
- [ ] No organization that uses a product is left without a subscription, trial, agreement or explicit internal exemption (internal/test organizations only; no customer migration).
- [ ] At least one renewal cycle observed: allowance reset, renewal invoice paid, expired credits not consumable.
- [ ] Measured margins at or above the thresholds (monthly 75 %, annual 70 %, add-ons 60 %) for every plan with customers, or an owner decision recorded.
- [ ] A metrics exporter is configured, or the owner accepts SQL-based monitoring.
- [ ] Rollback rehearsed: `Enforced` → `ObserveOnly` switch tested in QA.
- [ ] Owner authorization for Phase 9.3 recorded.

## 5. Moving to Enforced

* Move per product, and per feature when useful (`BillingEnforcement__Features__{key}`).
* Start with the features with the lowest risk (paid AI, purchases), then capacity limits.
* Keep watching M1–M10 daily for 14 days after Enforced.

## 6. Phase 7.1 additions to the daily review

| Check | Where | Expected |
|---|---|---|
| Search accounting: reserved vs confirmed vs released searches per organization (`usage_reservations`, kind `search`), plus searches whose job was deleted | NexaCoreDB | Released only for jobs that never started or failed without results. A deleted search whose job started is confirmed (never refunded) |
| Configuration checks per organization (`ai_usage_events`, source `search.config_validation`) | NexaCoreDB | Below the quota (30/hour); no search units consumed by this source |
| Transient SQL retries in NexaAdminApi | NexaAdminApi log, `Transient database failure … retry n/m` | Occasional; repeated exhaustion (`Database read failed after n attempts`) is an incident |
| Stripe webhook events | `stripe_webhook_events`: status `failed` or `pending` older than 5 minutes | None. `ignored` is normal (event types Nexa does not act on) |
| Webhook API version | `stripe_webhook_events.api_version` | Matches the endpoint's pinned version in production (the dev CLI forwards the account default, `2018-02-06`, and Nexa still processes it by re-reading Stripe state) |
