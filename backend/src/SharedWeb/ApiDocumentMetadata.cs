using Microsoft.AspNetCore.Builder;

namespace ApiKeyManagement.SharedWeb;

/// <summary>The failure codes an endpoint's own logic can answer (ADR-060 §3).</summary>
public sealed record FailureCodesMetadata(IReadOnlyList<string> Codes);

/// <summary>Refusals an endpoint reports inside a 200 body instead of a failure status.</summary>
/// <param name="HttpStatusHints">Each error code and the status hint sent with it.</param>
public sealed record VerdictFailuresMetadata(Type BodyType, IReadOnlyDictionary<string, int> HttpStatusHints);

/// <summary>Members a failure response carries besides the problem details.</summary>
public sealed record FailureDetailsMetadata(string Code, Type BodyType);

/// <summary>A file the 200 response answers instead of its declared body.</summary>
public sealed record DownloadMetadata(Type JsonItemType, IReadOnlyList<string> OtherContentTypes);

public static class ApiDocumentMetadataExtensions
{
    /// <summary>
    /// Declares the failure codes of this endpoint; the HTTP status of each comes from
    /// <see cref="FailureStatusRegistry"/>. Errors every endpoint shares are added when the document
    /// is generated. An endpoint without failures of its own calls this without arguments.
    /// </summary>
    public static TBuilder ProducesFailures<TBuilder>(this TBuilder builder, params string[] codes)
        where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new FailureCodesMetadata(codes));

    /// <summary>
    /// Declares the extra members sent with <paramref name="code"/> — the <c>details</c> given to
    /// <see cref="ApiProblem.FromFailure"/>, as properties of <typeparamref name="TBody"/>.
    /// </summary>
    public static RouteHandlerBuilder ProducesFailureDetails<TBody>(this RouteHandlerBuilder builder, string code)
        => builder.WithMetadata(new FailureDetailsMetadata(code, typeof(TBody)));

    /// <summary>
    /// Declares that the 200 response can instead be a file: a JSON array of <typeparamref name="TItem"/>,
    /// or text of one of <paramref name="otherContentTypes"/>.
    /// </summary>
    public static RouteHandlerBuilder ProducesDownload<TItem>(
        this RouteHandlerBuilder builder, params string[] otherContentTypes)
        => builder.WithMetadata(new DownloadMetadata(typeof(TItem), otherContentTypes));

    /// <summary>Declares the second shape of the 200 response: a refusal with its status hint.</summary>
    public static TBuilder ProducesVerdicts<TBuilder>(
        this TBuilder builder, Type bodyType, IReadOnlyDictionary<string, int> httpStatusHints)
        where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new VerdictFailuresMetadata(bodyType, httpStatusHints));
}
