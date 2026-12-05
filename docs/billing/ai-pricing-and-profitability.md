# AI deployments, model pricing and profitability

This document covers the AI deployment inventory, the verified prices loaded into `ai_model_pricing` (seed `scripts/billing/004-billing-ai-model-pricing-azure.sql`), and the financial check of token packages against internal AI budgets.

Everything here was gathered read-only on 2026-12-05: Azure resource metadata and app-setting names, plus code in all Nexa, NextHire and LeadSphere repos. No keys or secret values were read or printed.

## 1. Azure inventory

There is a single live AI resource: **`nexa-open-ai`**.
- Subscription: NEXA Azure subscription, resource group `NexaResourceGroup`.
- Kind: classic Azure OpenAI (`OpenAI`), S0, region **centralus**.
- There is no live Foundry (AIServices) account or hub. Two Foundry accounts in the Pay-As-You-Go subscription are soft-deleted: `carlo-momld0a9-swedencentral` and `cretiveoneagentsimualto-resource`.

Deployment names are **not** model names. The billing API must receive both the base model and the deployment.

| Deployment | Underlying model | Version | Deployment type | Capacity | Consumers |
|---|---|---|---|---|---|
| `whatsapp-bot` | gpt-4o-mini | 2024-07-18 | GlobalStandard (data processed globally) | 250K TPM | **NextHire**: agent chat (`Services/AiAgentService.cs:716-760`), WhatsApp replies (`Services/WhatsAppAiService.cs:18-56`), lead fit scoring (`Services/Sourcing/SourcingLeadFitScoringAgent.cs:101`), workflow AI (`WorkflowAutomation/Providers/WorkflowAIService.cs:44-84`), ad image prompts (`Services/MetaAdsService.cs:3210-3265`). Also LeadSphere Prospecting (prod). |
| `doc-analyzer` | gpt-4.1-mini | 2025-04-14 | GlobalStandard | 100K TPM | **Nexa** Document Function resume analysis (`Services/AzureOpenAiAnalyzer.cs:24-118`, REST api-version 2024-06-01) |
| `leadsphere-discovery` | gpt-5-mini (reasoning) | 2025-08-07 | GlobalStandard | 150K TPM | LeadSphere Prospecting **dev** only |
| `ads-image-generator` | unknown | – | – | – | NextHire and LeadSphere ad image generation. The deployment does not exist in any live account (it was on the soft-deleted Sweden Central account), so image generation is most likely broken. |
| `gpt-4o-mini` (used as a deployment name) | – | – | – | – | Fallback value in NextHire code and the effective value in LeadSphere-Api settings. It does not exist. |

SDKs and API versions:
- NextHire-Api uses `Azure.AI.OpenAI` 2.1.0 (`AzureOpenAIClient.GetChatClient(deployment).CompleteChatAsync`) with the SDK's default API version.
- The Document Function, LeadSphere-Api and Prospecting call the REST API through HttpClient.
- No call site streams, uses embeddings, uses the Responses API, or uses Foundry agents.

### Usage response structures

`Azure.AI.OpenAI` 2.1.0 (`ChatCompletion.Usage`):
- `InputTokenCount`: `prompt_tokens`, **including cached tokens**.
- `OutputTokenCount`: `completion_tokens`, **including reasoning tokens**.
- `InputTokenDetails.CachedTokenCount` and `OutputTokenDetails.ReasoningTokenCount`.

REST JSON:
```json
"model": "gpt-4o-mini-2024-07-18",
"usage": { "prompt_tokens": N, "completion_tokens": N, "total_tokens": N,
  "prompt_tokens_details": { "cached_tokens": N },
  "completion_tokens_details": { "reasoning_tokens": N } }
```
The `*_details` objects only appear with API versions 2024-10-21 and later. At `2024-06-01` (doc-analyzer) they are probably absent.

### How products must report AI usage

