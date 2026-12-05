using System.Text.Json;

namespace NexaApi.Billing.Domain;

/// <summary>Stored value of an entitlement: {"enabled":bool} or {"limit":n} (-1 = unlimited).</summary>
public readonly record struct EntitlementValue(bool? Enabled, decimal? Limit)
{
    public const decimal Unlimited = -1m;
    public bool IsUnlimited => Limit == Unlimited;

    public static EntitlementValue Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return default;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.True) return new(true, null);
            if (root.ValueKind == JsonValueKind.False) return new(false, null);
            if (root.ValueKind == JsonValueKind.Number) return new(null, root.GetDecimal());
            if (root.ValueKind != JsonValueKind.Object) return default;
            bool? enabled = root.TryGetProperty("enabled", out var e) && e.ValueKind is JsonValueKind.True or JsonValueKind.False ? e.GetBoolean() : null;
            decimal? limit = root.TryGetProperty("limit", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetDecimal() : null;
            return new(enabled, limit);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    public string ToJson() => Limit is { } l
        ? JsonSerializer.Serialize(new { limit = l })
        : JsonSerializer.Serialize(new { enabled = Enabled ?? false });

    /// <summary>Validates a value against the feature type and returns an error message, or null.</summary>
    public static string? Validate(string valueType, EntitlementValue value)
    {
        if (valueType == FeatureValueType.Boolean)
            return value.Enabled is null ? "Boolean features need {\"enabled\": true|false}." : null;
        if (value.Limit is null) return "Limit features need {\"limit\": n} (-1 = unlimited).";
        if (value.Limit < 0 && value.Limit != Unlimited) return "Limits must be >= 0, or -1 for unlimited.";
        if (valueType != FeatureValueType.Budget && value.Limit != decimal.Truncate(value.Limit.Value)) return "Limits must be whole numbers.";
        return null;
    }
}
