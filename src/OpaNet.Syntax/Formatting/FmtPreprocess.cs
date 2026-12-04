// -----------------------------------------------------------------------
// <copyright file="FmtPreprocess.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Upstream's <c>fmtOpts</c>, for the default (Rego v1) target.</summary>
internal sealed class FmtOpts
{
    public bool RegoV1 { get; init; }

    public bool RegoV2 { get; init; }

    public bool Ifs { get; init; }

    public bool Contains { get; init; }

    public bool RegoV1Imported { get; set; }

    public bool RegoV2Imported { get; set; }

    public bool RefHeads { get; set; }

    public bool AllowKeywordsInRefs { get; init; }

    public List<string> FutureKeywords { get; } = [];
}

/// <summary>The preprocessing and import handling of upstream's <c>AstWithOpts</c> and <c>formatImports</c>.</summary>
internal sealed partial class FmtWriter
{
    private static FmtOpts Preprocess(FModule module, out HashSet<string> extraFutureKeywordImports)
    {
        var o = new FmtOpts
        {
            RegoV1 = true,
            RegoV2 = module.Baseline == RegoVersion.V2,
            Ifs = true,
            Contains = true,
            AllowKeywordsInRefs = true,
        };
        var extra = new HashSet<string>(StringComparer.Ordinal);

        foreach (var imp in module.Imports)
        {
            if (WhichFutureKeyword(imp) is { } kw)
            {
                o.FutureKeywords.Add(kw);
            }

            if (IsRegoImport(imp, "v1"))
            {
                o.RegoV1Imported = true;
            }
            else if (IsRegoImport(imp, "v2"))
            {
                o.RegoV1Imported = true;
                o.RegoV2Imported = true;
            }
        }

        foreach (var rule in module.Rules)
        {
            for (var r = rule; r is not null; r = r.Else)
            {
                var headLen = r.Head.Reference.Count;
                if (headLen > 2 || (headLen == 2 && r.Head.Key is not null && r.Head.Value is null))
                {
                    o.RefHeads = true;
                }

                VisitBody(r.Body, extra);
                VisitTerms(r.Head.Args, extra);
                VisitTerm(r.Head.Key, extra);
                VisitTerm(r.Head.Value, extra);
            }
        }

        extraFutureKeywordImports = extra;
        return o;
    }

    private static void VisitBody(List<FExpr> body, HashSet<string> extra)
    {
        foreach (var e in body)
        {
            switch (e.Kind)
            {
                case FExprKind.Every:
                    extra.Add("every");
                    break;
                case FExprKind.Not:
                    extra.Add("not");
                    break;
                case FExprKind.And:
                    extra.Add("and");
                    break;
                case FExprKind.Or:
                    extra.Add("or");
                    break;
                case FExprKind.Call when e.Operator is FmtNames.Member2 or FmtNames.Member3:
                    extra.Add("in");
                    break;
            }

            if (e.Negated && e.IsLogical)
            {
                extra.Add("not");
            }

            VisitBody(e.Body, extra);
            VisitBody(e.Rhs, extra);
            VisitTerm(e.Term, extra);
            VisitTerms(e.Terms, extra);
            VisitTerm(e.EveryKey, extra);
            VisitTerm(e.EveryValue, extra);
            VisitTerm(e.EveryDomain, extra);
            foreach (var w in e.Withs)
            {
                VisitTerm(w.Target, extra);
                VisitTerm(w.Value, extra);
            }
        }
    }

    private static void VisitTerms(List<FTerm> terms, HashSet<string> extra)
    {
        foreach (var t in terms)
        {
            VisitTerm(t, extra);
        }
    }

    private static void VisitTerm(FTerm? t, HashSet<string> extra)
    {
        if (t is null)
        {
            return;
        }

        VisitTerms(t.Items, extra);
        foreach (var (k, v) in t.Pairs)
        {
            VisitTerm(k, extra);
            VisitTerm(v, extra);
        }

        VisitTerm(t.Head, extra);
        VisitTerm(t.Tail, extra);
        VisitBody(t.Body, extra);
        VisitBody([.. t.Parts.OfType<FExpr>()], extra);
    }

    private static List<FTerm> PathOf(FImport imp) => imp.Path.Kind == FTermKind.Ref ? imp.Path.Items : [imp.Path];

