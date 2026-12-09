using NexaApi.Admin.Data;

namespace NexaApi.Admin.Services;

/// <summary>Creates or resets a platform admin from the command line (bootstrap the first superadmin).</summary>
public static class AdminSeeder
{
    private static readonly string[] Roles = ["superadmin", "admin", "viewer"];

    public static async Task<int> RunAsync(IServiceProvider services, string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("Usage: dotnet run -- seed-admin <email> \"<Full Name>\" [superadmin|admin|viewer]");
            return 1;
        }

        var email = Validation.NormalizeEmail(args[0]);
        if (email is null) { Console.Error.WriteLine("Invalid email."); return 1; }
        var fullName = args.Length > 1 && !string.IsNullOrWhiteSpace(args[1]) ? args[1].Trim() : null;
        var role = args.Length > 2 ? args[2].Trim().ToLowerInvariant() : "admin";
        if (!Roles.Contains(role)) { Console.Error.WriteLine("Role must be superadmin, admin or viewer."); return 1; }

        var password = Environment.GetEnvironmentVariable("NEXA_ADMIN_PASSWORD");
        if (string.IsNullOrEmpty(password))
        {
            Console.Write("Password: ");
            password = Console.ReadLine();
        }
        if (string.IsNullOrEmpty(password) || password.Length < 10)
        {
            Console.Error.WriteLine("Password must be at least 10 characters.");
            return 1;
        }

        using var scope = services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IPlatformAdminsRepository>();
        var id = await repo.UpsertAsync(email, fullName, role, BCrypt.Net.BCrypt.HashPassword(password, workFactor: 12));
        using (var scope2 = services.CreateScope())
        using (var c = scope2.ServiceProvider.GetRequiredService<IDbConnectionFactory>().CreateConnection())
            await AdminLifecycleCli.WriteAuditAsync(c, "admin.security.admin_provisioned", id, $"cli:{Environment.UserName}", new { role });
        Console.WriteLine($"Platform admin ready: {email} ({role}) id={id}");
        return 0;
    }
}
