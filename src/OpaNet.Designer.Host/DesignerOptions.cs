// -----------------------------------------------------------------------
// <copyright file="DesignerOptions.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer;

/// <summary>
/// The <c>Designer</c> configuration section (architecture.md 4.5 limits, 6.2 kill switches, 6.3 sandbox). The kill
/// switches are read per request (<c>EvalEnabled</c>) or per <c>/lsp</c> session (<c>CanvasEnabled</c>), so a change in a
/// reloadable configuration source applies without a restart.
/// </summary>
public sealed class DesignerOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "Designer";

    /// <summary>
    /// Gets or sets a value indicating whether the block canvas is offered (default <see langword="true"/>). Advertised
    /// to each new <c>/lsp</c> session as <c>experimental.canvasEnabled</c> so the designer falls back to text-only.
    /// </summary>
    public bool CanvasEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether <c>/api/v1/eval</c> runs (default <see langword="true"/>); otherwise it returns <c>503 opanet_eval_disabled</c>.</summary>
    public bool EvalEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether <c>http.send</c>, <c>net.lookup_ip_addr</c> and <c>opa.runtime</c> are available to <c>/api/v1/eval</c> (default <see langword="false"/>, C-61).</summary>
    public bool AllowNetworkBuiltins { get; set; }

    /// <summary>Gets or sets the maximum request body in bytes for <c>/api/v1/*</c> (default 1 MiB, C-63).</summary>
    public long MaxRequestBodyBytes { get; set; } = 1024 * 1024;

    /// <summary>Gets or sets the eval timeout used when a request sets no <c>timeoutMs</c> (default 5 s).</summary>
    public int DefaultEvalTimeoutMs { get; set; } = 5_000;

    /// <summary>Gets or sets the largest eval timeout a request may ask for; larger values are clamped (default 30 s).</summary>
    public int MaxEvalTimeoutMs { get; set; } = 30_000;
}
