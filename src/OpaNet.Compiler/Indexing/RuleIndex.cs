// -----------------------------------------------------------------------
// <copyright file="RuleIndex.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/index.go (RuleIndex, IndexResult, ValueResolver, baseDocEqIndex) at
// commit 7c0ba9d (v1.23.0), Apache-2.0. Not ported yet: the collection memberships gather consults and
// IndexEveryCandidateEvaluated.

namespace OpaNet.Rego.Compiler.Indexing;

using OpaNet.Rego.Ast;

/// <summary>index.go ValueResolver: what a lookup asks of the input and data being evaluated.</summary>
public interface IValueResolver
{
    /// <summary>Resolves <paramref name="reference"/>.</summary>
    /// <param name="reference">A ground ref into <c>input</c> or <c>data</c>, or <c>args[n]</c> for a function operand.</param>
    /// <param name="value">The value, <see langword="null"/> when the ref is undefined.</param>
    /// <returns><see langword="false"/> when the value is unknown (partial evaluation): every rule stays a candidate.</returns>
    bool TryResolve(Ref reference, out AstValue? value);
}

/// <summary>index.go RuleIndex: the candidate rules of a ruleset for a given input.</summary>
public interface IRuleIndex
{
    /// <summary>Builds the index over the rules of one ruleset; <see langword="false"/> when there is nothing to index.</summary>
    /// <param name="rules">The rules, else branches reached through each.</param>
    /// <returns>Whether the index was built.</returns>
    bool Build(IReadOnlyList<Rule> rules);

    /// <summary>The rules that may match what <paramref name="resolver"/> answers.</summary>
    /// <param name="resolver">The input and data.</param>
    /// <returns>The candidates.</returns>
    IndexResult Lookup(IValueResolver resolver);

    /// <summary>Every rule, as if indexing were disabled.</summary>
    /// <param name="resolver">Unused, as upstream.</param>
    /// <returns>All rules.</returns>
    IndexResult AllRules(IValueResolver? resolver);
}

/// <summary>index.go IndexResult: the candidates of a lookup.</summary>
public sealed class IndexResult
{
    /// <summary>Gets the candidate rules, one per ruleset definition, in priority order.</summary>
    public List<Rule> Rules { get; } = [];

    /// <summary>Gets the candidate else branches of each rule in <see cref="Rules"/>.</summary>
    public Dictionary<Rule, List<Rule>> Else { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Gets the default rule, if any.</summary>
    public Rule? Default { get; init; }

    /// <summary>Gets the kind of the ruleset.</summary>
    public RuleKind Kind { get; init; }

    /// <summary>Gets a value indicating whether evaluation may stop at the first candidate that holds.</summary>
    public bool EarlyExit { get; internal set; }

    /// <summary>Gets a value indicating whether every rule head ref is ground.</summary>
    public bool OnlyGroundRefs { get; init; }

    /// <summary>Gets a value indicating whether there is nothing to evaluate.</summary>
    public bool Empty => this.Rules.Count == 0 && this.Default is null;
}

/// <summary>index.go baseDocEqIndex: a trie over the values the rules of a ruleset require of the input.</summary>
public sealed class RuleIndex : IRuleIndex
{
    private readonly Func<Ref, bool> isVirtual;
    private readonly TrieNode root = new();
    private readonly List<Rule> rules = [];
    private readonly List<int> groups = [];
    private readonly Dictionary<int, int[]> required = [];
    private Ref[] requiredRefs = [];
    private Rule? defaultRule;
    private RuleKind kind;
    private bool onlyGroundRefs = true;

    /// <summary>Initializes a new instance of the <see cref="RuleIndex"/> class.</summary>
    /// <param name="isVirtual">Whether a ref is (or is inside) a virtual document, which is never indexed on.</param>
    public RuleIndex(Func<Ref, bool> isVirtual)
    {
        this.isVirtual = isVirtual;
    }

    /// <inheritdoc/>
    public bool Build(IReadOnlyList<Rule> rules)
    {
        if (rules.Count == 0)
        {
            return false;
        }

        this.kind = rules[0].Head.Kind;
        var indices = new RefIndices(this.isVirtual, new RefTable());
        var values = new Dictionary<string, AstValue>(StringComparer.Ordinal);

        foreach (var rule in rules.SelectMany(WalkRules))
        {
            if (rule.Default)
            {
                this.defaultRule = rule;
                continue;
            }

            if (this.onlyGroundRefs)
            {
                this.onlyGroundRefs = RefIndices.IsGroundRef(rule.Head.Reference);
            }

            if (!RefIndices.BodySkipsIndexing(rule.Body))
            {
                values.Clear();
                foreach (var expr in rule.Body.Exprs)
                {
                    indices.Update(rule, expr, values);
                }
            }
        }

        var (levels, unvalued) = indices.Partition(indices.Sorted());
        for (var idx = 0; idx < rules.Count; idx++)
        {
            foreach (var rule in WalkRules(rules[idx]))
            {
                if (rule.Default)
                {
                    continue;
                }

                // Ids are minted in priority order within a ruleset, else branches after their rule.
                var id = this.rules.Count;
                this.rules.Add(rule);
                this.groups.Add(idx);

                // Each set of indices the rule can be reached through gets its own path; they share the id, so a
                // lookup arriving down several of them reports the rule once.
                List<List<RefIndex>> paths = indices.HasDisjunctions(rule) ? indices.Paths(rule) : [indices.RulesOf(rule)];
                foreach (var path in paths)
                {
                    this.InsertPath(indices.Table, levels, path, id, rule);
                }

                this.Require(indices.Table, id, unvalued, paths);
            }
        }

        return true;
    }

