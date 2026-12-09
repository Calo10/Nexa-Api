using NexaApi.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NexaApi.Admin.DTOs.Organizations;
using NexaApi.Admin.Exceptions;
using NexaApi.Admin.Services;

namespace NexaApi.Admin.Controllers;

[ApiController]
[ServiceFilter(typeof(AdminApiExceptionFilter))]
[Route("api/organizations")]
[Authorize(Policy = AdminConsoleAuth.Policy)]
public class AdminOrganizationsController : ControllerBase
{
    private readonly IOrganizationsService _organizationsService;
    private readonly Microsoft.AspNetCore.Authorization.IAuthorizationService _authorization;

    public AdminOrganizationsController(IOrganizationsService organizationsService, Microsoft.AspNetCore.Authorization.IAuthorizationService authorization)
    {
        _organizationsService = organizationsService;
        _authorization = authorization;
    }

    private async Task<bool> HoldsAsync(string policy) => (await _authorization.AuthorizeAsync(User, policy)).Succeeded;

    [Authorize(Policy = ConsolePolicies.OrganizationsRead)]
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(List<OrganizationSummaryDto>))]
    public async Task<IActionResult> List([FromQuery] string? search, [FromQuery] string? status, CancellationToken cancellationToken) =>
        Ok(await _organizationsService.ListAsync(search, status, cancellationToken));

    [Authorize(Policy = ConsolePolicies.OrganizationsManage)]
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status201Created, Type = typeof(OrganizationDetailDto))]
    public async Task<IActionResult> Create([FromBody] CreateOrganizationRequest request, CancellationToken cancellationToken)
    {
        var result = await _organizationsService.CreateAsync(request, cancellationToken);
        return Created($"/api/organizations/{result.Organization.Id}", result);
    }

    [Authorize(Policy = ConsolePolicies.OrganizationsRead)]
    [HttpGet("{orgId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(OrganizationDetailDto))]
    public async Task<IActionResult> Get(Guid orgId, CancellationToken cancellationToken) =>
        Ok(await _organizationsService.GetAsync(orgId, cancellationToken));

    [Authorize(Policy = ConsolePolicies.OrganizationsManage)]
    [HttpPatch("{orgId:guid}")]
    public async Task<IActionResult> Update(Guid orgId, [FromBody] UpdateOrganizationRequest request, CancellationToken cancellationToken)
    {
        // Editing ordinary data needs organizations.manage; changing the status (suspend / reactivate) additionally needs organizations.suspend.
        if (request.Status is not null && !await HoldsAsync(ConsolePolicies.OrganizationsSuspend)) return Forbid();
        return Ok(await _organizationsService.UpdateAsync(orgId, request, cancellationToken));
    }

    /// <summary>Creates or updates the org's subscription to one product (= its license for that product).</summary>
    [Authorize(Policy = ConsolePolicies.SubscriptionsAssign)]
    [HttpPut("{orgId:guid}/products/{productKey}/subscription")]
    public async Task<IActionResult> UpsertProductSubscription(Guid orgId, string productKey, [FromBody] UpsertSubscriptionRequest request, CancellationToken cancellationToken)
    {
        // subscriptions.assign alone may only assign approved commercial plans; subscriptions.manage (superadmin) may assign any plan.
        if (!await HoldsAsync(ConsolePolicies.SubscriptionsManage)) await _organizationsService.EnsureApprovedPlanAsync(request.PlanId, cancellationToken);
        return Ok(await _organizationsService.UpsertProductSubscriptionAsync(orgId, productKey, request, cancellationToken));
    }

    [Authorize(Policy = ConsolePolicies.SubscriptionsManage)]
    [HttpDelete("{orgId:guid}/products/{productKey}/subscription")]
    public async Task<IActionResult> DeleteProductSubscription(Guid orgId, string productKey, CancellationToken cancellationToken) =>
        Ok(await _organizationsService.DeleteProductSubscriptionAsync(orgId, productKey, cancellationToken));

    [Authorize(Policy = ConsolePolicies.OverridesManage)]
    [HttpPut("{orgId:guid}/overrides/{featureKey}")]
    public async Task<IActionResult> SetOverride(Guid orgId, string featureKey, [FromBody] SetOverrideRequest request, CancellationToken cancellationToken) =>
        Ok(await _organizationsService.SetOverrideAsync(orgId, featureKey, request, cancellationToken));

    [Authorize(Policy = ConsolePolicies.OverridesManage)]
    [HttpDelete("{orgId:guid}/overrides/{featureKey}")]
    public async Task<IActionResult> DeleteOverride(Guid orgId, string featureKey, CancellationToken cancellationToken) =>
        Ok(await _organizationsService.DeleteOverrideAsync(orgId, featureKey, cancellationToken));

    /// <summary>Members of one product of the org (dbo.product_members).</summary>
    [Authorize(Policy = ConsolePolicies.UsersManage)]
    [HttpPost("{orgId:guid}/products/{productKey}/members")]
    public async Task<IActionResult> AddProductMember(Guid orgId, string productKey, [FromBody] AddProductMemberRequest request, CancellationToken cancellationToken) =>
        Ok(await _organizationsService.AddProductMemberAsync(orgId, productKey, request, cancellationToken));

    [Authorize(Policy = ConsolePolicies.UsersManage)]
    [HttpPatch("{orgId:guid}/products/{productKey}/members/{userId:guid}")]
    public async Task<IActionResult> UpdateProductMember(Guid orgId, string productKey, Guid userId, [FromBody] UpdateProductMemberRequest request, CancellationToken cancellationToken) =>
        Ok(await _organizationsService.UpdateProductMemberAsync(orgId, productKey, userId, request, cancellationToken));

    [Authorize(Policy = ConsolePolicies.UsersManage)]
    [HttpDelete("{orgId:guid}/products/{productKey}/members/{userId:guid}")]
    public async Task<IActionResult> RemoveProductMember(Guid orgId, string productKey, Guid userId, CancellationToken cancellationToken) =>
        Ok(await _organizationsService.RemoveProductMemberAsync(orgId, productKey, userId, cancellationToken));

    [Authorize(Policy = ConsolePolicies.OrganizationsRead)]
    [HttpGet("{orgId:guid}/delete-preview")]
    public async Task<IActionResult> DeletePreview(Guid orgId, CancellationToken cancellationToken) =>
        Ok(await _organizationsService.GetDeletionPreviewAsync(orgId, cancellationToken));

    /// <summary>Permanently deletes the organization and its users that belong to no other organization.</summary>
    [Authorize(Policy = ConsolePolicies.SuperadminOnly)]
    [HttpDelete("{orgId:guid}")]
    public async Task<IActionResult> Delete(Guid orgId, [FromBody] DeleteOrganizationRequest request, CancellationToken cancellationToken)
    {
        await _organizationsService.DeleteAsync(orgId, request, cancellationToken);
        return NoContent();
    }

    [Authorize(Policy = ConsolePolicies.UsersManage)]
    [HttpPost("{orgId:guid}/members")]
    public async Task<IActionResult> AddMember(Guid orgId, [FromBody] AddMemberRequest request, CancellationToken cancellationToken) =>
        Ok(await _organizationsService.AddMemberAsync(orgId, request, cancellationToken));

    /// <summary>Removes the member (status = removed, same as Nexa-Api). The Nexa user itself is kept.</summary>
    [Authorize(Policy = ConsolePolicies.UsersManage)]
    [HttpDelete("{orgId:guid}/members/{membershipId:guid}")]
    public async Task<IActionResult> RemoveMember(Guid orgId, Guid membershipId, CancellationToken cancellationToken) =>
        Ok(await _organizationsService.RemoveMemberAsync(orgId, membershipId, cancellationToken));

    [Authorize(Policy = ConsolePolicies.UsersManage)]
    [HttpPatch("{orgId:guid}/members/{membershipId:guid}")]
    public async Task<IActionResult> UpdateMembership(Guid orgId, Guid membershipId, [FromBody] UpdateMembershipRequest request, CancellationToken cancellationToken) =>
        Ok(await _organizationsService.UpdateMembershipAsync(orgId, membershipId, request, cancellationToken));
}
