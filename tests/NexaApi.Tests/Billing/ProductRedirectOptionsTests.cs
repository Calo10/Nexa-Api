using Microsoft.Extensions.Configuration;
using NexaApi.Billing;
using Xunit;

namespace NexaApi.Tests.Billing;

public class ProductRedirectOptionsTests
{
    [Fact]
    public void Product_redirects_bind_from_configuration_case_insensitively()
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Billing:Stripe:CheckoutSuccessUrl"] = "https://global.example/ok",
            ["Billing:Stripe:Products:leadsphere:CheckoutSuccessUrl"] = "https://ls.example/billing/success",
            ["Billing:Stripe:Products:nexthire:PortalReturnUrl"] = "https://nh.example/settings",
        }).Build();
        var o = new BillingOptions();
        cfg.GetSection("Billing").Bind(o);

        Assert.Equal("https://ls.example/billing/success", o.Stripe.Products["LeadSphere"].CheckoutSuccessUrl);
        Assert.Equal("https://nh.example/settings", o.Stripe.Products["nexthire"].PortalReturnUrl);
        Assert.Null(o.Stripe.Products["nexthire"].CheckoutSuccessUrl);
        Assert.Equal("https://global.example/ok", o.Stripe.CheckoutSuccessUrl);
        Assert.False(o.Stripe.Products.ContainsKey("other"));
    }
}