    /// <inheritdoc/>
    public IndexResult Lookup(IValueResolver resolver)
    {
        var tr = new TraversalResult();
        this.root.Traverse(resolver, tr);
        var result = new IndexResult { Kind = this.kind, Default = this.defaultRule, OnlyGroundRefs = this.onlyGroundRefs };
        this.Gather(tr, resolver, result);

        // Decided over the candidates rather than over what traversal saw: the refs kept out of the trie no longer
        // separate definitions into nodes of their own.
        result.EarlyExit = ResultMayEarlyExit(result);
        return result;
    }

    /// <inheritdoc/>
    public IndexResult AllRules(IValueResolver? resolver)
    {
        var tr = new TraversalResult();
        this.root.Do(tr.Add);
        var result = new IndexResult { Kind = this.kind, Default = this.defaultRule, OnlyGroundRefs = this.onlyGroundRefs };
        this.Gather(tr, null, result);
        result.EarlyExit = !tr.Multiple;
        return result;
    }

    /// <summary>term.go Head.DocKind: whether the rule defines a complete document (not a partial set or object).</summary>
    internal static bool IsCompleteDoc(Head head) => head.Key is null && head.Kind != RuleKind.MultiValue;

    // ast.WalkRules: the rule, then its else chain.
    private static IEnumerable<Rule> WalkRules(Rule rule)
    {
        for (var r = rule; r is not null; r = r.Else)
        {
            yield return r;
        }
    }

    // index.go resultMayEarlyExit: the candidates, else branches included, all agree on one ground value.
    private static bool ResultMayEarlyExit(IndexResult result)
    {
        AstValue? value = null;
        return AgreeOnValue(result.Rules, ref value) && result.Else.Values.All(branches => AgreeOnValue(branches, ref value));
    }

    private static bool AgreeOnValue(IEnumerable<Rule> rules, ref AstValue? value)
    {
        foreach (var rule in rules)
        {
            if (!IsCompleteDoc(rule.Head))
            {
                return false;
            }

            if (rule.Head.Value is null)
            {
                continue;
            }

            var v = rule.Head.Value.Value;
            if (!Pipeline.RegoText.IsGround(v) || (value is not null && !Pipeline.RegoText.Equal(value, v)))
            {
                return false;
            }

            value = v;
        }

        return true;
    }

    // index.go require: records the refs kept out of the trie that every path to the rule reads -- one only an
    // `or` alternative reads need not hold for the rule to match.
    private void Require(RefTable table, int id, List<int> unvalued, List<List<RefIndex>> paths)
    {
        if (unvalued.Count == 0 || paths.Count == 0)
        {
            return;
        }

        var req = Enumerable.Range(0, unvalued.Count)
            .Where(pos => paths.All(path => path.Any(ri => ri.Ref == unvalued[pos])))
            .ToArray();
        if (req.Length == 0)
        {
            return;
        }

        if (this.requiredRefs.Length == 0)
        {
            this.requiredRefs = [.. unvalued.Select(table.Ref)];
        }

        this.required[id] = req;
    }

    // index.go insertPath. The path stops at the last level it constrains.
    private void InsertPath(RefTable table, List<int> levels, List<RefIndex> path, int id, Rule rule)
    {
        var node = this.root;
        var remaining = path.Count;
        foreach (var level in levels)
        {
            if (remaining == 0)
            {
                break;
            }

            var values = path.Where(ri => ri.Ref == level).ToList();
            remaining -= values.Count;
            var reference = table.Ref(level);

            // A concrete value supersedes "the ref is anything": everything on one path has to hold.
            if (values.Count > 1 && values.Where(v => !v.IsVar).ToList() is { Count: > 0 } concrete)
            {
                values = concrete;
            }

            if (values.Count == 0)
            {
                node = node.Insert(reference, null);
            }
            else if (values.Count == 1)
            {
                node = values[0].InsertInto(node, reference);
            }
            else if (values.Any(v => v.IsVar))
            {
                node = node.Insert(reference, RefIndices.AnyValue);
            }
            else if (remaining == 0 || values.Any(v => v.IsComposite))
            {
                // Nothing below to continue with: the rule hangs off every alternative.
                foreach (var val in values)
                {
                    val.InsertInto(node, reference).Append(id, rule);
                }

                return;
            }
            else
            {
                // The alternatives meet again on one node, and the rest of the path is built from there.
                node = node.InsertAlternatives(reference, values);
            }
        }

        node.Append(id, rule);
    }

    // index.go gather: the rules reached, in id order, minus those whose required refs are undefined. The first
    // rule of a ruleset definition reached is a candidate, the rest of its group are its else branches.
    private void Gather(TraversalResult tr, IValueResolver? resolver, IndexResult result)
    {
        var memo = new bool?[this.requiredRefs.Length];
        Rule? root = null;
        var group = -1;
        foreach (var id in tr.Hits)
        {
            if (resolver is not null && this.required.TryGetValue(id, out var req) && !this.Defined(resolver, req, memo))
            {
                continue;
            }

            var rule = this.rules[id];
            if (this.groups[id] != group)
            {
                group = this.groups[id];
                root = rule;
                result.Rules.Add(rule);
                continue;
            }

            if (!result.Else.TryGetValue(root!, out var branches))
            {
                branches = [];
                result.Else[root!] = branches;
            }

            branches.Add(rule);
        }
    }

    // An unknown ref counts as defined: partial evaluation decides it later.
    private bool Defined(IValueResolver resolver, int[] req, bool?[] memo)
    {
        foreach (var pos in req)
        {
            memo[pos] ??= !resolver.TryResolve(this.requiredRefs[pos], out var v) || v is not null;
            if (memo[pos] == false)
            {
                return false;
            }
        }

        return true;
    }
}
