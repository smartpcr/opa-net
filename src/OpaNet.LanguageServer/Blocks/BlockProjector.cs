// -----------------------------------------------------------------------
// <copyright file="BlockProjector.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Blocks;

using System.Collections.Immutable;
using System.Text.RegularExpressions;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Types;
using OpaNet.Rego.LanguageServer.Documents;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;

/// <summary>The result of projecting one document version.</summary>
/// <param name="Model">The canvas model.</param>
/// <param name="IdMap">The block ids to match the next projection against.</param>
/// <param name="LastGoodRules">The last error-free projection per rule key present in this version: fresh rules updated, broken rules carried over, absent keys dropped.</param>
public sealed record BlockProjection(ModuleModel Model, BlockIdMap IdMap, ImmutableDictionary<string, RuleBlock> LastGoodRules);

/// <summary>
/// Projects a document's lossless tree onto the canvas model (architecture.md 3.6.1), with stable ids (3.6.2) and
/// per-rule stale projection (3.6.3). Stateless: the previous ids and last good rules come from the document state.
/// </summary>
public sealed partial class BlockProjector
{
    private readonly TypeEnv? types;
    private readonly BuiltinCatalog? builtins;

    /// <summary>Initializes a new instance of the <see cref="BlockProjector"/> class.</summary>
    /// <param name="types">The type environment of the last workspace compile, for operand types; optional.</param>
    /// <param name="builtins">The builtin catalog, for call result and argument types; optional.</param>
    public BlockProjector(TypeEnv? types = null, BuiltinCatalog? builtins = null)
    {
        this.types = types;
        this.builtins = builtins;
    }

    /// <summary>Returns the key of a rule in <see cref="DocumentState.LastGoodRules"/>: head name and ordinal among same-named rules.</summary>
    /// <param name="name">The head name, or <see langword="null"/> when it cannot be read.</param>
    /// <param name="ordinal">The 0-based ordinal among the module's rules of the same name.</param>
    /// <returns>The key.</returns>
    public static string RuleKey(string? name, int ordinal) => $"{name}#{ordinal}";

    /// <summary>Projects <paramref name="document"/>.</summary>
    /// <param name="document">The document state, carrying the previous ids and last good rules.</param>
    /// <returns>The model plus the state to store for the next projection.</returns>
    public BlockProjection Project(DocumentState document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var root = document.SyntaxTree.Root;
        var context = new Context(this, document.SourceText, new BlockIdAllocator(document.IdMap, root), root);
        var packageNode = root.ChildNodes().FirstOrDefault(n => n.Kind == SyntaxKind.PackageDeclaration);
        var moduleStale = IsHeaderBroken(root, packageNode);

        var rules = root.ChildNodes().Where(n => n.Kind == SyntaxKind.Rule).ToList();
        var names = rules.Select(HeadName).ToList();
        var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
        var keys = names.Select(name =>
        {
            ordinals.TryGetValue(name ?? string.Empty, out var ordinal);
            ordinals[name ?? string.Empty] = ordinal + 1;
            return RuleKey(name, ordinal);
        }).ToList();

        // Cached rules claim their ids before any fresh block is matched, so no fresh block can take them.
        var cached = new RuleBlock?[rules.Count];
        for (var i = 0; i < rules.Count; i++)
        {
            if ((moduleStale || rules[i].ContainsErrors) && document.LastGoodRules.TryGetValue(keys[i], out var lastGood))
            {
                cached[i] = lastGood with { ReadOnly = true };
                context.Ids.Claim(lastGood);
            }
        }

        var projected = new List<RuleBlock>(rules.Count);
        var staleIds = new List<string>();
        // Rebuilt from this version's keys so a deleted or renamed rule's last good view cannot outlive it, and a shifted
        // ordinal cannot serve another rule's body.
        var lastGoodRules = document.LastGoodRules.Clear().ToBuilder();
        for (var i = 0; i < rules.Count; i++)
        {
            if (cached[i] is { } stale)
            {
                projected.Add(stale);
                staleIds.Add(stale.Id);
                lastGoodRules[keys[i]] = document.LastGoodRules[keys[i]];
            }
            else if (moduleStale || rules[i].ContainsErrors)
            {
                var code = context.CodeRule(rules[i], names[i], i);
                projected.Add(code);
                if (moduleStale)
                {
                    staleIds.Add(code.Id);
                }
            }
            else
            {
                var fresh = context.ProjectRule(rules[i], names[i], i);
                projected.Add(fresh);
                if (fresh.Kind != RuleKind.Code)
                {
                    lastGoodRules[keys[i]] = fresh;
                }
            }
        }

        var scope = moduleStale ? StaleScope.Module : staleIds.Count > 0 ? StaleScope.Rules : StaleScope.None;
        var model = new ModuleModel(
            document.Uri,
            document.Version,
            (int)document.SyntaxTree.EffectiveVersion,
            moduleStale ? null : PackageText(packageNode),
            projected,
            scope,
            staleIds);
        return new BlockProjection(model, context.Ids.ToMap(), lastGoodRules.ToImmutable());
    }

    // Package and import errors make every rule stale (3.6.3). Recovery can swallow a broken package line into the
    // next tokens, so an error node anywhere before the first rule also counts as a header error.
    private static bool IsHeaderBroken(SyntaxNode root, SyntaxNode? packageNode)
    {
        if (packageNode is null || packageNode.ContainsErrors)
        {
            return true;
        }

        var beforeFirstRule = true;
        foreach (var node in root.ChildNodes())
        {
            beforeFirstRule &= node.Kind != SyntaxKind.Rule;
            if ((node.Kind == SyntaxKind.ImportDeclaration && node.ContainsErrors) || (beforeFirstRule && node.Kind == SyntaxKind.ErrorNode))
            {
                return true;
            }
        }

        return false;
    }

    private static string? PackageText(SyntaxNode? packageNode)
    {
        var path = packageNode?.ChildNodes().FirstOrDefault()?.ToString();
        return path is not null && path.StartsWith("data.", StringComparison.Ordinal) ? path["data.".Length..] : path;
    }

    // The head name: the variable, or a ref head's leading dotted path (best effort for code rules).
    private static string? HeadName(SyntaxNode rule)
    {
        var first = rule.ChildNodes().FirstOrDefault(n => n.Kind == SyntaxKind.RuleHead)?.ChildNodes().FirstOrDefault();
        switch (first?.Kind)
        {
            case SyntaxKind.Variable:
                return first.ToString();
            case SyntaxKind.Ref:
                var parts = first.ChildNodes().TakeWhile(n => n.Kind is SyntaxKind.Variable or SyntaxKind.DotRefSegment);
                var name = string.Concat(parts.Select(n => n.ToString()));
                return name.Length > 0 ? name : null;
            default:
                return null;
        }
    }

    [GeneratedRegex(@"^__slot_\d+__$", RegexOptions.CultureInvariant)]
    private static partial Regex SlotVariable();
}
