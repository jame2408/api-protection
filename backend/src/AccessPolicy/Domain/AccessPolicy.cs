using ApiKeyManagement.AccessPolicy.Domain.Events;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.AccessPolicy.Domain;

public class AccessPolicy : AggregateRoot<Guid>
{
    public Guid KeyId { get; private set; }
    public string TenantId { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    public IReadOnlyList<string> IpAllowlist { get; private set; } = [];
    public RateLimitConfig RateLimitConfig { get; private set; } = null!;

    // EF Core
    private AccessPolicy() { }

    public static AccessPolicy CreateDefault(Guid keyId, string tenantId, DateTimeOffset now)
    {
        var policy = new AccessPolicy
        {
            Id = Guid.NewGuid(),
            KeyId = keyId,
            TenantId = tenantId,
            CreatedAt = now,
            RateLimitConfig = RateLimitConfig.SystemDefault(),
        };

        policy.AddDomainEvent(new PolicyCreated(
            EventId: Guid.NewGuid(),
            OccurredAt: now,
            PolicyId: policy.Id,
            KeyId: keyId,
            IpAllowlist: policy.IpAllowlist,
            RateLimitConfig: policy.RateLimitConfig));

        return policy;
    }

    /// <summary>Full replacement. An unchanged set raises no event.</summary>
    public void UpdateIpAllowlist(IReadOnlyList<CidrRange> ranges, DateTimeOffset now)
    {
        var entries = ranges.Select(range => range.Value).Distinct(StringComparer.Ordinal).ToList();
        if (IpAllowlist.ToHashSet(StringComparer.Ordinal).SetEquals(entries))
        {
            return;
        }

        var before = IpAllowlist;
        IpAllowlist = entries;

        AddUpdatedEvent("ipAllowlist", new(IpAllowlist: before), new(IpAllowlist: entries), now);
    }

    private void AddUpdatedEvent(string changedField, PolicyChanges before, PolicyChanges after, DateTimeOffset now)
        => AddDomainEvent(new PolicyUpdated(
            EventId: Guid.NewGuid(),
            OccurredAt: now,
            PolicyId: Id,
            KeyId: KeyId,
            ChangedFields: [changedField],
            Before: before,
            After: after));
}
