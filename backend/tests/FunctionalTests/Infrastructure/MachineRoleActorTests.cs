using System.Security.Claims;
using ApiKeyManagement.SharedKernel.Domain;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

public class MachineRoleActorTests
{
    [Theory]
    [InlineData("KeyValidator", ActorType.System)]
    [InlineData("LeakReporter", ActorType.System)]
    [InlineData("KeyLocker", ActorType.System)]
    [InlineData("System", ActorType.System)]
    [InlineData("SecurityAdmin", ActorType.User)]
    [InlineData(null, ActorType.User)]
    public void AMachineRole_IsTheSystemActor(string? role, ActorType expected)
    {
        var claims = role is null ? [] : new[] { new Claim("role", role) };

        Actor.FromClaims(new ClaimsPrincipal(new ClaimsIdentity(claims))).Type.Should().Be(expected);
    }
}
