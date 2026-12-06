# Stripe setup and validation checklist

These are the manual steps for the operator, in **test mode first**. Do not create live resources until the go-live is approved. Never change the account-wide API version: the webhook endpoint is pinned to its own version instead.

- Stripe.net 50.1.0 pins API version **`2025-12-15.clover`**.
- The Stripe account's default API version is **`2018-02-06`**.

## What has been validated (2026-12-05, test mode)

| Scenario | How | Result |
|---|---|---|
| Checkout (subscription) with a real test card payment | API created the Checkout Session → paid in the hosted page with `4242 4242 4242 4242` (browser automation) → the events Stripe generated were fetched from the Events API and posted to the local webhook | ✅ 16/16. Subscription `active`, checkout `completed`, `checkout.session.completed` processed |
| Renewal | Test clock advanced past the period end | ✅ `subscription_cycle` invoice paid and stored, period advanced |
| Failed payment and recovery | Card `pm_card_chargeCustomerFail` + test clock → `invoice.payment_failed` → open invoice paid with a good card | ✅ `past_due` with full access during the 7-day grace (`past_due_grace_period`), then back to `active` |
| Scheduled downgrade | Professional → Starter through the API → schedule → test clock past the period end | ✅ Applied at period end, pending change cleared. The recurring add-on carried over (bug fixed in this phase) |
| Recurring add-on | Admin added `extra_jobs` ×2 (Stripe subscription item), then removed it | ✅ Limit 30 → 50, then back to the base limit. History kept |
| Events in API format `2018-02-06` | All events above came from the account's default version | ✅ 0 failures: subscriptions, invoices, checkout sessions, charges and disputes are re-fetched with the SDK version |

All in all: 104/104 checks in the test-clock flow and 16/16 in the checkout flow. All test data was removed afterwards (local orgs, Stripe test clocks and customers).

**Not validated (be explicit about it):**
- **Webhook delivery by Stripe to an endpoint.** The Stripe CLI (`stripe listen`) was not available in this environment, and the local API has no public URL. Every event above is a real Stripe event, but it was delivered by a script and signed with the endpoint secret. End-to-end delivery must be checked once the endpoint below exists.
- **Customer Portal.** It is configured in the Dashboard and was not exercised.
- **Live mode.** Nothing was created in live mode.

Observation: Checkout showed the price in **CRC**, because **Adaptive Pricing** is enabled on the account. The customer can switch to USD. Decide whether to keep Adaptive Pricing (*Settings → Payments → Adaptive Pricing*). Revenue and invoices stay in USD.

## 1. Webhook endpoint (test)

1. Go to *Dashboard → Developers → Webhooks → Add endpoint* (test mode).
2. Set the URL to `https://<nexa-api-dev host>/v1/integrations/stripe/webhook`.
3. Set the **API version to `2025-12-15.clover`**. Use the version selector on the endpoint; **do not** change the account default.
4. Select these events:
   - `checkout.session.completed`, `checkout.session.async_payment_succeeded`, `checkout.session.async_payment_failed`, `checkout.session.expired`
   - `customer.subscription.created`, `customer.subscription.updated`, `customer.subscription.deleted`, `customer.subscription.paused`, `customer.subscription.resumed`, `customer.subscription.pending_update_applied`, `customer.subscription.pending_update_expired`, `customer.subscription.trial_will_end`
   - `subscription_schedule.updated`, `subscription_schedule.released`, `subscription_schedule.completed`, `subscription_schedule.canceled`
   - `invoice.created`, `invoice.finalized`, `invoice.updated`, `invoice.paid`, `invoice.payment_succeeded`, `invoice.payment_failed`, `invoice.voided`, `invoice.marked_uncollectible`
   - `charge.refunded`, `charge.dispute.created`, `charge.dispute.updated`, `charge.dispute.closed`
   - `customer.updated`
