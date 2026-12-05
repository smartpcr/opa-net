// -----------------------------------------------------------------------
// <copyright file="RefIndices.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/index.go (refTable, refindex, refindices, plugRefs, indexValue,
// bodySkipsIndexing, iteration, membership) at commit 7c0ba9d (v1.23.0), Apache-2.0. Ported: equality (`=`,
// two-operand `==`), naked refs, `in` (internal.member_2), wildcard refs (`input.xs[_] == v`), function args,
// `x := input; x.y == v`, the 1.23.0 `and`/`or` operands, iteration over literals (`some x in {...}`), element
// locals (`s := input.xs[_]`) and collection-key memberships (`data.g.members[input.subject]`). Not ported yet:
// glob.match, startswith/endswith and strings.any_*_match.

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

/// <summary>
/// index.go membership: the value at <paramref name="Key"/> has to be a key of one of <paramref name="Collections"/>
/// -- any element of it, when <paramref name="Each"/>. A lookup asks the collections rather than the trie.
/// </summary>
internal sealed record Membership(Ref Key, IReadOnlyList<Ref> Collections, bool Each)
{
    public bool SameAs(Membership other) =>
        RegoText.Equal(this.Key, other.Key) && this.Each == other.Each &&
        this.Collections.Count == other.Collections.Count &&
        this.Collections.Zip(other.Collections).All(p => RegoText.Equal(p.First, p.Second));
}

/// <summary>index.go iteration: a literal some locals iterate, key and value position by position.</summary>
internal sealed class Iteration
{
    public List<AstValue> Keys { get; } = [];

    public List<AstValue> Values { get; } = [];
}

/// <summary>index.go binding: which iteration a local takes part in, and as its key or its value.</summary>
internal sealed record Binding(Iteration It, bool Key)
{
    public AstValue At(int pos) => this.Key ? this.It.Keys[pos] : this.It.Values[pos];
}

/// <summary>index.go refindices: what each rule of a ruleset requires of the references it reads.</summary>
internal sealed class RefIndices
{
    /// <summary>index.go anyValue: the fake var a naked ref expression is indexed under.</summary>
    public static readonly Var AnyValue = new("__any__");

    // index.go maxIndexPaths: `or` expressions multiply out, and past this the nodes cost more than evaluation.
    private const int MaxIndexPaths = 32;

    // index.go maxDomainExpansion: how many times one expression is indexed over the literals its locals iterate.
    private const int MaxDomainExpansion = 4096;

    private static readonly HashSet<string> SkipIndexing = new(StringComparer.Ordinal) { "internal.print", "internal.test_case" };
    private static readonly HashSet<string> RootDocumentNames = new(StringComparer.Ordinal) { "data", "input" };

    private readonly Func<Ref, bool> isVirtual;
    private readonly Dictionary<Rule, List<RefIndex>> rules = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Rule, List<List<List<RefIndex>>>> disjunctions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Rule, List<Membership>> memberships = new(ReferenceEqualityComparer.Instance);
    private readonly List<RefStats> stats = [];

    // Set when these are the indices of one `and`/`or` operand: the enclosing scope's indices, resolvable from
    // inside but not the operand's own. A scratch keeps no statistics; what it finds reaches the rule through Require.
    private readonly List<RefIndex>? outer;

    // For the rule being indexed: the locals bound by iterating a literal, `x = {"a", "b"}[_]`, and the locals
    // bound to an element of a collection in input or base data, `x = input.subjects[_]`.
    private readonly Dictionary<string, Binding> domains;
    private readonly Dictionary<string, Ref> elements;

    public RefIndices(Func<Ref, bool> isVirtual, RefTable table)
        : this(isVirtual, table, null, null, null)
    {
    }

