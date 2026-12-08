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


---

# Phase 6.1 update (2026-12-06): search depth, reasoning benchmark, scenarios

Prices and allowances are **unchanged** and nothing is published. Labels: **[measured]** real calls; **[estimated]** derived from measured unit costs and published provider prices; **[target]** internal budget or allocation.

## 5. Reasoning-effort benchmark (ai_research, gpt-5-mini) [measured]

* **Acceptance criteria** were written before the run (`criteria.md`). `low` is adopted only if, in every scenario and at every depth (100 / 150 / 200):
  * relevance ≥ default − 5 pp;
  * duplicates ≤ default + 3 pp;
  * invalid ≤ default + 2 pp;
  * yield ≥ 95 %;
  * no more truncated batches;
  * cost per 100 valid companies ≥ 15 % lower.
* **Scenarios:**
  * B2B nearshore software (LatAm);
  * commercial HVAC (Texas), local services;
  * fintech Series A–C (Spain/Portugal), complex multi-criteria ICP;
  * medical-device distributors (DACH).
* **Bounds:** 14 batches × 15 companies per arm = 112 calls ($0.75), plus 16 judge calls ($0.07).
* **Judge:** default effort, blind to the arm, 40-company deterministic sample per run. It judges from model knowledge only, without web access, so absolute relevance is low and noisy; only the default-vs-low comparison is used.

| | default (medium) | low |
|---|---|---|
| Cost, 56 batches | $0.438 | $0.310 |
| Output tokens (reasoning) | 212,057 (146,880) | 145,891 (33,920) |
| Unique valid companies | 337 | 586 |
| Empty batches (model returned 0) | 33 | 14 |
| Cost per batch | $0.0078 | $0.0055 |
| Blended $ per 1M tokens | $1.64 | $1.42 |
| Wall time | 1,498 s | 1,161 s |

Checks, scenario by scenario:

* **nearshore:** pass at depths 100 and 150; fails on duplicates at 200 (11.5 % vs 4.5 %).
* **HVAC:** fails on yield at every depth (74 vs 89 valid at depth 100).
* **fintech:** fails on relevance (25 % vs 56.7 %) and on invalid records.
* **meddevice:** fails on relevance (0 % vs 17.5 %).

**Decision:** `low` is **rejected**. `OpenAi:ReasoningEffort` (Prospecting) stays **unset**, so the deployment default applies. The setting exists per operation and can be changed later without a deploy.

**Other findings:**
* Default effort often spends the entire output on reasoning and returns no companies (33 of 56 batches). In production `MaxStaleBatches` (6) stops such runs, but every empty batch is still paid.
* AI-only research runs out of new, relevant companies for niche ICPs well before depth 100–200. Depth is a **maximum analyzed**, never a promised result count; the UI says so.

**Measured AI cost per search (default effort):**

| Depth | Batches | Cost | Tokens |
|---|---|---|---|
| 100 | 7 | $0.055 | 33k |
| 150 | 10 | $0.078 | 48k |
| 200 | 14 | $0.109 | 67k |

## 6. Profitability scenarios

**Assumptions:**
* AI-powered searches at plan depth [measured]. The rest of the token allowance is used by chat and agents at the discovery rate of $1.64 per 1M, a worst case: gpt-4o-mini chat is cheaper.
* Half the searches classic. SerpAPI calls per search: 15 / 23 / 30 at depth 100 / 150 / 200, from depth paging with 1.5× over-fetch [estimated], at $0.015 per call (SerpAPI Developer plan).
* Signals: about $7.20 per active monitor per month [estimated].
* Infrastructure = the target allocation × utilization [target, not measured].
* Stripe fee 2.9 % + $0.30 included.
* "Capped" applies the Enforced internal budgets (AI 8/20/50, data 5/12/30); "uncapped" is what the demand would cost without them.

