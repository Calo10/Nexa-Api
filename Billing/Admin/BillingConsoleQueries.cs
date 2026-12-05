using System.Text.Json;
using Dapper;
using NexaApi.Data;

namespace NexaApi.Billing.Admin;

public sealed record PageRequest(int Page, int PageSize)
{
    public static PageRequest Of(int? page, int? pageSize) => new(Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? 25, 1, 100));
    public int Offset => (Page - 1) * PageSize;
}

public sealed record Paged<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public sealed record DateRange(DateTimeOffset From, DateTimeOffset To)
{
    /// <summary>Defaults to the last 30 days; at most 3 years; From is inclusive, To exclusive.</summary>
    public static DateRange Of(DateTimeOffset? from, DateTimeOffset? to, DateTimeOffset now)
    {
        var end = to ?? now;
        var start = from ?? end.AddDays(-30);
        if (start >= end) start = end.AddDays(-1);
        if (end - start > TimeSpan.FromDays(366 * 3)) start = end.AddDays(-366 * 3);
        return new DateRange(start, end);
    }

    /// <summary>Daily buckets up to 92 days, monthly beyond.</summary>
    public string Bucket => To - From <= TimeSpan.FromDays(92) ? "day" : "month";
}

/// <summary>
/// Read models of the billing administration console: aggregates and server-side paginated directories (SQL Server / Dapper).
/// Every list is paged and filtered in SQL; aggregates are computed in SQL or from bounded result sets — the browser never aggregates.
/// </summary>
public class BillingConsoleQueries
{
    private readonly IDbConnectionFactory _db;

    public BillingConsoleQueries(IDbConnectionFactory db) => _db = db;

    private static string BucketExpr(string column, string bucket) => bucket == "day"
        ? $"CAST(CAST({column} AS DATETIME2) AS DATE)"
        : $"DATEFROMPARTS(YEAR({column}), MONTH({column}), 1)";

    private static string OrderBy(string? sort, string? dir, IReadOnlyDictionary<string, string> allowed, string fallback)
    {
        var column = sort is not null && allowed.TryGetValue(sort, out var c) ? c : fallback;
        return $"{column} {(string.Equals(dir, "asc", StringComparison.OrdinalIgnoreCase) ? "ASC" : "DESC")}";
    }

    private static string? Like(string? search) => string.IsNullOrWhiteSpace(search) ? null
        : "%" + search.Trim().Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";

    // ================================================================== recurring revenue
    public async Task<List<RecurringLine>> RecurringLinesAsync(string? product, string? status, string? interval, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        var rows = await c.QueryAsync<RecurringLine>(new CommandDefinition(@"
            SELECT ps.org_id AS OrgId, ps.product_key AS ProductKey, p.[key] AS PlanKey, ps.status AS SubscriptionStatus, pp.billing_interval AS Interval,
                   pp.currency AS Currency, pp.unit_amount_minor AS UnitAmountMinor, CAST(1 AS INT) AS Quantity, CAST(0 AS BIT) AS IsAddon
            FROM product_subscriptions ps
            JOIN plans p ON p.id = ps.plan_id
            JOIN plan_prices pp ON pp.id = ps.plan_price_id
            WHERE (@Product IS NULL OR ps.product_key = @Product) AND (@Status IS NULL OR ps.status = @Status)
              AND (@Interval IS NULL OR pp.billing_interval = @Interval)
              AND NOT EXISTS (SELECT 1 FROM custom_agreements ca WHERE ca.plan_id = ps.plan_id AND ca.org_id = ps.org_id)
            UNION ALL
            SELECT ps.org_id, ps.product_key, p.[key], ps.status, ca.billing_interval, ca.currency, li.unit_amount_minor, li.quantity, CAST(0 AS BIT)
            FROM custom_agreements ca
            JOIN product_subscriptions ps ON ps.plan_id = ca.plan_id AND ps.org_id = ca.org_id
            JOIN plans p ON p.id = ps.plan_id
            CROSS APPLY (" + AgreementCurrentItems + @") li
            WHERE (@Product IS NULL OR ps.product_key = @Product) AND (@Status IS NULL OR ps.status = @Status)
              AND (@Interval IS NULL OR ca.billing_interval = @Interval)
            UNION ALL
            SELECT sa.org_id, sa.product_key, p.[key], ps.status, ap.billing_interval, ap.currency, ap.unit_amount_minor, sa.quantity, CAST(1 AS BIT)
            FROM subscription_addons sa
            JOIN addon_prices ap ON ap.id = sa.addon_price_id
            JOIN product_subscriptions ps ON ps.org_id = sa.org_id AND ps.product_key = sa.product_key
            JOIN plans p ON p.id = ps.plan_id
            LEFT JOIN plan_prices pp ON pp.id = ps.plan_price_id
            WHERE sa.status = 'active' AND (sa.ends_at IS NULL OR sa.ends_at > SYSUTCDATETIME())
              AND (@Product IS NULL OR sa.product_key = @Product) AND (@Status IS NULL OR ps.status = @Status)
              AND (@Interval IS NULL OR pp.billing_interval = @Interval)",
            new { Product = product, Status = status, Interval = interval }, cancellationToken: ct));
        return rows.ToList();
    }

