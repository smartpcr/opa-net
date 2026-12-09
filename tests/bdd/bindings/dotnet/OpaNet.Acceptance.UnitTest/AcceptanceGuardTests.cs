// -----------------------------------------------------------------------
// <copyright file="AcceptanceGuardTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Globalization;
using Bdd.Suite.Actions;
using Bdd.Suite.Run;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Cli.Ledger;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Ledger;
using OpaNet.Acceptance.Suites;

/// <summary>
/// Stage 1.5, the applied guard (architecture 2.8, 4.5; HD-03, AC-06): <see cref="GuardRules"/> over the committed
/// catalog, <c>suite.schema.json</c>, <c>suites/*.yml</c> and <c>stages.yaml</c>, read read-only from the checkout
/// through <see cref="RepoPath"/> (service:repo-tree, C4b), plus lint with the binding check, the per-stage pending
/// counts in the test log, and the gate's expected test sets attached as <c>acceptance-expected.json</c>.
/// </summary>
[TestClass]
public sealed class AcceptanceGuardTests
{
    private const int OpaNetActionCount = 56;
    private const string SchemaDirectory = "tests/bdd/schema";
    private const string SuitesDirectory = "tests/bdd/suites";

    private static readonly Lazy<(string Name, string Text)[]> SuiteFiles = new(() =>
        Directory.GetFiles(RepoPath.Resolve(SuitesDirectory), "*.yml")
            .Order(StringComparer.Ordinal)
            .Select(path => (Path.GetFileNameWithoutExtension(path), File.ReadAllText(path)))
            .ToArray());

    /// <summary>Gets or sets the test context.</summary>
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void CatalogRegistrationsAndSchema_ListTheSame56Actions()
    {
        var documents = CommittedDocuments();

        documents.CatalogActions.Should().HaveCount(OpaNetActionCount);
        documents.RegisteredActions.Should().HaveCount(OpaNetActionCount);
        documents.SchemaActions.Should().HaveCount(OpaNetActionCount);
        GuardRules.ActionSetsAgree(documents.CatalogActions, documents.RegisteredActions, documents.SchemaActions).Should().BeEmpty();
    }

    /// <summary>
    /// <see cref="OpaNetActions.Implemented"/> lists exactly the registered handlers that are not stubs, so a merge
    /// cannot silently drop an implemented action (and the activation guard then refuse its cases) or list a stub.
    /// Each handler runs once on a fresh run whose case has not begun: a stub throws <see cref="NotImplementedException"/>
    /// before touching anything, while an implemented handler returns or fails fast with an <see cref="ActionException"/>.
    /// </summary>
    [TestMethod]
    public void Implemented_ListsExactlyTheHandlersThatAreNotStubs()
    {
        var notStubs = new OpaNetExtension().Actions
            .Where(action => !IsStub(action.Handler, FakeActionRequest.For(action.Name)))
            .Select(action => action.Name)
            .ToArray();

        notStubs.Should().BeEquivalentTo(OpaNetActions.Implemented);
    }

    [TestMethod]
    public void EveryGuardRule_HoldsOverTheCommittedTree()
    {
        GuardRules.Evaluate(CommittedDocuments()).Should().BeEmpty();
    }

    [TestMethod]
    public void Lint_WithTheCSharpBindingCheck_IsClean()
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        string[] args =
        [
            "lint",
            "--path", Path.Combine(RepoPath.Resolve(SuitesDirectory), "*.yml"),
            "--schema-root", RepoPath.Resolve(SchemaDirectory),
            "--binding-check", "--binding", "csharp", "--strict",
        ];

        var exitCode = Runner.Run(args, output, output, new OpaNetExtension());

