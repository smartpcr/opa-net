// -----------------------------------------------------------------------
// <copyright file="EvalContext.Documents.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/eval.go (evalRef, evalTree, evalVirtual, evalVirtualComplete,
// evalVirtualPartial, evalFunc) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Runtime;

using System.Collections.Immutable;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline;

/// <content>Reference evaluation over base and virtual documents, and rule evaluation.</content>
internal sealed partial class EvalContext
{
    private const string ObjectKeyConflictMessage = "object keys must be unique";

    private RuleTreeNode? DataRoot => this.evaluator.Policy.RuleTree?.Child(new Var("data"));

    private static bool IsFunctionNode(RuleTreeNode node) => node.Values.Count > 0 && node.Values[0].Head.Args.Count > 0;

    private static IEnumerable<(RegoValue Key, RegoValue Value)> Children(RegoValue value) => value switch
    {
        RegoObject obj => obj.Keys.Select(key => (key, obj[key])),
        RegoArray array => array.Items.Select((item, i) => ((RegoValue)RegoNumber.FromInt64(i), item)),
        RegoSet set => set.Items.Select(item => (item, item)),
        _ => [],
    };

    private static RegoValue? Child(RegoValue value, RegoValue key) => value switch
    {
        RegoObject obj => obj.Get(key),
        RegoArray array when key is RegoNumber n && n.TryGetInt64(out var i) && i >= 0 && i < array.Count => array[(int)i],
        RegoSet set => set.Contains(key) ? key : null,
        _ => null,
    };

    private static RegoValue Upsert(RegoValue? target, ReadOnlySpan<string> path, RegoValue value)
    {
        if (path.IsEmpty)
        {
            return value;
        }

        var obj = target as RegoObject ?? RegoObject.Empty;
        var key = new RegoString(path[0]);
        return obj.SetItem(key, Upsert(obj.Get(key), path[1..], value));
    }

    private bool EvalRef(Dictionary<string, RegoValue> frame, Ref reference, Func<RegoValue, bool> k)
    {
        var head = reference.Terms[0];
        if (head.Value is Var v && !frame.ContainsKey(v.Name))
        {
            switch (v.Name)
            {
                case "data":
                    return this.EvalData(frame, this.DataRoot, [], reference.Terms, 1, k);
                case "input":
                    return this.input is { } inputValue && this.Walk(frame, inputValue, reference.Terms, 1, k);
            }
        }

        return this.EvalTerm(frame, head, value => this.Walk(frame, value, reference.Terms, 1, k));
    }

    /// <summary>
    /// Evaluates the ref operands from <paramref name="index"/> over the ground <paramref name="value"/>. A
    /// <paramref name="stored"/> value came from base data under <c>data</c>, where a number segment also matches the
    /// equal string key (storage.NewPathForRef).
    /// </summary>
    private bool Walk(Dictionary<string, RegoValue> frame, RegoValue value, IReadOnlyList<Term> terms, int index, Func<RegoValue, bool> k,
                      bool stored = false)
    {
        if (index == terms.Count)
        {
            return k(value);
        }

        var term = terms[index];
        if (IsEvaluable(frame, term))
        {
            return this.EvalTerm(frame, term, key => (Child(value, key) ?? (stored ? StoredChild(value, key) : null)) is { } child
                && this.Walk(frame, child, terms, index + 1, k, stored));
        }

        foreach (var (key, child) in Children(value))
        {
            this.CheckCancelled();
            if (this.UnifyValue(frame, term, key, () => this.Walk(frame, child, terms, index + 1, k, stored)))
            {
                return true;
            }
        }

        return false;
    }

    private static RegoValue? StoredChild(RegoValue value, RegoValue key) =>
        value is RegoObject obj && key is RegoNumber number ? obj.Get(new RegoString(number.ToString())) : null;

    /// <summary>OPA <c>evalTree</c>: walks the rule tree and the base documents together.</summary>
    private bool EvalData(Dictionary<string, RegoValue> frame, RuleTreeNode? node, ImmutableArray<string> path,
                          IReadOnlyList<Term> terms, int index, Func<RegoValue, bool> k)
    {
        if (this.FindOverride(path) is { } overridden)
        {
            return this.Walk(frame, overridden, terms, index, k);
        }

        if (node is null || (node.Values.Count > 0 && !IsFunctionNode(node)) || index == terms.Count)
        {
            return this.Document(node, path) is { } doc && this.Walk(frame, doc, terms, index, k, stored: node is null);
        }

        var term = terms[index];
        if (!IsEvaluable(frame, term))
        {
            return this.Document(node, path) is { } doc && this.Walk(frame, doc, terms, index, k);
        }

        return this.EvalTerm(frame, term, key =>
        {
            if (key is RegoString s)
            {
                return this.EvalData(frame, node.Child(new StringValue(s.Value)), path.Add(s.Value), terms, index + 1, k);
            }

            if (FindChild(node, key) is { } child)
            {
                return this.EvalData(frame, child.Node, path.Add(child.Segment), terms, index + 1, k);
            }

            // storage.NewPathForRef: a number segment that matches no rule reads base data under its string form.
            return key is RegoNumber number
                ? this.EvalData(frame, null, path.Add(number.ToString()), terms, index + 1, k)
                : this.Document(node, path) is { } doc && Child(doc, key) is { } value && this.Walk(frame, value, terms, index + 1, k);
        });
    }

