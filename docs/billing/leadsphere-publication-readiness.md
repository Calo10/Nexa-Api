# LeadSphere publication readiness (Phase 6.1)

**Verdict: NOT ready to publish.** Plans and add-ons stay unpublished. Prices and allowances were not changed.

## Blocking issues

1. **The external-data budget cannot fund the advertised monitors and classic searches.**
   * Data budget of $5 / $12 / $30, against an estimated demand at 100 % use of ≈ $24 / $125 / $428.
   * Signals alone cost ≈ $7.20 per monitor per month.
   * In Enforced, provider calls stop at the budget, so customers lose searches and monitors they paid for.
   * Alternatives (quantified):
     a. **Signal cadence.** Weekly instead of daily ≈ $1.03 per monitor per month. The data budget then funds ≈ 5 / 12 / 29 monitors, still below 15 / 50 for Professional / Business.
     b. **Cut the advertised monitors** to 1 / 2 / 4 (daily) or 5 / 12 / 29 (weekly).
     c. **Raise the data budgets** to fund the promise: Professional ≈ $125, Business ≈ $428. Margin would fall to ≈ 13 % / −12 %, so this is not viable.
     d. **Default to AI-powered search** (no SerpAPI: depth 200 ≈ $0.11 AI) and limit classic search to the data budget.
   * Recommended: **a + b (weekly) + d.**
2. **Token allowance versus AI budget.** At the gpt-5-mini research rate, Professional and Business can use only 12.2M of 20M and 30.4M of 60M tokens.
   * Alternatives:
     a. Weight research tokens 2× in Nexa `ai_model_pricing`.
     b. Lower the allowances to 12M / 30M.
     c. Raise the AI budgets to $33 / $99 (margin ≈ 70 % / 70 %).
   * Recommended: **a.**
3. **Search packs** at worst-case classic depth 200 give 22 % / 2 % / −16 % margin, and search credits do not carry a data budget.
   * Alternatives:
     a. Packs count AI-powered searches only (≈ 84 % margin at the current prices).
     b. Reprice for classic searches: ≈ $0.56 per search ÷ 0.2 → about $2.80 per search.
   * AI Boost margins are 31–52 % at the research rate; they reach ≥ 80 % only with the 2× weighting (2a).
4. **Annual pricing** reaches 73–75 % at ≥ 75 % utilization, against the 75 % target. Accept it, or reduce the annual discount from 20 % to 15 %.

## Not blocking (ready)

* Depth enforcement (backend and prospecting), atomic capacity, provider metering with fail-closed pricing, the trial flow and abuse protection.
* System e-mail separation; image generation gated (`ai.images.enabled`, no plan includes it, so it is unavailable).
* Nexa-Web admin pages for trials and providers; Leadsphere-Web pricing, trial, usage and credits UI (en/es).

## Before publishing (owner)

1. Decide on 1–4 above.
2. Apply the decisions in Nexa (catalog versions, unpublished).
3. Re-run the profitability script.
4. Run Stripe test-clock E2E for trial conversion and packs.
5. Switch the modes to ObserveOnly for 2 weeks, then Enforced.
6. Publish.
