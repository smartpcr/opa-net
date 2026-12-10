// -----------------------------------------------------------------------
// <copyright file="KeyMaterialDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;

/// <summary>
/// The driver behind <c>fixture.keys</c>, <c>fixture.certificates</c>, <c>fixture.jwt</c> and <c>fixture.patchJson</c>
/// (architecture 4.x, <c>local-fs</c>). Key material is generated per case with <see cref="System.Security.Cryptography"/>
/// and written only into the case's current workspace (through <see cref="FileSystemDriver.WriteNew"/>), so
/// <c>case.end</c> deletes it with the workspace and none is ever committed (HC-11). Every timestamp - a certificate's
/// validity window, a token's <c>iat</c> - comes from the injected clock (<see cref="ServiceSeams.TimeProvider"/>), never
/// the real one (HC-8): the step's <c>services: { clock }</c>, else <see cref="ServiceSeams.DefaultInstant"/>.
/// </summary>
/// <remarks>
/// <para>Files: <c>keys/&lt;keyId&gt;.&lt;kind&gt;.key.pem</c> (PKCS#8), <c>.pub.pem</c> (SubjectPublicKeyInfo),
/// <c>.jwk.json</c> and <c>.pub.jwk.json</c>; an HMAC secret gets only the <c>oct</c> JWK. The kind is in the name
/// because suites reuse a <c>keyId</c> (the default one) across kinds in one workspace. Certificates: <c>certs/ca.crt.pem</c> and <c>certs/ca.key.pem</c> for the generated root CA, and per
/// entry <c>certs/&lt;name&gt;.crt.pem</c>, <c>.key.pem</c> and <c>.chain.pem</c> (the certificate and its issuers below
/// the root). Generated files are never overwritten: a second step writing the same name fails.</para>
/// <para>System.Security.Cryptography on net10.0 has no Ed25519, so <c>fixture.keys</c> <c>kind: ed25519</c> and
/// <c>fixture.jwt</c> <c>alg: EdDSA</c> fail the step rather than produce something else (HC-17).</para>
/// <para>A real TLS client checks a certificate against the real clock, not the injected one: a certificate served by
/// <c>httpstub.start</c> <c>tls</c> needs explicit <c>notBefore</c>/<c>notAfter</c> spanning the run, since the
/// defaults (the clock and one day later) lie in the past at <see cref="ServiceSeams.DefaultInstant"/>.</para>
/// </remarks>
public sealed partial class KeyMaterialDriver : AcceptanceDriver
{
    /// <summary>The workspace folder <c>fixture.keys</c> writes into.</summary>
    public const string KeysFolder = "keys";

    /// <summary>The workspace folder <c>fixture.certificates</c> writes into.</summary>
    public const string CertificatesFolder = "certs";

    /// <summary>The RSA key size when <c>bits</c> is omitted.</summary>
    public const int DefaultRsaBits = 2048;

    /// <summary>The subject of the root CA every <c>fixture.certificates</c> step generates.</summary>
    public const string RootSubject = "CN=OpaNet Acceptance Test CA";

    /// <summary>The validity of a certificate whose <c>notAfter</c> is omitted, from its <c>notBefore</c>.</summary>
    public static readonly TimeSpan DefaultValidity = TimeSpan.FromDays(1);

    // 32 random bytes, as 64 lower-case hex characters: a secret usable as text (opa's {"secret": ...}) and as bytes.
    private const int HmacSecretBytes = 32;

    private const string ServerAuth = "1.3.6.1.5.5.7.3.1";
    private const string ClientAuth = "1.3.6.1.5.5.7.3.2";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly string[] CertificateEntryKeys = ["name", "subject", "sans", "usage", "notBefore", "notAfter", "selfSigned", "issuer", "ca"];

    private readonly FileSystemDriver files;

    /// <summary>Initializes a new instance of the <see cref="KeyMaterialDriver"/> class.</summary>
    /// <param name="run">The run, for the case's workspaces.</param>
    /// <param name="context">The case whose workspace receives the material.</param>
    /// <param name="seams">The deterministic services; the clock dates certificates and tokens.</param>
    public KeyMaterialDriver(AcceptanceRun run, AcceptanceCase context, ServiceSeams seams)
        : base(context, seams)
    {
        this.files = new FileSystemDriver(run, context, seams);
    }

