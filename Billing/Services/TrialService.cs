using System.Security.Cryptography;
using System.Text;
using Dapper;
using Microsoft.Data.SqlClient;
using NexaApi.Billing.Data;
using NexaApi.Billing.Domain;
using NexaApi.Data;

namespace NexaApi.Billing.Services;

public sealed class TrialPolicyRow
{
    public string ProductKey { get; set; } = "";
    public string PlanKey { get; set; } = "";
    public int DurationDays { get; set; }
    public bool IsEnabled { get; set; }
    public bool RequireVerifiedEmail { get; set; }
    public int MaxTrialsPerIdentity { get; set; }
    public string? Notes { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class TrialRow
{
    public Guid Id { get; set; }
    public string ProductKey { get; set; } = "";
    public Guid OrgId { get; set; }
    public Guid UserId { get; set; }
    public string PlanKey { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public bool IsOverride { get; set; }
    public string? OverrideReason { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public string? OrgName { get; set; }
}

public sealed record TrialPolicyUpdate(string? PlanKey, int? DurationDays, bool? IsEnabled, bool? RequireVerifiedEmail, int? MaxTrialsPerIdentity, string? Notes);

public sealed record TrialStartResult(TrialRow Trial, bool Started);

/// <summary>
/// Centrally managed product trials on top of the normal subscription model: a trial is a manual, card-less subscription in
/// status <c>trialing</c> on the product's (never public) trial plan, with an authoritative UTC start and end. It never renews and
/// never charges; when it ends the subscription becomes <c>expired</c> and access is restricted (data kept, reads/exports allowed).
/// Conversion is a normal Stripe Checkout: paid access starts only with the Stripe confirmation, which replaces the trial row.
/// <para>Abuse protection: one trial per organization and product (ever), and one non-override trial per verified identity (canonical
/// e-mail hash) and per user, so deleting and recreating organizations cannot reset the allowances. Administrators can grant an
/// audited override. No IP or device fingerprinting is used here.</para>
/// </summary>
public class TrialService
{
    private readonly IDbConnectionFactory _db;
    private readonly BillingCatalogRepository _catalog;
    private readonly OrgBillingRepository _orgs;
    private readonly TimeProvider _clock;
    private readonly ILogger<TrialService> _logger;

    public TrialService(IDbConnectionFactory db, BillingCatalogRepository catalog, OrgBillingRepository orgs, TimeProvider clock, ILogger<TrialService> logger)
    {
        _db = db;
        _catalog = catalog;
        _orgs = orgs;
        _clock = clock;
        _logger = logger;
    }

    private const string TrialColumns = @"t.id AS Id, t.product_key AS ProductKey, t.org_id AS OrgId, t.user_id AS UserId, t.plan_key AS PlanKey,
        t.status AS Status, t.started_at AS StartedAt, t.ends_at AS EndsAt, t.ended_at AS EndedAt, t.is_override AS IsOverride,
        t.override_reason AS OverrideReason, t.created_by AS CreatedBy, t.created_at AS CreatedAt";

    /// <summary>Canonical identity of a verified e-mail: lower case, "+tag" removed, dots removed for Gmail. Only the hash is stored.</summary>
    public static string IdentityHash(string email)
    {
        var e = email.Trim().ToLowerInvariant();
        var at = e.LastIndexOf('@');
        if (at > 0)
        {
            var local = e[..at];
            var domain = e[(at + 1)..];
            var plus = local.IndexOf('+');
            if (plus > 0) local = local[..plus];
            if (domain is "gmail.com" or "googlemail.com") { local = local.Replace(".", ""); domain = "gmail.com"; }
            e = $"{local}@{domain}";
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(e))).ToLowerInvariant();
    }

    public async Task<TrialPolicyRow?> GetPolicyAsync(string product, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QuerySingleOrDefaultAsync<TrialPolicyRow>(new CommandDefinition(@"
            SELECT product_key AS ProductKey, plan_key AS PlanKey, duration_days AS DurationDays, is_enabled AS IsEnabled,
                   require_verified_email AS RequireVerifiedEmail, max_trials_per_identity AS MaxTrialsPerIdentity, notes AS Notes,
                   updated_by AS UpdatedBy, updated_at AS UpdatedAt
            FROM product_trial_policies WHERE product_key = @P", new { P = product }, cancellationToken: ct));
    }

    public async Task<List<TrialPolicyRow>> ListPoliciesAsync(CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<TrialPolicyRow>(new CommandDefinition(@"
            SELECT product_key AS ProductKey, plan_key AS PlanKey, duration_days AS DurationDays, is_enabled AS IsEnabled,
                   require_verified_email AS RequireVerifiedEmail, max_trials_per_identity AS MaxTrialsPerIdentity, notes AS Notes,
                   updated_by AS UpdatedBy, updated_at AS UpdatedAt
            FROM product_trial_policies ORDER BY product_key", cancellationToken: ct))).ToList();
    }

    public async Task<TrialPolicyRow> UpsertPolicyAsync(string product, TrialPolicyUpdate body, string actor, CancellationToken ct)
    {
        var current = await GetPolicyAsync(product, ct);
        var planKey = body.PlanKey ?? current?.PlanKey ?? throw BillingException.BadRequest("planKey is required for a new trial policy.");
        var plan = await _catalog.GetPlanByKeyAsync(planKey, ct);
        if (plan is null || !string.Equals(plan.ProductKey, product, StringComparison.OrdinalIgnoreCase))
            throw BillingException.BadRequest($"Plan '{planKey}' does not belong to product '{product}'.", "invalid_plan");
        if (plan.IsPublic) throw BillingException.BadRequest("A trial plan must not be public (it would become purchasable).", "trial_plan_public");
        var days = body.DurationDays ?? current?.DurationDays ?? 14;
        if (days is < 1 or > 90) throw BillingException.BadRequest("durationDays must be between 1 and 90.");
        var maxPerIdentity = body.MaxTrialsPerIdentity ?? current?.MaxTrialsPerIdentity ?? 1;
        if (maxPerIdentity is < 1 or > 5) throw BillingException.BadRequest("maxTrialsPerIdentity must be between 1 and 5.");

        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            MERGE product_trial_policies WITH (HOLDLOCK) AS t USING (SELECT @P AS product_key) AS s ON t.product_key = s.product_key
            WHEN MATCHED THEN UPDATE SET plan_key = @Plan, duration_days = @Days, is_enabled = @Enabled, require_verified_email = @Verified,
                 max_trials_per_identity = @Max, notes = @Notes, updated_by = @Actor, updated_at = SYSUTCDATETIME()
            WHEN NOT MATCHED THEN INSERT (product_key, plan_key, duration_days, is_enabled, require_verified_email, max_trials_per_identity, notes, updated_by)
                 VALUES (@P, @Plan, @Days, @Enabled, @Verified, @Max, @Notes, @Actor);",
            new
            {
                P = product, Plan = planKey, Days = days, Enabled = body.IsEnabled ?? current?.IsEnabled ?? false,
                Verified = body.RequireVerifiedEmail ?? current?.RequireVerifiedEmail ?? true, Max = maxPerIdentity,
                Notes = body.Notes ?? current?.Notes, Actor = actor,
            }, cancellationToken: ct));
        await _orgs.AddAuditAsync(null, "billing.trial_policy_updated", "product_trial_policy", null, actor, new { product, body }, ct);
        return (await GetPolicyAsync(product, ct))!;
    }

    public async Task<TrialRow?> GetTrialAsync(Guid orgId, string product, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return await c.QuerySingleOrDefaultAsync<TrialRow>(new CommandDefinition(
            $"SELECT {TrialColumns} FROM product_trials t WHERE t.org_id = @O AND t.product_key = @P", new { O = orgId, P = product }, cancellationToken: ct));
    }

    public async Task<List<TrialRow>> ListTrialsAsync(string? product, string? status, int take, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        return (await c.QueryAsync<TrialRow>(new CommandDefinition($@"
            SELECT TOP (@Take) {TrialColumns}, o.name AS OrgName
            FROM product_trials t LEFT JOIN organizations o ON o.id = t.org_id
            WHERE (@P IS NULL OR t.product_key = @P) AND (@S IS NULL OR t.status = @S)
            ORDER BY t.created_at DESC", new { P = product, S = status, Take = Math.Clamp(take, 1, 500) }, cancellationToken: ct))).ToList();
    }

    /// <summary>
    /// Starts the product trial for an organization (idempotent). Called by the product backend after the user verified the e-mail
    /// (Nexa checks <c>users.email_verified_at</c> itself) or by an administrator with <paramref name="overrideReason"/>.
    /// </summary>
    public async Task<TrialStartResult> StartAsync(Guid orgId, string product, Guid userId, string actor, string? overrideReason, CancellationToken ct)
    {
        product = product.ToLowerInvariant();
        var isOverride = !string.IsNullOrWhiteSpace(overrideReason);
        var existing = await GetTrialAsync(orgId, product, ct);
        if (existing is not null) return new TrialStartResult(existing, false);

        var policy = await GetPolicyAsync(product, ct);
        if (policy is null || (!policy.IsEnabled && !isOverride))
            throw BillingException.Conflict($"No free trial is available for {product}.", "trial_not_available");
        var plan = await _catalog.GetPlanByKeyAsync(policy.PlanKey, ct);
        if (plan is null || !plan.IsActive || !string.Equals(plan.ProductKey, product, StringComparison.OrdinalIgnoreCase) || plan.IsPublic)
            throw BillingException.Conflict("The trial plan is not configured correctly.", "trial_not_available");

        var org = await _orgs.GetOrganizationAsync(orgId, ct);
        if (org is null || org.DeletedAt is not null) throw BillingException.NotFound("Organization not found.");
        if (!string.Equals(org.Status, "active", StringComparison.OrdinalIgnoreCase))
            throw BillingException.Conflict("The organization is not active.", "trial_not_eligible");
        if (await _orgs.GetSubscriptionAsync(orgId, product, ct) is not null)
            throw BillingException.Conflict("The organization already has (or had) a subscription for this product.", "trial_not_eligible");

        using var c = _db.CreateConnection();
        var user = await c.QuerySingleOrDefaultAsync<(string Email, DateTimeOffset? VerifiedAt, DateTimeOffset? DeletedAt, string? Role)>(new CommandDefinition(@"
            SELECT u.email, u.email_verified_at, u.deleted_at,
                   (SELECT TOP 1 m.role FROM org_memberships m WHERE m.org_id = @O AND m.user_id = u.id AND m.status = 'active')
            FROM users u WHERE u.id = @U", new { O = orgId, U = userId }, cancellationToken: ct));
        if (user.Email is null || user.DeletedAt is not null) throw BillingException.NotFound("User not found.");
        if (user.Role is not ("owner" or "admin"))
            throw BillingException.Forbidden("Only an organization owner or administrator can start the trial.", "trial_admin_required");
        if (policy.RequireVerifiedEmail && user.VerifiedAt is null && !isOverride)
            throw BillingException.Conflict("The e-mail address must be verified before the trial starts.", "email_not_verified");

        var identity = IdentityHash(user.Email);
        var now = _clock.GetUtcNow();
        var endsAt = now.AddDays(policy.DurationDays);
        var trialId = Guid.NewGuid();
        await ((SqlConnection)c).OpenAsync(ct);
        using (var tx = c.BeginTransaction(System.Data.IsolationLevel.Serializable))
        {
            // Serialize per identity so two concurrent sign-ins (or two organizations of the same person) cannot both start one.
            await c.ExecuteAsync(new CommandDefinition("EXEC sp_getapplock @Resource = @R, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000",
                new { R = $"nexa:trial:{product}:{identity}" }, tx, cancellationToken: ct));
            var again = await c.QuerySingleOrDefaultAsync<TrialRow>(new CommandDefinition(
                $"SELECT {TrialColumns} FROM product_trials t WITH (UPDLOCK, HOLDLOCK) WHERE t.org_id = @O AND t.product_key = @P", new { O = orgId, P = product }, tx, cancellationToken: ct));
            if (again is not null) { tx.Rollback(); return new TrialStartResult(again, false); }
            if (!isOverride)
            {
                var used = await c.ExecuteScalarAsync<int>(new CommandDefinition(@"
                    SELECT COUNT(1) FROM product_trials WITH (UPDLOCK, HOLDLOCK)
                    WHERE product_key = @P AND is_override = 0 AND (identity_hash = @H OR user_id = @U)", new { P = product, H = identity, U = userId }, tx, cancellationToken: ct));
                if (used >= policy.MaxTrialsPerIdentity)
                {
                    tx.Rollback();
                    await _orgs.AddAuditAsync(orgId, "billing.trial_refused", "product_trial", null, actor, new { product, reason = "trial_already_used", userId }, ct);
                    throw BillingException.Conflict("A free trial was already used by this person.", "trial_already_used");
                }
            }
            var hasSubscription = await c.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(1) FROM product_subscriptions WITH (UPDLOCK, HOLDLOCK) WHERE org_id = @O AND product_key = @P", new { O = orgId, P = product }, tx, cancellationToken: ct));
            if (hasSubscription > 0) { tx.Rollback(); throw BillingException.Conflict("The organization already has a subscription for this product.", "trial_not_eligible"); }

            // Override trials keep the identity hash for reporting but are excluded from the one-per-identity indexes.
            await c.ExecuteAsync(new CommandDefinition(@"
                INSERT INTO product_trials (id, product_key, org_id, user_id, identity_hash, plan_key, status, started_at, ends_at, is_override, override_reason, created_by)
                VALUES (@Id, @P, @O, @U, @H, @Plan, 'active', @Now, @Ends, @Ovr, @Reason, @Actor)",
                new { Id = trialId, P = product, O = orgId, U = userId, H = identity, Plan = plan.Key, Now = now, Ends = endsAt, Ovr = isOverride, Reason = overrideReason, Actor = actor },
                tx, cancellationToken: ct));
            await c.ExecuteAsync(new CommandDefinition(@"
                INSERT INTO product_subscriptions (id, org_id, product_key, plan_id, status, billing_mode, is_custom, current_period_start, current_period_end,
                    trial_end, usage_anchor_at, cancel_at_period_end, created_at, updated_at)
                VALUES (NEWID(), @O, @P, @PlanId, 'trialing', 'manual', 0, @Now, @Ends, @Ends, @Now, 1, SYSUTCDATETIME(), SYSUTCDATETIME())",
                new { O = orgId, P = product, PlanId = plan.Id, Now = now, Ends = endsAt }, tx, cancellationToken: ct));
            tx.Commit();
        }

        await _orgs.AddBillingEventAsync(orgId, product, "trial.started", null, new { trialId, plan = plan.Key, endsAt, isOverride }, actor, null, null, ct);
        await _orgs.AddAuditAsync(orgId, isOverride ? "billing.trial_override_granted" : "billing.trial_started", "product_trial", trialId, actor,
            new { product, plan = plan.Key, startedAt = now, endsAt, overrideReason }, ct);
        EntitlementService.Invalidate(orgId);
        BillingMetrics.SubscriptionActivated(product, plan.Key, "trial");
        return new TrialStartResult((await GetTrialAsync(orgId, product, ct))!, true);
    }

    /// <summary>Ends due trials: the manual trial subscription becomes <c>expired</c> (access restricted, data kept). Never charges.</summary>
    public async Task<int> ExpireDueAsync(CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        using var c = _db.CreateConnection();
        var due = (await c.QueryAsync<(Guid Id, Guid OrgId, string ProductKey)>(new CommandDefinition(@"
            SELECT TOP 200 id, org_id, product_key FROM product_trials WHERE status = 'active' AND ends_at <= @Now", new { Now = now }, cancellationToken: ct))).ToList();
        foreach (var (id, orgId, product) in due)
        {
            // Only the card-less trial row is touched; a subscription already converted through Stripe is left alone.
            var expired = await c.ExecuteAsync(new CommandDefinition(@"
                UPDATE product_subscriptions SET status = 'expired', ended_at = @Now, updated_at = SYSUTCDATETIME()
                WHERE org_id = @O AND product_key = @P AND billing_mode = 'manual' AND status = 'trialing' AND trial_end IS NOT NULL AND trial_end <= @Now",
                new { O = orgId, P = product, Now = now }, cancellationToken: ct));
            await c.ExecuteAsync(new CommandDefinition(
                "UPDATE product_trials SET status = CASE WHEN @Expired > 0 THEN 'expired' ELSE 'converted' END, ended_at = @Now, updated_at = SYSUTCDATETIME() WHERE id = @Id AND status = 'active'",
                new { Id = id, Now = now, Expired = expired }, cancellationToken: ct));
            await _orgs.AddBillingEventAsync(orgId, product, expired > 0 ? "trial.expired" : "trial.converted", null, new { trialId = id }, "system:maintenance", null, null, ct);
            EntitlementService.Invalidate(orgId);
        }
        return due.Count;
    }

    /// <summary>Marks the trial converted when a paid Stripe subscription replaced it.</summary>
    public async Task MarkConvertedIfAnyAsync(Guid orgId, string product, CancellationToken ct)
    {
        using var c = _db.CreateConnection();
        var n = await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE product_trials SET status = 'converted', ended_at = SYSUTCDATETIME(), updated_at = SYSUTCDATETIME()
            WHERE org_id = @O AND product_key = @P AND status IN ('active', 'expired')", new { O = orgId, P = product }, cancellationToken: ct));
        if (n > 0) await _orgs.AddBillingEventAsync(orgId, product, "trial.converted", null, new { }, "stripe", null, null, ct);
    }

    /// <summary>Administrative end of a trial (abuse). Data is kept; access becomes restricted.</summary>
    public async Task<TrialRow> RevokeAsync(Guid orgId, string product, string reason, string actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw BillingException.BadRequest("A reason is required.");
        var trial = await GetTrialAsync(orgId, product, ct) ?? throw BillingException.NotFound("Trial not found.");
        var now = _clock.GetUtcNow();
        using var c = _db.CreateConnection();
        await c.ExecuteAsync(new CommandDefinition(@"
            UPDATE product_subscriptions SET status = 'expired', ended_at = @Now, trial_end = CASE WHEN trial_end > @Now THEN @Now ELSE trial_end END, updated_at = SYSUTCDATETIME()
            WHERE org_id = @O AND product_key = @P AND billing_mode = 'manual' AND status = 'trialing' AND trial_end IS NOT NULL;
            UPDATE product_trials SET status = 'revoked', ended_at = @Now, updated_at = SYSUTCDATETIME() WHERE id = @Id AND status = 'active';",
            new { O = orgId, P = product, Now = now, Id = trial.Id }, cancellationToken: ct));
        await _orgs.AddAuditAsync(orgId, "billing.trial_revoked", "product_trial", trial.Id, actor, new { product, reason }, ct);
        EntitlementService.Invalidate(orgId);
        return (await GetTrialAsync(orgId, product, ct))!;
    }
}
