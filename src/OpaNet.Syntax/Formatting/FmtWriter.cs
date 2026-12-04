// -----------------------------------------------------------------------
// <copyright file="FmtWriter.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

/// <summary>An error raised while writing; <see cref="Unexpected"/> marks upstream's recoverable unexpectedCommentError.</summary>
internal sealed class FmtErr(string message, bool unexpected = false)
{
    public string Message { get; } = message;

    public bool Unexpected { get; } = unexpected;
}

/// <summary>
/// A port of upstream <c>v1/format/format.go</c> (OPA 1.23.0) writing the formatter model. Methods mirror the
/// upstream functions and keep its <c>(comments, err)</c> return convention so comment placement matches.
/// </summary>
internal sealed partial class FmtWriter
{
    private static readonly FLoc NegativeRow = new(-1, 0, 0, string.Empty);

    private readonly StringBuilder buf = new();
    private readonly List<FmtErr> errs = [];
    private readonly FmtOpts opts;
    private FExpr? parenExpr;
    private FTerm? parenTerm;
    private int level;
    private bool inline;
    private FComment? beforeEnd;
    private bool delay;
    private bool writeCommentOnFinalLine;

    private FmtWriter(FmtOpts opts)
    {
        this.opts = opts;
    }

    private static string Indent => "\t";

    /// <summary>Formats a module; returns null when upstream would report an error.</summary>
    public static string? Write(FModule module)
    {
        var opts = Preprocess(module, out var extra);
        FormatImports(module, opts, extra);
        var w = new FmtWriter(opts);
        var err = w.WriteModule(module);
        if (err is not null)
        {
            w.errs.Add(err);
        }

        if (w.errs.Count > 0)
        {
            return null;
        }

        var s = w.buf.ToString();
        return s.EndsWith('\n') ? s.TrimEnd('\n') + "\n" : s;
    }

    private static int Len<T>(List<T>? l) => l?.Count ?? 0;

    // ---------------------------------------------------------------- module

    private FmtErr? WriteModule(FModule module)
    {
        var comments = module.Comments.OrderBy(c => c.Loc.Row).ThenBy(c => c.Loc.Col).ToList();
        var others = new List<object>();
        others.AddRange(module.Imports);
        others.AddRange(module.Rules);
        others = [.. others.OrderBy(o => LocOf(o).Row).ThenBy(o => LocOf(o).Col)];

        foreach (var c in comments)
        {
            c.Text = c.Text.TrimEnd();
        }

        var added = new List<FImport>();
        if (AddedImportFollowsRule(others))
        {
            others.RemoveAll(x =>
            {
                if (x is FImport imp && imp.Added)
                {
                    added.Add(imp);
                    return true;
                }

                return false;
            });
        }

        FmtErr? err;
        List<FComment>? cs = comments;
        (cs, err) = this.WritePackage(module, cs);
        if (err is not null)
        {
            return err;
        }

        (cs, err) = this.WriteImports(added, cs);
        if (err is not null)
        {
            return err;
        }

        var i = 0;
        while (i < others.Count)
        {
            var imports = new List<FImport>();
            while (i < others.Count && others[i] is FImport imp)
            {
                imports.Add(imp);
                i++;
            }

            (cs, err) = this.WriteImports(imports, cs);
            if (err is not null)
            {
                return err;
            }

            var rules = new List<FRule>();
            while (i < others.Count && others[i] is FRule r)
            {
                rules.Add(r);
                i++;
            }

            (cs, err) = this.WriteRules(rules, cs);
            if (err is not null)
            {
                return err;
            }
        }

        if (cs is not null)
        {
            for (var j = 0; j < cs.Count; j++)
            {
                this.WriteLine(CommentString(cs[j]));
                if (j == cs.Count - 1)
                {
                    this.Write("\n");
                }
            }
        }

        return null;
    }

    private static FLoc LocOf(object o) => o switch
    {
        FImport i => i.Loc,
        FRule r => r.Loc,
        _ => throw new InvalidOperationException(),
    };

    private static bool AddedImportFollowsRule(List<object> others)
    {
        var firstRule = -1;
        foreach (var r in others.OfType<FRule>())
        {
            if (firstRule < 0 || r.Loc.Row < firstRule)
            {
                firstRule = r.Loc.Row;
            }
        }

        return firstRule >= 0 && others.OfType<FImport>().Any(i => i.Added && i.Loc.Row >= firstRule);
    }

    private static string CommentString(FComment c) => "#" + c.Text;

    private (List<FComment>?, FmtErr?) WritePackage(FModule module, List<FComment>? comments)
    {
        FmtErr? err;
        (comments, err) = this.InsertComments(comments, module.PackageLoc);
        if (err is not null)
        {
            return (null, err);
        }

        this.StartLine();

        // The lowered path is the source ref (without the `data` root upstream prepends).
        var path = module.PackagePath;
        this.Write("package ");
        (_, err) = this.WriteRef(path, null);
        if (err is not null)
        {
            return (null, err);
        }

        this.BlankLine();
        return (comments, null);
    }

    private FmtErr? WriteComments(List<FComment>? comments)
    {
        var inMetadataBlock = false;
        for (var i = 0; i < Len(comments); i++)
        {
            if (i > 0)
            {
                var l = LocCmp(comments![i].Loc, comments[i - 1].Loc);
                if (l > 1)
                {
                    this.BlankLine();
                    inMetadataBlock = false;
                }
                else if (l == 1)
                {
                    if (inMetadataBlock && IsMetadataComment(comments[i]))
                    {
                        this.BlankLine();
                    }
                }
            }

            if (IsMetadataComment(comments![i]))
            {
                inMetadataBlock = true;
            }

            this.WriteLine(CommentString(comments[i]));
        }

        return null;
    }

    private static bool IsMetadataComment(FComment c) => c.Text.Trim() == "METADATA";

    private static int LocCmp(FLoc? a, FLoc? b)
    {
        if (ReferenceEquals(a, b))
        {
            return 0;
        }

        if (a is null)
        {
            return -1;
        }

        if (b is null)
        {
            return 1;
        }

        var cmp = a.Row - b.Row;
        return cmp != 0 ? cmp : a.Col - b.Col;
    }

    // ---------------------------------------------------------------- rules

    private (List<FComment>?, FmtErr?) WriteRules(List<FRule> rules, List<FComment>? comments)
    {
        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            FmtErr? err;
            (comments, err) = this.InsertComments(comments, rule.Loc);
            if (err is not null && !err.Unexpected)
            {
                this.errs.Add(err);
            }

            (comments, err) = this.WriteRule(rule, false, comments);
            if (err is not null && !err.Unexpected)
            {
                this.errs.Add(err);
            }

            if (i < rules.Count - 1 && this.GroupableOneLiner(rule))
            {
                var next = rules[i + 1];
                if (this.GroupableOneLiner(next) && next.Loc.Row == rule.Loc.Row + 1)
                {
                    continue;
                }
            }

            this.BlankLine();
        }

