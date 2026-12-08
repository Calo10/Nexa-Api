using NexaApi.Billing.Domain;

namespace NexaApi.Billing.Agreements;

/// <summary>One feature of the product as the negotiated plan would resolve it, computed by the real <see cref="EntitlementResolver"/>.</summary>
public sealed record EntitlementPreviewRow(
    string Key,            // short key, e.g. lists.max
    string FullKey,
    string? DisplayName,
    string? Category,
    string ValueType,
    string RolloutStatus,
    bool CustomerVisible,
    /// <summary>negotiated | base_plan | unspecified</summary>
    string Origin,
    /// <summary>granted | unlimited | disabled | zero | unspecified</summary>
    string State,
    bool Enabled,
    decimal? Limit,
    string? Unit,
    string? ResetPeriod,
    /// <summary>True when an unspecified feature is one customers use today (rollout available / beta): activating would switch it off or set it to 0.</summary>
    bool Material);

public sealed record EntitlementPreviewSummary(int Total, int Granted, int Unlimited, int Disabled, int Zero, int Unspecified, int MaterialUnspecified, int NotAdvertised);

public sealed record AgreementEntitlementPreview(
    string ProductCode,
    string? BasePlanKey,
    IReadOnlyList<EntitlementPreviewRow> Features,
    EntitlementPreviewSummary Summary,
    /// <summary>Short keys the agreement must acknowledge before activation (material unspecified features).</summary>
    IReadOnlyList<string> RequiresAcknowledgement);
