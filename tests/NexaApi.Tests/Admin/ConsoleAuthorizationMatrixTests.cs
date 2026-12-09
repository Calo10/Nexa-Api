using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using NexaApi.Admin;
using NexaApi.Admin.Controllers;
using NexaApi.Admin.Services;
using NexaApi.Billing.Auth;
using NexaApi.Billing.Controllers;

namespace NexaApi.Tests.Admin;

/// <summary>
/// Phase 9.1.B F4. Every administrative route of BOTH APIs (/api/... and /v1/admin/billing/...) is evaluated for every role with the real
/// authorization handlers and the approved role defaults (BillingPermissions.ForRole). Nothing here is hard coded per route: the route
/// inventory comes from reflection, so a new route without a policy fails the build (deny by default).
/// </summary>
public class ConsoleAuthorizationMatrixTests
{
    private static readonly string[] Roles = ["superadmin", "admin", "viewer"];
    private static readonly HashSet<string> WriteVerbs = ["POST", "PUT", "PATCH", "DELETE"];

    private sealed record RouteInfo(string Api, string Controller, string Action, string Verb, string Template, string? Policy);

    private sealed class FakeDirectory : IPlatformAdminDirectory
    {
        public Dictionary<Guid, PlatformAdmin> Admins { get; } = new();
        public Task<PlatformAdmin?> GetAsync(Guid adminId, CancellationToken ct) => Task.FromResult(Admins.GetValueOrDefault(adminId));
    }

    private static IEnumerable<RouteInfo> Inventory()
    {
        var asm = typeof(AdminOrganizationsController).Assembly;
        foreach (var c in asm.GetTypes().Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract))
        {
            var route = c.GetCustomAttribute<RouteAttribute>()?.Template ?? "";
            var api = route.StartsWith("api/", StringComparison.Ordinal) || route == "api" ? "console" : route.StartsWith("v1/admin/billing", StringComparison.Ordinal) ? "billing" : null;
            if (api is null) continue;
            foreach (var m in c.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                foreach (var h in m.GetCustomAttributes<HttpMethodAttribute>())
                {
                    var policies = m.GetCustomAttributes<AuthorizeAttribute>().Select(a => a.Policy).Where(p => p is not null).ToList();
                    yield return new RouteInfo(api, c.Name, m.Name, h.HttpMethods.Single(), $"{route}/{h.Template}".TrimEnd('/'),
                        policies.LastOrDefault(p => p!.StartsWith("console-perm:") || p.StartsWith("billing-perm:") || p == BillingPermissions.ConsoleSuperadminPolicy)
                        ?? (m.GetCustomAttributes<AllowAnonymousAttribute>().Any() ? "anonymous" : policies.FirstOrDefault()));
                }
        }
    }

    private static PlatformAdmin Admin(string role) =>
        new(Guid.NewGuid(), $"{role}@test.local", role, role, true, new HashSet<string>(BillingPermissions.ForRole(role)), Array.Empty<string>());

    private static ClaimsPrincipal Console(Guid id) => new(new ClaimsIdentity([new Claim("sub", id.ToString()), new Claim("role", "platform_admin")], AdminConsoleAuth.Scheme));
    private static ClaimsPrincipal Billing(Guid id) => new(new ClaimsIdentity([new Claim("sub", id.ToString())], PlatformAdminAuth.Scheme));

    private static async Task<bool> Allowed(string policy, ClaimsPrincipal user, FakeDirectory dir)
    {
        if (policy == BillingPermissions.ConsoleSuperadminPolicy)
        {
            var c = new AuthorizationHandlerContext([new BillingSuperadminRequirement()], user, null);
            await new BillingSuperadminHandler(dir).HandleAsync(c);
            return c.HasSucceeded;
        }
        var permission = policy[(policy.IndexOf(':') + 1)..];
        var ctx = new AuthorizationHandlerContext([new BillingPermissionRequirement(permission)], user, null);
        await new BillingPermissionHandler(dir).HandleAsync(ctx);
        return ctx.HasSucceeded;
    }

    private static bool IsPolicyDecorated(string? p) => p is not null && (p.StartsWith("console-perm:") || p.StartsWith("billing-perm:") || p == BillingPermissions.ConsoleSuperadminPolicy);

    // Routes that only identify the caller or sign in; they read or change nothing about customers, catalog, subscriptions or administrators.
    private static readonly HashSet<string> IdentityRoutes =
    [
        "AdminAuthController.Login", "AdminAuthController.Me", "AdminAuthController.BillingToken", "AdminHealthController.Get",
        "AdminConsoleController.Me",
    ];

