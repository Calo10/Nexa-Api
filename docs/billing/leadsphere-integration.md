# LeadSphere billing integration (Phase 6)

LeadSphere consumes Nexa Billing exactly like NextHire does. Nexa owns the catalog, prices, subscriptions, entitlements, usage counters, AI pricing and Stripe; LeadSphere keeps **no** prices or limits of its own.

Related documents:
* `leadsphere-feature-availability.md`: which features are operational and how each one is enforced.
* `leadsphere-profitability.md`: measured AI cost and margin analysis.
* `integration-manifest.md`: branches, commits, configuration names and prerequisites.

## 1. Repositories and components

| Repository | Billing role |
|---|---|
| Nexa-Api | Catalog script 007 (LeadSphere v1 plans, add-ons, gpt-5-mini pricing), `includeUnpublished` catalog sync |
| Leadsphere-Api | Shared client `Nexa.Billing.Client` 1.1.0 (vendored in `libs/`), guards, seats, metering (AI, searches, email, workflow executions), reconciler, customer billing API, public pricing proxy |
| Leadsphere-Prospecting | Vendored client; `DiscoveryAiMeter` meters every gpt-5-mini call of the discovery function |
| Leadsphere-Web | Settings → Subscription & Billing, global restriction surface, dynamic pricing section |

## 2. Modes

`BillingEnforcement:Mode` = `Disabled` (default) / `ObserveOnly` / `Enforced`, plus per-feature overrides (`BillingEnforcement:Features:{key}`). Set the **same mode** in Leadsphere-Api and the discovery function.

* **Disabled:** no Nexa calls on product paths. Seat rows are still kept, best effort.
* **ObserveOnly:** decisions and usage are recorded locally; nothing is blocked or consumed in Nexa. The UI says limits are observed, not enforced.
* **Enforced:** fail closed. No paid call runs without a Nexa reservation; capacity is checked under a per-organization SQL lock.

## 3. Capacity enforcement

| Feature | Where | Counted from |
|---|---|---|
| `users.max` (seats) | Sign-in (`AuthController.FinishLoginAsync` → `SeatService.EnsureSeatAsync`) | `ls_licensed_users` (status `active`) |
| `prospects.stored.max` | `CompaniesController` create | `ls_companies` |
| `searches.saved.max` | Search create / duplicate | `ls_searches` created by users (agent searches excluded) |
| `monitors.active.max` | Signal create / resume (plus the `signals` gate) | `ls_signals` active |
| `lists.max` | Saved list create | `ls_saved_lists` |
| `messaging.email_templates.max` | Template create (active email templates) | `ls_message_templates` |
| `automation.workflows.active.max` | Workflow publish (create needs the `automation` gate) | `ls_wf_definitions` published |

**Seats.** LeadSphere has no invitations: members are managed in Nexa, and a member takes a LeadSphere seat on their first sign-in.
* Rules:
  * A member who already holds a seat is never counted twice.
  * Concurrent sign-ins cannot overflow the pool: count, check and activate happen under the lock.
  * Only `BILLING_CAPACITY_EXCEEDED` blocks a sign-in.
  * Without an active subscription, sign-in continues **without** a seat, so the billing administrator can subscribe; every paid action stays refused by its own gate.
  * A downgrade never deletes users. Billing administrators release seats from Settings → Seats (never their own seat), and data is kept.
* Not applicable: the specification's invitation rules (pending invitations reserving seats, accept/activate/reactivate) have no counterpart, because no invitation flow exists in LeadSphere.
* Risk: if an administrator releases their own access path at capacity, another administrator must release a seat. Self-release is blocked to prevent that.

## 4. Consumption metering

All records live in the shared table `dbo.ls_billing_usage` (Leadsphere-Api creates it, additive). Statuses:
* `reserving`, `reserved`, `invoking`, `submitted`;
* `pending_confirmation`, `pending_release`;
* final: `confirmed`, `released`, `blocked`, `observed`, `unresolved`.

Nexa idempotency keys are `ls:{recordId}:reserve|usage|release`, so a retried confirmation never counts twice. The hosted `UsageReconciler` retries pending records and settles submitted ones from their outcome.

### Market searches (`search.market.monthly`)

Counting policy:
* **One logical search run = one unit.** The unit is reserved when the discovery job is queued (operation key `{searchId}:{runId}`) and the job id is attached.
* **Retries and redeliveries are never counted again:** the job id is the stable execution id.
* **Outcome:**
  * `completed` → confirmed;
  * `failed` or `cancelled` **with** results → confirmed;
  * failed **without** results → released;
  * queue failure → released immediately.
