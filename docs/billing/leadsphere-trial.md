# LeadSphere free trial (Phase 6.1, updated 6.2)

## Terms (configurable in Nexa-Web → Billing → Free trials; plan `leadsphere_trial`, never public, never purchasable)

* **Duration:** 14 days, UTC start and end. It starts after registration **and** e-mail verification.
* **No card, no automatic renewal.** The trial is a manual subscription with status `trialing` and `cancel_at_period_end`.
* **Allowances (for the whole trial, not per month):**
  * 1 user;
  * 5 AI market searches;
  * depth 100 companies analyzed per search;
  * 500k AI tokens;
  * 250 stored prospects;
  * 1 active monitor, checked weekly (`leadsphere.signals.interval_days.min` = 7).
* **Disabled:** AI agents and anything not in the trial plan.
* **Internal caps (never shown):** AI $1.25, external data $5.00.

## Flow

1. **Public registration** (`POST /api/onboarding/provision`, rate-limited 20/h per IP) records `ls_trial_requests` (pending) for the **new** organization and its admin.
   * Existing organizations never get a request, so they never get a trial.
2. **The admin's first sign-in after verifying the e-mail** calls Nexa `POST v1/internal/billing/orgs/{org}/products/leadsphere/trial`.
   * Nexa re-checks: verified e-mail, owner/admin role, no subscription ever, identity not used before.
   * The call is idempotent.
   * `email_not_verified` and `trial_not_available` stay pending and retry at the next sign-in (up to 20 attempts). Other refusals are final.
   * A failure never blocks the sign-in.
3. **Expiry.** At `trial_end` the access policy returns `restricted / trial_expired` as soon as `trial_end` passes, even before maintenance runs. Cached snapshots can lag up to `Billing:EntitlementCacheSeconds` (60 s); paid operations read fresh entitlements.
   * Maintenance then marks the subscription `expired` and the trial `expired`.
   * Data is kept. Reads and exports are allowed; paid operations are refused.
4. **Conversion.** Through Stripe Checkout only. Paid access follows the authoritative Stripe webhook, never the redirect.

## Abuse protection

* One trial per organization (`UX_product_trials_org`).
* One trial per verified identity: SHA-256 of the canonical e-mail (lower-case; Gmail dots and `+tags` removed), plus one per user id. Both are unique filtered indexes, and starts are serialized with an app lock per identity.
* Recreating an organization cannot reset the trial: the identity is already used → `trial_already_used`.
* No IP-only blocking and no fingerprinting. Shared networks are only rate-limited.
* Admin overrides (grant / revoke) require a reason and are audited. Override trials are excluded from the identity indexes.

## Rollout

* Leadsphere-Api `BillingEnforcement:Modes:trial`: Disabled by default, in which case nothing is requested or started.
* The public catalog shows the trial only when the policy is enabled **and** at least one LeadSphere plan is published.

## Verified (2026-12-06, real local Nexa-Api + dev NexaCoreDB, marked records `it-trial-*`, cleaned up)

18/18 checks pass:
* no trial before start;
* unverified e-mail refused;
* start creates a 14-day UTC window;
* repeated start is idempotent, with one row only;
* trial allowances 5 / 100 / 500k / 1 / 250 / 1, agents off;
* the same identity in a second organization is refused;
* SerpAPI reserve / confirm / replay / release;
* missing pricing → 403;
* over budget → 402;
* internal cost recorded;
* after the end date access is restricted (`trial_expired`).

## Phase 6.2 additions

* **Cost:** worst case $2.29 per fully used trial (AI $0.65, weekly monitor $0.24, infrastructure $1.40); $2.59 if every token were research. The $1.25 AI budget covers the whole 500k tokens. No classic search.
* **Conversion verified in Stripe test mode** (`ls62_accept.py`, marked `it-ls62-*`, cleaned up):
  * the trial starts without a card; conversion opens Stripe Checkout for Professional;
  * after payment and **before** the webhook the org is still on the trial (the redirect grants nothing);
  * after the webhook the org has the Professional matrix, exactly one subscription, and the trial row is `converted`;
  * replaying the same events creates no duplicate; an unconverted trial never renews.
* **UI (browser QA):** the banner shows days left and the end date. The billing overview shows the trial as *Trial* with its end date. It no longer shows *Contracted*, *Cancels at period end* or the payment portal (fixed in Leadsphere-Web 68238b6).

**Cost of a fully used trial:** ≈ $6.7 worst case (`leadsphere-profitability.md` §8).