        return (comments, null);
    }

    private bool GroupableOneLiner(FRule rule)
    {
        if (rule.Body.Count > 1 || rule.Default)
        {
            return false;
        }

        if (rule.Else is not null)
        {
            return false;
        }

        if (rule.Body.Count == 1 && IsSetTerm(rule.Body[0]))
        {
            return false;
        }

        var partialSetException = this.opts.Contains || rule.Head.Value is not null;
        return (this.opts.RegoV1 || this.opts.Ifs) && partialSetException;
    }

    private static bool IsExpandedConst(List<FExpr> body) =>
        body.Count == 1 && body[0] is { Kind: FExprKind.Term, Negated: false, Withs.Count: 0 } e && e.Term!.IsTrue;

    private (List<FComment>?, FmtErr?) WriteRule(FRule rule, bool isElse, List<FComment>? comments)
    {
        if (!isElse)
        {
            this.StartLine();
        }

        if (rule.Default)
        {
            this.Write("default ");
        }

        var isExpandedConst = IsExpandedConst(rule.Body) && rule.Else is null;
        this.writeCommentOnFinalLine = isExpandedConst;

        FmtErr? err;
        var unexpectedComment = false;
        (comments, err) = this.WriteHead(rule.Head, rule.Default, isExpandedConst, comments);
        if (err is not null)
        {
            if (!(unexpectedComment = err.Unexpected))
            {
                return (null, err);
            }
        }

        if (rule.Body.Count == 0 || isExpandedConst)
        {
            this.EndLine();
            return (comments, null);
        }

        this.writeCommentOnFinalLine = true;

        var partialSetException = this.opts.Contains || rule.Head.Value is not null;
        var usesIf = (this.opts.RegoV1 || this.opts.Ifs) && partialSetException;

        if (usesIf)
        {
            this.Write(" if");
            if (rule.Body.Count == 1)
            {
                var headEndRow = EndRow(rule.Head.Loc.Row, rule.Head.Loc.Text);
                if (rule.Body[0].Loc.Row == headEndRow && !IsSetTerm(rule.Body[0]))
                {
                    this.Write(" ");
                    (comments, err) = this.WriteExpr(rule.Body[0], comments);
                    if (err is not null && !err.Unexpected)
                    {
                        return (null, err);
                    }

                    this.EndLine();
                    if (rule.Else is not null)
                    {
                        (comments, err) = this.WriteElse(rule, comments);
                        if (err is not null)
                        {
                            return (null, err);
                        }
                    }

                    return (comments, null);
                }
            }
        }

        if (unexpectedComment && Len(comments) > 0)
        {
            this.Write(" { ");
        }
        else
        {
            this.Write(" {");
            this.EndLine();
        }

        if (usesIf && !isElse)
        {
            this.MarkUnionLead(rule.Body[0]);
        }

        this.Up();

        (comments, err) = this.WriteBody(rule.Body, comments);
        if (err is not null && !err.Unexpected)
        {
            return (null, err);
        }

        FLoc closeLoc;
        if (rule.Head.Args.Count > 0)
        {
            closeLoc = ClosingLoc('(', ')', '{', '}', rule.Loc);
        }
        else if (rule.Head.Key is not null)
        {
            closeLoc = ClosingLoc('[', ']', '{', '}', rule.Loc);
        }
        else
        {
            closeLoc = ClosingLoc('\0', '\0', '{', '}', rule.Loc);
        }

        (comments, err) = this.InsertComments(comments, closeLoc);
        if (err is not null)
        {
            return (null, err);
        }

        if ((err = this.Down()) is not null)
        {
            return (null, err);
        }

        this.StartLine();
        this.Write("}");
        if (rule.Else is not null)
        {
            (comments, err) = this.WriteElse(rule, comments);
            if (err is not null)
            {
                return (null, err);
            }
        }

        return (comments, null);
    }

    private (List<FComment>?, FmtErr?) WriteElse(FRule rule, List<FComment>? comments)
    {
        var els = rule.Else!;
        var wasInline = false;
        var ruleLines = rule.Loc.Text.Split('\n');
        var relativeElseRow = els.Loc.Row - rule.Loc.Row;
        if (relativeElseRow > 0 && relativeElseRow < ruleLines.Length)
        {
            var elseLine = ruleLines[relativeElseRow];
            if (!elseLine.Trim().StartsWith("else", StringComparison.Ordinal))
            {
                wasInline = true;
            }
        }

        var hasCommentAbove = (Len(comments) > 0 && comments![0].Loc.Row - els.Head.Loc.Row < 0) || this.beforeEnd is not null;

        if (!hasCommentAbove && wasInline)
        {
            this.Write(" ");
        }
        else
        {
            this.BlankLine();
            this.StartLine();
        }

        els.Head.Name = "else";
        els.Head.Reference = [FTerm.Var("else", els.Head.Loc)];
        els.Head.Args = [];
        FmtErr? err;
        (comments, err) = this.InsertComments(comments, els.Head.Loc);
        if (err is not null)
        {
            return (null, err);
        }

        if (hasCommentAbove && !wasInline)
        {
            this.StartLine();
        }

        if (els.Head.Value is not null)
        {
            els.Head.Value.Loc = els.Head.Loc;
        }

        return this.WriteRule(els, true, comments);
    }

    private (List<FComment>?, FmtErr?) WriteHead(FHead head, bool isDefault, bool isExpandedConst, List<FComment>? comments)
    {
        var reference = head.Reference;
        if (head.Key is not null && head.Value is null && !HasDynamicRef(head))
        {
            reference = GroundPrefix(reference);
        }

        FmtErr? err;
        if (this.opts.RefHeads || reference.Count == 1)
        {
            (comments, err) = this.WriteRef(reference, comments);
            if (err is not null)
            {
                return (null, err);
            }
        }
        else
        {
            if (Len(comments) > 0 && reference[1].Loc.Row == comments![0].Loc.Row)
            {
                return this.WriteUnformatted(head.Loc, comments);
            }

            this.Write(FmtNames.TermString(reference[0]));
            this.Write("[");
            this.Write(FmtNames.TermString(reference[1]));
            this.Write("]");
        }

        if (head.Args.Count > 0)
        {
            this.Write("(");
            (comments, err) = this.WriteIterable([.. head.Args], head.Loc, ClosingLoc('\0', '\0', '(', ')', head.Loc), comments, this.ListWriter(false));
            this.Write(")");
            if (err is not null)
            {
                return (comments, err);
            }
        }

        if (head.Key is not null)
        {
            if (this.opts.Contains && head.Value is null)
            {
                this.Write(" contains ");
                (comments, err) = this.WriteTerm(head.Key, comments);
                if (err is not null)
                {
                    return (comments, err);
                }
            }
            else if (head.Value is null)
            {
                this.Write("[");
                (comments, err) = this.WriteTerm(head.Key, comments);
                if (err is not null)
                {
                    return (comments, err);
                }

                this.Write("]");
            }
        }

        if (head.Value is not null && (head.Key is not null || !head.Value.IsTrue || isExpandedConst || isDefault))
        {
            var isRegoV1RefConst = this.opts.RegoV1 && isExpandedConst && head.Key is null && head.Args.Count == 0;
            if (ReferenceEquals(head.Loc, head.Value.Loc) && head.Name != "else" && head.Value.IsTrue && !isRegoV1RefConst)
            {
                return (comments, null);
            }

            this.Write(head.Assign || this.opts.RegoV1 ? " := " : " = ");
            (comments, err) = this.WriteTerm(head.Value, comments);
            if (err is not null)
            {
                return (comments, err);
            }
        }

        return (comments, null);
    }

    private static bool HasDynamicRef(FHead head) => head.Reference.Skip(1).Any(t => !IsGroundTerm(t));

    private static List<FTerm> GroundPrefix(List<FTerm> reference)
    {
        var prefix = new List<FTerm> { reference[0] };
        for (var i = 1; i < reference.Count; i++)
        {
            if (!IsGroundTerm(reference[i]))
            {
                break;
            }

            prefix.Add(reference[i]);
        }

        return prefix;
    }

    private static bool IsGroundTerm(FTerm t) => t.Kind switch
    {
        FTermKind.Null or FTermKind.Bool or FTermKind.Number or FTermKind.String => true,
        FTermKind.Array or FTermKind.Set => t.Items.All(IsGroundTerm),
        FTermKind.Object => t.Pairs.All(p => IsGroundTerm(p.Key) && IsGroundTerm(p.Value)),
        FTermKind.Ref => t.Items.Skip(1).All(IsGroundTerm),
        _ => false,
    };

    private (List<FComment>?, FmtErr?) InsertComments(List<FComment>? comments, FLoc? loc)
    {
        var (before, at, after) = PartitionComments(comments, loc);
        var err = this.WriteComments(before);
        if (err is not null)
        {
            return (null, err);
        }

        if (Len(before) > 0 && loc!.Row - before![^1].Loc.Row > 1)
        {
            this.BlankLine();
        }

        return (after, this.BeforeLineEnd(at));
    }

    private static (List<FComment>? Before, FComment? At, List<FComment>? After) PartitionComments(List<FComment>? comments, FLoc? l)
    {
        if (comments is null || comments.Count == 0)
        {
            return (null, null, null);
        }

        var row = l?.Row ?? 0;
        var numAfter = comments.Count(c => c.Loc.Row - row > 0);
        if (numAfter == comments.Count)
        {
            return (null, null, comments);
        }

        FComment? at = null;
        var before = new List<FComment>();
        var after = new List<FComment>();
        foreach (var c in comments)
        {
            var cmp = c.Loc.Row - row;
            if (cmp < 0)
            {
                before.Add(c);
            }
            else if (cmp > 0)
            {
                after.Add(c);
            }
            else
            {
                at = c;
            }
        }

        return (before, at, after);
    }

    private (List<FComment>?, FmtErr?) WriteBody(List<FExpr> body, List<FComment>? comments)
    {
        FmtErr? err;
        (comments, err) = this.InsertComments(comments, body.Count > 0 ? body[0].Loc : null);
        if (err is not null)
        {
            return (comments, err);
        }

        for (var i = 0; i < body.Count; i++)
        {
            var expr = body[i];
            if (i > 0)
            {
                var lastRow = body[i - 1].Loc.Row + body[i - 1].Loc.Text.Count(c => c == '\n');
                if (expr.Loc.Row > lastRow + 1)
                {
                    this.BlankLine();
                }
            }

            this.StartLine();
            (comments, err) = this.WriteExpr(expr, comments);
            if (err is not null && !err.Unexpected)
            {
                this.errs.Add(err);
            }

            this.EndLine();
        }

        return (comments, null);
    }

    // ---------------------------------------------------------------- expressions

    private (List<FComment>?, FmtErr?) WriteExpr(FExpr expr, List<FComment>? comments)
    {
        var parenTerms = ReferenceEquals(this.parenExpr, expr);
        if (parenTerms)
        {
            this.parenExpr = null;
        }

        FmtErr? err;
        (comments, err) = this.InsertComments(comments, expr.Loc);
        if (err is not null)
        {
            return (comments, err);
        }

        if (!this.inline)
        {
            this.StartLine();
        }

        var negatedLogical = expr.Negated && expr.IsLogical;
        var negatedBraceLead = expr.Negated && this.opts.RegoV2 && ExprRendersBraceLead(expr);
        if (expr.Negated)
        {
            this.Write("not ");
            if (negatedLogical || negatedBraceLead)
            {
                this.Write("(");
            }
        }

        if (parenTerms)
        {
            this.Write("(");
        }

        switch (expr.Kind)
        {
            case FExprKind.Some:
                (comments, err) = this.WriteSomeDecl(expr, comments);
                if (err is not null)
                {
                    return (null, err);
                }

                break;
            case FExprKind.Every:
                (comments, err) = this.WriteEvery(expr, comments);
                if (err is not null)
                {
                    return (null, err);
                }

                break;
            case FExprKind.Not:
                (comments, err) = this.WriteNot(expr, comments);
                if (err is not null)
                {
                    return (null, err);
                }

                break;
            case FExprKind.And:
            case FExprKind.Or:
                (comments, err) = this.WriteLogical(expr, comments);
                if (err is not null)
                {
                    return (null, err);
                }

                break;
            case FExprKind.Call:
                (comments, err) = this.WriteFunctionCall(expr.Terms, comments);
                if (err is not null)
                {
                    return (comments, err);
                }

                break;
            default:
                (comments, err) = this.WriteTerm(expr.Term!, comments);
                if (err is not null)
                {
                    return (comments, err);
                }

                break;
        }

        if (parenTerms)
        {
            this.Write(")");
        }

        if (negatedLogical || negatedBraceLead)
        {
            this.Write(")");
        }

        if (expr.Withs.Count == 0)
        {
            return (comments, null);
        }

        var withs = expr.Withs;
        var lastRow = ExprTermsEndRow(expr);
        var start = 0;
        if (withs[0].Loc.Row == lastRow)
        {
            (comments, err) = this.WriteWith(withs[0], comments, false);
            if (err is not null)
            {
                return (comments, err);
            }

            lastRow = withs[0].Loc.Row;
            start = 1;
        }

        var indented = false;
        try
        {
            for (var i = start; i < withs.Count; i++)
            {
                var with = withs[i];
                var indent = with.Loc.Row > lastRow;
                if (indent)
                {
                    if (!indented)
                    {
                        this.Up();
                        indented = true;
                    }

                    this.EndLine();
                    this.StartLine();
                    lastRow = with.Loc.Row;
                }

                (comments, err) = this.WriteWith(with, comments, indent);
                if (err is not null)
                {
                    return (comments, err);
                }
            }
        }
        finally
        {
            if (indented)
            {
                this.Down();
            }
        }

        return (comments, null);
    }

    private static int ExprTermsEndRow(FExpr expr)
    {
        var loc = expr.Loc;
        var text = loc.Text;
        if (expr.Withs.Count > 0)
        {
            var off = expr.Withs[0].Loc.Offset - loc.Offset;
            if (off > 0 && off <= text.Length)
            {
                text = text[..off];
            }
        }

        return EndRow(loc.Row, text.TrimEnd(' ', '\t', '\r', '\n'));
    }

    private static int EndRow(int row, string text) => row + text.Count(c => c == '\n');

    private static bool IsSetTerm(FExpr expr) =>
        !expr.Negated && expr.Kind == FExprKind.Term && expr.Term!.Kind == FTermKind.Set;

    private (List<FComment>?, FmtErr?) WriteSomeDecl(FExpr decl, List<FComment>? comments)
    {
        var declLoc = decl.NodeLoc!;
        FmtErr? err;
        (comments, err) = this.InsertComments(comments, declLoc);
        if (err is not null)
        {
            return (null, err);
        }

        this.Write("some ");
        var row = declLoc.Row;
        for (var i = 0; i < decl.Terms.Count; i++)
        {
            var term = decl.Terms[i];
            if (term.Kind == FTermKind.Var)
            {
                if (term.Loc.Row > row)
                {
                    this.EndLine();
                    this.StartLine();
                    this.Write(Indent);
                    row = term.Loc.Row;
                }
                else if (i > 0)
                {
                    this.Write(" ");
                }

                (comments, err) = this.WriteTerm(term, comments);
                if (err is not null)
                {
                    return (null, err);
                }

                if (i < decl.Terms.Count - 1)
                {
                    this.Write(",");
                }
            }
            else if (term.Kind == FTermKind.Call)
            {
                (comments, err) = this.WriteInOperator(false, term.Items.Skip(1).ToList(), comments);
                if (err is not null)
                {
                    return (null, err);
                }
            }
        }

        return (comments, null);
    }

    private (List<FComment>?, FmtErr?) WriteEvery(FExpr every, List<FComment>? comments)
    {
        var loc = every.Loc;
        FmtErr? err;
        (comments, err) = this.InsertComments(comments, loc);
        if (err is not null)
        {
            return (null, err);
        }

        this.Write("every ");
        if (every.EveryKey is not null)
        {
            (comments, err) = this.WriteTerm(every.EveryKey, comments);
            if (err is not null)
            {
                return (null, err);
            }

            this.Write(", ");
        }

        (comments, err) = this.WriteTerm(every.EveryValue!, comments);
        if (err is not null)
        {
            return (null, err);
        }

        this.Write(" in ");
        (comments, err) = this.WriteTerm(every.EveryDomain!, comments);
        if (err is not null)
        {
            return (null, err);
        }

        this.Write(" {");
        (comments, err) = this.WriteComprehensionBody('{', '}', every.Body, loc, loc, comments);
        if (err is not null && !err.Unexpected)
        {
            return (null, err);
        }

        if (every.Body.Count == 1 && every.Body[0].Loc.Row == every.NodeLoc!.Row)
        {
            this.Write(" ");
        }

        this.Write("}");
        return (comments, null);
    }

    private (List<FComment>?, FmtErr?) WriteNot(FExpr not, List<FComment>? comments)
    {
        var loc = not.Loc;
        FmtErr? err;
        (comments, err) = this.InsertComments(comments, loc);
        if (err is not null)
        {
            return (null, err);
        }

        this.Write("not ");
        if (not.Explicit || not.Body.Count > 1)
        {
            if (IsUnionExpr(not.Body[0]))
            {
                this.parenExpr = not.Body[0];
            }

            this.Write("{");
            (comments, err) = this.WriteComprehensionBody('{', '}', not.Body, loc, loc, comments);
            if (err is not null && !err.Unexpected)
            {
                return (null, err);
            }

            if (not.Body[^1].Loc.Row == loc.Row)
            {
                this.Write(" ");
            }

            this.Write("}");
        }
        else
        {
            var parens = NotBodyNeedsParens(not.Body[0]);
            if (parens)
            {
                this.Write("(");
            }

            (comments, err) = this.WriteExpr(not.Body[0], comments);
            if (err is not null && !err.Unexpected)
            {
                return (null, err);
            }

            if (parens)
            {
                this.Write(")");
            }
        }

        return (comments, null);
    }

    private static bool NotBodyNeedsParens(FExpr expr) =>
        expr.Withs.Count > 0 || expr.IsLogical || expr.Kind == FExprKind.Not || ExprRendersBraceLead(expr);
    // ---------------------------------------------------------------- logical (v2)

    private sealed class LogicalOperand
    {
        public List<FExpr> Body { get; init; } = [];

        public bool Explicit { get; init; }

        public bool Parens { get; init; }

        public FLoc? Brace { get; init; }
    }

    private sealed class LogicalStep
    {
        public required string Op { get; init; }

        public required LogicalOperand Rhs { get; init; }

        public int LhsEndRow { get; set; }

        public bool BreaksLine()
        {
            FLoc? start = null;
            if (this.Rhs.Explicit)
            {
                start = this.Rhs.Brace;
            }
            else if (this.Rhs.Body.Count > 0)
            {
                start = this.Rhs.Body[0].Loc;
            }

            return start is not null && start.Row > this.LhsEndRow;
        }
    }

    private (List<FComment>?, FmtErr?) WriteLogical(FExpr expr, List<FComment>? comments)
    {
        var (lhs, steps) = FlattenLogical(expr);
        FmtErr? err;
        (comments, err) = this.WriteLogicalOperand(lhs, comments);
        if (err is not null && !err.Unexpected)
        {
            return (comments, err);
        }

        var indented = false;
        try
        {
            foreach (var s in steps)
            {
                this.Write(" " + s.Op);
                if (s.BreaksLine())
                {
                    if (!indented)
                    {
                        this.Up();
                        indented = true;
                    }

                    this.EndLine();
                    this.StartLine();
                }
                else
                {
                    this.Write(" ");
                }

                (comments, err) = this.WriteLogicalOperand(s.Rhs, comments);
                if (err is not null && !err.Unexpected)
                {
                    return (comments, err);
                }
            }
        }
        finally
        {
            if (indented)
            {
                this.Down();
            }
        }

        return (comments, null);
    }

    private (List<FComment>?, FmtErr?) WriteLogicalOperand(LogicalOperand o, List<FComment>? comments)
    {
        FmtErr? err;
        if (!o.Explicit)
        {
            if (o.Parens)
            {
                this.Write("(");
            }

            (comments, err) = this.WriteExpr(o.Body[0], comments);
            if (o.Parens)
            {
                this.Write(")");
            }

            return (comments, err);
        }

        if (o.Body.Count == 0)
        {
            this.Write("{}");
            return (comments, null);
        }

        if (IsUnionExpr(o.Body[0]))
        {
            this.parenExpr = o.Body[0];
        }

        this.Write("{");
        (comments, err) = this.WriteComprehensionBody('{', '}', o.Body, o.Brace!, o.Brace!, comments);
        if (err is not null && !err.Unexpected)
        {
            return (comments, err);
        }

        if (o.Body[^1].Loc.Row == o.Brace!.Row)
        {
            this.Write(" ");
        }

        this.Write("}");
        return (comments, null);
    }

    private static (LogicalOperand, List<LogicalStep>) FlattenLogical(FExpr expr)
    {
        var op = expr.Kind == FExprKind.And ? "and" : "or";
        var step = new LogicalStep { Op = op, Rhs = NewLogicalOperand(expr.Rhs, expr.ExplicitRhs, op, true, expr.Loc) };
        var lhs = expr.Body;
        if (!expr.Explicit && lhs.Count == 1 && lhs[0].IsLogical && !LogicalOperandNeedsParens(lhs[0], op, false))
        {
            step.LhsEndRow = BodyEndRow(lhs);
            var (first, steps) = FlattenLogical(lhs[0]);
            steps.Add(step);
            return (first, steps);
        }

        var firstOperand = NewLogicalOperand(lhs, expr.Explicit, op, false, expr.Loc);
        step.LhsEndRow = LogicalOperandEndRow(firstOperand);
        return (firstOperand, [step]);
    }

    private static LogicalOperand NewLogicalOperand(List<FExpr> b, bool isExplicit, string parentOp, bool rhs, FLoc node)
    {
        if (isExplicit || b.Count != 1)
        {
            return new LogicalOperand { Body = b, Explicit = true, Brace = OperandBraceLoc(node, b) };
        }

        return new LogicalOperand { Body = b, Parens = LogicalOperandNeedsParens(b[0], parentOp, rhs) };
    }

    private static bool LogicalOperandNeedsParens(FExpr expr, string parentOp, bool rhs)
    {
        if (expr.Withs.Count > 0)
        {
            return true;
        }

        return expr.Kind switch
        {
            FExprKind.Or => parentOp == "and" || rhs,
            FExprKind.And => parentOp == "and" && rhs,
            _ => ExprRendersBraceLead(expr),
        };
    }

    private static int LogicalOperandEndRow(LogicalOperand o)
    {
        if (o.Explicit)
        {
            var row = ClosingLoc('\0', '\0', '{', '}', o.Brace!).Row;
            if (row > 0)
            {
                return row;
            }
        }

        return BodyEndRow(o.Body);
    }

    private static int BodyEndRow(List<FExpr> b)
    {
        if (b.Count == 0)
        {
            return 0;
        }

        var loc = b[^1].Loc;
        return EndRow(loc.Row, loc.Text.TrimEnd(' ', '\t', '\r', '\n'));
    }

    private static FLoc OperandBraceLoc(FLoc node, List<FExpr> b)
    {
        if (b.Count == 0)
        {
            return node;
        }

        var i = Math.Min(b[0].Loc.Offset - node.Offset, node.Text.Length);
        for (i--; i >= 0; i--)
        {
            if (node.Text[i] != '{')
            {
                continue;
            }

            return new FLoc(node.Row + node.Text[..i].Count(c => c == '\n'), node.Col, node.Offset + i, node.Text[i..]);
        }

        return node;
    }

    // ---------------------------------------------------------------- calls and terms

    private (List<FComment>?, FmtErr?) WriteFunctionCall(List<FTerm> terms, List<FComment>? comments)
    {
        var op = FmtNames.RefName(terms[0]);
        if (op is FmtNames.Member2 or FmtNames.Member3)
        {
            return this.WriteInOperator(false, terms.Skip(1).ToList(), comments);
        }

        if (FmtNames.Infix(op) is not { } bi)
        {
            return this.WriteFunctionCallPlain(terms, comments);
        }

        var numCallArgs = terms.Count - 1;
        FmtErr? err;
        if (numCallArgs == bi.Arity)
        {
            Func<FTerm, List<FComment>?, (List<FComment>?, FmtErr?)> writeOperand =
                op == "assign" ? this.WriteTerm : this.WriteRelationOperand;
            (comments, err) = writeOperand(terms[1], comments);
            if (err is not null)
            {
                return (null, err);
            }

            this.Write(" " + bi.Infix + " ");
            return op == "eq" ? this.WriteTerm(terms[2], comments) : writeOperand(terms[2], comments);
        }

        if (numCallArgs == bi.Arity + 1)
        {
            (comments, err) = this.WriteTerm(terms[3], comments);
            if (err is not null)
            {
                return (null, err);
            }

            this.Write(" = ");
            (comments, err) = this.WriteRelationOperand(terms[1], comments);
            if (err is not null)
            {
                return (null, err);
            }

            this.Write(" " + bi.Infix + " ");
            (comments, err) = this.WriteRelationOperand(terms[2], comments);
            if (err is not null)
            {
                return (null, err);
            }

            return (comments, null);
        }

        this.errs.Add(new FmtErr("arity mismatch"));
        return this.WriteFunctionCallPlain(terms, comments);
    }

    private (List<FComment>?, FmtErr?) WriteFunctionCallPlain(List<FTerm> terms, List<FComment>? comments)
    {
        FmtErr? err;
        if (terms[0].Kind == FTermKind.Ref)
        {
            List<FComment>? c;
            (c, err) = this.WriteRef(terms[0].Items, comments);
            if (err is not null)
            {
                return (c, err);
            }
        }
        else
        {
            this.Write(FmtNames.TermString(terms[0]));
        }

        this.Write("(");
        var loc = terms[0].Loc;
        (comments, err) = this.WriteIterable([.. terms.Skip(1)], loc, ClosingLoc('\0', '\0', '(', ')', loc), comments, this.ListWriter(false));
        this.Write(")");
        if (err is not null)
        {
            return (null, err);
        }

        return (comments, null);
    }

    private (List<FComment>?, FmtErr?) WriteWith(FWith with, List<FComment>? comments, bool indented)
    {
        FmtErr? err;
        (comments, err) = this.InsertComments(comments, with.Loc);
        if (err is not null)
        {
            return (null, err);
        }

        if (!indented)
        {
            this.Write(" ");
        }

        this.Write("with ");
        (comments, err) = this.WriteTerm(with.Target, comments);
        if (err is not null)
        {
            return (null, err);
        }

        this.Write(" as ");
        (comments, err) = this.WriteTerm(with.Value, comments);
        if (err is not null && !err.Unexpected)
        {
            return (comments, err);
        }

        return (comments, null);
    }

    private (List<FComment>?, FmtErr?) WriteTerm(FTerm term, List<FComment>? comments) => this.WriteTermWithParens(false, term, comments);

    private (List<FComment>?, FmtErr?) WriteRelationOperand(FTerm term, List<FComment>? comments)
    {
        if (term.Kind == FTermKind.Call && FmtNames.Infix(FmtNames.RefName(term.Items[0])) is { } bi &&
            bi.Infix is "==" or "!=" or "<" or ">" or "<=" or ">=" or "in")
        {
            return this.WriteTermWithParens(true, term, comments);
        }

        return this.WriteTerm(term, comments);
    }

    private (List<FComment>?, FmtErr?) WriteTermWithParens(bool parens, FTerm term, List<FComment>? comments)
    {
        if (Len(comments) == 0)
        {
            return this.WriteTermParens(parens, term, comments);
        }

        var currentLen = this.buf.Length;
        var currentLevel = this.level;
        var saved = comments!.ToList();
        var (result, err) = this.WriteTermParens(parens, term, comments);
        if (err is not null)
        {
            if (err.Unexpected)
            {
                this.buf.Length = currentLen;
                this.level = currentLevel;
                if (this.beforeEnd is not null && term.Loc.Text.Length > 0)
                {
                    var endRow = EndRow(term.Loc.Row, term.Loc.Text);
                    if (this.beforeEnd.Loc.Row >= term.Loc.Row && this.beforeEnd.Loc.Row <= endRow)
                    {
                        this.beforeEnd = null;
                    }
                }

                var (unformatted, uErr) = this.WriteUnformatted(term.Loc, saved);
                if (uErr is not null)
                {
                    return (null, uErr);
                }

                return (unformatted, err);
            }

            return (null, err);
        }

        return (result, null);
    }

    private (List<FComment>?, FmtErr?) WriteUnformatted(FLoc location, List<FComment>? currentComments)
    {
        if (location.Text.Length == 0)
        {
            return (null, new FmtErr("original unformatted text is empty"));
        }

        var rowNum = location.Text.Count(c => c == '\n') + 1;
        this.Write(location.Text);
        var comments = new List<FComment>();
        foreach (var c in currentComments ?? [])
        {
            if (this.writeCommentOnFinalLine && c.Loc.Row == location.Row + rowNum - 1)
            {
                this.Write(" ");
                this.Write(c.Loc.Text);
                continue;
            }

            if (c.Loc.Row < location.Row + rowNum - 1)
            {
                continue;
            }

            comments.Add(c);
        }

        return (comments, null);
    }

    private (List<FComment>?, FmtErr?) WriteTermParens(bool parens, FTerm term, List<FComment>? comments)
    {
        if (ReferenceEquals(this.parenTerm, term))
        {
            this.parenTerm = null;
            parens = true;
        }

        FmtErr? err;
        (comments, err) = this.InsertComments(comments, term.Loc);
        if (err is not null)
        {
            return (null, err);
        }

        if (!this.inline)
        {
            this.StartLine();
        }

        switch (term.Kind)
        {
            case FTermKind.Ref:
                (comments, err) = this.WriteRef(term.Items, comments);
                break;
            case FTermKind.Object:
                (comments, err) = this.WriteObject(term, comments);
                break;
            case FTermKind.Array:
                (comments, err) = this.WriteArray(term, comments);
                break;
            case FTermKind.Set:
                (comments, err) = this.WriteSet(term, comments);
                break;
            case FTermKind.ArrayCompr:
                this.Write("[");
                (comments, err) = this.WriteComprehension('[', ']', term.Head!, term.Body, term.Loc, comments);
                this.Write("]");
                break;
            case FTermKind.SetCompr:
                this.Write("{");
                (comments, err) = this.WriteComprehension('{', '}', term.Head!, term.Body, term.Loc, comments);
                this.Write("}");
                break;
            case FTermKind.ObjectCompr:
                (comments, err) = this.WriteObjectComprehension(term, comments);
                break;
            case FTermKind.String:
                this.WriteString(term);
                break;
            case FTermKind.Var:
                this.Write(FormatVar(term));
                break;
            case FTermKind.Call:
                (comments, err) = this.WriteCall(parens, term, comments);
                break;
            case FTermKind.Template:
                (comments, err) = this.WriteTemplateString(term, comments);
                break;
            default:
                this.Write(FmtNames.TermString(term));
                break;
        }

        if (err is not null)
        {
            return (null, err);
        }

        if (!this.inline)
        {
            this.StartLine();
        }

        return (comments, null);
    }

    private (List<FComment>?, FmtErr?) WriteTemplateString(FTerm ts, List<FComment>? comments)
    {
        var delimiter = ts.MultiLine ? "`" : "\"";
        this.Write("$" + delimiter);
        FmtErr? err;
        for (var i = 0; i < ts.Parts.Count; i++)
        {
            switch (ts.Parts[i])
            {
                case FExpr x:
                    this.Write("{");
                    this.Up();
                    if (this.beforeEnd is not null)
                    {
                        // A comment on the same line as the opening '{'.
                        this.EndLine();
                        this.StartLine();
                    }
                    else
                    {
                        var (before, _, _) = PartitionComments(comments, x.Loc);
                        if (Len(before) > 0)
                        {
                            this.Write(" ");
                            this.inline = true;
                            if (this.WriteComments(before) is { } e)
                            {
                                return (null, e);
                            }

                            comments = comments![before!.Count..];
                        }
                    }

                    (comments, err) = this.WriteExpr(x, comments);
                    if (err is not null)
                    {
                        return (comments, err);
                    }

                    if (i + 1 < ts.Parts.Count)
                    {
                        var nextLoc = ts.Parts[i + 1] is FExpr ne ? ne.Loc : ((FTerm)ts.Parts[i + 1]).Loc;
                        var (before, _, _) = PartitionComments(comments, nextLoc);
                        if (Len(before) > 0)
                        {
                            this.EndLine();
                            if (this.WriteComments(before) is { } e)
                            {
                                return (null, e);
                            }

                            comments = comments![before!.Count..];
                            this.StartLine();
                        }
                    }

                    this.Write("}");
                    if (this.Down() is { } downErr)
                    {
                        return (null, downErr);
                    }

                    break;
                case FTerm { Kind: FTermKind.String } s:
                    this.Write(ts.MultiLine ? EscapeTemplateStringPart(s.Value) : EscapeTemplateStringPart(FmtNames.Quote(s.Value))[1..^1]);
                    break;
                case FTerm t:
                    this.Write(FmtNames.TermString(t).Trim('"'));
                    break;
            }
        }

        this.Write(delimiter);
        return (comments, null);
    }

    // ast.EscapeTemplateStringStringPart: escapes every '{' not already preceded by a backslash.
    private static string EscapeTemplateStringPart(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '{' && (i == 0 || s[i - 1] != '\\'))
            {
                sb.Append('\\');
            }

            sb.Append(s[i]);
        }

        return sb.ToString();
    }

    private void WriteString(FTerm term)
    {
        var text = term.Loc.Text;
        if (text.Length > 0 && text[0] == '`')
        {
            this.Write(text);
            return;
        }

        var quote = text.Length > 0 && text[^1] is '"' or '`' ? text[^1] : '\0';
        var idx = quote == '\0' ? -1 : text.IndexOf(quote);
        if (idx < 0)
        {
            this.Write(FmtNames.Quote(term.Value));
        }
        else
        {
            this.Write(quote.ToString());
            this.Write(text[(idx + 1)..]);
        }
    }

    private static string FormatVar(FTerm v) => v.IsWildcard ? "_" : v.Value;
    private (List<FComment>?, FmtErr?) WriteRef(List<FTerm> x, List<FComment>? comments)
    {
        if (x.Count == 0)
        {
            return (comments, null);
        }

        var parens = x[0].Kind == FTermKind.Call && x[0].Loc.Text.Length > 0 && x[0].Loc.Text[0] == '(';
        FmtErr? err;
        (comments, err) = this.WriteTermParens(parens, x[0], comments);
        if (err is not null)
        {
            return (null, err);
        }

        foreach (var t in x.Skip(1))
        {
            switch (t.Kind)
            {
                case FTermKind.String:
                    if (this.ShouldBracketRefTerm(t.Value, t.Loc))
                    {
                        this.Write("[" + FmtNames.Quote(t.Value) + "]");
                    }
                    else
                    {
                        this.Write("." + t.Value);
                    }

                    break;
                case FTermKind.Var:
                    this.Write("[" + FormatVar(t) + "]");
                    break;
                default:
                    this.Write("[");
                    (comments, err) = this.WriteTerm(t, comments);
                    if (err is not null)
                    {
                        if (err.Unexpected)
                        {
                            this.Write("\n");
                        }
                        else
                        {
                            return (null, err);
                        }
                    }

                    this.Write("]");
                    break;
            }
        }

        return (comments, null);
    }

    private bool ShouldBracketRefTerm(string s, FLoc? l)
    {
        if (!FmtNames.IsVarCompatible(s))
        {
            return true;
        }

        if (this.IsKeyword(s))
        {
            if (!this.opts.AllowKeywordsInRefs)
            {
                return true;
            }

            if (l is not null && l.Text.Length > 0 && l.Text[0] == '"')
            {
                return true;
            }
        }

        return false;
    }

    private bool IsKeyword(string s)
    {
        if (this.opts.RegoV2 || this.opts.RegoV2Imported)
        {
            return FmtNames.IsKeyword(s);
        }

        return (FmtNames.IsKeyword(s) && s is not ("and" or "or")) || this.opts.FutureKeywords.Contains(s);
    }

    private (List<FComment>?, FmtErr?) WriteCall(bool parens, FTerm x, List<FComment>? comments)
    {
        var name = FmtNames.RefName(x.Items[0]);
        if (FmtNames.Infix(name) is not { } bi)
        {
            return this.WriteFunctionCallPlain(x.Items, comments);
        }

        if (bi.Infix == "in")
        {
            return this.WriteInOperator(parens || bi.Arity == 3, x.Items.Skip(1).ToList(), comments);
        }

        if (parens)
        {
            this.Write("(");
        }

        if (bi.Arity != x.Items.Count - 1)
        {
            this.errs.Add(new FmtErr("arity mismatch"));
            return (comments, null);
        }

        FmtErr? err;
        (comments, err) = this.WriteTermParens(true, x.Items[1], comments);
        if (err is not null)
        {
            return (null, err);
        }

        this.Write(" " + bi.Infix + " ");
        (comments, err) = this.WriteTermParens(true, x.Items[2], comments);
        if (err is not null)
        {
            return (null, err);
        }

        if (parens)
        {
            this.Write(")");
        }

        return (comments, null);
    }

    private (List<FComment>?, FmtErr?) WriteInOperator(bool parens, List<FTerm> operands, List<FComment>? comments)
    {
        if (operands.Count is not (2 or 3))
        {
            this.errs.Add(new FmtErr("arity mismatch"));
            return (comments, null);
        }

        if (parens)
        {
            this.Write("(");
        }

        FmtErr? err;
        (comments, err) = this.WriteTermParens(true, operands[0], comments);
        if (err is null && operands.Count == 3)
        {
            this.Write(", ");
            (comments, err) = this.WriteTermParens(true, operands[1], comments);
        }

        if (err is null)
        {
            this.Write(" in ");
            (comments, err) = this.WriteTermParens(true, operands[^1], comments);
        }

        if (parens)
        {
            this.Write(")");
        }

        return err is not null ? (null, err) : (comments, null);
    }

    private (List<FComment>?, FmtErr?) WriteObject(FTerm obj, List<FComment>? comments)
    {
        this.Write("{");
        var sl = obj.Pairs.Select(p => (object)p).ToList();
        var r = this.WriteIterable(sl, obj.Loc, ClosingLoc('\0', '\0', '{', '}', obj.Loc), comments, this.ObjectWriter());
        this.Write("}");
        return r;
    }

    private (List<FComment>?, FmtErr?) WriteArray(FTerm arr, List<FComment>? comments)
    {
        this.Write("[");
        var (c, err) = this.WriteIterable([.. arr.Items], arr.Loc, ClosingLoc('\0', '\0', '[', ']', arr.Loc), comments, this.ListWriter(true));
        this.Write("]");
        return err is not null ? (null, err) : (c, null);
    }

    private (List<FComment>?, FmtErr?) WriteSet(FTerm set, List<FComment>? comments)
    {
        FmtErr? err;
        if (set.Items.Count == 0)
        {
            this.Write("set()");
            (comments, err) = this.InsertComments(comments, ClosingLoc('\0', '\0', '(', ')', set.Loc));
            return err is not null ? (null, err) : (comments, null);
        }

        this.Write("{");
        (comments, err) = this.WriteIterable([.. set.Items], set.Loc, ClosingLoc('\0', '\0', '{', '}', set.Loc), comments, this.ListWriter(true));
        this.Write("}");
        return err is not null ? (null, err) : (comments, null);
    }

    private (List<FComment>?, FmtErr?) WriteObjectComprehension(FTerm obj, List<FComment>? comments)
    {
        this.Write("{");
        try
        {
            var value = obj.Tail!;
            var valueLoc = value.Loc.Copy();
            valueLoc.Row = obj.Loc.Row;
            value.Loc = valueLoc;
            var paren = IsUnionCall(obj.Head!);
            if (paren)
            {
                this.Write("(");
            }

            FmtErr? err;
            (comments, err) = this.WriteTerm(obj.Head!, comments);
            if (err is not null)
            {
                return (null, err);
            }

            if (paren)
            {
                this.Write(")");
            }

            this.Write(": ");
            return this.WriteComprehension('{', '}', value, obj.Body, obj.Loc, comments);
        }
        finally
        {
            this.Write("}");
        }
    }

    private (List<FComment>?, FmtErr?) WriteComprehension(char openChar, char closeChar, FTerm term, List<FExpr> body, FLoc loc, List<FComment>? comments)
    {
        if (term.Loc.Row - loc.Row >= 1)
        {
            this.EndLine();
            this.StartLine();
        }

        var parens = term.Kind == FTermKind.Call && (IsUnionCall(term) || (term.Loc.Text.Length > 0 && term.Loc.Text[0] == '('));
        FmtErr? err;
        (comments, err) = this.WriteTermParens(parens, term, comments);
        if (err is not null)
        {
            return (null, err);
        }

        this.Write(" |");
        return this.WriteComprehensionBody(openChar, closeChar, body, term.Loc, loc, comments);
    }

    private (List<FComment>?, FmtErr?) WriteComprehensionBody(char openChar, char closeChar, List<FExpr> body, FLoc term, FLoc compr, List<FComment>? comments)
    {
        var lines = GroupIterable([.. body], term);
        FmtErr? err;
        if (body[0].Loc.Row - term.Row > 0 || lines.Count > 1)
        {
            this.EndLine();
            this.Up();
            try
            {
                (comments, err) = this.WriteBody(body, comments);
                if (err is not null)
                {
                    return (comments, err);
                }
            }
            finally
            {
                if (this.Down() is { } downErr)
                {
                    this.errs.Add(downErr);
                }

                this.StartLine();
            }
        }
        else
        {
            this.Write(" ");
            var i = 0;
            for (; i < body.Count - 1; i++)
            {
                (comments, err) = this.WriteExpr(body[i], comments);
                if (err is not null)
                {
                    return (comments, err);
                }

                this.Write("; ");
            }

            (comments, err) = this.WriteExpr(body[i], comments);
            if (err is not null)
            {
                return (comments, err);
            }
        }

        (comments, err) = this.InsertComments(comments, ClosingLoc('\0', '\0', openChar, closeChar, compr));
        return err is not null ? (null, err) : (comments, null);
    }

    // ---------------------------------------------------------------- imports

    private (List<FComment>?, FmtErr?) WriteImports(List<FImport> imports, List<FComment>? comments)
    {
        var m = new Dictionary<FImport, FComment>();
        List<FComment>? leftovers = null;
        foreach (var c in comments ?? [])
        {
            var match = imports.FirstOrDefault(i => c.Loc.Row == i.Loc.Row);
            if (match is not null)
            {
                m[match] = c;
            }
            else
            {
                (leftovers ??= []).Add(c);
            }
        }

        comments = leftovers;
        foreach (var group in GroupImports(imports))
        {
            FmtErr? err;
            (comments, err) = this.InsertComments(comments, group[0].Loc);
            if (err is not null)
            {
                return (null, err);
            }

            foreach (var i in group.OrderBy(i => i, ImportComparer.Instance))
            {
                this.StartLine();
                this.WriteImport(i);
                if (m.TryGetValue(i, out var c))
                {
                    this.Write(" " + CommentString(c));
                }

                this.EndLine();
            }

            this.BlankLine();
        }

        return (comments, null);
    }

    private static List<List<FImport>> GroupImports(List<FImport> imports)
    {
        var groups = new List<List<FImport>>();
        if (imports.Count == 0)
        {
            return groups;
        }

        var group = new List<FImport> { imports[0] };
        foreach (var i in imports.Skip(1))
        {
            if (i.Loc.Row - group[^1].Loc.Row > 1)
            {
                groups.Add(group);
                group = [];
            }

            group.Add(i);
        }

        groups.Add(group);
        return groups;
    }

    private void WriteImport(FImport imp)
    {
        this.Write("import ");
        var path = imp.Path.Kind == FTermKind.Ref ? imp.Path.Items : [imp.Path];
        if (IsFutureKeywordImport(imp))
        {
            var w2 = new FmtWriter(new FmtOpts { AllowKeywordsInRefs = true });
            w2.WriteRef(path, null);
            this.Write(w2.buf.ToString());
        }
        else
        {
            this.WriteRef(path, null);
        }

        if (!string.IsNullOrEmpty(imp.Alias))
        {
            this.Write(" as " + imp.Alias);
        }
    }

    // ---------------------------------------------------------------- iterables

    private (List<FComment>?, FmtErr?) WriteIterable(List<object> elements, FLoc last, FLoc close, List<FComment>? comments, Func<object, List<FComment>?, (List<FComment>?, FmtErr?)> fn)
    {
        var lines = GroupIterable(elements, last);
        var newlinePrecedesItem = false;
        if (lines.Count == 1)
        {
            foreach (var c in comments ?? [])
            {
                if (c.Loc.Row > last.Row && c.Loc.Row < close.Row)
                {
                    return (comments, new FmtErr("unexpected comment", unexpected: true));
                }
            }

            if (elements.Count > 0)
            {
                var first = ElementLoc(elements[0]);
                var cut = last.Text.IndexOf(first.Text, StringComparison.Ordinal);
                if (cut > 0)
                {
                    newlinePrecedesItem = last.Text.IndexOf('\n', 0, cut) > 0;
                }
            }
        }

        var isMultiline = lines.Count > 1 || (lines.Count == 1 && newlinePrecedesItem);
        if (isMultiline)
        {
            this.delay = true;
            this.EndLine();
            this.Up();
            this.StartLine();
        }

        FmtErr? err;
        var i = 0;
        for (; i < lines.Count - 1; i++)
        {
            (comments, err) = this.WriteIterableLine(lines[i], comments, fn);
            if (err is not null)
            {
                return (null, err);
            }

            this.Write(",");
            this.EndLine();
            this.StartLine();
        }

        (comments, err) = this.WriteIterableLine(lines[i], comments, fn);
        if (err is not null)
        {
            return (null, err);
        }

        if (isMultiline)
        {
            this.Write(",");
            this.EndLine();
            (comments, err) = this.InsertComments(comments, close);
            if (err is not null)
            {
                return (null, err);
            }

            if ((err = this.Down()) is not null)
            {
                return (null, err);
            }

            this.StartLine();
        }

        return (comments, null);
    }

    private (List<FComment>?, FmtErr?) WriteIterableLine(List<object> elements, List<FComment>? comments, Func<object, List<FComment>?, (List<FComment>?, FmtErr?)> fn)
    {
        if (elements.Count == 0)
        {
            return (comments, null);
        }

        FmtErr? err;
        var i = 0;
        for (; i < elements.Count - 1; i++)
        {
            (comments, err) = fn(elements[i], comments);
            if (err is not null)
            {
                return (null, err);
            }

            this.Write(", ");
        }

        return fn(elements[i], comments);
    }

    private static FLoc ElementLoc(object o) => o switch
    {
        FTerm t => t.Loc,
        FExpr e => e.Loc,
        ValueTuple<FTerm, FTerm> p => p.Item1.Loc,
        _ => throw new InvalidOperationException(),
    };

    private static List<List<object>> GroupIterable(List<object> elements, FLoc last)
    {
        // Upstream does not trust the locations of generated (`__local`) vars and keeps such elements ungrouped.
        if (elements.Any(HasGeneratedVar))
        {
            return [elements];
        }

        var sorted = elements.OrderBy(e => ElementLoc(e).Row).ThenBy(e => ElementLoc(e).Col).ToList();
        var lines = new List<List<object>>();
        var cur = new List<object>();
        for (var i = 0; i < sorted.Count; i++)
        {
            var loc = ElementLoc(sorted[i]);
            if (loc.Row - last.Row > 0 && i > 0)
            {
                lines.Add(cur);
                cur = [];
            }

            last = loc;
            cur.Add(sorted[i]);
        }

        lines.Add(cur);
        return lines;
    }

    private static bool HasGeneratedVar(object element) => element switch
    {
        FTerm t => HasGeneratedVar(t),
        (FTerm k, FTerm v) => HasGeneratedVar(k) || HasGeneratedVar(v),
        FExpr e => HasGeneratedVar(e),
        _ => false,
    };

    private static bool HasGeneratedVar(FTerm? t) => t is not null
        && ((t.Kind == FTermKind.Var && t.Value.StartsWith("__local", StringComparison.Ordinal))
            || t.Items.Any(HasGeneratedVar)
            || t.Pairs.Any(p => HasGeneratedVar(p.Key) || HasGeneratedVar(p.Value))
            || HasGeneratedVar(t.Head)
            || HasGeneratedVar(t.Tail)
            || t.Body.Any(HasGeneratedVar));

    private static bool HasGeneratedVar(FExpr e) =>
        HasGeneratedVar(e.Term)
        || e.Terms.Any(HasGeneratedVar)
        || e.Withs.Any(w => HasGeneratedVar(w.Target) || HasGeneratedVar(w.Value))
        || HasGeneratedVar(e.EveryKey)
        || HasGeneratedVar(e.EveryValue)
        || HasGeneratedVar(e.EveryDomain)
        || e.Body.Any(HasGeneratedVar)
        || e.Rhs.Any(HasGeneratedVar);

    private Func<object, List<FComment>?, (List<FComment>?, FmtErr?)> ObjectWriter() => (x, comments) =>
    {
        var (key, value) = ((FTerm, FTerm))x;
        var paren = IsUnionCall(key);
        if (paren)
        {
            this.Write("(");
        }

        FmtErr? err;
        (comments, err) = this.WriteTerm(key, comments);
        if (err is not null)
        {
            return (null, err);
        }

        if (paren)
        {
            this.Write(")");
        }

        this.Write(": ");
        var valueParen = IsUnionCall(value);
        if (valueParen)
        {
            this.Write("(");
        }

        var r = this.WriteTerm(value, comments);
        if (valueParen)
        {
            this.Write(")");
        }

        return r;
    };

    private Func<object, List<FComment>?, (List<FComment>?, FmtErr?)> ListWriter(bool parenUnionCalls) => (x, comments) =>
    {
        var t = (FTerm)x;
        var paren = IsUnionCall(t) && (parenUnionCalls || (t.Loc.Text.Length > 0 && t.Loc.Text[0] == '('));
        if (paren)
        {
            this.Write("(");
        }

        var r = this.WriteTerm(t, comments);
        if (paren)
        {
            this.Write(")");
        }

        return r;
    };

    // ---------------------------------------------------------------- unions and brace leads

    private static bool IsUnionExpr(FExpr expr) =>
        expr.Kind == FExprKind.Call && expr.Terms.Count == 3 && FmtNames.RefName(expr.Terms[0]) == "or";

    private static bool IsUnionCall(FTerm t) => t.Kind == FTermKind.Call && FmtNames.RefName(t.Items[0]) == "or";

    private void MarkUnionLead(FExpr expr)
    {
        if (expr.Negated)
        {
            return;
        }

        if (expr.IsLogical)
        {
            var (lhs, _) = FlattenLogical(expr);
            if (!lhs.Explicit && !lhs.Parens)
            {
                this.MarkUnionLead(lhs.Body[0]);
            }

            return;
        }

        if (IsUnionExpr(expr))
        {
            this.parenExpr = expr;
            return;
        }

        if (expr.Kind != FExprKind.Call || FmtNames.Infix(FmtNames.RefName(expr.Terms[0])) is not { } bi)
        {
            return;
        }

        FTerm? lead = null;
        if (expr.Terms.Count == bi.Arity + 1)
        {
            lead = expr.Terms[1];
        }
        else if (expr.Terms.Count == bi.Arity + 2)
        {
            lead = expr.Terms[^1];
        }

        if (lead is not null && IsUnionCall(lead))
        {
            this.parenTerm = lead;
        }
    }

    private static bool ExprRendersBraceLead(FExpr expr)
    {
        if (expr.Kind == FExprKind.Term)
        {
            return TermRendersBraceLead(expr.Term!);
        }

        if (expr.Kind == FExprKind.Call && FmtNames.Infix(FmtNames.RefName(expr.Terms[0])) is { } bi)
        {
            if (expr.Terms.Count == bi.Arity + 1)
            {
                return TermRendersBraceLead(expr.Terms[1]);
            }

            if (expr.Terms.Count == bi.Arity + 2)
            {
                return TermRendersBraceLead(expr.Terms[^1]);
            }
        }

        return false;
    }

    private static bool TermRendersBraceLead(FTerm t) => t.Kind switch
    {
        FTermKind.Set => t.Items.Count > 0,
        FTermKind.Object or FTermKind.SetCompr or FTermKind.ObjectCompr => true,
        FTermKind.Ref => t.Items.Count > 0 && TermRendersBraceLead(t.Items[0]),
        FTermKind.Call => FmtNames.Infix(FmtNames.RefName(t.Items[0])) is { } bi && t.Items.Count == bi.Arity + 1 && TermRendersBraceLead(t.Items[1]),
        _ => false,
    };

    // ---------------------------------------------------------------- primitives

    private static FLoc ClosingLoc(char skipOpen, char skipClose, char openChar, char closeChar, FLoc loc)
    {
        int i = 0, offset = 0;
        var text = loc.Text;
        if (skipOpen != '\0')
        {
            (i, offset) = SkipPast(skipOpen, skipClose, text);
        }

        for (; i < text.Length; i++)
        {
            if (text[i] == openChar)
            {
                break;
            }
        }

        if (i >= text.Length)
        {
            return NegativeRow;
        }

        var state = 1;
        while (state > 0)
        {
            i++;
            if (i >= text.Length)
            {
                return NegativeRow;
            }

            var ch = text[i];
            if (ch == openChar)
            {
                state++;
            }
            else if (ch == closeChar)
            {
                state--;
            }
            else if (ch == '\n')
            {
                offset++;
            }
        }

        return new FLoc(loc.Row + offset, 0, 0, string.Empty);
    }

    private static (int, int) SkipPast(char openChar, char closeChar, string text)
    {
        var i = 0;
        for (; i < text.Length; i++)
        {
            if (text[i] == openChar)
            {
                break;
            }
        }

        var state = 1;
        var offset = 0;
        while (state > 0)
        {
            i++;
            if (i >= text.Length)
            {
                return (i, offset);
            }

            var ch = text[i];
            if (ch == openChar)
            {
                state++;
            }
            else if (ch == closeChar)
            {
                state--;
            }
            else if (ch == '\n')
            {
                offset++;
            }
        }

        return (i, offset);
    }

    private void StartLine()
    {
        this.inline = true;
        for (var i = 0; i < this.level; i++)
        {
            this.Write(Indent);
        }
    }

    private void EndLine()
    {
        this.inline = false;
        if (this.beforeEnd is not null && !this.delay)
        {
            this.Write(" " + CommentString(this.beforeEnd));
            this.beforeEnd = null;
        }

        this.delay = false;
        this.Write("\n");
    }

    private FmtErr? BeforeLineEnd(FComment? c)
    {
        if (this.beforeEnd is not null)
        {
            if (c is null)
            {
                return null;
            }

            this.beforeEnd = null;
            return new FmtErr("unexpected new comment", unexpected: true);
        }

        this.beforeEnd = c;
        return null;
    }

    private void BlankLine()
    {
        if (this.inline)
        {
            this.EndLine();
        }

        this.Write("\n");
    }

    private void Write(string s) => this.buf.Append(s);

    private void WriteLine(string s)
    {
        if (!this.inline)
        {
            this.StartLine();
        }

        this.Write(s);
        this.EndLine();
    }

    private void Up() => this.level++;

    private FmtErr? Down()
    {
        if (this.level == 0)
        {
            return new FmtErr("negative indentation level");
        }

        this.level--;
        return null;
    }
}