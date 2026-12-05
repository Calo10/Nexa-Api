# Billing operations

## 1. Database

Apply in order (both scripts are additive and idempotent; re-running them changes nothing):

1. `Nexa-Web/server/sql/002-product-subscriptions.sql` (prerequisite: `product_subscriptions`, `plans.product_key`)
2. `scripts/billing/001-billing-schema.sql`
3. `scripts/billing/002-billing-seed-nexthire.sql`

They were applied to **NexaCoreDB-dev** only. Production has not been touched.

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
2. **Webhook endpoint**: create it pointing to `https://<api>/v1/integrations/stripe/webhook` **with API version `2025-12-15.clover`**
   (the version pinned by Stripe.net 50.1.0) and the events listed in [api.md](api.md). Put its signing secret in `Billing:Stripe:WebhookSecret`.
   The test account's default API version is `2018-02-06`; subscriptions and invoices are re-fetched with the SDK version anyway, but other
   payloads are read from the event.
3. **Customer Portal**: configure it in the dashboard (allow payment method updates, invoices, cancellation at period end; disable plan
   switching in the portal so plan changes go through Nexa's upgrade/downgrade rules) and set `PortalConfigurationId` if not the default.
4. **AI pricing**: add official prices for every model in use (`POST v1/admin/billing/ai/model-pricing`).

## 4. Runbook

| Situation | Action |
|---|---|
| Webhook failed | `GET v1/admin/billing/webhooks/events?status=failed` → fix → `POST …/webhooks/events/{evt}/replay`. Failed events are also retried automatically (exponential backoff, 8 attempts). |
| Customer says the plan is wrong | `GET v1/admin/billing/orgs/{org}` (subscription + Stripe ids + events). Replaying the latest `customer.subscription.updated` re-syncs from Stripe. |
| Counters look wrong | `POST …/usage/reconcile` (report) → `?fix=true`. |
| Goodwill credits | `POST …/credits` with `Idempotency-Key` and a reason. |
| Pilot / negotiated deal | `manual-plan` or `custom-subscriptions`; temporary limits through overrides with `expiresAt`. |
| Fraud / abuse | `POST …/suspend` (blocks everything, overrides included). |

## 5. Observability

* Logs: every request has a correlation id (`X-Correlation-Id`, log scope `CorrelationId`).
* Metrics (Meter `Nexa.Billing`): `billing.usage.reservations{product,feature,outcome}`, `billing.ai.billable_tokens`,
  `billing.ai.estimated_cost`, `billing.credits.granted`, `billing.stripe.webhooks{type,outcome}`, `billing.entitlements.denied`.
  No exporter is configured in this repo yet (no Application Insights / OpenTelemetry package); add one to ship them.
* Audit: administrative changes go to `audit_log` (`metadata.source = "nexa-billing"`, actor) and every domain change to `billing_events`.

## 6. Tests

```bash
dotnet test tests/NexaApi.Tests                     # unit tests (domain, security)
NEXA_BILLING_IT_CONNECTION="<dev connection string>" dotnet test tests/NexaApi.Tests   # + ledger integration tests (dev DB only)
```
