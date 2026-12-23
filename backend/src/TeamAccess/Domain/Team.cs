using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain.Events;

namespace ApiKeyManagement.TeamAccess.Domain;

/// <summary>A team of a tenant: the other face of one consumer (detailed-design §1).</summary>
public class Team : AggregateRoot<Guid>
{
    public string TenantId { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string ConsumerId { get; private set; } = string.Empty;

    /// <summary>JWT <c>sub</c> values of the team's administrators.</summary>
    public IReadOnlyList<string> AdminSubjects { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    private const int MaxAdmins = 50;
    private const int MaxTextLength = 200;

    // EF Core
    private Team() { }

    /// <summary>INV-3: at least one administrator; duplicates collapse.</summary>
    public static Result<string[], Failure> RequireAdmins(IReadOnlyList<string>? subjects)
    {
        if (subjects is not { Count: > 0 })
            return FailureProvider.CreateFailure(TeamFailureCodes.ValidationErrorAdminsEmpty);
        if (subjects.Count > MaxAdmins)
            return FailureProvider.CreateFailure(TeamFailureCodes.ValidationErrorAdminsTooMany);
        if (subjects.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > MaxTextLength))
            return FailureProvider.CreateFailure(TeamFailureCodes.ValidationErrorAdminInvalid);

        return subjects.Distinct(StringComparer.Ordinal).ToArray();
    }

    public static Result<string, Failure> RequireName(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > MaxTextLength)
            return FailureProvider.CreateFailure(TeamFailureCodes.ValidationErrorNameInvalid);

        return trimmed;
    }

    public bool IsAdmin(string subject) => AdminSubjects.Contains(subject, StringComparer.Ordinal);

    public void ChangeAdmins(IReadOnlyList<string> adminSubjects, DateTimeOffset now)
    {
        var previous = AdminSubjects;
        AdminSubjects = adminSubjects;
        AddDomainEvent(new TeamAdminsChanged(Guid.NewGuid(), now, Id, TenantId, previous, adminSubjects));
    }

    public void RecordScopeRegistered(string scope, DateTimeOffset now)
        => AddDomainEvent(new TeamScopeRegistered(Guid.NewGuid(), now, Id, TenantId, scope));

    public void RecordScopeApproved(string scope, bool requiresSignature, DateTimeOffset now)
        => AddDomainEvent(new ScopeApproved(Guid.NewGuid(), now, Id, TenantId, scope, requiresSignature));

    public void RecordScopeRejected(string scope, string reason, DateTimeOffset now)
        => AddDomainEvent(new ScopeRejected(Guid.NewGuid(), now, Id, TenantId, scope, reason));

    public void RecordScopeOwnerChanged(string scope, Guid? previousOwner, Guid? newOwner, DateTimeOffset now)
        => AddDomainEvent(new ScopeOwnerChanged(
            Guid.NewGuid(), now, Id, TenantId, scope, previousOwner, newOwner));

    public static Team Register(
        string tenantId, string name, string consumerId, IReadOnlyList<string> adminSubjects, DateTimeOffset now)
    {
        var team = new Team
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = name,
            ConsumerId = consumerId,
            AdminSubjects = adminSubjects,
            CreatedAt = now,
        };

        team.AddDomainEvent(new TeamRegistered(
            Guid.NewGuid(), now, team.Id, tenantId, name, consumerId, adminSubjects));

        return team;
    }
}
