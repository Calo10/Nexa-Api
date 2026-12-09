# Legacy plan migration strategy (free / starter / growth / pro)

**Status: strategy only. Nothing has been executed, and the legacy plans and the `v1/billing/*` endpoints have not been removed.**
Running it requires approval for the commercial mapping (section 3) and for production access.

## 1. Inventory

### Data (NexaCoreDB-dev, 2026-12-05)

| Plan key | Name | Product | Price | Interval | `plan_features` | `subscriptions` (legacy) | `product_subscriptions` |
|---|---|---|---:|---|---:|---:|---:|
| `free` | Free | nexthire | $0 | month | 0 | 0 | 0 |
| `starter` | Starter | nexthire | $12 | month | 10 | 0 | 0 |
| `growth` | Growth | nexthire | $29 | month | 10 | 0 | 0 |
| `pro` | Pro | nexthire | $79 | month | 11 | 0 | 0 |

Legacy feature keys cover the NextHire onboarding and Core HR module, **not** the ATS:
- `nexthire.enabled`, `.documents`, `.employee_portal`, `.forms`, `.notifications`, `.reminders`, `.signature`
- `nexthire.max_documents`: 10 / 100 / unlimited
- `nexthire.max_forms`: 3 / 10 / unlimited
- `nexthire.max_hires`: 5 / 50 / 200
- `nexthire.max_signatures`: pro 200

None of them exist in the new catalog, and script 003 does not touch them (checked by `CommercialMatrixTests`).

Production has **not** been inventoried (no access was authorized). Run the read-only queries in section 5 before deciding.

### Code that still uses the legacy model

| Component | Behavior |
|---|---|
| `Controllers/BillingController.cs` (`v1/billing/subscription`, `/checkout`, `/cancel`, `/webhooks/stripe`) | Reads and writes `dbo.subscriptions`. Stripe prices come from configuration (`Stripe:Prices:{planKey}`). |
| `Services/BillingService.cs`, `Data/BillingRepository.cs` | Legacy checkout and webhook handling on `dbo.subscriptions` |
| `Services/FeaturesService.cs`, `Data/FeaturesRepository.cs` | Builds the `features` object for the auth exchange from `product_subscriptions` → `plan_features` of **any** plan. Falls back to `dbo.subscriptions` when `product_subscriptions` is missing. |
| `Controllers/HealthController.cs:64` | Counts active legacy `subscriptions` |
| Nexa-Web admin console | Manages `product_subscriptions` and any plan, legacy plans included |

The new module (`v1/billing/org/*`, `v1/admin/billing/*`, `v1/integrations/stripe/webhook`) uses `product_subscriptions` and the new plans. The two route sets do not collide (`LegacyBillingCompatibilityTests`).

## 2. Compatibility rules while both coexist

1. The legacy plans stay `is_active = 1` but are **not public** in the new catalog. The new public catalog only lists `nexthire_starter|professional|business`.
2. A `product_subscriptions` row pointing to a legacy plan keeps working: entitlements resolve from its `plan_features`. Any new ATS key it lacks resolves to *not included*. That is safe, because NextHire does not enforce anything yet.
3. The legacy webhook endpoint (`v1/billing/webhooks/stripe`) must stay configured in Stripe until no legacy Stripe subscription remains. The new endpoint ignores subscriptions without `metadata.nexa_product`, and the legacy one ignores subscriptions it doesn't know about.
4. Do not reuse the Stripe prices of the legacy plans in the new catalog.

## 3. Mapping (DECISION REQUIRED, not invented)

The legacy and new plans sell different modules (onboarding/Core HR vs ATS) at very different prices ($12–79 vs $149–799), so no mapping follows automatically. These are the options per legacy subscription:

| Option | What happens | When to use |
|---|---|---|
| A. Grandfather | `POST v1/admin/billing/orgs/{org}/custom-subscriptions` with a private plan that copies the legacy entitlements and price (based on `nexthire_starter`), in manual or Stripe billing | Paying customers who must keep their price |
| B. Move to a new plan at renewal | The customer goes through Checkout or a plan change to `nexthire_*`. The old Stripe subscription is cancelled at period end. | Customers who accept the new pricing |
| C. Manual or pilot | `manual-plan` with a contract end date | Free or pilot organizations |
| D. Keep as is | No action; the legacy plan keeps resolving | Until the decision is made |

