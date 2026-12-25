using ApiKeyManagement.Audit.Domain.Events;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.Domain;

/// <summary>A user an administrator signed out; the key is the token's <c>sub</c>.</summary>
public class UserSignOut : AggregateRoot<string>
{
    /// <summary>The audit tenant of platform-wide actions.</summary>
    private const string PlatformId = "platform";

    /// <summary>Tokens issued up to here, or shortly after, are refused.</summary>
    public DateTimeOffset RevokedBefore { get; private set; }

    private UserSignOut() { }

    public static UserSignOut Of(string subject) => new() { Id = subject };

    /// <summary>The time only moves forward, so that a replica with a slower clock cannot revive tokens.</summary>
    public void SignOut(string reason, DateTimeOffset now)
    {
        if (now > RevokedBefore)
            RevokedBefore = now.ToUniversalTime();

        AddDomainEvent(new UserSignedOut(Guid.NewGuid(), now, PlatformId, Id, RevokedBefore, reason));
    }
}
