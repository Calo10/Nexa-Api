# LeadSphere publication readiness (updated in Phase 7.1)

**Phase 7.1 update (2026-12-06).**
* **Phase 8 update (2026-12-07):** AI Boost 5M is **$29** (script 012, new immutable version, unpublished). Final catalog: **$29 / $79 / $259 / $519**, token-only margins at the $2.00 per 1M ceiling **65.52 / 62.03 / 61.39 / 61.46%** (`leadsphere-profitability.md` §14).
* Professional and Business keep prices and allowances; their extreme-path margins fall below the approved subscription targets (75% monthly, 70% annual), not below 60%. This is **not resolved**: it is a commercial publication gate that the owner decides after ObserveOnly evidence.
* Earlier (Phase 7.1): AI Boost $25 / $79 / $259 / $519 (script 011).
* The research accounting bypass (create, test, delete) is closed; configuration checks use tokens, never a search.
* Professional and Business remain held: judged as subscriptions on their own, the extreme path (all tokens on research, funded with search packs) misses the margin: Professional 74.1 / 67.6%, Business 70.2 / 62.8% (`leadsphere-profitability.md` §13).
* **Still nothing published.** Rows below keep their Phase 7 text; where they differ, this paragraph wins.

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
| Professional | $199 / $1,908 | 82.2 % / 77.7 % | **74.1 % / 67.6 %** (short $1.72 / $3.77; minimum $205.87 / $171.56 per month) | ⏸ owner decision (`leadsphere-profitability.md` §13.2) |
| Business | $499 / $4,788 | 77.5 % / 71.9 % | **70.2 % / 62.8 %** (short $23.72 / $28.77; minimum $593.87 / $494.89 per month) | ⏸ owner decision |
| Enterprise | custom | negotiated | negotiated | ✅ sales-led; regression passed in Phase 7 |
| Free trial | $0, 14 days | cost $2.29 worst | — | ✅ |

**Why Professional and Business are held:**
* The all-research pattern used to be reachable without paying more, through unlimited search pretests. That was fixed in Leadsphere-Api 5f514c7: one pretest per search.
* Create → pretest → delete loops are **closed in Phase 7.1**: a pre-test consumes a search, deleting never refunds, and configuration checks run on gpt-4o-mini without a search.
* What remains is the extreme path described in `leadsphere-profitability.md` §13.2 (all tokens on research, funded by purchased search packs). Options: raise the price to the minimum above, lower the token allowance (≈ 19.1M Professional, 47.5M Business), or accept. The owner decides; nothing was changed.

## Add-ons (all unpublished)

| Add-on | Price | Margin (≥ 60 %) | Customer restrictions shown | Ready |
|---|---|---|---|---|
| AI Boost 5M / 15M | **$29 / $79** | 65.52 / 62.03 % at the $2.00 ceiling; 89.7 / 88.6 % chat | tokens 1:1, valid 12 months from payment, any permitted AI operation, organization and product specific | ✅ pending authorization |
| AI Boost 50M / 100M | **$259 / $519** | 61.39 / 61.46 % at the $2.00 ceiling | idem | ✅ pending authorization (shortfall of Phase 7 resolved by the new prices) |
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
