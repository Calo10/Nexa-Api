using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using NexaApi.Billing.Admin;
using NexaApi.Billing.Auth;
using NexaApi.Billing.Controllers;
using NexaApi.Billing.Domain;

namespace NexaApi.Tests.Billing;

public class AdminAuthorizationTests
{
    private sealed class FakeDirectory : IPlatformAdminDirectory
    {
        public Dictionary<Guid, PlatformAdmin> Admins { get; } = new();
        public Task<PlatformAdmin?> GetAsync(Guid adminId, CancellationToken ct) => Task.FromResult(Admins.GetValueOrDefault(adminId));
    }

    private static PlatformAdmin Admin(string role, bool active = true, params string[] grants)
    {
        var perms = new HashSet<string>(BillingPermissions.ForRole(role));
        foreach (var g in grants) perms.UnionWith(BillingPermissions.Bundles.TryGetValue(g, out var b) ? b : new[] { g });
        return new PlatformAdmin(Guid.NewGuid(), $"{role}@test.local", role, role, active, perms, grants);
    }

    private static ClaimsPrincipal AdminPrincipal(Guid id, string email = "a@test.local") =>
        new(new ClaimsIdentity(new[] { new Claim("sub", id.ToString()), new Claim("email", email) }, PlatformAdminAuth.Scheme));

    private static ClaimsPrincipal ServicePrincipal(string scope) =>
        new(new ClaimsIdentity(new[] { new Claim(ServiceAuth.ScopeClaim, scope), new Claim(ServiceAuth.ClientClaim, "nexthire") }, ServiceAuth.Scheme));

    private static ClaimsPrincipal OrgUserPrincipal() =>
        new(new ClaimsIdentity(new[] { new Claim("sub", Guid.NewGuid().ToString()), new Claim("org_id", Guid.NewGuid().ToString()), new Claim("role", "owner") }, "Bearer"));

    private static async Task<bool> Allowed(ClaimsPrincipal user, string? permission, FakeDirectory dir)
    {
        var req = new BillingPermissionRequirement(permission);
        var ctx = new AuthorizationHandlerContext(new[] { req }, user, null);
        await new BillingPermissionHandler(dir).HandleAsync(ctx);
        return ctx.HasSucceeded;
    }

    [Fact]
    public async Task Superadmin_holds_every_billing_permission()
    {
        var dir = new FakeDirectory();
        var a = Admin("superadmin");
        dir.Admins[a.Id] = a;
        foreach (var p in BillingPermissions.All) Assert.True(await Allowed(AdminPrincipal(a.Id), p, dir), p);
    }

    [Fact]
    public async Task Platform_admin_without_grant_is_read_only()
    {
        var dir = new FakeDirectory();
        var a = Admin("admin");
        dir.Admins[a.Id] = a;
        Assert.True(await Allowed(AdminPrincipal(a.Id), BillingPermissions.InvoicesRead, dir));
        Assert.False(await Allowed(AdminPrincipal(a.Id), BillingPermissions.PlansManage, dir));
        Assert.False(await Allowed(AdminPrincipal(a.Id), BillingPermissions.StripeEventsReplay, dir));
        Assert.False(await Allowed(AdminPrincipal(a.Id), BillingPermissions.SettingsManage, dir));
    }

    [Fact]
    public async Task Viewer_only_sees_dashboard_and_catalog()
    {
        var dir = new FakeDirectory();
        var a = Admin("viewer");
        dir.Admins[a.Id] = a;
        Assert.True(await Allowed(AdminPrincipal(a.Id), BillingPermissions.DashboardRead, dir));
        Assert.False(await Allowed(AdminPrincipal(a.Id), BillingPermissions.OrganizationsRead, dir));
        Assert.False(await Allowed(AdminPrincipal(a.Id), BillingPermissions.AuditRead, dir));
    }

