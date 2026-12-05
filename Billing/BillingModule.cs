using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.RateLimiting;
using NexaApi.Billing.Auth;
using NexaApi.Billing.Data;
using NexaApi.Billing.Services;
using NexaApi.Billing.Stripe;

namespace NexaApi.Billing;

/// <summary>Registration of the centralized billing module (keeps Program.cs changes to two lines).</summary>
public static class BillingModule
{
    public const string PublicRateLimit = "billing-public";
    public const string OrgRateLimit = "billing-org";
    public const string InternalRateLimit = "billing-internal";
    public const string AdminRateLimit = "billing-admin";
    public const string WebhookRateLimit = "billing-webhook";

    public static IServiceCollection AddNexaBilling(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<BillingOptions>(configuration.GetSection(BillingOptions.SectionName));
        services.Configure<ServiceAuthOptions>(configuration.GetSection(ServiceAuthOptions.SectionName));
        services.AddMemoryCache();
        services.AddSingleton(TimeProvider.System);

        services.AddScoped<BillingCatalogRepository>();
        services.AddScoped<OrgBillingRepository>();
        services.AddScoped<UsageLedger>();
        services.AddScoped<EntitlementService>();
        services.AddScoped<UsageService>();
        services.AddScoped<CreditService>();
        services.AddScoped<AiUsageService>();
        services.AddScoped<BillingAccountService>();
        services.AddScoped<BillingAdminService>();
        services.AddSingleton<IStripeGateway, StripeGateway>();
        services.AddScoped<StripeSubscriptionSync>();
        services.AddScoped<WebhookEventStore>();
        services.AddScoped<StripeWebhookProcessor>();
        services.AddScoped<CatalogSyncService>();
        services.AddScoped<BillingExceptionFilter>();
        services.AddSingleton<BillingMaintenanceWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<BillingMaintenanceWorker>());

        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, ServiceKeyAuthenticationHandler>(ServiceAuth.Scheme, null);
        services.AddAuthorization(options =>
        {
            options.AddPolicy(ServiceAuth.InternalPolicy, p => p.AddAuthenticationSchemes(ServiceAuth.Scheme).RequireAuthenticatedUser()
                .RequireClaim(ServiceAuth.ScopeClaim, ServiceAuth.InternalScope));
            options.AddPolicy(ServiceAuth.AdminPolicy, p => p.AddAuthenticationSchemes(ServiceAuth.Scheme).RequireAuthenticatedUser()
                .RequireClaim(ServiceAuth.ScopeClaim, ServiceAuth.AdminScope));
        });

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (ctx, _) =>
            {
                ctx.HttpContext.Response.Headers.RetryAfter = "60";
                return ValueTask.CompletedTask;
            };
            options.AddPolicy(PublicRateLimit, ctx => Window($"ip:{ctx.Connection.RemoteIpAddress}", 120));
            options.AddPolicy(WebhookRateLimit, ctx => Window($"ip:{ctx.Connection.RemoteIpAddress}", 1200));
            options.AddPolicy(OrgRateLimit, ctx => Window($"org:{ctx.User.FindFirst("org_id")?.Value ?? ctx.Connection.RemoteIpAddress?.ToString()}", 300));
            options.AddPolicy(InternalRateLimit, ctx => Window($"svc:{ctx.User.FindFirst(ServiceAuth.ClientClaim)?.Value ?? ctx.Connection.RemoteIpAddress?.ToString()}", 6000));
            options.AddPolicy(AdminRateLimit, ctx => Window($"adm:{ctx.User.FindFirst(ServiceAuth.ClientClaim)?.Value ?? ctx.Connection.RemoteIpAddress?.ToString()}", 600));
        });
        return services;
    }

    private static RateLimitPartition<string> Window(string key, int perMinute) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = perMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });

    /// <summary>Correlation ids for every request; must run before routing/auth.</summary>
    public static IApplicationBuilder UseNexaBillingCorrelation(this IApplicationBuilder app) => app.UseMiddleware<CorrelationIdMiddleware>();

    /// <summary>Rate limiting (after authentication, so limits can be partitioned per org / service client).</summary>
    public static IApplicationBuilder UseNexaBillingRateLimits(this IApplicationBuilder app) => app.UseRateLimiter();
}
