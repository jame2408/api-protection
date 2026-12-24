using System.Net;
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
        => New(keyId, tenantId, [], RateLimitConfig.SystemDefault(), now);

    public static AccessPolicy CreateCopy(AccessPolicy source, Guid keyId, DateTimeOffset now)
        // record 複本：EF 不允許兩個 entity 共用同一個 complex value。
        => New(keyId, source.TenantId, [.. source.IpAllowlist], source.RateLimitConfig with { }, now);

    private static AccessPolicy New(
        Guid keyId, string tenantId, IReadOnlyList<string> ipAllowlist, RateLimitConfig rateLimit,
        DateTimeOffset now)
    {
        var policy = new AccessPolicy
        {
            Id = Guid.NewGuid(),
            KeyId = keyId,
            TenantId = tenantId,
            CreatedAt = now,
            IpAllowlist = ipAllowlist,
            RateLimitConfig = rateLimit,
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

    /// <summary>Full replacement. An unchanged config raises no event.</summary>
    public void UpdateRateLimit(RateLimitConfig config, DateTimeOffset now)
    {
        if (RateLimitConfig == config)
        {
            return;
        }

        var before = RateLimitConfig;
        RateLimitConfig = config;

        AddUpdatedEvent("rateLimitConfig", new(RateLimitConfig: before), new(RateLimitConfig: config), now);
    }

    /// <summary>
    /// An empty allowlist means unrestricted. Otherwise an unparseable source is rejected.
    /// </summary>
    public bool AllowsSourceIp(string? sourceIp)
    {
        if (IpAllowlist.Count == 0)
        {
            return true;
        }

        if (!IPAddress.TryParse(sourceIp, out var address))
        {
            return false;
        }

        // dual-stack 監聽下的 IPv4 來源會以 ::ffff:a.b.c.d 呈現。
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return IpAllowlist.Any(entry => CidrRange.Parse(entry) is { IsSuccess: true } range
            && range.Value.Contains(address));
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
