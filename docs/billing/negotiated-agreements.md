# Negotiated Enterprise agreements (Phase 2.1)

Custom agreements with several recurring line items, temporary or permanent discounts and scheduled price changes.
The feature works for any Nexa product and organization; nothing is specific to one customer.

## Data model (`scripts/billing/006-custom-agreement-terms.sql`, additive and idempotent)

| Table | Purpose |
|---|---|
| `custom_agreements` | One agreement per organization + product. Billing mode (`checkout`, `stripe` = invoiced, `manual`), interval, currency, status (`draft` → `pending_activation` → `active` → `ended`), activation anchor, Stripe customer / subscription / schedule ids. `idempotency_key` is unique, and `request_hash` detects a reused key with different terms. |
| `custom_agreement_items` | Recurring line items (`base`, `seats`, `addon`, `other`), versioned per `item_key`. Version 1 holds the initial terms; later versions belong to a price change. Each version stores its private Stripe product and price. |
| `custom_agreement_discounts` | `fixed` (amount in minor units) or `percent` (up to 2 decimals). Duration `once`, `repeating` (N billing cycles) or `forever`. Starts with the `first_paid_cycle` or at a `date`. `stripe_coupon_id` is deterministic. `effective_from` / `effective_until` are computed at activation. |
| `custom_agreement_price_changes` | Future pricing changes (`pending` / `scheduled` / `canceled`). `applies_at` is the change date snapped to the first billing cycle that starts on or after the requested date. |

The agreement also creates a **private plan** (`is_custom`, `custom_org_id`). It carries the negotiated entitlements, and its plan price is the base line item. Subscription sync, entitlements and access therefore work exactly as for any plan.

## Commercial entitlements are explicit (line items never grant access)

* Line items are **financial only**. They create Stripe prices and invoices but never grant features or capacity, not even a `seats` item or an item linked to a catalog add-on.
* Access and capacity come only from the agreement's **entitlements** (wizard step *Entitlements*, `entitlements` in the create request). They are stored on the agreement's private plan (`plan_features`) and resolved by the normal entitlement service.
  * The base plan values are copied first; the negotiated values override them.
  * Every key is validated against the product's feature catalog and value type; an unknown key returns an error and nothing is persisted.
* **Example:** a base license plus one paid additional user is billed as 2 line items. The administrator sets the licensed-user capacity feature to `{"limit": 2}` in the same wizard.
  * The wizard step with the line items says that items are financial only and links to the Entitlements step.
  * The review step lists the negotiated values, and warns when extra items are billed but no entitlement is configured.
  * The agreement detail shows the commercial entitlements, marking each as negotiated or inherited from the base plan.
* Enforcement inside LeadSphere and NextHire is out of scope; the products read the resolved entitlements when they adopt central billing.
* **Catalog gap:** in NexaCoreDB-dev, LeadSphere has no capacity feature yet (its catalog only has `leadsphere.enabled`). Its licensed-user feature (for example `leadsphere.users.max`, `capacity`, unit `seats`) must be defined by the product owner before LeadSphere agreements can set a user capacity. The E2E proves the flow with an isolated, marked test feature that it removes afterwards. NextHire already has capacity features such as `nexthire.users.recruiter.max`.

## Commercial rules (`Billing/Agreements/AgreementTerms.cs`, pure and unit-tested)

* **Billing cycles** start at the activation anchor (Stripe `billing_cycle_anchor`) and repeat every month or year, using calendar arithmetic from the anchor.
* **Discount windows:**
  * `once` lasts 1 cycle; `repeating` lasts N cycles; `forever` has no end.
  * A dated discount starts with the first cycle that begins on or after its date. Dates snap to cycle boundaries, so nothing is prorated.
* **Several discounts** apply in their listed order, each on the amount left by the previous ones.
  * A fixed amount never makes a cycle negative; the preview warns about it.
  * Percentages are rounded half away from zero.
* **Price changes** apply from the first cycle that starts on or after their date. Quantity 0 removes an item; the base license cannot be removed.
* **The projection** covers the first 12 months (12 monthly cycles or 1 annual cycle) and returns:
  * standard recurring total and promotional total;
  * promotion start and end (or permanent);
  * post-promotion total;
  * per-cycle subtotal, discount and total;
  * first-year contract value and savings.
* **Validation** (server-authoritative; the console mirrors it):
  * exactly one base item with quantity 1;
  * unique item and discount keys, and no duplicate discount definitions;
  * discount amounts, percentages, cycles and dates must be valid;
  * Checkout accepts at most one discount starting with the first paid cycle (a Stripe Checkout limit);
  * price changes must be dated in the future.

