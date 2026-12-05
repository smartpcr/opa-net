// -----------------------------------------------------------------------
// <copyright file="RefIndices.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/index.go (refTable, refindex, refindices, plugRefs, indexValue,
// bodySkipsIndexing) at commit 7c0ba9d (v1.23.0), Apache-2.0. Ported: equality (`=`, two-operand `==`), naked
// refs, `in` (internal.member_2), wildcard refs (`input.xs[_] == v`), function args, `x := input; x.y == v` and
// the 1.23.0 `and`/`or` operands. Not ported yet: glob.match, startswith/endswith and strings.any_*_match,
// iteration over literals (`some x in {...}`), collection-key memberships, and element locals.

namespace OpaNet.Rego.Compiler.Indexing;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline;

/// <summary>index.go refindex: one constraint on the value at a reference.</summary>
/// <param name="Ref">The reference, as numbered by the build's <see cref="RefTable"/>.</param>
/// <param name="Value">The value, a var meaning "anything defined".</param>
/// <param name="Member">Whether the value at the ref has to be a collection holding <paramref name="Value"/>.</param>
internal sealed record RefIndex(int Ref, AstValue Value, bool Member = false)
{
    public bool IsVar => this.Value is Var;

    /// <summary>index.go isComposite: a value a level's alternatives cannot be keyed on.</summary>
    public bool IsComposite => !RegoText.IsScalar(this.Value);

    public TrieNode InsertInto(TrieNode node, Ref reference) =>
        this.Member ? node.InsertMember(reference, this.Value) : node.Insert(reference, this.Value);
}

/// <summary>index.go refTable: numbers the references one build indexes on, scratch operands included.</summary>
internal sealed class RefTable
{
    private readonly List<Ref> refs = [];
    private readonly SortedDictionary<Ref, int> ids = new(Comparer<Ref>.Create(AstComparer.Compare));

    public int Intern(Ref reference)
    {
        if (!this.ids.TryGetValue(reference, out var id))
        {
            id = this.refs.Count;
            this.refs.Add(reference);
            this.ids[reference] = id;
        }

        return id;
    }

    public Ref Ref(int id) => this.refs[id];
}

/// <summary>index.go refindices: what each rule of a ruleset requires of the references it reads.</summary>
internal sealed class RefIndices
{
    /// <summary>index.go anyValue: the fake var a naked ref expression is indexed under.</summary>
    public static readonly Var AnyValue = new("__any__");

    // index.go maxIndexPaths: `or` expressions multiply out, and past this the nodes cost more than evaluation.
    private const int MaxIndexPaths = 32;

    private static readonly HashSet<string> SkipIndexing = new(StringComparer.Ordinal) { "internal.print", "internal.test_case" };
    private static readonly HashSet<string> RootDocumentNames = new(StringComparer.Ordinal) { "data", "input" };

    private readonly Func<Ref, bool> isVirtual;
    private readonly Dictionary<Rule, List<RefIndex>> rules = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Rule, List<List<List<RefIndex>>>> disjunctions = new(ReferenceEqualityComparer.Instance);
    private readonly List<RefStats> stats = [];

    // Set when these are the indices of one `and`/`or` operand: the enclosing scope's indices, resolvable from
    // inside but not the operand's own. A scratch keeps no statistics; what it finds reaches the rule through Require.
    private readonly List<RefIndex>? outer;

    public RefIndices(Func<Ref, bool> isVirtual, RefTable table, List<RefIndex>? outer = null)
    {
        this.isVirtual = isVirtual;
        this.Table = table;
        this.outer = outer;
    }

    // index.go alternation: what a ref reached by several values costs the rest of a rule's path.
    private enum Alternation
    {
        None,
        Converging,
    }

    public RefTable Table { get; }

    public bool HasDisjunctions(Rule rule) => this.disjunctions.ContainsKey(rule);

    public List<RefIndex> RulesOf(Rule rule) => this.rules.GetValueOrDefault(rule) ?? [];

    /// <summary>term.go Ref.IsGround: every term after the head is ground.</summary>
    public static bool IsGroundRef(Ref reference) => reference.Terms.Skip(1).All(t => RegoText.IsGround(t.Value));

