using Dapper;
using NexaApi.Admin.Data;

namespace NexaApi.Admin.Services;

/// <summary>
/// Operator CLI for billing console permissions (dbo.platform_admin_permissions). There is deliberately no HTTP endpoint for this:
/// an administrator can never grant permissions to themselves through the console.
///   dotnet run -- grant-billing  &lt;email&gt; &lt;bundle|permission&gt; "&lt;reason&gt;"
///   dotnet run -- revoke-billing &lt;email&gt; &lt;bundle|permission&gt;
///   dotnet run -- list-billing   &lt;email&gt;
/// Permission names must match Nexa-Api Billing/Auth/BillingPermissions.cs.
/// </summary>
public static class BillingGrantCli
{
    public static readonly string[] Permissions =
    [
        "billing.dashboard.read", "billing.products.read", "billing.products.manage", "billing.plans.read", "billing.plans.manage",
        "billing.features.manage", "billing.subscriptions.read", "billing.subscriptions.manage", "billing.organizations.read",
        "billing.overrides.manage", "billing.addons.manage", "billing.custom_agreements.manage", "billing.invoices.read", "billing.ai_usage.read",
        "billing.ai_pricing.manage", "billing.stripe_events.read", "billing.stripe_events.replay", "billing.audit.read", "billing.settings.manage",
    ];

    private static readonly string[] ReadOnly = Permissions.Where(p => p.EndsWith(".read", StringComparison.Ordinal)).ToArray();

    public static readonly Dictionary<string, string[]> Bundles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["billing_admin"] = Permissions,
        ["billing_operator"] = [.. ReadOnly, "billing.subscriptions.manage", "billing.overrides.manage", "billing.addons.manage", "billing.stripe_events.replay"],
        ["billing_readonly"] = ReadOnly,
    };

    public static string[]? Expand(string value) =>
        Bundles.TryGetValue(value, out var b) ? b : Permissions.Contains(value, StringComparer.Ordinal) ? [value] : null;

    public static async Task<int> RunAsync(IServiceProvider services, string command, string[] args)
    {
        if (args.Length < (command == "list-billing" ? 1 : 2) || (command == "grant-billing" && args.Length < 3))
        {
            Console.Error.WriteLine("Usage: grant-billing <email> <bundle|permission> \"<reason>\" | revoke-billing <email> <bundle|permission> | list-billing <email>");
            Console.Error.WriteLine($"Bundles: {string.Join(", ", Bundles.Keys)}");
            return 1;
        }
        var email = Validation.NormalizeEmail(args[0]);
        if (email is null) { Console.Error.WriteLine("Invalid email."); return 1; }

        using var scope = services.CreateScope();
        var admins = scope.ServiceProvider.GetRequiredService<IPlatformAdminsRepository>();
        var admin = await admins.GetByEmailAsync(email);
        if (admin is null) { Console.Error.WriteLine("Platform admin not found (create it first with seed-admin)."); return 1; }
        using var connection = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>().CreateConnection();
        var exists = await connection.ExecuteScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'dbo.platform_admin_permissions', N'U') IS NULL THEN 0 ELSE 1 END");
        if (exists == 0) { Console.Error.WriteLine("dbo.platform_admin_permissions is missing: apply Nexa-Api scripts/billing/005-billing-admin-console.sql."); return 1; }

        if (command == "list-billing")
        {
            var rows = await connection.QueryAsync<(string Permission, string GrantedBy, DateTime GrantedAt)>(
                "SELECT permission, granted_by, granted_at FROM dbo.platform_admin_permissions WHERE admin_id = @Id ORDER BY permission", new { admin.Id });
            Console.WriteLine($"{admin.Email} role={admin.Role} status={admin.Status}");
            foreach (var r in rows) Console.WriteLine($"  {r.Permission}  (by {r.GrantedBy}, {r.GrantedAt:u})");
            return 0;
        }

        var permissions = Expand(args[1].Trim());
        if (permissions is null) { Console.Error.WriteLine($"Unknown permission or bundle '{args[1]}'."); return 1; }
        var operatorName = $"cli:{Environment.UserName}";
        if (command == "grant-billing")
        {
            var reason = args[2].Trim();
            if (reason.Length < 3) { Console.Error.WriteLine("A reason is required."); return 1; }
            foreach (var p in permissions)
                await connection.ExecuteAsync(@"
                    IF NOT EXISTS (SELECT 1 FROM dbo.platform_admin_permissions WHERE admin_id = @Id AND permission = @P)
                        INSERT INTO dbo.platform_admin_permissions (admin_id, permission, granted_by, reason) VALUES (@Id, @P, @By, @Reason)",
                    new { admin.Id, P = p, By = operatorName, Reason = reason });
            await Audit(connection, "billing.permissions_granted", admin.Id, operatorName, permissions, reason);
            Console.WriteLine($"Granted {permissions.Length} permission(s) to {admin.Email}.");
        }
        else
        {
            await connection.ExecuteAsync("DELETE FROM dbo.platform_admin_permissions WHERE admin_id = @Id AND permission IN @Ps", new { admin.Id, Ps = permissions });
            await Audit(connection, "billing.permissions_revoked", admin.Id, operatorName, permissions, null);
            Console.WriteLine($"Revoked {permissions.Length} permission(s) from {admin.Email}.");
        }
        return 0;
    }

    private static Task Audit(System.Data.IDbConnection c, string action, Guid adminId, string actor, string[] permissions, string? reason) =>
        c.ExecuteAsync(@"INSERT INTO dbo.audit_log (id, org_id, actor_user_id, action, entity_type, entity_id, metadata, created_at)
                         VALUES (NEWID(), NULL, NULL, @Action, N'platform_admin', @AdminId, @Meta, SYSUTCDATETIME())",
            new { Action = action, AdminId = adminId, Meta = System.Text.Json.JsonSerializer.Serialize(new { source = "nexa-admin-cli", actor, data = new { permissions, reason } }) });
}
