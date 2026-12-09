using System.Security.Claims;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NexaApi.Billing;
using NexaApi.Billing.Auth;
using NexaApi.Billing.Services;

namespace NexaApi.Tests.Billing;

public class SecurityTests
{
    [Fact]
    public void Service_key_hash_is_lowercase_sha256_hex()
    {
        var h = ServiceAuth.Hash("secret");
        Assert.Equal(64, h.Length);
        Assert.Equal("2bb80d537b1da3e38bd30361aa855686bde0eacd7162fef6a25fe97bf527a25b", h);
    }

    [Fact]
    public void Product_restriction_for_service_clients()
    {
        var nexthire = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ServiceAuth.ProductClaim, "nexthire") }, "test"));
        var all = new ClaimsPrincipal(new ClaimsIdentity(Array.Empty<Claim>(), "test"));
        Assert.True(ServiceAuth.CanAccessProduct(nexthire, "nexthire"));
        Assert.False(ServiceAuth.CanAccessProduct(nexthire, "leadsphere"));
        Assert.True(ServiceAuth.CanAccessProduct(all, "leadsphere"));
    }

    [Fact]
    public void Org_caller_reads_raw_and_mapped_claims()
    {
        var org = Guid.NewGuid();
        var user = Guid.NewGuid();
        var mapped = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.ToString()), new Claim("org_id", org.ToString()), new Claim(ClaimTypes.Role, "owner"),
        }, "jwt"));
        var caller = OrgCaller.From(mapped)!;
        Assert.Equal(user, caller.UserId);
        Assert.Equal(org, caller.OrgId);
        Assert.Equal("owner", caller.Role);
        Assert.Null(OrgCaller.From(new ClaimsPrincipal(new ClaimsIdentity())));
    }

    [Fact]
    public async Task Portal_sessions_fail_closed_without_a_portal_configuration()
    {
        // Stripe's account-default portal could offer plan switching outside Nexa's policy: no configuration, no portal.
        var ex = await Assert.ThrowsAsync<BillingException>(() => AccountService("https://app.nexthire.io")
            .CreatePortalSessionAsync(Guid.NewGuid(), "https://app.nexthire.io/billing", CancellationToken.None));
        Assert.Equal(409, ex.StatusCode);
        Assert.Equal("portal_not_configured", ex.Code);
    }

    private static BillingAccountService AccountService(params string[] origins) =>
        new(null!, null!, null!, null!, null!, Options.Create(new BillingOptions { AllowedRedirectOrigins = origins.ToList() }), TimeProvider.System,
            NullLogger<BillingAccountService>.Instance);

    [Theory]
    [InlineData("https://app.nexthire.io/billing/success")]
    [InlineData("https://APP.nexthire.io/x?y=1")]
    public void Allowed_redirects_pass(string url) => Assert.Equal(url, AccountService("https://app.nexthire.io").ValidateRedirect(url, "successUrl"));

    [Theory]
    [InlineData("https://evil.example/billing")]
    [InlineData("https://app.nexthire.io.evil.example/")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/relative/path")]
    [InlineData("")]
    public void Other_redirects_are_rejected(string url)
    {
        var ex = Assert.Throws<BillingException>(() => AccountService("https://app.nexthire.io").ValidateRedirect(url, "successUrl"));
        Assert.Equal(400, ex.StatusCode);
    }
}
