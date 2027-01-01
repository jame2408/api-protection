using System.Text.Json;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using ApiKeyManagement.SharedKernel.Domain;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>The agent is an optional member of events (ADR-062 §4): without one, nothing changes on the wire.</summary>
public class AgentActorSerializationTests
{
    private static readonly JsonSerializerOptions Web = JsonSerializerOptions.Web;

    [Fact]
    public void WithoutAnAgent_NothingIsAddedToTheWire()
    {
        var actor = JsonSerializer.Serialize(new Actor(ActorType.User, "u", "n"), Web);
        var eventActor = JsonSerializer.Serialize(new EventActor(ActorType.User, "u", "n"), Web);

        actor.Should().Be("""{"type":0,"id":"u","name":"n"}""");
        eventActor.Should().Be(actor);
    }

    [Fact]
    public void AMessageFromBeforeTheMember_IsStillRead()
    {
        var read = JsonSerializer.Deserialize<EventActor>("""{"type":0,"id":"u","name":"n"}""", Web);

        read.Should().Be(new EventActor(ActorType.User, "u", "n"));
    }

    [Fact]
    public void TheAgent_SurvivesTheRoundTrip()
    {
        var actor = new EventActor(ActorType.User, "u", "n", "ai-assistant");

        var read = JsonSerializer.Deserialize<EventActor>(JsonSerializer.Serialize(actor, Web), Web);

        read.Should().Be(actor);
    }
}
