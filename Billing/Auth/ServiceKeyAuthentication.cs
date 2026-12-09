using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace NexaApi.Billing.Auth;

/// <summary>
/// Service-to-service authentication for internal (products → billing) and admin (console → billing) endpoints.
/// Clients are configured in "ServiceAuth:Clients"; only the SHA-256 hash of each key is stored in configuration,
/// so keys never live in source control. Header: X-Nexa-Service-Key.
/// </summary>
public class ServiceAuthOptions
{
    public const string SectionName = "ServiceAuth";
    public List<ServiceClient> Clients { get; set; } = new();
}

public class ServiceClient
{
    public string Id { get; set; } = "";
    /// <summary>Hex SHA-256 of the key (generate with: printf %s "$KEY" | shasum -a 256).</summary>
    public string KeySha256 { get; set; } = "";
    /// <summary>billing.internal and/or billing.admin.</summary>
    public List<string> Scopes { get; set; } = new();
    /// <summary>Products this client may act on (empty = all). E.g. NextHire → ["nexthire"].</summary>
    public List<string> Products { get; set; } = new();
    public bool Enabled { get; set; } = true;
}

public static class ServiceAuth
{
    public const string Scheme = "NexaServiceKey";
    public const string Header = "X-Nexa-Service-Key";
    public const string ScopeClaim = "scope";
    public const string ProductClaim = "billing_product";
    public const string ClientClaim = "client_id";
    public const string InternalScope = "billing.internal";
    public const string AdminScope = "billing.admin";

    public const string InternalPolicy = "BillingInternal";
    public const string AdminPolicy = "BillingAdmin";

    public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();

    /// <summary>True when the authenticated service client may act on the product.</summary>
    public static bool CanAccessProduct(ClaimsPrincipal user, string product)
    {
        var products = user.FindAll(ProductClaim).Select(c => c.Value).ToList();
        return products.Count == 0 || products.Contains("*") || products.Contains(product, StringComparer.OrdinalIgnoreCase);
    }
}

public class ServiceKeyAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly IOptionsMonitor<ServiceAuthOptions> _clients;

    public ServiceKeyAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
        IOptionsMonitor<ServiceAuthOptions> clients) : base(options, logger, encoder)
    {
        _clients = clients;
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(ServiceAuth.Header, out var values) || string.IsNullOrWhiteSpace(values.ToString()))
            return Task.FromResult(AuthenticateResult.NoResult());

        var presented = Encoding.UTF8.GetBytes(ServiceAuth.Hash(values.ToString().Trim()));
        foreach (var client in _clients.CurrentValue.Clients.Where(c => c.Enabled && !string.IsNullOrWhiteSpace(c.KeySha256)))
        {
            var expected = Encoding.UTF8.GetBytes(client.KeySha256.Trim().ToLowerInvariant());
            if (expected.Length != presented.Length || !CryptographicOperations.FixedTimeEquals(expected, presented)) continue;

            var claims = new List<Claim> { new(ServiceAuth.ClientClaim, client.Id), new(ClaimTypes.Name, $"service:{client.Id}") };
            claims.AddRange(client.Scopes.Select(s => new Claim(ServiceAuth.ScopeClaim, s)));
            claims.AddRange(client.Products.Select(p => new Claim(ServiceAuth.ProductClaim, p.ToLowerInvariant())));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, ServiceAuth.Scheme));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, ServiceAuth.Scheme)));
        }
        Logger.LogWarning("Rejected service key from {Ip}", Context.Connection.RemoteIpAddress);
        return Task.FromResult(AuthenticateResult.Fail("Invalid service key."));
    }
}
