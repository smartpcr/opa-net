// -----------------------------------------------------------------------
// <copyright file="HoverProvider.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Features;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Types;
using OpaNet.Rego.LanguageServer.Analysis;
using OpaNet.Rego.LanguageServer.Documents;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;

/// <summary>
/// <c>textDocument/hover</c> (architecture.md 4.4.1) on the reference under the cursor, up to the end of the hovered
/// segment (<c>role</c> in <c>input.user.role</c> hovers <c>input.user.role</c>):
/// <list type="bullet">
/// <item>a builtin of the workspace profile: its signature and description;</item>
/// <item><c>input...</c>: the type from the input schema;</item>
/// <item>a rule (by name in its package, through an import, or as <c>data...</c>): the type <c>CheckTypes</c>
/// inferred and the title and description of its <c># METADATA</c>; a path a <c>schemas</c> annotation binds: the
/// schema type.</item>
/// </list>
/// Anything else (local variables, keywords) has no hover: <see langword="null"/>.
/// </summary>
internal static class HoverProvider
{
    public static Hover? Hover(DocumentState document, int offset, Workspace workspace, IReadOnlyList<Module> modules, TypeEnv? types)
    {
        var tree = document.SyntaxTree;
        var text = tree.Source.Text;
        if (SyntaxQueries.InCommentOrString(tree, offset))
        {
            return null;
        }

        var start = offset;
        while (start > 0 && (char.IsAsciiLetterOrDigit(text[start - 1]) || text[start - 1] is '_' or '.'))
        {
            start--;
        }

        var end = offset;
        while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '_'))
        {
            end++;
        }

        var word = text[start..end].TrimStart('.');
        start = end - word.Length;
        if (word.Length == 0 || word.EndsWith('.') || char.IsAsciiDigit(word[0]))
        {
            return null;
        }

        var range = LspText.ToRange(tree.Source, TextSpan.FromBounds(start, end));
        if (Symbols.Builtin(workspace, word) is { } builtin)
        {
            var signature = Symbols.BuiltinSignature(builtin);
            return new Hover(Markdown(signature.Label, builtin.Description), range);
        }

        var segments = word.Split('.');
        if (segments[0] == "input")
        {
            var type = segments.Skip(1).Aggregate(SchemaTypes.InputTypeAt(workspace.Schemas, modules, document.Module, offset), SchemaTypes.Select);
            return new Hover(Markdown($"{word}: {SchemaTypes.Describe(type)}", null), range);
        }

        if (Symbols.DataPath(tree, modules, segments) is not { } path)
        {
            return null;
        }

        var rules = Symbols.RulesAt(modules, path).ToList();
        var inferred = types?.GetByRef(SchemaTypes.DataRef(path));
        if (inferred is null)
        {
            foreach (var (bound, schemaType) in SchemaTypes.DataBindings(workspace.Schemas, modules))
            {
                if (bound.Count <= path.Count && path.Take(bound.Count).SequenceEqual(bound, StringComparer.Ordinal))
                {
                    inferred = path.Skip(bound.Count).Aggregate((RegoType?)schemaType, SchemaTypes.Select);
                    break;
                }
            }
        }

        if (inferred is null && rules.Count == 0 && segments[0] != "data")
        {
            return null;
        }

        return new Hover(Markdown($"{word}: {SchemaTypes.Describe(inferred)}", Symbols.Documentation(rules)), range);
    }

    private static MarkupContent Markdown(string code, string? documentation) =>
        MarkupContent.Markdown("```rego\n" + code + "\n```" + (string.IsNullOrEmpty(documentation) ? string.Empty : "\n\n" + documentation));
}

/// <summary>
/// <c>textDocument/signatureHelp</c> (architecture.md 4.4.1): finds the call whose argument list holds the cursor and
/// returns the builtin declaration (parameter names from the builtin metadata, types from its <c>Decl</c>) or the
/// user function head (arguments as written; result type from <c>CheckTypes</c>), with the argument the cursor is in
/// active. Outside a call, or for an unknown function, <see langword="null"/>.
/// </summary>
internal static class SignatureHelpProvider
{
    // How far back the enclosing call is looked for.
    private const int MaxScan = 4096;

    public static SignatureHelp? Help(DocumentState document, int offset, Workspace workspace, IReadOnlyList<Module> modules, TypeEnv? types)
    {
        var tree = document.SyntaxTree;
        if (SyntaxQueries.InCommentOrString(tree, offset) || FindCall(Lexer.Lex(tree.Source, tree.Options.Baseline).Tokens, offset) is not { } call)
        {
            return null;
        }

        SignatureInformation? signature = null;
        if (Symbols.Builtin(workspace, call.Name) is { } builtin)
        {
            signature = Symbols.BuiltinSignature(builtin);
        }
        else if (Symbols.DataPath(tree, modules, call.Name.Split('.')) is { } path)
        {
            signature = UserSignature(tree, call.Name, path, modules, types);
        }

        // Operator built-ins called by name (`and(a, b)`, `plus(1, 2)`), after user functions and import aliases.
        if (signature is null && Symbols.Builtin(workspace, call.Name, includeOperators: true) is { } op)
        {
            signature = Symbols.BuiltinSignature(op);
        }

        return signature is null
            ? null
            : new SignatureHelp([signature], 0, signature.Parameters.Count == 0 ? 0 : Math.Min(call.Argument, signature.Parameters.Count - 1));
    }

