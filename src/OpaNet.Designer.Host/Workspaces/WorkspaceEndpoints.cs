// -----------------------------------------------------------------------
// <copyright file="WorkspaceEndpoints.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer;

using System.Text;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

/// <summary>
/// The workspace endpoints of architecture.md 4.5 over <see cref="IWorkspaceStore"/>:
/// <c>GET /api/v1/workspaces</c>, <c>GET /api/v1/workspaces/{id}/files</c> and
/// <c>GET/PUT/DELETE /api/v1/workspaces/{id}/files/{*path}</c>. Reads and writes carry a strong <c>ETag</c>; writes and
/// deletes honour <c>If-Match</c> and answer <c>412 opanet_etag_mismatch</c> when it is stale. A path that escapes the
/// workspace is <c>400 opanet_invalid_path</c> (C-62); a write or delete of a directory, or under a segment that is a
/// file, is <c>409 opanet_path_conflict</c>.
/// The endpoints have no authentication (D11); <see cref="LocalRequestGuard"/> refuses a non-loopback <c>Host</c>
/// and a <c>PUT</c> or <c>DELETE</c> from a foreign <c>Origin</c> before they reach the store, so a DNS-rebinding page
/// cannot write or delete files under <c>Workspace:Root</c>.
/// </summary>
internal static class WorkspaceEndpoints
{
    /// <summary>
    /// Registers the workspace store: <see cref="FileSystemWorkspaceStore"/> on <c>Workspace:Root</c> when it is
    /// configured, otherwise an <see cref="InMemoryWorkspaceStore"/>. A store registered earlier (tests) wins.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The <paramref name="services"/>, for chaining.</returns>
    public static IServiceCollection AddWorkspaceStore(this IServiceCollection services)
    {
        services.TryAddSingleton<IWorkspaceStore>(sp =>
        {
            var root = sp.GetRequiredService<IConfiguration>()[FileSystemWorkspaceStore.RootConfigurationKey];
            if (!string.IsNullOrWhiteSpace(root))
            {
                return new FileSystemWorkspaceStore(root);
            }

            sp.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(WorkspaceEndpoints)).LogWarning(
                "{Key} is not configured; workspaces are kept in memory and lost when the host stops.",
                FileSystemWorkspaceStore.RootConfigurationKey);
            return new InMemoryWorkspaceStore();
        });
        return services;
    }

    /// <summary>Maps the workspace endpoints.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The route group.</returns>
    public static RouteGroupBuilder MapWorkspaceApi(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/workspaces");
        group.MapGet(string.Empty, ListWorkspacesAsync);
        group.MapGet("/{id}/files", ListFilesAsync);
        group.MapGet("/{id}/files/{*path}", ReadAsync);
        group.MapPut("/{id}/files/{*path}", WriteAsync);
        group.MapDelete("/{id}/files/{*path}", DeleteAsync);
        return group;
    }

    private static async Task<IResult> ListWorkspacesAsync(IWorkspaceStore store, CancellationToken cancellationToken)
    {
        var workspaces = await store.ListWorkspacesAsync(cancellationToken);
        return Results.Json(workspaces.Select(w => new { id = w.Id, name = w.Name }));
    }

    private static Task<IResult> ListFilesAsync(string id, IWorkspaceStore store, CancellationToken cancellationToken) =>
        Guard(async () =>
        {
            var files = await store.ListFilesAsync(Decode(id), cancellationToken);
            return Results.Json(files.Select(f => new { path = f.Path, etag = f.ETag }));
        });

    private static Task<IResult> ReadAsync(string id, string? path, HttpContext context, IWorkspaceStore store) =>
        Guard(async () =>
        {
            var file = await store.ReadAsync(Decode(id), Decode(path), context.RequestAborted);
            if (file is null)
            {
                return Results.NotFound();
            }

            context.Response.Headers.ETag = file.ETag;
            return Results.Text(file.Content, "text/plain", Encoding.UTF8);
        });

    private static Task<IResult> WriteAsync(string id, string? path, HttpContext context, IWorkspaceStore store, IOptions<DesignerOptions> options) =>
        Guard(async () =>
        {
            var workspaceId = Decode(id);
            var filePath = Decode(path);

            // Validate before reading the body so a bad path is refused whatever its size.
            WorkspacePaths.NormalizeWorkspaceId(workspaceId);
            var normalized = WorkspacePaths.NormalizeFilePath(filePath);
            var limit = options.Value.MaxRequestBodyBytes;
            var body = await ApiResults.ReadBodyAsync(context.Request, limit, context.RequestAborted);
            if (body is null)
            {
                return ApiResults.BodyTooLarge(limit);
            }

            var result = await store.WriteAsync(workspaceId, filePath, Encoding.UTF8.GetString(body), IfMatch(context), context.RequestAborted);
            if (result.Outcome == WriteOutcome.ETagMismatch)
            {
                return ETagMismatch(normalized);
            }

            context.Response.Headers.ETag = result.ETag;
            var status = result.Outcome == WriteOutcome.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK;
            return Results.Json(new { path = normalized, etag = result.ETag }, statusCode: status);
        });

    private static Task<IResult> DeleteAsync(string id, string? path, HttpContext context, IWorkspaceStore store) =>
        Guard(async () =>
        {
            var outcome = await store.DeleteAsync(Decode(id), Decode(path), IfMatch(context), context.RequestAborted);
            return outcome switch
            {
                null => Results.NotFound(),
                WriteOutcome.ETagMismatch => ETagMismatch(WorkspacePaths.NormalizeFilePath(Decode(path))),
                _ => Results.Json(new { path = WorkspacePaths.NormalizeFilePath(Decode(path)) }),
            };
        });

    private static async Task<IResult> Guard(Func<Task<IResult>> handler)
    {
        try
        {
            return await handler();
        }
        catch (ArgumentException ex)
        {
            // Every store method reports an id or path escaping the root, or through an unresolvable link, as
            // ArgumentException (tech-spec 7.0.5).
            return ApiResults.Error(StatusCodes.Status400BadRequest, WorkspacePathException.InvalidPathCode, ex.Message);
        }
        catch (WorkspacePathConflictException ex)
        {
            // A write or delete aimed at a directory, or under a segment that is a file.
            return ApiResults.Error(StatusCodes.Status409Conflict, WorkspacePathConflictException.PathConflictCode, ex.Message);
        }
    }

    private static IResult ETagMismatch(string path) =>
        ApiResults.Error(
            StatusCodes.Status412PreconditionFailed,
            ApiResults.ETagMismatchCode,
            $"'{path}' changed since it was read; reload it and retry.");

    private static string? IfMatch(HttpContext context)
    {
        var value = context.Request.Headers.IfMatch.ToString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    // Routing has already percent-decoded the value except for '/' (left as %2F); decode only that, so "..%2Fx" is
    // judged as the path "../x" while a literal '%' in a name (requested as %25) is not decoded a second time.
    private static string Decode(string? value) =>
        value is null ? string.Empty : value.Replace("%2F", "/", StringComparison.OrdinalIgnoreCase);
}
