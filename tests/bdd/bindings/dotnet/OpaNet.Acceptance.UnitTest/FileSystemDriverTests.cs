// -----------------------------------------------------------------------
// <copyright file="FileSystemDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 2.2: <see cref="FileSystemDriver"/> through the <c>fixture.*</c> and <c>fs.*</c> handlers - parameters, error
/// results, the catalog's capture shape on every call, and workspace cleanup through <c>case.end</c>.
/// </summary>
[TestClass]
public sealed class FileSystemDriverTests
{
    private const string BundleTarSha256 = "e9f70fbc90cef719e8e6bbeb7de70d870d93b76ed4a13d169ccf23d5bb81af16";
    private const string BundleArchiveSha256 = "283d4f824719bcbd2f84815d69129449a0adf46fdeca97d728bedab1e42bede2";

    private static readonly Dictionary<string, Func<ActionRequest, object?>> Handlers = new(StringComparer.Ordinal)
    {
        ["case.begin"] = OpaNetActions.CaseBegin,
        ["case.end"] = OpaNetActions.CaseEnd,
        ["fixture.workspace"] = OpaNetActions.FixtureWorkspace,
        ["fixture.writeFiles"] = OpaNetActions.FixtureWriteFiles,
        ["fixture.copy"] = OpaNetActions.FixtureCopy,
        ["fixture.generate"] = OpaNetActions.FixtureGenerate,
        ["fs.read"] = OpaNetActions.FileSystemRead,
        ["fs.list"] = OpaNetActions.FileSystemList,
        ["fs.mutate"] = OpaNetActions.FileSystemMutate,
    };

    private TempDirFixture root = null!;
    private AcceptanceRun run = null!;

    [TestInitialize]
    public void Initialize()
    {
        this.root = new TempDirFixture();
        this.run = this.NewRun(AppContext.BaseDirectory);
    }

    [TestCleanup]
    public void Cleanup() => this.root.Dispose();

    [TestMethod]
    public void Workspace_IsRemovedByCaseEnd()
    {
        this.Step("case.begin");
        var workspace = this.Step("fixture.workspace").Text("path")!;
        var written = this.Step("fixture.writeFiles", "files: { 'a.rego': \"package a\\r\\nx := 1\\n\", 'sub/b.json': { k: [1, 2] } }");

        workspace.Should().StartWith(this.root.Path);
        var paths = ((List<object?>)written.Value("paths")!).Cast<string>().ToList();
        paths.Should().Equal(Path.Combine(workspace, "a.rego"), Path.Combine(workspace, "sub", "b.json"));
        File.ReadAllBytes(paths[0]).Should().Equal(Encoding.UTF8.GetBytes("package a\r\nx := 1\n"), "UTF-8 without a BOM, line endings as authored");
        File.ReadAllText(paths[1]).Should().Be("{\"k\":[1,2]}");

        var end = this.Step("case.end");

        Directory.Exists(workspace).Should().BeFalse();
        ((List<object?>)end.Value("leaks")!).Should().BeEmpty();
    }

    [TestMethod]
    public void Workspace_Name_IsASubFolder_AndMustBeOneSegment()
    {
        this.Step("case.begin");
        this.Step("fixture.workspace", "name: second").Text("path").Should().EndWith($"{Path.DirectorySeparatorChar}second");
        this.Failing("fixture.workspace", "name: a/b").Message.Should().Contain("single folder name");
    }

    [TestMethod]
    public void RelativePath_WithoutAWorkspace_Fails()
    {
        this.Step("case.begin");
        this.Failing("fs.read", "path: a.txt").Message.Should().Contain("no fixture.workspace");
        this.Failing("fixture.writeFiles", "files: { a.txt: x }").Message.Should().StartWith("fixture.writeFiles:");
    }

    [TestMethod]
    public void Writes_OutsideTheWorkspace_Fail()
    {
        this.Begin();
        this.Failing("fixture.writeFiles", "files: { '../escape.txt': x }").Message.Should().Contain("outside the case's workspaces");
        this.Failing("fs.mutate", "path: '..'\nop: delete").Message.Should().Contain("outside the case's workspaces");
        File.Exists(Path.Combine(this.root.Path, "escape.txt")).Should().BeFalse();
    }

    [TestMethod]
    public void Generate_SameSeed_ProducesTheSameBytesInTwoWorkspaces()
    {
        this.Step("case.begin");
        var hashes = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            this.Step("fixture.workspace");
            var generated = this.Step("fixture.generate", "kind: json\nseed: 42\ncount: 50\npath: data.json");
            hashes.Add(this.Step("fs.read", "path: data.json").Text("sha256")!);
            generated.Value("bytes").Should().Be(new FileInfo(generated.Text("path")!).Length);
        }

