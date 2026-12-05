// -----------------------------------------------------------------------
// <copyright file="EvalContext.Calls.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/eval.go (evalCall, evalBuiltin, evalWith, buildComprehensionCache,
// evalEvery) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Runtime;

using System.Collections.Immutable;
using OpaNet.Rego.Ast;

/// <content>Calls, builtins, <c>with</c> modifiers, comprehensions and <c>every</c>.</content>
internal sealed partial class EvalContext
{
    private static string? RefName(Term term) => term.Value switch
    {
        Var v => v.Name,
        Ref r when r.Terms[0].Value is Var head && r.Terms.Skip(1).All(t => t.Value is StringValue) =>
            string.Join('.', r.Terms.Skip(1).Select(t => ((StringValue)t.Value).Value).Prepend(head.Name)),
        _ => null,
    };

    private static ImmutableArray<string> DataPath(string name) => [.. name.Split('.').Skip(1)];

    private Compiler.Pipeline.RuleTreeNode? FunctionNode(string name)
    {
        if (!name.StartsWith("data.", StringComparison.Ordinal))
        {
            return null;
        }

        var node = this.DataRoot;
        foreach (var segment in DataPath(name))
        {
            node = node?.Child(new StringValue(segment));
        }

        return node is not null && IsFunctionNode(node) ? node : null;
    }

    private int Arity(string name, Term op)
    {
        if (this.FunctionNode(name) is { } node)
        {
            return node.Values[0].Head.Args.Count;
        }

        var reference = op.Value as Ref ?? new Ref([op]);
        return this.evaluator.Policy.Context.GetArity(reference);
    }

    /// <summary>A call expression: a <c>false</c> result fails it unless an output operand captures the result.</summary>
    private bool EvalCall(Dictionary<string, RegoValue> frame, IReadOnlyList<Term> terms, Location? location, Func<bool> k)
    {
        var name = RefName(terms[0]) ?? throw Internal(location, "unsupported call operator");
        if (!this.mocks.ContainsKey(name) && name is "eq" or "assign" && terms.Count == 3)
        {
            return this.Unify(frame, terms[1], terms[2], k);
        }

        var arity = this.Arity(name, terms[0]);
        var operands = terms.Count - 1;
        var inputs = arity >= 0 && arity < operands ? arity : operands;
        var output = inputs < operands ? terms[inputs + 1] : null;
        var args = terms.Skip(1).Take(inputs).ToList();
        if (this.IsRelation(name))
        {
            return this.EvalTerms(frame, args, 0, new RegoValue[inputs], values =>
                this.InvokeRelation(name, values, location).Any(result =>
                    output is null ? !IsFalse(result) && k() : this.UnifyValue(frame, output, result, k)));
        }

        return this.EvalTerms(frame, args, 0, new RegoValue[inputs], values =>
            this.Invoke(name, values, location) is { } result
            && (output is null ? !IsFalse(result) && k() : this.UnifyValue(frame, output, result, k)));
    }

    private bool EvalCallValue(Dictionary<string, RegoValue> frame, IReadOnlyList<Term> terms, Location? location, Func<RegoValue, bool> k)
    {
        var name = RefName(terms[0]) ?? throw Internal(location, "unsupported call operator");
        var args = terms.Skip(1).ToList();
        if (this.IsRelation(name))
        {
            return this.EvalTerms(frame, args, 0, new RegoValue[args.Count], values => this.InvokeRelation(name, values, location).Any(k));
        }

        return this.EvalTerms(frame, args, 0, new RegoValue[args.Count], values =>
            this.Invoke(name, values, location) is { } result && k(result));
    }

    // The call resolves to a relation builtin (e.g. walk): directly, or as the function replacement of a `with`
    // mock. A replacement is evaluated with no mocks active, so it resolves to its own function or builtin.
    private bool IsRelation(string name)
    {
        if (this.mocks.TryGetValue(name, out var mock))
        {
            if (mock.Function is null)
            {
                return false;
            }

            name = mock.Function;
        }

        return this.FunctionNode(name) is null && this.evaluator.Builtins.TryGet(name, out var builtin) && builtin is IRelationBuiltin;
    }

    // Results are collected inside the builtin error handling, then enumerated; a failed call has none.
    private IReadOnlyList<RegoValue> InvokeRelation(string name, RegoValue[] args, Location? location)
    {
        if (this.mocks.TryGetValue(name, out var mock))
        {
            return this.WithoutMocks(() => this.InvokeRelation(mock.Function!, args, location));
        }

        IReadOnlyList<RegoValue> results = [];
        this.InvokeBuiltin(name, args, location, (builtin, context) =>
        {
            results = ((IRelationBuiltin)builtin).Enumerate(context, args).ToList();
            return RegoBoolean.True;
        });
        return results;
    }