    private RefIndices(Func<Ref, bool> isVirtual, RefTable table, List<RefIndex>? outer, Dictionary<string, Binding>? domains, Dictionary<string, Ref>? elements)
    {
        this.isVirtual = isVirtual;
        this.Table = table;
        this.outer = outer;
        this.domains = domains is null ? new(StringComparer.Ordinal) : new(domains, StringComparer.Ordinal);
        this.elements = elements is null ? new(StringComparer.Ordinal) : new(elements, StringComparer.Ordinal);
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

    public List<Membership> MembershipsOf(Rule rule) => this.memberships.GetValueOrDefault(rule) ?? [];

    /// <summary>Forgets the iteration and element locals of the rule indexed last: they are scoped to its body.</summary>
    public void ResetRuleScope()
    {
        this.domains.Clear();
        this.elements.Clear();
    }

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
        if (this.IterationOf(expr) is { } it)
        {
            this.UpdateIteration(rule, expr, it, values);
            return;
        }

        switch (expr.Terms)
        {
            case LogicalAnd and:
                this.UpdateLogicalAnd(rule, and, values);
                return;
            case LogicalOr or:
                this.UpdateLogicalOr(rule, or, values);
                return;
            case Term { Value: Ref naked }:
                // `data.groups.g1.members[input.subject]` constrains its last term to the keys of the collection at
                // the ground prefix, which is more than "is defined".
                if (!this.UpdateCollectionKey(rule, naked))
                {
                    this.UpdateEq(rule, naked, AnyValue, values);
                }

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
        foreach (var op in new[] { this.Operand(rule, and.Lhs, values), this.Operand(rule, and.Rhs, values) })
        {
            this.Require(rule, op.Alts);
            foreach (var m in op.Memberships)
            {
                this.RecordMembership(rule, m);
            }
        }
    }

    private void UpdateLogicalOr(Rule rule, LogicalOr or, Dictionary<string, AstValue> values) =>
        this.Disjoin(rule, [this.Operand(rule, or.Lhs, values), this.Operand(rule, or.Rhs, values)]);

    // index.go disjoin: one of ops has to hold. Their alternatives are the rule's -- unless one has none, it then
    // being satisfiable by any input at all -- and a key every operand has a membership on needs one of their
    // collections.
    private void Disjoin(Rule rule, IReadOnlyList<OperandResult> ops)
    {
        if (ops.All(op => op.Alts.Count > 0))
        {
            this.Require(rule, [.. ops.SelectMany(op => op.Alts)]);
        }

        foreach (var m in ops[0].Memberships)
        {
            var collections = new List<Ref>(m.Collections);
            foreach (var op in ops.Skip(1))
            {
                var match = op.Memberships.FirstOrDefault(o => RegoText.Equal(o.Key, m.Key) && o.Each == m.Each);
                if (match is null)
                {
                    collections = null;
                    break;
                }

                collections.AddRange(match.Collections);
            }

            if (collections is not null)
            {
                this.RecordMembership(rule, m with { Collections = collections });
            }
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
    // through Require and RecordMembership. Its bindings are scoped to the body (evalLogicalOperand), so its
    // constants are a copy.
    private OperandResult Operand(Rule rule, Body body, Dictionary<string, AstValue> values) =>
        this.IndexApart(rule, this.domains, s =>
        {
            var scoped = new Dictionary<string, AstValue>(values, StringComparer.Ordinal);
            foreach (var expr in body.Exprs)
            {
                s.Update(rule, expr, scoped);
            }
        });

    private OperandResult IndexApart(Rule rule, Dictionary<string, Binding> scopeDomains, Action<RefIndices> update)
    {
        var s = new RefIndices(this.isVirtual, this.Table, [.. this.RulesOf(rule), .. this.outer ?? []], scopeDomains, this.elements);
        update(s);

        var alts = s.Paths(rule);
        if (alts is [{ Count: 0 }])
        {
            return new OperandResult([], s.MembershipsOf(rule));
        }

        // A var scoped to the operand body must not become resolvable from outside (see ResolveVarToRef); that the
        // ref has to be defined still holds.
        return new OperandResult(
            [.. alts.Select(alt => alt.Select(ri => ri.IsVar ? ri with { Value = AnyValue } : ri).ToList())],
            s.MembershipsOf(rule));
    }

    // index.go iterationOf: an iteration a local of expr takes part in, provided the combinations of positions of
    // every iteration expr uses are few enough to index one by one. `y = x` is recorded, not expanded.
    private Iteration? IterationOf(Expr expr)
    {
        if (this.domains.Count == 0 || IsLocalAlias(expr))
        {
            return null;
        }

        var its = new List<Iteration>();
        var product = 1;
        AstVisitor.WalkVars(expr, v =>
        {
            if (this.domains.TryGetValue(v.Name, out var b) && !its.Contains(b.It))
            {
                its.Add(b.It);
                product = Math.Min(product * b.It.Keys.Count, MaxDomainExpansion + 1);
            }
        });

        return its.Count == 0 || product > MaxDomainExpansion ? null : its[0];
    }

    private static bool IsLocalAlias(Expr expr) =>
        AstCopy.IsEquality(expr) && AstCopy.Operand(expr, 0)?.Value is Var && AstCopy.Operand(expr, 1)?.Value is Var;

    // index.go updateIteration: expr as the `or` of it at each of its positions, every local taking part in it
    // replaced by its key or value there: `some x in {"a", "b"}; input.y == x` as `input.y == "a" or input.y == "b"`.
    private void UpdateIteration(Rule rule, Expr expr, Iteration it, Dictionary<string, AstValue> values)
    {
        var rest = this.domains.Where(d => d.Value.It != it).ToDictionary(StringComparer.Ordinal);
        var scoped = new Dictionary<string, AstValue>(values, StringComparer.Ordinal);
        var ops = new List<OperandResult>(it.Keys.Count);
        for (var pos = 0; pos < it.Keys.Count; pos++)
        {
            foreach (var (v, b) in this.domains)
            {
                if (b.It == it)
                {
                    scoped[v] = b.At(pos);
                }
            }

            ops.Add(this.IndexApart(rule, rest, s => s.Update(rule, expr, scoped)));
        }

        this.Disjoin(rule, ops);
    }

    // index.go recordIteration: v and the key next to it iterate a literal, if src is `c[k]` with c a literal
    // (or a local bound to one). Locals are only bound to scalars.
    private void RecordIteration(Var v, AstValue src, Dictionary<string, AstValue> constants)
    {
        if (src is not Ref { Terms: [var head, { Value: Var k }] })
        {
            return;
        }

        var coll = head.Value is Var hv ? constants.GetValueOrDefault(hv.Name) : head.Value;
        var it = new Iteration();
        switch (coll)
        {
            case SetValue s:
                foreach (var t in s.Elements.Select(e => e.Value).Order(Comparer<AstValue>.Create((x, y) => AstComparer.Compare(x, y))))
                {
                    it.Keys.Add(t);
                    it.Values.Add(t);
                }

                break;
            case ArrayValue a:
                for (var j = 0; j < a.Elements.Count; j++)
                {
                    it.Keys.Add(new NumberValue(j.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    it.Values.Add(a.Elements[j].Value);
                }

                break;
            case ObjectValue o:
                foreach (var item in AstComparer.SortedItems(o))
                {
                    it.Keys.Add(item.Key.Value);
                    it.Values.Add(item.Value.Value);
                }

                break;
            default:
                return;
        }

        if (it.Keys.Count == 0 || !it.Keys.All(RegoText.IsScalar))
        {
            return;
        }

        this.domains[k.Name] = new Binding(it, Key: true);
        if (it.Values.All(RegoText.IsScalar))
        {
            this.domains[v.Name] = new Binding(it, Key: false);
        }
    }

    // index.go recordElement: v is bound to an element of the collection at a ref, `v = input.subjects[_]`.
    private void RecordElement(Rule rule, Var v, AstValue src)
    {
        if (src is not Ref { Terms.Count: >= 2 } r || r.Terms[^1].Value is not Var)
        {
            return;
        }

        var coll = this.ResolveRefHead(rule, rule.Head.Args, new Ref([.. r.Terms.SkipLast(1)]));
        if (coll is not null && this.IsValidIndexRef(coll))
        {
            this.elements[v.Name] = coll;
        }
    }

    // index.go updateCollectionKey: `data.groups.g1[input.subject]` needs input.subject to be a key of
    // data.groups.g1, which gather asks the collection.
    private bool UpdateCollectionKey(Rule rule, Ref reference)
    {
        if (reference.Terms.Count < 2 || reference.Terms[0].Value is not Var { Name: "data" })
        {
            return false;
        }

        var prefix = new Ref([.. reference.Terms.SkipLast(1)]);
        if (!IsGroundRef(prefix) || this.isVirtual(prefix))
        {
            return false;
        }

        var (keyRef, each) = this.KeyRefOf(rule, reference.Terms[^1]);
        if (keyRef is null || this.isVirtual(keyRef))
        {
            return false;
        }

        this.RecordMembership(rule, new Membership(keyRef, [prefix], each));
        return true;
    }

    // index.go keyRefOf: the ref the term a collection is keyed by stands for.
    private (Ref? Key, bool Each) KeyRefOf(Rule rule, Term term) => term.Value switch
    {
        Ref r when IsGroundRef(r) && !this.isVirtual(r) => (r, false),
        Var v when this.elements.TryGetValue(v.Name, out var coll) => (coll, true),
        Var v => (this.ResolveVarToRef(this.Resolvable(rule), rule.Head.Args, v), false),
        _ => (null, false),
    };

    private void RecordMembership(Rule rule, Membership m)
    {
        if (!this.memberships.TryGetValue(rule, out var list))
        {
            list = [];
            this.memberships[rule] = list;
        }

        if (list.Any(m.SameAs))
        {
            return;
        }

        list.Add(m);
        this.Count(this.Table.Intern(m.Key));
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
                else
                {
                    // `y := x` binds y to x's constant, x's place in an iteration, or the collection x is an element of.
                    if (b is Var bv)
                    {
                        if (constants.TryGetValue(bv.Name, out var c))
                        {
                            constants[v.Name] = c;
                        }

                        if (this.domains.TryGetValue(bv.Name, out var d))
                        {
                            this.domains[v.Name] = d;
                        }

                        if (this.elements.TryGetValue(bv.Name, out var e))
                        {
                            this.elements[v.Name] = e;
                        }
                    }

                    this.RecordIteration(v, b, constants);
                    this.RecordElement(rule, v, b);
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

                // `s := input.subjects[_]; s == "admin"` is `input.subjects[_] == "admin"`.
                if (this.elements.TryGetValue(v.Name, out var coll) && RegoText.IsScalar(bval))
                {
                    this.Insert(rule, new RefIndex(this.Table.Intern(coll), bval, Member: true));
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

    // index.go operand: the ways an operand can be satisfied (none: nothing about it could be indexed), and the
    // memberships that hold whichever way it is.
    private sealed record OperandResult(List<List<RefIndex>> Alts, List<Membership> Memberships);

    private sealed class RefStats
    {
        public int Count { get; set; }

        public Alternation Alternated { get; set; }
    }
}
