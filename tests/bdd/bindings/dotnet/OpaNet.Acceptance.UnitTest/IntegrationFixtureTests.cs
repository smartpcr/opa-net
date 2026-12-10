// -----------------------------------------------------------------------
// <copyright file="IntegrationFixtureTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Ledger;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 7.1 (HC-14, AC-06): the committed <c>testdata/integration/**</c> fixtures the <c>stage-h6</c> cases copy,
/// read read-only from the checkout (service:repo-tree). Every policy compiles through <c>RegoEngineBuilder</c>
/// (<c>engine.build</c>, default capabilities) with OpaNet's registered builtins only, every <c>fixture.copy</c> source
/// of a <c>stage-h6</c> case exists under its fixture directory, and a directory holding copied content carries its
/// <c>NOTICE</c> or <c>LICENSE</c>. Stage 7.3 adds the <c>terraform</c>, <c>cicd</c> and <c>cloud</c> directories that
/// suite 28's AUTH-032 to AUTH-034 copy, and pins <c>testdata/** -text</c> (HC-13) with <c>git check-attr</c>.
/// </summary>
[TestClass]
public sealed partial class IntegrationFixtureTests
{
    private const string IntegrationRoot = "testdata/integration";
    private const string Stage = "stage-h6";
    private const string AuthSuite = "28-application-and-authorization-integration";

    private static readonly string[] AttributionFiles = ["NOTICE", "LICENSE"];
    private static readonly string[] InfrastructureDirectories = ["terraform", "cicd", "cloud"];

    [TestMethod]
    public void EveryCommittedPolicy_CompilesWithZeroErrorsAndZeroMissingBuiltins()
    {
        var root = RepoPath.Resolve(IntegrationRoot);

        FixtureDirectories(root).Select(Path.GetFileName).Should().Contain(new[] { "k8s" }.Concat(InfrastructureDirectories));
        CompileFailures(root).Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("terraform", "terraform.rego")]
    [DataRow("cicd", "deploy.rego")]
    [DataRow("cloud", "storage.rego")]
    public void InfrastructurePolicies_CompileThroughTheEngineBuilder_WithRegisteredBuiltinsOnly(string directory, string policy)
    {
        var policies = Policies(RepoPath.Resolve($"{IntegrationRoot}/{directory}"));

        var capture = Compile(policies);

        policies.Select(Path.GetFileName).Should().Equal(policy);
        capture.Value("ok").Should().Be(true, Describe(capture));
        capture.Value("errorCount").Should().Be(0L);
        ((List<object?>)capture.Value("missingBuiltins")!).Should().BeEmpty();
        ((List<object?>)capture.Value("profile")!).Should().Contain("sprintf");
    }

    /// <summary>
    /// Each infrastructure policy, given the input its case writes with <c>fixture.writeFiles</c> (read from suite 28, so
    /// the two cannot drift), denies exactly the messages the case asserts; AUTH-033's approved deploy denies nothing.
    /// </summary>
    [TestMethod]
    [DataRow("auth-032-terraform-configuration-validation", "terraform", "plan.json", "aws_s3_bucket.logs must not be public")]
    [DataRow("auth-033-ci-cd-deployment-policy-validation", "cicd", "deploy.json", "deployment to prod requires 1 approval")]
    [DataRow("auth-033-ci-cd-deployment-policy-validation", "cicd", "deploy-approved.json", "")]
    [DataRow("auth-034-cloud-resource-compliance-validation", "cloud", "resources.json", "storage account \"st1\" must require HTTPS|storage account \"st1\" must use TLS1_2")]
    public void InfrastructurePolicies_DenyExactlyWhatTheirCaseAsserts_ForTheCasesOwnInput(string caseName, string directory, string inputFile, string expected)
    {
        var input = CaseInput(Suite(AuthSuite), caseName, inputFile);

        var eval = Evaluate(Policies(RepoPath.Resolve($"{IntegrationRoot}/{directory}")), $"data.{directory}.deny", input);

        eval.Value("error").Should().BeNull();
        eval.Value("defined").Should().Be(true);
        ((List<object?>)eval.Value("value")!).Should().BeEquivalentTo(expected.Split('|', StringSplitOptions.RemoveEmptyEntries));
    }

