// -----------------------------------------------------------------------
// <copyright file="QueryLocations.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Syntax;

/// <summary>
/// Rebases locations produced by parsing a query inside the synthetic wrapper module of
/// <see cref="RegoEngine.Prepare"/> so diagnostics and expression locations are relative to the caller's query text,
/// as OPA's <c>ast.ParseBody</c> reports them. The wrapper prefix is whole ASCII lines, so only the row, byte offset
/// and UTF-16 span shift; columns are unchanged.
/// </summary>
internal sealed class QueryLocations(string file, string prefix)
{
    private readonly int rows = prefix.Count(c => c == '\n');
    private readonly int length = prefix.Length;

    public Location? Map(Location? location) =>
        location is null || location.File != file
            ? location
            : location with { Row = Math.Max(1, location.Row - this.rows), Offset = Math.Max(0, location.Offset - this.length) };

    public Diagnostic Map(Diagnostic diagnostic) => diagnostic with
    {
        Location = this.Map(diagnostic.Location),
        Span = diagnostic.Span is { } span ? this.Map(span) : null,
    };

    private TextSpan Map(TextSpan span)
    {
        var start = Math.Max(0, span.Start - this.length);
        return TextSpan.FromBounds(start, Math.Max(start, span.End - this.length));
    }

    public Body Map(Body body) => new([.. body.Exprs.Select(this.Map)]);

    public Expr Map(Expr e)
    {
        AstNode terms = e.Terms switch
        {
            Term t => this.Map(t),
            CallTerms ct => new CallTerms([.. ct.Terms.Select(this.Map)]) { Location = this.Map(ct.Location) },
            SomeDecl sd => new SomeDecl { Symbols = [.. sd.Symbols.Select(this.Map)], Location = this.Map(sd.Location) },
            Every ev => new Every
            {
                Key = ev.Key is null ? null : this.Map(ev.Key),
                Value = this.Map(ev.Value),
                Domain = this.Map(ev.Domain),
                Body = this.Map(ev.Body),
                Location = this.Map(ev.Location),
            },
            Not n => new Not { Body = this.Map(n.Body), ExplicitBody = n.ExplicitBody, Location = this.Map(n.Location) },
            LogicalAnd la => new LogicalAnd { Lhs = this.Map(la.Lhs), Rhs = this.Map(la.Rhs), ExplicitLhs = la.ExplicitLhs, ExplicitRhs = la.ExplicitRhs, Location = this.Map(la.Location) },
            LogicalOr lo => new LogicalOr { Lhs = this.Map(lo.Lhs), Rhs = this.Map(lo.Rhs), ExplicitLhs = lo.ExplicitLhs, ExplicitRhs = lo.ExplicitRhs, Location = this.Map(lo.Location) },
            _ => e.Terms,
        };
        return new Expr
        {
            Index = e.Index,
            Negated = e.Negated,
            Generated = e.Generated,
            FromAssignment = e.FromAssignment,
            Terms = terms,
            With = [.. e.With.Select(w => new With { Target = this.Map(w.Target), Value = this.Map(w.Value), Location = this.Map(w.Location) })],
            Location = this.Map(e.Location),
        };
    }

    public Term Map(Term t)
    {
        AstValue value = t.Value switch
        {
            ArrayComprehension ac => new ArrayComprehension(this.Map(ac.Term), this.Map(ac.Body)),
            SetComprehension sc => new SetComprehension(this.Map(sc.Term), this.Map(sc.Body)),
            ObjectComprehension oc => new ObjectComprehension(this.Map(oc.Key), this.Map(oc.Value), this.Map(oc.Body)),
            Ref r => new Ref([.. r.Terms.Select(this.Map)]),
            ArrayValue a => new ArrayValue([.. a.Elements.Select(this.Map)]),
            SetValue s => new SetValue([.. s.Elements.Select(this.Map)]),
            ObjectValue o => new ObjectValue([.. o.Items.Select(i => new ObjectItem(this.Map(i.Key), this.Map(i.Value)))]),
            Call c => new Call([.. c.Terms.Select(this.Map)]),
            TemplateString ts => new TemplateString([.. ts.Parts.Select(p => p is Term pt ? (AstNode)this.Map(pt) : this.Map((Expr)p))], ts.MultiLine),
            _ => t.Value,
        };
        return new Term(value) { Location = this.Map(t.Location) };
    }
}
