using System.Text.RegularExpressions;

namespace NexaApi.Admin.Services;

/// <summary>Allowed values mirror the CHECK constraints in NexaCoreDB.</summary>
public static partial class Validation
{
    public static readonly string[] OrganizationStatuses = ["active", "suspended"];
    public static readonly string[] UserStatuses = ["active", "disabled"];
    public static readonly string[] MembershipRoles = ["owner", "admin", "member"];
    public static readonly string[] MembershipStatuses = ["active", "invited", "removed"];
    public static readonly string[] ProductMemberRoles = ["admin", "member"];
    public static readonly string[] SubscriptionStatuses = ["trialing", "active", "past_due", "canceled", "unpaid"];
    public static readonly string[] PlanIntervals = ["month", "year"];

    public static bool OneOf(string? value, string[] allowed) =>
        value is not null && allowed.Contains(value, StringComparer.Ordinal);

    public static bool IsFeatureKey(string? key) => key is { Length: <= 200 } && FeatureKeyRegex().IsMatch(key);
    public static bool IsProductKey(string? key) => key is not null && ProductKeyRegex().IsMatch(key);
    public static bool IsPlanKey(string? key) => key is not null && PlanKeyRegex().IsMatch(key);

    /// <summary>Same password policy as Nexa-Api (8+ chars, upper, lower, digit). Returns an error or null.</summary>
    public static string? PasswordPolicyError(string? password)
    {
        if (string.IsNullOrWhiteSpace(password)) return "Password is required.";
        if (password.Length < 8) return "Password must be at least 8 characters long.";
        if (!password.Any(char.IsUpper)) return "Password must contain at least one uppercase letter.";
        if (!password.Any(char.IsLower)) return "Password must contain at least one lowercase letter.";
        if (!password.Any(char.IsDigit)) return "Password must contain at least one number.";
        return null;
    }

    /// <summary>BCrypt with the same work factor Nexa-Api uses, so products verify it normally.</summary>
    public static string HashUserPassword(string password) => BCrypt.Net.BCrypt.HashPassword(password, workFactor: 12);

    public static string? NormalizeEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        try
        {
            var trimmed = email.Trim();
            var address = new System.Net.Mail.MailAddress(trimmed);
            return string.Equals(address.Address, trimmed, StringComparison.OrdinalIgnoreCase) ? trimmed.ToLowerInvariant() : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9_]*(\\.[a-z0-9_]+)+$")]
    private static partial Regex FeatureKeyRegex();

    [GeneratedRegex("^[a-z][a-z0-9_]{1,49}$")]
    private static partial Regex ProductKeyRegex();

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,49}$")]
    private static partial Regex PlanKeyRegex();
}
