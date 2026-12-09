using NexaApi.Admin.Data;
using NexaApi.Admin.DTOs.Organizations;
using NexaApi.Admin.Exceptions;

namespace NexaApi.Admin.Services;

public class OrganizationsService : IOrganizationsService
{
    private readonly IOrganizationsRepository _organizations;
    private readonly ILicensesRepository _licenses;
    private readonly ICatalogRepository _catalog;
    private readonly ILicenseResolver _resolver;
    private readonly IProductCatalogService _products;
    private readonly IAuditService _audit;
    private readonly IProductMembersRepository _productMembers;

    private readonly NexaApi.Billing.Data.BillingCatalogRepository _billingCatalog;

    public OrganizationsService(IOrganizationsRepository organizations, ILicensesRepository licenses, ICatalogRepository catalog,
        ILicenseResolver resolver, IProductCatalogService products, IAuditService audit, IProductMembersRepository productMembers,
        NexaApi.Billing.Data.BillingCatalogRepository billingCatalog)
    {
        _billingCatalog = billingCatalog;
        _productMembers = productMembers;
        _organizations = organizations;
        _licenses = licenses;
        _catalog = catalog;
        _resolver = resolver;
        _products = products;
        _audit = audit;
    }

    public async Task<List<OrganizationSummaryDto>> ListAsync(string? search, string? status, CancellationToken cancellationToken = default)
    {
        var rows = await _organizations.ListAsync(search, status, cancellationToken);
        var snapshot = await _resolver.LoadSnapshotAsync(cancellationToken);
        var products = _products.GetProductDefinitions(snapshot.Features.Select(f => f.Key));
        return rows.Select(r => ToSummary(r, _resolver.Resolve(r.Id, snapshot), products)).ToList();
    }

    public async Task<OrganizationDetailDto> GetAsync(Guid orgId, CancellationToken cancellationToken = default)
    {
        var row = (await _organizations.ListAsync(null, null, cancellationToken)).FirstOrDefault(o => o.Id == orgId)
                  ?? throw AdminApiException.NotFound("Organization not found.");

        var snapshot = await _resolver.LoadSnapshotAsync(cancellationToken);
        var resolved = _resolver.Resolve(orgId, snapshot);
        var products = _products.GetProductDefinitions(snapshot.Features.Select(f => f.Key));
        var members = await _organizations.GetMembersAsync(orgId, cancellationToken);
        var invites = await _organizations.GetPendingInvitesAsync(orgId, cancellationToken);
        var now = Sql.UtcNow;

        var configured = snapshot.Features.Select(f => f.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var productMembers = await _productMembers.ListAsync(orgId, cancellationToken);
        var orgProducts = products.Select(p =>
        {
            resolved.Products.TryGetValue(p.Key, out var rp);
            var members = productMembers.Where(m => string.Equals(m.ProductKey, p.Key, StringComparison.OrdinalIgnoreCase))
                .Select(m => new ProductMemberDto(m.UserId, m.Email, m.FullName, m.UserStatus, m.Role, m.OrgRole, m.CreatedAt)).ToList();
            return new OrgProductDto(p.Key, p.Name, p.Color, configured.Contains(FeatureValue.LicenseKey(p.Key)), rp?.Licensed == true,
                rp?.Subscription is { } sub ? LicenseMapping.ToDto(sub, rp.Plan) : null, members);
        }).ToList();

        // Every catalog feature, with its effective value for this org (null when the plan does not grant it).
        var features = snapshot.Features.Select(f =>
        {
            resolved.Features.TryGetValue(f.Key, out var eff);
            var known = snapshot.PlanFeatures.Where(pf => pf.FeatureKey == f.Key).Select(pf => pf.ValueJson)
                .Concat(snapshot.Overrides.Where(o => o.FeatureKey == f.Key).Select(o => o.ValueJson));
            return new EffectiveFeatureDto(f.Key, FeatureValue.ProductOf(f.Key), f.Description,
                FeatureValue.InferKind(f.Key, known), eff?.ValueJson, eff?.Source, eff?.PlanValueJson, eff?.OverrideValueJson);
        }).ToList();

        return new OrganizationDetailDto(
            ToSummary(row, resolved, products),
            members.Select(m => new MemberDto(m.MembershipId, m.UserId, m.Email, m.FullName, m.UserStatus, m.Role, m.Status, m.JoinedAt, m.CreatedAt)).ToList(),
            invites.Select(i => new InviteDto(i.Id, i.Email, i.Role, i.ExpiresAt, i.CreatedAt, i.ExpiresAt <= now)).ToList(),
            orgProducts,
            features);
    }

    public async Task<OrganizationDetailDto> CreateAsync(CreateOrganizationRequest request, CancellationToken cancellationToken = default)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 200)
            throw AdminApiException.BadRequest("Organization name is required (max 200 characters).");
        var ownerEmail = Validation.NormalizeEmail(request.OwnerEmail)
                         ?? throw AdminApiException.BadRequest("A valid owner email is required.");
        var timezone = string.IsNullOrWhiteSpace(request.Timezone) ? "UTC" : request.Timezone.Trim();

