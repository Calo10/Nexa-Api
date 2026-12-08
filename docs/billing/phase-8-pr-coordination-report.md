# Phase 8: coordinated pull requests to `develop` (report)

**Date:** 2026-12-07. **Branch in every repository:** `feature/nexa-billing-integration` → `develop`.

**Did not happen in Phase 8:** no PR merged, no auto-merge, no deployment, no production migration, no Stripe live, nothing published, no real customer or Enterprise agreement (EX2 included) touched, production enforcement not enabled, SocialMind excluded, no force push, no branch deleted, no repository setting changed.

**Final commercial adjustment (owner decision):** LeadSphere AI Boost 5M changes from $25 to **$29** through migration 012 (new immutable version, Stripe **test** price created, unpublished). Final catalog $29 / $79 / $259 / $519; token-only margins at the $2 per 1M reference 65.52 / 62.03 / 61.39 / 61.46 %. Subscription prices and allowances are unchanged. Details: `leadsphere-profitability.md` §14.

## 1. Pull requests

| Repository | PR | URL | Source | Target | Head | CI status | Merge readiness |
|---|---|---|---|---|---|---|---|
| Nexa-Api | #4 | https://github.com/Calo10/Nexa-Api/pull/4 | `feature/nexa-billing-integration` | `develop` | see PR | none configured (0 check runs) | Draft; mergeable, no conflicts; awaits owner |
| Nexa-Web | #1 | https://github.com/Calo10/Nexa-Web/pull/1 | same | `develop` | `10eca57` | none configured | Draft; mergeable; awaits owner |
| Nexthire-Api | #54 | https://github.com/Calo10/Nexthire-Api/pull/54 | same | `develop` | `6326c2e` | none configured | Draft; mergeable; awaits owner |
| Nexthire-Web | #50 | https://github.com/Calo10/Nexthire-Web/pull/50 | same | `develop` | `73d9911` | none configured | Draft; mergeable; awaits owner |
| Leadsphere-Api | #17 | https://github.com/Calo10/Leadsphere-Api/pull/17 | same | `develop` | `956cc77` | none configured | Draft; mergeable; awaits owner |
| Leadsphere-Web | #24 | https://github.com/Calo10/Leadsphere-Web/pull/24 | same | `develop` | `a3ff5fa` | none configured | Draft; mergeable; awaits owner |
| Leadsphere-Prospecting | #18 | https://github.com/Calo10/Leadsphere-Prospecting/pull/18 | same | `develop` | `10c5255` | none configured; **merging deploys the dev Function App** | Draft; mergeable; awaits owner |
| Nexa-Messenger-Function | #35 | https://github.com/Calo10/Nexa-Messenger-Function/pull/35 | same | `develop` | `e29b5dd` | none configured; **merging deploys the dev Function App** | Draft; mergeable; awaits owner |
| Nexa-Document-Function | #13 | https://github.com/Calo10/Nexa-Document-Function/pull/13 | same | `develop` | `d12ec33` | none configured | Draft; mergeable; awaits owner |

No PR for Nexa-Automation-Workflow: no billing reference, no differences, no canonical branch.

## 2. Synchronization

`develop` did not move in any repository; every canonical branch is 0 commits behind and already contains it. No merge commit, no conflict, no history rewrite. Initial state per repository: `coordinated-pr-plan.md` §8.1.

## 3. CI/CD and review state (actual)

* **CI:** no GitHub Actions workflow listens to `pull_request` in any of the nine repositories, and the API reports 0 check runs and 0 commit statuses on every PR head. There are therefore **no required or passing checks to report**: "green" does not apply. No workflow run was created by opening the PRs.
* **Review requirements / branch protection:** not available on these repositories (GitHub plan limitation); no required reviews. The merge gate is the owner's explicit authorization.
* **Mergeability:** all nine report `mergeable = true`, state `clean`. All are drafts; `auto_merge` is null.
* **Merge-time effects (Phase 9.1):** merging Leadsphere-Prospecting or Nexa-Messenger-Function into `develop` triggers an automatic deployment of the dev Function App (push trigger). Merging Nexa-Messenger-Function into `master` would deploy production. Other repositories have no workflow in the repository; any Deployment Center or external pipeline must be checked in Azure before merging.

