using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace NexaApi.Billing.Auth;

/// <summary>
/// Permissions of the billing administration console. Service clients with scope billing.admin hold all of them;
/// human platform administrators get them from their platform_admins role plus explicit grants (dbo.platform_admin_permissions).
/// Organization users (Nexa product JWTs) never hold any of them.
/// </summary>
public static class BillingPermissions
{
    public const string DashboardRead = "billing.dashboard.read";
    public const string ProductsRead = "billing.products.read";
    public const string ProductsManage = "billing.products.manage";
    public const string PlansRead = "billing.plans.read";
    public const string PlansManage = "billing.plans.manage";
    public const string FeaturesManage = "billing.features.manage";
    public const string SubscriptionsRead = "billing.subscriptions.read";
    public const string SubscriptionsManage = "billing.subscriptions.manage";
    public const string OrganizationsRead = "billing.organizations.read";
    public const string OverridesManage = "billing.overrides.manage";
    public const string AddonsManage = "billing.addons.manage";
    public const string CustomAgreementsManage = "billing.custom_agreements.manage";
    public const string InvoicesRead = "billing.invoices.read";
    public const string AiUsageRead = "billing.ai_usage.read";
    public const string AiPricingManage = "billing.ai_pricing.manage";
    public const string StripeEventsRead = "billing.stripe_events.read";
    public const string StripeEventsReplay = "billing.stripe_events.replay";
    public const string AuditRead = "billing.audit.read";
    public const string SettingsManage = "billing.settings.manage";
    // Phase 9.1.B (owner-approved identifiers). Organization lifecycle and customer operations that previously had no granular permission.
    public const string OrganizationsManage = "billing.organizations.manage";            // create organizations, edit ordinary data (name, timezone)
    public const string OrganizationsSuspend = "billing.organizations.suspend";          // suspend / reactivate (superadmin by default)
    public const string SubscriptionsAssign = "billing.subscriptions.assign";            // assign an APPROVED plan (active, public, not custom)
    public const string AgreementsManageOrdinary = "billing.agreements.manage_ordinary"; // reserved: no route uses it until "ordinary" is defined by the owner
    public const string UsersManage = "billing.users.manage";                            // customer members and account operations (superadmin by default)

    public static readonly IReadOnlyList<string> All = new[]
    {
        DashboardRead, ProductsRead, ProductsManage, PlansRead, PlansManage, FeaturesManage, SubscriptionsRead, SubscriptionsManage,
        OrganizationsRead, OverridesManage, AddonsManage, CustomAgreementsManage, InvoicesRead, AiUsageRead, AiPricingManage,
        StripeEventsRead, StripeEventsReplay, AuditRead, SettingsManage,
        OrganizationsManage, OrganizationsSuspend, SubscriptionsAssign, AgreementsManageOrdinary, UsersManage,
    };

    public static readonly IReadOnlyList<string> ReadOnly = All.Where(p => p.EndsWith(".read", StringComparison.Ordinal)).ToArray();

    /// <summary>Named grant bundles an operator can assign (CLI / SQL). "billing_admin" = every billing permission.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Bundles = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
    {
        ["billing_admin"] = All,
        ["billing_operator"] = ReadOnly.Concat(new[] { SubscriptionsManage, SubscriptionsAssign, OrganizationsSuspend, OverridesManage, AddonsManage, StripeEventsReplay }).ToArray(),
        ["billing_readonly"] = ReadOnly,
    };

    /// <summary>
    /// Defaults by platform_admins.role. A platform "admin" or "viewer" is NOT a billing administrator: only read access to the commercial
    /// dashboard and catalog. Write permissions require an explicit grant (or superadmin).
    /// </summary>
    public static IReadOnlyCollection<string> ForRole(string? role) => (role ?? "").ToLowerInvariant() switch
    {
        "superadmin" => All,
        // Admin: every read, plus ordinary operations the owner approved: create/edit organizations and assign approved plans.
        // NOT: suspension, customer users, ordinary-agreement management (not defined yet), overrides, catalog, settings, administrators.
        "admin" => ReadOnly.Concat(new[] { OrganizationsManage, SubscriptionsAssign }).ToArray(),
        "viewer" => new[] { DashboardRead, ProductsRead, PlansRead },
        _ => Array.Empty<string>(),
    };

    public static bool IsKnown(string permission) => All.Contains(permission, StringComparer.Ordinal);

    public static string Policy(string permission) => $"billing-perm:{permission}";

    /// <summary>Console = authenticated platform admin or billing.admin service client (class-level gate for every admin route).</summary>
    public const string ConsolePolicy = "BillingConsole";

    /// <summary>Same permission, evaluated for a console session (/api/...) instead of a billing delegation token.</summary>
    public static string ConsolePermissionPolicy(string permission) => $"console-perm:{permission}";

    /// <summary>
    /// Operations that have no granular permission yet (destructive organization operations, customer account operations). Deny by default:
    /// only the superadmin role. See docs/billing/admin-authorization-policy.md for the open mapping decisions.
    /// </summary>
    public const string ConsoleSuperadminPolicy = "console-superadmin";
}

public sealed class BillingPermissionRequirement : IAuthorizationRequirement
{
    public BillingPermissionRequirement(string? permission) => Permission = permission;
    /// <summary>Null = any billing permission (console access).</summary>
    public string? Permission { get; }
}

