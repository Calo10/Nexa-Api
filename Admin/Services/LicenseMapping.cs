using NexaApi.Admin.Data;
using NexaApi.Admin.DTOs.Organizations;
using NexaApi.Admin.Options;

namespace NexaApi.Admin.Services;

public static class LicenseMapping
{
    public static List<ProductLicenseDto> ToProductLicenses(ResolvedLicense resolved, IEnumerable<ProductDefinition> products) =>
        products.Select(p => resolved.Products.TryGetValue(p.Key, out var rp)
            ? new ProductLicenseDto(p.Key, p.Name, p.Color, rp.Licensed, rp.Plan?.Key, rp.Plan?.Name,
                rp.Subscription?.Status, rp.Subscription?.CurrentPeriodEnd)
            : new ProductLicenseDto(p.Key, p.Name, p.Color, false, null, null, null, null)).ToList();

    public static ProductSubscriptionDto ToDto(ProductSubscriptionRecord s, PlanRecord? plan) =>
        new(s.Id, s.ProductKey, s.PlanId, plan?.Key, plan?.Name, plan?.PriceCents, plan?.Interval, plan?.Currency, s.Status,
            !string.IsNullOrEmpty(s.StripeSubscriptionId), s.StripeCustomerId, s.StripeSubscriptionId,
            s.CurrentPeriodStart, s.CurrentPeriodEnd, s.CancelAtPeriodEnd, s.CanceledAt, s.UpdatedAt);
}
