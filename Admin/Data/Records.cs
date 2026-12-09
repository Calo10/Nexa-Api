namespace NexaApi.Admin.Data;

// Row shapes for NexaCoreDB tables (see docs/db-schema.md).

public class UserRecord
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public string? AvatarUrl { get; set; }
    public string Status { get; set; } = "active";
    public DateTimeOffset? EmailVerifiedAt { get; set; }
    public string? PasswordHash { get; set; }
    public DateTimeOffset? PasswordSetAt { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}

public class OrganizationRecord
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Status { get; set; } = "active";
    public string? Timezone { get; set; }
    public string? LogoUrl { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}

public class OrganizationListRow : OrganizationRecord
{
    public int MemberCount { get; set; }
    public string? OwnerEmail { get; set; }
}

public class MembershipRow
{
    public Guid MembershipId { get; set; }
    public Guid OrgId { get; set; }
    public string OrgName { get; set; } = string.Empty;
    public string OrgStatus { get; set; } = string.Empty;
    public Guid UserId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public string UserStatus { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTimeOffset? JoinedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class InviteRow
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class UserListRow : UserRecord
{
    public int OrgCount { get; set; }
    public DateTimeOffset? LastSessionAt { get; set; }
    /// <summary>Only when listing one organization: role in it and products used there (comma separated).</summary>
    public string? OrgRole { get; set; }
    public string? ProductKeys { get; set; }
}

public class PlanRecord
{
    public Guid Id { get; set; }
    public string Key { get; set; } = string.Empty;
    /// <summary>Product the plan belongs to (plans.product_key).</summary>
    public string? ProductKey { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Interval { get; set; } = "month";
    public string Currency { get; set; } = "USD";
    public int PriceCents { get; set; }
    public int TrialDays { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int SubscriptionCount { get; set; }
}

public class FeatureRecord
{
    public string Key { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class PlanFeatureRecord
{
    public Guid PlanId { get; set; }
    public string FeatureKey { get; set; } = string.Empty;
    public string ValueJson { get; set; } = "{}";
}

public class OrgFeatureOverrideRecord
{
    public Guid OrgId { get; set; }
    public string FeatureKey { get; set; } = string.Empty;
    public string ValueJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>dbo.product_subscriptions: one subscription (= license) per organization and product.</summary>
public class ProductSubscriptionRecord
{
    public Guid Id { get; set; }
    public Guid OrgId { get; set; }
    public string ProductKey { get; set; } = string.Empty;
    public Guid PlanId { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? StripeCustomerId { get; set; }
    public string? StripeSubscriptionId { get; set; }
    public DateTimeOffset? CurrentPeriodStart { get; set; }
    public DateTimeOffset? CurrentPeriodEnd { get; set; }
    public bool CancelAtPeriodEnd { get; set; }
    public DateTimeOffset? CanceledAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Legacy dbo.subscriptions (one per org). Still used by Nexa-Api Stripe billing; not used for licensing.</summary>
public class SubscriptionRecord
{
    public Guid Id { get; set; }
    public Guid OrgId { get; set; }
    public Guid PlanId { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? StripeCustomerId { get; set; }
    public string? StripeSubscriptionId { get; set; }
    public DateTimeOffset? CurrentPeriodStart { get; set; }
    public DateTimeOffset? CurrentPeriodEnd { get; set; }
    public bool CancelAtPeriodEnd { get; set; }
    public DateTimeOffset? CanceledAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public class AuditLogRow
{
    public Guid Id { get; set; }
    public Guid? OrgId { get; set; }
    public string? OrgName { get; set; }
    public Guid? ActorUserId { get; set; }
    public string? ActorEmail { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? EntityType { get; set; }
    public Guid? EntityId { get; set; }
    public string Metadata { get; set; } = "{}";
    public string? Ip { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
