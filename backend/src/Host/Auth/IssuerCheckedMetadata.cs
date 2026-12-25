using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace ApiKeyManagement.Api.Auth;

/// <summary>
/// Refuses a discovery document that names another issuer than <c>Jwt:Authority</c> (RFC 8414 §3.3),
/// which the middleware does not check. A refused document counts as a failed fetch, so its keys are
/// never used: the host stays not ready, or keeps the keys it already had.
/// </summary>
internal sealed partial class IssuerCheckedMetadata(string authority, ILogger logger)
    : IConfigurationRetriever<OpenIdConnectConfiguration>
{
    private int _reported;

    public static void Use(IServiceCollection services, string authority)
        // 排在框架的 PostConfigure 之後：它建立的 Backchannel 與重新整理間隔照用。
        => services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .PostConfigure<ILoggerFactory>((options, loggers) =>
                options.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                    options.MetadataAddress,
                    new IssuerCheckedMetadata(authority, loggers.CreateLogger<IssuerCheckedMetadata>()),
                    new HttpDocumentRetriever(options.Backchannel) { RequireHttps = options.RequireHttpsMetadata })
                {
                    RefreshInterval = options.RefreshInterval,
                    AutomaticRefreshInterval = options.AutomaticRefreshInterval,
                });

    public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(
        string address, IDocumentRetriever retriever, CancellationToken cancel)
    {
        var metadata = await OpenIdConnectConfigurationRetriever.GetAsync(address, retriever, cancel);
        if (string.Equals(metadata.Issuer?.TrimEnd('/'), authority.TrimEnd('/'), StringComparison.Ordinal))
        {
            Interlocked.Exchange(ref _reported, 0);
            return metadata;
        }

        // 抓取會一直重試；同一個錯誤只記一次。
        if (Interlocked.Exchange(ref _reported, 1) == 0)
            LogIssuerMismatch(logger);

        throw new InvalidOperationException("The issuer in the metadata is not the configured authority.");
    }

    [LoggerMessage(LogLevel.Error,
        "The identity provider metadata names another issuer than \"Jwt:Authority\"; its signing keys are not used")]
    private static partial void LogIssuerMismatch(ILogger logger);
}
