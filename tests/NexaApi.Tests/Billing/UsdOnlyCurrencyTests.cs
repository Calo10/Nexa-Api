using NexaApi.Billing;
using NexaApi.Billing.Agreements;
using NexaApi.Billing.Domain;
using NexaApi.Billing.Stripe;
using Stripe;

namespace NexaApi.Tests.Billing;

/// <summary>USD-only policy: catalog/agreement validation and webhook handling of foreign-currency events.</summary>
public class UsdOnlyCurrencyTests
{
    [Theory]
    [InlineData("USD")] [InlineData("usd")] [InlineData(" Usd ")]
    public void Usd_is_accepted_in_any_casing(string c) => Assert.Equal("USD", BillingCurrency.Require(c));

    [Theory]
    [InlineData("CRC")] [InlineData("EUR")] [InlineData("GBP")] [InlineData("")] [InlineData(null)]
    public void Non_usd_is_rejected_with_unsupported_currency(string? c)
    {
        var ex = Assert.Throws<BillingException>(() => BillingCurrency.Require(c));
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("unsupported_currency", ex.Code);
    }

    [Fact]
    public void Agreement_terms_with_a_non_usd_currency_fail_validation()
    {
        var item = new AgreementItemTerm("base", AgreementItemKind.Base, "base", 150_000, 1, null, "base-v1");
        var terms = new AgreementTerms("month", "CRC", new[] { item }, Array.Empty<AgreementDiscountTerm>(), Array.Empty<AgreementPriceChangeTerm>());
        var errors = AgreementMath.Validate(terms, "checkout", DateTimeOffset.UtcNow);
        Assert.Contains(errors, e => e.Code == "unsupported_currency");
        Assert.DoesNotContain(AgreementMath.Validate(terms with { Currency = "USD" }, "checkout", DateTimeOffset.UtcNow), e => e.Code == "unsupported_currency");
    }

    [Fact]
    public void Webhook_events_in_other_currencies_are_detected_and_usd_ones_are_not()
    {
        Event Ev(string cur) => new() { Data = new EventData { Object = new Invoice { Currency = cur } } };
        Assert.Equal("EUR", StripeWebhookProcessor.ForeignCurrency(Ev("eur")));
        Assert.Null(StripeWebhookProcessor.ForeignCurrency(Ev("usd")));
        Assert.Null(StripeWebhookProcessor.ForeignCurrency(new Event { Data = new EventData { Object = new Customer() } }));
    }
}
