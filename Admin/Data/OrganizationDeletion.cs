namespace NexaApi.Admin.Data;

/// <summary>What deleting an organization removes. Users are only deleted when this is their only organization.</summary>
public class OrganizationDeletionImpact
{
    public int Memberships { get; set; }
    public int PendingInvites { get; set; }
    public int FeatureOverrides { get; set; }
    public int Subscriptions { get; set; }
    public int AuditEntries { get; set; }
    public List<string> UsersDeleted { get; set; } = [];
    public List<string> UsersKept { get; set; } = [];
    /// <summary>Stripe subscription still billing (active / trialing / past_due): delete is blocked.</summary>
    public string? ActiveStripeSubscriptionId { get; set; }
}
