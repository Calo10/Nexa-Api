using System.Text.RegularExpressions;

namespace NexaApi.Admin.Data;

public static partial class Sql
{
    public static DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

    /// <summary>Same slug rules as Nexa-Api OrganizationsService (kebab-case, a-z0-9).</summary>
    public static string Slugify(string name)
    {
        var slug = NonAlphanumeric().Replace(name.Trim().ToLowerInvariant(), "-").Trim('-');
        if (slug.Length > 100) slug = slug[..100].Trim('-');
        return string.IsNullOrEmpty(slug) ? "org" : slug;
    }

    /// <summary>Escapes LIKE wildcards in user search input.</summary>
    public static string LikeContains(string value) =>
        "%" + value.Trim().Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonAlphanumeric();
}
