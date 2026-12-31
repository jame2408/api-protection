using System.Security.Cryptography;
using System.Text;
using ApiKeyManagement.KeyLifecycle.Signatures;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Signatures;

public class SignatureProfileTests
{
    private static readonly Guid KeyId = Guid.Parse("a1b2c3d4-e5f6-7890-abcd-ef1234567890");
    private const string Nonce = "abcdefghijklmnopqrstuv";
    private static readonly byte[] Body = "{\"a\":1}"u8.ToArray();

    [Theory]
    [InlineData(Rfc9421Vectors.B24SignatureInput, Rfc9421Vectors.B24Signature, Rfc9421Vectors.B24SignatureBase)]
    [InlineData(Rfc9421Vectors.B3SignatureInput, Rfc9421Vectors.B3Signature, Rfc9421Vectors.B3SignatureBase)]
    public void Rfc9421Vector_RebuildsTheSameBaseAndVerifies(string signatureInput, string signature, string expected)
    {
        // 範例的簽章基底由 RFC 原文而來；元件值取自同一段文字，序列化與驗章走正式程式碼。
        StructuredFields.TryParseDictionary(signatureInput, out var inputs).Should().BeTrue();
        StructuredFields.TryParseDictionary(signature, out var signatures).Should().BeTrue();
        var member = inputs.Single().Value;
        var values = expected.ReplaceLineEndings("\n").Split('\n')
            .Select(line => line.Split("\": ", 2))
            .ToDictionary(parts => parts[0][1..], parts => parts[1]);

        var signatureBase = SignatureBase.Build(
            [.. member.Items!.Select(i => ((string)i.Value, values[(string)i.Value]))], member.Parameters);

        signatureBase.Should().Be(expected.ReplaceLineEndings("\n"));
        SignaturePublicKey.TryParse(Rfc9421Vectors.PublicKeyPem, out var spki, out _).Should().BeTrue();
        var bytes = (byte[])signatures.Single().Value.Value!;
        SignaturePublicKey.Verify(spki, Encoding.ASCII.GetBytes(signatureBase), bytes).Should().BeTrue();
        SignaturePublicKey.Verify(spki, Encoding.ASCII.GetBytes(signatureBase + " "), bytes).Should().BeFalse();
    }

    private static List<(string Name, string Value)> Components(bool withBody = true)
    {
        List<(string, string)> components =
        [
            ("@method", "POST"), ("@authority", "api.example.com"), ("@path", "/orders"), ("@query", "?a=1"),
        ];
        if (withBody)
        {
            components.Add(("content-type", "application/json"));
            components.Add(("content-digest", TestSigner.ContentDigest(Body)));
        }

        return components;
    }

    private static SignedRequestFacts Facts(
        (string SignatureInput, string Signature) signed, bool withBody = true) => new(
        "POST", "api.example.com", "/orders", "?a=1",
        withBody ? "application/json" : null,
        withBody ? TestSigner.ContentDigest(Body) : null,
        SHA256.HashData(withBody ? Body : []),
        signed.SignatureInput, signed.Signature);

    private static string Params(string? extra = null) => TestSigner.Parameters(KeyId, 1000, Nonce) + extra;

    [Fact]
    public void AcceptsTheProfile()
    {
        using var signer = new TestSigner();
        var signed = signer.Sign(Components(), Params(";expires=1200;alg=\"ecdsa-p384-sha384\""));

        SignatureProfile.TryParse(Facts(signed), out var parsed).Should().BeTrue();

        parsed!.KeyId.Should().Be(KeyId);
        parsed.Nonce.Should().Be(Nonce);
        parsed.Created.Should().Be(1000);
        parsed.Expires.Should().Be(1200);
        parsed.CoversContentDigest.Should().BeTrue();
        SignaturePublicKey.TryParse(signer.PublicKeyPem, out var spki, out _).Should().BeTrue();
        SignaturePublicKey.Verify(spki, parsed.SignatureBase, parsed.Signature).Should().BeTrue();
    }

