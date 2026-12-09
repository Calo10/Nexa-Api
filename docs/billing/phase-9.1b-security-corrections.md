# Phase 9.1.B: administrative security corrections

Status: F4/F1/F2/F5 (Nexa-Api #10) and F3 (Nexa-Web #3) are **merged and deployed to Azure dev and accepted**. The approved permission identifiers (Nexa-Api #11) are also **merged, deployed and accepted on Azure dev**. 9.1.B is not complete. 9.1.C has not started.

## 1. Authorization policy and its mapping to the existing 19 permissions

| Role | Approved policy | What the current permission set can express today |
|---|---|---|
| Superadmin | Everything | All 19 permissions (unchanged) |
| Admin | View and create organizations, edit ordinary organization data, view subscriptions, assign approved plans, manage ordinary Enterprise agreements, view usage, invoices and reports. Not: platform prices, publishing, sensitive overrides, suspension, administrators and permissions | Only the 9 `.read` permissions (unchanged). The write capabilities have **no permission identifier** |
| Viewer | Strictly read-only inside approved visibility | `billing.dashboard.read`, `products.read`, `plans.read` (unchanged) |

### Conflict that needs the owner (role matrix NOT changed)

The policy cannot be expressed with the 19 identifiers without inventing semantics:

1. No identifier for organization create or edit (only `organizations.read`).
2. No identifier for suspension, which today would have to ride on `subscriptions.manage` (that also covers plan assignment, credits and usage adjustments).
3. No split between "ordinary" and "sensitive" overrides (`overrides.manage`) or between ordinary and special agreements (`custom_agreements.manage`).
4. No identifier for customer-user operations (password reset, member changes).
5. "Approved commercial plans" has no definition in the catalog (no flag).
6. Granting is CLI only (`grant-billing`, `revoke-billing`), there is no permission-management endpoint.

Interim rule applied in code (safe, deny by default): every operation that has no granular permission is **superadmin only**; everything that has one uses it. Consequence: today an Admin cannot create organizations or assign plans through either API. That is stricter than the approved policy and is the intended safe side until the owner decides.

Proposed identifiers (need approval before any change): `organizations.manage` (create, edit ordinary data), `organizations.suspend`, `subscriptions.assign` (approved plans only), `agreements.manage_ordinary`, `users.manage`; Admin default would gain the first, fourth and `subscriptions.assign`.

## 2. F4 root cause and fix

Root cause: the console API under `/api` required only "an active platform admin" (policy `PlatformAdminConsole`), so per-permission enforcement existed only on `/v1/admin/billing/*`. A viewer or admin could create organizations, assign subscriptions, set overrides and suspend organizations through `/api` (measured on Azure dev, all 200/201), while the billing API answered 403 for the same actions.

Fix (PR Nexa-Api #10): policies `console-perm:<permission>` and `console-superadmin` reuse the same `BillingPermissionRequirement`, handler, `IPlatformAdminDirectory` and role defaults. All 37 console actions carry a policy; login stays anonymous; `me`, `billing-token` and `health` keep identity-only checks. Equivalent operations map to the same permission on both APIs (tested).

### Permission to endpoint mapping (console API)

| Permission | Console routes |
|---|---|
| `billing.dashboard.read` | dashboard |
| `products.read` / `products.manage` | products read / product writes |
| `plans.read` / `plans.manage` | plans read / plan and price writes |
| `features.manage` | feature writes |
| `subscriptions.read` | subscriptions and licenses read |
| `organizations.read` | organization list and detail, users |
| `subscriptions.manage` | subscription upsert |
| `overrides.manage` | overrides |
| `audit.read` | audit |
| superadmin only | organization create, edit, status, delete, members, user password reset |

## 3. F1 to F6

| ID | Status | Correction |
|---|---|---|
| F1 | **Deployed and verified on Azure dev** | `PermissionCacheSeconds` default 30 to 0, status and permissions are read per request on every instance, existing JWTs and billing tokens are re-evaluated. Audited `disable-admin` / `enable-admin` CLI. Measured locally: refusal on the next request (1.5 s including the call) for both APIs |
| F2 | Code done | Missing or null `value` is 400. The console override validates type and range with the same validator as billing |
| F3 | **Merged (Nexa-Web #3), deployed, verified on nexa-web-dev** | KPI card could not shrink in the 2-column grid. `min-w-0` and `break-words`. Overflow before/after: 47/20/12/0/0 px to 0 at 320/375/390/768/1440, EN and ES, production build against nexa-api-dev |
| F4 | **Deployed and verified on Azure dev** | see section 2 |
| F5 | Code done | `admin.security.*`: login_succeeded, login_failed (e-mail hash, /24 network), login_disabled_account, access_denied (with `privilegeAttempt` for refused writes), billing_token_issued, admin_provisioned, admin_disabled, admin_enabled. Correlation id and timestamp. No passwords, tokens or keys (tested) |
| F6 | **Not a defect, no code change** | Measured on the deployed app with forged `X-Forwarded-For`, `X-Client-IP`, `X-Real-IP`: audit rows store the real client address in all cases, so the headers are ignored and clients are not grouped under one proxy IP |

F6 production note: if a reverse proxy, Front Door or Application Gateway is ever placed in front of App Service, the limiter would see the proxy address. That change requires configuring `ForwardedHeaders` with `KnownProxies`/`KnownNetworks`; it must not be enabled with open trust. Document as a 9.1.C prerequisite only if such a front is introduced.

## 4. Regression evidence (local, this branch, dev database)

* 305 unit tests pass. New: route inventory by reflection (84 billing + 37 console routes), every route x 3 roles evaluated with the real handlers, only login anonymous, every write needs `.manage`/`.replay` or superadmin, equivalent operations share a permission, identity kinds not interchangeable, disabled/removed/unknown admin refused, cache default 0, audit minimization.
* `b91_f4_accept.py --local`: 53/53. 67 write routes x viewer and admin all 403 with no database row and no business audit change and no Stripe event; the named operations (create/edit org, assign, override, suspend, agreement, price, plan, password reset); alternate-route equivalence; manipulated identifiers and swapped token kinds (403/401); read visibility; F2 (17 cases); F1 (disable, grant, remove, downgrade, previous tokens); F5 (events, no secrets, minimization).
* **Not yet done: the same run against Azure dev and the browser acceptance.** F4 cannot be closed on local evidence.

## 5. T23: coordinated rotation of `Nexa:ApiKey` and `Provisioning:ApiKey`

Inventory (names and short hashes only):

| Credential | Producers (send it) | Validator | Where it lives |
|---|---|---|---|
| `Provisioning:ApiKey` | nexthire-api (dev, prod), leadsphere-api (dev, prod) | nexa-api, header `X-Api-Key`, endpoints `/v1/orgs/provision`, account-status and one more | App Settings of nexa-api-dev, nexa-api-prod, nexthire-api-dev/prod, leadsphere-api-dev/prod. **Same value in dev and prod** |
| `Nexa:ApiKey` | nexthire-api, leadsphere-api (header `X-Nexa-Api-Key`) | **none**, no code validates it (vestigial) | same four apps, same value in dev and prod |

No pipeline YAML writes these settings. Functions (documents, messenger, prospecting) use other credentials and are not consumers.

**Confirmed exposure (reported immediately):** the deployed values of both keys (dev and prod) equal values committed in `Nexthire-Api` (**public** repository, current tip and history) and `Leadsphere-Api` (private). Nexa-Api and the Document, Messenger and Web repos contain none of the compared values. Merging the cleanup PRs does not remove history. Prod rotation is therefore required before 9.1.C, and the repository history of Nexthire-Api must be considered compromised for those two values.

Dev rotation executed (authorized, isolation verified: separate App Settings per app, prod untouched):

* `Provisioning__ApiKey` replaced on nexa-api-dev, nexthire-api-dev, leadsphere-api-dev; `Nexa__ApiKey` on the two dev consumers.
* Verified: new key accepted by nexa-api-dev (404 for an unknown org means authenticated), old key and no key 401, consumers hold the new value, nexa-api-prod still accepts the old value (not touched), dev apps respond.
* `Nexa__ApiKey` cannot be verified as "retired value rejected" because nothing validates it.
* Rollback: restore the previous value, which is still held by the prod apps (same value), with `az webapp config appsettings set`.

Prod procedure (needs separate authorization): generate two new values in the key vault or App Settings, set `Provisioning__ApiKey` on nexa-api-prod first together with nexthire-api-prod and leadsphere-api-prod within the same window (a mismatch only fails provisioning calls, 401), probe with the account-status endpoint, then remove `Nexa:ApiKey` from consumers entirely (no validator). Then purge from the committed files (PRs below) and consider the old values public.

## 6. Corrective PR review

| PR | Purpose | Change | Mergeable | Auto-deploy effect | Risk |
|---|---|---|---|---|---|
| Nexa-Web #2 | Add `@types/node` so CI builds | package files (+19) | **already merged** | none | none |
| Nexthire-Api #55 | Remove committed service keys | `appsettings.json` ApiKey values emptied (+2/-5), also drops the `AdminBootstrap` section | yes, **merged 2026-12-09** (`82a5565`), deployed to dev | Deploy to dev: settings are provided by App Settings (verified present on dev and prod) so no behavior change. `AdminBootstrap:ApiKey` falls back to `Provisioning:ApiKey` in code | Local development now needs user secrets. History still contains the old values (public repo) |
| Leadsphere-Api #18 | Same | `appsettings.json` (+2/-2) | yes, draft | same, App Settings present | same, private repo | **merged 2026-12-09** (`4794eea`), deployed to dev |
| Document-Function #14 | Remove hardcoded credentials | `appsettings.json`, `Program.cs` adds optional `appsettings.local.json`, README, `.gitignore` (+10/-4) | yes, draft | **Verified:** both Function Apps (`nexa-documents-function` prod and `-dev`) already hold `DocumentService__StorageConnectionString` and `DocumentService__AzureOpenAiApiKey` as App Settings, and environment variables are loaded after the JSON file, so emptying the JSON changes nothing at runtime. The values committed in this private repository do not equal any deployed credential (2 commits scanned), so it corrects hygiene, not a live exposure | Low |

Conflicts with admin security corrections: none (different repositories, different files). Dependencies: none among them, none on PR #10. Recommended order: Nexa-Api #10 (after the owner decision) is independent; then Leadsphere-Api #18, Nexthire-Api #55, Document-Function #14 (storage setting confirmed). Rotate the keys in prod before or together with merging, not after. Not merged without authorization.

## 7. Remaining operational acceptance

Each item says whether it is a deterministic test or a genuine Stripe / Azure end-to-end run.

| Item | Result | Kind |
|---|---|---|
| Enterprise first-year schedule | **50/50.** Agreement paid through the private Checkout on a Stripe test clock, advanced 11 cycles: exactly 12 invoices, the first FOUR $1,500 and the following EIGHT $2,000, all paid automatically, all USD, total collected $22,000 (Stripe = NexaCoreDB); list price $2,000 on every invoice and the $500 discount only on invoices 1 to 4 (not a one-month discount); invoices attributed to LeadSphere in NexaCoreDB; effective licensed users 2 before and after the discount ends; subscription active with no discount left; USD on every invoice, subscription, charge and payment intent of the run. Synthetic agreement, organization and coupon removed; the real EX2 agreement was not touched (it does not exist in the dev database). | Genuine Stripe end to end (test mode, test clock, signed webhooks to Azure) |
| Customer Portal | **15/15.** Real payment-method change: the Stripe-hosted portal added a Mastercard test card to the customer and it became the default payment method (verified through the Stripe API). Organization owner obtains the portal; an organization without a Stripe customer cannot, and never receives another organization's customer; a foreign return URL is refused (400); no token, no session. The portal offers wallet and history only: cancellation, pause and plan change stay disabled (portal configuration read back: subscription_cancel, subscription_pause, subscription_update all false). Invoice history shows the $19.00 invoice in USD (it appears after a short Stripe delay). Synthetic customer, subscription, organizations and users removed, test product archived. | Genuine Stripe end to end (test mode) |
| Webhook processor ordering and idempotency | **7 new tests** (Nexa-Api #12, merged `310a8c6`): duplicate event stored once and claimed once; same subscription twice leaves one identical row without re-anchoring usage; out-of-order delivery converges on Stripe's current state; a stale ended subscription never replaces the live one; no access before any webhook and for `incomplete`, full access once paid; a redelivered `past_due` keeps its original timestamp; unmapped price or unknown organization changes nothing. Already existing integration tests that are skipped by default now run with the dev connection: dispute before credit grant, partial then full refund ordering, won dispute restore, invoice stored before its subscription, usage ledger. Full suite with the dev connection: 328 passed, 0 skipped. | **Deterministic** (no Stripe call, real database) |
| Metrics exporter and telemetry | **Nexa-Api has no metrics exporter.** The `Nexa.Billing` meter and activity source are defined and documented as export-ready, but no OpenTelemetry or Azure Monitor pipeline registers them, and Windows App Service auto-instrumentation does not collect custom meters. New contract tests (3, in #12) prove the 11 instruments emit with the expected names and tags, that tags carry no customer identity, secret or token, and that the activity source shares the meter name. Telemetry for the other apps is wired as described in section 22 of the acceptance report. **Proposed correction (needs approval, adds a package and changes runtime behavior):** `Azure.Monitor.OpenTelemetry.AspNetCore` with `AddMeter("Nexa.Billing")` and the existing dev Application Insights connection string, nothing new to provision. | Deterministic (contract) |
| SerpApi usage and cost accounting | **No per-call SerpApi accounting exists in the code of Nexa-Api, Leadsphere-Api or the Prospecting function.** What exists, and was verified earlier, is one search unit per research run plus actual AI tokens (2,260 and 3,300 in two runs, no open reservation, no duplicate confirmation). A bounded run therefore cannot measure provider spend because nothing records it; no new SerpApi call was made and no allowance changed. **Finding:** provider spend is unmetered, and the SerpApi key has the same value in `leadsphere-prospecting-function-dev` and `-prod`. Proposed: record provider calls as an internal cost event (no customer charge) before any commercial SerpApi pricing. | Code and configuration review |
| Prospecting signal retry | **Partly covered, forced failure retry not executed.** Already evidenced: baseline through the dev queue, duplicate evaluation refused by the frequency policy, second timer tick evaluating nothing, queue ends empty with 0 dead letters, invalid payloads acknowledged. The function has no billing code: a retried evaluation stores no snapshot or event when nothing changed, so it cannot double charge. A forced failure on the real queue needs either the Service Bus namespace key (the namespace `nexa-messenger` is shared by dev and prod) or a deliberate fault in the dev function configuration. **Owner decision.** Historical dead letters were not replayed. | Partial |
| Messenger | Scenario prepared (`b91_messenger.py`), refuses to send without owner-provided recipients. Nothing sent. | Prepared only |

Additional inventory note for T23: the AzureOpenAI, InternalJobs, SerpApi and SendGrid values are also shared across apps and environments. None of them was found in the committed configuration of the six repositories compared; only the two provisioning keys were.

## 8. Production findings for 9.1.C (nothing modified in production)

| Finding | Proposed correction | Cost |
|---|---|---|
| Placeholder AI endpoint in leadsphere-api-prod | Set real Azure OpenAI endpoint and key (App Settings) | Usage only |
| Missing `leadsphere-signal-jobs-prod` queue | Create the storage queue in the production account | negligible |
| Prod Prospecting telemetry goes to the dev monitoring component | Point `APPLICATIONINSIGHTS_CONNECTION_STRING` to the prod component | none |
| Production admin configuration, JWT secret, admin CORS | Set `AdminConsole__Jwt__SecretKey`, `Billing__AdminAuth__SigningKey` (distinct strong values), CORS origin of the prod admin site, owner seeded with the CLI | none |
| Stripe USD-only and Adaptive Pricing | Verify in the live dashboard that Adaptive Pricing is off and prices are USD only | none |
| Shared API keys (above) | Rotate in prod | none |

Costs of the shared B1 plan are unchanged; no new infrastructure is proposed here.

## 9. Azure dev acceptance of #10 and #3

* API (nexa-api-dev, 51 controls): 49/51 in the full run; the 2 failures were expired billing tokens in my harness (tokens last at most 30 min, the run is longer). The affected check (equivalent operations on both APIs) was re-run with fresh tokens: viewer and admin 403 on all four. 67 write routes x viewer/admin all 403 with no database row, audit entry or Stripe event; F1 disable, grant, removal and downgrade effective on the next request with previously issued tokens; F2 17 cases; F5 events without secrets.
* Browser (deployed nexa-web-dev, 3 roles x EN/ES x desktop/mobile): 72/72. Platform pages follow the matrix (allowed load clean; denied are refused with 403 and degrade without errors).
* F3 on the deployed site: stripe-events page rendered, overflow 0 at 320, 375, 390, 768 and 1440 px in EN and ES.

## 10. Approved permission identifiers (Nexa-Api #11, merged and accepted on Azure dev)

| Identifier | Default holders | Routes |
|---|---|---|
| `organizations.manage` | superadmin, admin | console create organization, edit name/timezone |
| `organizations.suspend` | superadmin (and bundle `billing_operator`) | console status change, billing product suspend/unsuspend |
| `subscriptions.assign` | superadmin, admin | console subscription PUT, billing manual-plan. Without `subscriptions.manage` only **approved** plans (active, public, not custom) |
| `users.manage` | superadmin | customer members and user account operations |
| `agreements.manage_ordinary` | none (reserved) | no route yet |

Role defaults after #11: superadmin 24, admin 11 (9 reads + organizations.manage + subscriptions.assign), viewer 3. `subscriptions.manage` covers `assign`; suspension no longer rides on `subscriptions.manage`.

**Open definition for the owner:** `agreements.manage_ordinary` is deliberately not granted to Admin. The code has no commercial bounds for agreements (maximum discount, minimum term, allowed plans, price floors), so granting it would let Admin create arbitrary terms. Provide the bounds and the permission will be granted with server-side enforcement. Note LeadSphere plans are all unpublished (commercial gate), so Admin cannot assign them.

### Azure dev acceptance of #11

* API: 69/70 in the full run; the one failure was my snapshot query (a column that does not exist) and a legitimate audit entry from the Admin-allowed empty PATCH. After fixing the harness the write phase passes 11/11 (Admin has exactly 4 authorized write routes; every other write is 403 with no database or audit change). All 19 policy controls pass: Admin creates and edits organizations, cannot suspend (not even with a no-op status field), assigns approved plans on both APIs, is refused on non-public plans on both APIs with no change, cannot suspend or unsuspend, delete organizations, add members, change platform prices or publish plans; superadmin can suspend, reactivate and assign any plan.
* Browser (deployed): 72/72. Synthetic data removed (1 admin, 0 organizations, 0 users).

## Status update 2026-12-09

Merged with owner authorization: Nexa-Api #12 (`310a8c6`), Leadsphere-Api #18 (`4794eea`), Nexthire-Api #55 (`82a5565`), Document-Function #14 (`2996d10`). Leadsphere-Api and Nexthire-Api were deployed to dev by the pipeline about 3 minutes later and answer 401 on protected routes (no startup failure); a provisioning call with the rotated dev key succeeded (201) and its synthetic data was removed. Production keys are **still exposed and unrotated**: the merges remove the values from the code only. Rotation needs separate owner authorization.

## Closing update (2026-12-09)

Phase 9.1.B is closed for development (see section 29 of the acceptance report). Open for production only: rotation of the exposed keys in `nexa-api-prod`, `nexthire-api-prod`, `leadsphere-api-prod` (their old values are public in git history), the production configuration listed in `production-readiness-checklist.md`, and the Enterprise "ordinary agreement" bounds (post-launch backlog: `agreements.manage_ordinary` stays reserved and granted to nobody; Admin keeps view, create organization, edit ordinary data, view subscriptions, assign approved public plans, view usage and invoices).