    /// <summary>Subscriptions without a price version (legacy/manual rows): reported, never priced.</summary>
    public async Task<int> UnpricedLiveSubscriptionsAsync(string? product, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.ExecuteScalarAsync<int>(new CommandDefinition(@"
            SELECT COUNT(1) FROM product_subscriptions WHERE plan_price_id IS NULL AND status IN ('active','past_due')
              AND (@Product IS NULL OR product_key = @Product)", new { Product = product }, cancellationToken: ct));
    }

    // ================================================================== dashboard
    public async Task<object> DashboardAsync(string? product, string? status, string? interval, DateRange range, CancellationToken ct)
    {
        var bucket = range.Bucket;
        using var c = _db.CreateConnection();
        var p = new { Product = product, Status = status, Interval = interval, range.From, range.To, Now = DateTimeOffset.UtcNow, Soon = DateTimeOffset.UtcNow.AddDays(14) };
        using var multi = await c.QueryMultipleAsync(new CommandDefinition($@"
            -- 1 subscription counts by status
            SELECT ps.status AS status, COUNT(1) AS count
            FROM product_subscriptions ps LEFT JOIN plan_prices pp ON pp.id = ps.plan_price_id
            WHERE (@Product IS NULL OR ps.product_key = @Product) AND (@Status IS NULL OR ps.status = @Status)
              AND (@Interval IS NULL OR pp.billing_interval = @Interval)
            GROUP BY ps.status;

            -- 2 collected (paid invoices + completed one-time purchases) and refunds in the period, USD
            SELECT
              (SELECT ISNULL(SUM(amount_paid_minor), 0) FROM billing_invoices
                WHERE status = 'paid' AND currency = 'USD' AND stripe_created_at >= @From AND stripe_created_at < @To
                  AND (@Product IS NULL OR product_key = @Product)) AS invoicesPaidMinor,
              (SELECT ISNULL(SUM(CAST(ap.unit_amount_minor AS BIGINT) * cs.quantity), 0) FROM billing_checkout_sessions cs
                 JOIN addon_prices ap ON ap.id = cs.addon_price_id
                WHERE cs.kind = 'addon' AND cs.status = 'completed' AND ap.currency = 'USD' AND cs.completed_at >= @From AND cs.completed_at < @To
                  AND (@Product IS NULL OR cs.product_key = @Product)) AS oneTimeMinor,
              (SELECT ISNULL(SUM(r.refunded), 0) FROM (
                  -- amountRefundedMinor is cumulative per charge: take the latest (max) value of each charge refunded in the period
                  SELECT MAX(TRY_CAST(JSON_VALUE(data_json, '$.amountRefundedMinor') AS BIGINT)) AS refunded FROM billing_events
                  WHERE type = 'charge.refunded' AND JSON_VALUE(data_json, '$.currency') = 'USD' AND created_at >= @From AND created_at < @To
                    AND (@Product IS NULL OR product_key = @Product)
                  GROUP BY JSON_VALUE(data_json, '$.chargeId')) r) AS refundsMinor,
              (SELECT ISNULL(SUM(amount_due_minor - amount_paid_minor), 0) FROM billing_invoices
                WHERE status = 'open' AND currency = 'USD' AND (@Product IS NULL OR product_key = @Product)) AS outstandingMinor,
              (SELECT COUNT(1) FROM billing_invoices WHERE status = 'open' AND (@Product IS NULL OR product_key = @Product)) AS outstandingInvoices,
              (SELECT ISNULL(SUM(estimated_cost), 0) FROM ai_usage_events
                WHERE occurred_at >= @From AND occurred_at < @To AND (@Product IS NULL OR product_key = @Product)) AS aiCostUsd,
              (SELECT ISNULL(SUM(billable_tokens), 0) FROM ai_usage_events
                WHERE occurred_at >= @From AND occurred_at < @To AND (@Product IS NULL OR product_key = @Product)) AS aiBillableTokens;

            -- 3 collected revenue series
            SELECT bucket, SUM(amountMinor) AS amountMinor FROM (
                SELECT {BucketExpr("stripe_created_at", bucket)} AS bucket, amount_paid_minor AS amountMinor FROM billing_invoices
                 WHERE status = 'paid' AND currency = 'USD' AND stripe_created_at >= @From AND stripe_created_at < @To AND (@Product IS NULL OR product_key = @Product)
                UNION ALL
                SELECT {BucketExpr("cs.completed_at", bucket)}, CAST(ap.unit_amount_minor AS BIGINT) * cs.quantity FROM billing_checkout_sessions cs
                  JOIN addon_prices ap ON ap.id = cs.addon_price_id
                 WHERE cs.kind = 'addon' AND cs.status = 'completed' AND ap.currency = 'USD' AND cs.completed_at >= @From AND cs.completed_at < @To
                   AND (@Product IS NULL OR cs.product_key = @Product)) x
            GROUP BY bucket ORDER BY bucket;

            -- 4 collected revenue by product
            SELECT productKey, SUM(amountMinor) AS amountMinor FROM (
                SELECT ISNULL(product_key, 'unassigned') AS productKey, amount_paid_minor AS amountMinor FROM billing_invoices
                 WHERE status = 'paid' AND currency = 'USD' AND stripe_created_at >= @From AND stripe_created_at < @To AND (@Product IS NULL OR product_key = @Product)
                UNION ALL
                SELECT cs.product_key, CAST(ap.unit_amount_minor AS BIGINT) * cs.quantity FROM billing_checkout_sessions cs
                  JOIN addon_prices ap ON ap.id = cs.addon_price_id
                 WHERE cs.kind = 'addon' AND cs.status = 'completed' AND ap.currency = 'USD' AND cs.completed_at >= @From AND cs.completed_at < @To
                   AND (@Product IS NULL OR cs.product_key = @Product)) x
            GROUP BY productKey ORDER BY SUM(amountMinor) DESC;

            -- 5 new subscriptions vs cancellations
            SELECT bucket, SUM(created) AS created, SUM(canceled) AS canceled FROM (
                SELECT {BucketExpr("created_at", bucket)} AS bucket, 1 AS created, 0 AS canceled FROM product_subscriptions
                 WHERE created_at >= @From AND created_at < @To AND (@Product IS NULL OR product_key = @Product)
                UNION ALL
                SELECT {BucketExpr("COALESCE(ended_at, canceled_at)", bucket)}, 0, 1 FROM product_subscriptions
                 WHERE status IN ('canceled','expired') AND COALESCE(ended_at, canceled_at) >= @From AND COALESCE(ended_at, canceled_at) < @To
                   AND (@Product IS NULL OR product_key = @Product)) x
            GROUP BY bucket ORDER BY bucket;

            -- 6 AI provider cost series
            SELECT {BucketExpr("occurred_at", bucket)} AS bucket, SUM(estimated_cost) AS costUsd, SUM(billable_tokens) AS billableTokens
            FROM ai_usage_events WHERE occurred_at >= @From AND occurred_at < @To AND (@Product IS NULL OR product_key = @Product)
            GROUP BY {BucketExpr("occurred_at", bucket)} ORDER BY 1;

            -- 7 MRR evolution (daily snapshots written by the maintenance worker)
            IF OBJECT_ID(N'dbo.billing_mrr_snapshots', N'U') IS NOT NULL
                SELECT snapshot_date AS bucket, SUM(plan_mrr_minor + addon_mrr_minor) AS mrrMinor
                FROM billing_mrr_snapshots WHERE currency = 'USD' AND snapshot_date >= CAST(@From AS DATE) AND snapshot_date <= CAST(@To AS DATE)
                  AND (@Product IS NULL OR product_key = @Product)
                GROUP BY snapshot_date ORDER BY snapshot_date;
            ELSE SELECT CAST(NULL AS DATE) AS bucket, CAST(NULL AS BIGINT) AS mrrMinor WHERE 1 = 0;

            -- 8 recent subscriptions
            SELECT TOP 8 ps.id, ps.org_id AS orgId, o.name AS orgName, ps.product_key AS productKey, p.[key] AS planKey, p.name AS planName, ps.status,
                   ps.billing_interval AS interval, ps.created_at AS createdAt
            FROM product_subscriptions ps JOIN organizations o ON o.id = ps.org_id JOIN plans p ON p.id = ps.plan_id
            WHERE (@Product IS NULL OR ps.product_key = @Product) ORDER BY ps.created_at DESC;

            -- 9 recent payments
            SELECT TOP 8 i.id, i.org_id AS orgId, o.name AS orgName, i.product_key AS productKey, i.number, i.currency, i.amount_paid_minor AS amountPaidMinor,
                   i.stripe_created_at AS createdAt
            FROM billing_invoices i LEFT JOIN organizations o ON o.id = i.org_id
            WHERE i.status = 'paid' AND i.amount_paid_minor > 0 AND (@Product IS NULL OR i.product_key = @Product) ORDER BY i.stripe_created_at DESC;

            -- 10 failed payments in the period
            SELECT TOP 8 e.id, e.org_id AS orgId, o.name AS orgName, e.product_key AS productKey, e.created_at AS createdAt,
                   JSON_VALUE(e.data_json, '$.invoiceId') AS invoiceId, TRY_CAST(JSON_VALUE(e.data_json, '$.amountDueMinor') AS BIGINT) AS amountDueMinor,
                   JSON_VALUE(e.data_json, '$.currency') AS currency, TRY_CAST(JSON_VALUE(e.data_json, '$.attemptCount') AS INT) AS attemptCount
            FROM billing_events e LEFT JOIN organizations o ON o.id = e.org_id
            WHERE e.type = 'invoice.payment_failed' AND e.created_at >= @From AND e.created_at < @To AND (@Product IS NULL OR e.product_key = @Product)
            ORDER BY e.created_at DESC;

            -- 11 upcoming renewals (next 14 days)
            SELECT TOP 10 ps.id, ps.org_id AS orgId, o.name AS orgName, ps.product_key AS productKey, p.name AS planName, ps.billing_interval AS interval,
                   ps.current_period_end AS renewsAt, pp.unit_amount_minor AS amountMinor, pp.currency
            FROM product_subscriptions ps JOIN organizations o ON o.id = ps.org_id JOIN plans p ON p.id = ps.plan_id LEFT JOIN plan_prices pp ON pp.id = ps.plan_price_id
            WHERE ps.status IN ('active','past_due','trialing') AND ps.cancel_at_period_end = 0 AND ps.current_period_end >= @Now AND ps.current_period_end < @Soon
              AND (@Product IS NULL OR ps.product_key = @Product)
            ORDER BY ps.current_period_end;

            -- 12 failed Stripe webhook events
            SELECT (SELECT COUNT(1) FROM stripe_webhook_events WHERE status = 'failed') AS failedTotal;
            SELECT TOP 5 stripe_event_id AS stripeEventId, type, attempts, last_error AS lastError, received_at AS receivedAt
            FROM stripe_webhook_events WHERE status = 'failed' ORDER BY received_at DESC;",
            p, cancellationToken: ct));

        var statusCounts = (await multi.ReadAsync<(string Status, int Count)>()).ToDictionary(x => x.Status, x => x.Count);
        var money = await multi.ReadSingleAsync();
        var revenueSeries = (await multi.ReadAsync()).ToList();
        var revenueByProduct = (await multi.ReadAsync()).ToList();
        var subsSeries = (await multi.ReadAsync()).ToList();
        var aiSeries = (await multi.ReadAsync()).ToList();
        var mrrSeries = (await multi.ReadAsync()).ToList();
        var recentSubs = (await multi.ReadAsync()).ToList();
        var recentPayments = (await multi.ReadAsync()).ToList();
        var failedPayments = (await multi.ReadAsync()).ToList();
        var renewals = (await multi.ReadAsync()).ToList();
        var failedTotal = await multi.ReadSingleAsync<int>();
        var failedEvents = (await multi.ReadAsync()).ToList();
        return new
        {
            statusCounts, money, bucket, revenueSeries, revenueByProduct, subsSeries, aiSeries, mrrSeries,
            recentSubs, recentPayments, failedPayments, renewals, failedWebhooks = new { total = failedTotal, recent = failedEvents },
        };
    }

    // ================================================================== products & plans
    public async Task<List<dynamic>> ProductSummariesAsync(CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync(new CommandDefinition(@"
            SELECT pr.id, pr.code, pr.name, pr.description, pr.is_active AS isActive, pr.stripe_product_id AS stripeProductId, pr.created_at AS createdAt,
                   pr.updated_at AS updatedAt,
                   (SELECT COUNT(1) FROM plans p WHERE p.product_key = pr.code AND p.is_custom = 0) AS plans,
                   (SELECT COUNT(1) FROM plans p WHERE p.product_key = pr.code AND p.is_custom = 0 AND p.is_public = 1 AND p.is_active = 1) AS publishedPlans,
                   (SELECT COUNT(1) FROM features f WHERE f.product_key = pr.code) AS features,
                   (SELECT COUNT(1) FROM product_subscriptions ps WHERE ps.product_key = pr.code AND ps.status IN ('active','past_due','trialing')) AS liveSubscriptions,
                   (SELECT COUNT(1) FROM plan_prices pp JOIN plans p ON p.id = pp.plan_id
                     WHERE p.product_key = pr.code AND p.is_custom = 0 AND pp.is_active = 1 AND pp.stripe_price_id IS NULL) AS unsyncedPrices,
                   (SELECT COUNT(1) FROM plan_prices pp JOIN plans p ON p.id = pp.plan_id
                     WHERE p.product_key = pr.code AND p.is_custom = 0 AND pp.is_active = 1) AS activePrices
            FROM products pr ORDER BY pr.name", cancellationToken: ct))).ToList();
    }

    public async Task<List<dynamic>> PlanSummariesAsync(string? product, bool includeCustom, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync(new CommandDefinition(@"
            SELECT p.id, p.[key], p.name, p.description, p.product_key AS productKey, p.is_active AS isActive, p.is_public AS isPublic, p.is_custom AS isCustom,
                   p.custom_org_id AS customOrgId, p.tier_rank AS tierRank, p.trial_days AS trialDays, p.stripe_product_id AS stripeProductId, p.updated_at AS updatedAt,
                   m.unit_amount_minor AS monthlyMinor, m.version AS monthlyVersion, m.currency AS monthlyCurrency, m.stripe_price_id AS monthlyStripePriceId,
                   y.unit_amount_minor AS annualMinor, y.version AS annualVersion, y.currency AS annualCurrency, y.stripe_price_id AS annualStripePriceId,
                   (SELECT COUNT(1) FROM product_subscriptions ps WHERE ps.plan_id = p.id AND ps.status IN ('active','past_due','trialing')) AS liveSubscriptions,
                   (SELECT COUNT(1) FROM plan_features pf WHERE pf.plan_id = p.id) AS entitlements,
                   CAST(CASE WHEN NOT EXISTS (SELECT 1 FROM plan_prices pp WHERE pp.plan_id = p.id) THEN 1 ELSE 0 END AS BIT) AS isLegacy
            FROM plans p
            OUTER APPLY (SELECT TOP 1 * FROM plan_prices pp WHERE pp.plan_id = p.id AND pp.billing_interval = 'month' AND pp.is_active = 1 ORDER BY pp.version DESC) m
            OUTER APPLY (SELECT TOP 1 * FROM plan_prices pp WHERE pp.plan_id = p.id AND pp.billing_interval = 'year' AND pp.is_active = 1 ORDER BY pp.version DESC) y
            WHERE (@Product IS NULL OR p.product_key = @Product) AND (@IncludeCustom = 1 OR p.is_custom = 0)
              AND p.product_key IS NOT NULL
            ORDER BY p.product_key, p.is_custom, p.tier_rank, p.name",
            new { Product = product, IncludeCustom = includeCustom }, cancellationToken: ct))).ToList();
    }

    public async Task<List<dynamic>> PlanPriceHistoryAsync(Guid planId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync(new CommandDefinition(@"
            SELECT pp.id, pp.version, pp.billing_interval AS interval, pp.currency, pp.unit_amount_minor AS amountMinor, pp.is_active AS isActive,
                   pp.is_public AS isPublic, pp.stripe_price_id AS stripePriceId, pp.lookup_key AS lookupKey, pp.effective_from AS effectiveFrom,
                   pp.effective_to AS effectiveTo, pp.created_at AS createdAt,
                   (SELECT COUNT(1) FROM product_subscriptions ps WHERE ps.plan_price_id = pp.id AND ps.status IN ('active','past_due','trialing')) AS liveSubscriptions
            FROM plan_prices pp WHERE pp.plan_id = @Id ORDER BY pp.billing_interval, pp.version DESC", new { Id = planId }, cancellationToken: ct))).ToList();
    }

    public async Task<int> LiveSubscriptionsOnPlanAsync(Guid planId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(1) FROM product_subscriptions WHERE plan_id = @Id AND status IN ('active','past_due','trialing','unpaid','paused','incomplete')",
            new { Id = planId }, cancellationToken: ct));
    }

    // ================================================================== organizations directory
    /// <summary>
    /// Current standard line items of a negotiated agreement (alias ca): for each item key, the latest version that is in effect — the initial
    /// version or one whose price change is not canceled and has reached its (cycle-aligned) application date. Quantity 0 = removed.
    /// Temporary discounts are not subtracted: MRR reports the contracted standard recurring amount (see docs/billing/admin-console.md).
    /// </summary>
    private const string AgreementCurrentItems = @"
        SELECT i.unit_amount_minor, i.quantity FROM (
            SELECT ci.unit_amount_minor, ci.quantity, ROW_NUMBER() OVER (PARTITION BY ci.item_key ORDER BY ci.version DESC) AS rn
            FROM custom_agreement_items ci
            LEFT JOIN custom_agreement_price_changes ch ON ch.id = ci.price_change_id
            WHERE ci.agreement_id = ca.id
              AND (ci.price_change_id IS NULL OR (ch.status <> 'canceled' AND COALESCE(ch.applies_at, ch.effective_at) <= SYSUTCDATETIME()))) i
        WHERE i.rn = 1 AND i.quantity > 0";

    private const string OrgMrrCte = @"
        WITH lines AS (
            SELECT ps.org_id, CASE pp.billing_interval WHEN 'month' THEN CAST(pp.unit_amount_minor AS DECIMAL(19,2))
                                                     WHEN 'year' THEN pp.unit_amount_minor / 12.0 ELSE 0 END AS monthly
            FROM product_subscriptions ps JOIN plan_prices pp ON pp.id = ps.plan_price_id
            WHERE ps.status IN ('active','past_due') AND pp.currency = 'USD'
              AND NOT EXISTS (SELECT 1 FROM custom_agreements ca WHERE ca.plan_id = ps.plan_id AND ca.org_id = ps.org_id)
            UNION ALL
            SELECT ps.org_id, CASE ca.billing_interval WHEN 'month' THEN CAST(li.unit_amount_minor AS DECIMAL(19,2)) * li.quantity
                                                     WHEN 'year' THEN li.unit_amount_minor * li.quantity / 12.0 ELSE 0 END
            FROM custom_agreements ca
            JOIN product_subscriptions ps ON ps.plan_id = ca.plan_id AND ps.org_id = ca.org_id
            CROSS APPLY (" + AgreementCurrentItems + @") li
            WHERE ps.status IN ('active','past_due') AND ca.currency = 'USD'
            UNION ALL
            SELECT sa.org_id, CASE ap.billing_interval WHEN 'month' THEN CAST(ap.unit_amount_minor AS DECIMAL(19,2)) * sa.quantity
                                                     WHEN 'year' THEN ap.unit_amount_minor * sa.quantity / 12.0 ELSE 0 END
            FROM subscription_addons sa JOIN addon_prices ap ON ap.id = sa.addon_price_id
            JOIN product_subscriptions ps ON ps.org_id = sa.org_id AND ps.product_key = sa.product_key
            WHERE sa.status = 'active' AND (sa.ends_at IS NULL OR sa.ends_at > SYSUTCDATETIME()) AND ps.status IN ('active','past_due') AND ap.currency = 'USD'),
        mrr AS (SELECT org_id, CAST(ROUND(SUM(monthly), 0) AS BIGINT) AS mrr_minor FROM lines GROUP BY org_id)";

    public async Task<Paged<dynamic>> OrganizationsAsync(string? search, string? product, string? status, string? planKey, string? sort, string? dir,
        PageRequest page, CancellationToken ct)
    {
        var order = OrderBy(sort, dir, new Dictionary<string, string>
        {
            ["name"] = "o.name", ["mrr"] = "ISNULL(m.mrr_minor, 0)", ["created"] = "o.created_at", ["outstanding"] = "ISNULL(inv.outstanding, 0)",
            ["ai"] = "ISNULL(ai.tokens, 0)",
        }, "o.name");
        if (sort is null) order = "o.name ASC";
        using var c = _db.CreateConnection();
        var sql = OrgMrrCte + $@",
        filtered AS (
            SELECT o.id FROM organizations o
            WHERE o.deleted_at IS NULL
              AND (@Search IS NULL OR o.name LIKE @Search OR o.slug LIKE @Search OR CONVERT(NVARCHAR(36), o.id) LIKE @Search)
              AND (@Product IS NULL AND @Status IS NULL AND @Plan IS NULL OR EXISTS (
                    SELECT 1 FROM product_subscriptions ps JOIN plans p ON p.id = ps.plan_id
                    WHERE ps.org_id = o.id AND (@Product IS NULL OR ps.product_key = @Product) AND (@Status IS NULL OR ps.status = @Status)
                      AND (@Plan IS NULL OR p.[key] = @Plan))))
        SELECT o.id, o.name, o.slug, o.status, o.created_at AS createdAt,
               COALESCE(bc.email, owner.email) AS billingEmail, bc.name AS billingName, bc.stripe_customer_id AS stripeCustomerId, bc.livemode,
               ISNULL(m.mrr_minor, 0) AS mrrMinor, ISNULL(inv.outstanding, 0) AS outstandingMinor, ISNULL(ai.tokens, 0) AS aiTokens30d,
               ISNULL(ai.cost, 0) AS aiCost30d,
               (SELECT COUNT(1) FROM product_subscriptions ps WHERE ps.org_id = o.id AND ps.status IN ('active','past_due','trialing')) AS liveSubscriptions,
               (SELECT ps.product_key AS productKey, p.[key] AS planKey, p.name AS planName, ps.status, ps.billing_interval AS interval
                  FROM product_subscriptions ps JOIN plans p ON p.id = ps.plan_id WHERE ps.org_id = o.id FOR JSON PATH) AS productsJson,
               COUNT(1) OVER () AS total
        FROM filtered f
        JOIN organizations o ON o.id = f.id
        LEFT JOIN billing_customers bc ON bc.org_id = o.id
        OUTER APPLY (SELECT TOP 1 u.email FROM org_memberships om JOIN users u ON u.id = om.user_id
                     WHERE om.org_id = o.id AND om.role = 'owner' AND om.status = 'active' ORDER BY om.created_at) owner
        LEFT JOIN mrr m ON m.org_id = o.id
        OUTER APPLY (SELECT SUM(amount_due_minor - amount_paid_minor) AS outstanding FROM billing_invoices i
                     WHERE i.org_id = o.id AND i.status = 'open' AND i.currency = 'USD') inv
        OUTER APPLY (SELECT SUM(billable_tokens) AS tokens, SUM(estimated_cost) AS cost FROM ai_usage_events a
                     WHERE a.org_id = o.id AND a.occurred_at >= DATEADD(DAY, -30, SYSUTCDATETIME())) ai
        ORDER BY {order}
        OFFSET @Offset ROWS FETCH NEXT @Take ROWS ONLY";
        var rows = (await c.QueryAsync(new CommandDefinition(sql, new
        {
            Search = Like(search), Product = product, Status = status, Plan = planKey, page.Offset, Take = page.PageSize,
        }, cancellationToken: ct))).ToList();
        return Paged(rows, page);
    }

    public async Task<dynamic?> OrganizationOverviewAsync(Guid orgId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync(new CommandDefinition(OrgMrrCte + @"
            SELECT o.id, o.name, o.slug, o.status, o.created_at AS createdAt,
                   bc.email AS billingEmail, bc.name AS billingName, bc.stripe_customer_id AS stripeCustomerId, bc.livemode,
                   owner.email AS ownerEmail, owner.full_name AS ownerName, ISNULL(m.mrr_minor, 0) AS mrrMinor,
                   (SELECT ISNULL(SUM(amount_due_minor - amount_paid_minor), 0) FROM billing_invoices WHERE org_id = o.id AND status = 'open' AND currency = 'USD') AS outstandingMinor,
                   (SELECT COUNT(1) FROM billing_invoices WHERE org_id = o.id AND status = 'open') AS openInvoices
            FROM organizations o
            LEFT JOIN billing_customers bc ON bc.org_id = o.id
            OUTER APPLY (SELECT TOP 1 u.email, u.full_name FROM org_memberships om JOIN users u ON u.id = om.user_id
                         WHERE om.org_id = o.id AND om.role = 'owner' AND om.status = 'active' ORDER BY om.created_at) owner
            LEFT JOIN mrr m ON m.org_id = o.id
            WHERE o.id = @Id", new { Id = orgId }, cancellationToken: ct));
    }

    public async Task<List<dynamic>> OrganizationSubscriptionsAsync(Guid orgId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync(new CommandDefinition(SubscriptionSelect + " WHERE ps.org_id = @Id ORDER BY ps.product_key",
            new { Id = orgId }, cancellationToken: ct))).ToList();
    }

    public async Task<List<dynamic>> OrganizationAddonsAsync(Guid orgId, string? product, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync(new CommandDefinition(@"
            SELECT sa.id, sa.product_key AS productKey, a.code, a.name, a.kind, sa.quantity, sa.status, sa.starts_at AS startsAt, sa.ends_at AS endsAt,
                   ap.unit_amount_minor AS unitAmountMinor, ap.currency, ap.billing_interval AS interval, sa.stripe_subscription_item_id AS stripeSubscriptionItemId
            FROM subscription_addons sa JOIN addons a ON a.id = sa.addon_id LEFT JOIN addon_prices ap ON ap.id = sa.addon_price_id
            WHERE sa.org_id = @Id AND (@Product IS NULL OR sa.product_key = @Product)
            ORDER BY CASE WHEN sa.status = 'active' THEN 0 ELSE 1 END, sa.created_at DESC",
            new { Id = orgId, Product = product }, cancellationToken: ct))).ToList();
    }

    // ================================================================== subscriptions directory
    private const string SubscriptionSelect = @"
        SELECT ps.id, ps.org_id AS orgId, o.name AS orgName, ps.product_key AS productKey, ps.plan_id AS planId, p.[key] AS planKey, p.name AS planName, p.is_custom AS isCustom,
               ps.status, ps.billing_interval AS interval, ps.billing_mode AS billingMode, pp.unit_amount_minor AS amountMinor, pp.currency, pp.version AS priceVersion,
               ps.created_at AS createdAt, ps.current_period_start AS currentPeriodStart, ps.current_period_end AS currentPeriodEnd,
               ps.cancel_at_period_end AS cancelAtPeriodEnd, ps.canceled_at AS canceledAt, ps.ended_at AS endedAt, ps.trial_end AS trialEnd,
               ps.past_due_since AS pastDueSince, ps.suspended_at AS suspendedAt, ps.suspended_reason AS suspendedReason,
               ps.pending_change_at AS pendingChangeAt, npl.[key] AS pendingPlanKey, npl.name AS pendingPlanName, npp.billing_interval AS pendingInterval,
               ps.contract_starts_at AS contractStartsAt, ps.contract_ends_at AS contractEndsAt,
               ps.stripe_subscription_id AS stripeSubscriptionId, ps.stripe_customer_id AS stripeCustomerId,
               (SELECT TOP 1 i.status FROM billing_invoices i WHERE i.org_id = ps.org_id AND i.product_key = ps.product_key ORDER BY i.stripe_created_at DESC) AS lastInvoiceStatus
        FROM product_subscriptions ps
        JOIN organizations o ON o.id = ps.org_id
        JOIN plans p ON p.id = ps.plan_id
        LEFT JOIN plan_prices pp ON pp.id = ps.plan_price_id
        LEFT JOIN plan_prices npp ON npp.id = ps.pending_plan_price_id
        LEFT JOIN plans npl ON npl.id = npp.plan_id";

    public async Task<Paged<dynamic>> SubscriptionsAsync(string? search, string? product, string? planKey, string? status, string? interval, string? sort, string? dir,
        PageRequest page, CancellationToken ct)
    {
        var order = OrderBy(sort, dir, new Dictionary<string, string>
        {
            ["org"] = "o.name", ["created"] = "ps.created_at", ["periodEnd"] = "ps.current_period_end", ["amount"] = "pp.unit_amount_minor", ["status"] = "ps.status",
        }, "ps.created_at");
        using var c = _db.CreateConnection();
        var sql = SubscriptionSelect.Replace("SELECT ps.id,", "SELECT COUNT(1) OVER () AS total, ps.id,") + $@"
            WHERE (@Search IS NULL OR o.name LIKE @Search OR o.slug LIKE @Search OR ps.stripe_subscription_id LIKE @Search OR CONVERT(NVARCHAR(36), ps.id) LIKE @Search)
              AND (@Product IS NULL OR ps.product_key = @Product) AND (@Plan IS NULL OR p.[key] = @Plan) AND (@Status IS NULL OR ps.status = @Status)
              AND (@Interval IS NULL OR ps.billing_interval = @Interval)
            ORDER BY {order}
            OFFSET @Offset ROWS FETCH NEXT @Take ROWS ONLY";
        var rows = (await c.QueryAsync(new CommandDefinition(sql, new
        {
            Search = Like(search), Product = product, Plan = planKey, Status = status, Interval = interval, page.Offset, Take = page.PageSize,
        }, cancellationToken: ct))).ToList();
        return Paged(rows, page);
    }

    public async Task<dynamic?> SubscriptionAsync(Guid id, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync(new CommandDefinition(SubscriptionSelect + " WHERE ps.id = @Id", new { Id = id }, cancellationToken: ct));
    }

    public async Task<List<dynamic>> PlanSubscribersAsync(Guid planId, int take, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync(new CommandDefinition(SubscriptionSelect.Replace("SELECT ps.id,", $"SELECT TOP {Math.Clamp(take, 1, 500)} ps.id,")
            + " WHERE ps.plan_id = @Id ORDER BY ps.created_at DESC", new { Id = planId }, cancellationToken: ct))).ToList();
    }

    // ================================================================== invoices
    public async Task<Paged<dynamic>> InvoicesAsync(string? search, string? product, Guid? orgId, string? status, DateTimeOffset? from, DateTimeOffset? to,
        string? sort, string? dir, PageRequest page, CancellationToken ct)
    {
        var order = OrderBy(sort, dir, new Dictionary<string, string>
        {
            ["date"] = "i.stripe_created_at", ["amount"] = "i.amount_due_minor", ["org"] = "o.name", ["status"] = "i.status",
        }, "i.stripe_created_at");
        using var c = _db.CreateConnection();
        var rows = (await c.QueryAsync(new CommandDefinition($@"
            SELECT COUNT(1) OVER () AS total, i.id, i.org_id AS orgId, o.name AS orgName, i.product_key AS productKey, i.number, i.status, i.currency,
                   i.amount_due_minor AS amountDueMinor, i.amount_paid_minor AS amountPaidMinor,
                   CASE WHEN i.status = 'open' THEN i.amount_due_minor - i.amount_paid_minor ELSE 0 END AS outstandingMinor,
                   i.stripe_invoice_id AS stripeInvoiceId, i.stripe_subscription_id AS stripeSubscriptionId,
                   i.period_start AS periodStart, i.period_end AS periodEnd, i.stripe_created_at AS createdAt,
                   CASE WHEN i.hosted_invoice_url IS NULL THEN 0 ELSE 1 END AS hasHostedUrl, CASE WHEN i.invoice_pdf_url IS NULL THEN 0 ELSE 1 END AS hasPdf
            FROM billing_invoices i LEFT JOIN organizations o ON o.id = i.org_id
            WHERE (@Search IS NULL OR i.number LIKE @Search OR i.stripe_invoice_id LIKE @Search OR o.name LIKE @Search OR o.slug LIKE @Search)
              AND (@Product IS NULL OR i.product_key = @Product) AND (@OrgId IS NULL OR i.org_id = @OrgId) AND (@Status IS NULL OR i.status = @Status)
              AND (@From IS NULL OR i.stripe_created_at >= @From) AND (@To IS NULL OR i.stripe_created_at < @To)
            ORDER BY {order}
            OFFSET @Offset ROWS FETCH NEXT @Take ROWS ONLY",
            new { Search = Like(search), Product = product, OrgId = orgId, Status = status, From = from, To = to, page.Offset, Take = page.PageSize },
            cancellationToken: ct))).ToList();
        return Paged(rows, page);
    }

    public async Task<dynamic?> InvoiceAsync(Guid id, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QueryFirstOrDefaultAsync(new CommandDefinition(@"
            SELECT i.id, i.org_id AS orgId, o.name AS orgName, i.product_key AS productKey, i.number, i.status, i.currency,
                   i.amount_due_minor AS amountDueMinor, i.amount_paid_minor AS amountPaidMinor,
                   CASE WHEN i.status = 'open' THEN i.amount_due_minor - i.amount_paid_minor ELSE 0 END AS outstandingMinor,
                   i.stripe_invoice_id AS stripeInvoiceId, i.stripe_subscription_id AS stripeSubscriptionId, i.hosted_invoice_url AS hostedInvoiceUrl,
                   i.invoice_pdf_url AS invoicePdfUrl, i.period_start AS periodStart, i.period_end AS periodEnd, i.stripe_created_at AS createdAt,
                   i.updated_at AS updatedAt
            FROM billing_invoices i LEFT JOIN organizations o ON o.id = i.org_id WHERE i.id = @Id", new { Id = id }, cancellationToken: ct));
    }

    public async Task<List<dynamic>> InvoiceEventsAsync(string stripeInvoiceId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync(new CommandDefinition(@"
            SELECT TOP 50 type, created_at AS createdAt, actor, data_json AS dataJson FROM billing_events
            WHERE type LIKE 'invoice.%' AND JSON_VALUE(data_json, '$.invoiceId') = @Id ORDER BY created_at",
            new { Id = stripeInvoiceId }, cancellationToken: ct))).ToList();
    }

    // ================================================================== AI usage
    public sealed record AiFilter(string? Product, Guid? OrgId, string? PlanKey, string? Provider, string? Model, string? Deployment, string? Agent,
        string? Operation, DateRange Range);

    private const string AiWhere = @"
        a.occurred_at >= @From AND a.occurred_at < @To
        AND (@Product IS NULL OR a.product_key = @Product) AND (@OrgId IS NULL OR a.org_id = @OrgId)
        AND (@Provider IS NULL OR a.provider = @Provider) AND (@Model IS NULL OR a.model = @Model) AND (@Deployment IS NULL OR a.deployment = @Deployment)
        AND (@Agent IS NULL OR a.agent_id = @Agent) AND (@Operation IS NULL OR a.operation = @Operation)
        AND (@Plan IS NULL OR EXISTS (SELECT 1 FROM product_subscriptions ps JOIN plans p ON p.id = ps.plan_id
                                      WHERE ps.org_id = a.org_id AND ps.product_key = a.product_key AND p.[key] = @Plan))";

    private static object AiParams(AiFilter f) => new
    {
        f.Product, f.OrgId, Plan = f.PlanKey, f.Provider, f.Model, f.Deployment, f.Agent, f.Operation, f.Range.From, f.Range.To,
    };

    public async Task<object> AiUsageAsync(AiFilter f, CancellationToken ct)
    {
        var bucket = f.Range.Bucket;
        using var c = _db.CreateConnection();
        using var multi = await c.QueryMultipleAsync(new CommandDefinition($@"
            SELECT COUNT(1) AS calls, ISNULL(SUM(a.input_tokens), 0) AS inputTokens, ISNULL(SUM(a.output_tokens), 0) AS outputTokens,
                   ISNULL(SUM(a.cached_input_tokens), 0) AS cachedInputTokens, ISNULL(SUM(a.reasoning_tokens), 0) AS reasoningTokens,
                   ISNULL(SUM(a.billable_tokens), 0) AS billableTokens, ISNULL(SUM(a.estimated_cost), 0) AS estimatedCostUsd,
                   COUNT(DISTINCT a.org_id) AS organizations
            FROM ai_usage_events a WHERE {AiWhere};

            SELECT {BucketExpr("a.occurred_at", bucket)} AS bucket, SUM(a.billable_tokens) AS billableTokens, SUM(a.estimated_cost) AS costUsd
            FROM ai_usage_events a WHERE {AiWhere} GROUP BY {BucketExpr("a.occurred_at", bucket)} ORDER BY 1;

            SELECT a.product_key AS [key], SUM(a.billable_tokens) AS billableTokens, SUM(a.estimated_cost) AS costUsd
            FROM ai_usage_events a WHERE {AiWhere} GROUP BY a.product_key ORDER BY 2 DESC;

            SELECT TOP 10 a.org_id AS orgId, o.name AS orgName, SUM(a.billable_tokens) AS billableTokens, SUM(a.estimated_cost) AS costUsd
            FROM ai_usage_events a LEFT JOIN organizations o ON o.id = a.org_id WHERE {AiWhere} GROUP BY a.org_id, o.name ORDER BY 3 DESC;

            SELECT a.provider, a.model, a.deployment, COUNT(1) AS calls, SUM(a.billable_tokens) AS billableTokens, SUM(a.estimated_cost) AS costUsd
            FROM ai_usage_events a WHERE {AiWhere} GROUP BY a.provider, a.model, a.deployment ORDER BY 5 DESC;

            SELECT TOP 15 ISNULL(a.agent_id, '(none)') AS agent, ISNULL(a.operation, '(none)') AS operation, COUNT(1) AS calls,
                   SUM(a.billable_tokens) AS billableTokens, SUM(a.estimated_cost) AS costUsd
            FROM ai_usage_events a WHERE {AiWhere} GROUP BY a.agent_id, a.operation ORDER BY 4 DESC;

            -- included vs purchased: tokens paid from purchased credit grants (ledger 'consume' transactions) in the period
            SELECT ISNULL(-SUM(t.amount), 0) AS purchasedTokensConsumed
            FROM credit_transactions t
            WHERE t.type = 'consume' AND t.reference_type = 'usage' AND t.reference_id LIKE '%ai.tokens.monthly'
              AND t.created_at >= @From AND t.created_at < @To AND (@Product IS NULL OR t.product_key = @Product) AND (@OrgId IS NULL OR t.org_id = @OrgId);

            -- purchased token revenue (completed one-time credit purchases) in the period
            SELECT ISNULL(SUM(CAST(ap.unit_amount_minor AS BIGINT) * cs.quantity), 0) AS revenueMinor,
                   ISNULL(SUM(CAST(ad.credit_amount AS BIGINT) * cs.quantity), 0) AS tokensSold, COUNT(1) AS purchases
            FROM billing_checkout_sessions cs JOIN addon_prices ap ON ap.id = cs.addon_price_id JOIN addons ad ON ad.id = ap.addon_id
            WHERE cs.kind = 'addon' AND cs.status = 'completed' AND ad.kind = 'one_time_credit' AND ap.currency = 'USD'
              AND cs.completed_at >= @From AND cs.completed_at < @To AND (@Product IS NULL OR cs.product_key = @Product) AND (@OrgId IS NULL OR cs.org_id = @OrgId);

            SELECT DISTINCT provider FROM ai_usage_events;
            SELECT DISTINCT model FROM ai_usage_events;
            SELECT DISTINCT deployment FROM ai_usage_events WHERE deployment IS NOT NULL;
            SELECT DISTINCT agent_id FROM ai_usage_events WHERE agent_id IS NOT NULL;
            SELECT DISTINCT operation FROM ai_usage_events WHERE operation IS NOT NULL;",
            AiParams(f), cancellationToken: ct));
        var totals = await multi.ReadSingleAsync();
        var series = (await multi.ReadAsync()).ToList();
        var byProduct = (await multi.ReadAsync()).ToList();
        var byOrg = (await multi.ReadAsync()).ToList();
        var byModel = (await multi.ReadAsync()).ToList();
        var byAgent = (await multi.ReadAsync()).ToList();
        var purchasedConsumed = await multi.ReadSingleAsync<long>();
        var purchases = await multi.ReadSingleAsync();
        var options = new
        {
            providers = (await multi.ReadAsync<string>()).ToList(),
            models = (await multi.ReadAsync<string>()).ToList(),
            deployments = (await multi.ReadAsync<string>()).ToList(),
            agents = (await multi.ReadAsync<string>()).ToList(),
            operations = (await multi.ReadAsync<string>()).ToList(),
        };
        return new { bucket, totals, series, byProduct, byOrg, byModel, byAgent, purchasedTokensConsumed = purchasedConsumed, purchases, options };
    }

    public async Task<Paged<dynamic>> AiUsageEventsAsync(AiFilter f, PageRequest page, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        var rows = (await c.QueryAsync(new CommandDefinition($@"
            SELECT COUNT(1) OVER () AS total, a.id, a.org_id AS orgId, o.name AS orgName, a.product_key AS productKey, a.agent_id AS agentId, a.operation,
                   a.provider, a.model, a.deployment, a.input_tokens AS inputTokens, a.output_tokens AS outputTokens, a.cached_input_tokens AS cachedInputTokens,
                   a.reasoning_tokens AS reasoningTokens, a.billable_tokens AS billableTokens, a.estimated_cost AS estimatedCost, a.currency,
                   a.pricing_id AS pricingId, a.occurred_at AS occurredAt
            FROM ai_usage_events a LEFT JOIN organizations o ON o.id = a.org_id
            WHERE {AiWhere}
            ORDER BY a.occurred_at DESC OFFSET @Offset ROWS FETCH NEXT @Take ROWS ONLY",
            new
            {
                f.Product, f.OrgId, Plan = f.PlanKey, f.Provider, f.Model, f.Deployment, f.Agent, f.Operation, f.Range.From, f.Range.To, page.Offset,
                Take = page.PageSize,
            }, cancellationToken: ct))).ToList();
        return Paged(rows, page);
    }

    /// <summary>Subscriptions whose current period has AI or capacity usage — candidates for limit warnings (bounded).</summary>
    public async Task<List<(Guid OrgId, string ProductKey, string OrgName)>> UsageCandidatesAsync(string? product, int take, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<(Guid, string, string)>(new CommandDefinition(@"
            SELECT TOP (@Take) ps.org_id, ps.product_key, o.name
            FROM product_subscriptions ps JOIN organizations o ON o.id = ps.org_id
            WHERE ps.status IN ('active','past_due','trialing') AND (@Product IS NULL OR ps.product_key = @Product)
              AND (EXISTS (SELECT 1 FROM usage_counters uc WHERE uc.org_id = ps.org_id AND uc.product_key = ps.product_key
                           AND uc.period_end > SYSUTCDATETIME() AND (uc.used > 0 OR uc.reserved > 0))
                   OR EXISTS (SELECT 1 FROM capacity_snapshots cs WHERE cs.org_id = ps.org_id AND cs.product_key = ps.product_key AND cs.quantity > 0)
                   OR EXISTS (SELECT 1 FROM ai_cost_counters ac WHERE ac.org_id = ps.org_id AND ac.product_key = ps.product_key
                           AND ac.period_end > SYSUTCDATETIME() AND (ac.cost_used > 0 OR ac.cost_reserved > 0)))
            ORDER BY ps.updated_at DESC", new { Product = product, Take = take }, cancellationToken: ct))).ToList();
    }

    // ================================================================== add-ons & custom agreements
    public async Task<List<dynamic>> AddonSummariesAsync(string? product, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync(new CommandDefinition(@"
            SELECT a.id, a.code, a.product_key AS productKey, a.name, a.description, a.kind, a.credit_type AS creditType, a.credit_amount AS creditAmount,
                   a.cost_budget_usd AS costBudgetUsd, a.validity_months AS validityMonths, a.requires_feature_key AS requiresFeatureKey, a.is_active AS isActive,
                   a.is_public AS isPublic, a.is_provisional AS isProvisional, a.stripe_product_id AS stripeProductId, a.sort_order AS sortOrder,
                   a.updated_at AS updatedAt,
                   (SELECT COUNT(1) FROM subscription_addons sa WHERE sa.addon_id = a.id AND sa.status = 'active'
                      AND (sa.ends_at IS NULL OR sa.ends_at > SYSUTCDATETIME())) AS activeAssignments,
                   (SELECT ISNULL(SUM(sa.quantity), 0) FROM subscription_addons sa WHERE sa.addon_id = a.id AND sa.status = 'active'
                      AND (sa.ends_at IS NULL OR sa.ends_at > SYSUTCDATETIME())) AS activeUnits,
                   (SELECT COUNT(1) FROM billing_checkout_sessions cs JOIN addon_prices ap ON ap.id = cs.addon_price_id
                     WHERE ap.addon_id = a.id AND cs.status = 'completed') AS completedPurchases,
                   (SELECT ap.id, ap.version, ap.billing_interval AS interval, ap.currency, ap.unit_amount_minor AS amountMinor, ap.is_active AS isActive,
                           ap.stripe_price_id AS stripePriceId, ap.lookup_key AS lookupKey, ap.effective_from AS effectiveFrom, ap.effective_to AS effectiveTo
                      FROM addon_prices ap WHERE ap.addon_id = a.id ORDER BY ap.version DESC FOR JSON PATH) AS pricesJson,
                   (SELECT ae.feature_key AS featureKey, ae.value_json AS valueJson FROM addon_entitlements ae WHERE ae.addon_id = a.id FOR JSON PATH) AS entitlementsJson
            FROM addons a WHERE (@Product IS NULL OR a.product_key = @Product)
            ORDER BY a.product_key, a.kind, a.sort_order, a.code", new { Product = product }, cancellationToken: ct))).ToList();
    }

    public async Task<List<dynamic>> CustomAgreementsAsync(string? product, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync(new CommandDefinition(@"
            SELECT p.id AS planId, p.[key] AS planKey, p.name, p.product_key AS productKey, p.custom_org_id AS orgId, o.name AS orgName, p.is_active AS isActive,
                   p.created_at AS createdAt, pr.unit_amount_minor AS amountMinor, pr.currency, pr.billing_interval AS interval, pr.stripe_price_id AS stripePriceId,
                   ps.id AS subscriptionId, ps.status AS subscriptionStatus, ps.billing_mode AS billingMode, ps.contract_starts_at AS contractStartsAt,
                   ps.contract_ends_at AS contractEndsAt,
                   (SELECT TOP 1 cs.status FROM billing_checkout_sessions cs WHERE cs.plan_price_id = pr.id ORDER BY cs.created_at DESC) AS lastCheckoutStatus
            FROM plans p
            LEFT JOIN organizations o ON o.id = p.custom_org_id
            OUTER APPLY (SELECT TOP 1 * FROM plan_prices pp WHERE pp.plan_id = p.id ORDER BY pp.version DESC) pr
            LEFT JOIN product_subscriptions ps ON ps.org_id = p.custom_org_id AND ps.product_key = p.product_key AND ps.plan_id = p.id
            WHERE p.is_custom = 1 AND (@Product IS NULL OR p.product_key = @Product)
            ORDER BY p.created_at DESC", new { Product = product }, cancellationToken: ct))).ToList();
    }

    // ================================================================== Stripe events
    public async Task<object> WebhookSummaryAsync(DateRange range, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        using var multi = await c.QueryMultipleAsync(new CommandDefinition(@"
            SELECT status, COUNT(1) AS count FROM stripe_webhook_events WHERE received_at >= @From AND received_at < @To GROUP BY status;
            SELECT AVG(CAST(DATEDIFF(MILLISECOND, received_at, processed_at) AS FLOAT)) AS avgLatencyMs,
                   SUM(CASE WHEN attempts > 1 THEN 1 ELSE 0 END) AS retried
            FROM stripe_webhook_events WHERE processed_at IS NOT NULL AND received_at >= @From AND received_at < @To;
            SELECT TOP 1 stripe_event_id AS stripeEventId, type, livemode, api_version AS apiVersion, received_at AS receivedAt FROM stripe_webhook_events ORDER BY received_at DESC;
            SELECT TOP 1 stripe_event_id AS stripeEventId, type, livemode, api_version AS apiVersion, processed_at AS processedAt FROM stripe_webhook_events
              WHERE status = 'processed' ORDER BY processed_at DESC;
            SELECT api_version AS apiVersion, COUNT(1) AS count FROM stripe_webhook_events WHERE received_at >= @From AND received_at < @To GROUP BY api_version;
            SELECT DISTINCT type FROM stripe_webhook_events ORDER BY type;",
            new { range.From, range.To }, cancellationToken: ct));
        var byStatus = (await multi.ReadAsync<(string Status, int Count)>()).ToDictionary(x => x.Status, x => x.Count);
        var latency = await multi.ReadSingleAsync();
        var lastReceived = await multi.ReadFirstOrDefaultAsync();
        var lastProcessed = await multi.ReadFirstOrDefaultAsync();
        var apiVersions = (await multi.ReadAsync()).ToList();
        var types = (await multi.ReadAsync<string>()).ToList();
        return new { byStatus, received = byStatus.Values.Sum(), latency, lastReceived, lastProcessed, apiVersions, types };
    }

    public async Task<Paged<dynamic>> WebhookEventsAsync(string? search, string? type, string? status, DateTimeOffset? from, DateTimeOffset? to, PageRequest page,
        CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        var rows = (await c.QueryAsync(new CommandDefinition(@"
            SELECT COUNT(1) OVER () AS total, e.stripe_event_id AS stripeEventId, e.type, e.livemode, e.api_version AS apiVersion, e.status, e.attempts,
                   LEFT(e.last_error, 300) AS lastError, e.org_id AS orgId, o.name AS orgName, e.stripe_created_at AS stripeCreatedAt, e.received_at AS receivedAt,
                   e.processed_at AS processedAt
            FROM stripe_webhook_events e LEFT JOIN organizations o ON o.id = e.org_id
            WHERE (@Search IS NULL OR e.stripe_event_id LIKE @Search) AND (@Type IS NULL OR e.type = @Type) AND (@Status IS NULL OR e.status = @Status)
              AND (@From IS NULL OR e.received_at >= @From) AND (@To IS NULL OR e.received_at < @To)
            ORDER BY e.received_at DESC OFFSET @Offset ROWS FETCH NEXT @Take ROWS ONLY",
            new { Search = Like(search), Type = type, Status = status, From = from, To = to, page.Offset, Take = page.PageSize }, cancellationToken: ct))).ToList();
        return Paged(rows, page);
    }

    public async Task<(dynamic? Row, string? Payload)> WebhookEventAsync(string stripeEventId, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        var row = await c.QueryFirstOrDefaultAsync(new CommandDefinition(@"
            SELECT e.stripe_event_id AS stripeEventId, e.type, e.livemode, e.api_version AS apiVersion, e.status, e.attempts, LEFT(e.last_error, 1000) AS lastError,
                   e.org_id AS orgId, o.name AS orgName, e.stripe_created_at AS stripeCreatedAt, e.received_at AS receivedAt, e.processed_at AS processedAt, e.payload
            FROM stripe_webhook_events e LEFT JOIN organizations o ON o.id = e.org_id WHERE e.stripe_event_id = @Id",
            new { Id = stripeEventId }, cancellationToken: ct));
        if (row is null) return (null, null);
        var dict = (IDictionary<string, object?>)row;
        var payload = dict["payload"] as string;
        dict.Remove("payload");
        return (row, payload);
    }

    // ================================================================== audit
    public async Task<Paged<dynamic>> AuditAsync(string? search, string? actor, string? action, Guid? orgId, string? product, DateTimeOffset? from,
        DateTimeOffset? to, bool billingOnly, PageRequest page, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        var rows = (await c.QueryAsync(new CommandDefinition(@"
            SELECT COUNT(1) OVER () AS total, a.id, a.created_at AS createdAt, a.action, a.entity_type AS entityType, a.entity_id AS entityId,
                   a.org_id AS orgId, o.name AS orgName, JSON_VALUE(a.metadata, '$.actor') AS actor, JSON_VALUE(a.metadata, '$.source') AS source,
                   COALESCE(JSON_VALUE(a.metadata, '$.data.product'), JSON_VALUE(a.metadata, '$.data.productCode')) AS product,
                   JSON_VALUE(a.metadata, '$.correlationId') AS correlationId, a.metadata AS metadataJson
            FROM audit_log a LEFT JOIN organizations o ON o.id = a.org_id
            WHERE (@BillingOnly = 0 OR a.action LIKE 'billing.%')
              AND (@Search IS NULL OR a.action LIKE @Search OR a.entity_type LIKE @Search OR CONVERT(NVARCHAR(36), a.entity_id) LIKE @Search OR o.name LIKE @Search OR a.metadata LIKE @Search)
              AND (@Actor IS NULL OR JSON_VALUE(a.metadata, '$.actor') LIKE @Actor) AND (@Action IS NULL OR a.action = @Action)
              AND (@OrgId IS NULL OR a.org_id = @OrgId)
              AND (@Product IS NULL OR COALESCE(JSON_VALUE(a.metadata, '$.data.product'), JSON_VALUE(a.metadata, '$.data.productCode')) = @Product)
              AND (@From IS NULL OR a.created_at >= @From) AND (@To IS NULL OR a.created_at < @To)
            ORDER BY a.created_at DESC OFFSET @Offset ROWS FETCH NEXT @Take ROWS ONLY",
            new
            {
                BillingOnly = billingOnly, Search = Like(search), Actor = Like(actor), Action = action, OrgId = orgId, Product = product, From = from, To = to,
                page.Offset, Take = page.PageSize,
            }, cancellationToken: ct))).ToList();
        return Paged(rows, page);
    }

    public async Task<List<string>> AuditActionsAsync(CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<string>(new CommandDefinition("SELECT DISTINCT action FROM audit_log WHERE action LIKE 'billing.%' ORDER BY action",
            cancellationToken: ct))).ToList();
    }

    // ================================================================== maintenance: MRR snapshot
    public async Task<int> WriteMrrSnapshotAsync(DateOnly date, IReadOnlyList<RecurringLine> lines, CancellationToken ct)
    {
        var rows = lines.Where(RevenueMath.Counts)
            .GroupBy(l => (l.ProductKey, l.PlanKey, l.Interval, Currency: l.Currency.ToUpperInvariant()))
            .Select(g => new
            {
                Date = date.ToDateTime(TimeOnly.MinValue), g.Key.ProductKey, g.Key.PlanKey, g.Key.Interval, g.Key.Currency,
                Subs = g.Where(l => !l.IsAddon).Select(l => l.OrgId).Distinct().Count(),
                Plan = g.Where(l => !l.IsAddon).Sum(l => RevenueMath.MonthlyMinor(l.Interval, l.UnitAmountMinor, l.Quantity)),
                Addon = g.Where(l => l.IsAddon).Sum(l => RevenueMath.MonthlyMinor(l.Interval, l.UnitAmountMinor, l.Quantity)),
            }).ToList();
        using var c = _db.CreateConnection();
        await c.OpenAsync(ct);
        using var tx = c.BeginTransaction();
        await c.ExecuteAsync(new CommandDefinition(@"
            IF OBJECT_ID(N'dbo.billing_mrr_snapshots', N'U') IS NOT NULL DELETE FROM billing_mrr_snapshots WHERE snapshot_date = @Date",
            new { Date = date.ToDateTime(TimeOnly.MinValue) }, tx, cancellationToken: ct));
        foreach (var r in rows)
            await c.ExecuteAsync(new CommandDefinition(@"
                IF OBJECT_ID(N'dbo.billing_mrr_snapshots', N'U') IS NOT NULL
                INSERT INTO billing_mrr_snapshots (snapshot_date, product_key, plan_key, billing_interval, currency, subscriptions, plan_mrr_minor, addon_mrr_minor)
                VALUES (@Date, @ProductKey, @PlanKey, @Interval, @Currency, @Subs, @Plan, @Addon)", r, tx, cancellationToken: ct));
        tx.Commit();
        return rows.Count;
    }

    public async Task<bool> HasMrrSnapshotAsync(DateOnly date, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.ExecuteScalarAsync<int>(new CommandDefinition(@"
            IF OBJECT_ID(N'dbo.billing_mrr_snapshots', N'U') IS NULL SELECT 1
            ELSE SELECT COUNT(1) FROM billing_mrr_snapshots WHERE snapshot_date = @Date",
            new { Date = date.ToDateTime(TimeOnly.MinValue) }, cancellationToken: ct)) > 0;
    }

    private static Paged<dynamic> Paged(List<dynamic> rows, PageRequest page)
    {
        var total = rows.Count == 0 ? 0 : Convert.ToInt32(((IDictionary<string, object?>)rows[0])["total"]);
        foreach (IDictionary<string, object?> r in rows) r.Remove("total");
        return new Paged<dynamic>(rows, total, page.Page, page.PageSize);
    }

    public static object? ParseJson(object? value) => value is string s && !string.IsNullOrWhiteSpace(s) ? JsonSerializer.Deserialize<JsonElement>(s) : null;
}
