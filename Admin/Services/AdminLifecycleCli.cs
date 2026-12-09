using Dapper;
using NexaApi.Admin.Data;

namespace NexaApi.Admin.Services;

/// <summary>
/// Operator CLI to disable or re-enable a platform administrator (no HTTP endpoint exists on purpose). Both are audited.
///   dotnet run -- disable-admin &lt;email&gt; "&lt;reason&gt;"      dotnet run -- enable-admin &lt;email&gt; "&lt;reason&gt;"
/// The change is read from the database on the next request by both administration APIs (no permission cache by default).
/// </summary>
public static class AdminLifecycleCli
{
    public static async Task<int> RunAsync(IServiceProvider services, string command, string[] args)
    {
        if (args.Length < 2 || args[1].Trim().Length < 3) { Console.Error.WriteLine("Usage: disable-admin|enable-admin <email> \"<reason>\""); return 1; }
        var email = Validation.NormalizeEmail(args[0]);
        if (email is null) { Console.Error.WriteLine("Invalid email."); return 1; }
        using var scope = services.CreateScope();
        var admin = await scope.ServiceProvider.GetRequiredService<IPlatformAdminsRepository>().GetByEmailAsync(email);
        if (admin is null) { Console.Error.WriteLine("Platform admin not found."); return 1; }
        var disable = command == "disable-admin";
        var status = disable ? "disabled" : "active";
        using var connection = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>().CreateConnection();
        await connection.ExecuteAsync("UPDATE dbo.platform_admins SET status = @Status, updated_at = SYSUTCDATETIME() WHERE id = @Id", new { Status = status, admin.Id });
        await WriteAuditAsync(connection, disable ? "admin.security.admin_disabled" : "admin.security.admin_enabled", admin.Id, $"cli:{Environment.UserName}",
            new { previous = admin.Status, reason = args[1].Trim() });
        Console.WriteLine($"{admin.Email}: {admin.Status} -> {status}");
        return 0;
    }

    public static Task WriteAuditAsync(System.Data.IDbConnection c, string action, Guid adminId, string actor, object data) =>
        c.ExecuteAsync(@"INSERT INTO dbo.audit_log (id, org_id, actor_user_id, action, entity_type, entity_id, metadata, created_at)
                         VALUES (NEWID(), NULL, NULL, @Action, N'platform_admin', @AdminId, @Meta, SYSUTCDATETIME())",
            new { Action = action, AdminId = adminId, Meta = System.Text.Json.JsonSerializer.Serialize(new { source = "nexa-admin-cli", actor, data }) });
}