| Plan | Util | Billing | AI demand | AI capped | Data demand | Data capped | Infra (target) | Cost capped | Margin capped | Margin if uncapped |
|---|---|---|---|---|---|---|---|---|---|---|
| Starter | 25% | monthly | $2.06 | $2.06 | $6.10 | $5.00 | $0.75 | $7.81 | 86.8% | 85.4% |
| Starter | 25% | annual | $2.06 | $2.06 | $6.10 | $5.00 | $0.75 | $7.81 | 84.7% | 82.9% |
| Starter | 50% | monthly | $4.11 | $4.11 | $12.21 | $5.00 | $1.50 | $10.61 | 83.3% | 74.2% |
| Starter | 50% | annual | $4.11 | $4.11 | $12.21 | $5.00 | $1.50 | $10.61 | 80.2% | 68.8% |
| Starter | 75% | monthly | $6.17 | $6.17 | $18.31 | $5.00 | $2.25 | $13.42 | 79.7% | 62.9% |
| Starter | 75% | annual | $6.17 | $6.17 | $18.31 | $5.00 | $2.25 | $13.42 | 75.8% | 54.6% |
| Starter | 100% | monthly | $8.22 | $8.00 | $24.41 | $5.00 | $3.00 | $16.00 | 76.5% | 51.6% |
| Starter | 100% | annual | $8.22 | $8.00 | $24.41 | $5.00 | $3.00 | $16.00 | 71.7% | 40.5% |
| Professional | 25% | monthly | $8.21 | $8.21 | $31.31 | $12.00 | $2.00 | $22.21 | 85.8% | 76.1% |
| Professional | 25% | annual | $8.21 | $8.21 | $31.31 | $12.00 | $2.00 | $22.21 | 83.1% | 71.0% |
| Professional | 50% | monthly | $16.42 | $16.42 | $62.62 | $12.00 | $4.00 | $32.42 | 80.7% | 55.2% |
| Professional | 50% | annual | $16.42 | $16.42 | $62.62 | $12.00 | $4.00 | $32.42 | 76.7% | 44.9% |
| Professional | 75% | monthly | $24.63 | $20.00 | $93.94 | $12.00 | $6.00 | $38.00 | 77.9% | 34.4% |
| Professional | 75% | annual | $24.63 | $20.00 | $93.94 | $12.00 | $6.00 | $38.00 | 73.2% | 18.7% |
| Professional | 100% | monthly | $32.85 | $20.00 | $125.25 | $12.00 | $8.00 | $40.00 | 76.8% | 13.5% |
| Professional | 100% | annual | $32.85 | $20.00 | $125.25 | $12.00 | $8.00 | $40.00 | 71.9% | -7.4% |
| Business | 25% | monthly | $24.62 | $24.62 | $106.88 | $30.00 | $5.00 | $59.62 | 85.1% | 69.7% |
| Business | 25% | annual | $24.62 | $24.62 | $106.88 | $30.00 | $5.00 | $59.62 | 82.2% | 62.9% |
| Business | 50% | monthly | $49.23 | $49.23 | $213.75 | $30.00 | $10.00 | $89.23 | 79.2% | 42.3% |
| Business | 50% | annual | $49.23 | $49.23 | $213.75 | $30.00 | $10.00 | $89.23 | 74.7% | 28.7% |
| Business | 75% | monthly | $73.85 | $50.00 | $320.62 | $30.00 | $15.00 | $95.00 | 78.0% | 15.0% |
| Business | 75% | annual | $73.85 | $50.00 | $320.62 | $30.00 | $15.00 | $95.00 | 73.3% | -5.5% |
| Business | 100% | monthly | $98.46 | $50.00 | $427.50 | $30.00 | $20.00 | $100.00 | 77.0% | -12.4% |
| Business | 100% | annual | $98.46 | $50.00 | $427.50 | $30.00 | $20.00 | $100.00 | 72.0% | -39.7% |