5. Copy the **signing secret** (`whsec_…`) into the App Service setting `Billing__Stripe__WebhookSecret`, or a Key Vault reference. Never commit it.
6. Verify the endpoint:
   - Click *Send test event* (`customer.updated`). The endpoint must answer `200`.
   - Check `GET v1/admin/billing/webhooks/events?type=customer.updated`.
   - The API log must **not** show `uses API version … the SDK expects …`. If it does, the endpoint's version is wrong.
7. Keep the old legacy endpoint (`v1/billing/webhooks/stripe`) as it is until the legacy migration happens.

## 2. Catalog

1. Run `POST v1/admin/billing/catalog/sync?product=nexthire&dryRun=true` and review the plan.
2. Then run it with `dryRun=false`.
3. A re-run must only report `already_linked`.

## 3. Customer Portal

*Settings → Billing → Customer portal* (test):
- **Enable** updating payment methods, viewing invoices and billing history, and updating the billing address and tax ID.
- **Cancellation:** enable, mode **"At the end of the billing period"**, without a retention coupon unless one is approved.
- **Subscriptions → Switch plans / Update quantities: DISABLE.** Plan changes and add-ons must go through Nexa (`/subscription/change`, `/subscription/addons/{code}`) so the upgrade and downgrade rules and the entitlements are applied.
- **Default return URL:** `https://<app>/billing`.
- **Required:** put the configuration id (`bpc_…`) in `Billing__Stripe__PortalConfigurationId`. Without it Nexa refuses portal sessions (409 `portal_not_configured`, fail closed), because Stripe's account-default portal could offer plan switching outside Nexa's policy.
- To validate, call `POST v1/billing/org/portal-session` as an owner, open the URL, and confirm that no plan switching is offered.

## 4. Repeatable validation with test clocks

| Step | Action | Expected |
|---|---|---|
| Setup | Create a test clock, then a customer with `test_clock` and `metadata[nexa_org_id]`. Attach `pm_card_visa` as the default payment method. Subscribe through Checkout or the API with `metadata[nexa_org_id]` and `metadata[nexa_product]=nexthire`. | `customer.subscription.created` → Nexa subscription `active` |
| Checkout | Open a Checkout Session from `POST v1/billing/org/products/nexthire/checkout/subscription` and pay with `4242 4242 4242 4242`, any future date and any CVC. | `checkout.session.completed` → subscription synced, checkout `completed` |
| Renewal | Advance the clock past `current_period_end`. | `invoice.paid` (billing_reason `subscription_cycle`), period advanced, invoice stored |
| Failed payment | Set `pm_card_chargeCustomerFail` as the default, then advance the clock. | `invoice.payment_failed` → `past_due`, access `full` until the grace ends (7 days), then `restricted` |
| Recovery | Pay the open invoice with a valid card, or have the customer update it in the Portal. | `invoice.paid` → `active` |
| Downgrade | `POST …/subscription/change` to a lower plan. Inspect the schedule (phase 2 = new price + add-ons). Advance past the period end. | Plan changes at the period end; `pendingChange` cleared |
| Add-on | `PUT v1/admin/billing/orgs/{org}/products/nexthire/addons/extra_jobs {"quantity":2}`, then `{"quantity":0}` | Entitlement +20, then back to the base value |
| Cleanup | Delete the test clock, which deletes its customer and subscriptions. | – |

## 5. Production checklist (requires authorization)

- [ ] Create the live products and prices with the catalog sync, with `Billing__Stripe__AllowLiveMode=true` set only in the production configuration.
- [ ] Create the live webhook endpoint with `2025-12-15.clover` and the same events. Store its secret in Key Vault.
- [ ] Configure the live Customer Portal the same way as test.
- [ ] Decide on Adaptive Pricing, Stripe Tax, the statement descriptor and the receipt email settings.
- [ ] Run the scripts on the production database in order: `001` → `002` → `003` → `004`. This needs a separate approval.
- [ ] Send one Stripe test event from the live endpoint and check `GET v1/admin/billing/webhooks/events`.
