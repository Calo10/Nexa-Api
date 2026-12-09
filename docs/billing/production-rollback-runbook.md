# Production rollback runbook (NOT executed)

Prepared in Phase 7 for Phases 9.1 to 9.3.

**Rule:** roll back the least you need, in this order:
1. configuration;
2. publication;
3. products;
4. Nexa;
5. database (never by dropping data).

## 1. Decision table

| Symptom | First action | Then |
|---|---|---|
| Customers blocked unexpectedly (Enforced) | Set the product's `BillingEnforcement__Mode=ObserveOnly` (or a single `BillingEnforcement__Features__{key}=ObserveOnly`), restart | Investigate with the monitoring queries; no deployment needed |
| ObserveOnly logs show wrong decisions | `Mode=Disabled` | Fix the entitlement or catalog; re-enter ObserveOnly |
| Nexa billing unreachable | Products in `Enforced` fail **closed** for new paid resources (`503 BILLING_SERVICE_UNAVAILABLE`); reads continue. If prolonged, switch to `ObserveOnly` | Restore Nexa-Api; the reconcilers retry pending confirmations with the same idempotency keys |
| Wrong public offering (price, add-on) | Unpublish in the console (`is_public=false`) | Prices are immutable: create a new price version; never edit an existing one |
| Stripe webhook failures | Fix the secret or endpoint version; failed events stay in `stripe_webhook_events` | Re-deliver from the Stripe dashboard or with the admin replay; processing is idempotent and re-reads Stripe state |
| Bad Nexa-Api release | Redeploy the previous Nexa-Api build after the products are in `Disabled` or `ObserveOnly` | Webhooks received meanwhile are stored and replayed |
| Bad product release | Redeploy the previous product build (enforcement off first) | Startup DDL is additive; the old code ignores the new tables |
| Bad frontend release | Redeploy the previous SPA | No data impact |

## 2. Procedures

1. **Configuration rollback (minutes).**
   * Change the App Service setting and restart.
   * Confirm in the product log that the effective mode changed and that an entitlement decision is logged as `observe`.
2. **Publication rollback.**
   * Admin console → catalog → plan or add-on → unpublish.
   * Existing subscriptions and purchased grants keep working; only new purchases stop.
   * Never delete a plan or price that has subscriptions.
3. **Application rollback.**
   * Redeploy the previous artifact (slot swap back).
   * Order: frontends → product APIs and functions → Nexa-Web → Nexa-Api.
   * Products must never call a Nexa endpoint that no longer exists, so roll enforcement back first.
4. **Database.**
   * The scripts are additive. Rolling back code does not require dropping objects. Do **not** drop billing tables that hold Stripe-linked data.
   * Catalog seed scripts 007–012 have a rollback note in their header for dev; in production, unpublish instead of deleting.
   * **Script 012 (AI Boost 5M $29).** Same rule as 011: price versions are immutable and purchases keep the price they were bought at. To return to $25, add a new version at $25 (or reopen the closed one only if no grant or checkout references the $29 row). Nothing is published, so no customer saw the price.
   * **Script 011 (AI Boost v3).** Price versions are immutable and purchases keep the price they were bought at. To go back to the v2 prices, add a new version with the old amounts (or reopen v2 only if no grant or checkout references v3). Never delete a price that a `credit_grants` or checkout row references.
   * Restoring a backup is the last resort, and it needs owner approval: it loses Stripe-synchronized state. After any restore, replay webhooks from Stripe for the gap.

## 3. Stripe during a rollback

* Subscriptions created by the new code keep billing during an application rollback.
* To stop charging, cancel or pause the specific subscriptions explicitly in Stripe, with owner approval.
* Purchased credit packs are paid. Revoking them requires a refund, which revokes the grant through `charge.refunded`.
* Do not delete live products or prices; archive them (`active=false`).
* Portal: switch `PortalConfigurationId` back to the previous restricted configuration. Never fall back to the default configuration (it allows plan switching).

## 4. Rollback verification

* `scripts/billing/ops/observe-only-monitoring.sql`:
  * no new failed webhooks;
  * no stuck reservations older than the TTL;
  * no usage without a subscription for real organizations.
* Customer-facing:
  * existing customers can sign in and use the product;
  * billing pages load;
  * no duplicate invoice in Stripe for the incident window.
* Record the incident, the configuration values changed (names only) and the timeline in the manifest change log.

## 5. Phase 9.1.B development configuration changes and how to undo them

All changes were made in **development** only. None is a feature rollback; they are configuration. To undo a change, remove or restore the named setting and restart the app.

| App | Setting (name only) | Purpose | Undo |
|---|---|---|---|
| `nexa-api-dev` | Stripe webhook secret, admin signing key, service clients, redirect URLs, `APPLICATIONINSIGHTS_CONNECTION_STRING`, `ApplicationInsightsAgent_EXTENSION_VERSION` | dev billing and telemetry | delete the setting; the old webhook endpoint is disabled, not deleted, in Stripe and can be re-enabled |
| `leadsphere-api-dev` | `AI__AzureOpenAI__Endpoint`, `AI__AzureOpenAI__Deployment`, `BillingMetering__Deployments__whatsapp-bot`, `APPLICATIONINSIGHTS_CONNECTION_STRING`, `ApplicationInsightsAgent_EXTENSION_VERSION`, `NexaBilling__*` | validate-config fix, telemetry, billing client | previous deployment value was `gpt-4o-mini` and the endpoint a placeholder (not a working configuration) |
| `nexthire-api-dev` | `APPLICATIONINSIGHTS_CONNECTION_STRING`, `ApplicationInsightsAgent_EXTENSION_VERSION` | telemetry | delete the settings |
| `nexa-documents-function-dev` | `NexaBilling__*`, `DocumentBilling__Mode=Disabled`, `APPLICATIONINSIGHTS_CONNECTION_STRING` | billing client, telemetry | the previous telemetry connection string pointed to a component that is not in the subscription; it was saved locally (not in the repository) |
| `leadsphere-prospecting-function-dev` | `NexaBilling__*`, `BillingEnforcement__Mode=Disabled` | billing client | delete the settings |

Temporary rollout-mode changes (`BillingEnforcement__Mode` on the product APIs and `Enforced` on the functions during tests) are always restored to unset or `Disabled`; verify with `az webapp config appsettings list` after every acceptance run. The temporary publication window used for browser purchases (`b91_publish.py publish|restore`) records the exact prior flags and restores them.