**Excluded costs:**
* support and onboarding;
* taxes;
* Azure Communication Services e-mail (≈ $0.25 per 1k, i.e. $2.50 at Business 10k);
* storage;
* Nexa platform overhead;
* the cost of failed payments and refunds.

## 7. Conclusions (Phase 6.1)

1. **Margin.** With the Enforced budgets, margin stays ≥ 76.5 % monthly and ≥ 71.7 % annual at 100 % use; the stated targets are about 80 % monthly and 75 % annual.
   * Monthly falls below 80 % from about 75 % utilization on every plan, because of the Stripe fee and the infrastructure target.
   * Annual falls below 75 % from about 75 % utilization (73.2 %–73.3 % at 75 %).
2. **The external-data budget is the binding constraint, and advertised allowances cannot all be delivered at high use:**
   * **Signals:** the data budget funds about 0.7 / 1.7 / 4.2 monitors evaluated daily, against 3 / 15 / 50 advertised.
   * **Classic searches:** 25 / 100 / 300 at full depth cost about $5.6 / $34.5 / $135 in SerpAPI, against budgets of $5 / $12 / $30.
   * In Enforced, provider calls stop at the budget (`BILLING_USAGE_LIMIT_EXCEEDED`). Customers would see searches and monitors stop while allowances remain.
3. **Token sustainability.** At the discovery rate, the AI budget funds about **4.9M of 5M / 12.2M of 20M / 30.4M of 60M** tokens.
   * Starter is sustainable.
   * Professional and Business are not, if the whole allowance is spent on gpt-5-mini research.
   * With a chat-heavy mix (gpt-4o-mini at ≈ $0.15 / $0.60 per 1M) the full allowance fits easily.
   * Proposal (unpublished, nothing changed): keep the allowances, but make research tokens count at a model weight of about 2× in Nexa `ai_model_pricing`, so 1 gpt-5-mini token = 2 billable tokens. Alternatively, lower Business to 30M and Professional to 12M.
4. **AI-powered search at plan depth is cheap.** 25 / 100 / 300 searches cost about $1.4 / $7.8 / $32.7, inside the AI budgets.

## 8. Free trial cost [estimated]

* **Worst case:**
  * AI ≈ $0.82: 5 searches at depth 100 plus the rest of the 500k tokens.
  * Data ≈ $4.48: 5 classic searches ≈ $1.13 plus 1 monitor for 14 days ≈ $3.36.
  * Infrastructure ≈ $1.40.
  * Total ≈ **$6.7 per fully used trial**.
* **Internal caps** on the trial plan: AI $1.25, data $5.00. Maximum ≈ $6.25 plus infrastructure.
* **Payback:** the trial pays back if about 1 in 12 fully used trials converts to Starter (first month $79 − cost).

## 9. Credit packs and add-ons [estimated, worst case]

| Pack | Price | Worst-case cost | Margin |
|---|---|---|---|
| Searches 25 | $19 | $13.97 | 22.0 % |
| Searches 100 | $59 | $55.90 | 1.8 % |
| Searches 300 | $149 | $167.70 | −15.7 % |
| E-mails 5,000 | $19 | $1.25 | 88.9 % |
| AI Boost 5M | $19 | $8.21 | 52.3 % |
| AI Boost 15M | $49 | $24.64 | 46.2 % |
| AI Boost 50M | $149 | $82.15 | 41.8 % |
| AI Boost 100M | $249 | $164.30 | 31.0 % |

* **Search packs:** worst case = classic search at depth 200 (AI $0.109 + 30 SerpAPI calls = $0.559). AI-powered only at depth 200 = $0.109 per search → 25 = $2.7 (84 % margin).
* **Search credits do not raise the data budget.** Classic searches paid by credits can therefore be blocked by the plan's data budget: deliverability gap.
* **AI Boost:** each grant carries its own cost budget (`credit_grants.cost_budget_usd`), so purchased tokens stay deliverable after the plan's AI budget is used.
* **Additional user ($49/mo) and storage 25 GB ($15/mo):** no variable provider cost [estimated > 90 %].

