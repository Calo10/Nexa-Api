# Billing operations

## 1. Database

Apply in order (both scripts are additive and idempotent; re-running them changes nothing):

1. `Nexa-Web/server/sql/002-product-subscriptions.sql` (prerequisite: `product_subscriptions`, `plans.product_key`)
2. `scripts/billing/001-billing-schema.sql`
3. `scripts/billing/002-billing-seed-nexthire.sql`
4. `scripts/billing/003-billing-complete-nexthire-entitlements.sql`: the complete approved matrix (97 features), the six unpublished recurring add-ons, and rollout `available` for the 34 verified features. It only adds or updates rows of the three new NextHire plans and never touches legacy plans.
5. `scripts/billing/004-billing-ai-model-pricing-azure.sql`: verified Azure OpenAI prices (gpt-4o-mini, gpt-4.1-mini). It inserts a version only when it is missing.

They were applied to **NexaCoreDB-dev** only, and re-applied to confirm they are idempotent. Production has not been touched.

## 2. Configuration

Secrets come from environment variables / Key Vault (`Billing__Stripe__SecretKey`, …), never from source control.

```jsonc
"Billing": {
  "GracePeriodDays": 7, "PurchasedCreditValidityMonths": 12,
  "ReservationTtlMinutes": 15, "MaxReservationTtlMinutes": 120, "EntitlementCacheSeconds": 60,
  "AllowedRedirectOrigins": ["https://app.nexthire.io"],
  "BillingAdminRoles": ["owner", "admin"],
  "Stripe": {
    "SecretKey": "",            // falls back to Stripe:SecretKey
    "WebhookSecret": "",        // secret of the v1/integrations/stripe/webhook endpoint (falls back to Stripe:WebhookSecret)
    "CheckoutSuccessUrl": "", "CheckoutCancelUrl": "", "PortalReturnUrl": "", "PortalConfigurationId": "",
    "UpgradeProrationBehavior": "always_invoice",
    "AllowLiveMode": false      // must be set to true explicitly before using a live key
  },
  "Ai": { "RequireModelPricing": true, "InputTokensIncludeCached": true },
  "Maintenance": { "Enabled": true, "IntervalSeconds": 60 }
},
"ServiceAuth": {
  "Clients": [
    { "Id": "nexthire-api", "KeySha256": "<sha256 hex>", "Scopes": ["billing.internal"], "Products": ["nexthire"] },
    { "Id": "nexa-console", "KeySha256": "<sha256 hex>", "Scopes": ["billing.admin"], "Products": [] }
  ]
}
```

Generate a service key and its hash:

```bash
KEY=$(openssl rand -base64 32 | tr -d '=+/'); echo "key: $KEY"; printf %s "$KEY" | shasum -a 256
```

Give the key to the client (its own secret store) and put only the hash in Nexa-Api configuration. Rotate by adding a second client entry,
switching the client, then removing the old entry.

## 3. Stripe setup (test first)

1. **Catalog**: `POST v1/admin/billing/catalog/sync?product=nexthire` (dry run) → review → `&dryRun=false`. Products/prices are created with
   lookup keys and linked locally; re-running only reports `already_linked`. Price changes = new local price version + sync.
2. **Webhook endpoint** (full checklist and validation steps in [stripe-setup-checklist.md](stripe-setup-checklist.md)): create it pointing to `https://<api>/v1/integrations/stripe/webhook` **with API version `2025-12-15.clover`**
   (the version pinned by Stripe.net 50.1.0) and the events listed in [api.md](api.md). Put its signing secret in `Billing:Stripe:WebhookSecret`.
   The test account's default API version is `2018-02-06`. Subscriptions, invoices, checkout sessions, charges and disputes are re-fetched
   with the SDK version, so a misconfigured endpoint still processes correctly. Validated with real 2018-02-06 events.
