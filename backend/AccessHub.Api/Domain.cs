namespace AccessHub.Api;

public enum AccessEnvironment { NonProduction, Production }
public enum AccessLevel { Read, Admin }
public enum RequestStatus { PendingManager, PendingOwner, Approved, Rejected }

public sealed class HubUser
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
    public int? ManagerId { get; set; }
    public bool IsAuditor { get; set; }
}

public sealed class HubApplication
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int OwnerId { get; set; }
}

public sealed class AccessRequest
{
    public Guid Id { get; set; }
    public Guid ClientRequestId { get; set; }
    public int RequesterId { get; set; }
    public int ApplicationId { get; set; }
    public AccessEnvironment Environment { get; set; }
    public AccessLevel AccessLevel { get; set; }
    public string Justification { get; set; } = "";
    public RequestStatus Status { get; set; } = RequestStatus.PendingManager;
    public string PolicyVersion { get; set; } = "v1";
    public int Version { get; set; } = 1;
    public DateTime CreatedAt { get; set; }
    public bool IsHighRisk => Environment == AccessEnvironment.Production || AccessLevel == AccessLevel.Admin;
    public List<AuditEvent> Events { get; set; } = [];
}

public sealed class AuditEvent
{
    public long Id { get; set; }
    public Guid RequestId { get; set; }
    public int ActorId { get; set; }
    public string Action { get; set; } = "";
    public RequestStatus? FromStatus { get; set; }
    public RequestStatus ToStatus { get; set; }
    public string? Reason { get; set; }
    public DateTime OccurredAt { get; set; }
}
