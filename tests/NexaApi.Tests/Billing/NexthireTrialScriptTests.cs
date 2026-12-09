using System.Text.RegularExpressions;

namespace NexaApi.Tests.Billing;

/// <summary>Script 013: NextHire 14-day trial and permanent removal of the obsolete test plans (Phase 9.1.B).</summary>
public class NexthireTrialScriptTests
{
    private static readonly string Sql = CommercialCatalog.Script("013-billing-nexthire-trial-and-legacy-cleanup.sql");
    private static string Code => Regex.Replace(Sql, "--.*", "");

    [Theory]
    [InlineData("nexthire.users.recruiter.max", "{\"limit\":1}")]
    [InlineData("nexthire.jobs.active.max", "{\"limit\":3}")]
    [InlineData("nexthire.candidates.total.max", "{\"limit\":100}")]
    [InlineData("nexthire.ai.tokens.monthly", "{\"limit\":500000}")]
    [InlineData("nexthire.messaging.email.monthly", "{\"limit\":100}")]
    [InlineData("nexthire.messaging.whatsapp.monthly", "{\"limit\":25}")]
    [InlineData("nexthire.pipelines.kanban.enabled", "{\"enabled\":true}")]
    [InlineData("nexthire.ai.resume_parsing.enabled", "{\"enabled\":true}")]
    [InlineData("nexthire.automation.enabled", "{\"enabled\":false}")]
    [InlineData("nexthire.automation.workflows.active.max", "{\"limit\":0}")]
    public void Approved_trial_allowances(string feature, string value) =>
        Assert.Matches(new Regex($@"\(N'{Regex.Escape(feature)}',\s+N'{Regex.Escape(value)}'\)"), Sql);

    [Fact]
    public void Trial_plan_is_never_public_priced_or_custom_and_lasts_14_days()
    {
        Assert.Matches(@"N'nexthire_trial',\s*N'Free trial',\s*N'month',\s*'USD',\s*0,\s*14,\s*1,\s*N'nexthire',\s*0,\s*0,\s*0", Sql);
        Assert.DoesNotContain("INSERT INTO dbo.plan_prices", Code);
        Assert.Matches(@"VALUES \(N'nexthire', N'nexthire_trial', 14, 1, 1, 1,", Sql);
    }

    [Fact]
    public void Trial_has_no_renewal_or_conversion_mechanism_and_inherits_nothing_from_paid_plans()
    {
        Assert.DoesNotContain("nexthire_starter", Code);
        Assert.DoesNotContain("nexthire_professional", Code);
        Assert.DoesNotContain("nexthire_business", Code);
        Assert.DoesNotContain("stripe", Code, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CASE WHEN f.value_type = N'boolean' THEN N'{\"enabled\":false}' ELSE N'{\"limit\":0}' END", Code);
    }

    [Fact]
    public void Only_the_four_legacy_plans_are_deleted_and_only_when_unreferenced()
    {
        var deletes = Regex.Matches(Code, @"DELETE[^;]*?(?=;)", RegexOptions.Singleline).Select(m => m.Value).ToList();
        Assert.Equal(3, deletes.Count);
        Assert.All(deletes, d => Assert.Contains("N'free', N'starter', N'growth', N'pro'", d));
        Assert.All(deletes, d => Assert.Contains("N'nexthire'", d));
        Assert.Contains("THROW 51013", Code);
        Assert.DoesNotMatch(new Regex(@"\b(DROP|TRUNCATE|ALTER|UPDATE)\b", RegexOptions.IgnoreCase), Code);
    }

    [Fact]
    public void Approved_plans_prices_and_other_products_are_untouched()
    {
        Assert.DoesNotContain("leadsphere", Code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("price_cents = ", Code);
        Assert.DoesNotMatch(@"DELETE[^;]*nexthire_(starter|professional|business)", Code);
    }
}