    [TestMethod]
    public void EveryInfrastructurePathACaseCopies_ExistsUnderItsFixtureDirectory()
    {
        var suites = Directory.GetFiles(RepoPath.Resolve("tests/bdd/suites"), "*.yml").Order(StringComparer.Ordinal)
            .Select(file => Suite(Path.GetFileNameWithoutExtension(file)));

        var sources = suites.SelectMany(suite => GuardRules.FixtureCopySources(suite, _ => true))
            .Where(s => InfrastructureDirectories.Any(d => IsUnder(s.Path, $"{IntegrationRoot}/{d}")))
            .ToList();

        sources.Select(s => s.Case.Tags.CatalogId).Distinct().Should().BeEquivalentTo("AUTH-032", "AUTH-033", "AUTH-034");
        sources.Select(s => s.Path).Distinct().Should().BeEquivalentTo(InfrastructureDirectories.Select(d => $"{IntegrationRoot}/{d}"));
        sources.Should().OnlyContain(s => RepoPath.Exists(s.Path));
    }

    /// <summary>
    /// HC-13: <c>testdata/** -text</c> leaves every committed fixture byte as is. <c>git check-attr text</c> reports
    /// <c>unset</c> for each file under <c>testdata/integration/</c>, and <c>set</c> for a <c>*.sh</c> control path, so a
    /// probe that cannot tell the two apart fails here rather than passing vacuously.
    /// </summary>
    [TestMethod]
    public void EveryIntegrationFixture_HasTheTextAttributeUnset()
    {
        var root = RepoPath.Resolve(IntegrationRoot);
        var fixtures = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(RepoPath.Root, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToList();
        const string Control = "scripts/control.sh";

        var attributes = TextAttributes([.. fixtures, Control]);

        fixtures.Select(Path.GetDirectoryName).Select(d => d!.Replace('\\', '/')).Distinct()
            .Should().Contain(InfrastructureDirectories.Select(d => $"{IntegrationRoot}/{d}"));
        attributes.Keys.Should().BeEquivalentTo([.. fixtures, Control]);
        attributes.Where(a => a.Key != Control).Should().OnlyContain(a => a.Value == "unset");
        attributes[Control].Should().Be("set");
    }

    [TestMethod]
    public void KubernetesPolicies_CompileThroughTheEngineBuilder_WithRegisteredBuiltinsOnly()
    {
        var policies = Policies(RepoPath.Resolve($"{IntegrationRoot}/k8s"));

        var capture = Compile(policies);

        policies.Select(Path.GetFileName).Should().BeEquivalentTo("admission.rego", "audit.rego");
        capture.Value("ok").Should().Be(true, Describe(capture));
        capture.Value("errorCount").Should().Be(0L);
        ((List<object?>)capture.Value("missingBuiltins")!).Should().BeEmpty();
        ((List<object?>)capture.Value("profile")!).Should().Contain(new object?[] { "sprintf", "concat", "object.get", "array.concat" });
    }

    [TestMethod]
    public void AScratchPolicyCallingAnUnregisteredBuiltin_FailsNamingTheFileAndTheBuiltin()
    {
        using var scratch = new TempDirFixture();
        foreach (var policy in Policies(RepoPath.Resolve($"{IntegrationRoot}/k8s")))
        {
            scratch.WriteFile($"k8s/{Path.GetFileName(policy)}", File.ReadAllText(policy));
        }

        scratch.WriteFile("k8s/extra.rego", "package k8s.extra\n\nchecked := unregistered.builtin(input.request.uid)\n");

        CompileFailures(scratch.Path).Should().ContainSingle()
            .Which.Should().Contain("extra.rego").And.Contain("unregistered.builtin");
    }

    [TestMethod]
    public void EveryKubernetesPathAStageH6CaseCopies_ExistsUnderTheK8sFixtures()
    {
        var suite = Suite("27-kubernetes-integration");

        var sources = GuardRules.FixtureCopySources(suite, IsStageH6);

        sources.Select(s => s.Case.Tags.CatalogId).Distinct().Should().BeEquivalentTo("K8S-001", "K8S-002");
        sources.Should().OnlyContain(s => IsUnder(s.Path, $"{IntegrationRoot}/k8s"));
        sources.Should().OnlyContain(s => RepoPath.Exists(s.Path));
        GuardRules.FixtureCopiesExist([suite], RepoPath.Exists, IsStageH6).Should().BeEmpty();
    }

    [TestMethod]
    public void AStageH6CaseCopyingAMissingKubernetesPath_IsNamedWithItsCaseStepAndPath()
    {
        var text = File.ReadAllText(RepoPath.Resolve("tests/bdd/suites/27-kubernetes-integration.yml"));
        var variant = FirstK8sCopy().Replace(text, "${prefix}/nosuch.json${eol}", 1);
        var suite = GuardSuite.Parse("27-kubernetes-integration", variant);

        GuardRules.FixtureCopiesExist([suite], RepoPath.Exists, IsStageH6).Should().ContainSingle()
            .Which.Should().Contain("K8S-001").And.Contain("setup[1]").And.Contain("'testdata/integration/k8s/nosuch.json'");
    }

    [TestMethod]
    public void TheCommittedFixtures_CarryAttributionBesideAnyCopiedContent()
    {
        MissingAttribution(RepoPath.Resolve(IntegrationRoot)).Should().BeEmpty();
    }

    [TestMethod]
    public void CopiedContentWithoutANoticeOrLicense_IsReported_AndAnAuthoredDirectoryIsNot()
    {
        using var scratch = new TempDirFixture();
        scratch.WriteFile("authored/policy.rego", "package authored\n\nallow := true\n");
        scratch.WriteFile("sourced/SOURCE.txt", "repository: https://example.test/policies\n");
        scratch.WriteFile("sourced/policy.rego", "package sourced\n\nallow := true\n");
        scratch.WriteFile("headed/nested/policy.rego", "# SPDX-License-Identifier: Apache-2.0\npackage headed\n\nallow := true\n");

        var missing = MissingAttribution(scratch.Path);

        missing.Should().HaveCount(2)
            .And.Contain(m => m.StartsWith("sourced:", StringComparison.Ordinal))
            .And.Contain(m => m.StartsWith("headed/nested:", StringComparison.Ordinal));

        scratch.WriteFile("sourced/NOTICE", "Copied from https://example.test/policies under the Apache License 2.0.\n");
        scratch.WriteFile("headed/LICENSE", "Apache License 2.0\n");
        MissingAttribution(scratch.Path).Should().BeEmpty("a NOTICE or LICENSE in the directory or a parent fixture directory attributes it");
    }

    /// <summary>
    /// Compiles the <c>.rego</c> files of each fixture directory (a direct child of <paramref name="root"/>) together, as
    /// a case's <c>engine.build</c> does, and returns one message per directory that fails, naming its errors (file and
    /// message) and the builtins it is missing.
    /// </summary>
    private static List<string> CompileFailures(string root)
    {
        var failures = new List<string>();
        foreach (var directory in FixtureDirectories(root))
        {
            var policies = Policies(directory);
            if (policies.Count == 0)
            {
                continue;
            }

            var capture = Compile(policies);
            if (capture.Value("ok") is not true || ((List<object?>)capture.Value("missingBuiltins")!).Count > 0)
            {
                failures.Add($"{Path.GetFileName(directory)}: {Describe(capture)}");
            }
        }

        return failures;
    }

    private static OrderedMap Compile(IReadOnlyList<string> policies)
    {
        var run = FakeActionRequest.NewRun();
        run.Begin(CaseKey.From(FakeActionRequest.For("case.begin", string.Empty, run)));
        try
        {
            var step = JsonSerializer.Serialize(new { modulePaths = policies });
            return (OrderedMap)OpaNetActions.EngineBuild(FakeActionRequest.For("engine.build", step, run))!;
        }
        finally
        {
            OpaNetActions.CaseEnd(FakeActionRequest.For("case.end", string.Empty, run));
        }
    }

    /// <summary>Builds an engine from <paramref name="policies"/> and evaluates <paramref name="query"/> once, as a case's
    /// <c>engine.build</c> and <c>engine.eval</c> do, with <paramref name="inputJson"/> as the input document.</summary>
    private static OrderedMap Evaluate(IReadOnlyList<string> policies, string query, string inputJson)
    {
        var run = FakeActionRequest.NewRun();
        run.Begin(CaseKey.From(FakeActionRequest.For("case.begin", string.Empty, run)));
        try
        {
            var build = (OrderedMap)OpaNetActions.EngineBuild(
                FakeActionRequest.For("engine.build", JsonSerializer.Serialize(new { modulePaths = policies }), run))!;
            build.Value("ok").Should().Be(true, Describe(build));

            var step = $"{{\"query\": {JsonSerializer.Serialize(query)}, \"input\": {inputJson}}}";
            return (OrderedMap)OpaNetActions.EngineEval(FakeActionRequest.For("engine.eval", step, run))!;
        }
        finally
        {
            OpaNetActions.CaseEnd(FakeActionRequest.For("case.end", string.Empty, run));
        }
    }

    /// <summary>The JSON of file <paramref name="file"/> that case <paramref name="caseName"/> writes with its
    /// <c>fixture.writeFiles</c> step.</summary>
    private static string CaseInput(GuardSuite suite, string caseName, string file)
    {
        var testCase = (suite.Root.List("tests") ?? []).OfType<OrderedMap>().Single(t => t.Text("name") == caseName);
        var files = (testCase.List("steps") ?? []).OfType<OrderedMap>()
            .Where(s => s.Text("action") == "fixture.writeFiles")
            .Select(s => s.Value("files") as OrderedMap)
            .Single(f => f?.Keys.Contains(file, StringComparer.Ordinal) == true)!;

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteJson(writer, files.Value(file));
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteJson(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case long or int or double or decimal:
                writer.WriteRawValue(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!);
                break;
            case OrderedMap map:
                writer.WriteStartObject();
                foreach (var key in map.Keys)
                {
                    writer.WritePropertyName(key);
                    WriteJson(writer, map.Value(key));
                }

                writer.WriteEndObject();
                break;
            case IEnumerable<object?> items:
                writer.WriteStartArray();
                foreach (var item in items)
                {
                    WriteJson(writer, item);
                }

                writer.WriteEndArray();
                break;
            default:
                throw new InvalidOperationException($"unexpected YAML value of type {value.GetType()}");
        }
    }

    /// <summary>Runs <c>git check-attr text</c> in the checkout for <paramref name="paths"/> (repository-relative) and
    /// returns each path's value (<c>set</c>, <c>unset</c>, <c>unspecified</c> or the value given).</summary>
    private static Dictionary<string, string> TextAttributes(IReadOnlyList<string> paths)
    {
        var start = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = RepoPath.Root,
        };
        foreach (var argument in (string[])["check-attr", "-z", "text", "--", .. paths])
        {
            start.ArgumentList.Add(argument);
        }

        using var git = Process.Start(start) ?? throw new InvalidOperationException("git did not start");
        var stderr = git.StandardError.ReadToEndAsync();
        var output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        git.ExitCode.Should().Be(0, stderr.GetAwaiter().GetResult());

        // -z: <path> NUL <attribute> NUL <value> NUL, repeated.
        var fields = output.Split('\0');
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i + 2 < fields.Length; i += 3)
        {
            attributes[fields[i]] = fields[i + 2];
        }