    private DateTimeOffset Now => this.Seams.TimeProvider.GetUtcNow();

    /// <summary>
    /// Returns the driver for the case <paramref name="request"/>'s step belongs to, with the clock of the step's
    /// <c>services: { clock }</c> (<c>fixture.certificates</c> and <c>fixture.jwt</c>), or
    /// <see cref="ServiceSeams.DefaultInstant"/> when it gives none.
    /// </summary>
    /// <exception cref="ActionException">The case has not begun, or the step's parameters or <c>services</c> are invalid.</exception>
    public static KeyMaterialDriver For(ActionRequest request)
    {
        var run = AcceptanceRun.Of(request);
        var context = run.For(request);
        return new KeyMaterialDriver(run, context, SeamsOf(StepReader.For(request)));
    }

    // Only the clock dates key material: the keys come from RandomNumberGenerator and nothing resolves or calls out, so a
    // seed, DNS, HTTP or time-provider key would be ignored, and fails the step instead (HC-17). A clock list would
    // only ever be read once, so it takes one instant.
    private static ServiceSeams SeamsOf(StepReader reader)
    {
        if (reader.Spec.Param("services") is null || reader.Map("services") is not { } services)
        {
            return ServiceSeams.Default();
        }

        var where = $"{reader.Action}.services";
        if (services.Keys.FirstOrDefault(k => k != "clock") is { } other)
        {
            throw reader.Fail($"{where}.{other}: not used by {reader.Action}; services may hold: clock");
        }

        if (services.Value("clock") is not (null or string))
        {
            throw reader.Fail($"{where}.clock: give one ISO-8601 time with a Z or ±hh:mm offset (such as 2030-06-01T00:00:00Z)");
        }

        return ServiceSeams.From(ServicesSpec.Parse(services, where));
    }

    /// <summary>
    /// <c>fixture.keys</c>: generates an RSA or ECDSA key pair (PEM and JWK) or an HMAC secret (JWK) into the
    /// workspace's <see cref="KeysFolder"/>. The paths are empty for <c>hmac</c>, and <c>secret</c> is empty otherwise.
    /// </summary>
    public OrderedMap Keys(StepReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var kind = reader.RequiredText("kind");
        var keyId = Segment(reader, "keyId", reader.RequiredText("keyId"));
        if (kind != "rsa" && reader.Has("bits"))
        {
            throw reader.Fail($"parameter 'bits' applies to kind rsa only, not {kind}");
        }

        var capture = CaptureBuilder.For(reader.Spec).Set("keyId", keyId);
        string Write(string suffix, string text) => this.files.WriteNew(reader, Path.Combine(KeysFolder, $"{keyId}.{kind}{suffix}"), Utf8.GetBytes(text));
        if (kind == "hmac")
        {
            var secret = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(HmacSecretBytes));
            Write(".jwk.json", new JsonObject { ["kty"] = "oct", ["kid"] = keyId, ["k"] = B64(Utf8.GetBytes(secret)) }.ToJsonString());
            return capture.Set("privateKeyPath", string.Empty).Set("publicKeyPath", string.Empty).Set("secret", secret).Build();
        }

