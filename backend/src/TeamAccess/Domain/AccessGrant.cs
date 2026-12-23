using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain.Events;

namespace ApiKeyManagement.TeamAccess.Domain;

public enum AccessGrantStatus
{
    Requested,
    Active,
    Rejected,
    Revoked
}

/// <summary>A provider team's consent to a consumer team using its scopes (detailed-design §2).</summary>
public class AccessGrant : AggregateRoot<Guid>
{
    private const int MaxScopes = 100;

    public string TenantId { get; private set; } = string.Empty;
    public Guid ProviderTeamId { get; private set; }
    public Guid ConsumerTeamId { get; private set; }

    /// <summary>The consumer team's consumer; fixed because the two are 1:1.</summary>
    public string ConsumerId { get; private set; } = string.Empty;

    public IReadOnlyList<string> Scopes { get; private set; } = [];
    public IReadOnlyList<string>? PendingScopes { get; private set; }
    public AccessGrantStatus Status { get; private set; }
    public string Justification { get; private set; } = string.Empty;
    public string? DecisionReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    // EF Core
    private AccessGrant() { }

    public static Result<string[], Failure> RequireScopes(IReadOnlyList<string>? scopes)
    {
        if (scopes is not { Count: > 0 })
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.ValidationErrorScopesEmpty);
        if (scopes.Count > MaxScopes)
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.ValidationErrorScopesTooMany);

        return scopes.Distinct(StringComparer.Ordinal).ToArray();
    }

    /// <summary>INV-7: rejections and revocations carry a reason.</summary>
    public static Result<string, Failure> RequireReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.ValidationErrorReasonEmpty);
        if (InputLimits.IsTooLong(reason))
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.ValidationErrorReasonTooLong);

        return reason;
    }

    public static Result<string, Failure> RequireJustification(string? justification)
    {
        if (string.IsNullOrWhiteSpace(justification))
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.ValidationErrorJustificationEmpty);
        if (InputLimits.IsTooLong(justification))
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.ValidationErrorJustificationTooLong);

        return justification;
    }

    public Result<AccessGrant, Failure> Approve(Actor actor, DateTimeOffset now)
    {
        if (Status != AccessGrantStatus.Requested)
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.InvalidStateTransition);

        Status = AccessGrantStatus.Active;
        UpdatedAt = now;
        AddDomainEvent(new AccessApproved(Guid.NewGuid(), now, Id, TenantId, Scopes, actor));

        return this;
    }

    public Result<AccessGrant, Failure> Reject(string reason, Actor actor, DateTimeOffset now)
    {
        if (Status != AccessGrantStatus.Requested)
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.InvalidStateTransition);

        Status = AccessGrantStatus.Rejected;
        DecisionReason = reason;
        UpdatedAt = now;
        AddDomainEvent(new AccessRejected(Guid.NewGuid(), now, Id, TenantId, reason, actor));

        return this;
    }

    /// <summary><paramref name="scopes"/> is the whole new set, not a delta.</summary>
    public Result<AccessGrant, Failure> RequestAmendment(IReadOnlyList<string> scopes, DateTimeOffset now)
    {
        if (Status != AccessGrantStatus.Active || PendingScopes is not null)
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.InvalidStateTransition);
        if (scopes.Order(StringComparer.Ordinal).SequenceEqual(Scopes.Order(StringComparer.Ordinal)))
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.ValidationErrorScopesUnchanged);

        PendingScopes = scopes;
        UpdatedAt = now;
        AddDomainEvent(new AccessGrantAmendmentRequested(Guid.NewGuid(), now, Id, TenantId, Scopes, scopes));

        return this;
    }

    public Result<AccessGrant, Failure> ApproveAmendment(Actor actor, DateTimeOffset now)
    {
        if (Status != AccessGrantStatus.Active || PendingScopes is null)
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.InvalidStateTransition);

        var previous = Scopes;
        Scopes = PendingScopes;
        PendingScopes = null;
        UpdatedAt = now;
        AddDomainEvent(new AccessGrantAmended(Guid.NewGuid(), now, Id, TenantId, previous, Scopes, actor));

        return this;
    }

    public Result<AccessGrant, Failure> RejectAmendment(string reason, Actor actor, DateTimeOffset now)
    {
        if (Status != AccessGrantStatus.Active || PendingScopes is null)
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.InvalidStateTransition);

        var rejected = PendingScopes;
        PendingScopes = null;
        UpdatedAt = now;
        AddDomainEvent(new AccessGrantAmendmentRejected(Guid.NewGuid(), now, Id, TenantId, rejected, reason, actor));

        return this;
    }

    public Result<AccessGrant, Failure> Revoke(string reason, Actor actor, DateTimeOffset now)
    {
        if (Status != AccessGrantStatus.Active)
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.InvalidStateTransition);

        Status = AccessGrantStatus.Revoked;
        PendingScopes = null;
        DecisionReason = reason;
        UpdatedAt = now;
        AddDomainEvent(new AccessGrantRevoked(Guid.NewGuid(), now, Id, TenantId, reason, actor));

        return this;
    }

    public static AccessGrant Request(
        Team provider, Team consumer, IReadOnlyList<string> scopes, string justification, DateTimeOffset now)
    {
        var grant = new AccessGrant
        {
            Id = Guid.NewGuid(),
            TenantId = consumer.TenantId,
            ProviderTeamId = provider.Id,
            ConsumerTeamId = consumer.Id,
            ConsumerId = consumer.ConsumerId,
            Scopes = scopes,
            Status = AccessGrantStatus.Requested,
            Justification = justification,
            CreatedAt = now,
            UpdatedAt = now,
        };

        grant.AddDomainEvent(new AccessRequested(
            Guid.NewGuid(), now, grant.Id, grant.TenantId, provider.Id, consumer.Id, scopes, justification));

        return grant;
    }
}
