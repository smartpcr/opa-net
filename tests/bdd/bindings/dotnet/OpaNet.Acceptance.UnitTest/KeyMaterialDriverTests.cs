// -----------------------------------------------------------------------
// <copyright file="KeyMaterialDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 4.3: <see cref="KeyMaterialDriver"/> through the <c>fixture.keys</c>, <c>fixture.certificates</c>,
/// <c>fixture.jwt</c> and <c>fixture.patchJson</c> handlers - parameters, error results, the catalog's capture shape
/// on every call, the injected clock, and deletion of the key material through <c>case.end</c>.
/// </summary>
[TestClass]
public sealed class KeyMaterialDriverTests
{
    private static readonly Dictionary<string, Func<ActionRequest, object?>> Handlers = new(StringComparer.Ordinal)
    {
        ["case.begin"] = OpaNetActions.CaseBegin,
        ["case.end"] = OpaNetActions.CaseEnd,
        ["fixture.workspace"] = OpaNetActions.FixtureWorkspace,
        ["fixture.writeFiles"] = OpaNetActions.FixtureWriteFiles,
        ["fixture.keys"] = OpaNetActions.FixtureKeys,
        ["fixture.certificates"] = OpaNetActions.FixtureCertificates,
        ["fixture.jwt"] = OpaNetActions.FixtureJwt,
        ["fixture.patchJson"] = OpaNetActions.FixturePatchJson,
    };

    private TempDirFixture root = null!;
    private AcceptanceRun run = null!;
    private string workspace = string.Empty;