## Stripe mapping

| Commercial scenario | Stripe object |
|---|---|
| Line item | Private Product + Price per item version (metadata `nexa_agreement_id`, `nexa_custom`; no public lookup). The base item's price is a `plan_prices` version, so the subscription maps to the private plan. |
| Discount from the first paid cycle | Coupon with the native duration (`once` / `repeating` with `duration_in_months` = cycles × interval months / `forever`), redeemed by Checkout `discounts` or by the invoiced subscription. Stripe removes it by itself; the customer keeps paying with the saved payment method. |
| Dated discount or price change | Subscription Schedule created from the subscription. Phases are aligned to billing cycles, `proration_behavior=none` and `end_behavior=release`. Each phase lists its items and its discounts. Discounts inside a schedule use a phase-scoped coupon (`…_ph`, duration `forever`) because the phase boundaries end it. |

Stripe API version: the SDK default of Stripe.net 50.1.0 (`2025-12-15.clover`). Everything used (coupons, subscription `discounts`, Checkout `discounts`, schedule phase `discounts`, `adaptive_pricing`) is supported by that version.

**Checkout sessions for agreements:**
* They are created with `adaptive_pricing.enabled=false`, so the customer pays in the contract currency. This is a per-session option; the account setting is not changed.
* The page is Stripe-hosted and bound to the organization's Stripe customer, and it expires after 24 h. Nexa never e-mails the link.

## Retry safety (no duplicate items, coupons or subscriptions)

* `POST /organizations/{orgId}/agreements` requires an `Idempotency-Key`.
  * The same key with the same terms replays the request and finishes any unfinished step.
  * The same key with different terms returns **409 `idempotency_key_reused`**.
  * Concurrent duplicates race on the unique constraint, and the loser replays the winner.
* Stripe calls use deterministic idempotency keys: `nexa-agr-product-{agreement}-{item}`, `nexa-agr-price-{itemVersion}`, `nexa-plan-price-{planPrice}`, `nexa-agr-sub-{agreement}`, `nexa-agr-schedule-{agreement}`.
* Coupons use deterministic ids (`nexa_agr_{agreement}_{key}`), are fetched before being created, and `resource_already_exists` is treated as success.
* Stripe ids are stored as soon as they are created, and later steps skip anything already done.
* Activation happens exactly once (a conditional `UPDATE … WHERE activated_at IS NULL`). A later webhook re-creates a missing schedule if the first attempt failed.
* Schedule updates are full phase replacements, so repeating one is harmless.

## Lifecycle

1. **Create.**
   * Persist the terms, create the private plan, then the Stripe customer, products, prices and native coupons.
   * `manual` mode is activated at once; Stripe is not used.
   * `stripe` mode creates the invoiced subscription (`send_invoice`) with all items and native coupons, and activates it.
   * `checkout` mode waits for payment.
2. **Checkout link** (`POST /agreements/{id}/checkout-link`). A subscription-mode session with every line item and the first-paid-cycle coupon.
3. **Activation** happens through webhooks (`customer.subscription.*`, `checkout.session.completed`, `invoice.*`, all of which re-sync the subscription). When the subscription metadata carries `nexa_agreement_id`:
   * the agreement becomes active with anchor = `billing_cycle_anchor`;
   * the discount windows are stored;
   * it is audited (`billing.custom_agreement_activated`) and a billing event `agreement.activated` is written;
   * the schedule is created if the terms need one.
4. **Automatic transition.** Stripe ends the coupon (or moves to the next schedule phase) and invoices the standard total with the saved payment method.
   * The detail screen derives the promotion state (active / ended, remaining cycles) and the upcoming transitions from the stored terms and the anchor.
5. **Price changes** (`POST /agreements/{id}/price-changes`, `POST …/price-changes/{changeId}/cancel`).
   * Both require a reason; adding one also requires an `Idempotency-Key`.
   * New item versions get their own Stripe prices (the base item becomes a new plan price version).
   * The schedule is rebuilt from the current cycle on, or released when nothing is left to change.

## API (all under `/v1/admin/billing`, console auth)

| Route | Permission |
|---|---|
| `GET agreements?orgId&product` | `billing.subscriptions.read` |
| `POST agreements/preview`: validation and projection, stores nothing | `billing.subscriptions.read` |
| `POST organizations/{orgId}/agreements` (`Idempotency-Key`) | `billing.custom_agreements.manage` |
| `GET agreements/{id}`: terms, current cycle, promotion, transitions, projection, audit | `billing.subscriptions.read` |
| `POST agreements/{id}/checkout-link` | `billing.custom_agreements.manage` |
| `POST agreements/{id}/price-changes` (`Idempotency-Key`), `POST agreements/{id}/price-changes/{changeId}/cancel` | `billing.custom_agreements.manage` |
| `GET subscriptions/{id}` now includes `agreement` when its private plan comes from an agreement | `billing.subscriptions.read` |

