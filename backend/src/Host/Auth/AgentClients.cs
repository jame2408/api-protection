using System.Buffers;
using System.Buffers.Text;
using System.Security.Claims;
using System.Text.Json;
using ApiKeyManagement.Infrastructure;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ApiKeyManagement.Api.Auth;

/// <summary>
/// Tells an AI agent from a person's own tool by the OAuth client the token was issued to (ADR-062 §1).
/// <c>Jwt:HumanClients</c> turns it on; without it nothing here is looked at.
/// </summary>
public sealed class AgentClients
{
    private readonly HashSet<string> _agents;
    private readonly HashSet<string> _humans;

    private AgentClients(IEnumerable<string> agents, IEnumerable<string> humans)
    {
        _agents = new HashSet<string>(agents, StringComparer.Ordinal);
        _humans = new HashSet<string>(humans, StringComparer.Ordinal);
    }

    /// <returns>Null when no human client is configured.</returns>
    public static AgentClients? From(IConfiguration configuration)
    {
        // 開關看人用的清單：最後一個 AI 從清單移除後，它的權杖要是 401，不能變成本人。
        var humans = RequiredConfiguration.HumanClients(configuration);
        return humans.Count == 0 ? null : new AgentClients(RequiredConfiguration.AgentClients(configuration), humans);
    }

    /// <summary>Only this host says who is an agent: whatever a token claims about it is dropped.</summary>
    public static void RemoveClaimedMarks(ClaimsPrincipal principal)
    {
        foreach (var identity in principal.Identities)
        {
            // 一般的 ClaimsIdentity 比對名稱不分大小寫；不依賴用的是哪一種，各種寫法都拿掉。
            while (identity.FindFirst(IsAgentMark) is { } claim)
                identity.RemoveClaim(claim);
        }
    }

    private static bool IsAgentMark(Claim claim)
        => string.Equals(claim.Type, Actor.AgentClaim, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Marks the principal of an agent's token. Refuses a token whose client cannot be told, and a person's
    /// token from a client in neither list: counted as a person's, a new AI tool would get full permissions.
    /// </summary>
    public void Identify(TokenValidatedContext context)
    {
        if (!TryReadClient((JsonWebToken)context.SecurityToken, out var client))
        {
            context.Fail("The token does not name one client.");
            return;
        }

        if (client is not null && _agents.Contains(client))
            context.Principal!.Identities.First().AddClaim(new Claim(Actor.AgentClaim, client));
        else if (ControlPlaneAuthentication.IsAPersonsToken(context.Principal!)
                 && (client is null || !_humans.Contains(client)))
            context.Fail(new UnknownClientException());
    }

    // 讀原始 payload：轉成 claim 之後分不出「不是字串」與重複的欄位。
    private static bool TryReadClient(JsonWebToken token, out string? client)
    {
        var encoded = token.EncodedToken.AsSpan();
        var start = encoded.IndexOf('.') + 1;
        var payload = encoded[start..encoded.LastIndexOf('.')];
        var buffer = ArrayPool<byte>.Shared.Rent(Base64Url.GetMaxDecodedLength(payload.Length));
        try
        {
            var length = Base64Url.DecodeFromChars(payload, buffer);
            return TryReadClient(buffer.AsSpan(0, length), out client);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    /// <summary><c>client_id</c> (RFC 9068), else <c>azp</c> (OpenID Connect).</summary>
    private static bool TryReadClient(ReadOnlySpan<byte> payload, out string? client)
    {
        string? clientId = null, authorizedParty = null;
        client = null;
        var reader = new Utf8JsonReader(payload);
        reader.Read();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var isClientId = reader.ValueTextEquals("client_id"u8);
            var isAuthorizedParty = !isClientId && reader.ValueTextEquals("azp"u8);
            reader.Read();
            if (!isClientId && !isAuthorizedParty)
            {
                reader.Skip();
                continue;
            }

            if (reader.TokenType != JsonTokenType.String || (isClientId ? clientId : authorizedParty) is not null)
                return false;

            if (isClientId)
                clientId = reader.GetString();
            else
                authorizedParty = reader.GetString();
        }

        client = clientId ?? authorizedParty;
        return clientId is null || authorizedParty is null || clientId == authorizedParty;
    }
}

/// <summary>A properly signed token of a client in neither list: recorded apart from forged ones.</summary>
public sealed class UnknownClientException : SecurityTokenException
{
    public UnknownClientException()
        : base("The token was issued to a client this system does not know.")
    {
    }

    public UnknownClientException(string message)
        : base(message)
    {
    }

    public UnknownClientException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
