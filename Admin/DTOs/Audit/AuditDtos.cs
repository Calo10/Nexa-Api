namespace NexaApi.Admin.DTOs.Audit;

public record AuditEntryDto(
    Guid Id,
    Guid? OrgId,
    string? OrgName,
    Guid? ActorUserId,
    string? ActorEmail,
    string Action,
    string? EntityType,
    Guid? EntityId,
    string Metadata,
    string? Ip,
    DateTimeOffset CreatedAt);