    /// <summary>The value and storage path segment of a rule-tree key; <see langword="null"/> for a non-scalar key.</summary>
    private static (RegoValue Key, string Segment)? TreeKey(AstValue? key)
    {
        switch (key)
        {
            case StringValue s:
                return (new RegoString(s.Value), s.Value);
            case NumberValue n:
                var number = RegoNumber.Parse(JsonNumberLiteral(n.Text));
                return (number, number.ToString());
            case BooleanValue b:
                return (RegoBoolean.Of(b.Value), b.Value ? "true" : "false");
            case NullValue:
                return (RegoNull.Instance, "null");
            default:
                return null;
        }
    }

    private static (RuleTreeNode Node, string Segment)? FindChild(RuleTreeNode node, RegoValue key)
    {
        foreach (var child in node.Children.Values)
        {
            if (TreeKey(child.Key) is { } treeKey && treeKey.Key == key)
            {
                return (child, treeKey.Segment);
            }
        }

        return null;
    }

    private RegoValue? FindOverride(ImmutableArray<string> path)
    {
        for (var i = this.dataOverrides.Count - 1; i >= 0; i--)
        {
            if (this.dataOverrides[i].Path.AsSpan().SequenceEqual(path.AsSpan()))
            {
                return this.dataOverrides[i].Value;
            }
        }

        return null;
    }

    private RegoValue? ApplyOverridesBelow(ImmutableArray<string> path, RegoValue? value)
    {
        foreach (var (overridePath, overrideValue) in this.dataOverrides)
        {
            if (overridePath.Length > path.Length && overridePath.AsSpan()[..path.Length].SequenceEqual(path.AsSpan()))
            {
                value = Upsert(value, overridePath.AsSpan()[path.Length..], overrideValue);
            }
        }

        return value;
    }

    /// <summary>The full document at <paramref name="path"/>: base data merged with the virtual documents under it.</summary>
    private RegoValue? Document(RuleTreeNode? node, ImmutableArray<string> path)
    {
        if (this.FindOverride(path) is { } overridden)
        {
            return overridden;
        }

        if (node is null)
        {
            RegoValue? stored;
            try
            {
                stored = this.evaluator.Store.Read(this.transaction, path);
            }
            catch (StoreException ex) when (ex.Code == StoreException.NotFoundCode)
            {
                stored = null;
            }

            return this.ApplyOverridesBelow(path, stored);
        }

        if (IsFunctionNode(node))
        {
            return null;
        }

        var hasRules = node.Values.Count > 0;
        RegoValue? value = hasRules ? this.EvalRules(node, path) : this.Document(null, path) as RegoObject ?? RegoObject.Empty;
        if (value is not null && node.Children.Count > 0)
        {
            var obj = value as RegoObject;
            foreach (var child in node.Children.Values)
            {
                if (child.Hide || TreeKey(child.Key) is not { } treeKey || this.Document(child, path.Add(treeKey.Segment)) is not { } childDoc)
                {
                    continue;
                }

                var childKey = treeKey.Key;
                if (!hasRules)
                {
                    obj = obj!.SetItem(childKey, childDoc);
                    continue;
                }

                // OPA eval_conflict_error: the rules at this node and the ref-head rules below it must not produce
                // different values for the same key.
                var location = child.Values.FirstOrDefault()?.Location ?? node.Values[0].Location;
                if (obj is null)
                {
                    throw Conflict(location, ObjectKeyConflictMessage);
                }

                obj = obj.SetItem(childKey, MergeRuleOutputs(obj.Get(childKey), childDoc, location));
            }

            value = obj ?? value;
        }

        return hasRules ? value : this.ApplyOverridesBelow(path, value);
    }

    private static RegoValue MergeRuleOutputs(RegoValue? existing, RegoValue value, Location? location)
    {
        if (existing is null || existing == value)
        {
            return value;
        }

        if (existing is RegoSet leftSet && value is RegoSet rightSet)
        {
            // Multi-value (contains) rules at the same path contribute to one set.
            return rightSet.Items.Aggregate(leftSet, (set, item) => set.Add(item));
        }

        if (existing is not RegoObject left || value is not RegoObject right)
        {
            throw Conflict(location, ObjectKeyConflictMessage);
        }

        foreach (var key in right.Keys)
        {
            left = left.SetItem(key, MergeRuleOutputs(left.Get(key), right[key], location));
        }

        return left;
    }

