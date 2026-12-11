// -----------------------------------------------------------------------
// <copyright file="HarnessBaselineCapture.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;
using OpaNet.TestFixtures.Designer;

/// <summary>
/// Capture tooling for the preservation baselines of the <see cref="DesignerHostFactory"/> move (architecture 9.5, move
/// <c>H4-designer-host-factory</c>). On the gate it writes every baseline file into a <see cref="TempDirFixture"/> and
/// proves the capture is deterministic; off-gate, with <see cref="CaptureDirectoryVariable"/> set, it writes the same
/// files into that directory for <c>testdata/harness-baselines/designer-host/</c>. Marked
/// <see cref="BaselineInfrastructureAttribute"/> so it never appears in the moved-test inventory it writes.
/// </summary>
[TestClass]
[BaselineInfrastructure]
public sealed class HarnessBaselineCapture
{
    /// <summary>Directory that receives the baselines off-gate; no workflow sets it, so the gate writes to a temp directory.</summary>
    public const string CaptureDirectoryVariable = "OPANET_CAPTURE_BASELINES";

    /// <summary>The behaviour baseline: <see cref="DesignerHostBehaviorProbe"/> run against the pre-move factory.</summary>
    public const string BehaviorFile = "designer-host-factory-behavior.v1.txt";

    /// <summary>The exact bytes of the pre-move factory source.</summary>
    public const string SourceFile = "designer-host-factory.premove.cs.txt";

    /// <summary>
    /// The public surface of the factory and of the types its members expose that move with it, written by
    /// <see cref="DescribeApi"/> so the moved types carry <see cref="MovedNamespace"/> instead of their namespace.
    /// </summary>
    public const string ApiFile = "designer-host-factory-api.v1.txt";

    /// <summary>
    /// Stands in for the namespace of every moved type in <see cref="ApiFile"/>. The move changes the factory's
    /// <c>namespace</c> line, so a namespace-qualified surface would differ on every line; with this placeholder the API
    /// baseline still compares as raw bytes after the move (architecture 9.5, tech-spec S-8 (1)).
    /// </summary>
    public const string MovedNamespace = "<ns>";

    /// <summary>The test inventory of this assembly, without infrastructure classes.</summary>
    public const string InventoryFile = "moved-test-inventory.v1.txt";

    /// <summary>
    /// The repository-relative path of the file that moves, as it was before the move: the provenance that
    /// <c>baselines.meta.json</c> <c>movedPaths</c> records. A replay at the capture commit runs that commit's own code.
    /// </summary>
    public const string MovedSourcePath = "tests/OpaNet.Designer.Host.Tests/DesignerHostFactory.cs";

    /// <summary>The repository-relative path of the factory source today, which <see cref="SourcePath"/> reads (D-33 (c)).</summary>
    public const string CurrentSourcePath = "tests/OpaNet.TestFixtures.Designer/DesignerHostFactory.cs";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Gets the baseline files this capture writes, in write order.</summary>
    public static IReadOnlyList<string> Files { get; } = [BehaviorFile, SourceFile, ApiFile, InventoryFile];

    /// <summary>
    /// Gets <see cref="DesignerHostFactory"/> and every type its public or protected members expose that is declared in
    /// this assembly (so moves with it). Framework and product types (<c>WebApplicationFactory&lt;Program&gt;</c>,
    /// <c>WebSocket</c>, <c>IServiceCollection</c>, ...) do not move; describing them would tie the baseline to the
    /// runtime patch and the designer product instead of to the move. They still appear in the member signatures.
    /// </summary>
    public static IReadOnlyList<Type> MovedTypes { get; } = ExposedTypes(typeof(DesignerHostFactory));

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task CaptureDesignerHostFactoryBaselines()
    {
        using var scratch = new TempDirFixture();
        var requested = Environment.GetEnvironmentVariable(CaptureDirectoryVariable);
        var target = string.IsNullOrWhiteSpace(requested) ? scratch.Combine("capture") : Path.GetFullPath(requested);
        var rerun = scratch.Combine("rerun");

        await WriteBaselinesAsync(target);
        await WriteBaselinesAsync(rerun);

        var problems = new List<string>();
        foreach (var file in Files)
        {
            var first = Path.Combine(target, file);
            var second = Path.Combine(rerun, file);
            if (!File.Exists(first) || !File.Exists(second))
            {
                problems.Add($"{file}: not written");
                continue;
            }

            var bytes = File.ReadAllBytes(first);
            if (bytes.Length == 0)
            {
                problems.Add($"{file}: empty");
                continue;
            }

            var comparison = GoldenComparer.Compare(bytes, File.ReadAllBytes(second), []);
            if (!comparison.Match)
            {
                problems.Add($"{file}: differs between two consecutive runs: {comparison.Diff}");
                continue;
            }

            this.TestContext.WriteLine($"baseline.{file} bytes={bytes.Length} sha256={Convert.ToHexStringLower(SHA256.HashData(bytes))}");
        }

        this.TestContext.WriteLine($"baseline.directory={(string.IsNullOrWhiteSpace(requested) ? "<temp>" : target)}");
        Assert.AreEqual(0, problems.Count, string.Join(Environment.NewLine, problems));
    }

