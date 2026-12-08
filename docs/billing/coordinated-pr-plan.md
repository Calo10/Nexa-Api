# Coordinated PR plan (Phase 8)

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

## 8. Phase 8 execution record (2026-12-07)

### 8.1 Pre-synchronization audit

| Repository | Remote | `develop` | Canonical head before Phase 8 | Ahead / behind `develop` | Open PRs | Workflows in the repository |
|---|---|---|---|---|---|---|
| Nexa-Api | `Calo10/Nexa-Api` (public) | `90c92d4` | `7737151` | 31 / 0 | none | none |
| Nexa-Web | `Calo10/Nexa-Web` (private) | `489c85c` | `10eca57` | 10 / 0 | none | none |
| Nexthire-Api | `Calo10/Nexthire-Api` (public) | `245676b` | `6326c2e` | 11 / 0 | none | none |
| Nexthire-Web | `Calo10/Nexthire-Web` (public) | `fbcdf80` | `73d9911` | 3 / 0 | none | none |
| Leadsphere-Api | `Calo10/Leadsphere-Api` (private) | `c1f037b` | `956cc77` | 12 / 0 | none | none |
| Leadsphere-Web | `Calo10/Leadsphere-Web` (private) | `77eb72e` | `a3ff5fa` | 11 / 0 | none | none |
| Leadsphere-Prospecting | `Calo10/Leadsphere-Prospecting` (public) | `226a4c8` | `10c5255` | 6 / 0 | none | 1 (push to `develop` deploys the dev Function App) |
| Nexa-Messenger-Function | `Calo10/Nexa-Messenger-Function` (private) | `59c02e0` | `e29b5dd` | 2 / 0 | none | 2 (push to `develop` / `master` deploy the dev / production Function App) |
| Nexa-Document-Function | `Calo10/Nexa-Document-Function` (private) | `aabf72f` | `d12ec33` | 3 / 0 | none | none |
| Nexa-Automation-Workflow | `Calo10/Nexa-Automation-Workflow` | `origin/develop` | no canonical branch; local checkout is on an unrelated branch (`feature/implement-stripe`), clean | — | none | `azure-pipelines.yml` (not touched) |

**Synchronization result.** `develop` did not move in any repository: every canonical branch is 0 commits behind, so the branches already contain `develop`. No merge commit and no conflict resolution were needed (nothing to document per file). No history was rewritten and no force push was used. Nexa-Automation-Workflow has no billing references and no differences: **no PR**.

### 8.2 CI/CD safety audit (before any PR or push)

* **Triggers found.** The only workflows in the nine repositories are `develop_leadsphere-prospecting-function-dev.yml`, `develop_nexa-messenger-function-dev.yml` and `master_nexa-messenger-function.yml`. All three trigger **only** on `push` to `develop` / `master` and on manual `workflow_dispatch`. None listens to `pull_request`.
* **Consequence for Phase 8.** Pushing the canonical branch and opening PRs targeting `develop` **does not trigger any workflow** (confirmed: previous pushes of this branch never ran one). There is no Actions run to monitor on the PRs.
* **Consequence for Phase 9.1 (important).** **Merging** the Leadsphere-Prospecting or Nexa-Messenger-Function PR into `develop` triggers an automatic deployment to the **dev** Function App; merging Nexa-Messenger-Function into `master` would deploy production. Nexa-Api, Nexa-Web, the two NextHire repositories, Leadsphere-Api, Leadsphere-Web and Nexa-Document-Function have no workflow in the repository; if their App Services use Deployment Center or an external pipeline, that is not visible from the repository and must be checked in Azure before the merge.
* **Other triggers.** No workflow runs database migrations, infrastructure provisioning, Stripe synchronization or automatic merges. `allow_auto_merge` is false on all nine repositories.
* **Branch protection and required checks.** Not available: the GitHub API answers that branch protection needs GitHub Pro (or public repositories) for the private repositories, and `develop` is reported unprotected in all nine. Consequently **no required status checks and no required reviews are configured**; the merge gate is the owner's explicit authorization. Nothing was modified.
* **Mitigation needed:** none for Phase 8. Record the merge-time deployments above in the Phase 9.1 runbook.

### 8.3 Three separate sequences

The three orders are not identical.

**A. PR creation order (any order; nothing is merged).** All nine PRs were opened from already pushed branches, as drafts, with the dependency table below in each description.