    [Fact]
    public async Task Operator_bundle_grants_operations_but_not_catalog_management()
    {
        var dir = new FakeDirectory();
        var a = Admin("admin", true, "billing_operator");
        dir.Admins[a.Id] = a;
        Assert.True(await Allowed(AdminPrincipal(a.Id), BillingPermissions.SubscriptionsManage, dir));
        Assert.True(await Allowed(AdminPrincipal(a.Id), BillingPermissions.StripeEventsReplay, dir));
        Assert.False(await Allowed(AdminPrincipal(a.Id), BillingPermissions.PlansManage, dir));
        Assert.False(await Allowed(AdminPrincipal(a.Id), BillingPermissions.AiPricingManage, dir));
    }

    [Fact]
    public async Task Disabled_or_unknown_admin_is_denied()
    {
        var dir = new FakeDirectory();
        var a = Admin("superadmin", active: false);
        dir.Admins[a.Id] = a;
        Assert.False(await Allowed(AdminPrincipal(a.Id), BillingPermissions.DashboardRead, dir));
        Assert.False(await Allowed(AdminPrincipal(a.Id), null, dir));
        Assert.False(await Allowed(AdminPrincipal(Guid.NewGuid()), BillingPermissions.DashboardRead, dir));
    }

    [Fact]
    public async Task Organization_users_never_reach_the_console_even_as_org_owner()
    {
        var dir = new FakeDirectory();
        Assert.False(await Allowed(OrgUserPrincipal(), null, dir));
        Assert.False(await Allowed(OrgUserPrincipal(), BillingPermissions.DashboardRead, dir));
    }

    [Fact]
    public async Task Admin_claims_from_another_scheme_are_ignored()
    {
        var dir = new FakeDirectory();
        var a = Admin("superadmin");
        dir.Admins[a.Id] = a;
        var forged = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", a.Id.ToString()) }, "Bearer"));
        Assert.False(await Allowed(forged, BillingPermissions.PlansManage, dir));
    }

    [Fact]
    public async Task Billing_admin_service_clients_keep_full_access_and_internal_clients_get_none()
    {
        var dir = new FakeDirectory();
        Assert.True(await Allowed(ServicePrincipal(ServiceAuth.AdminScope), BillingPermissions.PlansManage, dir));
        Assert.True(await Allowed(ServicePrincipal(ServiceAuth.AdminScope), null, dir));
        Assert.False(await Allowed(ServicePrincipal(ServiceAuth.InternalScope), BillingPermissions.DashboardRead, dir));
    }

    [Fact]
    public void Role_defaults_never_grant_writes_to_non_superadmins()
    {
        // Owner-approved policy (Phase 9.1.B): Admin = every read + organizations.manage + subscriptions.assign. Nothing else is a write.
        var approvedAdminWrites = new[] { BillingPermissions.OrganizationsManage, BillingPermissions.SubscriptionsAssign };
        Assert.Equal(approvedAdminWrites.OrderBy(x => x), BillingPermissions.ForRole("admin").Where(p => !p.EndsWith(".read", StringComparison.Ordinal)).OrderBy(x => x));
        foreach (var role in new[] { "viewer", "owner", "", null })
            Assert.DoesNotContain(BillingPermissions.ForRole(role), p => !p.EndsWith(".read", StringComparison.Ordinal));
        Assert.Empty(BillingPermissions.ForRole("owner"));
    }

