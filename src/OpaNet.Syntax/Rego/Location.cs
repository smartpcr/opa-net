// -----------------------------------------------------------------------
// <copyright file="Location.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

/// <summary>
/// A source location in OPA's coordinate system, matching the <c>location</c> object of OPA's JSON output
/// (architecture.md 3.1). Instances are produced by <see cref="Syntax.SourceText"/>, the only place that converts
/// between these coordinates and LSP positions.
/// </summary>
/// <param name="File">The file (module path or URI); empty when the source has none.</param>
/// <param name="Row">1-based line number. Lines are terminated by <c>\n</c> only, as OPA counts them.</param>
/// <param name="Col">1-based column counted in runes (code points) from the start of the line, as upstream's scanner counts.</param>
/// <param name="Offset">0-based UTF-8 byte offset from the start of the source.</param>
/// <param name="Text">The source text of the located node or token.</param>
public sealed record Location(string File, int Row, int Col, int Offset, string Text);