1. Call `POST v1/internal/billing/orgs/{org}/products/nexthire/ai/reserve` with an estimate.
2. After the model call, send `POST .../ai/usage` with:
   - `provider = "azure-openai"`
   - `model` = the **base model** (`gpt-4o-mini`, `gpt-4.1-mini`)
   - `deployment` = the deployment name
   - `inputTokens = prompt_tokens` (includes cached)
   - `cachedInputTokens = prompt_tokens_details.cached_tokens`
   - `outputTokens = completion_tokens` (includes reasoning)
   - `reasoningTokens` (informational only; it is not added again)
   - `rawUsage` = the full `usage` object
3. Leave `Billing:Ai:InputTokensIncludeCached = true` (the default), which matches Azure OpenAI.

### Gaps found (must be fixed in the products before billing AI)

1. **Only one call site reads real usage.** That is NextHire agent chat, and it stores only the input+output sum. These record nothing:
   - WhatsApp replies, fit scoring, workflow AI and ad prompts in NextHire
   - the Document Function
   - Prospecting
   NextHire also records **estimates** for agent playbook runs that never call a model.
2. **No call site reads `cached_tokens` or `reasoning_tokens`**, and none reports the deployment or the response model.
3. **`whatsapp-bot` serves NextHire, LeadSphere and Prospecting.** Spend per product cannot be split from Azure metrics; it requires app-level metering through this API.
4. **LeadSphere-Api AI settings in Azure still point to a placeholder endpoint**, `https://your-resource.openai.azure.com`, with the `gpt-4o-mini` deployment, which does not exist. Those calls most likely fail.
5. **Security:** `Nexa-Document-Function/DocumentService.Functions/appsettings.json` is tracked in git and contains what looks like a real Azure OpenAI key (not a placeholder; the value was not printed). **Rotate the key and move it to configuration or Key Vault.** This repo is outside the scope of this phase, so it was not modified.

## 2. Verified prices (seed 004)

Source: **Azure Retail Prices API**, queried 2026-12-05.
- Filter: `serviceName = 'Foundry Models'`, `productName = 'Azure OpenAI'`, `armRegionName = 'centralus'`, Global (`glbl`) meters, USD.
- These are retail list prices, without enterprise discounts.

| Model (version) | Deployment type | Input / 1M | Cached input / 1M | Output / 1M | Effective from | Seeded rows |
|---|---|---:|---:|---:|---|---|
| gpt-4o-mini (2024-07-18) | Global Standard | $0.15 | $0.075 | $0.60 | 2025-12-01 | base model, and `whatsapp-bot` |
| gpt-4.1-mini (2025-04-14) | Global Standard | $0.40 | $0.10 | $1.60 | 2025-11-01 | base model, and `doc-analyzer` |

**Not seeded, because the price could not be verified:**
- **gpt-5-mini 2025-08-07, Global Standard.** The API only returned *priority processing* meters (input $0.45, cached $0.045, output $3.60 per 1M), which are not the standard deployment's price.
  - To configure it, an admin needs the official standard Global price and then calls `POST v1/admin/billing/ai/model-pricing` with `provider=azure-openai`, `model=gpt-5-mini`, `deployment=leadsphere-discovery`.
- **`ads-image-generator`.** The model is unknown and the deployment does not exist.

Behaviour that is guaranteed and covered by tests:
- Raw tokens are stored separately from billable tokens in `ai_usage_events`.
- Normalization weights stay **1/1/1**, so billable tokens equal raw tokens; any other weighting is a commercial decision.
- Cached input is counted **once** and priced at the cached rate. Reasoning tokens are part of output and are not added again (`VerifiedPricingTests`).
- A new price is inserted as a new version (`effective_from` / `effective_to`). Past events keep the price they were rated with.
- A model without pricing gets `422 model_pricing_missing`; it is never priced at zero.
- **Missing AI budget fails safe.** Changed in this phase: a plan without `ai.budget.monthly` now means a budget of 0, not unlimited (`AiBudgetProtectionTests`).
- **Purchased credits cannot bypass cost protection.** A credit grant only carries its own cost budget. Credits without a budget cannot pay for cost-bearing calls (`Purchased_credits_cannot_bypass_the_cost_budget`, a database integration test).

