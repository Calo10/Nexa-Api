# LeadSphere publication readiness (Phase 6.2)

**Verdict: plans technically ready; publication NOT authorized.** Nothing is published. Rollout modes stay `Disabled` by default (then `ObserveOnly`, then `Enforced`).
The Phase 6.1 blockers (data budget versus monitors, token allowance versus AI budget, search-pack margin) were resolved by the approved 6.2 matrix: weekly monitoring, AI search by default, AI budgets sized for actual tokens, and repriced search packs.

## Plans

| Plan | Price m / y | Worst reachable margin m / y (≥ 75 / 70 %) | Deliverable | Acceptance | Ready |
|---|---|---|---|---|---|
| Starter | $79 / $756 | 87.8 % / 84.7 % | yes (AI budget $9.50 ≥ worst $4.73) | checkout, downgrade target | ✅ pending authorization |
| Professional | $199 / $1,908 | 82.2 % / 77.7 % | yes ($38 ≥ $21.89) | trial conversion, renewal, grace, add-on user, portal | ✅ pending authorization |
| Business | $499 / $4,788 | 77.5 % / 71.9 % | yes ($114 ≥ $77.55) | annual purchase, cancel at period end | ✅ pending authorization |
| Enterprise | custom | negotiated | negotiated overrides (tokens, depth, interval, users) | regression 55/55 | ✅ (sales-led, no public price) |
| Free trial | $0, 14 days | cost $2.29 worst | yes ($1.25 AI budget covers 500k) | conversion E2E | ✅ |

## Add-ons (all unpublished)

| Add-on | Price | Margin (≥ 60 %) | Acceptance | Ready |
|---|---|---|---|---|
| AI searches 25 / 100 / 300 (12 months) | $39 / $129 / $349 | 87.0 / 84.3 / 82.6 % | grant after webhook only, exact amount, no depth / tokens, expiry | ✅ pending authorization (owner: confirm that search packs use plan tokens) |
| E-mails 5,000 (12 months) | $19 | 93.4 % | grant, full refund revokes | ✅ pending authorization |
| Additional user | $49/mo | 98.0 % [est.] | 4 users, Stripe item added | ✅ pending authorization |
| Storage 25 GB | $15/mo | 93.2 % [est.] | — | ❌ feature `storage.bytes.max` is planned (not enforced / delivered) |
| AI Boost 5M / 15M / 50M / 100M | $19 / $49 / $149 / $249 | 84–76 % chat, **50 / 42 / 36 / 24 %** research | exact tokens + dedicated $2/1M budget, dispute revokes | ❌ fails 60 % in a reachable case; owner decision (reprice ≈ $24 / $71 / $238 / $475, reduce tokens ≈ 4M / 10.3M / 31.4M / 52.4M, or restrict to chat) |
| Classic web searches | — | — | — | ❌ no allowance defined (0 on every plan) |

## Acceptance

* **Stripe test-clock suite** (`ls62_accept.py`, run 5, 2026-12-06): **51/51 passed**; test clocks, orgs, users and billing rows removed; publication flags restored.
* **Browser QA** (local Leadsphere-Web + Leadsphere-Api + Nexa-Api, dev DBs, owner / member, 1366 px / 390 px, en / es): usage, AI tokens, search modal (AI default, classic not included), signals (weekly, next check), trial banner and overview, add-ons, public pricing. Fixes: Leadsphere-Web 68238b6, b11d790. QA records removed. Not executed: invoices with real paid invoices in the browser (covered by Phase 6 browser E2E), Enterprise customer screens.
* **Regression:** Nexa-Api 269, Nexa-Web 29, Leadsphere-Api 305, Leadsphere-Web 24, Prospecting 48, Nexthire-Api 482, Nexthire-Web 11; builds green.

## Before publishing (owner)

1. Decide AI Boost, classic allowance, storage, and search-pack token coupling.
2. Authorize publication (plans and the ready add-ons) explicitly.
3. Create the **live** Stripe portal configuration and live prices; set `Billing__Stripe__PortalConfigurationId`.
4. Switch the modes to ObserveOnly for 2 weeks, review, then Enforced.