    /// <summary>index.go bodySkipsIndexing: a body holding a print or test-case call, at any depth, is never excluded.</summary>
    public static bool BodySkipsIndexing(Body body)
    {
        var found = false;
        foreach (var expr in body.Exprs)
        {
            if (SkipsIndexing(expr))
            {
                return true;
            }

            if (expr.Terms is Every or Not or LogicalAnd or LogicalOr)
            {
                new AstVisitor(x =>
                {
                    found |= x is Expr e && SkipsIndexing(e);
                    return found;
                }).Walk(expr.Terms);
                if (found)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// index.go refindices.Update: records what <paramref name="expr"/> requires of the rule's input; an expression
    /// that cannot be indexed leaves the indices alone.
    /// </summary>
    public void Update(Rule rule, Expr expr, Dictionary<string, AstValue> values)
    {
        if (expr.With.Count > 0 || expr.Negated)
        {
            return;
        }

        expr = PlugRefs(expr, values);
        switch (expr.Terms)
        {
            case LogicalAnd and:
                this.UpdateLogicalAnd(rule, and, values);
                return;
            case LogicalOr or:
                this.UpdateLogicalOr(rule, or, values);
                return;
            case Term { Value: Ref naked }:
                this.UpdateEq(rule, naked, AnyValue, values);
                return;
            case not CallTerms:
                return;
        }

        var terms = ((CallTerms)expr.Terms).Terms;
        var op = RegoText.Format(terms[0].Value);
        var operands = terms.Count - 1;

        // equal() with a third operand captures its result, and a rule producing `false` still has to be evaluated;
        // the same goes for internal.member_2 with an output.
        if (op == "eq" || (op == "equal" && operands == 2))
        {
            if (!this.TryIndexWildcardRef(rule, terms[1].Value, terms[2].Value, values) &&
                !this.TryIndexWildcardRef(rule, terms[2].Value, terms[1].Value, values))
            {
                this.UpdateEq(rule, terms[1].Value, terms[2].Value, values);
            }
        }
        else if (op == "internal.member_2" && operands == 2)
        {
            this.UpdateMember(rule, terms[1], terms[2], values);
        }
    }

    /// <summary>
    /// index.go refindices.paths: every set of indices that leads to the rule -- the ones that always hold, with
    /// one branch of each disjunction. Past <see cref="MaxIndexPaths"/> the disjunctions are dropped, which only
    /// widens what the index admits.
    /// </summary>
    public List<List<RefIndex>> Paths(Rule rule)
    {
        var unconditional = this.RulesOf(rule);
        var paths = new List<List<RefIndex>> { unconditional };
        foreach (var alts in this.disjunctions.GetValueOrDefault(rule) ?? [])
        {
            if (paths.Count * alts.Count > MaxIndexPaths)
            {
                return [unconditional];
            }

            paths = [.. paths.SelectMany(path => alts.Select(alt => (List<RefIndex>)[.. path, .. alt]))];
        }

        return paths;
    }

    /// <summary>index.go Sorted: the refs indexed on, the ones in more rules first; refs reached by several values last.</summary>
    public List<int> Sorted() =>
        [.. Enumerable.Range(0, this.stats.Count)
            .Where(id => this.stats[id].Count > 0)
            .OrderBy(id => this.stats[id].Alternated)
            .ThenByDescending(id => this.stats[id].Count)
            .ThenBy(id => this.Table.Ref(id).Terms[0].Location, LocationComparer.Instance)
            .ThenBy(id => id)];

    /// <summary>
    /// index.go partition: the refs some rule constrains to a value become trie levels; the rest, only ever
    /// required to be defined, are checked against the candidates instead (see <see cref="RuleIndex"/>).
    /// </summary>
    public (List<int> Levels, List<int> Unvalued) Partition(List<int> sorted)
    {
        var valued = new HashSet<int>();
        var paths = this.rules.Values.Concat(this.disjunctions.Values.SelectMany(d => d.SelectMany(alts => alts)));
        foreach (var ri in paths.SelectMany(p => p))
        {
            if (!ri.IsVar)
            {
                valued.Add(ri.Ref);
            }
        }

        return ([.. sorted.Where(valued.Contains)], [.. sorted.Where(r => !valued.Contains(r))]);
    }

    private static bool SkipsIndexing(Expr expr) =>
        expr.Terms is CallTerms ct && ct.Terms[0].Value is Ref && SkipIndexing.Contains(RegoText.Format(ct.Terms[0].Value));

    // index.go plugRefs: plugs the locals bound to scalars into the refs of expr: `x := "foo"; data.p[x].y == "v"`
    // indexes as `data.p.foo.y == "v"` does. The rule is not modified.
    private static Expr PlugRefs(Expr expr, Dictionary<string, AstValue> constants)
    {
        if (constants.Count == 0)
        {
            return expr;
        }

        switch (expr.Terms)
        {
            case Term t when PlugRef(t, constants) is var g && !ReferenceEquals(g, t):
                return AstCopy.Expr(expr, g);
            case CallTerms ct:
                var plugged = ct.Terms.Select((t, j) => j == 0 ? t : PlugRef(t, constants)).ToList();
                return plugged.Where((t, j) => !ReferenceEquals(t, ct.Terms[j])).Any()
                    ? AstCopy.Expr(expr, new CallTerms(plugged) { Location = ct.Location })
                    : expr;
            default:
                return expr;
        }
    }

    private static Term PlugRef(Term t, Dictionary<string, AstValue> constants)
    {
        if (t.Value is not Ref r)
        {
            return t;
        }

        var changed = false;
        var terms = r.Terms.Select((x, j) =>
        {
            if (j > 0 && x.Value is Var v && constants.TryGetValue(v.Name, out var c) && RegoText.IsScalar(c))
            {
                changed = true;
                return new Term(c) { Location = x.Location };
            }

            return x;
        }).ToList();
        return changed ? new Term(new Ref(terms)) { Location = t.Location } : t;
    }

    // index.go indexValue: scalars, vars and arrays without nested collections or refs.
    private static bool IndexValue(AstValue b, out AstValue value)
    {
        value = b;
        return b switch
        {
            NullValue or BooleanValue or NumberValue or StringValue or Var => true,
            ArrayValue a => a.Elements.All(e => e.Value is not (ArrayValue or ObjectValue or SetValue or Ref
                or ArrayComprehension or ObjectComprehension or SetComprehension)),
            _ => false,
        };
    }

    // index.go updateLogicalAnd: whatever either operand requires, the rule requires. Each operand is indexed
    // against the rule's indices so far, not its sibling's: operand bodies are separate scopes.
    private void UpdateLogicalAnd(Rule rule, LogicalAnd and, Dictionary<string, AstValue> values)
    {
        this.Require(rule, this.Operand(rule, and.Lhs, values));
        this.Require(rule, this.Operand(rule, and.Rhs, values));
    }

    // index.go updateLogicalOr / disjoin: either operand is a way to reach the rule -- unless one has no
    // alternatives, it then being satisfiable by any input at all.
    private void UpdateLogicalOr(Rule rule, LogicalOr or, Dictionary<string, AstValue> values)
    {
        var ops = new[] { this.Operand(rule, or.Lhs, values), this.Operand(rule, or.Rhs, values) };
        if (ops.All(op => op.Count > 0))
        {
            this.Require(rule, [.. ops.SelectMany(op => op)]);
        }
    }

    // index.go require: the rule is only defined if one of alts holds. A lone alternative joins the rule's own
    // indices; several are kept apart for Build to turn into separate paths.
    private void Require(Rule rule, List<List<RefIndex>> alts)
    {
        switch (alts.Count)
        {
            case 0:
                return;
            case 1:
                foreach (var ri in alts[0])
                {
                    this.Insert(rule, ri);
                }

                return;
            default:
                foreach (var ri in alts.SelectMany(a => a))
                {
                    this.Count(ri.Ref);
                }

                if (!this.disjunctions.TryGetValue(rule, out var list))
                {
                    list = [];
                    this.disjunctions[rule] = list;
                }

                list.Add(alts);
                return;
        }
    }

    // index.go operand / indexApart: indexes an operand body apart, so what it requires reaches the rule only
    // through Require. Its bindings are scoped to the body (evalLogicalOperand), so its constants are a copy.
    private List<List<RefIndex>> Operand(Rule rule, Body body, Dictionary<string, AstValue> values)
    {
        var s = new RefIndices(this.isVirtual, this.Table, [.. this.RulesOf(rule), .. this.outer ?? []]);
        var scoped = new Dictionary<string, AstValue>(values, StringComparer.Ordinal);
        foreach (var expr in body.Exprs)
        {
            s.Update(rule, expr, scoped);
        }

        var alts = s.Paths(rule);
        if (alts is [{ Count: 0 }])
        {
            return [];
        }

        // A var scoped to the operand body must not become resolvable from outside (see ResolveVarToRef); that the
        // ref has to be defined still holds.
        return [.. alts.Select(alt => alt.Select(ri => ri.IsVar ? ri with { Value = AnyValue } : ri).ToList())];
    }

    private void UpdateEq(Rule rule, AstValue a, AstValue b, Dictionary<string, AstValue> constants)
    {
        var args = rule.Head.Args;
        if (!this.EqOperandsToRefAndValue(rule, args, a, b, constants))
        {
            this.EqOperandsToRefAndValue(rule, args, b, a, constants);
        }
    }

    // index.go tryIndexWildcardRef: `input.xs[_] == "v"` requires "v" to be a member of input.xs.
    private bool TryIndexWildcardRef(Rule rule, AstValue a, AstValue b, Dictionary<string, AstValue> constants)
    {
        if (a is not Ref aref || this.ResolveRefHead(rule, rule.Head.Args, aref) is not { } r)
        {
            return false;
        }

        var prefix = RegoText.GroundPrefix(r);
        if (prefix.Terms.Count != r.Terms.Count - 1 || !this.IsValidIndexRef(prefix))
        {
            return false;
        }

        AstValue resolved;
        if (b is Var bv)
        {
            resolved = constants.GetValueOrDefault(bv.Name) ?? b;
        }
        else if (!IndexValue(b, out resolved))
        {
            return false;
        }

        if (!RegoText.IsScalar(resolved))
        {
            return false;
        }

        this.Insert(rule, new RefIndex(this.Table.Intern(prefix), resolved, Member: true));
        return true;
    }

    // index.go eqOperandsToRefAndValue. A function operand is stored as the ref `args[n]`, so `f(x) if x == 10`
    // indexes args[0] under 10.
    private bool EqOperandsToRefAndValue(Rule rule, IReadOnlyList<Term> args, AstValue a, AstValue b, Dictionary<string, AstValue> constants)
    {
        switch (a)
        {
            case Var v:
                if (RegoText.IsConstant(b))
                {
                    constants[v.Name] = b;
                }
                else if (b is Var bv && constants.TryGetValue(bv.Name, out var c))
                {
                    constants[v.Name] = c;
                }

                if (!IndexValue(b, out var bval))
                {
                    return false;
                }

                if (this.ResolveVarToRef(this.Resolvable(rule), args, v) is { } vref)
                {
                    this.Insert(rule, new RefIndex(this.Table.Intern(vref), bval));
                    return true;
                }

                return false;

            case Ref r:
                // A ref rooted at a local -- `x := input; x.foo == "bar"` -- indexes as the ref the local aliases.
                if (this.ResolveRefHead(rule, args, r) is not { } resolved || !this.IsValidIndexRef(resolved))
                {
                    return false;
                }

                if (b is Var bvar)
                {
                    b = constants.GetValueOrDefault(bvar.Name) ?? b;
                }
                else if (!IndexValue(b, out b))
                {
                    return false;
                }

                this.Insert(rule, new RefIndex(this.Table.Intern(resolved), b));
                return true;

            default:
                return false;
        }
    }

    // index.go updateMember: `ref in <literal>` or `<value> in ref`.
    private void UpdateMember(Rule rule, Term lhs, Term rhs, Dictionary<string, AstValue> constants)
    {
        if (lhs.Value is Var lvar && this.ResolveVarToRef(this.Resolvable(rule), rule.Head.Args, lvar) is { } lref)
        {
            this.UpdateMemberRefInValue(rule, lref, rhs, constants);
            return;
        }

        this.UpdateMemberValueInRef(rule, lhs.Value, rhs, constants);
    }

    private void UpdateMemberValueInRef(Rule rule, AstValue lval, Term rhs, Dictionary<string, AstValue> constants)
    {
        if (lval is Var lv && constants.TryGetValue(lv.Name, out var c))
        {
            lval = c;
        }

        // A collection would land in the array trie, which tests the value at the ref for equality, not membership.
        if (lval is not Var && !RegoText.IsScalar(lval))
        {
            return;
        }

        var rref = rhs.Value switch
        {
            Ref r => r,
            Var v => this.ResolveVarToRef(this.Resolvable(rule), rule.Head.Args, v),
            _ => null,
        };
        if (rref is null || !this.IsValidIndexRef(rref))
        {
            return;
        }

        this.Insert(rule, new RefIndex(this.Table.Intern(rref), lval, Member: lval is not Var));
    }

    private void UpdateMemberRefInValue(Rule rule, Ref reference, Term rhs, Dictionary<string, AstValue> constants)
    {
        var rval = rhs.Value;
        if (rval is Var rv)
        {
            rval = constants.GetValueOrDefault(rv.Name)
                ?? (AstValue?)this.ResolveVarToRef(this.Resolvable(rule), rule.Head.Args, rv)
                ?? rval;
        }

        // `input.subject in data.groups.g1.members` asks for the collection's values, which only a walk answers.
        IReadOnlyList<AstValue> members = rval switch
        {
            ArrayValue a => [.. a.Elements.Select(e => e.Value)],
            SetValue s => [.. s.Elements.Select(e => e.Value)],
            ObjectValue o => [.. AstComparer.SortedItems(o).Select(i => i.Value.Value)],
            _ => [],
        };

        // A var member lets the ref be anything, which the constant members' entries would drop.
        if (rval is not (ArrayValue or SetValue or ObjectValue) || members.Any(m => m is Var))
        {
            return;
        }

        this.InsertMembers(rule, reference, members);
    }

    // index.go insertMembers: each member of an `in` collection is a value the rule may reach ref by.
    private void InsertMembers(Rule rule, Ref reference, IReadOnlyList<AstValue> members)
    {
        var id = this.Table.Intern(reference);
        if (members.Count < 2)
        {
            foreach (var member in members)
            {
                this.Insert(rule, new RefIndex(id, member));
            }

            return;
        }

        this.Insert(rule, new RefIndex(id, members[0]));
        var list = this.rules[rule];
        var seen = LevelDetail.NewValueMap<bool>();
        var concrete = 0;
        foreach (var other in list.Where(o => o.Ref == id))
        {
            concrete += other.IsVar ? 0 : 1;
            if (!other.Member)
            {
                seen[other.Value] = true;
            }
        }

        foreach (var member in members.Skip(1))
        {
            if (seen.TryAdd(member, true))
            {
                concrete++;
                list.Add(new RefIndex(id, member));
            }
        }

        this.Stat(id).Count += members.Count - 1;
        if (concrete > 1)
        {
            this.Alternate(id);
        }
    }

    // index.go isValidIndexRef: a ground, non-nested ref into input or base (not virtual) data.
    private bool IsValidIndexRef(Ref reference) =>
        reference.Terms[0].Value is Var head && RootDocumentNames.Contains(head.Name) &&
        !reference.Terms.Any(t => t.Value is Ref) &&
        IsGroundRef(reference) &&
        !this.isVirtual(reference);

    // index.go resolveRefHead: a ref rooted at a local resolves to the ref that local aliases, plus the remainder.
    private Ref? ResolveRefHead(Rule rule, IReadOnlyList<Term> args, Ref reference)
    {
        if (reference.Terms[0].Value is not Var head || RootDocumentNames.Contains(head.Name))
        {
            return reference;
        }

        return this.ResolveVarToRef(this.Resolvable(rule), args, head) is { } resolved
            ? new Ref([.. resolved.Terms, .. reference.Terms.Skip(1)])
            : null;
    }

    // index.go resolveVarToRef: `__local2__ = input.foo` was stored as input.foo under the var, so the var resolves
    // back to the ref; function arg vars resolve to `args[n]`.
    private Ref? ResolveVarToRef(IEnumerable<RefIndex> indices, IReadOnlyList<Term> args, Var v)
    {
        foreach (var other in indices)
        {
            if (other.Value is Var ov && ov.Name == v.Name)
            {
                return this.Table.Ref(other.Ref);
            }
        }

        for (var j = 0; j < args.Count; j++)
        {
            if (args[j].Value is Var av && av.Name == v.Name)
            {
                return new Ref([new Term(new Var("args")), new Term(new NumberValue(j.ToString(System.Globalization.CultureInfo.InvariantCulture)))]);
            }
        }

        return null;
    }

    private IEnumerable<RefIndex> Resolvable(Rule rule) => this.outer is null ? this.RulesOf(rule) : this.RulesOf(rule).Concat(this.outer);

    private void Count(int reference) => this.Stat(reference).Count++;

    private void Alternate(int reference)
    {
        var stat = this.Stat(reference);
        stat.Alternated = Alternation.Converging;
    }

    private RefStats Stat(int reference)
    {
        if (this.outer is not null)
        {
            return new RefStats();
        }

        while (this.stats.Count <= reference)
        {
            this.stats.Add(new RefStats());
        }

        return this.stats[reference];
    }

    // index.go insert: a concrete value replaces a "ref is anything" entry for the same ref.
    private void Insert(Rule rule, RefIndex index)
    {
        if (!this.rules.TryGetValue(rule, out var list))
        {
            list = [];
            this.rules[rule] = list;
        }

        var seen = false;
        for (var pos = 0; pos < list.Count; pos++)
        {
            var other = list[pos];
            if (other.Ref != index.Ref)
            {
                continue;
            }

            seen = true;
            if (other.Member == index.Member && RegoText.Equal(other.Value, index.Value))
            {
                return;
            }

            if (!index.IsVar && other.IsVar)
            {
                list[pos] = index;
                return;
            }

            if (!index.IsVar && !other.IsVar)
            {
                this.Alternate(index.Ref);
            }
        }

        if (!seen)
        {
            this.Count(index.Ref);
        }

        list.Add(index);
    }

    private sealed class RefStats
    {
        public int Count { get; set; }

        public Alternation Alternated { get; set; }
    }
}