    // OPA evalCall pushes an empty functionMocks frame around the replacement call: the replacement sees no
    // active mock (neither the one it replaces nor any outer one), so its calls reach the originals.
    private T WithoutMocks<T>(Func<T> call)
    {
        var outer = (this.mocks, this.cache);
        (this.mocks, this.cache) = (ImmutableDictionary.Create<string, Mock>(StringComparer.Ordinal), new EvalCache());
        try
        {
            return call();
        }
        finally
        {
            (this.mocks, this.cache) = outer;
        }
    }

    private RegoValue? Invoke(string name, RegoValue[] args, Location? location)
    {
        if (this.mocks.TryGetValue(name, out var mock))
        {
            return mock.Value ?? this.WithoutMocks(() => this.Invoke(mock.Function!, args, location));
        }

        if (this.FunctionNode(name) is { } node)
        {
            return this.EvalFunction(node, args, location);
        }

        return this.InvokeBuiltin(name, args, location);
    }

    private RegoValue? InvokeBuiltin(string name, RegoValue[] args, Location? location,
                                     Func<IBuiltinImplementation, BuiltinContext, RegoValue?>? call = null)
    {
        if (this.token.IsCancellationRequested)
        {
            throw Evaluator.Cancelled();
        }

        if (!this.evaluator.Builtins.TryGet(name, out var builtin))
        {
            throw new RegoEvalException(RegoEvalException.BuiltinErrorCode, $"{name}: builtin not implemented", location);
        }

        this.BuiltinCalls++;
        RegoValue? result;
        try
        {
            var context = this.builtinContext.WithCallSite(location);
            result = call is null ? builtin.Invoke(context, args) : call(builtin, context);
        }
        catch (OperationCanceledException ex) when (this.token.IsCancellationRequested)
        {
            throw Evaluator.Cancelled(ex);
        }
        catch (BuiltinException ex)
        {
            RuntimeInstruments.BuiltinFailed(name);
            result = this.BuiltinError(new RegoEvalException(ex.Code, $"{name}: {ex.Message}", location, ex));
        }
        // An OperationCanceledException not caused by the evaluation token (e.g. an HttpClient
        // timeout) is a builtin failure, not caller cancellation.
        catch (Exception ex) when (ex is not RegoEvalException)
        {
            RuntimeInstruments.BuiltinFailed(name);
            result = this.BuiltinError(new RegoEvalException(RegoEvalException.BuiltinErrorCode, $"{name}: {ex.Message}", location, ex));
        }

        if (this.token.IsCancellationRequested)
        {
            throw Evaluator.Cancelled();
        }

        return result;
    }

    // Without strict builtin errors a failing builtin call is undefined (OPA evalBuiltin).
    private RegoValue? BuiltinError(RegoEvalException error) =>
        this.options.StrictBuiltinErrors ? throw error : null;

    /// <summary>OPA <c>evalWith</c>: evaluates <paramref name="expr"/> with its modifiers applied.</summary>
    private bool EvalWith(Dictionary<string, RegoValue> frame, Expr expr, Func<bool> k)
    {
        var newInput = this.input;
        var newOverrides = this.dataOverrides;
        var newMocks = this.mocks;
        foreach (var with in expr.With)
        {
            var target = RefName(with.Target) ?? throw Internal(with.Location, "unsupported with target");
            if (target == "input" || target.StartsWith("input.", StringComparison.Ordinal))
            {
                if (this.EvalFirst(frame, with.Value) is not { } value)
                {
                    return false;
                }

                newInput = Upsert(newInput, target.Split('.').AsSpan(1), value);
            }
            else if ((target == "data" || target.StartsWith("data.", StringComparison.Ordinal)) && this.FunctionNode(target) is null)
            {
                if (this.EvalFirst(frame, with.Value) is not { } value)
                {
                    return false;
                }

                newOverrides = AddOverride(newOverrides, DataPath(target), value);
            }
            else if (RefName(with.Value) is { } replacement
                     && (this.FunctionNode(replacement) is not null || this.evaluator.Builtins.Contains(replacement)))
            {
                newMocks = newMocks.SetItem(target, new Mock(null, replacement));
            }
            else
            {
                if (this.EvalFirst(frame, with.Value) is not { } value)
                {
                    return false;
                }

                newMocks = newMocks.SetItem(target, new Mock(value, null));
            }
        }

        var outer = (this.input, this.dataOverrides, this.mocks, this.cache);
        var inner = (newInput, newOverrides, newMocks, new EvalCache());
        (this.input, this.dataOverrides, this.mocks, this.cache) = inner;
        try
        {
            return this.EvalExprNoWith(frame, expr, () =>
            {
                (this.input, this.dataOverrides, this.mocks, this.cache) = outer;
                try
                {
                    return k();
                }
                finally
                {
                    (this.input, this.dataOverrides, this.mocks, this.cache) = inner;
                }
            });
        }
        finally
        {
            (this.input, this.dataOverrides, this.mocks, this.cache) = outer;
        }
    }