    private void EnterRule(Location? location)
    {
        this.CheckCancelled();
        if (++this.depth > this.evaluator.MaxDepth)
        {
            throw Internal(location, $"max evaluation depth exceeded: {this.evaluator.MaxDepth}");
        }
    }

    private void ExitRule() => this.depth--;

    /// <summary>OPA <c>evalVirtual</c>: the value of the rules at <paramref name="node"/>, cached per query.</summary>
    private RegoValue? EvalRules(RuleTreeNode node, ImmutableArray<string> path)
    {
        if (this.cache.Documents.TryGetValue(node, out var cached))
        {
            this.CacheHits++;
            return cached;
        }

        var rules = node.Values;
        this.EnterRule(rules[0].Location);
        try
        {
            var nodeDepth = path.Length + 1;
            var regular = rules.Where(r => !r.Default).ToList();
            var complete = regular.All(r => r.Head.Kind == RuleKind.SingleValue && this.ExtraTerms(r, nodeDepth).Count == 0);
            RegoValue? value = complete ? this.EvalComplete(regular) : this.EvalPartial(regular, nodeDepth);
            if (value is null && rules.FirstOrDefault(r => r.Default) is { } defaultRule)
            {
                value = this.EvalDefaultRule(defaultRule);
            }

            this.cache.Documents[node] = value;
            return value;
        }
        finally
        {
            this.ExitRule();
        }
    }

    private IReadOnlyList<Term> ExtraTerms(Rule rule, int nodeDepth) =>
        this.evaluator.Policy.Context.RuleRef(rule).Terms.Skip(nodeDepth).ToList();

    // errors.go completeDocConflictErr / functionConflictErr: the message names the rule's document ref (rulePath).
    private string CompleteConflictMessage(Rule rule) => $"rule {this.RulePath(rule)} produced conflicting values";

    private string FunctionConflictMessage(Rule rule) => $"function {this.RulePath(rule)} produced conflicting values for the same inputs";

    private string RulePath(Rule rule) => RegoText.Format(this.evaluator.Policy.Context.RuleRef(rule));

    // OPA evalVirtualComplete.evalValue / evalFunc.evalValue: the default rule runs as a traced rule query (Enter/Exit
    // on `default ...`) like any other rule. Its arguments are wildcards, so they are not unified.
    private RegoValue? EvalDefaultRule(Rule rule)
    {
        var frame = new Dictionary<string, RegoValue>(StringComparer.Ordinal);
        var head = rule.Head.Value ?? TrueTerm;
        RegoValue? value = null;
        this.EvalTracedQuery(frame, rule, kk => this.EvalBody(frame, rule.Body.Exprs, 0, kk), () => this.EvalTerm(frame, head, v =>
        {
            value = v;
            return true;
        }));
        return value;
    }

    private RegoValue? EvalComplete(List<Rule> rules)
    {
        // OPA evalVirtualComplete early exit (index.go resultMayEarlyExit): when every rule and else branch has the same
        // constant head value, the first rule that holds decides the document and the remaining rules are skipped.
        // Rules with differing heads are all evaluated so conflicting outputs are still detected.
        var rulesetEarlyExit = this.AgreeOnConstantHead(rules);
        this.TraceIndex(rules, rulesetEarlyExit);
        RegoValue? value = null;
        foreach (var rule in rules)
        {
            if (rulesetEarlyExit && value is not null)
            {
                break;
            }

            for (var current = rule; current is not null; current = current.Else)
            {
                this.RuleEvaluations++;
                if (this.EvalCompleteRule(current) is not { } v)
                {
                    continue;
                }

                if (value is not null && value != v)
                {
                    throw Conflict(current.Location, this.CompleteConflictMessage(current));
                }

                value = v;
                break;
            }
        }

        return value;
    }

    private bool AgreeOnConstantHead(List<Rule> rules)
    {
        RegoValue? agreed = null;
        foreach (var rule in rules)
        {
            for (var current = rule; current is not null; current = current.Else)
            {
                var head = current.Head.Value ?? TrueTerm;
                if (!IsConstant(head) || this.EvalFirst(new(StringComparer.Ordinal), head) is not { } v || (agreed is not null && agreed != v))
                {
                    return false;
                }

                agreed = v;
            }
        }

        return true;
    }

