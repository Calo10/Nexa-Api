using System.Text.RegularExpressions;

namespace NexaApi.Tests.Billing;

/// <summary>Reads the committed seed scripts (002 + 003) so tests check exactly what is deployed to a database.</summary>
internal static class CommercialCatalog
{
    public static readonly string[] Plans = { "nexthire_starter", "nexthire_professional", "nexthire_business" };

    public static string RepoRoot { get; } = FindRoot();

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "scripts", "billing"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root (scripts/billing) not found.");
    }

    public static string Script(string name) => File.ReadAllText(Path.Combine(RepoRoot, "scripts", "billing", name));
    public static string Doc(string name) => File.ReadAllText(Path.Combine(RepoRoot, "docs", "billing", name));

    private static readonly Regex Token = new(@"N'((?:[^']|'')*)'|NULL|-?\d+", RegexOptions.Compiled);

    /// <summary>NextHire features: full key → value type.</summary>
    public static Dictionary<string, string> Features()
    {
        var result = new Dictionary<string, string>();
        foreach (var script in new[] { "002-billing-seed-nexthire.sql", "003-billing-complete-nexthire-entitlements.sql" })
            foreach (Match m in Regex.Matches(Script(script), @"INSERT INTO dbo\.features \([^)]*\) VALUES \((.*)\);"))
            {
                var t = Token.Matches(m.Groups[1].Value).Select(x => x.Groups[1].Success ? x.Groups[1].Value : x.Value).ToList();
                result[t[0]] = t[5];
            }
        return result;
    }

    /// <summary>Effective plan values after 002 then 003 (003 updates differing values).</summary>
    public static Dictionary<(string Plan, string Feature), string> PlanValues()
    {
        var values = new Dictionary<(string, string), string>();
        foreach (Match m in Regex.Matches(Script("002-billing-seed-nexthire.sql"),
                     @"INSERT INTO dbo\.plan_features \(plan_id, feature_key, value_json\) SELECT id, N'([^']+)', N'([^']+)' FROM dbo\.plans WHERE \[key\] = N'([^']+)'"))
            values[(m.Groups[3].Value, m.Groups[1].Value)] = m.Groups[2].Value;
        foreach (Match m in Regex.Matches(Script("003-billing-complete-nexthire-entitlements.sql"), @"^\s*\(N'(nexthire_\w+)', N'([^']+)', N'([^']+)'\)", RegexOptions.Multiline))
            values[(m.Groups[1].Value, m.Groups[2].Value)] = m.Groups[3].Value;
        return values;
    }

    public static HashSet<string> RolledOut(string status) =>
        Regex.Matches(Script("003-billing-complete-nexthire-entitlements.sql"),
                $@"UPDATE dbo\.features SET rollout_status = N'{status}'.*?WHERE \[key\] = N'([^']+)'")
            .Select(m => m.Groups[1].Value).ToHashSet();
}
