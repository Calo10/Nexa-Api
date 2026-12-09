using NexaApi.Billing.Auth;

namespace NexaApi.Admin;

/// <summary>
/// Authorization policies for the console API (/api/...). They are the same permissions that guard /v1/admin/billing
/// (BillingPermissions), evaluated for a console session: an operation requires the same permission whichever route performs it.
/// Deny by default: every action of a console controller must declare one of these (enforced by ConsoleAuthorizationCoverageTests).
/// </summary>
public static class ConsolePolicies
{
    private const string P = "console-perm:";

    public const string DashboardRead = P + BillingPermissions.DashboardRead;
    public const string ProductsRead = P + BillingPermissions.ProductsRead;
    public const string ProductsManage = P + BillingPermissions.ProductsManage;
    public const string PlansRead = P + BillingPermissions.PlansRead;
    public const string PlansManage = P + BillingPermissions.PlansManage;
    public const string FeaturesManage = P + BillingPermissions.FeaturesManage;
    public const string SubscriptionsRead = P + BillingPermissions.SubscriptionsRead;
    public const string SubscriptionsManage = P + BillingPermissions.SubscriptionsManage;
    public const string OrganizationsRead = P + BillingPermissions.OrganizationsRead;
    public const string OverridesManage = P + BillingPermissions.OverridesManage;
    public const string AuditRead = P + BillingPermissions.AuditRead;
    public const string OrganizationsManage = P + BillingPermissions.OrganizationsManage;
    public const string OrganizationsSuspend = P + BillingPermissions.OrganizationsSuspend;
    public const string SubscriptionsAssign = P + BillingPermissions.SubscriptionsAssign;
    public const string UsersManage = P + BillingPermissions.UsersManage;

    /// <summary>Destructive or platform-level operations with no delegable permission (organization deletion). Superadmin only.</summary>
    public const string SuperadminOnly = BillingPermissions.ConsoleSuperadminPolicy;
}