**Not profitability-validated:** search packs and AI Boost. They stay **unpublished** (see `leadsphere-publication-readiness.md`).

## 10. Phase 6.2: approved matrix, actual tokens [measured cost rates, estimated mix]

Method: `prof2.py` (job scratch, factor 1.6 for bounded recovery). Gross margin = (price − direct delivery cost) / price.
Direct cost = AI provider + monitor data (SerpAPI) + e-mail + infrastructure target. **Card fees, commissions, support, CAC and opex are shown separately and are not in the margin.**

* **Tokens are actual provider tokens, 1:1:** no multipliers, no AI Credits, no per-model rates. Research (gpt-5-mini, ≤ $1.90 / 1M observed) and chat / agents (gpt-4o-mini, ≤ $0.60 / 1M) draw on the same `ai.tokens.monthly` pool.
* **Monitors are weekly** (`leadsphere.signals.interval_days.min` = 7): ≈ $0.12 per evaluation, ≈ $0.60 per monitor per month.
* **Classic web search is not part of any plan** (`leadsphere.search.classic.monthly` = 0, rollout planned); AI Market Search is the default mode.
* **Internal AI budgets** (`leadsphere.ai.budget.monthly`) are sized so the advertised tokens are always deliverable, even if every token were research: 9.5 / 38 / 114 USD. The budget therefore never blocks an advertised allowance.

### 10.1 Plans at 100 % use (all allowances consumed together)

| Plan | Pattern | Direct cost | Monthly margin (≥ 75 %) | Annual margin (≥ 70 %) | Card fee m / y |
|---|---|---|---|---|---|
| Starter $79 / $756 | representative | $7.99 | 89.9 % | 87.3 % | $2.59 / $1.85 |
| Starter | worst reachable | $9.66 | **87.8 %** | **84.7 %** | |
| Professional $199 / $1,908 | representative | $29.03 | 85.4 % | 81.7 % | $6.07 / $4.64 |
| Professional | worst reachable | $35.44 | **82.2 %** | **77.7 %** | |
| Business $499 / $4,788 | representative | $93.74 | 81.2 % | 76.5 % | $14.77 / $11.60 |
| Business | worst reachable | $112.05 | **77.5 %** | **71.9 %** | |

* **Worst reachable** = every included search at full depth at the highest observed research rate (with 1.6× recovery tokens) and every remaining token at the gpt-4o-mini output price. All thresholds pass.
* **All tokens on research** (not reachable with plan searches alone: 100 % of searches uses 1.33M / 7.6M / 32M research tokens): Starter 81.7 % / 77.1 %, Professional 74.1 % / 67.6 %, Business 70.2 % / 62.8 %. It becomes reachable only if purchased search packs consume plan tokens; that extra cost is paid by the pack (§10.3). It is a **configuration risk** (e.g. moving chat to a more expensive model), not a pricing gap.
* Representative usage at 25 / 50 / 75 % is in `prof2_out.md`; margins rise as usage falls.

### 10.2 Free trial

* Worst case: AI $0.65 (all-research $0.95), monitor $0.24, infrastructure $1.40 → **$2.29** per fully used trial ($2.59 all-research).
* The trial AI budget ($1.25) covers the full 500k tokens even as research. No classic search in the trial.

### 10.3 One-time packs and recurring add-ons (worst case, threshold 60 %)