    [TestMethod]
    public void ApiBaselineIsNamespaceNeutral()
    {
        var text = DescribeApi(MovedTypes);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.IsTrue(lines.Length > 0, "the API baseline is empty");
        foreach (var ns in MovedTypes.Select(t => t.Namespace).OfType<string>().Distinct())
        {
            Assert.IsFalse(text.Contains(ns + ".", StringComparison.Ordinal), $"the API baseline still names the moved namespace {ns}:\n{text}");
        }

        Assert.IsTrue(lines.All(l => l.StartsWith(MovedNamespace + ".", StringComparison.Ordinal)), $"a described type is not written as {MovedNamespace}.<name>:\n{text}");
        CollectionAssert.AreEqual(lines.Order(StringComparer.Ordinal).ToArray(), lines, "the API baseline is not ordinal-sorted");
        StringAssert.Contains(
            text,
            $"{MovedNamespace}.{nameof(DesignerHostFactory)}: type public sealed class : Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<OpaNet.Rego.Designer.Program>",
            "types that do not move keep their namespaces");
    }

    /// <summary>
    /// Writes every baseline file into <paramref name="directory"/>. The behaviour probe runs under its own
    /// <see cref="TempDirFixture"/>; text files are UTF-8 without BOM with <c>\n</c> line ends, and the source baseline
    /// is a byte copy of <see cref="MovedSourcePath"/>.
    /// </summary>
    public static async Task WriteBaselinesAsync(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory.CreateDirectory(directory);

        using (var probeRoot = new TempDirFixture())
        {
            await File.WriteAllTextAsync(Path.Combine(directory, BehaviorFile), await DesignerHostBehaviorProbe.DescribeAsync(probeRoot.Path), Utf8NoBom);
        }

        File.Copy(SourcePath(), Path.Combine(directory, SourceFile), overwrite: true);
        await File.WriteAllTextAsync(Path.Combine(directory, ApiFile), DescribeApi(MovedTypes), Utf8NoBom);
        await File.WriteAllTextAsync(Path.Combine(directory, InventoryFile), TestInventory.Describe(typeof(HarnessBaselineCapture).Assembly), Utf8NoBom);
    }

    /// <summary>
    /// Returns <see cref="ApiSurface.Describe"/> of <paramref name="movedTypes"/> with every reference to a moved type
    /// written as <see cref="MovedNamespace"/><c>.Name</c> instead of <c>Namespace.Name</c>, so the text does not depend
    /// on the namespace the moved file declares. Only the moved types are rewritten: framework, product and fixture
    /// types keep their namespaces, so a moved type that starts exposing a different type still changes the text. The
    /// capture writes this text; the post-move comparison must call this method too.
    /// </summary>
    public static string DescribeApi(IEnumerable<Type> movedTypes)
    {
        ArgumentNullException.ThrowIfNull(movedTypes);
        var types = movedTypes.ToList();

        // Nested types are formatted Namespace.Outer+Inner, so rewriting the outermost type covers them.
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            var outer = type;
            while (outer.DeclaringType is { } parent)
            {
                outer = parent;
            }

            var tick = outer.Name.IndexOf('`', StringComparison.Ordinal);
            var name = tick < 0 ? outer.Name : outer.Name[..tick];
            names[string.IsNullOrEmpty(outer.Namespace) ? name : outer.Namespace + "." + name] = name;
        }

        var text = ApiSurface.Describe(types);
        if (names.Count == 0)
        {
            return text;
        }