* **Pretests** (preview runs) are free; their AI tokens are still metered.
* **Origins** (in `operation`):
  * manual: `leadsphere.search.manual`;
  * created by a hired agent: `leadsphere.search.agent.{agentId}`. Scheduled agent runs are the "automated" origin.
  * Monitoring (signals) is **not** a market search: signals use SerpAPI monitors and are not counted.
* AI tokens consumed by a search are metered **separately** under `ai.tokens.monthly`.

### AI tokens (`ai.tokens.monthly`)

Both AI entry points reserve before the provider call and confirm with the provider-reported usage:
* Leadsphere-Api: `BillingMeteredAIService` wraps `IAIService` (chat, agents, assistant, research).
* Prospecting: `DiscoveryAiMeter` wraps company extraction, contact scoring and AI-powered research batches.

How each call is accounted:
* **Reservation:** estimated input (≈ characters / 3) plus the same output cap that is sent to the model (`max_completion_tokens`). The Nexa reservation covers three things:
  * the shared organization token pool (no per-agent limit);
  * purchased AI credits;
  * the internal monthly AI **cost** budget.
* **Missing model pricing** refuses the call (`BILLING_FEATURE_UNAVAILABLE`). Deployment `leadsphere-discovery` = **gpt-5-mini** (Global: $0.25 / $0.025 cached / $2.00 per 1M tokens).
* **Usage fields captured:**
  * `prompt_tokens` (including cached);
  * `prompt_tokens_details.cached_tokens`;
  * `completion_tokens` (including reasoning);
  * `completion_tokens_details.reasoning_tokens`, informational only, never added twice.
* **Outcomes:**
  * provider error → released;
  * no usage in the response, or a transport failure after sending → `unresolved`, kept for operators and never estimated;
  * confirmation failure → `pending_confirmation`, retried by the reconciler.
* **Discovery jobs:** after the first refusal in a job, the remaining calls fail immediately without asking Nexa again. In Enforced mode, a call outside a trusted job scope fails closed.

### Outbound email (`messaging.email.monthly`) and workflow executions (`automation.executions.monthly`)

* **Email:** one unit per recipient. It is reserved before the Messenger submit (`X-Message-Id`) and confirmed on acceptance. Workflow emails surface the denial as `billing.<code>`. System emails (magic link, password reset) are not metered.
* **Workflow executions:** one unit per execution, manual or trigger. Trigger-started runs are skipped, never failed, when refused.

## 5. Known gaps (not metered or partially enforced)

| Path | Status |
|---|---|
| DALL·E images in `MetaAdsService` | The deployment does not exist; not metered, so blocked in Enforced mode until it is priced |
| SerpAPI / Google CSE / Bing calls (discovery and signal monitors) | Provider cost not metered: no unit price is configured, and the `data_providers.budget.monthly` budget is planned |
| Classic web search (`search.classic.monthly`) | Separate allowance, 0 on every plan and rollout *planned* (Phase 6.2): no plan includes classic search until the owner approves an allowance |
| Signal monitoring jobs | SerpAPI only, no AI; not counted as searches |
| Discovery inserts into `ls_companies` | Not capacity-checked per insert; one run can exceed `prospects.stored.max` by its batch size (then reported over capacity) |
| Template update that re-activates an email template; signal *renew* | Not capacity-checked |
| WhatsApp / SMS | Not in the LeadSphere catalog, so not metered |

## 6. Customer API (Leadsphere-Api)

**Read** (any member): `GET /api/billing/{subscription,access,entitlements,usage,upgrade-options,seats}` and `GET /api/billing/account|invoices|ai-credits|agreement`.

**Financial operations** (owner or admin from **live** Nexa membership, `BILLING_ADMIN_REQUIRED` otherwise):
* checkout, change with preview, cancel or reactivate;
* add-ons and AI Boost;
* portal;
* seat release.

Rules:
* Costs, internal budgets, credentials and admin notes are never returned.
* The organization always comes from the token, never from the request.
* `GET /api/public/pricing` (anonymous) is the published Nexa catalog, cached for 5 minutes.
* Billing views read a **fresh** entitlement snapshot, which also refreshes the enforcement cache right after a purchase. Planned features are never listed.

## 7. Web UI (Leadsphere-Web)

Settings → Subscription & Billing has these tabs:

| Tab | Contents |
|---|---|
| Overview | Subscription summary |
| Plans | Server previews of changes |
| Usage | 70 / 90 / 100 % thresholds; "not measured" instead of 0 |
| Seats | Licensed members; release for billing administrators |
| AI Credits | Credit balance and AI Boost |
| Add-ons | Add-ons |
| Invoices | Invoices and payments |
| Return page | Confirmed by webhook; never granted on redirect |
| Enterprise | Agreement view |

