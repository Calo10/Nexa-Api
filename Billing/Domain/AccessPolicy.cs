namespace NexaApi.Billing.Domain;

/// <summary>
/// Full: every entitled operation. Restricted: existing data stays accessible but paid operations
/// (new consumption, new capacity) are denied. None: no access to the product.
/// </summary>
public enum AccessLevel { None = 0, Restricted = 1, Full = 2 }

public sealed record AccessDecision(AccessLevel Level, string Reason, DateTimeOffset? GraceEndsAt = null)
{
    public bool IsFull => Level == AccessLevel.Full;
}

public sealed record AccessInput(
    string? Status,
    DateTimeOffset? PastDueSince,
    bool OrganizationSuspended,
    DateTimeOffset? SubscriptionSuspendedAt,
    DateTimeOffset? ContractStartsAt,
    DateTimeOffset? ContractEndsAt,
    bool IsCardlessTrial = false,
    DateTimeOffset? TrialEndsAt = null);

/// <summary>Maps the normalized subscription state to an access level. Administrative suspension always wins.</summary>
public static class AccessPolicy
{
    public static AccessDecision Evaluate(AccessInput input, DateTimeOffset now, int gracePeriodDays)
    {
        if (input.OrganizationSuspended) return new(AccessLevel.None, "organization_suspended");
        if (input.SubscriptionSuspendedAt is not null) return new(AccessLevel.None, "subscription_suspended");
        if (input.Status is null) return new(AccessLevel.None, "no_subscription");
        if (input.ContractStartsAt is { } starts && starts > now) return new(AccessLevel.None, "contract_not_started");
        if (input.ContractEndsAt is { } ends && ends <= now) return new(AccessLevel.None, "contract_expired");
        // Card-less trial: full access until the authoritative end; afterwards restricted (data, reads and exports stay available,
        // no new paid operations) even before the maintenance job marks the subscription expired.
        if (input.IsCardlessTrial)
            return input.Status == SubscriptionStatus.Trialing && input.TrialEndsAt is { } trialEnds && trialEnds > now
                ? new(AccessLevel.Full, "trialing")
                : new(AccessLevel.Restricted, "trial_expired");

        switch (input.Status)
        {
            case SubscriptionStatus.Active:
                return new(AccessLevel.Full, "active");
            case SubscriptionStatus.Trialing:
                return new(AccessLevel.Full, "trialing");
            case SubscriptionStatus.PastDue:
            {
                var since = input.PastDueSince ?? now;
                var graceEnds = since.AddDays(Math.Max(0, gracePeriodDays));
                return now < graceEnds
                    ? new(AccessLevel.Full, "past_due_grace_period", graceEnds)
                    : new(AccessLevel.Restricted, "past_due_grace_expired", graceEnds);
            }
            case SubscriptionStatus.Unpaid:
                return new(AccessLevel.Restricted, "unpaid");
            case SubscriptionStatus.Paused:
                return new(AccessLevel.Restricted, "paused");
            case SubscriptionStatus.Pending:
            case SubscriptionStatus.Incomplete:
                return new(AccessLevel.None, "awaiting_payment");
            case SubscriptionStatus.IncompleteExpired:
            case SubscriptionStatus.Canceled:
            case SubscriptionStatus.Expired:
                return new(AccessLevel.None, input.Status);
            default:
                return new(AccessLevel.None, "unknown_status");
        }
    }
}
