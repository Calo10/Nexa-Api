# Coordinated PR plan (Phase 8 input)

**Status: inventory only.**
* No pull request was opened, nothing was merged and no branch was created in Phase 7.
* Phase 8 opens exactly **one PR per repository**, `feature/nexa-billing-integration` → `develop`, after explicit owner authorization.

State measured on 2026-12-06 after the Phase 7 commits (`git fetch origin develop`). Every branch is pushed and has a clean working tree.

## 1. Inventory

| # | Repository | Visibility | Head (Phase 7) | Ahead / behind `develop` | Files changed | Migrations | Config changes | Main risk |
|---|---|---|---|---|---|---|---|---|
| 1 | Nexa-Api | **public** | see manifest §9 | 27 / 0 | 107 | NexaCoreDB scripts 001–010 (additive) | `Billing__*`, `ServiceAuth__Clients__*` | Central contract: every product depends on it. Public repository |
| 2 | Nexa-Web (+ `server/` NexaAdminApi) | private | 8388810 | 6 / 0 | 68 | none | `BillingApi__SigningKey` = Nexa-Api `Billing__AdminAuth__SigningKey` | Admin-only; wrong signing key breaks the console |
| 3 | Nexthire-Api | **public** | 71384a4 | 10 / 0 | 97 | startup: `nh_billing_usage`, `nh_users.invite_expires_at` (additive) | `NexaBilling__*`, `BillingEnforcement__*`, `BillingMetering__*`, `Webhooks__InboundKeySha256` | Enforced mode blocks organizations without a mapped subscription |
| 4 | Leadsphere-Api | private | 5f514c7 | 10 / 0 | 77 | startup: `ls_billing_usage`, `ls_licensed_users`, `ls_trial_requests`, `ls_system_emails`, `ls_discovery_jobs.companies_analyzed` (additive) | `NexaBilling__*`, `BillingEnforcement__*`, `BillingMetering__*`, `SystemEmail__DedupeSeconds` | Seats are taken at sign-in; pretest fix changes a 200 into a 409 on a second pretest |
| 5 | Leadsphere-Prospecting (Discovery function) | **public** | 10c5255 | 6 / 0 | 37 | uses `ls_billing_usage` (created by Leadsphere-Api) | `NexaBilling__*`, `BillingEnforcement__Mode` (= Leadsphere-Api) | Must deploy **after** Leadsphere-Api |
| 6 | Nexthire-Web | **public** | 299cb0d | 2 / 0 | 28 | none | `VITE_API_BASE_URL` | Needs Nexthire-Api Phase 5 endpoints |
| 7 | Leadsphere-Web | private | 1ed199a | 9 / 0 | 47 | none | `VITE_API_BASE_URL`, `VITE_SALES_CONTACT_URL` | Needs Leadsphere-Api billing endpoints (`packGrants`, `grantCount`) |
| 8 | Nexa-Messenger-Function | private | e29b5dd | 2 / 0 | 13 | Table Storage only (existing tables) | `Webhooks__ForwardKey` | Uncertain-outcome contract used by NextHire metering |
| 9 | Nexa-Document-Function | private | d12ec33 | 3 / 0 | 31 | Table Storage `BillingUsageRecords` (created on demand) | `DocumentBilling__*`, `NexaBilling__*` | Committed secrets in history (manifest §5 item 9): rotate before production |
| – | Nexa-Automation-Workflow | private | — | no branch | — | — | — | No change needed (metering happens in the hosts) |

Exact counts per repository are re-measured at the start of Phase 8 (`git rev-list --count origin/develop..HEAD`). None of the branches is behind `develop` today.

## 2. Dependencies

```
NexaCoreDB scripts 001–010
        │
        ▼
Nexa-Api ────────────────► Nexa-Web (console)
        │
        ├─► Nexthire-Api ──► Nexthire-Web
        │        ▲
        │        └── Nexa-Messenger-Function (X-Message-Id, Uncertain status)
        │        └── Nexa-Document-Function (shared client 1.2.0)
        │
        └─► Leadsphere-Api ──► Leadsphere-Prospecting (uses ls_billing_usage)
                         └──► Leadsphere-Web
```

