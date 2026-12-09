namespace NexaApi.Admin.DTOs.Organizations;

/// <summary>An org's license for one product = its product subscription.</summary>
public record ProductLicenseDto(
    string ProductKey,
    string ProductName,
    string? Color,
    bool Licensed,
    string? PlanKey,
    string? PlanName,
    string? Status,
    DateTimeOffset? CurrentPeriodEnd);

public record OrganizationSummaryDto(
    Guid Id,
    string Name,
    string Slug,
    string Status,
    string? Timezone,
    DateTimeOffset CreatedAt,
    int MemberCount,
    string? OwnerEmail,
    List<ProductLicenseDto> Products);

public record MemberDto(
    Guid MembershipId,
    Guid UserId,
    string Email,
    string? FullName,
    string UserStatus,
    string Role,
    string Status,
    DateTimeOffset? JoinedAt,
    DateTimeOffset CreatedAt);

public record InviteDto(Guid Id, string Email, string Role, DateTimeOffset ExpiresAt, DateTimeOffset CreatedAt, bool IsExpired);

public record ProductSubscriptionDto(
    Guid Id,
    string ProductKey,
    Guid PlanId,
    string? PlanKey,
    string? PlanName,
    int? PriceCents,
    string? Interval,
    string? Currency,
    string Status,
    bool IsStripeManaged,
    string? StripeCustomerId,
    string? StripeSubscriptionId,
    DateTimeOffset? CurrentPeriodStart,
    DateTimeOffset? CurrentPeriodEnd,
    bool CancelAtPeriodEnd,
    DateTimeOffset? CanceledAt,
    DateTimeOffset UpdatedAt);

/// <summary>An org user with access to one product (dbo.product_members).</summary>
public record ProductMemberDto(
    Guid UserId,
    string Email,
    string? FullName,
    string UserStatus,
    string Role,
    string? OrgRole,
    DateTimeOffset CreatedAt);

/// <summary>One product for one organization: its subscription (= license), if any, and its own members.</summary>
public record OrgProductDto(
    string ProductKey,
    string ProductName,
    string? Color,
    bool IsConfigured,
    bool Licensed,
    ProductSubscriptionDto? Subscription,
    List<ProductMemberDto> Members);

public record EffectiveFeatureDto(
    string FeatureKey,
    string ProductKey,
    string? Description,
    string Kind,
    string? ValueJson,
    string? Source,
    string? PlanValueJson,
    string? OverrideValueJson);

public record OrganizationDetailDto(
    OrganizationSummaryDto Organization,
    List<MemberDto> Members,
    List<InviteDto> PendingInvites,
    List<OrgProductDto> Products,
    List<EffectiveFeatureDto> Features);

public record CreateOrganizationRequest(string Name, string? Timezone, string OwnerEmail, string? OwnerFullName);

public record UpdateOrganizationRequest(string? Name, string? Status, string? Timezone);

public record UpsertSubscriptionRequest(
    Guid PlanId,
    string Status,
    DateTimeOffset? CurrentPeriodStart,
    DateTimeOffset? CurrentPeriodEnd,
    bool CancelAtPeriodEnd,
    bool AddAllOrgMembers = false);

public record SetOverrideRequest(string ValueJson);

public record UpdateMembershipRequest(string? Role, string? Status);

public record DeleteOrganizationRequest(string ConfirmName);

public record OrganizationDeletionPreviewDto(
    Guid Id, string Name, int Memberships, int PendingInvites, int FeatureOverrides, int Subscriptions, int AuditEntries,
    List<string> UsersDeleted, List<string> UsersKept, string? BlockedReason);

/// <summary>Password is only used when the Nexa user does not exist yet (optional: they can use a magic link).</summary>
public record AddMemberRequest(string Email, string? FullName, string Role, string? Password);

/// <summary>Adds a user to one product of the org. The user joins the org as 'member' if not there yet.</summary>
public record AddProductMemberRequest(string Email, string? FullName, string Role, string? Password);

public record UpdateProductMemberRequest(string Role);