Validation errors return `400 invalid_agreement_terms`, with `details` listing one `field: message [code]` per problem.

**Audit actions:**
* `billing.custom_agreement_created`, `billing.custom_plan_created`, `billing.custom_agreement_activated`;
* `billing.custom_agreement_link_created`;
* `billing.custom_agreement_price_change_scheduled`, `billing.custom_agreement_price_change_canceled`;
* `billing.custom_agreement_schedule_synced`, `billing.custom_agreement_schedule_released`.

The legacy single-price endpoints (`/custom-agreements`, `/organizations/{orgId}/custom-agreements[/checkout-link]`) are unchanged.

## MRR, discounted recurring revenue and collected revenue

* For a subscription whose private plan belongs to an agreement, MRR counts the agreement's **current standard line items** instead of the single plan price. "Current" means the latest version of each item whose price change is not canceled and has reached its application date.
* **Temporary discounts are not subtracted.** MRR reports the contracted standard recurring amount.

The dashboard (`GET /dashboard`, Overview page) reports three separate figures, and none of them changes the agreed terms:

| Figure | Field | Definition |
|---|---|---|
| Standard contracted MRR | `mrr.mrrMinor` | Standard recurring prices of subscriptions in an MRR status (annual ÷ 12), including the agreements' current standard line items. |
| Discounted recurring revenue | `mrr.discountedMrrMinor` = `mrrMinor − mrr.temporaryDiscountMinor` | Removes the temporary agreement discounts active in the cycle Stripe is billing (monthly-normalized). Also returned: `activePromotions` and `discountByProduct`. |
| Collected revenue | `data.money.invoicesPaidMinor` (+ one-time purchases) | Paid invoices in the selected period: money actually received. |

* The cycle being billed is the later of the clock and the synced Stripe period start (`AgreementMath.BillingNow`), so test clocks and clock skew are handled.
* The same dashboard filters (product, status, interval) apply to all three figures.

## Console (Nexa-Web)

* **Agreements → New agreement:**
  * the pricing step has line items, the discount editor and optional scheduled price changes;
  * a live server preview shows the standard total, promotional total, promotion end, post-promotion total, the 12-month projection and the first-year value;
  * the review step repeats the projection before confirmation.
* **The agreement detail page** shows line items, discounts with their status, price changes (schedule or cancel), transitions, the projection, Stripe ids and the audit trail.
* **The subscription detail page** shows the agreement terms: promotion status, end date, remaining cycles, current and post-promotion totals, and scheduled transitions.

## Validation with Stripe test clocks

The E2E script (local tooling, not committed) uses isolated, marked test records only and cleans them up afterwards.

**Scenario A**
* Checkout agreement: base license + 1 additional user, with a fixed discount for the first 4 monthly cycles.
* Paid through the Stripe-hosted Checkout with the 4242 test card.
* Expected invoices: 4 × promotional total, then the standard total from cycle 5. All are paid automatically with the saved card; the coupon is removed by Stripe.

**Entitlements and revenue checks (same run)**
* Scenario A grants a test capacity feature `{"limit": 2}`, and the effective entitlements resolve to 2.
* Scenario C is a manual agreement with 3 paid additional users and no entitlements; it grants no capacity.
* An unknown entitlement key is rejected and nothing is persisted.
* Dashboard deltas during the promotion: standard MRR +2,000, discount +500, discounted +1,500. After the promotion the discount is 0, and collected revenue equals the paid invoices.

**Scenario B**
* Invoiced agreement with a dated 10% discount for 2 cycles and a price change added through the API (plus another change added and canceled).
* Expected: a schedule with 3 phases, invoices that follow it, and the schedule released after its last phase.

## Known limitations

* Discounted recurring revenue covers agreement discounts only. Promotion codes redeemed in self-serve Checkout are not modelled in NexaCoreDB; they appear only in collected revenue.
* The discounted figure is computed per request from the stored terms (one load per active agreement). This is fine at the current volume; snapshot it if the number of agreements grows large.

* Recurring add-on items are priced line items. Linking one to a catalog add-on (`addonCode`) is informational: it does not grant that add-on's entitlement extension. Negotiated entitlements are set explicitly on the private plan (see above).
* One currency and one interval per agreement, because Stripe requires a single interval per subscription.
* Discount status shown in Nexa is derived from the stored terms and the anchor; Stripe remains the source of truth for invoiced amounts.