    // An override below an existing one (e.g. `with data as {...} with data.x as 1`) is merged into it, since lookups
    // stop at the shallowest overridden path.
    private static ImmutableList<(ImmutableArray<string> Path, RegoValue Value)> AddOverride(
        ImmutableList<(ImmutableArray<string> Path, RegoValue Value)> overrides, ImmutableArray<string> path, RegoValue value)
    {
        for (var i = overrides.Count - 1; i >= 0; i--)
        {
            var (prefix, existing) = overrides[i];
            if (prefix.Length < path.Length && path.AsSpan()[..prefix.Length].SequenceEqual(prefix.AsSpan()))
            {
                return overrides.Add((prefix, Upsert(existing, path.AsSpan()[prefix.Length..], value)));
            }
        }

        return overrides.Add((path, value));
    }

    private bool EvalComprehension(Dictionary<string, RegoValue> frame, Term term, Func<RegoValue, bool> k)
    {
        RegoValue result;
        this.EnterRule(term.Location);
        try
        {
            result = this.evaluator.Policy.ComprehensionIndices.TryGetValue(term, out var index)
                     && index.Keys.All(key => key.Value is Var v && frame.ContainsKey(v.Name))
                ? this.EvalIndexedComprehension(frame, term, index.Keys.Select(key => ((Var)key.Value).Name).ToList())
                : this.Collect(frame, term.Value, null)[RegoNull.Instance];
        }
        finally
        {
            this.ExitRule();
        }

        return k(result);
    }

    // OPA buildComprehensionCache: evaluate the body once with the key variables unbound, group the outputs by key
    // values and answer later evaluations from the groups. Other outer variables the body reads are part of the cache
    // identity, so the groups are never reused under different bindings.
    private RegoValue EvalIndexedComprehension(Dictionary<string, RegoValue> frame, Term term, List<string> keys)
    {
        var outerVars = new SortedSet<string>(StringComparer.Ordinal);
        CollectVars(term.Value, outerVars);
        var context = new RegoArray(outerVars.Where(v => !keys.Contains(v) && frame.ContainsKey(v)).Select(v => frame[v]));
        var keyValues = new RegoArray(keys.Select(key => frame[key]));
        if (!this.cache.Comprehensions.TryGetValue((term, context), out var groups))
        {
            var saved = keys.Select(key => frame[key]).ToList();
            keys.ForEach(key => frame.Remove(key));
            try
            {
                groups = this.Collect(frame, term.Value, keys);
            }
            finally
            {
                for (var i = 0; i < keys.Count; i++)
                {
                    frame[keys[i]] = saved[i];
                }
            }

            this.cache.Comprehensions[(term, context)] = groups;
        }
        else
        {
            this.CacheHits++;
        }

        return groups.TryGetValue(keyValues, out var found) ? found : Empty(term.Value);
    }

    private static RegoValue Empty(AstValue comprehension) => comprehension switch
    {
        ArrayComprehension => RegoArray.Empty,
        SetComprehension => RegoSet.Empty,
        _ => RegoObject.Empty,
    };