    // Walks the tokens before the cursor back to the unclosed `(` of a call, counting the commas between it and the
    // cursor that are not nested in brackets. Working on tokens skips comments, whitespace and string contents, so
    // `f (` is a call and a `(` in a comment is not. A `[` or `{` left open is a literal argument.
    private static (string Name, int Argument)? FindCall(IReadOnlyList<LexerToken> tokens, int offset)
    {
        var depth = 0;
        var commas = 0;
        for (var i = tokens.Count - 1; i >= 0 && tokens[i].Span.Start >= offset - MaxScan; i--)
        {
            if (tokens[i].Span.Start >= offset)
            {
                continue;
            }

            switch (tokens[i].Kind)
            {
                case SyntaxKind.CloseParenToken or SyntaxKind.CloseBracketToken or SyntaxKind.CloseBraceToken:
                    depth++;
                    break;
                case SyntaxKind.OpenBracketToken or SyntaxKind.OpenBraceToken when depth == 0:
                    commas = 0;
                    break;
                case SyntaxKind.OpenBracketToken or SyntaxKind.OpenBraceToken:
                    depth--;
                    break;
                case SyntaxKind.OpenParenToken when depth > 0:
                    depth--;
                    break;
                case SyntaxKind.OpenParenToken:
                    if (CallName(tokens, i) is { } name)
                    {
                        return (name, commas);
                    }

                    commas = 0;
                    break;
                case SyntaxKind.CommaToken when depth == 0:
                    commas++;
                    break;
            }
        }

        return null;
    }

    // The dotted name (`a.b.c`) whose tokens end right before the `(` at `paren`, or null. Keywords are names where
    // the parser takes them as call or ref terms (ParserSession.StartsTerm): any keyword as a segment after a dot or
    // as a ref head before one, and `contains`, `and`, `or` as a bare call name.
    private static string? CallName(IReadOnlyList<LexerToken> tokens, int paren)
    {
        var parts = new List<string>();
        for (var j = paren - 1; j >= 0 && (tokens[j].Kind == SyntaxKind.IdentifierToken || SyntaxFacts.IsKeyword(tokens[j].Kind)); j -= 2)
        {
            parts.Insert(0, tokens[j].Text);
            if (j == 0 || tokens[j - 1].Kind != SyntaxKind.DotToken)
            {
                return tokens[j].Kind == SyntaxKind.IdentifierToken || parts.Count > 1 || IsCallableKeyword(tokens[j].Kind)
                    ? string.Join('.', parts)
                    : null;
            }
        }

        return null;
    }

    private static bool IsCallableKeyword(SyntaxKind kind) =>
        kind is SyntaxKind.ContainsKeyword or SyntaxKind.AndKeyword or SyntaxKind.OrKeyword;

    private static SignatureInformation? UserSignature(SyntaxTree tree, string name, IReadOnlyList<string> path, IReadOnlyList<Module> modules, TypeEnv? types)
    {
        var rules = Symbols.RulesAt(modules, path).Where(r => r.Head.Kind == RuleKind.Function).ToList();
        IReadOnlyList<string>? args = rules.Count > 0 ? [.. rules[0].Head.Args.Select(a => a.Value.ToString() ?? "_")] : null;
        if (args is null && !name.Contains('.'))
        {
            // A function head of this document the lowerer dropped (broken body): read the arguments from the tree.
            var head = SyntaxQueries.Rules(tree).FirstOrDefault(r => r.IsFunction && r.Name == name)?.Head
                .ChildNodes().First(n => n.Kind == SyntaxKind.RuleArguments).ToString().Trim();
            args = head is { Length: >= 2 } ? SplitArguments(head[1..^1]) : null;
        }

        if (args is null)
        {
            return null;
        }

        var result = types?.GetByRef(SchemaTypes.DataRef(path)) is FunctionType function ? " => " + SchemaTypes.Describe(function.Result) : string.Empty;
        var documentation = Symbols.Documentation(rules);
        return new SignatureInformation(
            $"{name}({string.Join(", ", args)}){result}",
            documentation is null ? null : MarkupContent.Markdown(documentation),
            [.. args.Select(a => new ParameterInformation(a, null))]);
    }

    private static IReadOnlyList<string> SplitArguments(string text)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            depth += text[i] switch { '(' or '[' or '{' => 1, ')' or ']' or '}' => -1, _ => 0 };
            if (text[i] == ',' && depth == 0)
            {
                parts.Add(SyntaxQueries.Compact(text[start..i]));
                start = i + 1;
            }
        }

        parts.Add(SyntaxQueries.Compact(text[start..]));
        return [.. parts.Where(p => p.Length > 0)];
    }
}
