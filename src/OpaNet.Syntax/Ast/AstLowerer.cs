// -----------------------------------------------------------------------
// <copyright file="AstLowerer.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Ast;

using System.Text;
using System.Text.Json;
using OpaNet.Rego.Syntax;

/// <summary>
/// Lowers a lossless <see cref="SyntaxTree"/> to the OPA AST (<c>v1/ast</c>), porting <c>parser.go</c> and
/// <c>parser_ext.go</c>: infix operators become built-in calls, <c>_</c> becomes <c>$N</c> in upstream's order,
/// statements without a body become rules with the generated <c>true</c> body, and <c># METADATA</c> blocks become
/// <see cref="Annotations"/>. Unlike upstream, which rejects the whole module on the first error, a rule holding an
/// error is dropped with a diagnostic and its siblings still lower (architecture.md 3.2).
/// </summary>
public static partial class AstLowerer
{
    /// <summary>Lowers <paramref name="tree"/>.</summary>
    /// <param name="tree">The parsed module.</param>
    /// <returns>
    /// The module, or <see langword="null"/> when it has no valid package; and the tree's diagnostics followed by
    /// those found while lowering.
    /// </returns>
    public static (Module? Module, IReadOnlyList<Diagnostic> Diagnostics) Lower(SyntaxTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var session = new Session(tree);
        var module = session.LowerModule();
        return (module, session.Diagnostics);
    }

    private sealed class LoweringException(SyntaxElement at, string message) : Exception(message)
    {
        public SyntaxElement At { get; } = at;
    }

    private sealed class HeadParts
    {
        public string? Name { get; set; }

        public required Ref Reference { get; set; }

        public IReadOnlyList<Term> Args { get; set; } = [];

        public Term? Key { get; set; }

        public Term? Value { get; set; }

        public bool Assign { get; set; }

        public Location? Location { get; set; }

        public HeadParts Copy() => (HeadParts)this.MemberwiseClone();

        public Head ToHead() => new()
        {
            Name = this.Name,
            Reference = this.Reference,
            Args = this.Args,
            Key = this.Key,
            Value = this.Value,
            Assign = this.Assign,
            Location = this.Location,
        };
    }

    private readonly record struct ExprParts(AstNode Terms, bool Negated, IReadOnlyList<With> With);

    private sealed partial class Session(SyntaxTree tree)
    {
        private readonly List<Diagnostic> extra = [];
        private TextSpan? unlocatedNot;
        private readonly bool notBodies = tree.Keywords?.NotBodies ?? tree.EffectiveVersion == RegoVersion.V2;
        private int wildcard;

        public IReadOnlyList<Diagnostic> Diagnostics => [.. tree.Diagnostics, .. this.extra];

        public Module? LowerModule()
        {
            Package? package = null;
            var imports = new List<Import>();
            var rules = new List<Rule>();
            var statements = new List<(SyntaxNode Node, AstNode? Lowered)>();
            var regoV1 = new List<(SyntaxElement At, string Message)>();
            var first = true;
            foreach (var node in tree.Root.ChildNodes())
            {
                if (node.Kind == SyntaxKind.ErrorNode)
                {
                    continue;
                }

                var isFirst = first;
                first = false;
                if (node.Kind == SyntaxKind.PackageDeclaration)
                {
                    if (!isFirst)
                    {
                        this.Report(node, "unexpected package");
                        continue;
                    }

                    package = this.TryLower(node, this.LowerPackage);
                    statements.Add((node, package));
                    continue;
                }

                if (isFirst)
                {
                    this.Report(node, "package expected");
                }

                switch (node.Kind)
                {
                    case SyntaxKind.ImportDeclaration when this.TryLower(node, this.LowerImport) is { } import:
                        imports.Add(import);
                        statements.Add((node, import));
                        break;
                    case SyntaxKind.Rule when this.TryLower(node, this.LowerRule) is { } lowered:
                        regoV1.AddRange(RegoV1RuleErrors(node, lowered));
                        rules.AddRange(lowered);
                        foreach (var rule in lowered)
                        {
                            statements.Add((node, rule));
                        }

                        break;
                }
            }

            // parser_ext.go parseModule runs CheckRegoV1 on every rule only once the statements parsed without error.
            if (tree.Diagnostics.Count == 0)
            {
                foreach (var (at, message) in regoV1)
                {
                    this.Report(at, message);
                }
            }

            if (package is null)
            {
                return null;
            }

            var comments = this.LowerComments();
            // Upstream only parses METADATA blocks when ProcessAnnotations is set; comments are kept either way.
            IReadOnlyList<Annotations> annotations = tree.Options.ProcessAnnotations
                ? new MetadataBinder(tree.Source, comments, this.extra).Bind(statements.Where(s => s.Lowered is not null).Select(s => s.Lowered!), rules)
                : [];
            var module = new Module
            {
                Package = package,
                Imports = imports,
                Rules = rules,
                Annotations = annotations,
                Comments = [.. comments.Select(c => c.Comment)],
                RegoVersion = tree.EffectiveVersion,
                Location = package.Location,
            };
            foreach (var rule in module.Rules)
            {
                for (var r = rule; r is not null; r = r.Else)
                {
                    r.Module = module;
                }
            }

            return module;
        }

        private T? TryLower<T>(SyntaxNode node, Func<SyntaxNode, T> lower)
            where T : class
        {
            // A statement holding an error node or a missing token already has a tree diagnostic.
            if (node.ContainsErrors)
            {
                return null;
            }

            try
            {
                return lower(node);
            }
            catch (LoweringException e)
            {
                this.Report(e.At, e.Message);
                return null;
            }
        }

        private void Report(SyntaxElement at, string message) =>
            this.extra.Add(Diagnostic.Error(DiagnosticCodes.ParseError, message, at.Location, at.Span));

        private List<(Comment Comment, int Row, int Col, string Text)> LowerComments()
        {
            var comments = new List<(Comment, int, int, string)>();
            foreach (var token in tree.Root.DescendantTokens())
            {
                foreach (var trivia in token.LeadingTrivia.Concat(token.TrailingTrivia))
                {
                    if (trivia.Kind != SyntaxKind.CommentTrivia)
                    {
                        continue;
                    }

                    var location = tree.Source.GetLocation(trivia.Span);
                    var text = trivia.Text[1..];
                    comments.Add((new Comment { Text = Encoding.UTF8.GetBytes(text), Location = location }, location.Row, location.Col, text));
                }
            }

            return comments;
        }

        private static Term RefOf(params AstValue[] values) => new(new Ref([.. values.Select(v => new Term(v))]));

        private static Term Op(string name) => RefOf(new Var(name));

        // parser.go parseTermOp/parseTermOpName: the operator ref and each of its terms sit at the operator token.
        private static Term OpAt(Location? location, params AstValue[] values) =>
            new(new Ref([.. values.Select(v => new Term(v) { Location = location })])) { Location = location };

        private static Term MemberAt(bool withKey, Location? location) =>
            OpAt(location, new Var("internal"), new StringValue(withKey ? "member_3" : "member_2"));

        private static Body TrueBody(Location? location) => new([
            new Expr { Index = 0, Generated = true, Terms = new Term(new BooleanValue(true)) { Location = location }, Location = location },
        ]);

        private static IEnumerable<SyntaxNode> Terms(SyntaxNode? list) =>
            list is null ? [] : list.ChildNodes();

        private Term Wildcard(Location? location) => new(new Var("$" + this.wildcard++.ToString(System.Globalization.CultureInfo.InvariantCulture))) { Location = location };
    }
}
