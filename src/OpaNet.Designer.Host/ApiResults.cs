// -----------------------------------------------------------------------
// <copyright file="ApiResults.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer;

/// <summary>Request-body limits and catalog error responses shared by the <c>/api/v1</c> endpoints (tech-spec 7.1).</summary>
internal static class ApiResults
{
    /// <summary>Malformed JSON, missing <c>query</c> or an invalid field.</summary>
    public const string InvalidRequestCode = "opanet_invalid_request";

    /// <summary>A request body over the configured limit (C-63).</summary>
    public const string BodyTooLargeCode = "opanet_body_too_large";

    /// <summary>A write or delete whose <c>If-Match</c> does not match the current etag.</summary>
    public const string ETagMismatchCode = "opanet_etag_mismatch";

    /// <summary>A V0 or unknown Rego version (C-2).</summary>
    public const string InvalidRegoVersionCode = "opanet_invalid_rego_version";

    /// <summary>A request naming a workspace that does not exist.</summary>
    public const string WorkspaceNotFoundCode = "opanet_workspace_not_found";

    /// <summary>Creates a catalog error response <c>{ code, message }</c>.</summary>
    /// <param name="status">The HTTP status.</param>
    /// <param name="code">The catalog code.</param>
    /// <param name="message">A human-readable explanation.</param>
    /// <returns>The result.</returns>
    public static IResult Error(int status, string code, string message) =>
        Results.Json(new ApiError(code, message), statusCode: status);

    /// <summary>The <c>413 opanet_body_too_large</c> response.</summary>
    /// <param name="limit">The limit in bytes.</param>
    /// <returns>The result.</returns>
    public static IResult BodyTooLarge(long limit) =>
        Error(StatusCodes.Status413PayloadTooLarge, BodyTooLargeCode, $"The request body exceeds {limit} bytes.");

    /// <summary>
    /// Reads the request body, refusing it once it exceeds <paramref name="limit"/> bytes. The declared
    /// <c>Content-Length</c> is checked first; a chunked or undeclared body is counted as it is read.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="limit">The maximum body size in bytes.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The body, or <see langword="null"/> when it is larger than <paramref name="limit"/>.</returns>
    public static async Task<byte[]?> ReadBodyAsync(HttpRequest request, long limit, CancellationToken cancellationToken)
    {
        if (request.ContentLength > limit)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>A catalog error body.</summary>
    /// <param name="Code">The catalog code.</param>
    /// <param name="Message">A human-readable explanation.</param>
    internal sealed record ApiError(string Code, string Message);
}
