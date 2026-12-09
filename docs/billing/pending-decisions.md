# Commercial decisions: resolved and open

Updated in Phase 1.1 (2026-12-05). Approved values are in [commercial-matrix.md](commercial-matrix.md).

## Resolved in Phase 1.1

| Item | Resolution |
|---|---|
| Values for the 40 features left without a commercial value in Phase 1 | Set from the approved feature policy (all plans / Professional+ / Business only). 34 keys were added for policies the catalog lacked. 97 features × 3 plans, with no gaps (`003-billing-complete-nexthire-entitlements.sql`). |
| `ai.enabled` on all plans | Confirmed: AI is included in every plan |
| `automation.enabled` Starter false / Professional / Business true | Confirmed: automation is in Professional and Business |
| Archived jobs and completed hires | Unlimited on every plan (`jobs.archived.unlimited`, `hires.completed.unlimited`) |
| AI agents | Disabled on Starter. Unlimited on Professional and Business, with no commercial quantity limit (`ai.agents.unlimited`), constrained by tokens and budget |
| Departments, locations, templates | `org.departments.max`, `org.locations.max`, `messaging.email_templates.max` and `messaging.whatsapp_templates.max` set from the approved table |
| Support and onboarding | Onboarding hours 0 / 1 / 3. Email support on all plans; priority support Professional+; account manager Business |
| Recurring add-ons | Six created, **unpublished** (`is_public = 0`): extra recruiter $39, +5 hiring managers $19, +10 jobs $49, +25 GB storage $15, +25,000 candidates $19, +1 WhatsApp number $25 (monthly USD). Admins can assign them. There is no agent add-on. |
| Which NextHire features are advertised | `rollout_status = available` only for the 34 features the audit verified. The other 63 stay `planned` ([nexthire-feature-availability.md](nexthire-feature-availability.md)). |
| AI model prices | Verified Azure retail Global Standard prices are seeded for gpt-4o-mini and gpt-4.1-mini (`004-billing-ai-model-pricing-azure.sql`) |
| Missing AI budget | Now fails safe: no budget means $0, not unlimited |
| Data platform guarantees | Encryption, tenant isolation and data export/deletion apply to all plans and have no entitlement key |

## Open, waiting for a decision

| # | Decision | Context | Default until decided |
|---|---|---|---|
| 1 | **Publish the recurring add-ons** | Prices are the approved proposal. Publishing them is the commercial go-live. There is no admin endpoint for it yet: it needs an approved script (`UPDATE addons SET is_public = 1 WHERE code IN (…)`) followed by the catalog sync. | Unpublished; admin-only |
| 2 | **Annual add-on prices** | Stripe needs one interval per subscription, so a monthly add-on cannot go on an annual plan (`409 addon_interval_not_supported`). Options: annual add-on prices (for example 12× or 10× monthly), or add-ons only on monthly plans. | Monthly plans only |
| 3 | **AI Boost** sizes and prices | Still provisional (`is_provisional = 1`). Profitable in every scenario analysed ([ai-pricing-and-profitability.md](ai-pricing-and-profitability.md)). | Provisional |
| 4 | **AI budget vs token allowance** | With output-heavy traffic on gpt-4.1-mini, Professional and Business reach the budget before the full token allowance. Options: accept, raise the budgets, or route heavy output to gpt-4o-mini. | Approved budgets kept |
| 5 | **gpt-5-mini pricing** | Standard Global price not verified (only priority-processing meters were found). Only used by LeadSphere Prospecting dev. | Not priced, so a reservation is rejected with `422` |
| 6 | **Adaptive Pricing** | It is enabled on the Stripe account, so Checkout showed CRC to a test customer | Unchanged |
| 7 | Trial days | Plans are seeded with `trial_days = 0` | No trial |
| 8 | Stripe Tax, coupons and promotions, multi-currency | Not configured (USD only) | – |
| 9 | Upgrade proration | `always_invoice`: the difference is paid immediately. The alternative is `create_prorations`. | `always_invoice` |
| 10 | **Legacy plan mapping** | free / starter / growth / pro sell Core HR at $0–79. See [legacy-migration.md](legacy-migration.md) for the options. | Legacy keeps working |
| 11 | Promotion of `planned` features | 34 features are partial, 23 not implemented and 1 planned in NextHire. Promote each one only after its gap is closed. | `planned` |
| 12 | **NextHire enforcement** | NextHire does not call the entitlement and metering APIs, so no limit is enforced yet. This is the next phase, in the NextHire repos. | Not enforced |
| 13 | Hiring manager seats | `users.hiring_manager.max` is sold, but NextHire has no hiring-manager role | Sold as a limit, not enforced |
