using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using NexaApi.Admin.Data;
using NexaApi.Admin.Exceptions;
using NexaApi.Admin.Options;
using NexaApi.Admin.Services;

namespace NexaApi.Admin;

/// <summary>
/// Authentication scheme and policy of the platform-administration console (Nexa-Web). The session token is a separate JWT
/// (issuer nexa-admin-api, audience nexa-admin-web, key AdminConsole:Jwt:SecretKey) and never touches the product-user scheme.
/// </summary>
public static class AdminConsoleAuth
{
    public const string Scheme = "AdminSession";
    public const string Policy = "PlatformAdminConsole";
}

public static class AdminConsoleModule
{
    public static IServiceCollection AddAdminConsole(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.Configure<AdminOptions>(configuration.GetSection(AdminOptions.SectionName));
        services.Configure<SqlResilienceOptions>(configuration.GetSection(SqlResilienceOptions.SectionName));
        services.AddScoped<AdminApiExceptionFilter>();

        // Data access (NexaCoreDB, the same database and connection string as the rest of Nexa-Api)
        services.AddSingleton<IDbConnectionFactory, DbConnectionFactory>();
        services.AddScoped<IPlatformAdminsRepository, PlatformAdminsRepository>();
        services.AddScoped<IUsersRepository, UsersRepository>();
        services.AddScoped<IOrganizationsRepository, OrganizationsRepository>();
        services.AddScoped<ICatalogRepository, CatalogRepository>();
        services.AddScoped<ILicensesRepository, LicensesRepository>();
        services.AddScoped<IProductMembersRepository, ProductMembersRepository>();
        services.AddScoped<IAuditRepository, AuditRepository>();
        services.AddScoped<IDashboardRepository, DashboardRepository>();

        // Services
        services.AddScoped<IAdminContext, AdminContext>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddSingleton<IJwtTokenService, JwtTokenService>();
        services.AddSingleton<IBillingTokenService, BillingTokenService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<ISecurityAuditService, SecurityAuditService>();
        services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationMiddlewareResultHandler, AdminAuditAuthorizationResultHandler>();
        services.AddScoped<ILicenseResolver, LicenseResolver>();
        services.AddScoped<IProductCatalogService, ProductCatalogService>();
        services.AddScoped<IPlansService, PlansService>();
        services.AddScoped<IOrganizationsService, OrganizationsService>();
        services.AddScoped<IUsersService, UsersService>();
        services.AddScoped<ILicensesService, LicensesService>();
        services.AddScoped<IDashboardService, DashboardService>();

        var jwt = configuration.GetSection("AdminConsole:Jwt");
        var secret = jwt["SecretKey"];
        // Not configured: the console endpoints answer 401/503 but the rest of Nexa-Api keeps starting (e.g. production before the owner enables it).
        var enabled = !string.IsNullOrWhiteSpace(secret);
        if (enabled && Encoding.UTF8.GetByteCount(secret!) < 32)
            throw new InvalidOperationException("AdminConsole:Jwt:SecretKey must be at least 32 bytes");

        services.AddAuthentication().AddJwtBearer(AdminConsoleAuth.Scheme, options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                ValidIssuer = jwt["Issuer"] ?? "nexa-admin-api",
                ValidAudience = jwt["Audience"] ?? "nexa-admin-web",
                // A random key per process when unconfigured: no token can validate, so every console call is rejected.
                IssuerSigningKey = new SymmetricSecurityKey(enabled ? Encoding.UTF8.GetBytes(secret!) : Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray()),
                // Tagged with the scheme so BillingPermissionHandler can tell a console session from any other bearer identity.
                AuthenticationType = AdminConsoleAuth.Scheme,
                NameClaimType = "email",
                RoleClaimType = "role",
                ClockSkew = TimeSpan.FromMinutes(2)
            };
        });

        services.AddScoped<IAuthorizationHandler, PlatformAdminHandler>();
        services.AddAuthorization(options =>
        {
            // Every console endpoint requires an active dbo.platform_admins account (disabling it revokes access immediately).
            options.AddPolicy(AdminConsoleAuth.Policy, new AuthorizationPolicyBuilder(AdminConsoleAuth.Scheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new PlatformAdminRequirement())
                .Build());
            // One policy per billing permission for the console session, backed by the SAME requirement, handler, directory and role defaults
            // as /v1/admin/billing, so an operation needs the same permission whichever route performs it.
            foreach (var permission in NexaApi.Billing.Auth.BillingPermissions.All)
                options.AddPolicy(NexaApi.Billing.Auth.BillingPermissions.ConsolePermissionPolicy(permission), new AuthorizationPolicyBuilder(AdminConsoleAuth.Scheme)
                    .RequireAuthenticatedUser()
                    .AddRequirements(new PlatformAdminRequirement(), new NexaApi.Billing.Auth.BillingPermissionRequirement(permission))
                    .Build());
            options.AddPolicy(NexaApi.Billing.Auth.BillingPermissions.ConsoleSuperadminPolicy, new AuthorizationPolicyBuilder(AdminConsoleAuth.Scheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new PlatformAdminRequirement(), new NexaApi.Billing.Auth.BillingSuperadminRequirement())
                .Build());
        });

        services.AddRateLimiter(options =>
        {
            options.AddPolicy("admin-login", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(5), QueueLimit = 0 }));
            options.AddPolicy("admin-billing-token", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirst("sub")?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(5), QueueLimit = 0 }));
        });
        return services;
    }
}