**B. Merge order (when the owner authorizes Phase 9.1).** Merge into `develop` only after the preceding rows are merged and, where marked, after the database or Azure step.
1. **Nexa-Api**: central contracts, scripts 001–012, service authentication. Merging does not run migrations; no workflow.
2. **Nexa-Web** (console + `server/` NexaAdminApi + `server.Tests`): needs the Nexa-Api tables and endpoints (entitlement preview).
3. **Nexa-Document-Function** and **Nexa-Messenger-Function** (independent of each other): **merging Messenger deploys the dev Function App**; merge it when that is acceptable.
4. **Nexthire-Api**, then **Nexthire-Web**.
5. **Leadsphere-Api**, then **Leadsphere-Prospecting** (**merging deploys the dev Function App**; Prospecting uses `ls_billing_usage` created by Leadsphere-Api), then **Leadsphere-Web**.

**C. Deployment order (Phase 9.1, per environment dev → QA → production).** Different from the merge order because migrations, configuration and mixed versions matter:
1. NexaCoreDB scripts 001–012 in numeric order (additive, idempotent; production only with authorization), then Nexa-Api with `Billing__*` and `ServiceAuth__Clients__*`, everything at `Disabled`.
2. NexaAdminApi + Nexa-Web.
3. Messenger and Document functions (metering support; both stay compatible with products that do not send billing headers).
4. Nexthire-Api (creates `nh_billing_usage` at startup), then Nexthire-Web.
5. Leadsphere-Api (creates `ls_*` tables at startup), then Leadsphere-Prospecting, then Leadsphere-Web.
6. Stripe: public webhook endpoint with a supported pinned API version, live Customer Portal configuration (Phase 9.1).

### 8.4 Dependencies per PR

| PR | Upstream | Downstream | Migrations | Required configuration (names only) | Mixed-version behaviour |
|---|---|---|---|---|---|
| Nexa-Api | none | every other PR | NexaCoreDB 001–012 | `Billing__*`, `ServiceAuth__Clients__*` | New endpoints are additive; older products keep working and never call them |
| Nexa-Web | Nexa-Api | none | none | `BillingApi__SigningKey` = Nexa-Api `Billing__AdminAuth__SigningKey`, `SqlResilience__*` (optional) | Console only; wrong key breaks the console, nothing else |
| Nexthire-Api | Nexa-Api; Messenger and Document for metering | Nexthire-Web | startup `nh_billing_usage`, `nh_users.invite_expires_at` | `NexaBilling__*`, `BillingEnforcement__*`, `BillingMetering__*`, `Webhooks__InboundKeySha256` | Mode `Disabled` by default: no billing call is made |
| Nexthire-Web | Nexthire-Api | none | none | `VITE_API_BASE_URL` | Needs the Nexthire-Api billing endpoints |
| Leadsphere-Api | Nexa-Api | Prospecting, Leadsphere-Web | startup `ls_billing_usage`, `ls_licensed_users`, `ls_trial_requests`, `ls_system_emails`, `ls_discovery_jobs.companies_analyzed` | `NexaBilling__*`, `BillingEnforcement__*`, `BillingMetering__*`, `SearchConfigValidation__*` | `Disabled` by default |
| Leadsphere-Prospecting | Nexa-Api; Leadsphere-Api tables | none | uses `ls_billing_usage` | `NexaBilling__*`, `BillingEnforcement__Mode` (equal to Leadsphere-Api) | Deploy after Leadsphere-Api |
| Leadsphere-Web | Leadsphere-Api | none | none | `VITE_API_BASE_URL`, `VITE_SALES_CONTACT_URL` | Needs `validate-config`, `packGrants`, `grantCount` |
| Nexa-Messenger-Function | none | Nexthire-Api (uncertain-outcome contract) | Table Storage (existing tables) | `Webhooks__ForwardKey` | Backward compatible |
| Nexa-Document-Function | Nexa-Api (metering) | Nexthire-Api | Table Storage `BillingUsageRecords` (on demand) | `DocumentBilling__*`, `NexaBilling__*` | Backward compatible. **Secrets exist in the repository history** (manifest §5): rotate before production |

Shared client: `libs/Nexa.Billing.Client` is vendored at version 1.2.0 with identical source in Leadsphere-Api, Leadsphere-Prospecting, Nexthire-Api and Nexa-Document-Function (verified in Phase 8; there is no package to publish first).

### 8.5 Pull requests created

Nexa-Api #4, Nexa-Web #1, Nexthire-Api #54, Nexthire-Web #50, Leadsphere-Api #17, Leadsphere-Web #24, Leadsphere-Prospecting #18, Nexa-Messenger-Function #35, Nexa-Document-Function #13 (URLs and state in `phase-8-pr-coordination-report.md`). All drafts, `feature/nexa-billing-integration` → `develop`, mergeable, no CI configured, nothing merged.
