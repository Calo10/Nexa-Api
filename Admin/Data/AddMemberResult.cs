namespace NexaApi.Admin.Data;

public record AddMemberResult(Guid MembershipId, Guid UserId, bool UserCreated, bool Reactivated, bool AlreadyActive);
