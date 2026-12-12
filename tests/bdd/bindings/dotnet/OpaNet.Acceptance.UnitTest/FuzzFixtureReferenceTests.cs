// -----------------------------------------------------------------------
// <copyright file="FuzzFixtureReferenceTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Collections;
using System.Text.RegularExpressions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 6.4: every repository path a <c>stage-h5</c> case of suite 30 names under <c>testdata/</c> (<c>fixture.copy</c>
/// <c>from</c>, <c>fs.*</c> <c>path</c>, <c>bundle.read</c> <c>path</c>) exists in the checkout, and each <c>repo.check</c>
/// <c>requireMeta</c> glob matches at least one input in every registered target's <c>testdata/fuzz/&lt;target&gt;/</c>.
/// Each failure names the case, the step index and the path.
/// </summary>
[TestClass]
public sealed class FuzzFixtureReferenceTests
{
    /// <summary>Suite 30, relative to the repository root.</summary>
    public const string SuitePath = "tests/bdd/suites/30-fuzz-and-regression-testing.yml";

    /// <summary>The stage tag whose cases are checked.</summary>
    public const string StageTag = "stage-h5";

    private static readonly Regex RowReference = new(@"\$\{row\.([A-Za-z0-9_]+)\}", RegexOptions.CultureInvariant);

    private TempDirFixture root = null!;

    [TestInitialize]
    public void Initialize() => this.root = new TempDirFixture();

    [TestCleanup]
    public void Cleanup() => this.root.Dispose();

    [TestMethod]
    public void CommittedSuite_EveryStageH5TestdataReferenceResolves()
    {
        var text = File.ReadAllText(RepoPath.Resolve(SuitePath));
        var references = References(text);

        references.Should().Contain(r => r.Case == "fuz-001-fuzz-rego-parser" && r.Kind == "from" && r.Path == "testdata/fuzz/parser/seeds.txt");
        references.Should().Contain(r => r.Case.StartsWith("fuz-017-", StringComparison.Ordinal) && r.Kind == "path" && r.Path == "testdata/fuzz");
        references.Should().Contain(r => r.Case.StartsWith("fuz-017-", StringComparison.Ordinal) && r.Kind == "requireMeta" && r.Path == "testdata/fuzz/*/regressions/*");
        Check(text, RepoPath.Root, ProductLoadContext.Host.FuzzTargetNames).Should().BeEmpty();
    }

    [TestMethod]
    public void MissingFixtureReference_IsNamedWithTheCaseStepIndexAndPath()
    {
        const string Suite = """
            tests:
              - name: fuz-901-missing-seeds
                tags: [FUZ-901, gate, pending, stage-h5]
                steps:
                  - action: fixture.workspace
                  - action: fixture.copy
                    from: testdata/fuzz/parser/nosuch.txt
              - name: fuz-902-other-stage
                tags: [FUZ-902, gate, pending, stage-h3]
                steps:
                  - action: fixture.copy
                    from: testdata/fuzz/parser/alsomissing.txt
            """;

        Check(Suite, this.root.Path, ["parser"]).Should().ContainSingle()
            .Which.Should().Contain("fuz-901-missing-seeds").And.Contain("steps[1]").And.Contain("testdata/fuzz/parser/nosuch.txt");
    }

    [TestMethod]
    public void FsAndBundleReadPaths_AndRowValues_AreResolved()
    {
        const string Suite = """
            tests:
              - name: fuz-903-paths
                tags: [stage-h5]
                steps:
                  - action: fs.list
                    path: testdata/fuzz
                  - action: bundle.read
                    path: testdata/fuzz/bundle/missing.tar.gz
                  - action: fs.read
                    path: ${row.file}
                    table:
                      - file: testdata/fuzz/parser/seeds.txt
                      - file: testdata/fuzz/json/seeds.txt
                  - action: bundle.read
                    path: ${capture.bundle.path}
            """;
        this.Write("testdata/fuzz/parser/seeds.txt");

        Check(Suite, this.root.Path, ["parser"]).Should().BeEquivalentTo(
            "case fuz-903-paths steps[1] (bundle.read path): testdata/fuzz/bundle/missing.tar.gz does not exist",
            "case fuz-903-paths steps[2] (fs.read path): testdata/fuzz/json/seeds.txt does not exist");
    }

    [TestMethod]
    public void RequireMetaGlob_MustMatchAnInputInEveryTargetDirectory()
    {
        const string Suite = """
            tests:
              - name: fuz-904-replay
                tags: [stage-h5]
                steps:
                  - action: repo.check
                    check: testHygiene
                    args:
                      requireMeta: testdata/fuzz/*/regressions/*
            """;
        this.Write("testdata/fuzz/parser/regressions/a.rego");
        this.Write("testdata/fuzz/parser/regressions/a.rego.meta.json");
        this.Write("testdata/fuzz/json/regressions/a.json.meta.json");

        Check(Suite, this.root.Path, ["parser", "json"]).Should().ContainSingle()
            .Which.Should().Contain("fuz-904-replay").And.Contain("steps[0]").And.Contain("testdata/fuzz/*/regressions/*")
            .And.Contain("testdata/fuzz/json/");
    }

    /// <summary>Returns one problem per unresolved <c>testdata/</c> reference of the suite's <c>stage-h5</c> cases.</summary>
    /// <param name="suiteText">The suite YAML.</param>
    /// <param name="repoRoot">The repository root the paths resolve against.</param>
    /// <param name="targets">The registered fuzz targets, each of which a <c>requireMeta</c> glob must cover.</param>
    internal static IReadOnlyList<string> Check(string suiteText, string repoRoot, IReadOnlyList<string> targets)
    {
        var problems = new List<string>();
        foreach (var reference in References(suiteText))
        {
            var at = $"case {reference.Case} steps[{reference.Step}] ({reference.Action} {reference.Kind})";
            if (reference.Kind != "requireMeta")
            {
                var full = RepoPath.Resolve(repoRoot, reference.Path);
                if (!File.Exists(full) && !Directory.Exists(full))
                {
                    problems.Add($"{at}: {reference.Path} does not exist");
                }

                continue;
            }

            var inputs = GlobInputs(repoRoot, reference.Path);
            foreach (var target in targets)
            {
                var directory = $"{FuzzRegressionTests.FuzzRoot}/{target}/";
                if (!inputs.Any(i => i.StartsWith(directory, StringComparison.Ordinal)))
                {
                    problems.Add($"{at}: {reference.Path} matches no input under {directory}");
                }
            }
        }

        return problems;
    }

    // The testdata/ references of every stage-h5 case: (case, step index, action, kind, path), ${row.x} expanded over the
    // step's table; any other ${...} is a runtime value and is skipped.
    private static List<(string Case, int Step, string Action, string Kind, string Path)> References(string suiteText)
    {
        var references = new List<(string, int, string, string, string)>();
        var suite = (OrderedMap)SuiteDocument.Load(suiteText).Value!;
        foreach (var test in (suite.List("tests") ?? []).OfType<OrderedMap>())
        {
            if (!(test.List("tags") ?? []).OfType<string>().Contains(StageTag, StringComparer.Ordinal))
            {
                continue;
            }

            var name = test.Text("name") ?? "(unnamed)";
            var steps = (test.List("steps") ?? []).OfType<object?>().ToList();
            for (var i = 0; i < steps.Count; i++)
            {
                if (steps[i] is not OrderedMap step || step.Text("action") is not { } action)
                {
                    continue;
                }

                var (kind, value) = action switch
                {
                    "fixture.copy" => ("from", step.Value("from")),
                    "bundle.read" => ("path", step.Value("path")),
                    "repo.check" => ("requireMeta", (step.Value("args") as OrderedMap)?.Value("requireMeta")),
                    _ when action.StartsWith("fs.", StringComparison.Ordinal) => ("path", step.Value("path")),
                    _ => (string.Empty, null),
                };
                foreach (var path in Expand(value as string, step.List("table")))
                {
                    if (path.StartsWith("testdata/", StringComparison.Ordinal))
                    {
                        references.Add((name, i, action, kind, path));
                    }
                }
            }
        }

        return references;
    }

    private static IEnumerable<string> Expand(string? value, IList? table)
    {
        if (value is null)
        {
            return [];
        }

        if (!RowReference.IsMatch(value))
        {
            return value.Contains("${", StringComparison.Ordinal) ? [] : [value];
        }

        return (table ?? Array.Empty<object>()).OfType<OrderedMap>()
            .Select(row => RowReference.Replace(value, m => row.Value(m.Groups[1].Value) as string ?? m.Value))
            .Where(expanded => !expanded.Contains("${", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal);
    }

    // The repository-relative inputs (not *.meta.json) the glob matches: '*' and '?' stay within one path segment.
    private static List<string> GlobInputs(string repoRoot, string glob)
    {
        var wildcard = glob.IndexOfAny(['*', '?']);
        var prefix = wildcard < 0 ? glob : glob[..(glob.LastIndexOf('/', wildcard) + 1)];
        var start = prefix.Length == 0 ? Path.GetFullPath(repoRoot) : RepoPath.Resolve(repoRoot, prefix);
        if (!Directory.Exists(start))
        {
            return [];
        }

        var pattern = new Regex(
            "^" + Regex.Escape(glob).Replace(@"\*", "[^/]*", StringComparison.Ordinal).Replace(@"\?", "[^/]", StringComparison.Ordinal) + "$",
            RegexOptions.CultureInvariant);
        return Directory.EnumerateFiles(start, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(repoRoot, f).Replace('\\', '/'))
            .Where(f => pattern.IsMatch(f) && !f.EndsWith(".meta.json", StringComparison.Ordinal))
            .ToList();
    }

    private void Write(string relative)
    {
        var path = Path.Combine(this.root.Path, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{}");
    }
}