* **Shared client:** `libs/Nexa.Billing.Client` is vendored, version **1.2.0**, with identical source in Leadsphere-Api, Leadsphere-Prospecting, Nexthire-Api and Nexa-Document-Function (aligned in Phase 7). There is no package to publish first.
* **Contract compatibility:** every product calls only endpoints that exist in the Nexa-Api branch, and no endpoint was renamed or removed in Phase 7. The Phase 7 additions are additive:
  * `packGrants` and `grantCount` on the Leadsphere-Api AI credits view;
  * a `409 feature_not_available` when publishing an add-on whose feature is planned.

## 3. Merge order (Phase 8)

1. **Nexa-Api.** Contracts, scripts and service auth. Merge first, but deploy it before any product only after the DB scripts have run.
2. **Nexa-Web.** Admin console against the merged Nexa-Api contracts.
3. **Nexa-Messenger-Function** and **Nexa-Document-Function.** Independent of the products' PRs, but they must be merged before NextHire metering goes to ObserveOnly.
4. **Nexthire-Api**, then **Nexthire-Web**.
5. **Leadsphere-Api**, then **Leadsphere-Prospecting**, then **Leadsphere-Web**.

Each PR description must link this plan, the manifest and the repository's own billing doc. It must state "enforcement modes default to Disabled; no publication".

## 4. Per-PR checklist

- [ ] Rebased (merge from `develop`, no force push) if `develop` moved; the build and the repository's tests are green.
- [ ] No secrets in the diff (`git diff origin/develop...HEAD | grep -iE "key|secret|password"` reviewed by a person).
- [ ] Configuration names documented in the manifest §4; values are not in the PR.
- [ ] Enforcement defaults are `Disabled`, and no catalog row is published by code.
- [ ] Reviewer confirms the migration inventory (`production-deployment-runbook.md` §2).

## 5. Pre-existing issues that are not part of these PRs

* Leadsphere-Web `develop` has 5 ESLint errors in `src/lib/api.ts` (lines 50, 100, 222) and `src/lib/csvExport.ts:45`. They come from commits already on `develop` (a018da9, 9361468, 3f635c5). The billing files are lint-clean.
* Nexthire-Api and Nexa-Api are public repositories, which is the owner's decision (manifest §5 item 2).

## 7. Phase 7.1 additions (same branch `feature/nexa-billing-integration` in every repository; no PR opened)

| Repository | Phase 7.1 change |
|---|---|
| Nexa-Api | Script 011 (AI Boost v3), Enterprise entitlement preview endpoint and server-side acknowledgement, add-on publication guard also refuses `disabled` features, AI execution inventory and Phase 7.1 docs |
| Nexa-Web | Enterprise wizard shows server-resolved effective entitlements and requires acknowledgement; undefined capacity fields are blank; NexaAdminApi bounded SQL read retry (+ `server.Tests`, a new xUnit project) |
| Leadsphere-Api | Research accounting bypass closed (atomic claim, reserve before work, delete never refunds), configuration check endpoint, new regression tests (325 total) |
| Leadsphere-Web | Configuration check UI and cost wording (en/es); all 16 ESLint errors fixed without disabling rules (32 warnings remain, pre-existing) |
| Nexthire-Api | `/api/org/users/me` returns 403 `nexthire_membership_required` for users without NextHire membership; tests |
| Nexthire-Web | Settings header and branding upload no longer overflow on mobile; the 403 state is handled |
| Leadsphere-Prospecting, Messenger, Document | No change; suites re-run |

**Merge-order impact:** none. `server.Tests` adds a test project next to `server/`; confirm that CI picks it up or ignores it before the Nexa-Web PR.
