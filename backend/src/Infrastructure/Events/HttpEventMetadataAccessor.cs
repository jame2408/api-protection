using System.Net;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.AspNetCore.Http;

namespace ApiKeyManagement.Infrastructure.Events;

/// <summary>
/// Inside a request: claims and headers. Outside (background jobs, seeding): the system actor
/// with a fresh correlation id per save.
/// </summary>
public sealed class HttpEventMetadataAccessor(IHttpContextAccessor httpContextAccessor) : IEventMetadataAccessor
{
    /// <summary><see cref="HttpContext.Items"/> key the Host's correlation middleware writes.</summary>
    public const string CorrelationIdItemKey = "CorrelationId";

    // 用戶端可控的字串，落庫前截斷。
    private const int MaxHeaderLength = 512;

    public EventMetadata Current
    {
        get
        {
            var http = httpContextAccessor.HttpContext;
            if (http is null)
                return new EventMetadata(EventActor.System, Guid.NewGuid(), null, EventContext.None);

            var correlationId = http.Items[CorrelationIdItemKey] as Guid? ?? Guid.NewGuid();

            return new EventMetadata(ActorOf(http), correlationId, null, ContextOf(http));
        }
    }

    private static EventActor ActorOf(HttpContext http)
    {
        if (http.User.Identity?.IsAuthenticated != true)
            return EventActor.System;

        var actor = Actor.FromClaims(http.User);

        return new EventActor(actor.Type, actor.Id, actor.Name, actor.Agent);
    }

    private static EventContext ContextOf(HttpContext http)
    {
        // X-Forwarded-For 只由 Host 的可信代理設定處理（ADR-034 §3），這裡一律讀連線端位址。
        IPAddress? address = http.Connection.RemoteIpAddress;
        if (address is { IsIPv4MappedToIPv6: true })
            address = address.MapToIPv4();

        return new EventContext(
            address?.ToString(),
            Truncate(http.Request.Headers.UserAgent.ToString()),
            Truncate(http.Request.Headers["X-Request-Id"].ToString()) ?? http.TraceIdentifier);
    }

    private static string? Truncate(string value) =>
        value.Length == 0 ? null : value[..Math.Min(value.Length, MaxHeaderLength)];
}
