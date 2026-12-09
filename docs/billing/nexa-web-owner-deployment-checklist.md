# Nexa-Web: owner deployment checklist and NexaAdminApi hosting findings

**Nexa-Web is deployed by the owner.** Phase 9.1.B did not create any Azure resource, pipeline or setting for it. After the owner deploys it, the admin browser acceptance (§5) is run.

## 1. What has to be hosted

| Part | What it is | Notes |
|---|---|---|
| Nexa-Web SPA | Vite + React, `npm run build` produces `dist/` | Needs an SPA fallback: `public/web.config` is included for IIS/App Service; static hosts need an equivalent rewrite to `index.html` |
| NexaAdminApi | .NET service in `server/` of Nexa-Web, **separate executable** with its own JWT, `platform_admins` table and `Cors:AllowedOrigins` | It is **not** replaceable by Nexa-Api; it reads and writes NexaCoreDB |
| Nexa-Api (already in Azure dev) | Serves the billing console API (`/v1/admin/billing/...`) | Needs `Cors:AllowedOrigins` containing the Nexa-Web origin |

## 2. Findings on NexaAdminApi hosting

* No Azure resource for NexaAdminApi or the SPA exists today in the shared resource group.
* The existing `NexaServicePlan` is **B1 Basic, one worker**, shared by dev and prod apps. Adding a site to it adds no plan fee but takes CPU and memory from the same worker, so a dev-only admin API would compete with production sites.
* Options (costs are public list-price **estimates to confirm** with the Azure pricing page before deciding):
  1. SPA and NexaAdminApi as two more sites on the existing plan: no extra plan fee; shared capacity risk.
  2. New separate B1 plan for the admin tier: about one more B1 plan fee per month; isolation from production.
  3. SPA on a static host (free or low-cost tier) plus NexaAdminApi on an existing or separate plan.
* Recommendation: option 2 or 3 for production, option 1 only for a short dev rehearsal. The decision and any resource creation are the owner's.

## 3. Build and configuration checklist

- [ ] Node and npm versions match `package.json` engines; `npm ci && npm run build` succeeds.
- [ ] `VITE_API_BASE_URL` → NexaAdminApi origin; `VITE_NEXA_API_BASE_URL` → `https://nexa-api-dev.azurewebsites.net` (dev). These are build-time values.
- [ ] NexaAdminApi: connection string to NexaCoreDB, JWT settings, `Cors:AllowedOrigins` = the SPA origin, at least one row in `platform_admins`.
- [ ] Nexa-Api: `Cors:AllowedOrigins` includes the SPA origin; the admin signing key used to sign the billing-console tokens equals `Billing__AdminAuth__SigningKey` on Nexa-Api.
- [ ] SPA fallback works: deep link and refresh on a nested route return the app, not 404.
- [ ] No secret is baked into the SPA bundle (only public URLs).
- [ ] Billing mode stays Disabled; Stripe stays in test mode for dev.

## 4. Smoke tests after the owner deploys

1. SPA loads over HTTPS; login as a platform admin; wrong password rejected.
2. Organizations list loads; billing console pages (catalog, subscriptions, agreements, revenue) load with no CORS error in the console.
3. A read-only call to Nexa-Api through the console returns 200; an expired or foreign token returns 401.

## 5. Admin browser acceptance (after deployment; not yet run)

Catalog view and price immutability, manual plan assignment, Enterprise agreement draft → private checkout link → entitlement preview, revenue reporting (invoice product attribution), role restrictions, en/es, desktop and mobile. All with synthetic data in dev, cleaned afterwards.


## 6. Update 2026-12-08: the administration API now lives in Nexa-Api

The NexaAdminApi endpoints (`/api/auth`, `/api/organizations`, and the rest) were moved into Nexa-Api (PR 9, merged). **No separate hosting is needed for the admin API.** This supersedes sections 1 to 3 wherever they describe a separate NexaAdminApi site.

* Build variables of the SPA: `VITE_API_BASE_URL` and `VITE_NEXA_API_BASE_URL` are both the Nexa-Api origin. They are build-time values.
* Nexa-Api settings: `AdminConsole__Jwt__SecretKey` (session token, at least 32 bytes), `Billing__AdminAuth__SigningKey` (billing-console token, must differ), and `Cors__AllowedOrigins__0` with the SPA origin.
* The first administrator is created with `dotnet run -- seed-admin <email> "<Full Name>" superadmin` from the Nexa-Api project.
* Without `AdminConsole__Jwt__SecretKey` the console rejects every call and the rest of Nexa-Api is unaffected.
* Do not enable these settings on the production API without an explicit decision: it adds the administration login surface to that API.
* Verified on the deployed development apps: login through the SPA, dashboard, billing console token and the console pages load (a synthetic administrator, removed afterwards). The role-by-role admin acceptance is still pending.