## 4. Test evidence (Phase 8, 2026-12-07)

See `cross-product-acceptance-matrix.md` §11. Highlights: 12 regression steps green; the 7 previously skipped Nexa-Api integration tests run against dev **7/7**; cross-product 68/68; LeadSphere acceptance 52/52; Enterprise NextHire 61/61 and LeadSphere 63/63; rollout modes 6/6; Stripe CLI delivery 25/25 (including the 5M pack at $29); 362 browser checks (LeadSphere 60 + 110, NextHire 55 + 40, console 61, wizard 36) in English and Spanish, desktop and mobile; synthetic NextHire membership returns 200 and the LeadSphere-only organization returns 403 (never 404).

**Security scan scope.** The lines added by each PR relative to `develop` (all nine repositories) were scanned for Stripe keys, webhook secrets, storage and Service Bus keys, private keys, connection-string passwords, API-key JSON fields, GitHub tokens and JWTs: 0 findings after excluding one descriptive placeholder in an `.example` file. This does **not** prove that the full history of any repository is secret-free; the Nexa-Document-Function history is known to contain committed credentials (manifest §5) that must be rotated before production. PR descriptions and documentation were written without secret values; the public repositories' descriptions carry no pricing or margin figures. One incident: the Stripe CLI printed its test-mode signing secret to the terminal when it started (not committed, not stored in any file of the repositories; it is the ephemeral test-mode listener secret).

## 5. Sequences (not identical)

**PR creation:** any order (done). **Merge order (after owner authorization):** 1 Nexa-Api → 2 Nexa-Web → 3 Nexa-Document-Function and Nexa-Messenger-Function → 4 Nexthire-Api → Nexthire-Web → 5 Leadsphere-Api → Leadsphere-Prospecting → Leadsphere-Web. **Deployment order:** migrations 001–012 and Nexa-Api → NexaAdminApi + Nexa-Web → Messenger and Document → Nexthire-Api → Nexthire-Web → Leadsphere-Api → Prospecting → Leadsphere-Web → Stripe public endpoint. Dependencies, migrations and configuration per PR: `coordinated-pr-plan.md` §8.3–8.4.

## 6. Readiness (separate states)

| State | Result |
|---|---|
| 1. PRs created | ✅ nine drafts |
| 2. PRs passing required CI checks | n/a: no CI and no required checks exist; all nine are `mergeable` |
| 3. Ready for product owner review | ✅ |
| 4. Ready for coordinated merge | ✅ technically, **only after explicit owner authorization**; the merge-time dev deployments above must be accepted |
| 5. Production deployment readiness | ❌ gates open (below) |
| 6. Commercial publication readiness | ❌ gate open |

## 7. Open gates

**Technical / production (Phase 9.1):** merge authorization; production migrations 001–012; public webhook endpoint with a pinned supported API version and direct-delivery verification (`production-deployment-runbook.md` §5.1; events were 2018-02-06 against SDK 2025-12-15.clover); Stripe live configuration and Customer Portal; production service credentials and configuration; existing-customer dry run and subscription mapping; rollback readiness; credential rotation for the Document function history; Azure-side deployment pipelines for repositories without a workflow.

**Commercial (Phase 9.3):** Professional and Business extreme-path margins (74.1 % / 67.6 % and 70.2 % / 62.8 %) are below the approved **subscription targets of 75 % monthly and 70 % annual** (not below 60 %). Not resolved; the owner decides with ObserveOnly evidence, which does not prove that maximum permitted use is profitable. Disclosed separately: deducting the Stripe fee would put the 15M / 50M / 100M AI Boost packs at about 58.4–58.8 % (threshold definition excludes fees). Publication needs explicit authorization.

**Phase 9.2:** explicit ObserveOnly authorization, at least 14 days, usage / cost / reservation / webhook monitoring (`observe-only-monitoring-plan.md`).

## 8. Environment notes

The dev SQL server rejected the workstation address twice during Phase 8 (the server sees an egress address different from the one a public IP service reports); the owner added the firewall rule and no rule was created or changed by the agent. Local servers and the Stripe CLI listener were stopped at the end; synthetic data (organizations, users, customers, the marked NextHire membership row, test clocks) were removed and the publication window was closed.