## 3. Profitability

The cost assumptions use the verified Global Standard prices above. The token mixes are illustrative. The Stripe fee of 2.9% + $0.30 is the **standard US card rate, an assumption**; the account's real rate was not verified.

**Cost of 1M tokens:**

| Model | 80% input / 20% output | 60% input / 20% cached / 20% output | 100% output (worst case) |
|---|---:|---:|---:|
| gpt-4o-mini | $0.24 | $0.225 | $0.60 |
| gpt-4.1-mini | $0.64 | $0.58 | $1.60 |

**Monthly plans: full allowance cost vs the internal budget:**

| Plan | Tokens/month | Budget | Budget per 1M | Cost of full use, gpt-4o-mini 80/20 | Same, gpt-4.1-mini 80/20 | Same, gpt-4.1-mini all output | Budget as % of monthly price | Budget as % of annual price per month |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Starter | 5M | $10 | $2.00 | $1.20 | $3.20 | $8.00 | 6.7% | 8.4% |
| Professional | 25M | $35 | $1.40 | $6.00 | $16.00 | $40.00 (budget stops at ~21.9M) | 8.8% | 11.0% |
| Business | 75M | $80 | $1.07 | $18.00 | $48.00 | $120.00 (budget stops at 50M) | 10.0% | 12.5% |

**AI Boost (one-time, provisional).** When the add-on has no explicit budget, its internal budget comes from the buyer's plan: budget per token × tokens.

| Pack | Price | Revenue per 1M | Starter buyer: budget / worst-case margin* | Professional buyer | Business buyer | Realistic cost (4o-mini / 4.1-mini, 80/20) |
|---|---:|---:|---|---|---|---|
| S, 5M | $19 | $3.80 | $10.00 / $8.15 | $7.00 / $11.15 | $5.33 / $12.82 | $1.20 / $3.20 |
| M, 15M | $49 | $3.27 | $30.00 / $17.28 | $21.00 / $26.28 | $16.00 / $31.28 | $3.60 / $9.60 |
| L, 50M | $149 | $2.98 | $100.00 / $44.38 | $70.00 / $74.38 | $53.33 / $91.05 | $12.00 / $32.00 |
| XL, 100M | $249 | $2.49 | $200.00 / $41.48 | $140.00 / $101.48 | $106.67 / $134.81 | $24.00 / $64.00 |

\* Worst-case margin = price − Stripe fee − the entire internal budget spent.

**Findings**

1. **The approved budgets are compatible with the approved token quantities** for the models in use. With realistic mixes, a full allowance costs 12–60% of the budget. Budgets are 6.7–12.5% of plan revenue.
2. **The budget is the binding limit only in extreme cases.** With output-only traffic on gpt-4.1-mini, Professional (about 21.9M of 25M) and Business (50M of 75M) hit the budget before the token allowance. The customer is then blocked with `ai_budget_exceeded` before using every advertised token. That is a product decision: accept it, raise the budgets, or route heavy output to gpt-4o-mini.
3. **AI Boost packs are profitable in every scenario.** Even if a buyer spends the whole derived budget, the price minus card fees exceeds the maximum internal cost. The thinnest margins are XL bought by a Starter org ($41.48) and S bought by a Starter org ($8.15).
4. **Reasoning models change the picture.** gpt-5-mini's output price (priority processing reference: $3.60 per 1M) plus reasoning tokens counted as output would make budgets bind much earlier. Verify its standard price before using it for NextHire.
5. **AI cost cannot be billed reliably yet.** Until the product gaps in section 1 are fixed, most AI calls are not metered.

Approved token quantities and package prices were **not** changed.
