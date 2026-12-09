namespace NexaApi.Admin.DTOs.Catalog;

public record FeatureDto(
    string Key,
    string? Description,
    string ProductKey,
    string Kind,
    DateTimeOffset CreatedAt,
    int PlanCount,
    int OverrideCount);

public record CreateFeatureRequest(string Key, string? Description);

public record UpdateFeatureRequest(string? Description);

public record ProductPlanDto(Guid PlanId, string PlanKey, string PlanName, bool IsActive, int PriceCents, string Interval, string Currency, int SubscriptionCount);

public record ProductDto(
    string Key,
    string Name,
    string? Description,
    string? Color,
    bool IsKnown,
    bool IsConfigured,
    string LicenseFeatureKey,
    int LicensedOrganizations,
    List<FeatureDto> Features,
    List<ProductPlanDto> Plans);

public record CreateProductRequest(string Key, string? Description);

public record PlanFeatureDto(string FeatureKey, string ValueJson, string Kind);

public record PlanDto(
    Guid Id,
    string Key,
    string? ProductKey,
    string Name,
    string Interval,
    string Currency,
    int PriceCents,
    int TrialDays,
    bool IsActive,
    DateTimeOffset CreatedAt,
    int SubscriptionCount,
    List<PlanFeatureDto> Features);

/// <summary>Key and ProductKey are only used on create: both are immutable afterwards.</summary>
public record UpsertPlanRequest(
    string? Key,
    string? ProductKey,
    string Name,
    string Interval,
    string? Currency,
    int PriceCents,
    int TrialDays,
    bool IsActive);

public record PlanFeatureValueDto(string FeatureKey, string ValueJson);

public record ReplacePlanFeaturesRequest(List<PlanFeatureValueDto> Features);