The page is available in en and es, in the LeadSphere design system.

Restriction surface:
* `BillingRestrictionHost`: any `BILLING_*` refusal of a product action opens one explanation. Upgrade or purchase actions appear only for billing administrators, once the live role is known.
* A banner appears at 90 % usage or with restricted access. It is hidden when billing is Disabled.

Landing pricing:
* Built only from published plans: Starter, Professional (recommended) and Business, with a monthly/annual toggle.
* Enterprise: custom, with no public price.
* No checkout; planned features are never advertised.
* With no plan published (the current state), only Enterprise is shown, with a "coming soon" note.

## 8. Evidence (2026-12-05/06, dev, Stripe **test** mode)

* **Unit tests:**
  * Nexa-Api: 249 passed, 7 skipped (database integration); 54 of them are LeadSphere catalog tests.
  * Leadsphere-Api: 282 passed. The 2 `AiAgentServiceTests.GetHired_*` failures are pre-existing (they fail on a clean `develop`).
  * Prospecting: 20.
  * Leadsphere-Web (vitest): 19.
* **Stripe sync:** the 6 plan prices, validated in Stripe (12/12), and 6 add-ons with their own Stripe objects (none reused from NextHire). Inactive packs have no price. Plans and add-ons stay **unpublished**.
* **Enterprise scenario** (`leadsphere`, 53/53):
  * $1,500 base + $500 user with a $500 discount for 4 cycles;
  * invoices 1,500 × 4, then 2,000, all paid;
  * first-year value $22,000;
  * negotiated licensed users = 2.
* **Seat scenario, live** (real SeatService, SQL lock and Nexa), 7/7:
  * no subscription → sign-in without a seat;
  * `users.max = 2` → 3 concurrent sign-ins give exactly 2 seats; the 3rd is blocked and nobody is counted twice;
  * capacity raised to 3 in Nexa → the 3rd gets a seat with no deploy or restart.
* **Browser E2E:**
  * Real password sign-in through Nexa, then Professional monthly via Stripe Checkout (4242 card).
  * The return page waited for the webhook; then overview, usage, seats, invoices (es) and the restriction dialog (server refused the list; nothing created).
  * Public pricing was checked unpublished and while temporarily published (plans were published for the run and reverted).
  * All test records were removed (Nexa org, users, memberships and billing rows; LeadSphere seats and tokens; Stripe customer).
* **Fixes found by the E2E:**
  * sign-in blocked without a subscription;
  * stale entitlements right after a purchase;
  * planned features shown in usage;
  * restriction dialog under page dialogs.

## 9. Phase 6.2: commercial finalization

### Search modes
* **AI Market Search is the default** for new searches (`SearchModes.ForNewSearch`: an empty mode means AI-powered). Legacy rows without a mode keep the classic meaning.
* AI searches consume `search.market.monthly` (plus purchased search packs). Classic searches consume `search.classic.monthly`, which no plan includes (0, planned). Both stop at the plan's search depth.
* The new-search modal shows: AI searches left plus purchased packs, depth, AI token balance (included + purchased) and remaining prospects capacity. When Classic is chosen it says: *Classic web search is not included in your plan*.

### Monitoring frequency
* `leadsphere.signals.interval_days.min` = 7 on Starter / Professional / Business / trial (weekly). Enterprise can negotiate a smaller value (e.g. 1 = daily).
* Prospecting skips monitors that are not due (12 h tolerance). An early manual evaluation is refused only in **Enforced**; in ObserveOnly it is allowed and logged.
* `GET /api/signals/monitoring` returns the interval, whether it is enforced, and the mode. The Signals page shows *N of M active monitors · Checked weekly* and a *Next check* column.

### AI tokens (terminology)
* Customer UI: *AI tokens*, *Included / Consumed / Remaining / Purchased tokens*, *AI Boost*. Actual provider tokens, 1:1.
* The term *AI credits* was removed from Leadsphere-Web (QA fix 68238b6). NextHire accounting is unchanged.

### Consumption order
* Included allowance first, then purchased grants by earliest expiry (`UsageLedger.ConsumeAsync`: `expires_at`, then `granted_at`).
* One-time packs last 12 months (validity is read from the add-on at grant time). Search packs grant AI searches only: no depth and no tokens.

### Acceptance (Stripe test mode)
See `leadsphere-publication-readiness.md` §Acceptance for the test-clock suite results and the browser QA.
