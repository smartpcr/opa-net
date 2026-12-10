// -----------------------------------------------------------------------
// <copyright file="key-material-driversSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.cli_bundle_and_key_actions_h3;

using System.Buffers.Text;
using System.Collections;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>key-material-drivers.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "CLI, Bundle and
/// Key Actions H3", Stage 4.3 Key Material Drivers). The real <c>case.begin</c>, <c>case.end</c>,
/// <c>fixture.workspace</c>, <c>fixture.keys</c>, <c>fixture.certificates</c>, <c>fixture.jwt</c> and
/// <c>fixture.patchJson</c> handlers run in-process through <see cref="AcceptanceBinding"/>, loaded from
/// <c>OpaNet.Acceptance.UnitTest</c>'s output folder, against an <c>AcceptanceRun</c> whose case workspaces are
/// <see cref="TempDirFixture"/> directories (under <c>OPANET_E2E_FS_ROOT</c> when set, else the OS temp directory). Every
/// capture is checked against the catalog's shape. Only BCL types cross the load-context boundary; the key material is
/// read back from the workspace files with <see cref="System.Security.Cryptography"/>.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class KeyMaterialDriversSteps
{
    private const string FeatureTitle = "cli_bundle_and_key_actions_h3_key_material_drivers";

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly ScenarioContext scenarioContext;
    private readonly List<IDisposable> disposables = [];
    private readonly List<string> keyFiles = [];
    private readonly List<string> certificateFiles = [];

    private object? run;
    private string? caseName;
    private bool caseOpen;
    private string? workspace;

    private object? caseEnd;

    private string? publicKeyPath;
    private string? token;
    private bool signatureValid;
    private ECDsa? publicKey;

    private object? certificates;
    private X509Certificate2? leaf;

    private string? patchValue;
    private string? patchOperations;
    private string? patched;

    public KeyMaterialDriversSteps(ScenarioContext scenarioContext) => this.scenarioContext = scenarioContext;

    [AfterScenario]
    public void Cleanup()
    {
        try
        {
            // A scenario that stops before its own case.end still ends the case, so the run deletes the workspace.
            if (this.caseOpen)
            {
                this.caseEnd = this.EndCase();

                // Check the deletion before the DeleteDirectory safety net can hide leftovers; a scenario that has
                // already failed keeps its own error.
                if (this.scenarioContext.TestError is null)
                {
                    this.AssertCaseEndCleanedUp();
                }
            }
        }
        finally
        {
            foreach (var disposable in Enumerable.Reverse(this.disposables))
            {
                disposable.Dispose();
            }

            this.disposables.Clear();
        }
    }

    // ---------------- Shared Given ----------------

    [Given(@"^a case begun with a fixture\.workspace$")]
    public void GivenACaseWithAWorkspace()
    {
        this.BeginCase("key-material");
        this.workspace = this.NewWorkspace();
    }

    [Given(@"^a case begun without a workspace$")]
    public void GivenACaseWithoutAWorkspace() => this.BeginCase("patch-json");

    // ---------------- Scenario: Keys live only in the case workspace ----------------

    [Given(@"^fixture\.keys of an ""(rsa)"" (\d+) pair with keyId ""([^""]+)""$")]
    public void GivenRsaKeys(string kind, int bits, string keyId)
    {
        var keys = this.Step("fixture.keys", $"kind: {kind}\nbits: {bits}\nkeyId: {AcceptanceBinding.Quote(keyId)}");
        this.RecordKeyFiles(keys, kind, keyId);

        using var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(Text(keys, "publicKeyPath")));
        rsa.KeySize.Should().Be(bits);
    }

    [Given(@"^the private and public PEM files of ""([^""]+)"" exist in the workspace$")]
    public void GivenThePemFilesExist(string keyId)
    {
        var keysFolder = Path.Combine(this.workspace!, "keys");
        var pem = this.keyFiles.Where(f => Path.GetFileName(f).StartsWith(keyId + ".", StringComparison.Ordinal) && f.EndsWith(".pem", StringComparison.Ordinal)).ToList();
        pem.Should().HaveCount(2, "fixture.keys writes a private and a public PEM file");
        File.ReadAllText(pem.Single(p => p.EndsWith(".key.pem", StringComparison.Ordinal))).Should().StartWith("-----BEGIN PRIVATE KEY-----");
        File.ReadAllText(pem.Single(p => p.EndsWith(".pub.pem", StringComparison.Ordinal))).Should().StartWith("-----BEGIN PUBLIC KEY-----");
        Directory.GetFiles(keysFolder).Should().BeEquivalentTo(this.keyFiles, "the PEM and JWK files are the only key material, all in the workspace");
    }

    [When(@"^case\.end runs$")]
    public void WhenCaseEndRuns() => this.caseEnd = this.EndCase();

    [Then(@"^case\.end reports no leaked resources$")]
    public void ThenNoLeaks()
    {
        Strings(AcceptanceBinding.Call(this.caseEnd!, "Value", "leaks")).Should().BeEmpty();
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Count.Should().Be(0, "the case has ended");
    }

    [Then(@"^the workspace and every PEM and JWK file of ""([^""]+)"" no longer exist$")]
    public void ThenTheKeyMaterialIsGone(string keyId)
    {
        this.keyFiles.Should().NotBeEmpty().And.OnlyContain(f => Path.GetFileName(f).StartsWith(keyId + ".", StringComparison.Ordinal));
        foreach (var file in this.keyFiles)
        {
            File.Exists(file).Should().BeFalse("{0} goes with the workspace (HC-11)", file);
        }

        Directory.Exists(this.workspace).Should().BeFalse("case.end deletes the case workspace and its key material (HC-11)");
    }

    [Then(@"^the workspace and every certificate and key PEM file no longer exist$")]
    public void ThenTheCertificateMaterialIsGone()
    {
        this.certificateFiles.Should().HaveCount(5, "the CA certificate and key, and the leaf certificate, key and chain");
        foreach (var file in this.certificateFiles)
        {
            File.Exists(file).Should().BeFalse("{0} goes with the workspace (HC-11)", file);
        }

        Directory.Exists(this.workspace).Should().BeFalse("case.end deletes the case workspace and its certificates (HC-11)");
    }

    // ---------------- Scenario: JWT verifies with the generated key ----------------

    [Given(@"^fixture\.keys of an ""(ecdsa-p256)"" key with keyId ""([^""]+)""$")]
    public void GivenEcdsaKey(string kind, string keyId)
    {
        var keys = this.Step("fixture.keys", $"kind: {kind}\nkeyId: {AcceptanceBinding.Quote(keyId)}");
        this.RecordKeyFiles(keys, kind, keyId);
        this.publicKeyPath = Text(keys, "publicKeyPath");
    }

    [Given(@"^fixture\.jwt ""([^""]+)"" with claim ""([^""]+)"" = ""([^""]*)"" signed by ""([^""]+)"" at clock ""([^""]+)""$")]
    public void GivenAJwt(string alg, string claim, string value, string keyId, string clock)
    {
        var privateKey = this.keyFiles.Single(f => Path.GetFileName(f).StartsWith(keyId + ".", StringComparison.Ordinal) && f.EndsWith(".key.pem", StringComparison.Ordinal));
        var yaml = $"services: {{ clock: {AcceptanceBinding.Quote(clock)} }}\nalg: {alg}\n" +
            $"claims: {{ {AcceptanceBinding.Quote(claim)}: {AcceptanceBinding.Quote(value)} }}\nkey: {AcceptanceBinding.Quote(privateKey)}";
        this.token = Text(this.Step("fixture.jwt", yaml), "token");
        this.token.Split('.').Should().HaveCount(3);
        Decode(this.token.Split('.')[0])["alg"]!.GetValue<string>().Should().Be(alg);
    }

    [When(@"^the token is verified with the public key read back from the workspace PEM file$")]
    public void WhenTheTokenIsVerified()
    {
        this.publicKey = ECDsa.Create();
        this.disposables.Add(this.publicKey);
        this.publicKey.ImportFromPem(File.ReadAllText(this.publicKeyPath!));
        this.signatureValid = this.Verify(this.token!);
    }

    [Then(@"^the signature is valid$")]
    public void ThenTheSignatureIsValid() => this.signatureValid.Should().BeTrue("the token is signed by the workspace key pair");

    [Then(@"^the claim ""([^""]+)"" is ""([^""]*)"" and ""iat"" equals (\d+)$")]
    public void ThenTheClaims(string claim, string value, long iat)
    {
        var claims = Decode(this.token!.Split('.')[1]);
        claims[claim]!.GetValue<string>().Should().Be(value);
        claims["iat"]!.GetValue<long>().Should().Be(iat, "iat comes from services.clock, not the real clock (HC-8)");
    }

    [Then(@"^the token with one signature bit flipped does not verify$")]
    public void ThenATamperedTokenDoesNotVerify()
    {
        var parts = this.token!.Split('.');
        var signature = Base64Url.DecodeFromChars(parts[2]);
        signature[0] ^= 1;
        this.Verify($"{parts[0]}.{parts[1]}.{Base64Url.EncodeToString(signature)}").Should().BeFalse();
    }

    // ---------------- Scenario: Certificate validity follows the injected clock ----------------

    [Given(@"^fixture\.certificates with a 1-day leaf ""([^""]+)"" at services\.clock ""([^""]+)""$")]
    public void GivenALeafCertificate(string name, string clock)
    {
        this.certificates = this.Step(
            "fixture.certificates",
            $"services: {{ clock: {AcceptanceBinding.Quote(clock)} }}\ncertificates: [{{ name: {AcceptanceBinding.Quote(name)}, usage: server, notAfter: 1d }}]");
        this.RecordCertificateFile(Text(this.certificates, "caPath"));
        this.RecordCertificateFile(Text(this.certificates, "caKeyPath"));
        var entry = this.Entry(name);
        foreach (var key in new[] { "certPath", "keyPath", "chainPath" })
        {
            this.RecordCertificateFile(Text(entry, key));
        }
    }

    [When(@"^the leaf PEM file is loaded from the workspace$")]
    public void WhenTheLeafIsLoaded()
    {
        var path = Text(this.Entry("leaf"), "certPath");
        path.Should().Be(Path.Combine(this.workspace!, "certs", "leaf.crt.pem"));
        this.leaf = X509Certificate2.CreateFromPem(File.ReadAllText(path));
        this.disposables.Add(this.leaf);
    }

    [Then(@"^the leaf NotBefore is ""([^""]+)"" and NotAfter is ""([^""]+)""$")]
    public void ThenTheLeafValidity(string notBefore, string notAfter)
    {
        this.leaf!.NotBefore.ToUniversalTime().Should().Be(Instant(notBefore), "NotBefore is services.clock (HC-8)");
        this.leaf.NotAfter.ToUniversalTime().Should().Be(Instant(notAfter), "a 1-day leaf ends one day after services.clock");
        this.leaf.Subject.Should().Be("CN=leaf");
        var entry = this.Entry("leaf");
        Text(entry, "notBefore").Should().Be(notBefore);
        Text(entry, "notAfter").Should().Be(notAfter);
    }

    [Then(@"^the leaf chains to the generated root CA at ""([^""]+)"" but not at ""([^""]+)""$")]
    public void ThenTheLeafChains(string inside, string outside)
    {
        using var ca = X509Certificate2.CreateFromPem(File.ReadAllText(Text(this.certificates!, "caPath")));
        ca.Subject.Should().Be("CN=OpaNet Acceptance Test CA");
        Chain(ca, this.leaf!, Instant(inside)).Should().BeTrue("the leaf is valid at {0}", inside);
        Chain(ca, this.leaf!, Instant(outside)).Should().BeFalse("the 1-day leaf has expired at {0}", outside);
    }

    // ---------------- Scenario: JSON patch applies in order ----------------

    [Given(@"^the JSON value (.+)$")]
    public void GivenTheJsonValue(string json)
    {
        JsonNode.Parse(json).Should().NotBeNull();
        this.patchValue = json;
    }

    [Given(@"^the patch operations$")]
    public void GivenThePatchOperations(DataTable table)
    {
        var operations = new List<string>();
        foreach (var row in table.Rows)
        {
            var operation = new StringBuilder($"{{ op: {row["op"]}, path: {AcceptanceBinding.Quote(row["path"])}");
            if (row["value"].Length > 0)
            {
                operation.Append(", value: ").Append(row["value"]);
            }

            operations.Add(operation.Append(" }").ToString());
        }

        this.patchOperations = "[" + string.Join(", ", operations) + "]";
    }

    [When(@"^fixture\.patchJson runs$")]
    public void WhenPatchJsonRuns()
    {
        var capture = this.Step("fixture.patchJson", $"value: {this.patchValue}\npatch: {this.patchOperations}");
        this.patched = (string)AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.JsonText", "Write", AcceptanceBinding.Call(capture, "Value", "value"), "value")!;
    }

    [Then(@"^the result is (.+)$")]
    public void ThenTheResultIs(string expected) => this.patched.Should().Be(expected, "the operations apply in order");

    [Then(@"^a ""([^""]+)"" operation at ""([^""]+)"" with value (\S+) fails the step naming ""([^""]+)""$")]
    public void ThenAFailingOperationFailsTheStep(string op, string path, string value, string named)
    {
        var yaml = $"value: {this.patchValue}\npatch: [{{ op: {op}, path: {AcceptanceBinding.Quote(path)}, value: {value} }}]";
        var act = () => AcceptanceBinding.Handler("fixture.patchJson", AcceptanceBinding.FakeRequest("fixture.patchJson", yaml, this.run!, this.caseName!));
        var failure = act.Should().Throw<Exception>().Which;
        AcceptanceBinding.IsActionException(failure).Should().BeTrue("a failing operation fails the step, it does not crash: {0}", failure);
        AcceptanceBinding.Get(failure, "Reason").Should().Be(AcceptanceBinding.FailedReason, "the failure is ActionException.Failed");
        failure.Message.Should().Contain(named).And.Contain($"{op} {path}").And.Contain("test failed");
    }

    // ---------------- Helpers ----------------

    private static string Text(object capture, string key) =>
        AcceptanceBinding.Call(capture, "Text", key) as string ?? throw new InvalidOperationException($"The capture has no text '{key}'.");

    private static List<string> Strings(object? value) => value is IEnumerable items ? items.Cast<object?>().Select(i => i?.ToString() ?? string.Empty).ToList() : [];

    private static JsonObject Decode(string segment) => JsonNode.Parse(Base64Url.DecodeFromChars(segment))!.AsObject();

    private static DateTime Instant(string text) =>
        DateTimeOffset.ParseExact(text, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).UtcDateTime;

    // Builds the chain to the generated root only, at the given time; no revocation check, no system store.
    private static bool Chain(X509Certificate2 root, X509Certificate2 leaf, DateTime at)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(root);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationTime = at;
        chain.ChainPolicy.VerificationTimeIgnored = false;
        return chain.Build(leaf);
    }

    private bool Verify(string jwt)
    {
        var parts = jwt.Split('.');
        return this.publicKey!.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), Base64Url.DecodeFromChars(parts[2]), HashAlgorithmName.SHA256);
    }

    private object Entry(string name) =>
        AcceptanceBinding.Call(AcceptanceBinding.Call(this.certificates!, "Value", "certs")!, "Value", name)
        ?? throw new InvalidOperationException($"fixture.certificates captured no entry '{name}'.");

    private void RecordKeyFiles(object keys, string kind, string keyId)
    {
        Text(keys, "keyId").Should().Be(keyId);
        Text(keys, "secret").Should().BeEmpty("only hmac captures a secret");
        var folder = Path.Combine(this.workspace!, "keys");
        Text(keys, "privateKeyPath").Should().Be(Path.Combine(folder, $"{keyId}.{kind}.key.pem"));
        Text(keys, "publicKeyPath").Should().Be(Path.Combine(folder, $"{keyId}.{kind}.pub.pem"));
        foreach (var suffix in new[] { "key.pem", "pub.pem", "jwk.json", "pub.jwk.json" })
        {
            var file = Path.Combine(folder, $"{keyId}.{kind}.{suffix}");
            this.AssertInWorkspace(file);
            File.Exists(file).Should().BeTrue("fixture.keys writes {0}", file);
            this.keyFiles.Add(file);
        }

        JsonNode.Parse(File.ReadAllText(Path.Combine(folder, $"{keyId}.{kind}.jwk.json")))!["d"].Should().NotBeNull("the private JWK holds d");
        JsonNode.Parse(File.ReadAllText(Path.Combine(folder, $"{keyId}.{kind}.pub.jwk.json")))!["d"].Should().BeNull("the public JWK holds no d");
    }

    private void RecordCertificateFile(string path)
    {
        this.AssertInWorkspace(path);
        File.Exists(path).Should().BeTrue("fixture.certificates writes {0}", path);
        this.certificateFiles.Add(path);
    }

    /// <summary>The checks a scenario's own case.end steps make, for a case that only <see cref="Cleanup"/> ends.</summary>
    private void AssertCaseEndCleanedUp()
    {
        Strings(AcceptanceBinding.Call(this.caseEnd!, "Value", "leaks")).Should().BeEmpty("case.end reports no leaked resources");
        foreach (var file in this.keyFiles.Concat(this.certificateFiles))
        {
            File.Exists(file).Should().BeFalse("{0} goes with the workspace (HC-11)", file);
        }

        if (this.workspace is not null)
        {
            Directory.Exists(this.workspace).Should().BeFalse("case.end deletes the case workspace (HC-11)");
        }
    }

    private void AssertInWorkspace(string path)
    {
        Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(this.workspace!) + Path.DirectorySeparatorChar, PathComparison)
            .Should().BeTrue("{0} lies inside the case workspace {1} (HC-11)", path, this.workspace);
    }

    /// <summary>Starts a run whose case workspaces follow OPANET_E2E_FS_ROOT; fake cases never reach the acceptance journal.</summary>
    private void BeginCase(string name)
    {
        var variable = AcceptanceBinding.FsRootVariable;
        var value = Environment.GetEnvironmentVariable(variable);
        this.run = AcceptanceBinding.StartRun(n => n == variable ? value : null);
        AcceptanceBinding.Get(this.run, "Journal").Should().BeNull("the scenario's fake cases are not acceptance cases");

        this.caseName = name;
        var begun = AcceptanceBinding.Handler("case.begin", AcceptanceBinding.FakeRequest("case.begin", string.Empty, this.run, name))!;
        AcceptanceBinding.Call(begun, "Value", "case").Should().Be($"fake/{name}");
        this.caseOpen = true;
    }

    private object EndCase()
    {
        this.caseOpen = false;
        return AcceptanceBinding.Handler("case.end", AcceptanceBinding.FakeRequest("case.end", string.Empty, this.run!, this.caseName!))!;
    }

    /// <summary>Runs <paramref name="action"/> through the real handler and checks its capture against the catalog.</summary>
    private object Step(string action, string yaml)
    {
        var capture = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, yaml, this.run!, this.caseName!))!;
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", action, capture);
        return capture;
    }

    private string NewWorkspace()
    {
        var path = Text(this.Step("fixture.workspace", string.Empty), "path");
        Directory.Exists(path).Should().BeTrue();
        var root = AcceptanceBinding.Get(this.run!, "FsRoot") as string ?? Path.Combine(Path.GetTempPath(), TempDirFixture.RootDirectoryName);
        path.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar, PathComparison)
            .Should().BeTrue("{0} is a TempDirFixture under {1}", path, root);

        // Safety net only: if case.end never runs, the scenario still removes the directory.
        this.disposables.Add(new AcceptanceBinding.DeleteDirectory(path));
        return path;
    }
}