        var baseSlug = Sql.Slugify(name);
        var slug = baseSlug;
        for (var i = 2; await _organizations.SlugExistsAsync(slug, cancellationToken); i++)
            slug = $"{baseSlug}-{i}";

        // New organizations have no product subscriptions, so no licenses until one is assigned.
        var orgId = await _organizations.CreateAsync(name, slug, timezone, ownerEmail, request.OwnerFullName, cancellationToken);
        await _audit.LogAsync("organization.created", orgId, "organization", orgId, new { name, slug, timezone, ownerEmail }, cancellationToken);
        return await GetAsync(orgId, cancellationToken);
    }

    public async Task<OrganizationDetailDto> UpdateAsync(Guid orgId, UpdateOrganizationRequest request, CancellationToken cancellationToken = default)
    {
        var before = await _organizations.GetByIdAsync(orgId, cancellationToken) ?? throw AdminApiException.NotFound("Organization not found.");
        if (request.Status is not null && !Validation.OneOf(request.Status, Validation.OrganizationStatuses))
            throw AdminApiException.BadRequest("Status must be 'active' or 'suspended'.");
        if (request.Name is not null && (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 200))
            throw AdminApiException.BadRequest("Organization name cannot be empty (max 200 characters).");

        await _organizations.UpdateAsync(orgId, request.Name, request.Status, request.Timezone, cancellationToken);

        var action = request.Status is not null && request.Status != before.Status
            ? (request.Status == "suspended" ? "organization.suspended" : "organization.reactivated")
            : "organization.updated";
        await _audit.LogAsync(action, orgId, "organization", orgId, new
        {
            before = new { before.Name, before.Status, before.Timezone },
            after = new { request.Name, request.Status, request.Timezone }
        }, cancellationToken);
        return await GetAsync(orgId, cancellationToken);
    }

    /// <summary>An approved commercial plan is one of the published catalog: active, public and not a custom (negotiated) plan.</summary>
    public async Task EnsureApprovedPlanAsync(Guid planId, CancellationToken cancellationToken = default)
    {
        var plan = await _billingCatalog.GetPlanAsync(planId, cancellationToken) ?? throw AdminApiException.BadRequest("Plan not found.");
        if (!plan.IsActive || !plan.IsPublic || plan.IsCustom)
            throw AdminApiException.Forbidden("Only approved commercial plans (active, public, not custom) can be assigned with this permission.");
    }

    public async Task<OrganizationDetailDto> UpsertProductSubscriptionAsync(Guid orgId, string productKey, UpsertSubscriptionRequest request, CancellationToken cancellationToken = default)
    {
        _ = await _organizations.GetByIdAsync(orgId, cancellationToken) ?? throw AdminApiException.NotFound("Organization not found.");
        productKey = productKey.Trim().ToLowerInvariant();
        var plan = await _catalog.GetPlanAsync(request.PlanId, cancellationToken) ?? throw AdminApiException.BadRequest("Plan not found.");
        if (!string.Equals(plan.ProductKey, productKey, StringComparison.OrdinalIgnoreCase))
            throw AdminApiException.BadRequest($"Plan '{plan.Key}' belongs to {plan.ProductKey ?? "no product"}, not to {productKey}.");
        if (!Validation.OneOf(request.Status, Validation.SubscriptionStatuses))
            throw AdminApiException.BadRequest("Invalid subscription status.");
        if (request.CurrentPeriodStart.HasValue && request.CurrentPeriodEnd.HasValue && request.CurrentPeriodEnd < request.CurrentPeriodStart)
            throw AdminApiException.BadRequest("Period end must be after period start.");

        var before = await _licenses.GetProductSubscriptionAsync(orgId, productKey, cancellationToken);
        if (before is not null && !string.IsNullOrEmpty(before.StripeSubscriptionId) && before.PlanId != plan.Id)
            throw AdminApiException.Conflict("This subscription is managed by Stripe. Change its plan in Stripe instead.");
        if (before is null && !plan.IsActive)
            throw AdminApiException.BadRequest($"Plan '{plan.Key}' is inactive and cannot be used for new subscriptions.");

        await _licenses.UpsertProductSubscriptionAsync(new ProductSubscriptionRecord
        {
            OrgId = orgId,
            ProductKey = productKey,
            PlanId = plan.Id,
            Status = request.Status,
            CurrentPeriodStart = request.CurrentPeriodStart,
            CurrentPeriodEnd = request.CurrentPeriodEnd,
            CancelAtPeriodEnd = request.CancelAtPeriodEnd
        }, cancellationToken);

        var membersAdded = before is null && request.AddAllOrgMembers
            ? await _productMembers.AddAllOrgMembersAsync(orgId, productKey, cancellationToken)
            : 0;

        await _audit.LogAsync(before is null ? "subscription.created" : "subscription.updated", orgId, "subscription", before?.Id, new
        {
            productKey,
            planKey = plan.Key,
            membersAdded,
            before = before is null ? null : new { before.PlanId, before.Status, before.CurrentPeriodStart, before.CurrentPeriodEnd, before.CancelAtPeriodEnd },
            after = new { request.PlanId, request.Status, request.CurrentPeriodStart, request.CurrentPeriodEnd, request.CancelAtPeriodEnd }
        }, cancellationToken);
        return await GetAsync(orgId, cancellationToken);
    }

    public async Task<OrganizationDetailDto> DeleteProductSubscriptionAsync(Guid orgId, string productKey, CancellationToken cancellationToken = default)
    {
        productKey = productKey.Trim().ToLowerInvariant();
        var existing = await _licenses.GetProductSubscriptionAsync(orgId, productKey, cancellationToken)
                       ?? throw AdminApiException.NotFound("This organization has no subscription for that product.");
        if (!string.IsNullOrEmpty(existing.StripeSubscriptionId))
            throw AdminApiException.Conflict("This subscription is managed by Stripe. Cancel it in Stripe instead.");

        await _licenses.DeleteProductSubscriptionAsync(orgId, productKey, cancellationToken);
        // Removing the product removes its members too: each product keeps its own team.
        var membersRemoved = await _productMembers.RemoveAllForProductAsync(orgId, productKey, cancellationToken);
        await _audit.LogAsync("subscription.deleted", orgId, "subscription", existing.Id,
            new { productKey, existing.PlanId, existing.Status, existing.CurrentPeriodStart, existing.CurrentPeriodEnd, membersRemoved }, cancellationToken);
        return await GetAsync(orgId, cancellationToken);
    }

    public async Task<OrganizationDetailDto> SetOverrideAsync(Guid orgId, string featureKey, SetOverrideRequest request, CancellationToken cancellationToken = default)
    {
        _ = await _organizations.GetByIdAsync(orgId, cancellationToken) ?? throw AdminApiException.NotFound("Organization not found.");
        _ = await _catalog.GetFeatureAsync(featureKey, cancellationToken) ?? throw AdminApiException.NotFound("Feature not found.");
        if (FeatureValue.IsLicenseKey(featureKey))
            throw AdminApiException.BadRequest("The product license comes from its subscription: assign or cancel the subscription instead.");
        if (!FeatureValue.TryNormalize(request.ValueJson, out var json))
            throw AdminApiException.BadRequest("Value must be valid JSON, e.g. {\"enabled\":true} or {\"limit\":10}.");
        // Same rules as /v1/admin/billing: the value must fit the feature type (boolean or limit), be whole and non-negative (-1 = unlimited).
        var billingFeature = await _billingCatalog.GetFeatureAsync(featureKey, cancellationToken);
        if (billingFeature is not null)
        {
            var typeError = NexaApi.Billing.Domain.EntitlementValue.Validate(billingFeature.ValueType ?? NexaApi.Billing.Domain.FeatureValueType.Boolean,
                NexaApi.Billing.Domain.EntitlementValue.Parse(json));
            if (typeError is not null) throw AdminApiException.BadRequest(typeError);
        }

        var before = (await _licenses.ListOverridesAsync(orgId, cancellationToken)).FirstOrDefault(o => o.FeatureKey == featureKey);
        await _licenses.UpsertOverrideAsync(orgId, featureKey, json, cancellationToken);
        await _audit.LogAsync("override.set", orgId, "feature_override", null,
            new { featureKey, before = before?.ValueJson, after = json }, cancellationToken);
        return await GetAsync(orgId, cancellationToken);
    }

    public async Task<OrganizationDetailDto> DeleteOverrideAsync(Guid orgId, string featureKey, CancellationToken cancellationToken = default)
    {
        var before = (await _licenses.ListOverridesAsync(orgId, cancellationToken)).FirstOrDefault(o => o.FeatureKey == featureKey)
                     ?? throw AdminApiException.NotFound("Override not found.");
        await _licenses.DeleteOverrideAsync(orgId, featureKey, cancellationToken);
        await _audit.LogAsync("override.removed", orgId, "feature_override", null, new { featureKey, before = before.ValueJson }, cancellationToken);
        return await GetAsync(orgId, cancellationToken);
    }

    private static string? BlockedReason(OrganizationDeletionImpact impact) =>
        impact.ActiveStripeSubscriptionId is null
            ? null
            : $"The organization has a Stripe subscription that is still billing ({impact.ActiveStripeSubscriptionId}). Cancel it in Stripe first.";

    private static OrganizationDeletionPreviewDto ToPreview(Guid id, string name, OrganizationDeletionImpact i) =>
        new(id, name, i.Memberships, i.PendingInvites, i.FeatureOverrides, i.Subscriptions, i.AuditEntries,
            i.UsersDeleted, i.UsersKept, BlockedReason(i));

    public async Task<OrganizationDeletionPreviewDto> GetDeletionPreviewAsync(Guid orgId, CancellationToken cancellationToken = default)
    {
        var org = await _organizations.GetByIdAsync(orgId, cancellationToken) ?? throw AdminApiException.NotFound("Organization not found.");
        return ToPreview(org.Id, org.Name, await _organizations.GetDeletionImpactAsync(orgId, cancellationToken));
    }

    public async Task DeleteAsync(Guid orgId, DeleteOrganizationRequest request, CancellationToken cancellationToken = default)
    {
        var org = await _organizations.GetByIdAsync(orgId, cancellationToken) ?? throw AdminApiException.NotFound("Organization not found.");
        if (!string.Equals(request.ConfirmName?.Trim(), org.Name.Trim(), StringComparison.Ordinal))
            throw AdminApiException.BadRequest("The confirmation does not match the organization name.");

        var blocked = BlockedReason(await _organizations.GetDeletionImpactAsync(orgId, cancellationToken));
        if (blocked is not null) throw AdminApiException.Conflict(blocked);

        var impact = await _organizations.DeleteAsync(orgId, cancellationToken);

        // The org's own audit rows are gone (FK cascade), so this entry is stored without org_id.
        await _audit.LogAsync("organization.deleted", null, "organization", orgId, new
        {
            org.Name,
            org.Slug,
            impact.Memberships,
            impact.PendingInvites,
            impact.FeatureOverrides,
            impact.Subscriptions,
            impact.AuditEntries,
            impact.UsersDeleted,
            impact.UsersKept
        }, cancellationToken);
    }

    public async Task<OrganizationDetailDto> AddMemberAsync(Guid orgId, AddMemberRequest request, CancellationToken cancellationToken = default)
    {
        _ = await _organizations.GetByIdAsync(orgId, cancellationToken) ?? throw AdminApiException.NotFound("Organization not found.");
        var email = Validation.NormalizeEmail(request.Email) ?? throw AdminApiException.BadRequest("A valid email is required.");
        if (!Validation.OneOf(request.Role, Validation.MembershipRoles))
            throw AdminApiException.BadRequest("Role must be owner, admin or member.");
        if (request.FullName is { Length: > 200 })
            throw AdminApiException.BadRequest("Full name is too long (max 200 characters).");

        string? passwordHash = null;
        if (!string.IsNullOrEmpty(request.Password))
        {
            var policyError = Validation.PasswordPolicyError(request.Password);
            if (policyError is not null) throw AdminApiException.BadRequest(policyError);
            passwordHash = Validation.HashUserPassword(request.Password);
        }

        var result = await _organizations.AddMemberAsync(orgId, email, request.FullName, request.Role, passwordHash, cancellationToken);
        if (result.AlreadyActive)
            throw AdminApiException.Conflict("This user is already an active member of the organization.");

        await _audit.LogAsync("membership.added", orgId, "membership", result.MembershipId, new
        {
            email,
            request.Role,
            result.UserCreated,
            result.Reactivated,
            passwordSet = result.UserCreated && passwordHash is not null,
            // An existing Nexa user keeps their own password: it is never changed from here.
            passwordIgnored = !result.UserCreated && passwordHash is not null
        }, cancellationToken);
        return await GetAsync(orgId, cancellationToken);
    }

    public async Task<OrganizationDetailDto> AddProductMemberAsync(Guid orgId, string productKey, AddProductMemberRequest request, CancellationToken cancellationToken = default)
    {
        _ = await _organizations.GetByIdAsync(orgId, cancellationToken) ?? throw AdminApiException.NotFound("Organization not found.");
        productKey = productKey.Trim().ToLowerInvariant();
        if (await _licenses.GetProductSubscriptionAsync(orgId, productKey, cancellationToken) is null)
            throw AdminApiException.Conflict("Subscribe the organization to this product before adding members to it.");
        var email = Validation.NormalizeEmail(request.Email) ?? throw AdminApiException.BadRequest("A valid email is required.");
        if (!Validation.OneOf(request.Role, Validation.ProductMemberRoles))
            throw AdminApiException.BadRequest("Role must be admin or member.");
        if (request.FullName is { Length: > 200 })
            throw AdminApiException.BadRequest("Full name is too long (max 200 characters).");

        string? passwordHash = null;
        if (!string.IsNullOrEmpty(request.Password))
        {
            var policyError = Validation.PasswordPolicyError(request.Password);
            if (policyError is not null) throw AdminApiException.BadRequest(policyError);
            passwordHash = Validation.HashUserPassword(request.Password);
        }

        // The Nexa identity must belong to the org (org_memberships) to sign in; add it as a plain member if needed.
        var org = await _organizations.AddMemberAsync(orgId, email, request.FullName, "member", passwordHash, cancellationToken);
        if (await _productMembers.ExistsAsync(orgId, org.UserId, productKey, cancellationToken))
            throw AdminApiException.Conflict("This user already has access to this product.");

        await _productMembers.AddAsync(orgId, org.UserId, productKey, request.Role, cancellationToken);
        await _audit.LogAsync("product_member.added", orgId, "product_member", org.UserId, new
        {
            productKey,
            email,
            request.Role,
            joinedOrganization = !org.AlreadyActive,
            org.UserCreated,
            passwordSet = org.UserCreated && passwordHash is not null
        }, cancellationToken);
        return await GetAsync(orgId, cancellationToken);
    }

    public async Task<OrganizationDetailDto> UpdateProductMemberAsync(Guid orgId, string productKey, Guid userId, UpdateProductMemberRequest request, CancellationToken cancellationToken = default)
    {
        productKey = productKey.Trim().ToLowerInvariant();
        if (!Validation.OneOf(request.Role, Validation.ProductMemberRoles))
            throw AdminApiException.BadRequest("Role must be admin or member.");
        var before = (await _productMembers.ListAsync(orgId, cancellationToken))
                     .FirstOrDefault(m => m.UserId == userId && m.ProductKey == productKey)
                     ?? throw AdminApiException.NotFound("This user has no access to this product.");

        await _productMembers.UpdateRoleAsync(orgId, userId, productKey, request.Role, cancellationToken);
        await _audit.LogAsync("product_member.updated", orgId, "product_member", userId,
            new { productKey, before.Email, before = before.Role, after = request.Role }, cancellationToken);
        return await GetAsync(orgId, cancellationToken);
    }

    public async Task<OrganizationDetailDto> RemoveProductMemberAsync(Guid orgId, string productKey, Guid userId, CancellationToken cancellationToken = default)
    {
        productKey = productKey.Trim().ToLowerInvariant();
        var before = (await _productMembers.ListAsync(orgId, cancellationToken))
                     .FirstOrDefault(m => m.UserId == userId && m.ProductKey == productKey)
                     ?? throw AdminApiException.NotFound("This user has no access to this product.");

        await _productMembers.RemoveAsync(orgId, userId, productKey, cancellationToken);
        await _audit.LogAsync("product_member.removed", orgId, "product_member", userId,
            new { productKey, before.Email, before.Role }, cancellationToken);
        return await GetAsync(orgId, cancellationToken);
    }

    public async Task<OrganizationDetailDto> RemoveMemberAsync(Guid orgId, Guid membershipId, CancellationToken cancellationToken = default) =>
        await UpdateMembershipAsync(orgId, membershipId, new UpdateMembershipRequest(null, "removed"), cancellationToken);

    public async Task<OrganizationDetailDto> UpdateMembershipAsync(Guid orgId, Guid membershipId, UpdateMembershipRequest request, CancellationToken cancellationToken = default)
    {
        var member = await _organizations.GetMembershipAsync(orgId, membershipId, cancellationToken)
                     ?? throw AdminApiException.NotFound("Membership not found.");
        if (request.Role is not null && !Validation.OneOf(request.Role, Validation.MembershipRoles))
            throw AdminApiException.BadRequest("Role must be owner, admin or member.");
        if (request.Status is not null && !Validation.OneOf(request.Status, Validation.MembershipStatuses))
            throw AdminApiException.BadRequest("Status must be active, invited or removed.");

        var losesOwner = member is { Role: "owner", Status: "active" } &&
                         ((request.Role is not null && request.Role != "owner") || (request.Status is not null && request.Status != "active"));
        if (losesOwner && await _organizations.CountActiveOwnersAsync(orgId, cancellationToken) <= 1)
            throw AdminApiException.Conflict("An organization must keep at least one active owner.");

        await _organizations.UpdateMembershipAsync(membershipId, request.Role, request.Status, cancellationToken);
        // Leaving the organization also removes the user from every product of the organization.
        if (request.Status == "removed")
            await _productMembers.RemoveAllForUserAsync(orgId, member.UserId, cancellationToken);
        await _audit.LogAsync("membership.updated", orgId, "membership", membershipId, new
        {
            member.Email,
            before = new { member.Role, member.Status },
            after = new { request.Role, request.Status }
        }, cancellationToken);
        return await GetAsync(orgId, cancellationToken);
    }

    private static OrganizationSummaryDto ToSummary(OrganizationListRow r, ResolvedLicense resolved, IEnumerable<Options.ProductDefinition> products) =>
        new(r.Id, r.Name, r.Slug, r.Status, r.Timezone, r.CreatedAt, r.MemberCount, r.OwnerEmail,
            LicenseMapping.ToProductLicenses(resolved, products));
}