    // Early exit: a rule whose head value is constant stops at its first solution.
    private RegoValue? EvalCompleteRule(Rule rule)
    {
        var frame = new Dictionary<string, RegoValue>(StringComparer.Ordinal);
        var head = rule.Head.Value ?? TrueTerm;
        var earlyExit = IsConstant(head);
        RegoValue? value = null;
        this.EvalTracedQuery(frame, rule, kk => this.EvalBody(frame, rule.Body.Exprs, 0, kk), () => this.EvalTerm(frame, head, v =>
        {
            if (value is not null && value != v)
            {
                throw Conflict(rule.Location, this.CompleteConflictMessage(rule));
            }

            value = v;
            return earlyExit;
        }));
        return value;
    }

    private RegoValue EvalPartial(List<Rule> rules, int nodeDepth)
    {
        RegoValue acc = rules.Count > 0 && rules[0].Head.Kind == RuleKind.MultiValue && this.ExtraTerms(rules[0], nodeDepth).Count == 0
            ? RegoSet.Empty
            : RegoObject.Empty;
        this.TraceIndex(rules, false);
        foreach (var rule in rules)
        {
            this.RuleEvaluations++;
            var frame = new Dictionary<string, RegoValue>(StringComparer.Ordinal);
            var extra = this.ExtraTerms(rule, nodeDepth);
            var multi = rule.Head.Kind == RuleKind.MultiValue;
            this.EvalTracedQuery(frame, rule, kk => this.EvalBody(frame, rule.Body.Exprs, 0, kk), () => this.EvalTerms(frame, extra, 0, new RegoValue[extra.Count], keys =>
                this.EvalTerm(frame, multi ? rule.Head.Key! : rule.Head.Value ?? TrueTerm, v =>
                {
                    acc = Insert(acc, keys, v, multi, rule.Location);
                    return false;
                })));
        }

        return acc;
    }

    private static RegoValue Insert(RegoValue? target, ReadOnlySpan<RegoValue> keys, RegoValue value, bool multi, Location? location)
    {
        if (keys.IsEmpty)
        {
            return multi ? (target as RegoSet ?? RegoSet.Empty).Add(value) : value;
        }

        if (target is not (null or RegoObject))
        {
            throw Conflict(location, ObjectKeyConflictMessage);
        }

        var obj = (RegoObject?)target ?? RegoObject.Empty;
        var existing = obj.Get(keys[0]);
        if (keys.Length == 1 && !multi && existing is not null && existing != value)
        {
            throw Conflict(location, ObjectKeyConflictMessage);
        }

        return obj.SetItem(keys[0], Insert(existing, keys[1..], value, multi, location));
    }

    /// <summary>OPA <c>evalFunc</c>: calls the function rules at <paramref name="node"/>.</summary>
    private RegoValue? EvalFunction(RuleTreeNode node, RegoValue[] args, Location? location)
    {
        this.EnterRule(location);
        try
        {
            RegoValue? result = null;
            if (this.Tracing)
            {
                this.TraceIndex(node.Values.Where(r => !r.Default).ToList(), false);
            }

            foreach (var rule in node.Values.Where(r => !r.Default))
            {
                for (var current = rule; current is not null; current = current.Else)
                {
                    this.RuleEvaluations++;
                    var frame = new Dictionary<string, RegoValue>(StringComparer.Ordinal);
                    var head = current.Head.Value ?? TrueTerm;
                    var earlyExit = IsConstant(head);
                    RegoValue? value = null;
                    var rule1 = current;
                    this.EvalTracedQuery(frame, rule1, kk => this.UnifyValues(frame, rule1.Head.Args, args, 0, () => this.EvalBody(frame, rule1.Body.Exprs, 0, kk)), () =>
                        this.EvalTerm(frame, head, v =>
                        {
                            if (value is not null && value != v)
                            {
                                throw Conflict(rule1.Location, this.FunctionConflictMessage(rule1));
                            }

                            value = v;
                            return earlyExit;
                        }));
                    if (value is null)
                    {
                        continue;
                    }

                    if (result is not null && result != value)
                    {
                        throw Conflict(current.Location, this.FunctionConflictMessage(current));
                    }

                    result = value;
                    break;
                }
            }

            if (result is null && node.Values.FirstOrDefault(r => r.Default) is { } defaultRule)
            {
                result = this.EvalDefaultRule(defaultRule);
            }

            return result;
        }
        finally
        {
            this.ExitRule();
        }
    }

    private static bool IsConstant(Term term) => term.Value switch
    {
        NullValue or BooleanValue or NumberValue or StringValue => true,
        ArrayValue a => a.Elements.All(IsConstant),
        SetValue s => s.Elements.All(IsConstant),
        ObjectValue o => o.Items.All(i => IsConstant(i.Key) && IsConstant(i.Value)),
        _ => false,
    };
}
