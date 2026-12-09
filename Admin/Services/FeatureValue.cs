using System.Text.Json;

namespace NexaApi.Admin.Services;

/// <summary>
/// Interprets feature value_json as stored in NexaCoreDB: {"enabled":bool} for toggles,
/// {"limit":n} for quotas (-1 = unlimited). Bare booleans/numbers are accepted too.
/// </summary>
public static class FeatureValue
{
    public const string KindBoolean = "boolean";
    public const string KindLimit = "limit";
    public const string KindJson = "json";

    public static bool TryNormalize(string? json, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            normalized = JsonSerializer.Serialize(doc.RootElement);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string KindOf(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return KindJson;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            return root.ValueKind switch
            {
                JsonValueKind.True or JsonValueKind.False => KindBoolean,
                JsonValueKind.Number => KindLimit,
                JsonValueKind.Object when root.TryGetProperty("enabled", out _) => KindBoolean,
                JsonValueKind.Object when root.TryGetProperty("limit", out _) => KindLimit,
                _ => KindJson
            };
        }
        catch (JsonException)
        {
            return KindJson;
        }
    }

    /// <summary>Kind from existing values, falling back to the naming convention (".max_*" = limit).</summary>
    public static string InferKind(string featureKey, IEnumerable<string> knownValues)
    {
        var fromValues = knownValues.Select(KindOf).FirstOrDefault(k => k != KindJson);
        if (fromValues is not null) return fromValues;
        var leaf = featureKey.Contains('.') ? featureKey[(featureKey.IndexOf('.') + 1)..] : featureKey;
        return leaf.StartsWith("max_", StringComparison.OrdinalIgnoreCase) ? KindLimit : KindBoolean;
    }

    public static bool? IsEnabled(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind is JsonValueKind.True or JsonValueKind.False) return root.GetBoolean();
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("enabled", out var e)
                && e.ValueKind is JsonValueKind.True or JsonValueKind.False)
                return e.GetBoolean();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string Enabled(bool enabled) => enabled ? "{\"enabled\":true}" : "{\"enabled\":false}";
    public static string Limit(int limit) => $"{{\"limit\":{limit}}}";

    public static string ProductOf(string featureKey) =>
        featureKey.Contains('.') ? featureKey[..featureKey.IndexOf('.')] : featureKey;

    public static string LicenseKey(string productKey) => $"{productKey}.enabled";

    public static bool IsLicenseKey(string featureKey) =>
        string.Equals(featureKey, LicenseKey(ProductOf(featureKey)), StringComparison.OrdinalIgnoreCase);
}
