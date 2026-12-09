using System.Text.Json;
using NexaApi.Admin.Data;
using NexaApi.Admin.DTOs.Audit;

namespace NexaApi.Admin.Services;

public class AuditService : IAuditService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IAuditRepository _repository;
    private readonly IAdminContext _admin;
    private readonly ILogger<AuditService> _logger;

    public AuditService(IAuditRepository repository, IAdminContext admin, ILogger<AuditService> logger)
    {
        _repository = repository;
        _admin = admin;
        _logger = logger;
    }

    public async Task LogAsync(string action, Guid? orgId, string? entityType, Guid? entityId, object? metadata, CancellationToken cancellationToken = default)
    {
        try
        {
            // actor_user_id references dbo.users (organization users), so platform admins are recorded in metadata.
            var payload = new Dictionary<string, object?>
            {
                ["source"] = "nexa-admin", ["adminId"] = _admin.AdminId, ["adminEmail"] = _admin.Email
            };
            if (metadata is not null) payload["data"] = metadata;

            await _repository.InsertAsync(orgId, null, $"admin.{action}", entityType, entityId,
                JsonSerializer.Serialize(payload, JsonOptions), _admin.Ip, _admin.UserAgent, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to write audit entry {Action}", action);
        }
    }

    public async Task<List<AuditEntryDto>> ListAsync(Guid? orgId, string? actionPrefix, int take, CancellationToken cancellationToken = default)
    {
        var rows = await _repository.ListAsync(orgId, actionPrefix, Math.Clamp(take, 1, 500), cancellationToken);
        return rows.Select(r => new AuditEntryDto(r.Id, r.OrgId, r.OrgName, r.ActorUserId, r.ActorEmail, r.Action,
            r.EntityType, r.EntityId, r.Metadata, r.Ip, r.CreatedAt)).ToList();
    }
}
