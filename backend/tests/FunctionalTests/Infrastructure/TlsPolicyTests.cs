using System.Net.Security;
using ApiKeyManagement.Api;
using AwesomeAssertions;
using Microsoft.AspNetCore.Server.Kestrel.Https;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>TLS 1.2 is limited to ECDHE with AEAD; the handshake itself is probed by deploy/k8s/verify-local.sh.</summary>
public class TlsPolicyTests
{
    [Fact]
    public void OnlyForwardSecretAeadSuitesAreOffered()
    {
        var names = TlsPolicy.CipherSuites.Select(suite => suite.ToString()).ToList();

        names.Should().Contain(nameof(TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256))
            .And.Contain(nameof(TlsCipherSuite.TLS_ECDHE_ECDSA_WITH_CHACHA20_POLY1305_SHA256))
            .And.Contain(nameof(TlsCipherSuite.TLS_AES_256_GCM_SHA384), "the policy covers TLS 1.3 too");
        names.Should().OnlyContain(name => name.Contains("_GCM_") || name.Contains("CHACHA20_POLY1305"));
        names.Where(name => name.Contains("_WITH_")).Should().OnlyContain(name => name.StartsWith("TLS_ECDHE_"));
    }

    [Fact]
    public void WhereThePlatformCannotRestrictSuites_StartingStillWorks()
    {
        var https = new HttpsConnectionAdapterOptions();
        var tls = new SslServerAuthenticationOptions();

        TlsPolicy.Apply(https);
        https.OnAuthenticate?.Invoke(null!, tls);

        (tls.CipherSuitesPolicy is not null).Should().Be(OperatingSystem.IsLinux());
    }
}