    [Fact]
    public void Every_policy_constant_maps_to_a_known_permission()
    {
        var policies = typeof(BillingPolicies).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (string)f.GetValue(null)!).ToList();
        Assert.Equal(BillingPermissions.All.Count, policies.Count);
        foreach (var p in BillingPermissions.All) Assert.Contains(BillingPermissions.Policy(p), policies);
    }

    [Theory]
    [InlineData(typeof(AdminConsoleController))]
    [InlineData(typeof(AdminBillingController))]
    [InlineData(typeof(AgreementsController))]
    public void Every_admin_action_requires_a_specific_permission(Type controller)
    {
        var classPolicy = controller.GetCustomAttributes<AuthorizeAttribute>().Select(a => a.Policy).ToList();
        Assert.Contains(BillingPermissions.ConsolePolicy, classPolicy);
        Assert.Empty(controller.GetCustomAttributes<AllowAnonymousAttribute>());
        var actions = controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any()).ToList();
        Assert.NotEmpty(actions);
        foreach (var action in actions)
        {
            Assert.Empty(action.GetCustomAttributes<AllowAnonymousAttribute>());
            if (action.Name == nameof(AdminConsoleController.Me)) continue; // identity only, returns the caller's own permissions
            var policies = action.GetCustomAttributes<AuthorizeAttribute>().Select(a => a.Policy).ToList();
            Assert.True(policies.Any(p => p is not null && p.StartsWith("billing-perm:", StringComparison.Ordinal)), $"{controller.Name}.{action.Name} has no permission policy");
        }
    }

    [Theory]
    [InlineData(typeof(AdminConsoleController))]
    [InlineData(typeof(AgreementsController))]
    public void Mutating_routes_require_manage_or_replay_permissions(Type controller)
    {
        var actions = controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any(h => h.HttpMethods.Any(v => v is "PUT" or "PATCH" or "DELETE")
                                                                                || (h.HttpMethods.Contains("POST") && h.Template?.Contains("preview") != true
                                                                                    && h.Template?.Contains("cost-estimate") != true)));
        foreach (var action in actions)
        {
            var policy = action.GetCustomAttributes<AuthorizeAttribute>().Single().Policy!;
            Assert.True(policy.EndsWith(".manage", StringComparison.Ordinal) || policy.EndsWith(".replay", StringComparison.Ordinal), $"{action.Name}: {policy}");
        }
    }

    [Fact]
    public void Actor_comes_from_the_admin_token_not_from_headers()
    {
        var ctx = new DefaultHttpContext { User = AdminPrincipal(Guid.NewGuid(), "ops@nexa.test") };
        ctx.Request.Headers["X-Nexa-Actor"] = "someone-else";
        Assert.Equal("admin:ops@nexa.test", BillingActor.Of(ctx));

        var svc = new DefaultHttpContext { User = ServicePrincipal(ServiceAuth.AdminScope) };
        svc.Request.Headers["X-Nexa-Actor"] = "jane\r\n";
        Assert.Equal("service:nexthire/jane", BillingActor.Of(svc));
    }
}