    private static bool PathIs(FImport imp, params string[] segments)
    {
        var path = PathOf(imp);
        if (path.Count != segments.Length)
        {
            return false;
        }

        for (var i = 0; i < path.Count; i++)
        {
            var t = path[i];
            var ok = i == 0 ? t.Kind == FTermKind.Var : t.Kind == FTermKind.String;
            if (!ok || t.Value != segments[i])
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsRegoImport(FImport imp, string version) => PathIs(imp, "rego", version);

    private static bool IsAllFutureKeywords(FImport imp) => PathIs(imp, "future", "keywords");

    private static string? WhichFutureKeyword(FImport imp)
    {
        var path = PathOf(imp);
        return path.Count == 3 && PathIs(imp, "future", "keywords", path[2].Value) ? path[2].Value : null;
    }

    private static bool IsFutureKeywordImport(FImport imp) => WhichFutureKeyword(imp) is not null;

    private static bool IsFutureImport(FImport imp) => PathOf(imp) is [{ Kind: FTermKind.Var, Value: "future" }, ..];

    // formatImports for a single-version target, without dropping redundant directive imports (plain `opa fmt`).
    private static void FormatImports(FModule module, FmtOpts o, HashSet<string> extra)
    {
        if (module.Baseline == RegoVersion.V2)
        {
            // Every future keyword is standard in v2 (and future imports are rejected), so none is ever added.
            return;
        }

        var imps = module.Imports;
        var regoV2Imported = imps.Any(i => IsRegoImport(i, "v2"));
        if (regoV2Imported)
        {
            imps.RemoveAll(i => IsRegoImport(i, "v1"));
        }

        var regoV1Imported = imps.Any(i => IsRegoImport(i, "v1")) || regoV2Imported;
        if (!regoV1Imported)
        {
            foreach (var kw in o.FutureKeywords)
            {
                EnsureFutureKeywordImport(imps, kw);
            }
        }
        else
        {
            imps.RemoveAll(IsFutureImport);
        }

        if (!regoV2Imported)
        {
            // Only the v2 keywords are future keywords for a v1 module.
            foreach (var kw in new[] { "not", "and", "or" }.Where(extra.Contains))
            {
                EnsureFutureKeywordImport(imps, kw);
            }
        }

        o.RegoV2Imported |= regoV2Imported;
    }

    private static void EnsureFutureKeywordImport(List<FImport> imps, string kw)
    {
        foreach (var imp in imps)
        {
            if (IsAllFutureKeywords(imp) || WhichFutureKeyword(imp) == kw || (WhichFutureKeyword(imp) == "every" && kw == "in"))
            {
                return;
            }
        }

        var maxRow = imps.Where(i => IsFutureImport(i) || IsRegoImport(i, "v1")).Select(i => i.Loc.Row).DefaultIfEmpty(0).Max();
        var text = "import future.keywords." + kw;
        var loc = new FLoc(maxRow == 0 ? 1 : maxRow + 1, 1, 0, text);
        var path = FTerm.RefOf(loc, FTerm.Var("future", loc), FTerm.Str("keywords", loc), FTerm.Str(kw, loc));
        imps.Add(new FImport { Loc = loc, Path = path, Added = true });
    }

    /// <summary>Orders imports as upstream's <c>Import.Compare</c>: by path, then alias.</summary>
    private sealed class ImportComparer : IComparer<FImport>
    {
        public static readonly ImportComparer Instance = new();

        public int Compare(FImport? x, FImport? y)
        {
            var a = PathOf(x!);
            var b = PathOf(y!);
            for (var i = 0; i < Math.Min(a.Count, b.Count); i++)
            {
                var c = CompareTerm(a[i], b[i]);
                if (c != 0)
                {
                    return c;
                }
            }

            var len = a.Count.CompareTo(b.Count);
            return len != 0 ? len : string.CompareOrdinal(x!.Alias ?? string.Empty, y!.Alias ?? string.Empty);
        }

        private static int Rank(FTerm t) => t.Kind switch
        {
            FTermKind.Null => 0,
            FTermKind.Bool => 1,
            FTermKind.Number => 2,
            FTermKind.String => 3,
            FTermKind.Var => 4,
            FTermKind.Ref => 5,
            _ => 6,
        };

        private static int CompareTerm(FTerm a, FTerm b)
        {
            var r = Rank(a).CompareTo(Rank(b));
            if (r != 0)
            {
                return r;
            }

            return a.Kind == FTermKind.Number
                ? double.Parse(a.Value, System.Globalization.CultureInfo.InvariantCulture).CompareTo(double.Parse(b.Value, System.Globalization.CultureInfo.InvariantCulture))
                : string.CompareOrdinal(a.Value, b.Value);
        }
    }
}