| Add-on | Price | Direct cost | Margin | Card fee | ≥ 60 % |
|---|---|---|---|---|---|
| AI searches 25 / 100 / 300 | $39 / $129 / $349 | $5.06 / $20.24 / $60.72 | 87.0 / 84.3 / 82.6 % | $1.43 / $4.04 / $10.42 | yes |
| E-mails 5,000 | $19 | $1.25 | 93.4 % | $0.85 | yes |
| Additional user (monthly) | $49 | $1.00 [est.] | 98.0 % | $1.72 | yes |
| Storage 25 GB (monthly) | $15 | $1.02 [est.] | 93.2 % | $0.73 | yes |
| AI Boost 5M / 15M / 50M / 100M, chat / agents | $19 / $49 / $149 / $249 | $3 / $9 / $30 / $60 | 84.2 / 81.6 / 79.9 / 75.9 % | | yes |
| AI Boost, same, tokens spent on research | | $9.50 / $28.50 / $95 / $190 | **50.0 / 41.8 / 36.2 / 23.7 %** | | **NO** |

* Search-pack cost = the search's research tokens at the deepest plan depth (200) and worst rate. The tokens themselves come from the plan pool; the pack price covers their cost.
* **AI Boost is not sustainable as approved.** The research case is reachable: the plan tokens are used on chat, then searches draw on purchased Boost tokens. Each Boost grant carries a dedicated provider budget of $2 / 1M (5M → $10 … 100M → $200), so purchased tokens stay deliverable, but at research rates the 60 % target fails. Options for the owner:
  a. price at the worst rate: ≈ $24 / $71 / $238 / $475;
  b. keep the prices and reduce tokens: ≈ 4M / 10.3M / 31.4M / 52.4M;
  c. restrict Boost tokens to chat / agents (research would then need plan tokens or search packs).
  AI Boost stays **unpublished**. **Superseded in Phase 7 (§12): repriced to $25 / $75 / $249 / $499.**

## 11. Phase 6.2 discovery benchmark (bounded recovery, variant B) [measured]

4 ICPs × 2 runs, gpt-5-mini, default effort; 6.1 prompt kept, recovery of empty batches bounded to one retry.

| | 6.1 default | Variant B (shipped) |
|---|---|---|
| Successful batches | 23 / 56 (41 %) | 38 / 56 (68 %) |
| Companies returned | 341 | 561 |
| Cost | $0.44 | $0.70 (same cost per company) |
| Tokens per search | 1.0× | 1.6× (used as the recovery factor in §10) |
| Duplicates within a run | 0 | 17 (removed by the production name / domain dedup) |
| Relevance (LLM judge sample) | 41 / 150 (27 %) | 48 / 160 (30 %) |

* Run-to-run variance is high (first-attempt success also rose, 32 vs 23).
* Per ICP: Fintech Iberia relevance fell (37.5 % vs 56.7 %); HVAC scored 0 % in both (a judge limitation, not a product result).
* A stricter prompt variant (A) was tried and rejected: 21 of 30 batches came back empty.

## 12. Phase 7: final LeadSphere decisions, full combination regression [measured rates, estimated mix]

Model: `p7_prof.py` (job scratch). Rates and factors:

| Input | Value |
|---|---|
| Research (gpt-5-mini) | $1.90 per 1M (highest measured); ceiling $2.00 |
| Chat / agents (gpt-4o-mini) | $0.60 per 1M |
| Tokens per search at depth 100 / 150 / 200 | 33,290 / 47,558 / 66,580, × 1.6 recovery |
| Monitors | $0.60 per month each |
| E-mail | $0.25 per 1k |
| Additional user | $1 [est.] |
| Infrastructure | $3 / $8 / $20 |

Card fees are shown, not deducted. Thresholds: monthly 75 %, annual 70 %, add-ons 60 %.

### 12.1 AI Boost v2 (approved prices, actual tokens 1:1, dedicated provider budget $2 per 1M)

| Pack | Price | Chat / agents | All research ($1.90) | At the $2.00 ceiling | Card fee |
|---|---|---|---|---|---|
| 5M | $25 | 88.0 % | **62.0 %** | 60.0 % | $1.03 |
| 15M | $75 | 88.0 % | **62.0 %** | 60.0 % | $2.48 |
| 50M | $249 | 88.0 % | **61.85 %** | 59.84 % (short $0.40) | $7.52 |
| 100M | $499 | 88.0 % | **61.92 %** | 59.92 % (short $0.40) | $14.77 |

