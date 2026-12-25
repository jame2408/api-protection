using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using RequestSigning.Client;
using Xunit;

namespace RequestSigning.Tests;

public class ClientTests
{
    private static readonly JsonElement Profile = Vectors.Load("profile.json");
    private static readonly JsonElement Rfc = Vectors.Load("rfc9421.json");

    public static TheoryData<int> ProfileCases => Vectors.Indexes(Profile);

    public static TheoryData<int> RfcCases => Vectors.Indexes(Rfc);

    [Theory]
    [MemberData(nameof(ProfileCases))]
    public async Task SignatureBase_MatchesSharedVector(int index)
    {
        var vector = Profile.GetProperty("cases")[index];
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var handler = new RequestSigningHandler(
            Profile.GetProperty("keyId").GetString()!,
            key,
            new FixedClock(Profile.GetProperty("created").GetInt64()),
            () => Profile.GetProperty("nonce").GetString()!);
        using var request = new HttpRequestMessage(
            new HttpMethod(vector.GetProperty("method").GetString()!), vector.GetProperty("url").GetString());
        if (vector.TryGetProperty("body", out var body))
        {
            request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body.GetString()!));
            request.Content.Headers.TryAddWithoutValidation(
                "Content-Type", vector.GetProperty("contentType").GetString());
        }

        var signatureBase = await handler.SignAsync(request);

        var expected = string.Join('\n', vector.GetProperty("signatureBase").EnumerateArray().Select(l => l.GetString()));
        signatureBase.Should().Be(expected);
        var header = request.Headers.GetValues("Signature").Single();
        header.Should().StartWith("sig1=:").And.EndWith(":");
        var signature = Convert.FromBase64String(header["sig1=:".Length..^1]);
        signature.Should().HaveCount(64);
        SignatureProfile.Verify(key, expected, signature).Should().BeTrue();
        request.Headers.GetValues("Signature-Input").Single()
            .Should().Be("sig1=" + expected[(expected.LastIndexOf("\"@signature-params\": ", StringComparison.Ordinal) + 21)..]);
    }

    [Theory]
    [MemberData(nameof(RfcCases))]
    public void RfcVector_RebuildsBaseAndVerifies(int index)
    {
        var vector = Rfc.GetProperty("cases")[index];
        using var key = ECDsa.Create();
        key.ImportFromPem(Rfc.GetProperty("publicKey").GetString());

        var components = vector.GetProperty("components").EnumerateArray()
            .Select(c => (c[0].GetString()!, c[1].GetString()!));
        var signatureBase = SignatureProfile.BuildSignatureBase(
            components, vector.GetProperty("signatureParams").GetString()!);

        signatureBase.Should().Be(vector.GetProperty("signatureBase").GetString());
        var signature = Convert.FromBase64String(vector.GetProperty("signature").GetString()!);
        SignatureProfile.Verify(key, signatureBase, signature).Should().BeTrue();
        SignatureProfile.Verify(key, signatureBase + " ", signature).Should().BeFalse();
    }

    [Fact]
    public void DerivedComponents_MatchRfcTestRequest()
    {
        var components = SignatureProfile.DerivedComponents(
            HttpMethod.Post, new Uri("https://example.com/foo?param=Value&Pet=dog"));

        components.Should().Equal(
            ("@method", "POST"),
            ("@authority", "example.com"),
            ("@path", "/foo"),
            ("@query", "?param=Value&Pet=dog"));
    }

    [Theory]
    [InlineData("https://ignored.invalid/x", "API.Example.com:443", "api.example.com")]
    [InlineData("http://ignored.invalid/x", "api.example.com:443", "api.example.com:443")]
    [InlineData("http://[::1]:8080/x", null, "[::1]:8080")]
    public void Authority_FollowsHostHeaderAndScheme(string url, string? host, string expected)
    {
        SignatureProfile.DerivedComponents(HttpMethod.Get, new Uri(url), host)[1].Value.Should().Be(expected);
    }

    [Fact]
    public async Task ResigningSameRequest_UsesFreshNonceAndSingleHeaders()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var handler = new RequestSigningHandler("k", key);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.example.com/orders")
        {
            Content = new StringContent("{}"),
        };

        var first = await handler.SignAsync(request);
        var second = await handler.SignAsync(request);

        second.Should().NotBe(first);
        request.Headers.GetValues("Signature").Should().ContainSingle();
        request.Headers.GetValues("Signature-Input").Should().ContainSingle();
        request.Content.Headers.GetValues("Content-Digest").Should().ContainSingle();
    }

    [Fact]
    public void Handler_RejectsNonP256Key()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP384);

        var act = () => new RequestSigningHandler("k", key);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void SynchronousSend_IsRefusedInsteadOfGoingOutUnsigned()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var client = new HttpClient(new RequestSigningHandler("k", key) { InnerHandler = new HttpClientHandler() });
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.invalid/");

        var act = () => client.Send(request);

        act.Should().Throw<NotSupportedException>();
    }
}

internal sealed class FixedClock(long unixSeconds) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
}

internal static class Vectors
{
    public static JsonElement Load(string file) => JsonDocument.Parse(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors", file))).RootElement.Clone();

    public static TheoryData<int> Indexes(JsonElement vectors)
    {
        var data = new TheoryData<int>();
        for (var i = 0; i < vectors.GetProperty("cases").GetArrayLength(); i++)
        {
            data.Add(i);
        }

        return data;
    }
}