    [Fact]
    public void Inventory_covers_both_apis()
    {
        var all = Inventory().ToList();
        Assert.True(all.Count(r => r.Api == "billing") >= 85, $"billing routes: {all.Count(r => r.Api == "billing")}");
        Assert.True(all.Count(r => r.Api == "console") >= 41, $"console routes: {all.Count(r => r.Api == "console")}");
    }

    [Fact]
    public void Every_administrative_route_declares_a_permission_policy_deny_by_default()
    {
        var missing = Inventory().Where(r => !IdentityRoutes.Contains($"{r.Controller}.{r.Action}") && !IsPolicyDecorated(r.Policy))
            .Select(r => $"{r.Api}: {r.Verb} {r.Template} ({r.Controller}.{r.Action}) -> {r.Policy ?? "none"}").ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void Only_login_is_anonymous()
    {
        var anon = Inventory().Where(r => r.Policy == "anonymous").Select(r => $"{r.Controller}.{r.Action}").ToList();
        Assert.Equal(["AdminAuthController.Login"], anon);
    }

    [Fact]
    public void Console_policies_are_the_same_permissions_as_the_billing_policies()
    {
        foreach (var field in typeof(ConsolePolicies).GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy).Where(f => f.IsLiteral))
        {
            var value = (string)field.GetRawConstantValue()!;
            if (value == BillingPermissions.ConsoleSuperadminPolicy) continue;
            Assert.StartsWith("console-perm:", value);
            Assert.Contains(value["console-perm:".Length..], BillingPermissions.All);
            Assert.True(typeof(BillingPolicies).GetField(field.Name) is not null, $"{field.Name} has no billing twin");
            Assert.Equal(value["console-perm:".Length..], ((string)typeof(BillingPolicies).GetField(field.Name)!.GetValue(null)!)["billing-perm:".Length..]);
        }
    }