        // A whole qualified name only: not the tail of a longer qualified name and not the head of a longer type name or
        // namespace. Longer names are tried first so one moved name that prefixes another cannot cut it short.
        var alternatives = names.Keys.OrderByDescending(k => k.Length).ThenBy(k => k, StringComparer.Ordinal).Select(Regex.Escape);
        var pattern = new Regex(@"(?<![\w.])(?:" + string.Join("|", alternatives) + @")(?![\w.])", RegexOptions.CultureInvariant);
        var lines = pattern.Replace(text, m => MovedNamespace + "." + names[m.Value])
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Order(StringComparer.Ordinal);

        var builder = new StringBuilder();
        foreach (var line in lines)
        {
            builder.Append(line).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>
    /// Returns the absolute path of <see cref="CurrentSourcePath"/> in the checkout this assembly was built from (the
    /// nearest ancestor of the test output directory that holds <c>OpaNet.sln</c>).
    /// </summary>
    public static string SourcePath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpaNet.sln")))
            {
                var path = Path.Combine([dir.FullName, .. CurrentSourcePath.Split('/')]);
                return File.Exists(path)
                    ? path
                    : throw new FileNotFoundException($"The factory source {CurrentSourcePath} is missing under {dir.FullName}.", path);
            }
        }

        throw new DirectoryNotFoundException($"No OpaNet.sln above {AppContext.BaseDirectory}; the capture must run from a repository checkout.");
    }

    /// <summary>
    /// Returns <paramref name="root"/> followed by every type declared in its assembly that its public or protected
    /// members, base type, interfaces or visible nested types expose (transitively, including generic arguments,
    /// element types and declaring types of nested types), ordinal by full name after <paramref name="root"/>.
    /// </summary>
    public static IReadOnlyList<Type> ExposedTypes(Type root)
    {
        ArgumentNullException.ThrowIfNull(root);
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        var assembly = root.Assembly;
        var found = new HashSet<Type> { root };
        var pending = new Queue<Type>([root]);
        while (pending.TryDequeue(out var type))
        {
            var signature = new List<Type>();
            if (type.BaseType is { } baseType)
            {
                signature.Add(baseType);
            }

            signature.AddRange(type.GetInterfaces());
            signature.AddRange(type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Where(n => n.IsNestedPublic || n.IsNestedFamily || n.IsNestedFamORAssem));
            foreach (var member in type.GetMembers(Declared))
            {
                switch (member)
                {
                    case MethodBase method when method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly:
                        signature.AddRange(method.GetParameters().Select(p => p.ParameterType));
                        if (method is MethodInfo info)
                        {
                            signature.Add(info.ReturnType);
                        }

                        break;
                    case PropertyInfo property when property.GetAccessors(nonPublic: true).Any(a => a.IsPublic || a.IsFamily || a.IsFamilyOrAssembly):
                        signature.Add(property.PropertyType);
                        break;
                    case FieldInfo field when field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly:
                        signature.Add(field.FieldType);
                        break;
                    case EventInfo @event when @event.GetAddMethod(nonPublic: true) is { } add && (add.IsPublic || add.IsFamily || add.IsFamilyOrAssembly):
                        signature.Add(@event.EventHandlerType!);
                        break;
                }
            }

            foreach (var exposed in signature.SelectMany(Flatten))
            {
                if (exposed.Assembly == assembly && found.Add(exposed))
                {
                    pending.Enqueue(exposed);
                }
            }
        }

        return [root, .. found.Where(t => t != root).OrderBy(t => t.FullName, StringComparer.Ordinal)];
    }

    // The named types a signature type is built from: element types, generic arguments and declaring types.
    private static IEnumerable<Type> Flatten(Type type)
    {
        if (type.HasElementType)
        {
            return Flatten(type.GetElementType()!);
        }

        if (type.IsGenericParameter)
        {
            return [];
        }

        var definition = type.IsGenericType && !type.IsGenericTypeDefinition ? type.GetGenericTypeDefinition() : type;
        var parts = new List<Type> { definition };
        if (type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            parts.AddRange(type.GetGenericArguments().SelectMany(Flatten));
        }

        for (var parent = definition.DeclaringType; parent is not null; parent = parent.DeclaringType)
        {
            parts.Add(parent);
        }

        return parts;
    }
}