    [Fact]
    public void WithoutBody_ContentComponentsAreNotRequired()
    {
        using var signer = new TestSigner();
        var signed = signer.Sign(Components(withBody: false), Params());

        SignatureProfile.TryParse(Facts(signed, withBody: false), out var parsed).Should().BeTrue();
        parsed!.CoversContentDigest.Should().BeFalse();
    }

    [Fact]
    public void NormalisesWhatTheGatewayReports()
    {
        using var signer = new TestSigner();
        var signed = signer.Sign(
            [("@method", "GET"), ("@authority", "api.example.com"), ("@path", "/"), ("@query", "?")], Params());
        var facts = new SignedRequestFacts(
            "GET", "API.Example.COM:443", "", null, null, null, SHA256.HashData([]),
            signed.SignatureInput, signed.Signature);

        SignatureProfile.TryParse(facts, out var parsed).Should().BeTrue();
        SignaturePublicKey.TryParse(signer.PublicKeyPem, out var spki, out _).Should().BeTrue();
        SignaturePublicKey.Verify(spki, parsed!.SignatureBase, parsed.Signature).Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("?")]
    public void AbsentQueryIsASingleQuestionMark(string? query)
    {
        using var signer = new TestSigner();
        var signed = signer.Sign(
            [("@method", "GET"), ("@authority", "api.example.com"), ("@path", "/"), ("@query", "?")], Params());
        var facts = new SignedRequestFacts(
            "GET", "api.example.com", "/", query, null, null, SHA256.HashData([]),
            signed.SignatureInput, signed.Signature);

        SignatureProfile.TryParse(facts, out var parsed).Should().BeTrue();
        SignaturePublicKey.TryParse(signer.PublicKeyPem, out var spki, out _).Should().BeTrue();
        SignaturePublicKey.Verify(spki, parsed!.SignatureBase, parsed.Signature).Should().BeTrue();
    }

    [Fact]
    public void SignatureParamsLine_IsReserialised_NotCopied()
    {
        using var signer = new TestSigner();
        var signed = signer.Sign(Components(), Params());
        var loose = signed.SignatureInput
            .Replace("=(\"@method\" \"@authority\"", "=(   \"@method\"   \"@authority\"")
            .Replace("\"content-digest\")", "\"content-digest\"  )")
            .Replace(";created=1000", ";  created=0001000");
        loose.Should().NotBe(signed.SignatureInput);

        SignatureProfile.TryParse(Facts((loose, signed.Signature)), out var parsed).Should().BeTrue();

        SignaturePublicKey.TryParse(signer.PublicKeyPem, out var spki, out _).Should().BeTrue();
        SignaturePublicKey.Verify(spki, parsed!.SignatureBase, parsed.Signature).Should().BeTrue();
    }

