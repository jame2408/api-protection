using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ApiKeyManagement.Infrastructure.Messaging;
using AwesomeAssertions;
using MassTransit;
using Microsoft.Extensions.Configuration;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>
/// What an <c>amqps</c> address guarantees. The library's own defaults encrypt on port 5671 only and accept
/// a certificate from anyone, so whoever can intercept the connection would get the broker's password.
/// </summary>
public sealed class BrokerTlsTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    [Theory]
    [InlineData("amqps")]
    [InlineData("rabbitmqs")]
    public async Task AnAmqpsAddress_IsEncryptedOnAnyPort(string scheme)
    {
        var firstByte = await WithBusAsync(scheme, async stream =>
        {
            var received = new byte[1];
            await stream.ReadExactlyAsync(received);

            return received[0];
        });

        firstByte.Should().Be(0x16, "a TLS handshake starts with this byte, a plain AMQP connection with 'A'");
    }

    [Fact]
    public async Task ACertificateFromAnUnknownIssuer_IsRefused_EvenWithTheRightName()
    {
        using var certificate = SelfSigned("localhost");

        var accepted = await WithBusAsync("amqps", async stream =>
        {
            await using var tls = new SslStream(stream);
            try
            {
                await tls.AuthenticateAsServerAsync(certificate);
                // 用戶端不信任憑證時會中斷；信任時接著送出 AMQP 標頭。
                return await tls.ReadAsync(new byte[1]) > 0;
            }
            catch (Exception ex) when (ex is AuthenticationException or IOException)
            {
                return false;
            }
        });

        accepted.Should().BeFalse();
    }

    /// <summary>Starts a bus against a listener and hands over the first connection it opens.</summary>
    private static async Task<T> WithBusAsync<T>(string scheme, Func<Stream, Task<T>> serve)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RabbitMq:Host"] = $"{scheme}://user:secret@localhost:{port}/",
            })
            .Build();
        var bus = Bus.Factory.CreateUsingRabbitMq(cfg => cfg.UseDomainEventTransport(configuration));
        using var stop = new CancellationTokenSource();
        var starting = bus.StartAsync(stop.Token);
        try
        {
            using var connection = await listener.AcceptTcpClientAsync().WaitAsync(Patience);

            return await serve(connection.GetStream()).WaitAsync(Patience);
        }
        finally
        {
            await stop.CancelAsync();
            await starting.ContinueWith(_ => { }, TaskScheduler.Default);
            await bus.StopAsync(TimeSpan.FromSeconds(5)).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    private static X509Certificate2 SelfSigned(string name)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(name);
        request.CertificateExtensions.Add(names.Build());
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        // macOS 的 SslStream 不收只在記憶體的金鑰。
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null);
    }
}