        this.TestContext.WriteLine(output.ToString());
        exitCode.Should().Be(0, "suiterun lint --binding-check --binding csharp --strict must report no finding:\n{0}", output);
        output.ToString().Should().Contain($"{SuiteFiles.Value.Length} suite file(s), 0 finding(s)");
    }

    [TestMethod]
    public void PendingAndActiveCountsPerStage_AreLogged()
    {
        var cases = SuiteFiles.Value.SelectMany(s => LedgerSuite.Parse(s.Name, s.Text).Cases).ToArray();
        var ledger = StageLedger.Parse(File.ReadAllText(RepoPath.Resolve("tests/bdd/stages.yaml")));

        this.TestContext.WriteLine("stage            pending  active");
        foreach (var stage in ledger.Stages)
        {
            var tagged = cases.Where(c => c.Tags.Stages.Contains(stage.Id, StringComparer.Ordinal)).ToArray();
            this.TestContext.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "{0,-16} {1,7}  {2,6}",
                stage.Id,
                tagged.Count(c => c.Tags.Switches.Contains(TagSet.Pending, StringComparer.Ordinal)),
                tagged.Count(c => c.Tags.Switches.Contains(TagSet.Active, StringComparer.Ordinal))));
        }

        cases.Should().OnlyContain(c => c.Tags.Switches.Count == 1, "every case carries exactly one of pending or active");
    }

    /// <summary>ProcessTextGuardTests (Stage 1.7, HD-10): the switch-on rule cannot silently leave the PR template or CLAUDE.md.</summary>
    [TestMethod]
    public void ProcessTextGuardTests_ThePrTemplateAndClaudeMd_StateTheStagePgSwitchOnRule()
    {
        GuardRules.ProcessTextFiles.Should().Equal(".github/PULL_REQUEST_TEMPLATE.md", "CLAUDE.md");

        GuardRules.ProcessTextFiles
            .SelectMany(file => GuardRules.SwitchOnRuleStated(file, File.ReadAllText(RepoPath.Resolve(file))))
            .Should().BeEmpty();
    }

    /// <summary>
    /// ProcessTextGuardTests (Stage 1.7, D-13): the PR template holds none of the markers finalize-closing-pr.ps1
    /// actually uses, so a closing PR body keeps the evidence record's one <c>gate-evidence</c> placeholder block.
    /// </summary>
    [TestMethod]
    public void ProcessTextGuardTests_ThePrTemplate_LeavesTheFinalizerOneGateEvidenceBlock()
    {
        const string Template = ".github/PULL_REQUEST_TEMPLATE.md";
        const string Finalizer = "scripts/finalize-closing-pr.ps1";

        GuardRules.FinalizerMarkersMatchScript(Finalizer, File.ReadAllText(RepoPath.Resolve(Finalizer))).Should().BeEmpty();
        GuardRules.NoFinalizerBodyMarker(Template, File.ReadAllText(RepoPath.Resolve(Template))).Should().BeEmpty();
    }

    [TestMethod]
    public void TheGeneratedAssembly_IsNotParallelized()
    {
        var generated = typeof(Suite_RegoLanguage).Assembly;

        GuardRules.NoParallelize(generated.GetName().Name!, generated.GetCustomAttributesData().Select(a => a.AttributeType.FullName!))
            .Should().BeEmpty();
    }

    [TestMethod]
    public void TheGateSelection_ExpectsOneGeneratedTestPerRow_AndIsAttached()
    {
        var expected = AcceptanceExpected.Build(
            "gate",
            SuiteFiles.Value,
            AcceptanceExpected.Reflect(typeof(Suite_RegoLanguage).Assembly),
            HeadSha.FromProcess());
        // MSTest deletes its Deploy_* folder before the TRX logger copies attachments, so on the gate the manifest is
        // written beside the journal, where scripts/verify-acceptance-run.ps1 reads it.
        var journal = ExecutionJournal.FromEnvironment(Environment.GetEnvironmentVariable, RepoPath.Root);
        var directory = journal is not null
            ? Path.GetDirectoryName(journal.Path)!
            : this.TestContext.TestResultsDirectory ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "acceptance-expected.json");
        File.WriteAllText(path, expected.ToJson());
        this.TestContext.AddResultFile(path);
        this.TestContext.WriteLine($"gate: {expected.LedgerCases} ledger case(s), {expected.ExpectedCaseRows.Count} row(s), {expected.ExpectedTrxTests.Count} test(s)");

        expected.Mismatches.Should().BeEmpty();
        expected.ExpectedTrxTests.Should().HaveCount(expected.ExpectedCaseRows.Count);
    }

    private static bool IsStub(Func<ActionRequest, object?> handler, ActionRequest request)
    {
        try
        {
            handler(request);
            return false;
        }
        catch (NotImplementedException)
        {
            return true;
        }
        catch (ActionException)
        {
            return false;
        }
    }

    private static GuardDocuments CommittedDocuments() => new()
    {
        Suites = SuiteFiles.Value.Select(s => GuardSuite.Parse(s.Name, s.Text)).ToArray(),
        Stages = StageLedger.Parse(File.ReadAllText(RepoPath.Resolve("tests/bdd/stages.yaml"))),
        CatalogActions = GuardRules.CatalogActionNames(File.ReadAllText(RepoPath.Resolve($"{SchemaDirectory}/actions.catalog.yaml"))),
        RegisteredActions = new OpaNetExtension().Actions.Select(a => a.Name).ToHashSet(StringComparer.Ordinal),
        SchemaActions = GuardRules.SchemaActionNames(File.ReadAllText(RepoPath.Resolve($"{SchemaDirectory}/suite.schema.json"))),
        ImplementedActions = OpaNetActions.Implemented,
        PathExists = RepoPath.Exists,
    };
}
