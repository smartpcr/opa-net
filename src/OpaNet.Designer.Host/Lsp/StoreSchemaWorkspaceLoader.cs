// -----------------------------------------------------------------------
// <copyright file="StoreSchemaWorkspaceLoader.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer.Lsp;

using OpaNet.Rego.Compiler.Types;
using OpaNet.Rego.LanguageServer.Analysis;

/// <summary>
/// The host's <see cref="IWorkspaceLoader"/>: gives each <c>/lsp</c> session the input schema of its workspace, read
/// from the <see cref="IWorkspaceStore"/> at <see cref="InputSchemaPath"/> (as <c>opa --schema</c> reads
/// <c>input.json</c>), so <c>rego/schemaTree</c>, completion and type checking see <c>input</c>'s fields. Modules are
/// not preloaded: a session still analyses only the documents the designer opens.
/// </summary>
/// <remarks>
/// A missing workspace, a malformed id or an invalid schema yields a workspace without schemas rather than failing the
/// <c>initialize</c> request, so a bad schema file never takes the editor down.
/// </remarks>
internal sealed class StoreSchemaWorkspaceLoader(IWorkspaceStore store, ILogger<StoreSchemaWorkspaceLoader> logger) : IWorkspaceLoader
{
    /// <summary>
    /// The workspace-relative path of the input schema: the same layout the CLI checks with
    /// <c>opanet check -s schema/</c> (e2e-scenarios.md E2E-P5-10), which maps <c>input.json</c> to <c>schema.input</c>.
    /// </summary>
    public const string InputSchemaPath = "schema/input.json";

    /// <inheritdoc/>
    public async ValueTask<WorkspaceContent> LoadAsync(string? workspaceId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(workspaceId))
        {
            return WorkspaceContent.Empty;
        }

        Designer.WorkspaceFile? file;
        try
        {
            file = await store.ReadAsync(workspaceId, InputSchemaPath, cancellationToken).ConfigureAwait(false);
        }
        catch (WorkspacePathException)
        {
            return WorkspaceContent.Empty;
        }

        if (file is null)
        {
            return WorkspaceContent.Empty;
        }

        try
        {
            var schemas = new SchemaSet();
            schemas.Add("schema", file.Content);
            return new WorkspaceContent([], [], schemas);
        }
        catch (SchemaException e)
        {
            logger.LogWarning("Ignoring the input schema of workspace {WorkspaceId}: {Reason}", workspaceId, e.Message);
            return WorkspaceContent.Empty;
        }
    }
}
