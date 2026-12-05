// -----------------------------------------------------------------------
// <copyright file="BlockProjector.Scope.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Blocks;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Syntax;

/// <content>Name resolution for operand types: the module's package, rule names and imports.</content>
public sealed partial class BlockProjector
{
    // `head.a["b"]` as terms (head as a Var), or null when a segment is not a static key.
    private static List<Term>? StaticPath(SyntaxNode node)
    {
        var parts = node.Kind == SyntaxKind.Variable ? [node] : node.Kind == SyntaxKind.Ref ? node.ChildNodes().ToList() : [];
        if (parts is not [{ Kind: SyntaxKind.Variable } head, ..])
        {
            return null;
        }

        var terms = new List<Term> { new(new Var(head.ToString())) };
        foreach (var segment in parts.Skip(1))
        {
            var key = segment.Kind switch
            {
                SyntaxKind.DotRefSegment => segment.ChildTokens().LastOrDefault(t => t.Kind == SyntaxKind.IdentifierToken)?.Text,
                SyntaxKind.BracketRefSegment when segment.ChildNodes().FirstOrDefault() is { Kind: SyntaxKind.ScalarLiteral } literal &&
                    literal.ChildTokens().FirstOrDefault() is { Kind: SyntaxKind.StringToken, Text: var quoted } && !quoted.Contains('\\') =>
                    quoted[1..^1],
                _ => null,
            };
            if (key is null)
            {
                return null;
            }

            terms.Add(new Term(new StringValue(key)));
        }

        return terms;
    }

    /// <summary>What a module-level name refers to: <c>data.&lt;package&gt;.&lt;rule&gt;</c> or an imported path.</summary>
    /// <param name="Package">The package path as terms (<c>data</c>, then keys), or null when unreadable.</param>
    /// <param name="Rules">The names of the module's rules with a variable head.</param>
    /// <param name="Imports">The absolute path of each <c>data</c>/<c>input</c> import by alias.</param>
    private sealed record ModuleScope(IReadOnlyList<Term>? Package, IReadOnlySet<string> Rules, IReadOnlyDictionary<string, IReadOnlyList<Term>> Imports)
    {
        public static ModuleScope Of(SyntaxNode root)
        {
            IReadOnlyList<Term>? package = null;
            var rules = new HashSet<string>(StringComparer.Ordinal);
            var imports = new Dictionary<string, IReadOnlyList<Term>>(StringComparer.Ordinal);
            foreach (var node in root.ChildNodes())
            {
                switch (node.Kind)
                {
                    case SyntaxKind.PackageDeclaration when node.ChildNodes().FirstOrDefault() is { } path && StaticPath(path) is [{ Value: Var head }, .. var rest]:
                        package = [new Term(new Var("data")), new Term(new StringValue(head.Name)), .. rest];
                        break;
                    case SyntaxKind.ImportDeclaration when node.ChildNodes().ToList() is [var path, .. var alias] &&
                        StaticPath(path) is [{ Value: Var { Name: "data" or "input" } }, ..] imported:
                        var name = alias is [.., { Kind: SyntaxKind.Variable } explicitAlias] ? explicitAlias.ToString()
                            : imported is [_, .., { Value: StringValue last }] ? last.Value : null;
                        if (name is not null)
                        {
                            imports[name] = imported;
                        }

                        break;
                    case SyntaxKind.Rule when node.ChildNodes().FirstOrDefault(n => n.Kind == SyntaxKind.RuleHead)?.ChildNodes().FirstOrDefault() is
                        { Kind: SyntaxKind.Variable } ruleName:
                        rules.Add(ruleName.ToString());
                        break;
                }
            }

            return new ModuleScope(package, rules, imports);
        }
    }
}