/// <summary>Grants a requirement to billing.admin service clients (all permissions) or to active platform admins holding the permission.</summary>
public sealed class BillingPermissionHandler : AuthorizationHandler<BillingPermissionRequirement>
{
    private readonly IPlatformAdminDirectory _directory;

    public BillingPermissionHandler(IPlatformAdminDirectory directory) => _directory = directory;

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, BillingPermissionRequirement requirement)
    {
        var user = context.User;
        if (IsServiceAdmin(user))
        {
            context.Succeed(requirement);
            return;
        }
        var admin = await ResolveAdminAsync(user, _directory);
        if (admin is null) return;
        if (requirement.Permission is null ? admin.Permissions.Count > 0 : Holds(admin, requirement.Permission))
            context.Succeed(requirement);
    }

    /// <summary>A permission is held directly; subscriptions.manage also covers subscriptions.assign (it is the broader capability).</summary>
    public static bool Holds(PlatformAdmin admin, string permission) =>
        admin.Permissions.Contains(permission)
        || (permission == BillingPermissions.SubscriptionsAssign && admin.Permissions.Contains(BillingPermissions.SubscriptionsManage));

    public static bool IsServiceAdmin(ClaimsPrincipal user) =>
        user.Identities.Any(i => i.IsAuthenticated && i.AuthenticationType == ServiceAuth.Scheme)
        && user.HasClaim(ServiceAuth.ScopeClaim, ServiceAuth.AdminScope);

    public static async Task<PlatformAdmin?> ResolveAdminAsync(ClaimsPrincipal user, IPlatformAdminDirectory directory)
    {
        // Two human admin identities exist and both resolve to the SAME database row and permissions: the billing delegation token and the
        // console session (/api/...). Organization and service identities never match.
        var identity = user.Identities.FirstOrDefault(i => i.IsAuthenticated
            && (i.AuthenticationType == PlatformAdminAuth.Scheme || i.AuthenticationType == NexaApi.Admin.AdminConsoleAuth.Scheme));
        if (identity is null) return null;
        if (!Guid.TryParse(identity.FindFirst("sub")?.Value, out var adminId)) return null;
        var admin = await directory.GetAsync(adminId, CancellationToken.None);
        return admin is { IsActive: true } ? admin : null;
    }
}

public sealed class BillingSuperadminRequirement : IAuthorizationRequirement { }

/// <summary>Deny-by-default gate for admin operations without a granular permission: the active superadmin only (read from the database on every request).</summary>
public sealed class BillingSuperadminHandler : AuthorizationHandler<BillingSuperadminRequirement>
{
    private readonly IPlatformAdminDirectory _directory;

    public BillingSuperadminHandler(IPlatformAdminDirectory directory) => _directory = directory;

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, BillingSuperadminRequirement requirement)
    {
        var admin = await BillingPermissionHandler.ResolveAdminAsync(context.User, _directory);
        if (admin is { Role: "superadmin" }) context.Succeed(requirement);
    }
}

/// <summary>Policy names for [Authorize(Policy = …)] (one per permission).</summary>
public static class BillingPolicies
{
    public const string DashboardRead = "billing-perm:" + BillingPermissions.DashboardRead;
    public const string ProductsRead = "billing-perm:" + BillingPermissions.ProductsRead;
    public const string ProductsManage = "billing-perm:" + BillingPermissions.ProductsManage;
    public const string PlansRead = "billing-perm:" + BillingPermissions.PlansRead;
    public const string PlansManage = "billing-perm:" + BillingPermissions.PlansManage;
    public const string FeaturesManage = "billing-perm:" + BillingPermissions.FeaturesManage;
    public const string SubscriptionsRead = "billing-perm:" + BillingPermissions.SubscriptionsRead;
    public const string SubscriptionsManage = "billing-perm:" + BillingPermissions.SubscriptionsManage;
    public const string OrganizationsRead = "billing-perm:" + BillingPermissions.OrganizationsRead;
    public const string OverridesManage = "billing-perm:" + BillingPermissions.OverridesManage;
    public const string AddonsManage = "billing-perm:" + BillingPermissions.AddonsManage;
    public const string CustomAgreementsManage = "billing-perm:" + BillingPermissions.CustomAgreementsManage;
    public const string InvoicesRead = "billing-perm:" + BillingPermissions.InvoicesRead;
    public const string AiUsageRead = "billing-perm:" + BillingPermissions.AiUsageRead;
    public const string AiPricingManage = "billing-perm:" + BillingPermissions.AiPricingManage;
    public const string StripeEventsRead = "billing-perm:" + BillingPermissions.StripeEventsRead;
    public const string StripeEventsReplay = "billing-perm:" + BillingPermissions.StripeEventsReplay;
    public const string AuditRead = "billing-perm:" + BillingPermissions.AuditRead;
    public const string SettingsManage = "billing-perm:" + BillingPermissions.SettingsManage;
    public const string OrganizationsManage = "billing-perm:" + BillingPermissions.OrganizationsManage;
    public const string OrganizationsSuspend = "billing-perm:" + BillingPermissions.OrganizationsSuspend;
    public const string SubscriptionsAssign = "billing-perm:" + BillingPermissions.SubscriptionsAssign;
    public const string AgreementsManageOrdinary = "billing-perm:" + BillingPermissions.AgreementsManageOrdinary;
    public const string UsersManage = "billing-perm:" + BillingPermissions.UsersManage;
}
