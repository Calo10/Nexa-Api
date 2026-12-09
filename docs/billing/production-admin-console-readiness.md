# Production readiness: the administration console inside Nexa-Api

Scope: Nexa-Web is intended to be the central internal administration console for NextHire and LeadSphere in production. Its administration API is hosted by Nexa-Api (`Admin/`, routes `/api/...`, billing console `/v1/admin/billing/...`).

**Status: nothing in this document is enabled in production.** `nexa-api-prod` was not modified. Activation needs separate authorization in Phase 9.1.C (preparation) and Phase 9.1.D (activation).

## 1. Authentication boundaries

| Token | Audience | Signed with | Lifetime | Accepted by |
|---|---|---|---|---|
| Console session | `nexa-admin-web` | `AdminConsole:Jwt:SecretKey` | 480 min (configurable) | `/api/...` only |
| Billing console token | `nexa-api-billing` | `Billing:AdminAuth:SigningKey` | 10 min (max 30) | `/v1/admin/billing/...` only |
| Product user token | product audience | `JwtSettings` | per product | product APIs only |
| Service key | n/a | per-service key | n/a | internal and provisioning routes |

Verified on the deployed development app: each token is rejected by the other APIs, forged or stripped tokens are rejected, and disabling an administrator revokes access on the next request. The billing console resolves permissions from the database on every call (cache of at most 30 seconds), so a token never carries authority by itself.

## 2. Required configuration (production)

| Setting | Rule |
|---|---|
| `AdminConsole__Jwt__SecretKey` | At least 32 bytes of random data. **Distinct** from `Billing__AdminAuth__SigningKey` and from `JwtSettings`. Store as a Key Vault reference, never in a repository. Without it every console call is rejected and the rest of the API is unaffected: this is also the kill switch. |
| `Billing__AdminAuth__SigningKey` | Already part of the billing console; distinct secret, at least 32 bytes. |
| `AdminConsole__Jwt__AccessTokenExpirationMinutes` | Recommended 60 or less in production (default 480). |
| `Cors__AllowedOrigins__0` | Exact origin of the production console (HTTPS, no wildcard, no development origin). Product web origins for billing redirects are a different list (`Billing__AllowedRedirectOrigins`). |
| `ConnectionStrings__Default` | Already present; the console uses the same database. |

## 3. Platform administrator provisioning

* There is **no API to create or modify platform administrators**; this is deliberate (no self-service and no privilege escalation path). Administrators are created from a secured machine with `dotnet run -- seed-admin <email> "<Name>" <role>`, with the password supplied by environment variable or prompt. Only a BCrypt hash is stored.
* Billing write permissions beyond the role defaults are granted only with `grant-billing` / `revoke-billing`, audited as `cli:<os user>`.
* Start with one `superadmin` (named person, company mailbox). Use `admin` and `viewer` for everyone else. No shared accounts.
* Disable instead of delete (`status = 'disabled'`): access ends on the next request.

## 4. Role matrix (approved defaults)

See the acceptance report for the measured matrix. Billing console: `superadmin` all permissions, `admin` read-only, `viewer` dashboard, products and plans. **Blocking finding (F4, measured on the deployed development app):** the platform endpoints under `/api/...` require only an active administrator and do not distinguish the three roles. A viewer and an admin could create an organization, assign a product subscription, set an override and suspend an organization, all of which the billing API denies to them (403). The owner must approve the permissions for those writes and the code must enforce them **before** Phase 9.1.C. No permission was invented or changed in Phase 9.1.B.

**Disabled administrators (F1):** the billing API honours a disabled account after at most the permission cache (30 s, measured 31 s); the console API is immediate. Set `Billing__AdminAuth__PermissionCacheSeconds=0` in production.

## 5. Rate limiting and abuse protection

* Login: 10 attempts per 5 minutes per client IP, plus an account lock after repeated failures (`failed_login_count`, `locked_until`). Billing token: 30 per 5 minutes per administrator.
* Swagger is only enabled when the environment is `Development`; confirm `ASPNETCORE_ENVIRONMENT=Production` on the production app.
* **Verify before production:** Nexa-Api does not configure forwarded headers explicitly. Behind the Azure front end the per-IP limit may see the proxy address instead of the client, which would let one client lock out everyone. Confirm the observed remote address and add forwarded-header handling if needed.
* Recommended: Azure App Service access restrictions or a WAF in front of `/api/auth/*`, limited to the corporate network or VPN.

## 6. Audit logging

* Console actions are written to the audit log with actor, IP and user agent.
* **Gap:** successful and failed logins are only in application logs. Recommended: audit `admin.login`, `admin.login_failed` and `admin.billing_token`, and alert on repeated failures.
* Keep audit evidence for at least the retention period required by the owner; do not purge during acceptance.

## 7. Recommended additional protection (MFA)

Password-only access to a console that can change prices, suspend customers and replay Stripe events is not enough for production. Recommended, in order of effort: (1) network restriction (VPN or IP allow-list) on the console and on `/api/auth/*`; (2) a second factor (TOTP or Microsoft Entra ID sign-in) for platform administrators; (3) shorter session lifetime; (4) a separate hostname for the console. This is a product decision and a code change; it is not done in this phase.

## 8. Production deployment sequence (for Phase 9.1.C and 9.1.D)

1. Owner authorization for each step.
2. Deploy the Nexa-Api build that contains `Admin/` **with the secret still unset** (the console stays closed). Smoke test the product APIs.
3. Create the secret in Key Vault; add the Key Vault references to the app settings.
4. Add the production console origin to `Cors__AllowedOrigins__0`.
5. Create the first `superadmin` with the seed command.
6. Deploy the Nexa-Web SPA built with `VITE_API_BASE_URL` and `VITE_NEXA_API_BASE_URL` set to the production Nexa-Api origin (build-time values; no secret is embedded).
7. Sign in, verify the role matrix with a viewer and an admin account, then enable the network restriction.
8. Monitor logins, 401/403 rates and audit entries for the first week.

## 9. Rollback

* Fastest: remove `AdminConsole__Jwt__SecretKey` (or set it empty). Every console call is rejected within a restart; product traffic is not affected.
* Disable all administrator accounts (`UPDATE platform_admins SET status = 'disabled'`).
* Remove the console origin from `Cors__AllowedOrigins__0`.
* Redeploy the previous Nexa-Api build if needed. The change adds no database schema, so there is nothing to revert in the database.
