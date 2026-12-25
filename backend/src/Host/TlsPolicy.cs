using System.Net.Security;
using Microsoft.AspNetCore.Server.Kestrel.Https;

namespace ApiKeyManagement.Api;

/// <summary>
/// Cipher suites for the HTTPS the API serves itself: forward secrecy and authenticated encryption only.
/// The defaults of .NET on OpenSSL still offer CBC suites on TLS 1.2.
/// </summary>
public static class TlsPolicy
{
    public static IReadOnlyList<TlsCipherSuite> CipherSuites { get; } =
    [
        // 清單同時決定 TLS 1.3 可用的套件，漏列會連不上。
        TlsCipherSuite.TLS_AES_256_GCM_SHA384,
        TlsCipherSuite.TLS_CHACHA20_POLY1305_SHA256,
        TlsCipherSuite.TLS_AES_128_GCM_SHA256,
        TlsCipherSuite.TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384,
        TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384,
        TlsCipherSuite.TLS_ECDHE_ECDSA_WITH_CHACHA20_POLY1305_SHA256,
        TlsCipherSuite.TLS_ECDHE_RSA_WITH_CHACHA20_POLY1305_SHA256,
        TlsCipherSuite.TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256,
        TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256,
    ];

    public static void Apply(HttpsConnectionAdapterOptions https)
    {
        // 只有 Linux（OpenSSL）能指定套件；其他平台沿用系統設定，不能因此啟動失敗。
        if (!OperatingSystem.IsLinux())
            return;

        var policy = new CipherSuitesPolicy(CipherSuites);
        https.OnAuthenticate = (_, tls) => tls.CipherSuitesPolicy = policy;
    }
}
