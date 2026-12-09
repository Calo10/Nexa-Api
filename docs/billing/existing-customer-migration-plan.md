# Existing-customer migration plan (SUPERSEDED, not a gate)

**2026-12-08 owner clarification:** neither NextHire nor LeadSphere has active customers. No customer migration, legacy subscription migration, grandfathered pricing or entitlements, backward compatibility with legacy commercial plans or customer transition period is required, and no migration mechanism is to be designed. Development organizations without Nexa subscriptions are internal or test organizations and may be given test subscriptions; internal data is preserved unless its deletion is explicitly authorized.

This document is kept for history only. It is **removed from the mandatory production readiness gates** (former T9 and C7). If a real customer ever appears before enforcement, the owner re-opens this topic.

---

# Existing-customer migration plan (Phase 7; strategy only, NOT executed)

**Nothing was migrated.** No real organization received a plan, trial, credit or invoice, no real agreement (EX2 included) was touched, and no customer e-mail was sent.

The plan covers both NextHire and LeadSphere. It extends `legacy-migration.md` (NextHire legacy plan keys) to every organization that uses a product before billing is enforced.

## 1. Why it is needed

With `BillingEnforcement__Mode=Enforced`, an organization without a Nexa subscription, trial or agreement for the product is `restricted`:
* reads, edits and exports continue;
* creation of paid resources is blocked.

Every real organization must be classified before Phase 9.3.

## 2. Dry run (read-only)

**Script:** `scripts/billing/ops/existing-customer-dry-run.sql`, NexaCoreDB.
* SELECT only; aggregated counts only, with no names or e-mails.
* It classifies every organization per product as:
  * `no_subscription`;
  * `legacy_plan`;
  * `negotiated_enterprise`;
  * `paid_stripe`;
  * `trial`;
  * `manual_or_pilot`.
* It also counts organizations whose latest capacity snapshot is above their plan limit.
* Test organizations (`it-*`) are reported separately.

**Product side:** count organizations with activity in each product database, using **that product's own credentials** (never NexaCoreDB credentials). Compare their org ids with the NexaCoreDB classification.

### 2.1 Dev results (2026-12-06)

| Source | Result |
|---|---|
| NexaCoreDB-dev | Only marked test organizations (`it-*`), all from the running Phase 7 suites and removed afterwards. **0 real organizations** (NexaCoreDB-dev has never held real customers) |
| NexthireDB-dev | 2 organizations with users (5 users) and jobs |
| LeadsphereDB-dev | 1 organization with searches and 481 companies. Under every plan limit (2,500 / 15,000 / 50,000 companies); 0 active monitors; 0 licensed seats recorded yet |

**Conclusion for dev:**
* The 3 product organizations have **no Nexa subscription**, so they would be blocked from paid creation in Enforced.
* This is exactly the class the migration must handle.
* Production was **not** inventoried, because no production access was authorized. Run the same two read-only steps against production at the start of Phase 9.2.

## 3. Classification and proposed treatment (owner decides per class)

| Class | Detection | Proposed treatment | Customer communication |
|---|---|---|---|
| A. Active paying customer outside Nexa (invoiced manually today) | Product activity, no Nexa subscription, listed by finance | Negotiated agreement or manual plan in the console (`billing_mode=manual`) that mirrors what they pay today, until renewal | 30 days' notice before any price change |
| B. Pilot or friendly customer | Owner list | Manual plan with an end date, or an Enterprise agreement at $0 with an explicit end | Personal message from the account owner |
| C. Legacy NextHire plan keys (`free` / `starter` / `growth` / `pro`) | Dry run `legacy_plan` | Mapping in `legacy-migration.md` §3 (decision required) | 30 days' notice |
| D. Inactive organization (no use in 90 days) | Product DB `last activity` | Nothing at migration; restricted when Enforced; they can start a trial (LeadSphere) or subscribe | None |
| E. Internal / test organizations | Owner list, `it-*` markers | Explicit exemption: manual internal plan, never invoiced | None |
| F. Over a future capacity limit | Dry run part 2 | Never delete customer data. A plan that fits, a negotiated override, or a read-only grace period (`BlockPaidOperationsWhenRestricted` blocks only new paid creation) | Before Enforced |
| G. Existing Enterprise agreements (EX2 …) | `negotiated_enterprise` | Keep untouched; verify the entitlements resolve in ObserveOnly | None |

**Trials:**
* Existing organizations are **not** auto-enrolled in a LeadSphere trial.
* A trial is per organization and product and is started only by the customer, or by an admin with a reason (`leadsphere-trial.md`).

## 4. Procedure (Phase 9.2, per batch, after owner approval)

1. Export the dry-run counts (production, read-only) and get the owner's decision per class.
2. For each organization, the console action (manual plan, agreement or exemption) carries the reason `migration-<batch>` and an idempotency key. The audit log records it.
3. Keep products in `ObserveOnly`, then re-run the dry run. The target is 0 real organizations in `no_subscription`, except class D (accepted).
4. Watch the would-be denials for the migrated organizations for 7 days (`observe-only-monitoring-plan.md` M7, P2).
5. Only then include them in the Enforced exit criteria.

## 5. Rollback

* Manual plans, agreements and exemptions are console rows: suspend or cancel them in the console. No Stripe object exists for manual billing.
* Products return to `ObserveOnly` (`production-rollback-runbook.md`).
* Customer data is never deleted by migration or rollback.

## 6. Phase 7.1 notes (strategy only, nothing executed)

* **Agreements.** The new acknowledgement rule (an agreement must acknowledge every material capability it leaves undefined) applies only when a new agreement is created through the admin API or the console wizard. Existing agreements, including EX2, are not re-evaluated and nothing was changed. If an existing agreement is re-created or cloned, expect the 409 `entitlements_incomplete` until its entitlements are completed or acknowledged.
* **AI Boost price versions.** Purchases keep the price version they were bought at. Script 011 closes v2 and adds v3 for 15M / 50M / 100M ($79 / $259 / $519); script 012 (Phase 8) closes the 5M $25 version and adds the $29 one. Grants already bought are unchanged (a 5M pack bought at $25 keeps $25 and its balance). Nothing is published, so no customer sees the new prices until the owner publishes.
* **Searches in flight at enforcement time.** Searches that exist before Enforced was enabled have no reserved unit. The first run or pre-test after enabling reserves one; deleting a search never refunds. Include "number of pre-existing searches per organization" in the dry-run output so sales can forecast first-month search usage.
* **NextHire orgs that never entered NextHire.** `/api/org/users/me` now answers 403 `nexthire_membership_required` (not 404) and grants nothing; the migration must not create NextHire memberships for these users implicitly.