public class RevenueMathTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid();

    private static RecurringLine L(Guid org, string plan, string status, string interval, long amount, int qty = 1, bool addon = false, string currency = "USD") =>
        new(org, "nexthire", plan, status, interval, currency, amount, qty, addon);

    [Fact]
    public void Commercial_prices_normalize_to_their_monthly_value()
    {
        Assert.Equal(14900, RevenueMath.MonthlyMinor("month", 14900, 1));
        Assert.Equal(11900, RevenueMath.MonthlyMinor("year", 142800, 1));   // Starter annual 1428 / 12
        Assert.Equal(31900, RevenueMath.MonthlyMinor("year", 382800, 1));   // Professional annual 3828 / 12
        Assert.Equal(63900, RevenueMath.MonthlyMinor("year", 766800, 1));   // Business annual 7668 / 12
        Assert.Equal(0, RevenueMath.MonthlyMinor("one_time", 4900, 1));     // AI Boost is never MRR
    }

    [Fact]
    public void Annual_division_rounds_half_away_from_zero()
    {
        Assert.Equal(1, RevenueMath.MonthlyMinor("year", 6, 1));    // 0.5 → 1
        Assert.Equal(83, RevenueMath.MonthlyMinor("year", 1000, 1)); // 83.33 → 83
    }

    [Fact]
    public void Mrr_includes_recurring_addons_and_excludes_trial_canceled_and_one_time()
    {
        var lines = new[]
        {
            L(A, "nexthire_starter", "active", "month", 14900),
            L(A, "nexthire_starter", "active", "month", 3900, 2, addon: true),
            L(B, "nexthire_business", "past_due", "year", 766800),
            L(Guid.NewGuid(), "nexthire_professional", "trialing", "month", 39900),
            L(Guid.NewGuid(), "nexthire_professional", "canceled", "month", 39900),
            L(Guid.NewGuid(), "nexthire_professional", "incomplete", "month", 39900),
            L(A, "nexthire_starter", "active", "one_time", 4900, addon: true),
        };
        var s = RevenueMath.Summarize(lines);
        Assert.Equal(14900 + 63900, s.PlanMrrMinor);
        Assert.Equal(7800, s.AddonMrrMinor);
        Assert.Equal(14900 + 7800 + 63900, s.MrrMinor);
        Assert.Equal(s.MrrMinor * 12, s.ArrMinor);
        Assert.Equal(2, s.PayingOrganizations);
        Assert.Empty(s.OtherCurrencies);
    }

    [Fact]
    public void Other_currencies_are_reported_not_converted()
    {
        var s = RevenueMath.Summarize(new[] { L(A, "p", "active", "month", 1000), L(B, "p", "active", "month", 5000, currency: "EUR") });
        Assert.Equal(1000, s.MrrMinor);
        Assert.Equal(new[] { "EUR" }, s.OtherCurrencies);
    }

    [Fact]
    public void Empty_input_yields_zero_not_fabricated_values()
    {
        var s = RevenueMath.Summarize(Array.Empty<RecurringLine>());
        Assert.Equal(0, s.MrrMinor);
        Assert.Equal(0, s.PayingOrganizations);
        Assert.Empty(s.ByPlan);
    }

    [Fact]
    public void Usage_ratio_ignores_unlimited_and_missing_limits()
    {
        Assert.Null(RevenueMath.UsageRatio(null, false, 10, 0));
        Assert.Null(RevenueMath.UsageRatio(100, true, 10, 0));
        Assert.Null(RevenueMath.UsageRatio(0, false, 10, 0));
        Assert.Equal(0.85m, RevenueMath.UsageRatio(100, false, 80, 5));
    }

    [Fact]
    public void Paging_and_ranges_are_bounded()
    {
        Assert.Equal(100, PageRequest.Of(1, 10_000).PageSize);
        Assert.Equal(1, PageRequest.Of(-3, 10).Page);
        Assert.Equal(25, PageRequest.Of(null, null).PageSize);
        var now = new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
        var r = DateRange.Of(null, null, now);
        Assert.Equal(30, (r.To - r.From).TotalDays, 1);
        Assert.Equal("day", r.Bucket);
        Assert.Equal("month", DateRange.Of(now.AddYears(-10), now, now).Bucket);
        Assert.True((now - DateRange.Of(now.AddYears(-10), now, now).From).TotalDays <= 366 * 3 + 1);
    }
}