    [Fact]
    public void Every_write_route_needs_a_manage_or_replay_permission_or_the_superadmin()
    {
        var offenders = Inventory().Where(r => WriteVerbs.Contains(r.Verb) && !IdentityRoutes.Contains($"{r.Controller}.{r.Action}")
                && !r.Template.EndsWith("/preview", StringComparison.Ordinal) && !r.Template.EndsWith("entitlement-preview", StringComparison.Ordinal) && !r.Template.EndsWith("cost-estimate", StringComparison.Ordinal))
            .Where(r => !(r.Policy!.EndsWith(".manage", StringComparison.Ordinal) || r.Policy.EndsWith(".replay", StringComparison.Ordinal) || r.Policy.EndsWith(".assign", StringComparison.Ordinal)
                       || r.Policy.EndsWith(".suspend", StringComparison.Ordinal) || r.Policy == BillingPermissions.ConsoleSuperadminPolicy))
            .Select(r => $"{r.Api}: {r.Verb} {r.Template} -> {r.Policy}").ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public async Task Writes_follow_the_approved_policy_on_both_APIs_viewer_none_admin_only_ordinary_superadmin_all()
    {
        var dir = new FakeDirectory(); var users = Roles.ToDictionary(r => r, r => { var a = Admin(r); dir.Admins[a.Id] = a; return a; });
        var failures = new List<string>();
        foreach (var r in Inventory().Where(r => WriteVerbs.Contains(r.Verb) && IsPolicyDecorated(r.Policy)
                     && !r.Template.EndsWith("/preview", StringComparison.Ordinal) && !r.Template.EndsWith("entitlement-preview", StringComparison.Ordinal) && !r.Template.EndsWith("cost-estimate", StringComparison.Ordinal)))
        {
            foreach (var role in Roles)
            {
                var u = users[role]; var principal = r.Api == "console" ? Console(u.Id) : Billing(u.Id);
                var ok = await Allowed(r.Policy!, principal, dir);
                var perm = r.Policy![(r.Policy.IndexOf(':') + 1)..];
                var expected = role switch
                {
                    "superadmin" => true,
                    "admin" => perm is BillingPermissions.OrganizationsManage or BillingPermissions.SubscriptionsAssign,   // the only ordinary writes approved for Admin
                    _ => false,
                };
                if (ok != expected) failures.Add($"{role} {r.Verb} {r.Template}: allowed={ok}");
            }
        }
        Assert.Empty(failures);
    }

    [Fact]
    public async Task Role_by_role_read_access_matches_the_approved_defaults_on_both_apis()
    {
        var dir = new FakeDirectory(); var users = Roles.ToDictionary(r => r, r => { var a = Admin(r); dir.Admins[a.Id] = a; return a; });
        var failures = new List<string>();
        foreach (var r in Inventory().Where(r => IsPolicyDecorated(r.Policy)))
            foreach (var role in Roles)
            {
                var principal = r.Api == "console" ? Console(users[role].Id) : Billing(users[role].Id);
                var expected = r.Policy == BillingPermissions.ConsoleSuperadminPolicy ? role == "superadmin" : BillingPermissions.ForRole(role).Contains(r.Policy![(r.Policy.IndexOf(':') + 1)..]);
                if (await Allowed(r.Policy!, principal, dir) != expected) failures.Add($"{role} {r.Api} {r.Verb} {r.Template}");
            }
        Assert.Empty(failures);
        Assert.Equal(24, BillingPermissions.ForRole("superadmin").Count);   // 19 original + 5 approved identifiers
        Assert.Equal(11, BillingPermissions.ForRole("admin").Count);        // 9 reads + organizations.manage + subscriptions.assign
        Assert.Equal(3, BillingPermissions.ForRole("viewer").Count);
    }

    [Fact]
    public async Task Equivalent_operations_need_the_same_permission_on_every_route()
    {
        string P(string api, string verb, string template) => Inventory().Single(r => r.Api == api && r.Verb == verb && r.Template == template).Policy![(Inventory().First().Policy!.IndexOf(':') + 1)..].Split(':').Last();
        string Perm(RouteInfo r) => r.Policy!.Split(':').Last();
        var inv = Inventory().ToList();
        RouteInfo C(string v, string t) => inv.Single(r => r.Api == "console" && r.Verb == v && r.Template == t);
        RouteInfo B(string v, string t) => inv.Single(r => r.Api == "billing" && r.Verb == v && r.Template == t);
        Assert.Equal(Perm(B("POST", "v1/admin/billing/orgs/{orgId:guid}/products/{product}/manual-plan")), Perm(C("PUT", "api/organizations/{orgId:guid}/products/{productKey}/subscription")));
        Assert.Equal(Perm(B("PUT", "v1/admin/billing/orgs/{orgId:guid}/products/{product}/overrides/{featureKey}")), Perm(C("PUT", "api/organizations/{orgId:guid}/overrides/{featureKey}")));
        Assert.Equal(Perm(B("POST", "v1/admin/billing/plans")), Perm(C("POST", "api/plans")));
        Assert.Equal(Perm(B("PUT", "v1/admin/billing/plans/{planKey}/entitlements")), Perm(C("PUT", "api/plans/{planId:guid}/features")));
        Assert.Equal(Perm(B("POST", "v1/admin/billing/products")), Perm(C("POST", "api/products")));
        Assert.Equal(Perm(B("PATCH", "v1/admin/billing/features/{featureKey}")), Perm(C("PATCH", "api/features/{key}")));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Admin_cannot_suspend_manage_users_override_publish_or_touch_agreements()
    {
        var dir = new FakeDirectory(); var a = Admin("admin"); dir.Admins[a.Id] = a;
        foreach (var denied in new[] { ConsolePolicies.OrganizationsSuspend, ConsolePolicies.UsersManage, ConsolePolicies.SubscriptionsManage, ConsolePolicies.OverridesManage,
                     ConsolePolicies.PlansManage, ConsolePolicies.ProductsManage, ConsolePolicies.FeaturesManage, ConsolePolicies.SuperadminOnly,
                     "console-perm:" + BillingPermissions.CustomAgreementsManage, "console-perm:" + BillingPermissions.AgreementsManageOrdinary, "console-perm:" + BillingPermissions.SettingsManage })
            Assert.False(await Allowed(denied, Console(a.Id), dir), denied);
        foreach (var granted in new[] { ConsolePolicies.OrganizationsManage, ConsolePolicies.SubscriptionsAssign, ConsolePolicies.OrganizationsRead, ConsolePolicies.AuditRead })
            Assert.True(await Allowed(granted, Console(a.Id), dir), granted);
    }

    [Fact]
    public async Task Subscriptions_manage_covers_assign_but_assign_does_not_cover_manage()
    {
        var dir = new FakeDirectory();
        var manager = new PlatformAdmin(Guid.NewGuid(), "m@test.local", "m", "viewer", true, new HashSet<string> { BillingPermissions.SubscriptionsManage }, Array.Empty<string>());
        var assigner = new PlatformAdmin(Guid.NewGuid(), "a@test.local", "a", "viewer", true, new HashSet<string> { BillingPermissions.SubscriptionsAssign }, Array.Empty<string>());
        dir.Admins[manager.Id] = manager; dir.Admins[assigner.Id] = assigner;
        Assert.True(await Allowed(ConsolePolicies.SubscriptionsAssign, Console(manager.Id), dir));
        Assert.True(await Allowed(ConsolePolicies.SubscriptionsAssign, Console(assigner.Id), dir));
        Assert.False(await Allowed(ConsolePolicies.SubscriptionsManage, Console(assigner.Id), dir));
        Assert.False(await Allowed(ConsolePolicies.OrganizationsSuspend, Console(manager.Id), dir));   // suspension is no longer part of subscriptions.manage
    }

    [Fact]
    public void Suspension_routes_on_both_APIs_need_organizations_suspend_and_the_org_status_change_is_gated()
    {
        var suspend = Inventory().Where(r => r.Template.EndsWith("/suspend") || r.Template.EndsWith("/unsuspend")).ToList();
        Assert.NotEmpty(suspend);
        Assert.All(suspend, r => Assert.EndsWith(BillingPermissions.OrganizationsSuspend, r.Policy));
        var src = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../../../Admin/Controllers/AdminOrganizationsController.cs"));
        Assert.Contains("request.Status is not null && !await HoldsAsync(ConsolePolicies.OrganizationsSuspend)", src);
        Assert.Contains("EnsureApprovedPlanAsync", src);
    }

    [Fact]
    public async Task Identity_kinds_are_not_interchangeable()
    {
        var dir = new FakeDirectory(); var sa = Admin("superadmin"); dir.Admins[sa.Id] = sa;
        var org = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", sa.Id.ToString()), new Claim("org_id", Guid.NewGuid().ToString())], "Bearer"));
        Assert.False(await Allowed(ConsolePolicies.OrganizationsRead, org, dir));          // an organization token never resolves to an administrator
        var forged = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", sa.Id.ToString())], "SomeOtherScheme"));
        Assert.False(await Allowed(ConsolePolicies.SuperadminOnly, forged, dir));
        Assert.True(await Allowed(ConsolePolicies.SuperadminOnly, Console(sa.Id), dir));
        Assert.True(await Allowed(ConsolePolicies.SuperadminOnly, Billing(sa.Id), dir));
    }

    [Fact]
    public async Task A_disabled_or_unknown_administrator_and_a_removed_permission_are_refused_on_the_next_evaluation()
    {
        var dir = new FakeDirectory(); var a = Admin("superadmin"); dir.Admins[a.Id] = a;
        Assert.True(await Allowed(ConsolePolicies.SubscriptionsManage, Console(a.Id), dir));
        dir.Admins[a.Id] = a with { IsActive = false };                                          // disabled
        Assert.False(await Allowed(ConsolePolicies.SubscriptionsManage, Console(a.Id), dir));
        dir.Admins[a.Id] = a with { Permissions = new HashSet<string>(a.Permissions.Where(p => p != BillingPermissions.SubscriptionsManage)) };   // permission removed
        Assert.False(await Allowed(ConsolePolicies.SubscriptionsManage, Console(a.Id), dir));
        Assert.True(await Allowed(ConsolePolicies.OrganizationsRead, Console(a.Id), dir));
        Assert.False(await Allowed(ConsolePolicies.SubscriptionsManage, Console(Guid.NewGuid()), dir));   // unknown id
    }

    [Fact]
    public void The_permission_cache_is_off_by_default_so_revocation_is_immediate()
    {
        Assert.Equal(0, new PlatformAdminAuthOptions().PermissionCacheSeconds);
    }

    [Theory]
    [InlineData("200.5.58.129", "200.5.58.0/24")]
    [InlineData("::ffff:10.1.2.3", "10.1.2.0/24")]
    [InlineData("2001:db8:abcd:1234::1", "2001:0db8:abcd::/48")]
    public void Failed_sign_in_audit_stores_the_network_not_the_client_address(string ip, string expected) =>
        Assert.Equal(expected, SecurityAuditService.Network(IPAddress.Parse(ip)));

    [Fact]
    public void Failed_sign_in_audit_stores_a_short_hash_never_the_submitted_e_mail()
    {
        var h = SecurityAuditService.ShortHash("Someone@Example.com");
        Assert.Equal(12, h!.Length);
        Assert.Equal(h, SecurityAuditService.ShortHash(" someone@example.com "));
        Assert.DoesNotContain("someone", h, StringComparison.OrdinalIgnoreCase);
        Assert.Null(SecurityAuditService.ShortHash(null));
    }

    [Theory]
    [InlineData("{}", true)]                       // object without the value
    public void Override_input_rejects_missing_and_null_values_as_client_errors(string body, bool _)
    {
        var req = JsonSerializer.Deserialize<NexaApi.Billing.Dtos.OverrideRequest>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var ex = Assert.Throws<NexaApi.Billing.BillingException>(() => OverrideInput.Raw(req!.Value));
        Assert.Equal(400, ex.StatusCode);
        var ex2 = Assert.Throws<NexaApi.Billing.BillingException>(() => OverrideInput.Raw(JsonDocument.Parse("null").RootElement));
        Assert.Equal(400, ex2.StatusCode);
        Assert.Equal("{\"limit\":5}", OverrideInput.Raw(JsonDocument.Parse("{\"limit\":5}").RootElement));
    }
}