        using AsymmetricAlgorithm key = kind switch
        {
            "rsa" => CreateRsa(reader),
            "ecdsa-p256" => ECDsa.Create(ECCurve.NamedCurves.nistP256),
            "ecdsa-p384" => ECDsa.Create(ECCurve.NamedCurves.nistP384),
            "ecdsa-p521" => ECDsa.Create(ECCurve.NamedCurves.nistP521),
            _ => throw reader.Fail($"kind {kind} is not implemented in the C# binding: System.Security.Cryptography on net10.0 has no Ed25519 (Stage 4.3 generates RSA, ECDSA and HMAC keys)"),
        };
        var privatePath = Write(".key.pem", key.ExportPkcs8PrivateKeyPem());
        var publicPath = Write(".pub.pem", key.ExportSubjectPublicKeyInfoPem());
        Write(".jwk.json", Jwk(key, keyId, withPrivate: true).ToJsonString());
        Write(".pub.jwk.json", Jwk(key, keyId, withPrivate: false).ToJsonString());
        return capture.Set("privateKeyPath", privatePath).Set("publicKeyPath", publicPath).Set("secret", string.Empty).Build();
    }

    /// <summary>
    /// <c>fixture.patchJson</c>: applies the RFC 6902 operations of <c>patch</c> in order (<see cref="JsonPatch"/>) to
    /// <c>value</c> or to the JSON file at <c>path</c> (exactly one of them) and captures the result; the file is not
    /// changed. An operation that cannot apply, including a failed <c>test</c>, fails the step naming its index.
    /// </summary>
    public OrderedMap PatchJson(StepReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var path = reader.Text("path");
        if (reader.Has("value") == (path is not null))
        {
            throw reader.Fail("give exactly one of 'value' and 'path'");
        }

        JsonNode? document;
        if (path is null)
        {
            document = JsonNode.Parse(JsonText.Write(reader.Request.Step!.Value("value"), $"{reader.Action}.value"));
        }
        else
        {
            var full = this.files.Locate(reader, path, write: false);
            if (!File.Exists(full))
            {
                throw reader.Fail($"path '{full}' does not exist");
            }

            try
            {
                document = JsonNode.Parse(File.ReadAllText(full));
            }
            catch (JsonException ex)
            {
                throw reader.Fail($"path '{full}' is not JSON: {ex.Message}");
            }
        }

        JsonNode? patched;
        try
        {
            patched = JsonPatch.Apply(document, reader.List("patch")!);
        }
        catch (JsonPatchException ex)
        {
            throw reader.Fail(ex.Message);
        }

        return CaptureBuilder.For(reader.Spec).Set("value", JsonText.Read(patched?.ToJsonString() ?? "null")).Build();
    }

    /// <summary>
    /// <c>fixture.jwt</c>: builds a compact JWS. The header is <c>{ alg, typ: JWT }</c> with <c>header</c>'s members
    /// over it; the claims get <c>iat</c> from the injected clock (<c>services.clock</c>) unless they give one
    /// (<c>iat: null</c> omits it).
    /// <c>key</c> is the HMAC secret for <c>HS*</c> and a workspace private key PEM (<c>fixture.keys</c>'
    /// <c>privateKeyPath</c>) for <c>RS*</c>, <c>PS*</c> and <c>ES*</c>; <c>none</c> takes no key and has an empty
    /// signature.
    /// </summary>
    public OrderedMap Jwt(StepReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var alg = reader.RequiredText("alg");
        var claims = reader.Map("claims")!;
        var key = reader.Text("key");
        if ((alg == "none") != (key is null))
        {
            throw reader.Fail(alg == "none" ? "alg none takes no 'key'" : $"alg {alg} requires 'key'");
        }

        var header = new JsonObject { ["alg"] = alg, ["typ"] = "JWT" };
        if (reader.Map("header") is { } extra)
        {
            foreach (var name in extra.Keys)
            {
                header[name] = JsonNode.Parse(JsonText.Write(extra.Value(name), $"{reader.Action}.header.{name}"));
            }
        }

        var payload = (JsonObject)JsonNode.Parse(JsonText.Write(claims, $"{reader.Action}.claims"))!;
        if (!claims.Has("iat"))
        {
            payload["iat"] = this.Now.ToUnixTimeSeconds();
        }
        else if (claims.Value("iat") is null)
        {
            payload.Remove("iat");
        }

        var signingInput = $"{B64(Utf8.GetBytes(header.ToJsonString()))}.{B64(Utf8.GetBytes(payload.ToJsonString()))}";
        var signature = alg == "none" ? [] : this.Sign(reader, alg, key!, Encoding.ASCII.GetBytes(signingInput));
        return CaptureBuilder.For(reader.Spec).Set("token", $"{signingInput}.{B64(signature)}").Build();
    }

    /// <summary>
    /// <c>fixture.certificates</c>: generates a root CA (<see cref="RootSubject"/>) and one ECDSA P-256 certificate per
    /// entry with <see cref="CertificateRequest"/>. An entry is <c>{ name, subject, sans, usage, notBefore, notAfter,
    /// selfSigned, issuer, ca }</c>: <c>subject</c> defaults to <c>CN=&lt;name&gt;</c>; <c>sans</c> are IP addresses or
    /// DNS names; <c>usage</c> (<c>server</c> or <c>client</c>) sets the extended key usage; <c>ca: true</c> makes an
    /// intermediate CA that a later entry names as its <c>issuer</c> (the root by default); <c>selfSigned: true</c> signs
    /// the entry with its own key. <c>notBefore</c> and <c>notAfter</c> are exact RFC 3339 dates (<c>2030-01-02</c>, UTC
    /// midnight) or date-times with <c>Z</c> or <c>±hh:mm</c>, or offsets from the injected clock such as <c>1d</c>,
    /// <c>+12h</c> or <c>-30m</c>; they default to the clock and to
    /// <see cref="DefaultValidity"/> after <c>notBefore</c>. The root's window spans the clock and every entry's. The
    /// clock is the step's <c>services.clock</c>, else <see cref="ServiceSeams.DefaultInstant"/>.
    /// </summary>
    /// <returns><c>caPath</c>, <c>caKeyPath</c> and <c>certs</c>: by name, <c>{ certPath, keyPath, chainPath, serial,
    /// thumbprint, notBefore, notAfter }</c>.</returns>
    public OrderedMap Certificates(StepReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var now = this.Now;
        var entries = reader.List("certificates")!;
        if (entries.Count == 0)
        {
            throw reader.Fail("parameter 'certificates' lists no certificate");
        }

        var specs = new List<CertificateSpec>();
        for (var i = 0; i < entries.Count; i++)
        {
            var spec = ReadEntry(reader, i, entries[i], now);
            if (spec.Name == "ca" || specs.Any(s => s.Name == spec.Name))
            {
                throw reader.Fail($"certificates[{i}].name '{spec.Name}' is {(spec.Name == "ca" ? "reserved for the root CA" : "used twice")}");
            }

            if (spec.Issuer is { } issuer && !specs.Any(s => s.Name == issuer && s.Ca))
            {
                throw reader.Fail($"certificates[{i}].issuer '{issuer}' names no earlier entry with ca: true");
            }

            specs.Add(spec);
        }

        var issued = new Dictionary<string, Issued>(StringComparer.Ordinal);
        try
        {
            var rootFrom = specs.Select(s => s.NotBefore).Append(now).Min();
            var rootTo = specs.Select(s => s.NotAfter).Append(now + DefaultValidity).Max();
            var root = Issue(new X500DistinguishedName(RootSubject), [], null, ca: true, rootFrom, rootTo, parent: null);
            issued["ca"] = root;
            var caPath = this.WritePem(reader, "ca.crt.pem", root.Certificate.ExportCertificatePem());
            var caKeyPath = this.WritePem(reader, "ca.key.pem", root.Key.ExportPkcs8PrivateKeyPem());
            var certs = new OrderedMap();
            foreach (var spec in specs)
            {
                var parent = spec.SelfSigned ? null : issued[spec.Issuer ?? "ca"];
                var cert = Issue(spec.Subject, spec.Sans, spec.Usage, spec.Ca, spec.NotBefore, spec.NotAfter, parent);
                issued[spec.Name] = cert;
                var chain = new StringBuilder(cert.Certificate.ExportCertificatePem()).Append('\n');
                for (var up = parent; up is not null && up != root; up = up.Parent)
                {
                    chain.Append(up.Certificate.ExportCertificatePem()).Append('\n');
                }

                var entry = new OrderedMap();
                entry.Set("certPath", this.WritePem(reader, $"{spec.Name}.crt.pem", cert.Certificate.ExportCertificatePem()));
                entry.Set("keyPath", this.WritePem(reader, $"{spec.Name}.key.pem", cert.Key.ExportPkcs8PrivateKeyPem()));
                entry.Set("chainPath", this.files.WriteNew(reader, Path.Combine(CertificatesFolder, $"{spec.Name}.chain.pem"), Utf8.GetBytes(chain.ToString())));
                entry.Set("serial", cert.Certificate.SerialNumber);
                entry.Set("thumbprint", cert.Certificate.Thumbprint);
                entry.Set("notBefore", spec.NotBefore.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
                entry.Set("notAfter", spec.NotAfter.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
                certs.Set(spec.Name, entry);
            }

            return CaptureBuilder.For(reader.Spec).Set("caPath", caPath).Set("certs", certs).Set("caKeyPath", caKeyPath).Build();
        }
        finally
        {
            foreach (var cert in issued.Values)
            {
                cert.Dispose();
            }
        }
    }

    private static CertificateSpec ReadEntry(StepReader reader, int index, object? raw, DateTimeOffset now)
    {
        var at = $"certificates[{index}]";
        if (raw is not OrderedMap entry)
        {
            throw reader.Fail($"{at} must be an object {{ name, subject, sans, usage, notBefore, notAfter, selfSigned, issuer, ca }}");
        }

        var unknown = entry.Keys.Where(k => !CertificateEntryKeys.Contains(k, StringComparer.Ordinal)).ToArray();
        if (unknown.Length > 0)
        {
            throw reader.Fail($"{at}: unknown key(s) {string.Join(", ", unknown.Select(k => $"'{k}'"))}; an entry takes {string.Join(", ", CertificateEntryKeys)}");
        }

        T? Get<T>(string key, string type)
            where T : class =>
            entry.Value(key) switch
            {
                null => null,
                T value => value,
                var other => throw reader.Fail($"{at}.{key} is {other.GetType().Name}, expected {type}"),
            };

        bool Flag(string key) => entry.Value(key) switch
        {
            null => false,
            bool b => b,
            var other => throw reader.Fail($"{at}.{key} is {other.GetType().Name}, expected boolean"),
        };

        var name = Segment(reader, $"{at}.name", Get<string>("name", "string") ?? throw reader.Fail($"{at}.name is required"));
        X500DistinguishedName subject;
        try
        {
            subject = new X500DistinguishedName(Get<string>("subject", "string") ?? $"CN={name}");
        }
        catch (CryptographicException ex)
        {
            throw reader.Fail($"{at}.subject is not a distinguished name: {ex.Message}");
        }

        var sans = (Get<System.Collections.IList>("sans", "array") ?? Array.Empty<object>()).Cast<object?>()
            .Select((s, i) => s as string ?? throw reader.Fail($"{at}.sans[{i}] must be a string")).ToList();
        var usage = Get<string>("usage", "string") switch
        {
            null => null,
            "server" => ServerAuth,
            "client" => ClientAuth,
            var other => throw reader.Fail($"{at}.usage '{other}' must be server or client"),
        };
        var notBefore = When(reader, $"{at}.notBefore", entry.Value("notBefore"), now) ?? now;
        var notAfter = When(reader, $"{at}.notAfter", entry.Value("notAfter"), now) ?? notBefore + DefaultValidity;
        if (notAfter <= notBefore)
        {
            throw reader.Fail($"{at}: notAfter {notAfter:O} is not after notBefore {notBefore:O}");
        }

        var selfSigned = Flag("selfSigned");
        var issuer = Get<string>("issuer", "string");
        if (selfSigned && issuer is not null)
        {
            throw reader.Fail($"{at}: a selfSigned certificate has no issuer");
        }

        return new CertificateSpec(name, subject, sans, usage, notBefore, notAfter, selfSigned, issuer, Flag("ca"));
    }

    // Exact formats only, as for services.clock: a free-form parse would fill a partial value ("12:00", "June 3") from
    // the real calendar, so the certificate window would depend on when the case ran (HC-8).
    private static readonly string[] WhenFormats = [.. ServicesSpec.InstantFormats, "yyyy'-'MM'-'dd"];

    // An RFC 3339 full-date (UTC midnight) or date-time with Z or ±hh:mm, or an offset from the injected clock: 1d, +12h, -30m, 90s.
    private static DateTimeOffset? When(StepReader reader, string what, object? value, DateTimeOffset now)
    {
        switch (value)
        {
            case null:
                return null;
            case DateTimeOffset instant:
                return Seconds(instant.ToUniversalTime());
            case DateTime time:
                return Seconds(new DateTimeOffset(time.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : time).ToUniversalTime());
            case string text when OffsetPattern().Match(text) is { Success: true } match:
                var amount = long.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) * (match.Groups[1].Value == "-" ? -1 : 1);
                return Seconds(now + match.Groups[3].Value switch
                {
                    "s" => TimeSpan.FromSeconds(amount),
                    "m" => TimeSpan.FromMinutes(amount),
                    "h" => TimeSpan.FromHours(amount),
                    _ => TimeSpan.FromDays(amount),
                });
            case string text when DateTimeOffset.TryParseExact(text, WhenFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed):
                return Seconds(parsed);
            default:
                throw reader.Fail($"{what} '{value}' is neither an RFC 3339 date (2030-01-02) or date-time with Z or ±hh:mm (2030-01-02T03:04:05Z) nor an offset from the clock such as 1d, +12h or -30m");
        }
    }

    // X.509 validity has whole seconds; the capture and the certificate must agree.
    private static DateTimeOffset Seconds(DateTimeOffset value) => new(value.Ticks - (value.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);

    private static Issued Issue(X500DistinguishedName subject, IReadOnlyList<string> sans, string? usage, bool ca, DateTimeOffset from, DateTimeOffset to, Issued? parent)
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try
        {
            var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(ca, false, 0, critical: true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(
                ca ? X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature : X509KeyUsageFlags.DigitalSignature,
                critical: true));
            if (usage is not null)
            {
                request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(usage)], critical: false));
            }

            if (sans.Count > 0)
            {
                var names = new SubjectAlternativeNameBuilder();
                foreach (var san in sans)
                {
                    if (IPAddress.TryParse(san, out var address))
                    {
                        names.AddIpAddress(address);
                    }
                    else
                    {
                        names.AddDnsName(san);
                    }
                }

                request.CertificateExtensions.Add(names.Build());
            }

            var subjectKeyId = new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false);
            request.CertificateExtensions.Add(subjectKeyId);
            request.CertificateExtensions.Add(parent is null
                ? X509AuthorityKeyIdentifierExtension.CreateFromSubjectKeyIdentifier(subjectKeyId)
                : X509AuthorityKeyIdentifierExtension.CreateFromCertificate(parent.Certificate, includeKeyIdentifier: true, includeIssuerAndSerial: false));

            // A positive 16-byte serial: the top bit clear, the top byte non-zero so DER keeps all 16 bytes.
            var serial = RandomNumberGenerator.GetBytes(16);
            serial[0] = (byte)((serial[0] & 0x7F) | 0x01);
            var certificate = request.Create(
                parent?.Certificate.SubjectName ?? subject,
                X509SignatureGenerator.CreateForECDsa(parent?.Key ?? key),
                from,
                to,
                serial);
            return new Issued(certificate, key, parent);
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    private string WritePem(StepReader reader, string file, string pem) =>
        this.files.WriteNew(reader, Path.Combine(CertificatesFolder, file), Utf8.GetBytes(pem + "\n"));

    private byte[] Sign(StepReader reader, string alg, string key, byte[] data)
    {
        var hash = alg[^3..] switch
        {
            "256" => HashAlgorithmName.SHA256,
            "384" => HashAlgorithmName.SHA384,
            "512" => HashAlgorithmName.SHA512,
            _ => throw reader.Fail($"alg {alg} is not implemented in the C# binding: System.Security.Cryptography on net10.0 has no Ed25519"),
        };
        if (alg.StartsWith("HS", StringComparison.Ordinal))
        {
            var secret = Utf8.GetBytes(key);
            return alg switch
            {
                "HS256" => HMACSHA256.HashData(secret, data),
                "HS384" => HMACSHA384.HashData(secret, data),
                _ => HMACSHA512.HashData(secret, data),
            };
        }

        var path = this.files.Locate(reader, key, write: false);
        var pem = File.Exists(path) ? File.ReadAllText(path) : throw reader.Fail($"key '{path}' does not exist; give fixture.keys' privateKeyPath");
        try
        {
            if (alg.StartsWith("ES", StringComparison.Ordinal))
            {
                using var ec = ECDsa.Create();
                ec.ImportFromPem(pem);
                var bits = alg == "ES512" ? 521 : int.Parse(alg[^3..], CultureInfo.InvariantCulture);
                return ec.KeySize == bits
                    ? ec.SignData(data, hash, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
                    : throw reader.Fail($"alg {alg} needs a P-{bits} key; '{path}' holds a P-{ec.KeySize} key");
            }

            using var rsa = RSA.Create();
            rsa.ImportFromPem(pem);
            return rsa.SignData(data, hash, alg[0] == 'P' ? RSASignaturePadding.Pss : RSASignaturePadding.Pkcs1);
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            throw reader.Fail($"alg {alg}: '{path}' is not a usable {(alg[0] == 'E' ? "ECDSA" : "RSA")} private key PEM: {ex.Message}");
        }
    }

    private static RSA CreateRsa(StepReader reader)
    {
        var bits = reader.Int32("bits") ?? DefaultRsaBits;

        // The same sizes on every platform: CNG and OpenSSL disagree about odd ones.
        if (bits is < 1024 or > 16384 || bits % 256 != 0)
        {
            throw reader.Fail($"bits {bits} is not an RSA key size: give a multiple of 256 from 1024 to 16384");
        }

        try
        {
            return RSA.Create(bits);
        }
        catch (CryptographicException ex)
        {
            throw reader.Fail($"bits {bits} is not an RSA key size this platform generates: {ex.Message}");
        }
    }

    private static JsonObject Jwk(AsymmetricAlgorithm key, string keyId, bool withPrivate)
    {
        var jwk = new JsonObject();
        switch (key)
        {
            case RSA rsa:
                var r = rsa.ExportParameters(withPrivate);
                jwk["kty"] = "RSA";
                jwk["kid"] = keyId;
                jwk["n"] = B64(r.Modulus!);
                jwk["e"] = B64(r.Exponent!);
                if (withPrivate)
                {
                    jwk["d"] = B64(r.D!);
                    jwk["p"] = B64(r.P!);
                    jwk["q"] = B64(r.Q!);
                    jwk["dp"] = B64(r.DP!);
                    jwk["dq"] = B64(r.DQ!);
                    jwk["qi"] = B64(r.InverseQ!);
                }

                break;
            case ECDsa ec:
                var e = ec.ExportParameters(withPrivate);
                jwk["kty"] = "EC";
                jwk["kid"] = keyId;
                jwk["crv"] = $"P-{ec.KeySize}";
                jwk["x"] = B64(e.Q.X!);
                jwk["y"] = B64(e.Q.Y!);
                if (withPrivate)
                {
                    jwk["d"] = B64(e.D!);
                }

                break;
        }

        return jwk;
    }

    // A file name the step chooses (keyId, certificate name): one segment of letters, digits, '.', '-' or '_'.
    private static string Segment(StepReader reader, string what, string value) =>
        SegmentPattern().IsMatch(value) && value is not ("." or "..")
            ? value
            : throw reader.Fail($"{what} '{value}' must be one file-name segment of letters, digits, '.', '-' or '_'");

    private static string B64(byte[] bytes) => Base64Url.EncodeToString(bytes);

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,64}$")]
    private static partial Regex SegmentPattern();

    [GeneratedRegex(@"^([+-]?)(\d{1,6})([smhd])$")]
    private static partial Regex OffsetPattern();

    private sealed record CertificateSpec(
        string Name,
        X500DistinguishedName Subject,
        IReadOnlyList<string> Sans,
        string? Usage,
        DateTimeOffset NotBefore,
        DateTimeOffset NotAfter,
        bool SelfSigned,
        string? Issuer,
        bool Ca);

    // A certificate with its key and issuer (null for the root and self-signed entries).
    private sealed record Issued(X509Certificate2 Certificate, ECDsa Key, Issued? Parent) : IDisposable
    {
        public void Dispose()
        {
            this.Certificate.Dispose();
            this.Key.Dispose();
        }
    }
}
