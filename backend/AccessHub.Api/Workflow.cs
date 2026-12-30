using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AccessHub.Api;

public sealed record CreateRequest(Guid ClientRequestId, int ApplicationId,
    AccessEnvironment? Environment, AccessLevel? AccessLevel, string? Justification);
public sealed record Decision(int Version, string? Reason);
public sealed record AuditView(string Action, string Actor, RequestStatus? FromStatus,
    RequestStatus ToStatus, string? Reason, DateTime OccurredAt);
public sealed record RequestView(Guid Id, Guid ClientRequestId, string Requester, int ApplicationId,
    string Application, string Manager, string Owner, AccessEnvironment Environment, AccessLevel AccessLevel,
    string Justification, RequestStatus Status, string PolicyVersion, int Version, bool IsHighRisk,
    DateTime CreatedAt, IReadOnlyList<AuditView> Events);

public sealed class HubError(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed class Workflow(HubDbContext db, ILogger<Workflow> log)
{
    public async Task<(RequestView Request, bool Created)> Create(HubUser actor, CreateRequest input, CancellationToken ct)
    {
        if (input.ClientRequestId == Guid.Empty || input.ApplicationId <= 0 ||
            input.Environment is null || !Enum.IsDefined(input.Environment.Value) ||
            input.AccessLevel is null || !Enum.IsDefined(input.AccessLevel.Value) ||
            string.IsNullOrWhiteSpace(input.Justification) || input.Justification.Trim().Length > 2000)
            throw new HubError(400, "A client ID, application, environment, access level and justification (up to 2000 characters) are required.");

        var justification = input.Justification.Trim();
        var existing = await db.Requests.AsNoTracking().SingleOrDefaultAsync(x => x.ClientRequestId == input.ClientRequestId, ct);
        if (existing is not null) return (await Replay(existing, actor, input, justification, ct), false);
        if (actor.ManagerId is null) throw new HubError(400, "A requester must have an assigned manager.");
        var ownerId = await db.Applications.Where(x => x.Id == input.ApplicationId).Select(x => (int?)x.OwnerId).SingleOrDefaultAsync(ct);
        if (ownerId is null)
            throw new HubError(400, "The selected application does not exist.");
        if (ownerId == actor.Id && (input.Environment == AccessEnvironment.Production || input.AccessLevel == AccessLevel.Admin))
            throw new HubError(400, "This request would require your own owner approval. Select an application with a different owner.");

        var now = DateTime.UtcNow;
        var request = new AccessRequest
        {
            Id = Guid.NewGuid(), ClientRequestId = input.ClientRequestId, RequesterId = actor.Id,
            ApplicationId = input.ApplicationId, Environment = input.Environment.Value,
            AccessLevel = input.AccessLevel.Value, Justification = justification, CreatedAt = now,
            Events = [new AuditEvent { ActorId = actor.Id, Action = "Submitted", ToStatus = RequestStatus.PendingManager, OccurredAt = now }]
        };
        db.Requests.Add(request);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // The unique index arbitrates simultaneous submissions. Read the winner after rollback.
            db.ChangeTracker.Clear();
            existing = await db.Requests.AsNoTracking().SingleOrDefaultAsync(x => x.ClientRequestId == input.ClientRequestId, ct);
            if (existing is null) throw;
            return (await Replay(existing, actor, input, justification, ct), false);
        }
        log.LogInformation("Request {RequestId} submitted by user {UserId}", request.Id, actor.Id);
        return (await Get(actor, request.Id, ct), true);
    }

    private async Task<RequestView> Replay(AccessRequest existing, HubUser actor, CreateRequest input, string justification, CancellationToken ct)
    {
        if (existing.RequesterId != actor.Id || existing.ApplicationId != input.ApplicationId ||
            existing.Environment != input.Environment || existing.AccessLevel != input.AccessLevel || existing.Justification != justification)
            throw new HubError(409, "This client request ID has already been used for a different submission.");
        return await Get(actor, existing.Id, ct);
    }

    public async Task<RequestView> Get(HubUser actor, Guid id, CancellationToken ct)
    {
        var request = await db.Requests.AsNoTracking().Include(x => x.Events).SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new HubError(404, "Request not found.");
        var managerId = await db.Users.Where(x => x.Id == request.RequesterId).Select(x => x.ManagerId).SingleAsync(ct);
        var ownerId = await db.Applications.Where(x => x.Id == request.ApplicationId).Select(x => x.OwnerId).SingleAsync(ct);
        if (!actor.IsAuditor && actor.Id != request.RequesterId && actor.Id != managerId && actor.Id != ownerId)
            throw new HubError(403, "You cannot view this request.");
        return (await Views([request], ct)).Single();
    }

    public async Task<IReadOnlyList<RequestView>> List(HubUser actor, string scope, CancellationToken ct)
    {
        var query = db.Requests.AsNoTracking().AsQueryable();
        query = scope switch
        {
            "mine" => query.Where(x => x.RequesterId == actor.Id),
            "inbox" => query.Where(x => x.RequesterId != actor.Id &&
                ((x.Status == RequestStatus.PendingManager && db.Users.Any(u => u.Id == x.RequesterId && u.ManagerId == actor.Id)) ||
                 (x.Status == RequestStatus.PendingOwner && db.Applications.Any(a => a.Id == x.ApplicationId && a.OwnerId == actor.Id)))),
            "all" when actor.IsAuditor => query,
            "all" => throw new HubError(403, "Only auditors can view all requests."),
            _ => throw new HubError(400, "Unknown request scope.")
        };
        return await Views(await query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).ToListAsync(ct), ct);
    }

    public async Task<RequestView> Decide(HubUser actor, Guid id, Decision input, bool approve, CancellationToken ct)
    {
        var request = await db.Requests.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new HubError(404, "Request not found.");
        var managerId = await db.Users.Where(x => x.Id == request.RequesterId).Select(x => x.ManagerId).SingleAsync(ct);
        var ownerId = await db.Applications.Where(x => x.Id == request.ApplicationId).Select(x => x.OwnerId).SingleAsync(ct);
        if (actor.Id == request.RequesterId || (actor.Id != managerId && actor.Id != ownerId))
            throw new HubError(403, "You are not an assigned approver for this request.");
        if (input.Version != request.Version || request.Status is RequestStatus.Approved or RequestStatus.Rejected)
            throw new HubError(409, "The request has changed or is already final. Refresh its details.");
        if ((request.Status == RequestStatus.PendingManager && actor.Id != managerId) ||
            (request.Status == RequestStatus.PendingOwner && actor.Id != ownerId))
            throw new HubError(403, "This approval stage is assigned to another user.");
        var reason = input.Reason?.Trim();
        if (!approve && (string.IsNullOrEmpty(reason) || reason.Length > 1000))
            throw new HubError(400, "A rejection reason of up to 1000 characters is required.");

        var from = request.Status;
        request.Status = !approve ? RequestStatus.Rejected :
            from == RequestStatus.PendingManager && request.IsHighRisk ? RequestStatus.PendingOwner : RequestStatus.Approved;
        request.Version++;
        db.AuditEvents.Add(new AuditEvent { RequestId = request.Id, ActorId = actor.Id,
            Action = approve ? "Approved" : "Rejected", FromStatus = from, ToStatus = request.Status,
            Reason = approve ? null : reason, OccurredAt = DateTime.UtcNow });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new HubError(409, "Another action changed this request. Refresh its details."); }
        log.LogInformation("Request {RequestId} transitioned to {Status} by user {UserId}", id, request.Status, actor.Id);
        return await Get(actor, id, ct);
    }

    private async Task<List<RequestView>> Views(List<AccessRequest> requests, CancellationToken ct)
    {
        if (requests.Count == 0) return [];
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        var apps = await db.Applications.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        return requests.Select(r => new RequestView(r.Id, r.ClientRequestId, users[r.RequesterId].Name,
            r.ApplicationId, apps[r.ApplicationId].Name, users[r.RequesterId].ManagerId is int m ? users[m].Name : "Unassigned",
            users[apps[r.ApplicationId].OwnerId].Name, r.Environment, r.AccessLevel, r.Justification, r.Status,
            r.PolicyVersion, r.Version, r.IsHighRisk, r.CreatedAt,
            r.Events.OrderBy(e => e.OccurredAt).ThenBy(e => e.Id).Select(e => new AuditView(e.Action, users[e.ActorId].Name,
                e.FromStatus, e.ToStatus, e.Reason, e.OccurredAt)).ToList())).ToList();
    }
}
