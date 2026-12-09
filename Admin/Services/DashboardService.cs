using NexaApi.Admin.Data;
using NexaApi.Admin.DTOs.Dashboard;

namespace NexaApi.Admin.Services;

public class DashboardService : IDashboardService
{
    private static readonly string[] BillableStatuses = ["active", "past_due"];

    private readonly IDashboardRepository _dashboard;
    private readonly IOrganizationsRepository _organizations;
    private readonly ILicenseResolver _resolver;
    private readonly IProductCatalogService _products;
    private readonly IAuditService _audit;

    public DashboardService(IDashboardRepository dashboard, IOrganizationsRepository organizations, ILicenseResolver resolver,
        IProductCatalogService products, IAuditService audit)
    {
        _dashboard = dashboard;
        _organizations = organizations;
        _resolver = resolver;
        _products = products;
        _audit = audit;
    }

    public async Task<DashboardDto> GetAsync(CancellationToken cancellationToken = default)
    {
        var counts = await _dashboard.GetCountsAsync(cancellationToken);
        var snapshot = await _resolver.LoadSnapshotAsync(cancellationToken);
        var orgs = await _organizations.ListAsync(null, null, cancellationToken);
        var resolved = orgs.Select(o => _resolver.Resolve(o.Id, snapshot)).ToList();
        var featureKeys = snapshot.Features.Select(f => f.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // MRR: only subscriptions that are billing (manual or Stripe), normalized to monthly.
        long mrr = 0;
        foreach (var s in snapshot.Subscriptions.Where(s => BillableStatuses.Contains(s.Status)))
        {
            var plan = snapshot.Plans.FirstOrDefault(p => p.Id == s.PlanId);
            if (plan is null) continue;
            mrr += plan.Interval == "year" ? plan.PriceCents / 12 : plan.PriceCents;
        }

        var products = _products.GetProductDefinitions(featureKeys).Select(p =>
        {
            var licensed = resolved.Count(r => r.Products.TryGetValue(p.Key, out var rp) && rp.Licensed);
            return new ProductUsageDto(p.Key, p.Name, p.Color, featureKeys.Contains(FeatureValue.LicenseKey(p.Key)), licensed);
        }).ToList();

        // Organizations currently licensed through each plan.
        var plans = snapshot.Plans.Select(p => new PlanUsageDto(p.Id, p.Key, p.ProductKey, p.Name,
            resolved.Count(r => r.Products.Values.Any(rp => rp.Licensed && rp.Plan?.Id == p.Id)),
            p.PriceCents, p.Interval, p.Currency)).ToList();

        return new DashboardDto(
            counts,
            mrr,
            snapshot.Plans.FirstOrDefault()?.Currency ?? "USD",
            snapshot.Subscriptions.GroupBy(s => s.Status).ToDictionary(g => g.Key, g => g.Count()),
            products,
            plans,
            orgs.OrderByDescending(o => o.CreatedAt).Take(5).Select(o => new RecentOrganizationDto(o.Id, o.Name, o.Status, o.CreatedAt)).ToList(),
            await _audit.ListAsync(null, "admin.", 8, cancellationToken));
    }
}