public class EntitlementExplanationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private static FeatureDefinition F(string key, string type, string rollout = "available") =>
        new($"nexthire.{key}", "nexthire", type, null, null, rollout, true, key, "test");

    private static (EntitlementInputs, EffectiveEntitlements) Build(AccessDecision? access = null, List<OverrideValue>? overrides = null)
    {
        var features = new List<FeatureDefinition>
        {
            F("users.recruiter.max", FeatureValueType.Capacity), F("ai.enabled", FeatureValueType.Boolean),
            F("integrations.api", FeatureValueType.Boolean, "disabled"), F("ai.tokens.monthly", FeatureValueType.Consumption),
        };
        var plan = new Dictionary<string, EntitlementValue>
        {
            ["nexthire.users.recruiter.max"] = new(null, 2), ["nexthire.ai.enabled"] = new(true, null),
            ["nexthire.integrations.api"] = new(true, null), ["nexthire.ai.tokens.monthly"] = new(null, 1_000_000),
        };
        var addons = new List<AddonContribution> { new("nexthire.users.recruiter.max", new(null, 1), 3) };
        var inputs = new EntitlementInputs(Guid.NewGuid(), "nexthire", "active", "nexthire_starter", "Starter", "month", access ?? new AccessDecision(AccessLevel.Full, "active"),
            new UsagePeriod(Now.AddDays(-5), Now.AddDays(25)), features, plan, addons, overrides ?? new(),
            new Dictionary<string, UsageSnapshot> { ["nexthire.ai.tokens.monthly"] = new("nexthire.ai.tokens.monthly", 900_000, 50_000) }, new Dictionary<string, long>());
        return (inputs, EntitlementResolver.Resolve(inputs, Now));
    }

    [Fact]
    public void Explains_plan_plus_addon_quantity_and_matches_resolver()
    {
        var (inputs, resolved) = Build();
        var e = EntitlementResolver.Explain(inputs, resolved).Single(x => x.Key == "users.recruiter.max");
        Assert.Equal(2, e.PlanLimit);
        Assert.Equal(3, Assert.Single(e.Addons).Contribution);
        Assert.Equal(5, e.EffectiveLimit);
        Assert.Equal("plan+addon", e.Source);
        Assert.Null(e.Restriction);
        foreach (var x in EntitlementResolver.Explain(inputs, resolved))
        {
            Assert.Equal(resolved.Features[x.Key].Limit, x.EffectiveLimit);
            Assert.Equal(resolved.Features[x.Key].Enabled, x.EffectiveEnabled);
        }
    }

    [Fact]
    public void Override_and_rollout_restrictions_are_explicit()
    {
        var ov = new OverrideValue("nexthire.ai.tokens.monthly", new(null, 2_000_000), Now.AddDays(-1), Now.AddDays(10));
        var (inputs, resolved) = Build(overrides: new() { ov });
        var list = EntitlementResolver.Explain(inputs, resolved);
        var tokens = list.Single(x => x.Key == "ai.tokens.monthly");
        Assert.Equal(1_000_000, tokens.PlanLimit);
        Assert.Equal(2_000_000, tokens.Override!.Limit);
        Assert.Equal(2_000_000, tokens.EffectiveLimit);
        Assert.Equal(900_000, tokens.Used);
        Assert.Equal("rollout:disabled", list.Single(x => x.Key == "integrations.api").Restriction);
        Assert.False(list.Single(x => x.Key == "integrations.api").EffectiveEnabled);
    }

    [Fact]
    public void Suspension_is_reported_as_the_restriction()
    {
        var (inputs, resolved) = Build(access: new AccessDecision(AccessLevel.None, "subscription_suspended"));
        var ai = EntitlementResolver.Explain(inputs, resolved).Single(x => x.Key == "ai.enabled");
        Assert.True(ai.PlanEnabled);
        Assert.False(ai.EffectiveEnabled);
        Assert.Equal("access:subscription_suspended", ai.Restriction);
    }
}

public class StripeEventSanitizerTests
{
    [Fact]
    public void Payload_preview_keeps_only_whitelisted_fields()
    {
        var payload = """
        {"id":"evt_1","type":"invoice.paid","api_version":"2025-12-15.clover","created":1,"livemode":false,
         "data":{"object":{"id":"in_1","object":"invoice","amount_paid":14900,"currency":"usd","customer":"cus_1",
           "customer_email":"jane@example.com","customer_name":"Jane","customer_address":{"line1":"x"},
           "payment_settings":{"payment_method_types":["card"]},"default_payment_method":{"id":"pm_1","card":{"last4":"4242"}},
           "metadata":{"nexa_org_id":"o1","secret_note":"x"}}}}
        """;
        var json = JsonSerializer.Serialize(BillingConsoleService.SanitizePayload(payload));
        Assert.Contains("in_1", json);
        Assert.Contains("14900", json);
        Assert.Contains("nexa_org_id", json);
        Assert.DoesNotContain("jane@example.com", json);
        Assert.DoesNotContain("Jane\"", json);
        Assert.DoesNotContain("4242", json);
        Assert.DoesNotContain("line1", json);
        Assert.DoesNotContain("secret_note", json);
    }

    [Fact]
    public void Error_messages_are_redacted_and_bounded()
    {
        var fakeKey = "sk_" + "test_" + "ABCDEF123456"; // not a real key; split so secret scanners do not flag the test
        var err = BillingConsoleService.SanitizeError($"Failed for jane@example.com with key {fakeKey} " + new string('x', 2000));
        Assert.DoesNotContain("jane@example.com", err);
        Assert.DoesNotContain(fakeKey, err);
        Assert.True(err!.Length <= 1000);
        Assert.Null(BillingConsoleService.SanitizeError(null));
        Assert.Null(BillingConsoleService.SanitizePayload("not json"));
    }
}