* At the highest **measured** research rate every pack passes 60 %.
* At the ceiling rate (the dedicated budget, $2 per 1M) the two large packs miss by $0.40 each. The owner must confirm which rate is the reference.
* The packs stay unpublished; their new price versions exist with Stripe test prices.

### 12.2 Plans

| Plan | Worst reachable with included searches m / y | All tokens on research m / y | Shortfall m / y | Price needed m / y |
|---|---|---|---|---|
| Starter $79 / $756 | 87.8 / 84.7 % | 81.7 / 77.1 % | — | — |
| Professional $199 / $1,908 | 82.2 / 77.7 % | **74.1 / 67.6 %** | $1.80 / $3.85 | $206.20 / $171.83 per month |
| Business $499 / $4,788 | 77.5 / 71.9 % | **70.2 / 62.8 %** | $23.75 / $28.80 | $594 / $495 per month |

### 12.3 Is "all tokens on research" reachable? (§5)

Paths reviewed in Leadsphere-Api and Leadsphere-Prospecting:

| Path | Spends research tokens | Bounded by | Reachable without paying more? |
|---|---|---|---|
| Included AI market searches | yes (gpt-5-mini) | `search.market.monthly` 25 / 100 / 300 | no (covered by §12.2 "worst reachable") |
| Purchased search packs | yes | the pack, which is paid | needs 68 / 162 / 263 extra searches to exhaust the pool, so the pack pays for it (§12.4) |
| AI agents creating searches | yes | the same `SearchService.CreateAsync`, metered as searches | no |
| Automated discovery (research agent) | yes | metered as searches | no |
| Signal / monitor evaluation | no AI (SerpAPI data only) | monitors | — |
| Contacts-only / classic runs | no research | `search.classic.monthly` = 0 | — |
| **Search pretest (preview)** | yes (≈ 1 batch of 5 companies, about 2–7k tokens [est.]) | **before Phase 7: nothing** (a pretest returned the search to Pending, so it could be repeated without limit) | **yes, before the fix** |

**Fix (Leadsphere-Api 5f514c7):**
* A pretest is allowed once per search. A second pretest returns `409`.
* A classic pretest requires an included classic allowance.

**Residual path:** a script that repeats create → pretest → delete. Exhausting Professional's pool this way needs thousands of pretests per month. It is reachable in principle, so the Professional and Business conflict stays open.

**Alternatives for the owner** (no price or allowance was changed):
* **(a)** cap pretests per month at the included searches (needs an additive LeadsphereDB column);
* **(b)** make a pretest consume a search;
* **(c)** run pretests on gpt-4o-mini;
* **(d)** price changes as in §12.2.

Starter passes even with all tokens on research.

### 12.4 Combination regression

* **1,008 combinations** were evaluated: 3 plans × monthly / annual × 7 search-pack sets (none, 25, 100, 300, 300 + 300, 100 + 300, 4 × 25) × 6 AI Boost sets (none, 5M, 15M, 50M, 100M, 2 × 100M) × extra users (0 / 2) × e-mail packs (0 / 1). One month, one-time packs fully consumed in that month (worst case).
* Thresholds were applied to the weighted total and to each add-on's incremental margin. **0 combinations fail.**
* Search packs at depth 200: 87.0 / 84.3 / 82.6 %.
* Search packs never add tokens. A purchase can exceed the searches the token balance can run, for example Starter with a 300 pack and no Boost can run only 93 searches. The customer UI and the catalog description state this restriction in English and Spanish.
* E-mails 5,000: 93.4 %. Additional user: 98.0 % [est.].
* Storage 25 GB and classic search stay unpublished and unavailable.

## 13. Phase 7.1: AI Boost final prices, utilization sweep, subscription judged separately (2026-12-06)