        hashes[0].Should().Be(hashes[1]).And.NotBeEmpty();
        var other = this.Step("fixture.generate", "kind: json\nseed: 7\ncount: 50");
        other.Text("path").Should().BeEmpty("nothing is written without path");
        JsonText.Write(other.Value("value"), "value").Should().NotBe(this.Step("fs.read", "path: data.json").Text("content"));
    }

    [TestMethod]
    public void Generate_Json_HonoursDepthSizeAndRoot()
    {
        this.Begin();
        JsonText.Write(this.Step("fixture.generate", "kind: json\ndepth: 3\nshape: { arrays: true }").Value("value"), "v").Should().MatchRegex(@"^\[\[\[\d+\]\]\]$");
        var deep = (OrderedMap)this.Step("fixture.generate", "kind: input\ndepth: 2\nshape: { root: doc }").Value("value")!;
        deep.Map("doc")!.Map("next")!.Value("next").Should().BeOfType<long>();
        var sized = this.Step("fixture.generate", "kind: json\nsize: 10KiB\npath: big.json");
        ((long)sized.Value("bytes")!).Should().BeInRange(10 * 1024, (10 * 1024) + 67);
    }

    [TestMethod]
    public void Generate_Json_BeyondWriterDepth_WritesTheSameNestingAsText()
    {
        this.Begin();
        var shallow = JsonText.Write(this.Step("fixture.generate", "kind: json\nseed: 42\ndepth: 999\nshape: { arrays: true, root: doc }").Value("value"), "v");
        var generated = this.Step("fixture.generate", "kind: json\nseed: 42\ndepth: 10000\nshape: { arrays: true }\npath: deep.json");

        generated.Value("value").Should().BeNull("a value nested 10,000 levels deep is text only");
        var text = this.Step("fs.read", "path: deep.json").Text("content")!;
        text.Should().MatchRegex(@"^\[{10000}\d+\]{10000}$");
        text.Trim('[', ']').Should().Be(shallow.Trim('{', '}', '"', 'd', 'o', 'c', ':', '[', ']'), "the seed draws the same leaf at every depth");
        var objects = this.Step("fixture.generate", "kind: input\ndepth: 1000\nshape: { root: doc }\npath: deep-objects.json");
        this.Step("fs.read", "path: deep-objects.json").Text("content").Should()
            .StartWith("{\"doc\":{\"next\":{\"next\":").And.EndWith("}}}").And.HaveLength(objects.Value("bytes") is long n ? (int)n : -1);
    }

    [TestMethod]
    public void Generate_Module_HasExactlyOneRuleForEachIncludedValue()
    {
        this.Begin();
        var module = this.Step(
            "fixture.generate",
            "kind: module\ncount: 100\nseed: 42\nshape: { package: routes, guard: 'startswith(input.path, <value>)', include: [/api/v7] }\npath: routes.rego").Text("value")!;

        var rules = module.Split('\n').Where(l => l.StartsWith("allow if ", StringComparison.Ordinal)).ToList();
        module.Should().StartWith("package routes\n");
        rules.Should().HaveCount(100).And.OnlyHaveUniqueItems();
        rules.Should().ContainSingle(r => r.Contains("\"/api/v7\"", StringComparison.Ordinal));
        rules.Should().OnlyContain(r => r.StartsWith("allow if startswith(input.path, \"/api/v", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Generate_PolicySet_WritesTheBenchmarkFilesIntoTheFolder()
    {
        this.Begin();
        var set = this.Step("fixture.generate", "kind: policySet\nshape: { source: benchmark }\npath: bundle");

        ((List<object?>)set.Value("value")!).Should().Equal("authz.rego", "rbac.rego", "inventory.rego", "data.json");
        ((List<object?>)this.Step("fs.list", "path: bundle").Value("entries")!).Should().Equal("authz.rego", "data.json", "inventory.rego", "rbac.rego");
        this.Step("fs.read", "path: bundle/authz.rego").Text("content").Should().StartWith("package authz\n");
        set.Value("bytes").Should().Be(Directory.GetFiles(set.Text("path")!).Sum(f => new FileInfo(f).Length));
        this.Failing("fixture.generate", "kind: policySet\nshape: { source: other }\npath: b2").Message.Should().Contain("'benchmark'");
        this.Failing("fixture.generate", "kind: policySet\nshape: { source: benchmark }").Message.Should().Contain("give path");
    }

    [TestMethod]
    public void Generate_RecordLayouts_ProduceTheShapesTheConcurrencyAndLargeInputCasesRead()
    {
        this.Begin();
        var items = (OrderedMap)this.Step("fixture.generate", "kind: input\ncount: 20\nshape: { array: items, element: { id: index, role: 'r<index mod 10>', tag: 't<index>' } }").Value("value")!;
        var list = (List<object?>)items.Value("items")!;
        list.Should().HaveCount(20);
        JsonText.Write(list[13], "v").Should().Be("{\"id\":13,\"role\":\"r3\",\"tag\":\"t13\"}");
        var users = (OrderedMap)this.Step("fixture.generate", "kind: json\ncount: 20\nshape: { array: users, element: { id: 'u<index>', roles: ['r<index mod 10>', admin] } }").Value("value")!;
        JsonText.Write(((List<object?>)users.Value("users")!)[13], "v").Should().Be("{\"id\":\"u13\",\"roles\":[\"r3\",\"admin\"]}");

        var roles = (OrderedMap)this.Step("fixture.generate", "kind: json\ncount: 30\nshape: { wrapIn: roles, keys: 0..29, value: role, adminEvery: 10 }").Value("value")!;
        var values = ((List<object?>)roles.Value("roles")!).Cast<string>().ToList();
        values.Should().HaveCount(30);
        values.Select((v, i) => (v, i)).Should().OnlyContain(p => p.v == (p.i % 10 == 0 ? "admin" : "user"));

        var ids = (List<object?>)this.Step("fixture.generate", "kind: input\nseed: 42\ncount: 50\nshape: { field: id, keys: 0..49, distinct: true }").Value("value")!;
        var keys = ids.Select(r => (long)((OrderedMap)r!).Value("id")!).ToList();
        keys.Should().BeEquivalentTo(Enumerable.Range(0, 50).Select(i => (long)i)).And.NotBeInAscendingOrder("distinct keys come in a seeded order");
        var drawn = (List<object?>)this.Step("fixture.generate", "kind: input\ncount: 40\nshape: { field: i, keys: 5..7 }").Value("value")!;
        drawn.Should().HaveCount(40).And.OnlyContain(r => (long)((OrderedMap)r!).Value("i")! >= 5 && (long)((OrderedMap)r!).Value("i")! <= 7);

        var forward = (List<object?>)this.Step("fixture.generate", "kind: input\nseed: 42\ncount: 200").Value("value")!;
        var reversed = (List<object?>)this.Step("fixture.generate", "kind: input\nseed: 42\ncount: 200\nshape: { reverse: true }").Value("value")!;
        reversed.Select(r => JsonText.Write(r, "v")).Should().Equal(forward.AsEnumerable().Reverse().Select(r => JsonText.Write(r, "v")));
    }

    [TestMethod]
    public void Generate_Bundle_WritesTheSameArchiveForTheSameSeed()
    {
        this.Step("case.begin");
        var hashes = new List<string>();
        var path = string.Empty;
        for (var i = 0; i < 2; i++)
        {
            this.Step("fixture.workspace");
            var bundle = this.Step("fixture.generate", "kind: bundle\nseed: 42\npath: b.tar.gz");
            path = bundle.Text("path")!;
            ((List<object?>)bundle.Value("value")!).Should().Equal(".manifest", "generated/data.json", "generated/policy.rego");
            bundle.Value("bytes").Should().Be(new FileInfo(path).Length);
            hashes.Add(this.Step("fs.read", "path: b.tar.gz").Text("sha256")!);
        }

        hashes[0].Should().Be(hashes[1]);
        ((List<object?>)this.Step("fs.list", "path: b.tar.gz").Value("entries")!).Should().Equal(".manifest", "generated/data.json", "generated/policy.rego");

        // Pinned so the Windows and Linux legs prove the same bytes: the gzip header carries no time and OS 0xFF
        // ("unknown") rather than the build platform, and the tar inside and the whole archive hash to fixed values.
        var archive = File.ReadAllBytes(path);
        archive.Take(10).Should().Equal(new byte[] { 0x1F, 0x8B, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xFF });
        using var tar = new MemoryStream();
        using (var gzip = new GZipStream(new MemoryStream(archive), CompressionMode.Decompress))
        {
            gzip.CopyTo(tar);
        }

        Convert.ToHexStringLower(SHA256.HashData(tar.ToArray())).Should().Be(BundleTarSha256);
        hashes[0].Should().Be(BundleArchiveSha256);
    }

    [TestMethod]
    public void Generate_FailsOnWhatItDoesNotGenerate()
    {
        this.Begin();
        this.Failing("fixture.generate", "kind: modules").Message.Should().Contain("kind 'modules' is not generated");
        this.Failing("fixture.generate", "kind: json\nshape: { item: 3 }").Message.Should().Contain("'item'");
        this.Failing("fixture.generate", "kind: json\nshape: { field: id, keys: 3 }").Message.Should().Contain("shape.keys must be an ascending integer range");
        this.Failing("fixture.generate", "kind: json\nshape: { array: items, keys: 0..9 }").Message.Should().Contain("do not form one layout");
        this.Failing("fixture.generate", "kind: json\ncount: 5\nshape: { wrapIn: r, keys: 0..9, value: role }").Message.Should().Contain("count is 5 but shape.keys has 10");
        this.Failing("fixture.generate", "kind: json\nshape: { wrapIn: r, keys: 1..9, value: role }").Message.Should().Contain("must start at 0");
        this.Failing("fixture.generate", "kind: json\nshape: { wrapIn: r, keys: 0..9, value: name }").Message.Should().Contain("'role'");
        this.Failing("fixture.generate", "kind: input\ndepth: 2\nshape: { reverse: true }").Message.Should().Contain("count only");
        this.Failing("fixture.generate", "kind: bundle\nseed: 1").Message.Should().Contain("give path");
        this.Failing("fixture.generate", "kind: json\ncount: 2\ndepth: 2").Message.Should().Contain("at most one of");
        this.Failing("fixture.generate", "kind: json\nsize: 10 rules").Message.Should().Contain("not a byte size");
        this.Failing("fixture.generate", "kind: module\nshape: { guard: 'input.x' }").Message.Should().Contain("<value>");
        this.Failing("fixture.generate", "kind: module\nshape: { package: 42 }").Message.Should().Contain("shape.package must be a non-empty string");
        this.Failing("fixture.generate", "kind: module\nshape: { rule: false }").Message.Should().Contain("shape.rule must be a non-empty string");
        this.Failing("fixture.generate", "kind: module\nshape: { guard: [x] }").Message.Should().Contain("shape.guard must be a non-empty string");
    }

    [TestMethod]
    public void List_IsOrdinalAndSeparatorStable()
    {
        this.Begin();
        this.Step("fixture.writeFiles", "files: { beta/x.rego: a, alpha/y.rego: b, Zeta/z.rego: c }");

        var all = this.Step("fs.list", "path: .");
        var top = this.Step("fs.list", "path: .\nrecursive: false");

        ((List<object?>)all.Value("entries")!).Should().Equal("Zeta/z.rego", "alpha/y.rego", "beta/x.rego");
        all.Value("count").Should().Be(3L);
        ((List<object?>)top.Value("entries")!).Should().Equal("Zeta", "alpha", "beta");
        this.Step("fs.list", "path: missing").Value("count").Should().Be(0L);
        this.Failing("fs.list", "path: beta/x.rego").Message.Should().Contain("neither a folder nor a .tar.gz archive");
    }

    [TestMethod]
    public void Copy_FromCorpus_ReadsTheEmbeddedArchive_NotTheRepository()
    {
        // The repository root is an empty folder, so the corpus can only come from the embedded resource.
        this.run = this.NewRun(Directory.CreateDirectory(Path.Combine(this.root.Path, "empty-repo")).FullName);
        this.Begin();
        var archive = EmbeddedCorpus.ReadArchive(typeof(FileSystemDriver).Assembly, EmbeddedCorpus.CasesResource);
        var dir = archive.Keys.First()[..archive.Keys.First().IndexOf('/', StringComparison.Ordinal)];
        var expected = archive.Where(e => e.Key.StartsWith(dir + "/", StringComparison.Ordinal)).ToList();

        var copy = this.Step("fixture.copy", $"from: 'corpus:{dir}'\nto: cases");

        var destination = copy.Text("path")!;
        ((List<object?>)copy.Value("files")!).Should().Equal(expected.Select(e => (object?)e.Key[(dir.Length + 1)..]));
        foreach (var (key, bytes) in expected)
        {
            File.ReadAllBytes(Path.Combine(destination, key[(dir.Length + 1)..])).Should().Equal(bytes, key);
        }

        this.Step("fixture.copy", $"from: 'corpus:{expected[0].Key}'").Value("files").Should().BeEquivalentTo(new[] { Path.GetFileName(expected[0].Key) });
        this.Failing("fixture.copy", "from: 'corpus:no-such-dir'").Message.Should().Contain("names no file or directory");

        // A folder may be copied into the workspace root itself; a single file may not replace it.
        var intoRoot = this.Step("fixture.copy", $"from: 'corpus:{dir}'\nto: .");
        intoRoot.Text("path").Should().Be(this.Workspace);
        File.ReadAllBytes(Path.Combine(this.Workspace, expected[0].Key[(dir.Length + 1)..])).Should().Equal(expected[0].Value);
        this.Failing("fixture.copy", $"from: 'corpus:{expected[0].Key}'\nto: .").Message.Should().Contain("outside the case's workspaces");
    }

    [TestMethod]
    public void Copy_FromTheRepository_CopiesAFolderOrFile_AndRefusesAnEscape()
    {
        var repo = new TempDirFixture(this.root.Path);
        repo.WriteFile("testdata/fixture/b.json", "{}");
        repo.WriteFile("testdata/fixture/nested/a.rego", "package a\n");
        this.run = this.NewRun(repo.Path);
        this.Begin();

        var copy = this.Step("fixture.copy", "from: testdata/fixture");

        copy.Text("path").Should().EndWith($"{Path.DirectorySeparatorChar}fixture");
        ((List<object?>)copy.Value("files")!).Should().Equal("b.json", "nested/a.rego");
        File.ReadAllText(Path.Combine(copy.Text("path")!, "nested", "a.rego")).Should().Be("package a\n");
        ((List<object?>)this.Step("fixture.copy", "from: testdata/fixture/b.json\nto: c.json").Value("files")!).Should().Equal("c.json");
        this.Failing("fixture.copy", "from: ../outside").Message.Should().StartWith("fixture.copy:");
        this.Failing("fixture.copy", "from: testdata/missing").Message.Should().Contain("does not exist");

        Directory.CreateDirectory(repo.Combine("testdata/empty"));
        var empty = this.Step("fixture.copy", "from: testdata/empty");
        Directory.Exists(empty.Text("path")).Should().BeTrue("an empty folder is copied as an empty folder");
        ((List<object?>)empty.Value("files")!).Should().BeEmpty();
    }

    [TestMethod]
    public void Read_ReportsAnAbsentFile_AndParsesJsonAndYaml()
    {
        this.Begin();
        var absent = this.Step("fs.read", "path: none.json");
        absent.Value("exists").Should().Be(false);
        absent.Text("content").Should().BeEmpty();
        absent.Value("json").Should().BeNull();

        this.Step("fixture.writeFiles", "files: { d.json: '{\"a\": [1, 2.5]}', e.yaml: \"b: true\\n\", f.txt: \"one\\r\\ntwo\\n\" }");
        var json = this.Step("fs.read", "path: d.json");
        json.Value("exists").Should().Be(true);
        json.Map("json")!.List("a").Should().Equal(1L, 2.5);
        json.Text("sha256").Should().Be(EmbeddedCorpus.Sha256Hex(Encoding.UTF8.GetBytes("{\"a\": [1, 2.5]}")));
        json.Text("lastWriteTime").Should().NotBeEmpty();
        this.Step("fs.read", "path: e.yaml").Map("json")!.Value("b").Should().Be(true);
        var text = this.Step("fs.read", "path: f.txt");
        ((List<object?>)text.Value("lines")!).Should().Equal("one", "two");
        text.Value("json").Should().BeNull();
        text.Text("mode").Should().MatchRegex(OperatingSystem.IsWindows() ? "^$" : "^[0-7]{3}$");
        this.Failing("fs.read", "path: .").Message.Should().Contain("is a directory");
    }

    [TestMethod]
    public void Read_KeepsLargeIntegersExact()
    {
        this.Begin();
        this.Step("fixture.writeFiles", "files: { n.json: '{\"big\": 9007199254740993, \"min\": -9223372036854775808, \"f\": 0.5}' }");

        var json = this.Step("fs.read", "path: n.json").Map("json")!;

        json.Value("big").Should().BeOfType<long>().Which.Should().Be(9007199254740993L);
        json.Value("min").Should().Be(long.MinValue);
        json.Value("f").Should().Be(0.5);
    }

    [TestMethod]
    public void Mutate_ChangesTheFile_PerOp()
    {
        this.Begin();
        this.Step("fixture.writeFiles", "files: { f.txt: abcdef, g.txt: x }");
        this.Step("fs.mutate", "path: f.txt\nop: append\ncontent: gh").Value("ok").Should().Be(true);
        this.Step("fs.mutate", "path: f.txt\nop: replace\nfind: cd\ncontent: CD");
        this.Step("fs.read", "path: f.txt").Text("content").Should().Be("abCDefgh");
        this.Step("fs.mutate", "path: f.txt\nop: truncate");
        this.Step("fs.read", "path: f.txt").Text("content").Should().Be("abCD");
        this.Step("fs.mutate", "path: f.txt\nop: corrupt");
        File.ReadAllBytes(Path.Combine(this.Workspace, "f.txt"))[2].Should().Be((byte)('C' ^ 0xFF));
        this.Step("fs.mutate", "path: new/h.txt\nop: write\ncontent: hi");
        this.Step("fs.read", "path: new/h.txt").Text("content").Should().Be("hi");
        this.Step("fs.mutate", "path: g.txt\nop: delete");
        this.Step("fs.read", "path: g.txt").Value("exists").Should().Be(false);
        this.Step("fs.mutate", "path: new\nop: delete");
        Directory.Exists(Path.Combine(this.Workspace, "new")).Should().BeFalse();
    }

    [TestMethod]
    public void Mutate_FailsOnAMismatchedParameterOrAnImpossibleOp()
    {
        this.Begin();
        this.Step("fixture.writeFiles", "files: { f.txt: abc }");
        this.Failing("fs.mutate", "path: f.txt\nop: delete\ncontent: x").Message.Should().Contain("op delete does not take 'content'");
        this.Failing("fs.mutate", "path: f.txt\nop: replace\ncontent: x").Message.Should().Contain("op replace requires 'find'");
        this.Failing("fs.mutate", "path: f.txt\nop: replace\nfind: zz\ncontent: x").Message.Should().Contain("does not occur");
        this.Failing("fs.mutate", "path: gone.txt\nop: truncate").Message.Should().Contain("does not exist");
        this.Failing("fs.mutate", "path: gone.txt\nop: delete").Message.Should().Contain("does not exist");
        this.Failing("fs.mutate", "path: f.txt\nop: chmod\nmode: '9'").Message.Should().Contain("not an octal permission");
    }

    [TestMethod]
    public void Mutate_Rename_MovesAFileOrFolder_ToANewPathInTheWorkspace()
    {
        this.Begin();
        this.Step("fixture.writeFiles", "files: { f.txt: abc, d/a.rego: x, taken.txt: y }");

        this.Step("fs.mutate", "path: f.txt\nop: rename\ntarget: moved/g.txt").Value("ok").Should().Be(true);
        this.Step("fs.mutate", "path: d\nop: rename\ntarget: e");

        this.Step("fs.read", "path: f.txt").Value("exists").Should().Be(false);
        this.Step("fs.read", "path: moved/g.txt").Text("content").Should().Be("abc");
        ((List<object?>)this.Step("fs.list", "path: .").Value("entries")!).Should().Equal("e/a.rego", "moved/g.txt", "taken.txt");
        this.Failing("fs.mutate", "path: moved/g.txt\nop: rename").Message.Should().Contain("op rename requires 'target'");
        this.Failing("fs.mutate", "path: moved/g.txt\nop: rename\ntarget: taken.txt").Message.Should().Contain("already exists");
        this.Failing("fs.mutate", "path: moved/g.txt\nop: rename\ntarget: e").Message.Should().Contain("already exists");
        this.Failing("fs.mutate", "path: gone.txt\nop: rename\ntarget: x.txt").Message.Should().Contain("does not exist");
        this.Failing("fs.mutate", "path: moved/g.txt\nop: rename\ntarget: ../out.txt").Message.Should().Contain("outside the case's workspaces");
        this.Step("fs.read", "path: moved/g.txt").Text("content").Should().Be("abc", "a failed rename leaves the file where it was");
    }

    [TestMethod]
    public void Writes_ThroughALinkInTheWorkspace_FailAndLeaveTheTargetUntouched()
    {
        var outside = new TempDirFixture(this.root.Path);
        var probe = outside.WriteFile("owned-probe.txt", "original");
        this.Begin();
        CreateDirectoryLink(Path.Combine(this.Workspace, "linked"), outside.Path);

        this.Failing("fixture.writeFiles", "files: { linked/owned-probe.txt: owned }").Message.Should().Contain("goes through the link");
        this.Failing("fixture.writeFiles", "files: { new.txt: x }\ndir: linked").Message.Should().Contain("goes through the link");
        this.Failing("fs.mutate", "path: linked/owned-probe.txt\nop: write\ncontent: owned").Message.Should().Contain("goes through the link");
        this.Failing("fs.mutate", "path: linked/owned-probe.txt\nop: truncate").Message.Should().Contain("goes through the link");
        this.Failing("fixture.generate", "kind: json\npath: linked/gen.json").Message.Should().Contain("goes through the link");
        this.Failing("fs.mutate", "path: linked\nop: rename\ntarget: linked/inner").Message.Should().Contain("goes through the link");
        var corpusFile = EmbeddedCorpus.ReadArchive(typeof(FileSystemDriver).Assembly, EmbeddedCorpus.CasesResource).Keys.First();
        this.Failing("fixture.copy", $"from: 'corpus:{corpusFile}'\nto: linked/copied.yaml").Message.Should().Contain("goes through the link");
        this.Failing("fixture.copy", $"from: 'corpus:{corpusFile[..corpusFile.IndexOf('/', StringComparison.Ordinal)]}'\nto: linked")
            .Message.Should().Contain("goes through the link");

        // Reads follow the link; deleting it removes the link only.
        this.Step("fs.read", "path: linked/owned-probe.txt").Text("content").Should().Be("original");
        this.Step("fs.mutate", "path: linked\nop: delete");
        ((List<object?>)this.Step("case.end").Value("leaks")!).Should().BeEmpty();

        File.ReadAllText(probe).Should().Be("original");
        Directory.EnumerateFileSystemEntries(outside.Path).Should().ContainSingle();
    }

    [TestMethod]
    public void Mutate_Symlink_LinksAFolder_ReplacingAFileOrALink_AndNeverWritesThroughOne()
    {
        var outside = new TempDirFixture(this.root.Path);
        outside.WriteFile("keep.txt", "kept");
        this.Begin();
        this.Step("fixture.writeFiles", "files: { f.txt: a, d/a.txt: inside, out/x: old }");
        var link = Path.Combine(this.Workspace, "out", "x");

        // Replaces a file with a link to a folder outside the workspace (a junction on unprivileged Windows).
        this.Step("fs.mutate", $"path: out/x\nop: symlink\ntarget: '{outside.Path}'").Value("ok").Should().Be(true);
        new DirectoryInfo(link).Attributes.Should().HaveFlag(FileAttributes.ReparsePoint);
        this.Step("fs.read", "path: out/x/keep.txt").Text("content").Should().Be("kept");

        // Replaces that link; a relative target resolves against the workspace, not the link's folder.
        this.Step("fs.mutate", "path: out/x\nop: symlink\ntarget: d");
        this.Step("fs.read", "path: out/x/a.txt").Text("content").Should().Be("inside");

        this.Failing("fs.mutate", "path: d\nop: symlink\ntarget: f.txt").Message.Should().Contain("is a directory");
        this.Failing("fs.mutate", "path: out/x\nop: symlink").Message.Should().Contain("op symlink requires 'target'");
        this.Failing("fs.mutate", "path: out/x/inner\nop: symlink\ntarget: d").Message.Should().Contain("goes through the link");
        this.Failing("fs.mutate", "path: out/x/new.txt\nop: write\ncontent: x").Message.Should().Contain("goes through the link");
        this.Failing("fs.mutate", "path: ../escape\nop: symlink\ntarget: d").Message.Should().Contain("outside the case's workspaces");

        this.Step("fs.mutate", $"path: out/x\nop: symlink\ntarget: '{outside.Path}'");
        this.Step("fs.mutate", "path: out/x\nop: delete");
        ((List<object?>)this.Step("case.end").Value("leaks")!).Should().BeEmpty();
        Directory.EnumerateFileSystemEntries(outside.Path).Should().ContainSingle().Which.Should().EndWith("keep.txt");
    }

    [TestMethod]
    public void Mutate_Symlink_IntoAFolderThatDoesNotExistYet_CreatesItAndPlantsTheLink()
    {
        this.Begin();
        this.Step("fixture.writeFiles", "files: { outside/keep.txt: kept }");
        var link = Path.Combine(this.Workspace, "out", "x");
        Directory.Exists(Path.Combine(this.Workspace, "out")).Should().BeFalse();

        this.Step("fs.mutate", "path: out/x\nop: symlink\ntarget: outside").Value("ok").Should().Be(true);

        new DirectoryInfo(link).Attributes.Should().HaveFlag(FileAttributes.ReparsePoint, "a symlink, or a junction on Windows without symlink privilege");
        this.Step("fs.read", "path: out/x/keep.txt").Text("content").Should().Be("kept");
        Directory.EnumerateFileSystemEntries(Path.Combine(this.Workspace, "outside")).Should().ContainSingle().Which.Should().EndWith("keep.txt");
        var workspace = this.Workspace;
        ((List<object?>)this.Step("case.end").Value("leaks")!).Should().BeEmpty();
        Directory.Exists(workspace).Should().BeFalse("case.end deletes the workspace without following the link");
    }

    [TestMethod]
    public void Mutate_Symlink_LinksAFile_OrFailsClearlyWithoutTheWindowsPrivilege()
    {
        this.Begin();
        this.Step("fixture.writeFiles", "files: { t.txt: target, sub/t.txt: wrong, sub/l.txt: old }");
        if (!CanCreateFileSymlink(this.root.Path))
        {
            this.Failing("fs.mutate", "path: sub/l.txt\nop: symlink\ntarget: t.txt").Message.Should().Contain("op symlink needs symlink privilege on Windows");
            return;
        }

        this.Step("fs.mutate", "path: sub/l.txt\nop: symlink\ntarget: t.txt");
        new FileInfo(Path.Combine(this.Workspace, "sub", "l.txt")).LinkTarget.Should().Be(Path.Combine(this.Workspace, "t.txt"));
        this.Step("fs.read", "path: sub/l.txt").Text("content").Should().Be("target");
        this.Failing("fs.mutate", "path: sub/l.txt\nop: write\ncontent: x").Message.Should().Contain("goes through the link");
    }

    [TestMethod]
    public void Mutate_Chmod_SetsTheMode_OrFailsWhereTheOsCannot()
    {
        this.Begin();
        this.Step("fixture.writeFiles", "files: { f.txt: abc }");
        if (OperatingSystem.IsWindows())
        {
            this.Failing("fs.mutate", "path: f.txt\nop: chmod\nmode: '444'").Message.Should().Contain("not supported on Windows");
            return;
        }

        this.Step("fs.mutate", "path: f.txt\nop: chmod\nmode: '444'");
        this.Step("fs.read", "path: f.txt").Text("mode").Should().Be("444");
    }

    [TestMethod]
    public void Mutate_Chmod_AcceptsAFolder()
    {
        this.Begin();
        this.Step("fixture.writeFiles", "files: { ro-dir/a.txt: abc }");
        if (OperatingSystem.IsWindows())
        {
            this.Failing("fs.mutate", "path: ro-dir\nop: chmod\nmode: '555'").Message.Should().Contain("not supported on Windows");
            return;
        }

        var folder = Path.Combine(this.Workspace, "ro-dir");
        this.Step("fs.mutate", "path: ro-dir\nop: chmod\nmode: '555'");
        ((int)File.GetUnixFileMode(folder) & 0x1FF).Should().Be(Convert.ToInt32("555", 8));
        this.Step("fs.mutate", "path: ro-dir\nop: chmod\nmode: '755'");
        ((int)File.GetUnixFileMode(folder) & 0x1FF).Should().Be(Convert.ToInt32("755", 8));
        this.Failing("fs.mutate", "path: gone-dir\nop: chmod\nmode: '755'").Message.Should().Contain("does not exist");
        ((List<object?>)this.Step("case.end").Value("leaks")!).Should().BeEmpty();
    }

    [TestMethod]
    public void Mutate_Lock_HoldsTheFileUntilCaseEnd()
    {
        this.Begin();
        var path = this.Step("fixture.writeFiles", "files: { f.txt: abc }").List("paths")![0] as string;
        this.Step("fs.mutate", "path: f.txt\nop: lock");
        if (OperatingSystem.IsWindows())
        {
            var open = () => File.ReadAllBytes(path!);
            open.Should().Throw<IOException>();
        }

        ((List<object?>)this.Step("case.end").Value("leaks")!).Should().BeEmpty();
        Directory.Exists(Path.GetDirectoryName(path)).Should().BeFalse();
    }

    private string Workspace => FileSystemDriver.For(this.Request("case.begin")).Workspaces[^1];

    private AcceptanceRun NewRun(string repoRoot) => new(repoRoot, Path.Combine(repoRoot, "packages"), this.root.Path);

    private ActionRequest Request(string action, string yaml = "") => FakeActionRequest.For(action, yaml, this.run);

    private void Begin()
    {
        this.Step("case.begin");
        this.Step("fixture.workspace");
    }

    private OrderedMap Step(string action, string yaml = "")
    {
        var capture = (OrderedMap)Handlers[action](this.Request(action, yaml))!;
        if (action.StartsWith("fixture.", StringComparison.Ordinal) || action.StartsWith("fs.", StringComparison.Ordinal))
        {
            CatalogShape.AssertMatches(action, capture);
        }

        return capture;
    }

    private ActionException Failing(string action, string yaml)
    {
        var act = () => Handlers[action](this.Request(action, yaml));
        var failure = act.Should().Throw<ActionException>().Which;
        failure.Reason.Should().Be("action");
        return failure;
    }

    // Whether this process may create a file symbolic link (always off Windows; on Windows, with the privilege or Developer Mode).
    private static bool CanCreateFileSymlink(string dir)
    {
        var probe = Path.Combine(dir, $"symlink-probe-{Guid.NewGuid():N}");
        try
        {
            File.CreateSymbolicLink(probe, Path.Combine(dir, "absent"));
            File.Delete(probe);
            return true;
        }
        catch (IOException) when (OperatingSystem.IsWindows())
        {
            return false;
        }
    }

    // A junction on Windows (no privilege needed), a symbolic link elsewhere.
    private static void CreateDirectoryLink(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "/c", "mklink", "/J", link, target })
        {
            start.ArgumentList.Add(arg);
        }

        using var mklink = System.Diagnostics.Process.Start(start)!;
        var error = mklink.StandardError.ReadToEnd();
        mklink.StandardOutput.ReadToEnd();
        mklink.WaitForExit();
        mklink.ExitCode.Should().Be(0, error);
        new DirectoryInfo(link).Attributes.Should().HaveFlag(FileAttributes.ReparsePoint);
    }
}