    [TestInitialize]
    public void Initialize()
    {
        this.root = new TempDirFixture();
        this.run = new AcceptanceRun(AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "packages"), this.root.Path);
    }

    [TestCleanup]
    public void Cleanup() => this.root.Dispose();

    [TestMethod]
    public void Keys_Rsa2048_LiveOnlyInTheWorkspace_AndCaseEndDeletesThem()
    {
        this.Step("case.begin");
        var workspace = this.Step("fixture.workspace").Text("path")!;
        var keys = this.Step("fixture.keys", "kind: rsa\nkeyId: signer");

        keys.Text("keyId").Should().Be("signer");
        keys.Text("secret").Should().BeEmpty();
        var privatePath = keys.Text("privateKeyPath")!;
        var publicPath = keys.Text("publicKeyPath")!;
        privatePath.Should().Be(Path.Combine(workspace, "keys", "signer.rsa.key.pem"));
        publicPath.Should().Be(Path.Combine(workspace, "keys", "signer.rsa.pub.pem"));
        File.ReadAllText(privatePath).Should().StartWith("-----BEGIN PRIVATE KEY-----");
        using (var rsa = RSA.Create())
        {
            rsa.ImportFromPem(File.ReadAllText(publicPath));
            rsa.KeySize.Should().Be(2048);
        }

        var jwk = JsonNode.Parse(File.ReadAllText(Path.Combine(workspace, "keys", "signer.rsa.jwk.json")))!;
        jwk["kty"]!.GetValue<string>().Should().Be("RSA");
        jwk["kid"]!.GetValue<string>().Should().Be("signer");
        jwk["d"].Should().NotBeNull();
        JsonNode.Parse(File.ReadAllText(Path.Combine(workspace, "keys", "signer.rsa.pub.jwk.json")))!["d"].Should().BeNull();
        Directory.GetFiles(Path.Combine(workspace, "keys")).Should().HaveCount(4);

        this.Step("case.end");

        File.Exists(privatePath).Should().BeFalse();
        Directory.Exists(workspace).Should().BeFalse("the key material goes with the workspace (HC-11)");
    }

    [TestMethod]
    public void Keys_EcdsaAndHmac_HaveTheirShape()
    {
        this.Begin();
        var ec = this.Step("fixture.keys", "kind: ecdsa-p384");
        ec.Text("keyId").Should().Be("default", "the catalog default");
        using (var key = ECDsa.Create())
        {
            key.ImportFromPem(File.ReadAllText(ec.Text("privateKeyPath")!));
            key.KeySize.Should().Be(384);
        }

        var hmac = this.Step("fixture.keys", "kind: hmac\nkeyId: shared");
        var secret = hmac.Text("secret")!;
        secret.Should().MatchRegex("^[0-9a-f]{64}$");
        hmac.Text("privateKeyPath").Should().BeEmpty();
        hmac.Text("publicKeyPath").Should().BeEmpty();
        var jwk = JsonNode.Parse(File.ReadAllText(Path.Combine(this.workspace, "keys", "shared.hmac.jwk.json")))!;
        jwk["kty"]!.GetValue<string>().Should().Be("oct");
        Base64Url.DecodeFromChars(jwk["k"]!.GetValue<string>()).Should().Equal(Encoding.UTF8.GetBytes(secret));
        this.Step("fixture.keys", "kind: hmac\nkeyId: other").Text("secret").Should().NotBe(secret);
    }

    [TestMethod]
    public void Keys_TheDefaultKeyId_ServesEveryKindInOneWorkspace()
    {
        // SEC-018's sequence: hmac, rsa and ecdsa-p256 all under keyId default in one workspace.
        this.Begin();
        this.Step("fixture.keys", "kind: hmac").Text("secret").Should().NotBeEmpty();
        var rsa = this.Step("fixture.keys", "kind: rsa").Text("privateKeyPath")!;
        var ec = this.Step("fixture.keys", "kind: ecdsa-p256").Text("privateKeyPath")!;
        rsa.Should().NotBe(ec);
        File.ReadAllText(rsa).Should().NotBe(File.ReadAllText(ec));
        Directory.GetFiles(Path.Combine(this.workspace, "keys")).Should().HaveCount(9);
    }

    [TestMethod]
    public void Keys_BadParameters_FailTheStep()
    {
        this.Step("case.begin");
        this.Failing("fixture.keys", "kind: rsa").Message.Should().Contain("no fixture.workspace");
        this.workspace = this.Step("fixture.workspace").Text("path")!;
        this.Failing("fixture.keys", "kind: hmac\nbits: 2048").Message.Should().Contain("'bits' applies to kind rsa only");
        this.Failing("fixture.keys", "kind: rsa\nbits: 1000").Message.Should().Contain("multiple of 256 from 1024 to 16384");
        this.Failing("fixture.keys", "kind: ed25519").Message.Should().Contain("no Ed25519");
        this.Failing("fixture.keys", "kind: dsa").Message.Should().Contain("expected one of");
        this.Failing("fixture.keys", "kind: rsa\nkeyId: ../up").Message.Should().Contain("keyId");
        this.Failing("fixture.keys", "kind: rsa\nkeyId: '..'").Message.Should().Contain("keyId");
        this.Step("fixture.keys", "kind: ecdsa-p256\nkeyId: once");
        this.Failing("fixture.keys", "kind: ecdsa-p256\nkeyId: once").Message.Should().Contain("never overwritten");
        Directory.GetFiles(Path.Combine(this.workspace, "keys")).Should().HaveCount(4, "a failed step writes nothing over the first");
    }

    [TestMethod]
    public void Jwt_Es256_VerifiesWithTheWorkspacePublicKey()
    {
        this.Begin();
        var keys = this.Step("fixture.keys", "kind: ecdsa-p256\nkeyId: es");
        var token = this.Clocked("2024-01-01T00:00:00Z", "fixture.jwt", $"alg: ES256\nclaims: {{ sub: alice }}\nkey: '{keys.Text("privateKeyPath")}'")
            .Text("token")!;

        var parts = token.Split('.');
        parts.Should().HaveCount(3);
        var header = Decode(parts[0]);
        header["alg"]!.GetValue<string>().Should().Be("ES256");
        header["typ"]!.GetValue<string>().Should().Be("JWT");
        var claims = Decode(parts[1]);
        claims["sub"]!.GetValue<string>().Should().Be("alice");
        claims["iat"]!.GetValue<long>().Should().Be(1704067200);

        var data = Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}");
        var signature = Base64Url.DecodeFromChars(parts[2]);
        using var publicKey = ECDsa.Create();
        publicKey.ImportFromPem(File.ReadAllText(keys.Text("publicKeyPath")!));
        publicKey.VerifyData(data, signature, HashAlgorithmName.SHA256).Should().BeTrue();

        var jwk = JsonNode.Parse(File.ReadAllText(Path.Combine(this.workspace, "keys", "es.ecdsa-p256.pub.jwk.json")))!;
        jwk["crv"]!.GetValue<string>().Should().Be("P-256");
        using var fromJwk = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = Base64Url.DecodeFromChars(jwk["x"]!.GetValue<string>()), Y = Base64Url.DecodeFromChars(jwk["y"]!.GetValue<string>()) },
        });
        fromJwk.VerifyData(data, signature, HashAlgorithmName.SHA256).Should().BeTrue();
        signature[0] ^= 1;
        publicKey.VerifyData(data, signature, HashAlgorithmName.SHA256).Should().BeFalse();
    }

    [TestMethod]
    public void Jwt_HmacRsaAndNone_SignAsTheirAlgorithmSays()
    {
        this.Begin();
        var secret = this.Step("fixture.keys", "kind: hmac").Text("secret")!;
        var hs = this.Step("fixture.jwt", $"alg: HS384\nclaims: {{ iat: 5, scope: [a, b] }}\nheader: {{ kid: k1, typ: at+jwt }}\nkey: '{secret}'").Text("token")!.Split('.');
        var hsHeader = Decode(hs[0]);
        hsHeader.Select(p => p.Key).Should().Equal("alg", "typ", "kid");
        hsHeader["typ"]!.GetValue<string>().Should().Be("at+jwt", "header members override the defaults");
        Decode(hs[1]).ToJsonString().Should().Be("{\"iat\":5,\"scope\":[\"a\",\"b\"]}", "an explicit iat wins over the clock");
        Base64Url.DecodeFromChars(hs[2]).Should().Equal(HMACSHA384.HashData(Encoding.UTF8.GetBytes(secret), Encoding.ASCII.GetBytes($"{hs[0]}.{hs[1]}")));

        var rsa = this.Step("fixture.keys", "kind: rsa\nkeyId: r");
        using var publicKey = RSA.Create();
        publicKey.ImportFromPem(File.ReadAllText(rsa.Text("publicKeyPath")!));
        foreach (var (alg, padding) in new[] { ("RS256", RSASignaturePadding.Pkcs1), ("PS512", RSASignaturePadding.Pss) })
        {
            // A key path relative to the workspace resolves like any fixture path.
            var parts = this.Step("fixture.jwt", $"alg: {alg}\nclaims: {{ sub: bob, iat: null }}\nkey: keys/r.rsa.key.pem").Text("token")!.Split('.');
            Decode(parts[1]).ToJsonString().Should().Be("{\"sub\":\"bob\"}", "iat: null omits the claim");
            var hash = alg.EndsWith("256", StringComparison.Ordinal) ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA512;
            publicKey.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), Base64Url.DecodeFromChars(parts[2]), hash, padding).Should().BeTrue(alg);
        }

        var none = this.Clocked("2024-01-01T00:00:00Z", "fixture.jwt", "alg: none\nclaims: { sub: anon }").Text("token")!;
        none.Should().EndWith(".");
        Decode(none.Split('.')[1])["iat"]!.GetValue<long>().Should().Be(1704067200);
    }

    [TestMethod]
    public void Jwt_BadParameters_FailTheStep()
    {
        this.Begin();
        var ec = this.Step("fixture.keys", "kind: ecdsa-p256\nkeyId: ec").Text("privateKeyPath");
        var rsa = this.Step("fixture.keys", "kind: rsa\nkeyId: rs").Text("privateKeyPath");
        this.Failing("fixture.jwt", "alg: HS256\nclaims: {}").Message.Should().Contain("alg HS256 requires 'key'");
        this.Failing("fixture.jwt", "alg: none\nclaims: {}\nkey: x").Message.Should().Contain("alg none takes no 'key'");
        this.Failing("fixture.jwt", "alg: EdDSA\nclaims: {}\nkey: x").Message.Should().Contain("no Ed25519");
        this.Failing("fixture.jwt", $"alg: ES384\nclaims: {{}}\nkey: '{ec}'").Message.Should().Contain("needs a P-384 key");
        this.Failing("fixture.jwt", $"alg: RS256\nclaims: {{}}\nkey: '{ec}'").Message.Should().Contain("not a usable RSA private key PEM");
        this.Failing("fixture.jwt", $"alg: ES256\nclaims: {{}}\nkey: '{rsa}'").Message.Should().Contain("not a usable ECDSA private key PEM");
        this.Failing("fixture.jwt", "alg: RS256\nclaims: {}\nkey: keys/absent.pem").Message.Should().Contain("does not exist");
        this.Failing("fixture.jwt", "alg: HS256\nkey: s").Message.Should().Contain("missing required parameter(s) 'claims'");
    }

    [TestMethod]
    public void Certificates_OneDayLeaf_FollowsTheInjectedClock()
    {
        this.Begin();
        var result = this.Clocked("2030-06-01T00:00:00Z", "fixture.certificates", "certificates: [{ name: leaf, sans: [localhost, 127.0.0.1], usage: server, notAfter: 1d }]");
        var entry = (OrderedMap)((OrderedMap)result.Value("certs")!).Value("leaf")!;
        entry.Text("certPath").Should().Be(Path.Combine(this.workspace, "certs", "leaf.crt.pem"));

        using var leaf = X509Certificate2.CreateFromPem(File.ReadAllText(entry.Text("certPath")!));
        leaf.NotBefore.ToUniversalTime().Should().Be(new DateTime(2030, 6, 1, 0, 0, 0, DateTimeKind.Utc));
        leaf.NotAfter.ToUniversalTime().Should().Be(new DateTime(2030, 6, 2, 0, 0, 0, DateTimeKind.Utc));
        leaf.Subject.Should().Be("CN=leaf");
        leaf.SerialNumber.Should().Be(entry.Text("serial"));
        leaf.Thumbprint.Should().Be(entry.Text("thumbprint"));
        entry.Text("notBefore").Should().Be("2030-06-01T00:00:00Z");
        entry.Text("notAfter").Should().Be("2030-06-02T00:00:00Z");
        leaf.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single().EnumerateDnsNames().Should().Equal("localhost");
        leaf.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single().EnumerateIPAddresses().Select(a => a.ToString()).Should().Equal("127.0.0.1");
        leaf.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single().EnhancedKeyUsages[0].Value.Should().Be("1.3.6.1.5.5.7.3.1");
        using (var key = ECDsa.Create())
        {
            key.ImportFromPem(File.ReadAllText(entry.Text("keyPath")!));
            leaf.GetECDsaPublicKey()!.ExportSubjectPublicKeyInfo().Should().Equal(key.ExportSubjectPublicKeyInfo());
        }

        using var ca = X509Certificate2.CreateFromPem(File.ReadAllText(result.Text("caPath")!));
        ca.Subject.Should().Be(KeyMaterialDriver.RootSubject);
        result.Text("caKeyPath").Should().Be(Path.Combine(this.workspace, "certs", "ca.key.pem"));
        Chain(ca, leaf, new DateTime(2030, 6, 1, 12, 0, 0, DateTimeKind.Utc)).Should().Be(2);
        var expired = () => Chain(ca, leaf, new DateTime(2030, 6, 3, 0, 0, 0, DateTimeKind.Utc));
        expired.Should().Throw<CryptographicException>("the leaf is valid for one day from the clock");
    }

    [TestMethod]
    public void Certificates_IntermediateSelfSignedAndExplicitDates()
    {
        this.Begin();
        var certs = (OrderedMap)this.Clocked("2030-06-01T00:00:00Z", "fixture.certificates", """
            certificates:
              - { name: inter, ca: true, notBefore: '-1d', notAfter: '+30d' }
              - { name: client, issuer: inter, usage: client, notBefore: '2030-05-01', notAfter: '2030-07-01T12:00:00Z' }
              - { name: self, selfSigned: true, subject: 'CN=self, O=Test' }
            """).Value("certs")!;
        var client = (OrderedMap)certs.Value("client")!;
        client.Text("notBefore").Should().Be("2030-05-01T00:00:00Z");
        client.Text("notAfter").Should().Be("2030-07-01T12:00:00Z");
        ((OrderedMap)certs.Value("inter")!).Text("notBefore").Should().Be("2030-05-31T00:00:00Z");

        var chain = new X509Certificate2Collection();
        chain.ImportFromPemFile(client.Text("chainPath")!);
        chain.Select(c => c.Subject).Should().Equal("CN=client", "CN=inter");
        using var ca = X509Certificate2.CreateFromPem(File.ReadAllText(Path.Combine(this.workspace, "certs", "ca.crt.pem")));
        Chain(ca, chain[0], new DateTime(2030, 6, 15, 0, 0, 0, DateTimeKind.Utc), chain[1]).Should().Be(3);
        ca.NotBefore.ToUniversalTime().Should().BeOnOrBefore(new DateTime(2030, 5, 1, 0, 0, 0, DateTimeKind.Utc), "the root spans every entry");
        ca.NotAfter.ToUniversalTime().Should().BeOnOrAfter(new DateTime(2030, 7, 1, 0, 0, 0, DateTimeKind.Utc));

        using var self = X509Certificate2.CreateFromPem(File.ReadAllText(((OrderedMap)certs.Value("self")!).Text("certPath")!));
        self.Issuer.Should().Be(self.Subject).And.Be("CN=self, O=Test");
        File.ReadAllText(((OrderedMap)certs.Value("self")!).Text("chainPath")!).Should().Be(File.ReadAllText(((OrderedMap)certs.Value("self")!).Text("certPath")!));
    }

    [TestMethod]
    public void Certificates_BadEntries_FailTheStep()
    {
        this.Begin();
        this.Failing("fixture.certificates", "certificates: []").Message.Should().Contain("lists no certificate");
        this.Failing("fixture.certificates", "certificates: [leaf]").Message.Should().Contain("certificates[0] must be an object");
        this.Failing("fixture.certificates", "certificates: [{ name: a, keyUsage: x }]").Message.Should().Contain("unknown key(s) 'keyUsage'");
        this.Failing("fixture.certificates", "certificates: [{ subject: 'CN=a' }]").Message.Should().Contain("certificates[0].name is required");
        this.Failing("fixture.certificates", "certificates: [{ name: ca }]").Message.Should().Contain("reserved for the root CA");
        this.Failing("fixture.certificates", "certificates: [{ name: a }, { name: a }]").Message.Should().Contain("used twice");
        this.Failing("fixture.certificates", "certificates: [{ name: a }, { name: b, issuer: a }]").Message.Should().Contain("no earlier entry with ca: true");
        this.Failing("fixture.certificates", "certificates: [{ name: a, ca: true }, { name: b, issuer: a, selfSigned: true }]").Message.Should().Contain("has no issuer");
        this.Failing("fixture.certificates", "certificates: [{ name: a, usage: code }]").Message.Should().Contain("must be server or client");
        this.Failing("fixture.certificates", "certificates: [{ name: a, notBefore: 2d, notAfter: 1d }]").Message.Should().Contain("is not after notBefore");
        this.Failing("fixture.certificates", "certificates: [{ name: a, notAfter: soon }]").Message.Should().Contain("neither an RFC 3339");

        // HC-8: a free-form parse would complete these from the real calendar or assume an offset.
        foreach (var partial in new[] { "'12:00'", "'June 3'", "'1/2/2030'", "'Jan 2 2030'", "'2030-01-02T03:04:05'" })
        {
            this.Failing("fixture.certificates", $"certificates: [{{ name: a, notAfter: {partial} }}]").Message.Should().Contain("neither an RFC 3339", partial);
        }
        this.Failing("fixture.certificates", "certificates: [{ name: a, sans: [1] }]").Message.Should().Contain("sans[0] must be a string");
        this.Failing("fixture.certificates", "certificates: [{ name: a, selfSigned: 'yes' }]").Message.Should().Contain("expected boolean");
        Directory.Exists(Path.Combine(this.workspace, "certs")).Should().BeFalse("entries are checked before anything is written");
    }

    [TestMethod]
    public void Services_GiveOnlyTheClock_AndItDefaultsToTheDefaultInstant()
    {
        this.Begin();
        var plain = (OrderedMap)((OrderedMap)this.Step("fixture.certificates", "certificates: [{ name: plain }]").Value("certs")!).Value("plain")!;
        plain.Text("notBefore").Should().Be("2026-01-01T00:00:00Z", "without services the clock is ServiceSeams.DefaultInstant");
        plain.Text("notAfter").Should().Be("2026-01-02T00:00:00Z");
        Decode(this.Step("fixture.jwt", "alg: none\nclaims: {}").Text("token")!.Split('.')[1])["iat"]!.GetValue<long>()
            .Should().Be(ServiceSeams.DefaultInstant.ToUnixTimeSeconds());

        const string Jwt = "alg: none\nclaims: {}";
        this.Failing("fixture.jwt", $"services: {{ seed: 1 }}\n{Jwt}").Message.Should().Contain("fixture.jwt.services.seed: not used by fixture.jwt");
        this.Failing("fixture.certificates", "services: { http: api }\ncertificates: [{ name: a }]").Message.Should().Contain("fixture.certificates.services.http: not used");
        this.Failing("fixture.jwt", $"services: {{ clock: ['2030-01-01T00:00:00Z'] }}\n{Jwt}").Message.Should().Contain("services.clock: give one ISO-8601 time");
        this.Failing("fixture.jwt", $"services: {{ clock: '2030-01-01T00:00:00' }}\n{Jwt}").Message.Should().Contain("is not an ISO-8601 time", "HC-8: no offset");
        this.Failing("fixture.jwt", $"services: now\n{Jwt}").Message.Should().Contain("services");
        this.Failing("fixture.keys", "kind: hmac\nservices: { clock: '2030-01-01T00:00:00Z' }").Message.Should().Contain("unknown parameter(s) 'services'");
    }

    [TestMethod]
    public void PatchJson_AppliesInOrder_AndAFailedTestFailsTheStep()
    {
        this.Begin();
        const string Ops = "[{ op: add, path: /b, value: 2 }, { op: replace, path: /a, value: 3 }, { op: remove, path: /b }]";
        JsonText.Write(this.Step("fixture.patchJson", $"value: {{ a: 1 }}\npatch: {Ops}").Value("value"), "value").Should().Be("{\"a\":3}");
        this.Failing("fixture.patchJson", "value: { a: 1 }\npatch: [{ op: test, path: /a, value: 2 }]").Message.Should().Contain("patch[0] (test /a)").And.Contain("test failed");
        this.Failing("fixture.patchJson", "value: { a: 1 }\npatch: [{ op: add, path: /b, value: 1 }, { op: remove, path: /c }]").Message.Should().Contain("patch[1]");
    }

    [TestMethod]
    public void PatchJson_FromAWorkspaceFile_LeavesTheFileAlone()
    {
        this.Begin();
        var path = ((List<object?>)this.Step("fixture.writeFiles", "files: { 'base.json': { list: [1, 2], 'a/b': { c: x } } }").Value("paths")!).Cast<string>().Single();
        const string Ops = """
            [{ op: add, path: /list/-, value: 3 }, { op: add, path: /list/0, value: 0 }, { op: copy, from: '/a~1b/c', path: /c },
             { op: move, from: /list/1, path: /first }, { op: test, path: /list, value: [0, 2, 3] }]
            """;
        var value = this.Step("fixture.patchJson", $"path: base.json\npatch: {Ops}").Value("value");
        JsonText.Write(value, "value").Should().Be("{\"list\":[0,2,3],\"a/b\":{\"c\":\"x\"},\"c\":\"x\",\"first\":1}");
        File.ReadAllText(path).Should().Be("{\"list\":[1,2],\"a/b\":{\"c\":\"x\"}}");

        this.Failing("fixture.patchJson", "patch: []").Message.Should().Contain("exactly one of 'value' and 'path'");
        this.Failing("fixture.patchJson", "value: 1\npath: base.json\npatch: []").Message.Should().Contain("exactly one of 'value' and 'path'");
        this.Failing("fixture.patchJson", "path: absent.json\npatch: []").Message.Should().Contain("does not exist");
        this.Failing("fixture.patchJson", "value: [1]\npatch: [{ op: add, path: /01, value: 0 }]").Message.Should().Contain("patch[0]");
        this.Failing("fixture.patchJson", "value: {}\npatch: [{ op: frob, path: /a }]").Message.Should().Contain("patch[0]");
    }

    [TestMethod]
    public void PatchJson_IgnoresUndefinedOperationMembers()
    {
        // RFC 6902 section 4: members an operation does not define are ignored.
        this.Begin();
        const string Ops = "[{ op: add, path: /a, value: 1, comment: metadata }, { op: remove, path: /b, value: ignored, from: /x }]";
        JsonText.Write(this.Step("fixture.patchJson", $"value: {{ b: 2 }}\npatch: {Ops}").Value("value"), "value").Should().Be("{\"a\":1}");
    }

    [TestMethod]
    public void PatchJson_RejectsMalformedPointerEscapes_InPathAndFrom()
    {
        this.Begin();
        const string Doc = "value: { 'a~2b': 1, 'a~': 1, 'x~y': 1, 'p/q': 2 }";
        JsonText.Write(this.Step("fixture.patchJson", $"{Doc}\npatch: [{{ op: replace, path: '/x~0y', value: 9 }}, {{ op: test, path: '/p~1q', value: 2 }}]").Value("value"), "value")
            .Should().Be("{\"a~2b\":1,\"a~\":1,\"x~y\":9,\"p/q\":2}", "~0 and ~1 are the valid escapes");
        JsonText.Write(this.Step("fixture.patchJson", "value: { '~1': 1 }\npatch: [{ op: test, path: '/~01', value: 1 }]").Value("value"), "value")
            .Should().Be("{\"~1\":1}", "~01 decodes to ~1, not /");
        foreach (var bad in new[] { "/a~2b", "/a~", "/~", "/a~b" })
        {
            this.Failing("fixture.patchJson", $"{Doc}\npatch: [{{ op: replace, path: '{bad}', value: 2 }}]").Message.Should().Contain("patch[0]").And.Contain("'~' must be followed by 0 or 1", bad);
            this.Failing("fixture.patchJson", $"{Doc}\npatch: [{{ op: copy, from: '{bad}', path: /c }}]").Message.Should().Contain("patch[0]").And.Contain("'~' must be followed by 0 or 1", bad);
        }
    }

    private static JsonObject Decode(string segment) => JsonNode.Parse(Base64Url.DecodeFromChars(segment))!.AsObject();

    // Builds the chain to the generated root only; throws when it does not build. Returns its length.
    private static int Chain(X509Certificate2 root, X509Certificate2 leaf, DateTime at, params X509Certificate2[] extra)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(root);
        chain.ChainPolicy.ExtraStore.AddRange(extra);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationTime = at;
        chain.ChainPolicy.VerificationTimeIgnored = false;
        if (!chain.Build(leaf))
        {
            throw new CryptographicException(string.Join("; ", chain.ChainStatus.Select(s => s.StatusInformation)));
        }

        return chain.ChainElements.Count;
    }

    private ActionRequest Request(string action, string yaml = "") => FakeActionRequest.For(action, yaml, this.run);

    private void Begin()
    {
        this.Step("case.begin");
        this.workspace = this.Step("fixture.workspace").Text("path")!;
    }

    private OrderedMap Step(string action, string yaml = "")
    {
        var capture = (OrderedMap)Handlers[action](this.Request(action, yaml))!;
        if (action.StartsWith("fixture.", StringComparison.Ordinal))
        {
            CatalogShape.AssertMatches(action, capture);
        }

        return capture;
    }

    // Runs the step through its handler with services.clock at clock, as a suite gives it (HC-8).
    private OrderedMap Clocked(string clock, string action, string yaml) => this.Step(action, $"services: {{ clock: '{clock}' }}\n{yaml}");

    private ActionException Failing(string action, string yaml)
    {
        var act = () => Handlers[action](this.Request(action, yaml));
        var failure = act.Should().Throw<ActionException>().Which;
        failure.Reason.Should().Be("action");
        return failure;
    }
}