Unchanged commercial decisions: plan prices $79/$756, $199/$1908, $499/$4788; allowances 5M/20M/60M tokens, Enterprise custom; search packs $39/$129/$349; classic search 0; storage unpublished; actual tokens 1:1 (no weights, no AI Credits). Model: `p71_prof.py` (job workspace, same cost rates as §12). Class: **estimated** from measured cost rates.

### 13.1 AI Boost at the final prices (reference cost $2.00 per 1M tokens, Stripe fee 2.9% + $0.30)

| Pack | Price | Margin on chat mix | Margin on research mix | Margin at the $2/M ceiling | Result (≥ 60%) |
|---|---|---|---|---|---|
| AI Boost 5M | $25 (superseded by $29 in Phase 8, §14) | 88.0% | 62.0% | **60.0%** | ✅ (at the limit) |
| AI Boost 15M | $79 | 88.6% | 63.9% | 62.0% | ✅ |
| AI Boost 50M | $259 | 88.4% | 63.3% | 61.4% | ✅ |
| AI Boost 100M | $519 | 88.4% | 63.4% | 61.5% | ✅ |

No pack falls below 60%, so no shortfall is reported and no price was raised. The 5M pack is exactly at the threshold at the ceiling rate: any future rise of the reference cost above $2/M makes it the first to fall below. They stay **unpublished** until the owner publishes them (price versions are in the dev catalog, Stripe test prices exist; see script 011).

### 13.2 Plans at 25 / 50 / 75 / 100 % utilization and at the maximum reachable

Required margin: 75% monthly, 70% annual.

| Plan | Billing | Price | 25% | 50% | 75% | 100% | Subscription only, all tokens on research (maximum reachable) | Verdict |
|---|---|---|---|---|---|---|---|---|
| Starter | monthly | $79 | 94.1% | 92.0% | 89.9% | 87.8% | 81.8% | ✅ |
| Starter | annual | $63/mo | 92.6% | 90.0% | 87.3% | 84.7% | 77.2% | ✅ |
| Professional | monthly | $199 | 92.5% | 89.1% | 85.6% | 82.2% | **74.1%** (cost $51.47, shortfall $1.72) | ❌ |
| Professional | annual | $159/mo | 90.7% | 86.3% | 82.0% | 77.7% | **67.6%** (shortfall $3.77) | ❌ |
| Business | monthly | $499 | 91.4% | 86.8% | 82.2% | 77.5% | **70.2%** (cost $148.47, shortfall $23.72) | ❌ |
| Business | annual | $399/mo | 89.2% | 83.5% | 77.7% | 71.9% | **62.8%** (shortfall $28.77) | ❌ |

(At 100 % use of every allowance each plan passes. The failing case is the extreme path below.)

**The failing path.** The customer spends **all** the plan's tokens on research. Each research execution consumes one search. The plan's search allowance covers only part of the executions that the tokens could fund, so the customer buys **search packs** to keep researching. The subscription's own margin is then computed with the extra provider cost of those executions attributed to it.

| Plan | Search packs needed to fund all tokens on research | Minimum price (monthly) | Minimum price (annual per month) |
|---|---|---|---|
| Professional | 3 × 25 + 1 × 100 ($246) | **$205.87** (+$6.87) | **$171.56** (+$12.56) |
| Business | 1 × 300 ($349) | **$593.87** (+$94.87) | **$494.89** (+$95.89) |

Alternative with prices unchanged: lower the token allowance so that the same path passes. Tokens fundable at the required margin with the current search allowances: Professional ≈ 19.1M monthly / 18.0M annual (today 20M), Business ≈ 47.5M monthly / 44.8M annual (today 60M).

### 13.3 Subscription and add-ons judged separately

