# LeadSphere publication readiness (updated in Phase 7)

**Verdict: nothing is published.**
* Publication is not authorized, and Professional / Business have an open margin conflict (owner decision).
* Rollout modes stay `Disabled` by default; later `ObserveOnly`, then `Enforced` (Phases 9.2 / 9.3).
* Phase 7 applied the final commercial decisions:
  * subscription prices unchanged;
  * AI Boost repriced (script 010, new versioned prices with Stripe test prices);
  * classic search 0;
  * storage unavailable;
  * search-pack restrictions stated.

## Plans

| Plan | Price m / y | Worst reachable m / y (≥ 75 / 70 %) | All tokens on research m / y | Ready |
|---|---|---|---|---|
| Starter | $79 / $756 | 87.8 % / 84.7 % | 81.7 % / 77.1 % | ✅ pending authorization |
| Professional | $199 / $1,908 | 82.2 % / 77.7 % | **74.1 % / 67.6 %** (short $1.80 / $3.85) | ⏸ residual conflict (`leadsphere-profitability.md` §12.3) |
| Business | $499 / $4,788 | 77.5 % / 71.9 % | **70.2 % / 62.8 %** (short $23.75 / $28.80) | ⏸ residual conflict |
| Enterprise | custom | negotiated | negotiated | ✅ sales-led; regression passed in Phase 7 |
| Free trial | $0, 14 days | cost $2.29 worst | — | ✅ |

**Why Professional and Business are held:**
* The all-research pattern used to be reachable without paying more, through unlimited search pretests. That was fixed in Leadsphere-Api 5f514c7: one pretest per search.
* It is still reachable through scripted create → pretest → delete loops.
* Options: (a) cap pretests per month, (b) make a pretest consume a search, (c) run pretests on gpt-4o-mini, (d) reprice. The owner decides; nothing was changed.

## Add-ons (all unpublished)

| Add-on | Price | Margin (≥ 60 %) | Customer restrictions shown | Ready |
|---|---|---|---|---|
| AI Boost 5M / 15M | $25 / $75 | 62.0 % research, 88 % chat | tokens 1:1, valid 12 months from payment, any permitted AI operation, organization and product specific | ✅ pending authorization |
| AI Boost 50M / 100M | $249 / $499 | 61.85 / 61.92 % at the measured rate; 59.84 / 59.92 % at the $2.00 ceiling (short $0.40 each) | idem | ⏸ owner confirms the reference rate |
| AI searches 25 / 100 / 300 (12 months) | $39 / $129 / $349 | 87.0 / 84.3 / 82.6 % | "uses AI tokens from your balance; no extra tokens, depth, classic search or prospect capacity" (en / es) | ✅ pending authorization |
| E-mails 5,000 (12 months) | $19 | 93.4 % | — | ✅ pending authorization |
| Additional user | $49/mo | 98.0 % [est.] | — | ✅ pending authorization |
| Storage 25 GB | $15/mo | — | not purchasable; publishing is refused by the API (`409 feature_not_available`) while `storage.bytes.max` is planned | ❌ unavailable (by decision) |
| Classic web search | — | — | 0 on every plan, not advertised | ❌ unavailable (by decision) |

## Acceptance (Phase 7)

* **Stripe test-clock suite** (`ls7_accept.py`): 51/52. The single failure was the harness: the test portal configuration was inactive. It was fixed, and the check passes in the cross-product suite.
  * AI Boost bought at the v2 $25 price and credited after the webhook only.
  * Expiry checked through the credits API, with no global maintenance run.
  * Storage purchase returns 404.
* **Cross-product, Enterprise and browser QA:** `phase-7-integration-report.md`.

## Before publishing (owner)

1. Decide the Professional / Business conflict, and the AI Boost 50M / 100M reference rate.
2. Authorize publication explicitly: plans plus the ready add-ons.
3. Phase 9.1 live Stripe setup, including the live portal configuration and prices (`production-readiness-checklist.md` §4).
4. Run ObserveOnly for at least 14 days and until the exit criteria hold (`observe-only-monitoring-plan.md`), then Enforced.