        return attributes;
    }

    private static string Describe(OrderedMap capture)
    {
        var errors = ((List<object?>)capture.Value("errors")!).OfType<OrderedMap>()
            .Select(e => $"{(e.Value("location") as OrderedMap)?.Value("file")}: {e.Value("code")}: {e.Value("message")}");
        var missing = ((List<object?>)capture.Value("missingBuiltins")!).Select(b => $"missing builtin {b}");
        return string.Join("; ", errors.Concat(missing));
    }

    private static string[] FixtureDirectories(string root) =>
        [.. Directory.GetDirectories(root).Order(StringComparer.Ordinal)];

    private static List<string> Policies(string directory) =>
        [.. Directory.GetFiles(directory, "*.rego", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Returns one message per directory under <paramref name="root"/> that holds copied content -- a <c>SOURCE.txt</c>
    /// naming its origin, or a file carrying a license or copyright header -- without a <c>NOTICE</c> or <c>LICENSE</c>
    /// in it or in a parent directory below <paramref name="root"/> (HC-14).
    /// </summary>
    private static List<string> MissingAttribution(string root)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var missing = new List<string>();
        foreach (var directory in Directory.GetDirectories(fullRoot, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            if (!HoldsCopiedContent(directory))
            {
                continue;
            }

            var attributed = false;
            for (var current = directory; !attributed && current.Length > fullRoot.Length; current = Path.GetDirectoryName(current)!)
            {
                attributed = AttributionFiles.Any(name => File.Exists(Path.Combine(current, name)));
            }

            if (!attributed)
            {
                var relative = Path.GetRelativePath(fullRoot, directory).Replace('\\', '/');
                missing.Add($"{relative}: holds copied content but no NOTICE or LICENSE file (HC-14)");
            }
        }

        return missing;
    }

    private static bool HoldsCopiedContent(string directory) =>
        File.Exists(Path.Combine(directory, "SOURCE.txt"))
        || Directory.GetFiles(directory)
            .Where(file => !AttributionFiles.Contains(Path.GetFileName(file), StringComparer.Ordinal))
            .Any(file => LicenseHeader().IsMatch(File.ReadAllText(file)));

    private static GuardSuite Suite(string name) =>
        GuardSuite.Parse(name, File.ReadAllText(RepoPath.Resolve($"tests/bdd/suites/{name}.yml")));

    private static bool IsStageH6(LedgerCase testCase) => testCase.Tags.Stages.Contains(Stage, StringComparer.Ordinal);

    private static bool IsUnder(string path, string directory) =>
        path == directory || path.StartsWith(directory + "/", StringComparison.Ordinal);

    [GeneratedRegex(@"SPDX-License-Identifier:|Licensed under the Apache License|Copyright (\(c\)|©|\d{4})", RegexOptions.CultureInvariant)]
    private static partial Regex LicenseHeader();

    [GeneratedRegex(@"(?<prefix>from: testdata/integration/k8s)(?<eol>\r?\n)", RegexOptions.CultureInvariant)]
    private static partial Regex FirstK8sCopy();
}
