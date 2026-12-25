using ApiKeyManagement.Api.Middleware;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>What a replica remembers of the tokens it has refused is bounded.</summary>
public sealed class RefusedTokensTests
{
    private readonly ManualTimeProvider _clock = new();

    private DateTimeOffset Later => _clock.GetUtcNow().AddMinutes(10);

    [Fact]
    public void ARefusedToken_IsRemembered_HoweverItsSignatureIsSpelled()
    {
        var refused = new RefusedTokens(_clock, capacity: 10);

        refused.Remember("head.body.signature", "revoked", Later);

        refused.Find("head.body.other-spelling").Should().Be("revoked");
        refused.Find("head.another.signature").Should().BeNull();
    }

    [Fact]
    public void WhenFull_NothingMoreIsRemembered_UntilEntriesExpire()
    {
        var refused = new RefusedTokens(_clock, capacity: 2);
        refused.Remember("h.1.s", "revoked", Later);
        refused.Remember("h.2.s", "signed_out", Later.AddHours(1));

        refused.Remember("h.3.s", "revoked", Later);

        refused.Find("h.3.s").Should().BeNull();
        refused.Find("h.1.s").Should().Be("revoked");

        _clock.Advance(TimeSpan.FromMinutes(10));
        refused.Find("h.1.s").Should().BeNull("it has expired");
        refused.Remember("h.3.s", "revoked", Later);

        refused.Find("h.3.s").Should().Be("revoked");
        refused.Find("h.2.s").Should().Be("signed_out");
    }
}