    /// <summary>Evaluates a comprehension, grouped by the values of <paramref name="keys"/> (one group when null).</summary>
    private Dictionary<RegoValue, RegoValue> Collect(Dictionary<string, RegoValue> frame, AstValue comprehension, List<string>? keys)
    {
        var groups = new Dictionary<RegoValue, List<RegoValue>>();
        var (body, outputs) = comprehension switch
        {
            ArrayComprehension a => (a.Body, new[] { a.Term }),
            SetComprehension s => (s.Body, new[] { s.Term }),
            ObjectComprehension o => (o.Body, new[] { o.Key, o.Value }),
            _ => throw Internal(null, "not a comprehension"),
        };
        this.EvalTracedQuery(frame, body, kk => this.EvalBody(frame, body.Exprs, 0, kk), () => this.EvalTerms(frame, outputs, 0, new RegoValue[outputs.Length], values =>
        {
            RegoValue group = keys is null ? RegoNull.Instance : new RegoArray(keys.Select(key => frame[key]));
            if (!groups.TryGetValue(group, out var items))
            {
                groups[group] = items = [];
            }

            items.AddRange(values);
            return false;
        }));

        var result = new Dictionary<RegoValue, RegoValue>();
        if (keys is null && groups.Count == 0)
        {
            groups[RegoNull.Instance] = [];
        }

        foreach (var (group, items) in groups)
        {
            result[group] = comprehension switch
            {
                ArrayComprehension => new RegoArray(items),
                SetComprehension => new RegoSet(items),
                _ => BuildObject(items, body.Exprs.FirstOrDefault()?.Location),
            };
        }

        return result;
    }

    private static RegoObject BuildObject(List<RegoValue> pairs, Location? location)
    {
        var obj = RegoObject.Empty;
        for (var i = 0; i < pairs.Count; i += 2)
        {
            if (obj.Get(pairs[i]) is { } existing && existing != pairs[i + 1])
            {
                throw Conflict(location, ObjectKeyConflictMessage);
            }

            obj = obj.SetItem(pairs[i], pairs[i + 1]);
        }

        return obj;
    }

    private static void CollectVars(object? node, ISet<string> vars)
    {
        switch (node)
        {
            case Term t:
                CollectVars(t.Value, vars);
                break;
            case Var v:
                vars.Add(v.Name);
                break;
            case Ref r:
                r.Terms.ToList().ForEach(t => CollectVars(t, vars));
                break;
            case Call c:
                c.Terms.Skip(1).ToList().ForEach(t => CollectVars(t, vars));
                break;
            case ArrayValue a:
                a.Elements.ToList().ForEach(t => CollectVars(t, vars));
                break;
            case SetValue s:
                s.Elements.ToList().ForEach(t => CollectVars(t, vars));
                break;
            case ObjectValue o:
                o.Items.ToList().ForEach(i => { CollectVars(i.Key, vars); CollectVars(i.Value, vars); });
                break;
            case ArrayComprehension ac:
                CollectVars(ac.Term, vars);
                CollectVars(ac.Body, vars);
                break;
            case SetComprehension sc:
                CollectVars(sc.Term, vars);
                CollectVars(sc.Body, vars);
                break;
            case ObjectComprehension oc:
                CollectVars(oc.Key, vars);
                CollectVars(oc.Value, vars);
                CollectVars(oc.Body, vars);
                break;
            case Body b:
                foreach (var expr in b.Exprs)
                {
                    CollectVars(expr.Terms, vars);
                    expr.With.ToList().ForEach(w => CollectVars(w.Value, vars));
                }

                break;
            case CallTerms ct:
                ct.Terms.Skip(1).ToList().ForEach(t => CollectVars(t, vars));
                break;
            case Every ev:
                CollectVars(ev.Domain, vars);
                CollectVars(ev.Body, vars);
                break;
            case Not n:
                CollectVars(n.Body, vars);
                break;
            case LogicalAnd and:
                CollectVars(and.Lhs, vars);
                CollectVars(and.Rhs, vars);
                break;
            case LogicalOr or:
                CollectVars(or.Lhs, vars);
                CollectVars(or.Rhs, vars);
                break;
        }
    }

    /// <summary>OPA <c>evalEvery</c>: the body must hold for every element of the domain.</summary>
    private bool EvalEvery(Dictionary<string, RegoValue> frame, Every every, Func<bool> k) =>
        this.EvalTerm(frame, every.Domain, domain =>
        {
            // OPA evalEvery: a domain that is not a collection fails rather than holding vacuously.
            if (domain is not (RegoObject or RegoArray or RegoSet))
            {
                return false;
            }

            foreach (var (key, value) in Children(domain))
            {
                this.CheckCancelled();
                var holds = false;
                Func<bool> bindValue = () => this.UnifyValue(frame, every.Value, value, () =>
                {
                    holds = this.EvalLogicalOperand(frame, every.Body);
                    return true;
                });
                if (every.Key is { } keyTerm)
                {
                    this.UnifyValue(frame, keyTerm, key, bindValue);
                }
                else
                {
                    bindValue();
                }

                if (!holds)
                {
                    return false;
                }
            }

            return k();
        });
}