* **Add-ons stand on their own** (each must clear 60%): search packs 87.0% / 84.3% / 82.6% at 2× the measured depth; e-mails 5,000 at 93.4%; additional user 98.0%; AI Boost see 13.1. All pass.
* **Combined view.** Re-running the 1,008 combinations at 100% utilization (4,032 scenarios over 25/50/75/100%): **0 failing**. When the customer buys packs, the pack's own margin pays for the extra executions, so the *combination* clears the threshold in every scenario (for example Professional + 3 × 25 + 1 × 100 packs: 88.4% combined).
* **Subscription alone.** Judged on its own (as the owner asked in Phase 7.1), Professional and Business fail the extreme path above. This is a **commercial publication blocker for the Professional and Business plans** until the owner chooses: raise the price to the minimum above, lower the token allowance, or accept the margin on that path. Starter passes. Nothing was changed.

### 13.4 Configuration checks

A check consumes tokens from the customer's allowance (≤ 2,200 per call at the 700-token output cap), never a search, and is rate limited to 30 per hour per organization: at most 21,600 calls a month, i.e. 47.5M tokens, at ≤ $0.60 per 1M on gpt-4o-mini ≈ $28.51 per month at the absolute cap. It draws from the customer's own allowance, so it exhausts the allowance rather than adding uncovered cost. Realistic use is a small fraction of that.

## 14. Phase 8: final AI Boost 5M price ($29) and terminology (2026-12-07)

**Owner decision (Phase 8).** AI Boost 5M changes from $25 to **$29**; 15M $79, 50M $259 and 100M $519 are unchanged. Subscription prices and token allowances are unchanged (Starter $79/$756 · 5M, Professional $199/$1,908 · 20M, Business $499/$4,788 · 60M, Enterprise custom). Implemented as an immutable price version by `scripts/billing/012-billing-leadsphere-ai-boost-5m-v3.sql`; the $25 version is closed and kept; existing purchases and balances keep the version they were bought at; the new price stays unpublished.

### 14.1 Final AI Boost margins (token-only, reference cost $2.00 per 1M actual tokens)

| Pack | Price | Token cost at reference | Token-only margin at the ceiling | Chat mix ($0.60/M) | Research mix ($1.90/M) | Result (≥ 60%) |
|---|---|---|---|---|---|---|
| AI Boost 5M | **$29** | $10 | **65.52%** | 89.66% | 67.24% | ✅ |
| AI Boost 15M | $79 | $30 | 62.03% | 88.61% | 63.92% | ✅ |
| AI Boost 50M | $259 | $100 | 61.39% | 88.42% | 63.32% | ✅ |
| AI Boost 100M | $519 | $200 | 61.46% | 88.44% | 63.39% | ✅ |

The token-only margin does not depend on utilization (tokens are consumed 1:1 at a constant cost per token), so the 25 / 50 / 75 / 100% sweep leaves these figures unchanged; utilization matters for the subscriptions (§13.2).

**Other attributable direct cost, disclosed separately (not part of the approved threshold definition).** The threshold definition in this document shows card fees but does not deduct them. If the Stripe fee (2.9% + $0.30 per charge) were deducted from the margin at the ceiling rate, the packs would show: 5M **61.58%** (fee $1.14), 15M 58.75% (fee $2.59), 50M 58.37% (fee $7.81), 100M 58.51% (fee $15.35). The three larger packs would then fall below 60%. This is information for the owner's final commercial review, not a change to the approved thresholds.

### 14.2 Terminology correction (Professional and Business)

The extreme research-consumption margins for Professional (74.1% monthly, 67.6% annual) and Business (70.2% monthly, 62.8% annual) **do not fall below 60%**. They fall below the **approved subscription targets of 75% monthly and 70% annual** (the 60% threshold applies to add-ons). Earlier wording that said these plans "miss the 60% floor" was imprecise and is corrected in every document.

**Status: not resolved.** The owner decided to keep the current prices and allowances and to evaluate actual usage during ObserveOnly. The issue stays documented as a **commercial publication gate** for Professional and Business. ObserveOnly results do not prove that the maximum permitted consumption is profitable: the owner makes the final commercial decision before publication. No weighted tokens, AI Credits, model multipliers or hidden limits are introduced.