    [Theory]
    [InlineData("content-type")]
    [InlineData("content-digest")]
    public void WithoutContent_ACoveredFieldMustStillBePresent(string component)
    {
        using var signer = new TestSigner();
        var signed = signer.Sign([.. Components(withBody: false), (component, "x")], Params());

        SignatureProfile.TryParse(Facts(signed, withBody: false), out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("API.example.com", "api.example.com")]
    [InlineData("api.example.com:443", "api.example.com")]
    [InlineData("api.example.com:80", "api.example.com:80")]
    [InlineData("api.example.com:", "api.example.com:")]
    [InlineData("api.example.com:8443", "api.example.com:8443")]
    [InlineData("api.example.com:4430", "api.example.com:4430")]
    [InlineData("[::1]:443", "[::1]")]
    [InlineData("", null)]
    [InlineData(":443", null)]
    [InlineData("user@api.example.com", null)]
    [InlineData("api.example.com/x", null)]
    [InlineData("api.example.com?x", null)]
    [InlineData("api example.com", null)]
    [InlineData("api.example.com\n", null)]
    public void NormalisesAuthority(string input, string? expected)
        => SignatureProfile.NormalizeAuthority(input).Should().Be(expected);

    [Theory]
    [InlineData("@method")]
    [InlineData("@authority")]
    [InlineData("@path")]
    [InlineData("@query")]
    [InlineData("content-type")]
    [InlineData("content-digest")]
    public void RejectsMissingRequiredComponent(string missing)
    {
        using var signer = new TestSigner();
        var signed = signer.Sign([.. Components().Where(c => c.Name != missing)], Params());

        SignatureProfile.TryParse(Facts(signed), out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("@target-uri")]
    [InlineData("@scheme")]
    [InlineData("@status")]
    [InlineData("host")]
    [InlineData("@method")]
    public void RejectsUnknownOrRepeatedComponent(string extra)
    {
        using var signer = new TestSigner();
        var signed = signer.Sign([.. Components(), (extra, "x")], Params());

        SignatureProfile.TryParse(Facts(signed), out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(";created=1000;keyid=\"{key}\";tag=\"apikeymgmt-v1\"")]
    [InlineData(";nonce=\"{nonce}\";keyid=\"{key}\";tag=\"apikeymgmt-v1\"")]
    [InlineData(";created=1000;nonce=\"{nonce}\";tag=\"apikeymgmt-v1\"")]
    [InlineData(";created=1000;nonce=\"{nonce}\";keyid=\"{key}\"")]
    [InlineData(";created=1000;nonce=\"{nonce}\";keyid=\"{key}\";tag=\"other\"")]
    [InlineData(";created=\"1000\";nonce=\"{nonce}\";keyid=\"{key}\";tag=\"apikeymgmt-v1\"")]
    [InlineData(";created=1000.5;nonce=\"{nonce}\";keyid=\"{key}\";tag=\"apikeymgmt-v1\"")]
    [InlineData(";created=-1;nonce=\"{nonce}\";keyid=\"{key}\";tag=\"apikeymgmt-v1\"")]
    [InlineData(";created=1000;nonce=\"abcdefghijklmnopqrstu\";keyid=\"{key}\";tag=\"apikeymgmt-v1\"")]
    [InlineData(";created=1000;nonce=\"abcdefghijklmnopqrst==\";keyid=\"{key}\";tag=\"apikeymgmt-v1\"")]
    [InlineData(";created=1000;nonce=\"{nonce}\";keyid=\"not-a-key\";tag=\"apikeymgmt-v1\"")]
    [InlineData(";created=1000;nonce=\"{nonce}\";keyid=\"{key}\";tag=\"apikeymgmt-v1\";alg=\"hmac-sha256\"")]
    [InlineData(";created=1000;nonce=\"{nonce}\";keyid=\"{key}\";tag=\"apikeymgmt-v1\";alg=\"ecdsa-p256-sha256\"")]
    [InlineData(";created=1000;nonce=\"{nonce}\";keyid=\"{key}\";tag=\"apikeymgmt-v1\";expires=\"1\"")]
    [InlineData(";created=1000;nonce=\"{nonce}\";keyid=\"{key}\";tag=\"apikeymgmt-v1\";extra=1")]
    public void RejectsBadParameters(string parameters)
    {
        using var signer = new TestSigner();
        var signed = signer.Sign(
            Components(), parameters.Replace("{key}", KeyId.ToString()).Replace("{nonce}", Nonce));

        SignatureProfile.TryParse(Facts(signed), out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(22, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void BoundsTheNonce(int length, bool accepted)
    {
        using var signer = new TestSigner();
        var signed = signer.Sign(Components(), TestSigner.Parameters(KeyId, 1000, new string('n', length)));

        SignatureProfile.TryParse(Facts(signed), out _).Should().Be(accepted);
    }

    [Fact]
    public void IgnoresSignaturesOfOtherApplications()
    {
        using var signer = new TestSigner();
        var ours = signer.Sign(Components(), Params());
        var theirs = signer.Sign([("@method", "POST")], ";created=1;tag=\"proxy\"", label: "other");
        var facts = Facts(($"{theirs.SignatureInput}, {ours.SignatureInput}", $"{theirs.Signature}, {ours.Signature}"));

        SignatureProfile.TryParse(facts, out var parsed).Should().BeTrue();
        parsed!.KeyId.Should().Be(KeyId);
    }

    [Fact]
    public void RejectsTwoSignaturesWithOurTag()
    {
        using var signer = new TestSigner();
        var first = signer.Sign(Components(), Params());
        var second = signer.Sign(Components(), Params(), label: "sig2");
        var facts = Facts(($"{first.SignatureInput}, {second.SignatureInput}", $"{first.Signature}, {second.Signature}"));

        SignatureProfile.TryParse(facts, out _).Should().BeFalse();
    }

    [Fact]
    public void RejectsDerAndWronglySizedSignatures()
    {
        using var signer = new TestSigner();
        var der = signer.Sign(Components(), Params(), format: DSASignatureFormat.Rfc3279DerSequence);
        var ok = signer.Sign(Components(), Params());
        var shortSignature = (ok.SignatureInput, $"sig1=:{Convert.ToBase64String(new byte[95])}:");
        var longSignature = (ok.SignatureInput, $"sig1=:{Convert.ToBase64String(new byte[97])}:");
        var p256Sized = (ok.SignatureInput, $"sig1=:{Convert.ToBase64String(new byte[64])}:");

        foreach (var signed in new[] { der, shortSignature, longSignature, p256Sized })
            SignatureProfile.TryParse(Facts(signed), out _).Should().BeFalse();
    }

    [Fact]
    public void RejectsInconsistentFields()
    {
        using var signer = new TestSigner();
        var good = Facts(signer.Sign(Components(), Params()));

        SignedRequestFacts[] bad =
        [
            good with { Signature = "sig2=:AAAA:" },
            good with { Signature = "sig1=\"text\"" },
            good with { SignatureInput = "sig1=\"@method\"" },
            good with { SignatureInput = "" },
            good with { Signature = "" },
            good with { Signature = good.Signature + new string(' ', StructuredFields.MaxLength) },
            good with { Method = "PO ST" },
            good with { Method = "" },
            good with { Path = "orders" },
            good with { Path = "/orders?x" },
            good with { Path = "/a\n\"@query\": ?" },
            good with { Query = "a=1" },
            good with { Query = "?a#b" },
            good with { Path = "/" + new string('a', 9000) },
            good with { ContentType = null },
            good with { ContentType = "application/json\n\"x\": y" },
            good with { ContentType = "é" },
            good with { ContentDigest = null },
        ];

        foreach (var facts in bad)
            SignatureProfile.TryParse(facts, out _).Should().BeFalse($"{facts}");
    }

    [Theory]
    [InlineData("sha-256=:{hash}:", true)]
    [InlineData("sha-512=:AAAA:, sha-256=:{hash}:", true)]
    [InlineData("sha-512=:AAAA:", false)]
    [InlineData("sha-256=\"{hash}\"", false)]
    [InlineData("sha-256=:AAAA:", false)]
    [InlineData("sha-256=:{hash}:, sha-256=:{hash}:", false)]
    [InlineData("garbage", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void MatchesContentDigest(string? header, bool expected)
    {
        var hash = SHA256.HashData(Body);

        SignatureProfile.MatchesContentDigest(header?.Replace("{hash}", Convert.ToBase64String(hash)), hash)
            .Should().Be(expected);
    }

    [Theory]
    [InlineData(1000, null, 1300, true)]
    [InlineData(1000, null, 1301, false)]
    [InlineData(1000, null, 940, true)]
    [InlineData(1000, null, 939, false)]
    [InlineData(1000, 1100L, 1100, true)]
    [InlineData(1000, 1100L, 1101, false)]
    // expires 只能縮短效期。
    [InlineData(1000, 9999L, 1301, false)]
    [InlineData(999_999_999_999_999, null, 1000, false)]
    public void BoundsTheAcceptanceWindow(long created, long? expires, long now, bool expected)
        => new ParsedSignature(KeyId, Nonce, created, expires, [], [], false).IsCurrent(now)
            .Should().Be(expected);

    /// <summary>
    /// An unusable decoy would fail at import, long before any curve arithmetic, and an unknown keyid would
    /// answer measurably faster than a known one. A signature made with its (discarded) private key proves it
    /// does the full work.
    /// </summary>
    [Fact]
    public void DecoyKey_IsAWorkingP384Key()
    {
        var signature = Convert.FromBase64String(Rfc9421Vectors.B24Signature.Split(':')[1]);

        SignaturePublicKey.Verify(
            SignaturePublicKey.Decoy, Encoding.ASCII.GetBytes(Rfc9421Vectors.B24SignatureBase), signature)
            .Should().BeTrue();
    }

    [Fact]
    public void Thumbprint_FollowsRfc7638()
    {
        SignaturePublicKey.TryParse(Rfc9421Vectors.PublicKeyPem, out _, out var thumbprint).Should().BeTrue();

        // RFC 7638 §3.2 的 EC 必要成員依字典序；x、y 是固定向量公鑰的 JWK。
        var jwk = """{"crv":"P-384","kty":"EC","x":"HOaxqUFw0GnngqvI_vz0wTznoa58zLpcQmfuNsOMn7tlLaq-F4NwjAYCZ7Khvd_k","y":"7B5C1BHXptAxdhuCETfJYPk6AspapwDpAh0LGtMfCCixr9F_Y95wWCvrsP1ikiDa"}""";
        var expected = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(jwk)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        thumbprint.Should().Be(expected);
        // Node 對同一把公鑰算出的值。
        thumbprint.Should().Be("RuV927DTuALe0cZDiXxPKnP2XDpsjzmoBz01Tlby41o");
    }

    [Fact]
    public void RejectsAnythingButOneP384PublicKey()
    {
        using var signer = new TestSigner();
        using var p256 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var rsa = RSA.Create(2048);
        var offCurve = Convert.FromBase64String(
            string.Concat(signer.PublicKeyPem.Split('\n').Where(l => !l.StartsWith("---", StringComparison.Ordinal))));
        offCurve[^1] ^= 1;

        string?[] bad =
        [
            null, "", "hello",
            signer.PrivateKeyPem,
            signer.PublicKeyPem + "\n" + signer.PrivateKeyPem,
            signer.PublicKeyPem + "\n" + signer.PublicKeyPem,
            signer.PublicKeyPem.Replace("PUBLIC KEY", "CERTIFICATE"),
            "x" + signer.PublicKeyPem,
            p256.ExportSubjectPublicKeyInfoPem(),
            rsa.ExportSubjectPublicKeyInfoPem(),
            new string(PemEncoding.Write("PUBLIC KEY", offCurve)),
            signer.PublicKeyPem + new string('\n', SignaturePublicKey.MaxPemLength),
        ];

        foreach (var pem in bad)
            SignaturePublicKey.TryParse(pem, out _, out _).Should().BeFalse(pem);
        SignaturePublicKey.TryParse("\n" + signer.PublicKeyPem + "\n", out _, out _).Should().BeTrue();
    }

    [Fact]
    public void NeverThrows_OnRandomFacts()
    {
        var random = new Random(9421);
        using var signer = new TestSigner();
        var signed = signer.Sign(Components(), Params());
        const string alphabet = "a1=,;:()\"\\?*-./ \n\u0000é@[]";

        string Mutate(string text)
        {
            var at = random.Next(text.Length);
            return text[..at] + alphabet[random.Next(alphabet.Length)] + text[(at + random.Next(0, 3) % (text.Length - at))..];
        }

        for (var i = 0; i < 5_000; i++)
        {
            var facts = Facts((Mutate(signed.SignatureInput), Mutate(signed.Signature)));
            facts = facts with { Authority = Mutate(facts.Authority), Path = Mutate(facts.Path!) };

            var act = () => SignatureProfile.TryParse(facts, out _);
            act.Should().NotThrow();
        }
    }
}
