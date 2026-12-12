using NexaApi.Billing.Stripe;
using Xunit;

namespace NexaApi.Tests.Billing;

public class StripeNamingTests
{
    [Theory]
    [InlineData("LeadSphere", "Starter", "LeadSphere – Starter")]
    [InlineData("NextHire", "Business", "NextHire – Business")]
    [InlineData("Future SaaS", "Professional", "Future SaaS – Professional")]
    public void Plan_products_are_prefixed_with_the_catalog_product_name(string product, string plan, string expected) =>
        Assert.Equal(expected, StripeNaming.PlanProduct(product, plan));

    [Fact]
    public void Addon_and_agreement_names_follow_the_convention()
    {
        Assert.Equal("LeadSphere – AI Boost 5M", StripeNaming.AddonProduct("LeadSphere", "AI Boost 5M"));
        Assert.Equal("LeadSphere – Additional User", StripeNaming.AddonProduct(" LeadSphere ", " Additional User "));
        Assert.Equal("NextHire – Enterprise – Acme Corp", StripeNaming.AgreementProduct("NextHire", "Acme Corp"));
        Assert.Equal("NextHire – Enterprise – Acme Corp – Additional user", StripeNaming.AgreementItemProduct("NextHire", "Acme Corp", "Additional user"));
    }

    [Theory]
    [InlineData("month", "LeadSphere – Starter – Monthly")]
    [InlineData("year", "LeadSphere – Starter – Annual")]
    [InlineData("one_time", "LeadSphere – Starter – One-time")]
    public void Price_nicknames_carry_the_interval(string interval, string expected) =>
        Assert.Equal(expected, StripeNaming.PriceNickname("LeadSphere – Starter", interval));

    [Fact]
    public void Metadata_uses_canonical_identifiers_and_environment()
    {
        var id = Guid.NewGuid();
        var m = StripeNaming.Metadata(true, "leadsphere", planKey: "starter", agreementId: id);
        Assert.Equal("live", m["nexa_environment"]);
        Assert.Equal("leadsphere", m["nexa_product"]);
        Assert.Equal("starter", m["nexa_plan"]);
        Assert.Equal(id.ToString(), m["nexa_agreement_id"]);
        Assert.Equal("true", m["nexa_managed"]);
        Assert.Equal("test", StripeNaming.Metadata(false, "x")["nexa_environment"]);
    }
}
