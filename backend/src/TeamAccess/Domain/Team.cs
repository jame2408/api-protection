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

    // EF Core
    private Team() { }

    public bool IsAdmin(string subject) => AdminSubjects.Contains(subject, StringComparer.Ordinal);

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