3. **Customer Portal**: configure it in the dashboard (allow payment method updates, invoices, cancellation at period end; disable plan
   switching in the portal so plan changes go through Nexa's upgrade/downgrade rules) and set `PortalConfigurationId` if not the default.
4. **AI pricing**: script 004 seeds the verified prices. Add any other model with `POST v1/admin/billing/ai/model-pricing`, using official prices only.
   See [ai-pricing-and-profitability.md](ai-pricing-and-profitability.md).

## 4. Runbook

| Situation | Action |
|---|---|
| Webhook failed | `GET v1/admin/billing/webhooks/events?status=failed` → fix → `POST …/webhooks/events/{evt}/replay`. Failed events are also retried automatically (exponential backoff, 8 attempts). |
| Customer says the plan is wrong | `GET v1/admin/billing/orgs/{org}` (subscription + Stripe ids + events). Replaying the latest `customer.subscription.updated` re-syncs from Stripe. |
| Counters look wrong | `POST …/usage/reconcile` (report) → `?fix=true`. |
| Goodwill credits | `POST …/credits` with `Idempotency-Key` and a reason. |
| Pilot / negotiated deal | `manual-plan` or `custom-subscriptions`; temporary limits through overrides with `expiresAt`. |
| Fraud / abuse | `POST …/suspend` (blocks everything, overrides included). |
| Assign a recurring add-on (unpublished) | `PUT v1/admin/billing/orgs/{org}/products/nexthire/addons/{code}` with `{"quantity":N,"reason":"…"}` and an `Idempotency-Key`. With a Stripe subscription it becomes a subscription item (prorated); without one it is a manual add-on. `quantity: 0` removes it, and data is never deleted. |

## 5. Observability

* Logs: every request has a correlation id (`X-Correlation-Id`, log scope `CorrelationId`).
* Metrics (Meter `Nexa.Billing`):
  * `billing.usage.reservations{product,feature,outcome}`
  * `billing.entitlements.denied`
  * `billing.ai.billable_tokens`, `billing.ai.estimated_cost`
  * `billing.credits.granted`, `billing.credits.purchases`
  * `billing.stripe.webhooks{type,outcome}`
  * `billing.subscriptions.activated{product,source}`, `billing.checkout.completed{kind}`, `billing.payments.failed`
  * `billing.usage.reconciliation_discrepancies{product,feature}`
* Traces (ActivitySource `Nexa.Billing`): `billing.webhook.process` (one per Stripe event), `billing.usage.reserve`, `billing.ai.reserve`.
  Tags: product, feature, event type and id. Never secrets or payloads.
* Warning logs: failed payments (org, invoice, attempt), webhook failures, reconciliation discrepancies.
* **No exporter is configured.** Nexa-Api has no Application Insights or OpenTelemetry package, and there is no Application Insights
  resource for nexa-api in the NEXA subscription. The only existing ones are for functions, leadsphere-prospecting and creativeone-us.
  No dependency was added. To ship metrics and traces:
  1. Create an Application Insights resource (workspace-based).
  2. Add `Azure.Monitor.OpenTelemetry.AspNetCore`.
  3. Call `builder.Services.AddOpenTelemetry().UseAzureMonitor().WithMetrics(m => m.AddMeter("Nexa.Billing")).WithTracing(t => t.AddSource("Nexa.Billing"));`
  4. Set `APPLICATIONINSIGHTS_CONNECTION_STRING` as an app setting. It is not a secret in code, but keep it out of the repo.
  Suggested alerts: `billing.stripe.webhooks{outcome=failed}` > 0 over 15 minutes, `billing.payments.failed` spikes, any `reconciliation_discrepancies`.
* Audit: administrative changes go to `audit_log` (`metadata.source = "nexa-billing"`, actor) and every domain change to `billing_events`.

## 6. Dependencies

`System.Security.Cryptography.Pkcs` is pinned to **9.0.21** in `NexaApi.csproj`. It reached the build transitively through `Microsoft.Data.SqlClient` 6.1.3 → 9.0.4, which is vulnerable: GHSA-846f-f764-76mx (high) and GHSA-2fmv-rv2c-59x7 (moderate).
- `dotnet list package --vulnerable --include-transitive` reports nothing.
- Remove the pin once `Microsoft.Data.SqlClient` references a patched version itself.

## 7. Test data and cleanup

**Investigation (2026-12-05):** the dev database (NexaCoreDB-dev) had 0 organizations and 0 users after the cleanup run during Phase 1.
- Those were removed on purpose: the owner explicitly asked to wipe dev (*"necesito que toda la base de develop borres todas las organizaciones, usuarios…"*) at 05:26Z, and 4 orgs and 6 users were deleted.
- Billing QA work started later. Its 5 QA orgs were created between 06:53Z and 06:58Z, and before the Phase 1 cleanup they were the **only** organizations in the database.
- The 5 users the old cleanup deleted all matched the QA email patterns.
- **No pre-existing data was lost by the QA cleanup.** No restoration was attempted, and none is needed.

The old cleanup selected data by name and email patterns. That is fragile, so it was replaced by **ownership markers**:
- Every integration test org gets slug `it-billing-{runId}-{orgId}` (`tests/NexaApi.Tests/Billing/BillingTestData.cs`).
- Cleanup deletes **by id**, only the rows the run created, and refuses any org whose slug is not its own marker.
- `Cleanup_only_touches_records_owned_by_the_test_run` checks that a non-owned org survives.
- Never truncate or globally delete `organizations`, `users` or subscription tables.

## 8. Tests

```bash
dotnet test tests/NexaApi.Tests                     # unit tests (domain, security)
NEXA_BILLING_IT_CONNECTION="<dev connection string>" dotnet test tests/NexaApi.Tests   # + ledger integration tests (dev DB only)
```
