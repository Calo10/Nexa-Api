# LeadSphere v1 profitability check (Phase 6)

Prices are **not** changed by this analysis. All LeadSphere plans and add-ons stay unpublished until the owner reviews it.

## 1. Measured AI cost of discovery (real calls, 2026-12-06)

**Method.** Bounded run against Azure `nexa-open-ai/leadsphere-discovery` (gpt-5-mini 2025-08-07, Global). It used:
* the exact research system prompt from `AiPoweredDiscoveryService`;
* a realistic ICP (B2B nearshore software, LatAm, 20–500 employees);
* 3 consecutive batches with the growing exclusion list;
* the production output cap (8,000 tokens), 15 companies per batch.

Prices: input $0.25, cached $0.025, output $2.00 per 1M tokens (Nexa `ai_model_pricing`). Total spend of the measurement: about $0.056.

| Batch | Input tok | Output tok (of which reasoning) | Companies | Cost |
|---|---|---|---|---|
| 1 | 408 | 6,738 (4,096) | 15 | $0.0136 |
| 2 | 576 | 6,861 (4,288) | 15 | $0.0139 |
| 3 | 736 | 7,556 (4,864) | 15 | $0.0153 |
| 1, `reasoning_effort=low` | 408 | 3,858 (1,024) | 15 | $0.0078 |
| 1, `reasoning_effort=minimal` | 408 | 2,826 (0) | 15 | $0.0058 |

Findings:
* **Output dominates:** about 98 % of the cost, and about 60 % of the output is reasoning.
* **Cost per company:** about $0.00095. Average per batch: $0.0142, about 7,600 tokens.
* **One full-depth search.** The default target is 500 companies (`AIPoweredSearch:MinCompaniesTarget` / `MaxCompaniesPerSearch`), in batches of 15, capped at 50 batches.
  * That is about 34 batches ≈ **$0.48–0.50 and ≈ 260k tokens** per search. Searches that run out of new companies stop earlier (`MaxStaleBatches`).
* **With `reasoning_effort=low`:** about $0.27 per full search (−45 %). With `minimal`: about $0.20 (−60 %). Output quality at lower effort was **not** evaluated.

Not measured here:
* chat, agent and assistant calls in Leadsphere-Api (deployment `whatsapp-bot` = gpt-4o-mini, metered per token);
* SerpAPI / CSE / Bing costs (not metered; see `leadsphere-integration.md` §5).

## 2. Plan capacity versus internal budgets

Internal monthly budgets (script 007, never shown to customers):

| | Starter | Professional | Business |
|---|---|---|---|
| Price (monthly) | $79 | $199 | $499 |
| AI / data / infra budget | $8 / $5 / $3 | $20 / $12 / $8 | $50 / $30 / $20 |
| Max internal cost | $16 | $40 | $100 |
| Margin at max cost (monthly price) | 79.7 % | 79.9 % | 80.0 % |
| Margin at max cost (annual price ÷ 12) | 74.6 % | 74.8 % | 74.9 % |
| Searches included | 25 | 100 | 300 |
| AI tokens included | 5M | 20M | 60M |
| Full-depth searches the **AI budget** allows | ≈ 16 | ≈ 41 | ≈ 104 |
| Full-depth searches the **token allowance** allows | ≈ 19 | ≈ 77 | ≈ 230 |
| AI cost if every included search runs at full depth | ≈ $12 | ≈ $48 | ≈ $144 |

## 3. Conclusions

1. **Margin is protected, but only by the budget.**
   * In Enforced mode the Nexa AI reservation refuses calls once the internal AI budget is used. AI spend can never exceed $8 / $20 / $50, so the ≈ 80 % margin on monthly prices holds.
   * Stripe fees (≈ 2.9 % + $0.30) are not included; they lower each margin by about 3 points.
2. **The advertised searches are not all reachable at full depth.**
   * A customer who runs full-depth searches hits the AI budget after about 16 / 41 / 104 searches, before the advertised 25 / 100 / 300. Those calls are refused with `BILLING_AI_TOKENS_EXHAUSTED` while searches remain.
   * This is a product promise problem, not a cost problem.
3. **The data provider budget is not enforced** (planned). SerpAPI and search-engine costs per search are unknown and uncapped today.
4. **Annual plans** (≈ 20 % discount: $756 vs 12 × $79 = $948) are about 75 % at maximum budgets, below the 80 % target.

## 4. Options (owner decision; nothing was changed)

1. **Lower the per-search cost so that the included searches fit the budget**, for example:
   * `reasoning_effort=low` (≈ $0.27 per search; 25 Starter searches ≈ $6.7, inside $8);
   * a lower default depth (for example 150 companies ≈ 10 batches ≈ $0.14).
   * Validate the output quality first.
2. **Define the search unit by depth** (for example "one search = up to 150 companies") in the plan copy.
3. **Raise the internal AI budgets** to match the promise (Starter ≈ $12) and accept about 75 % margin; or keep the budgets and reduce the included searches.
4. **Meter SerpAPI / CSE / Bing** with a configured unit cost and enforce `data_providers.budget.monthly` before publishing.
5. Keep annual pricing as is and accept about 75 % at maximum use, or reduce the annual discount.

**Recommendation:** options 1 + 4 before publishing. They keep the published prices and allowances, and margin stays at about 80 % at maximum use.