Also to decide:
- whether the legacy Core HR keys (`nexthire.documents`, `max_hires`, …) should become new catalog features. If so, they need a 005 script with values approved by CreativeOne.
- whether `free` organizations get a trial of the new plans.

## 4. Procedure (once approved, per batch)

1. **Freeze:** stop new legacy checkouts by removing the legacy plans from the web UI. Leave the endpoint in place.
2. **Back up:** export `subscriptions`, `product_subscriptions`, `plan_features` and `org_feature_overrides` for the batch's orgs, with `SELECT … FOR JSON`, into a dated file.
3. **Apply:** apply the chosen option per org through the **admin API**, never with direct SQL, so that `billing_events` and `audit_log` record every change with an actor and a reason.
4. **Validate:** run the queries in section 5. Then compare `GET v1/admin/billing/orgs/{org}/products/nexthire/entitlements` before and after for every org.
5. **Stripe:** for Stripe-billed legacy subscriptions, create the new subscription first (option A or B), confirm it is `active`, then cancel the legacy one at period end. Never cancel first.

## 5. Validation queries (read-only)

```sql
-- Who is on a legacy plan, per source
SELECT p.[key] AS legacy_plan, 'product_subscriptions' AS source, ps.status, COUNT(*) AS orgs
FROM product_subscriptions ps JOIN plans p ON p.id = ps.plan_id
WHERE p.[key] IN ('free','starter','growth','pro') GROUP BY p.[key], ps.status
UNION ALL
SELECT p.[key], 'subscriptions', s.status, COUNT(*)
FROM subscriptions s JOIN plans p ON p.id = s.plan_id
WHERE p.[key] IN ('free','starter','growth','pro') GROUP BY p.[key], s.status;

-- Legacy subscriptions billed by Stripe (need an ordered Stripe transition)
SELECT s.org_id, p.[key], s.status, s.stripe_subscription_id, s.current_period_end
FROM subscriptions s JOIN plans p ON p.id = s.plan_id
WHERE s.stripe_subscription_id IS NOT NULL AND s.status IN ('active','trialing','past_due');

-- Double billing risk: legacy Stripe subscription still live while the org already has a new NextHire plan (must be 0)
SELECT s.org_id, s.stripe_subscription_id AS legacy_sub, ps.stripe_subscription_id AS new_sub, np.[key] AS new_plan
FROM subscriptions s
JOIN product_subscriptions ps ON ps.org_id = s.org_id AND ps.product_key = 'nexthire'
JOIN plans np ON np.id = ps.plan_id
WHERE s.stripe_subscription_id IS NOT NULL AND s.status IN ('active','trialing','past_due')
  AND np.[key] LIKE 'nexthire[_]%' AND ps.status IN ('active','trialing','past_due');

-- Overrides on legacy keys that a migration would orphan
SELECT feature_key, COUNT(*) FROM org_feature_overrides WHERE feature_key LIKE 'nexthire.%' GROUP BY feature_key;
```

## 6. Rollback

- Option A or C: `POST v1/admin/billing/orgs/{org}/products/nexthire/manual-plan` back to the legacy plan key. The legacy plan rows are never deleted.
- Option B: cancel the new Stripe subscription, refunding if needed, and reactivate or recreate the legacy one from the backup. That is why the legacy subscription is only cancelled **at period end** and after the new one is active.
- The backup from step 2 is the source of truth for every org of the batch.

## 7. Deprecating the legacy endpoints

1. Add a `Deprecation` and a `Sunset` header to `v1/billing/*` responses, and log every call with the caller.
2. Wait until the logs show 0 calls for 30 days **and** the query in section 5 shows 0 active legacy Stripe subscriptions.
3. Remove `v1/billing/checkout` first, then `/subscription` and `/cancel`, and finally the legacy webhook endpoint, both in Stripe and in code.
4. Keep the legacy plan rows (`is_active = 0`) and `dbo.subscriptions` for history. Never drop them as part of this migration.
