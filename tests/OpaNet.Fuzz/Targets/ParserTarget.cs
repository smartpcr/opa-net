// -----------------------------------------------------------------------
// <copyright file="ParserTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Syntax;

/// <summary>
/// FUZ-001: lexes, parses and lowers each input at V1 and at V2. Lexer and tree must print the input back byte for byte,
/// and every parse diagnostic is a <c>rego_parse_error</c> located inside the text; anything else is a finding.
/// </summary>
public sealed class ParserTarget : IFuzzTarget
{
    /// <inheritdoc/>
    public string Name => "parser";

    /// <inheritdoc/>
    public string Generate(Random random, int iteration)
    {
        var program = RegoProgramGenerator.Generate(random);
        return random.Next(3) == 0 ? program : FuzzMutator.Mutate(random, program);
    }

    /// <inheritdoc/>
    public FuzzResult Execute(string input, CancellationToken cancellationToken)
    {
        string? code = null;
        foreach (var version in (RegoVersion[])[RegoVersion.V1, RegoVersion.V2])
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Lexer.Lex(input, version).ToFullString() != input)
            {
                throw new FuzzInvariantException($"the {version} token stream does not print the input back");
            }

            var source = SourceText.From(input, "fuzz.rego");
            var tree = Parser.Instance.Parse(source, new ParserOptions(version));
            if (tree.ToFullString() != input)
            {
                throw new FuzzInvariantException($"the {version} syntax tree does not print the input back");
            }

            var bytes = source.ToUtf8Bytes().Length;
            var lines = input.Count(c => c == '\n') + 1;
            foreach (var diagnostic in tree.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error))
            {
                var at = diagnostic.Location;
                if (diagnostic.Code != DiagnosticCodes.ParseError || at is null || at.Row < 1 || at.Row > lines || at.Offset < 0 || at.Offset > bytes)
                {
                    throw new FuzzInvariantException($"{version} diagnostic {diagnostic} is not a rego_parse_error inside the text");
                }
            }

            var (_, diagnostics) = AstLowerer.Lower(tree);
            code ??= diagnostics.FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error)?.Code;
        }

        return code is null ? FuzzResult.Ok : FuzzResult.Error(code);
    }
}
