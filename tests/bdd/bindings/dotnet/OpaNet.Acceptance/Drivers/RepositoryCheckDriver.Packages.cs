// -----------------------------------------------------------------------
// <copyright file="RepositoryCheckDriver.Packages.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Xml.Linq;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <content>The <c>packages</c> check.</content>
public sealed partial class RepositoryCheckDriver
{
    /// <summary>The target framework every package carries its binaries for (<c>verify-packages.ps1 -TargetFramework</c>).</summary>
    public const string PackageTargetFramework = "net10.0";

    /// <summary>The tool package (<c>verify-packages.ps1 -ToolPackageId</c>).</summary>
    public const string ToolPackageId = "OpaNet.Cli";

    /// <summary>The tool command (<c>verify-packages.ps1 -ToolCommandName</c>).</summary>
    public const string ToolCommandName = "opanet";

    // packages: with args.packagesDirectory (or any of expectedPackageId, version, onlySource), the verify-packages.ps1
    // expectations over each .nupkg there; otherwise targetFrameworkAttribute and forbiddenOutput check the engine's
    // own build (the product assemblies the harness loads and the src projects' target frameworks).
    private List<OrderedMap> Packages(StepReader step, OrderedMap args)
    {
        OnlyArgs(step, "packages", args, "packagesDirectory", "expectedPackageId", "version", "onlySource", "targetFrameworkAttribute", "forbiddenOutput");
        var framework = ArgText(step, args, "targetFrameworkAttribute");
        var forbidden = ArgText(step, args, "forbiddenOutput");
        if (args.Keys.Any(k => k is "packagesDirectory" or "expectedPackageId" or "version" or "onlySource"))
        {
            return this.PackageFolder(step, args, framework, forbidden);
        }

        if (framework is null && forbidden is null)
        {
            throw step.Fail("check 'packages': give args.packagesDirectory, or args.targetFrameworkAttribute / args.forbiddenOutput for the engine build");
        }

        return this.EngineBuild(framework, forbidden);
    }

    private List<OrderedMap> PackageFolder(StepReader step, OrderedMap args, string? framework, string? forbidden)
    {
        var relative = ArgText(step, args, "packagesDirectory") ?? "./packages";
        string directory;
        try
        {
            directory = RepoPath.Resolve(this.root, relative);
        }
        catch (ArgumentException e)
        {
            throw step.Fail($"check 'packages': {e.Message}");
        }

        var expected = (ArgList(step, args, "expectedPackageId") ?? [])
            .SelectMany(v => v.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries)).ToList();
        var version = ArgText(step, args, "version");
        var onlySource = args.Value("onlySource") switch
        {
            null => false,
            bool value => value,
            var other => throw step.Fail($"args.onlySource must be true or false, not {other}"),
        };
        if (!Directory.Exists(directory))
        {
            return [Finding(("file", relative), ("message", $"packages directory '{relative}' does not exist"))];
        }

        var findings = new List<OrderedMap>();
        void Add(string file, string message) => findings.Add(Finding(("file", file), ("message", message)));
        var packages = Directory.EnumerateFiles(directory, "*.nupkg")
            .Where(f => !f.EndsWith(".symbols.nupkg", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal).ToList();
        if (packages.Count == 0)
        {
            Add(relative, $"no .nupkg found in '{relative}'");
        }

        var found = new Dictionary<string, List<(string File, string[] Dependencies)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var package in packages)
        {
            var name = Path.GetFileName(package);
            using var archive = ZipFile.OpenRead(package);
            var nuspecs = archive.Entries.Where(e => !e.FullName.Contains('/', StringComparison.Ordinal) && e.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase)).ToList();
            if (nuspecs.Count != 1)
            {
                Add(name, $"{name} has {nuspecs.Count} root .nuspec entries; expected 1");
                continue;
            }

            var nuspec = Load(nuspecs[0]);
            var metadata = nuspec.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "metadata");
            var id = metadata?.Elements().FirstOrDefault(e => e.Name.LocalName == "id")?.Value.Trim();
            if (string.IsNullOrEmpty(id))
            {
                Add(name, $"{name} has no package id in its .nuspec");
                continue;
            }

            var dependencies = nuspec.Descendants().Where(e => e.Name.LocalName == "dependency")
                .Select(e => (string?)e.Attribute("id")).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            (found.TryGetValue(id, out var list) ? list : found[id] = []).Add((name, dependencies));
            var entries = archive.Entries.Select(e => e.FullName).ToHashSet(StringComparer.Ordinal);
            if (string.Equals(id, ToolPackageId, StringComparison.Ordinal))
            {
                var toolDirectory = $"tools/{PackageTargetFramework}/any";
                if (!entries.Contains($"{toolDirectory}/{id}.dll"))
                {
                    Add(name, $"{name} (tool {id}) is missing {toolDirectory}/{id}.dll");
                }

                foreach (var message in ToolSettingsFindings(archive, name, toolDirectory))
                {
                    Add(name, message);
                }
            }
            else if (!entries.Contains($"lib/{PackageTargetFramework}/{id}.dll"))
            {
                Add(name, $"{name} (library {id}) is missing lib/{PackageTargetFramework}/{id}.dll");
            }

            var actualVersion = metadata!.Elements().FirstOrDefault(e => e.Name.LocalName == "version")?.Value.Trim();
            if (version is not null && !string.Equals(actualVersion, version, StringComparison.OrdinalIgnoreCase))
            {
                Add(name, $"{name} has version '{actualVersion}'; expected '{version}'");
            }

            if (forbidden is not null && entries.FirstOrDefault(e => e.Split('/').Contains(forbidden, StringComparer.OrdinalIgnoreCase)) is { } output)
            {
                Add(name, $"{name} carries {forbidden} output ({output})");
            }

            // Only the package's own assembly and OpaNet* product assemblies: the tool package bundles its third-party
            // dependencies (some netstandard), which do not carry the engine's TargetFrameworkAttribute.
            if (framework is not null)
            {
                foreach (var dll in archive.Entries.Where(e => e.FullName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && IsProductAssembly(e.Name, id)))
                {
                    using var stream = new MemoryStream();
                    using (var source = dll.Open())
                    {
                        source.CopyTo(stream);
                    }

                    stream.Position = 0;
                    var actual = TargetFrameworkOf(stream);
                    if (!string.Equals(actual, framework, StringComparison.Ordinal))
                    {
                        Add(name, $"{name} {dll.FullName} targets '{actual ?? "(no TargetFrameworkAttribute)"}'; expected '{framework}'");
                    }
                }
            }
        }

        foreach (var id in expected)
        {
            if (!found.TryGetValue(id, out var list))
            {
                Add(relative, $"no package for expected id '{id}' in '{relative}'");
            }
            else if (list.Count != 1)
            {
                Add(relative, $"expected one package for '{id}'; found {list.Count}: {string.Join(", ", list.Select(p => p.File))}");
            }
        }

        // As the only source the folder is a feed: other packages may sit beside the expected ones, but every
        // dependency of those must be in it. Otherwise it is the pack output: exactly the expected set.
        if (onlySource)
        {
            var roots = expected.Count > 0 ? expected.Where(found.ContainsKey) : found.Keys;
            foreach (var (file, dependencies) in roots.SelectMany(id => found[id]))
            {
                foreach (var dependency in dependencies.Where(d => !found.ContainsKey(d)))
                {
                    Add(file, $"{file} depends on '{dependency}', which '{relative}' does not hold (onlySource)");
                }
            }
        }
        else if (expected.Count > 0)
        {
            foreach (var (id, list) in found.Where(p => !expected.Contains(p.Key, StringComparer.OrdinalIgnoreCase)))
            {
                Add(relative, $"unexpected package '{id}' ({string.Join(", ", list.Select(p => p.File))}) in '{relative}'");
            }
        }

        return findings;
    }

    private static bool IsProductAssembly(string fileName, string packageId)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        return string.Equals(name, packageId, StringComparison.OrdinalIgnoreCase)
            || name == "OpaNet" || name.StartsWith("OpaNet.", StringComparison.Ordinal);
    }

    private static IEnumerable<string> ToolSettingsFindings(ZipArchive archive, string name, string toolDirectory)
    {
        var path = $"{toolDirectory}/DotnetToolSettings.xml";
        if (archive.GetEntry(path) is not { } entry)
        {
            yield return $"{name} is missing {path}";
            yield break;
        }

        var commands = Load(entry).Root?.Elements().Where(e => e.Name.LocalName == "Commands")
            .SelectMany(e => e.Elements().Where(c => c.Name.LocalName == "Command")).ToList() ?? [];
        if (commands.Count != 1)
        {
            yield return $"{name} {path}: expected exactly one Commands/Command element, found {commands.Count}";
            yield break;
        }

        foreach (var (attribute, expected) in new[] { ("Name", ToolCommandName), ("EntryPoint", ToolPackageId + ".dll"), ("Runner", "dotnet") })
        {
            var actual = (string?)commands[0].Attribute(attribute);
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                yield return $"{name} {path}: Command {attribute} is '{actual}'; expected '{expected}'";
            }
        }
    }

    // The engine build (CPT-002): each product assembly the harness loads carries the TargetFrameworkAttribute, and no
    // src project targets, or has built, the forbidden framework.
    private List<OrderedMap> EngineBuild(string? framework, string? forbidden)
    {
        var findings = new List<OrderedMap>();
        if (framework is not null)
        {
            var folder = Path.GetDirectoryName(ProductLoadContext.Shared.BridgePath)!;
            var engine = Directory.EnumerateFiles(folder, "OpaNet*.dll").Order(StringComparer.Ordinal)
                .Where(f => Path.GetFileNameWithoutExtension(f) is var n && (n == "OpaNet" || n.StartsWith("OpaNet.", StringComparison.Ordinal))
                    && !n.StartsWith("OpaNet.Acceptance", StringComparison.Ordinal) && !n.StartsWith("OpaNet.Conformance", StringComparison.Ordinal)
                    && n != "OpaNet.TestFixtures")
                .ToList();
            foreach (var missing in ApiAssemblyNames.Where(n => !engine.Any(f => Path.GetFileNameWithoutExtension(f) == n)))
            {
                findings.Add(Finding(("file", missing + ".dll"), ("message", $"the engine assembly {missing}.dll is not in the product folder")));
            }

            foreach (var file in engine)
            {
                using var stream = File.OpenRead(file);
                var actual = TargetFrameworkOf(stream);
                if (!string.Equals(actual, framework, StringComparison.Ordinal))
                {
                    findings.Add(Finding(("file", Path.GetFileName(file)), ("message", $"targets '{actual ?? "(no TargetFrameworkAttribute)"}'; expected '{framework}'")));
                }
            }
        }

        if (forbidden is not null)
        {
            var src = RepoPath.Resolve(this.root, "src");
            var projects = Directory.Exists(src) ? Directory.EnumerateFiles(src, "*.csproj", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList() : [];
            foreach (var project in projects)
            {
                var file = Relative(this.root, project);
                var frameworks = Load(project).Descendants().Where(e => e.Name.LocalName is "TargetFramework" or "TargetFrameworks")
                    .SelectMany(e => e.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();
                if (frameworks.Count == 0)
                {
                    findings.Add(Finding(("file", file), ("message", "the project does not override TargetFrameworks, so it inherits Directory.Build.props' net462;net10.0 (C-20)")));
                }
                else if (frameworks.Contains(forbidden, StringComparer.OrdinalIgnoreCase))
                {
                    findings.Add(Finding(("file", file), ("message", $"the project targets {forbidden}")));
                }

                foreach (var output in new[] { "bin", "obj" }.Select(d => Path.Combine(Path.GetDirectoryName(project)!, d)).Where(Directory.Exists)
                    .SelectMany(d => Directory.EnumerateDirectories(d, forbidden, SearchOption.AllDirectories)))
                {
                    findings.Add(Finding(("file", Relative(this.root, output)), ("message", $"build output for {forbidden}")));
                }
            }
        }

        return findings;
    }

    private static XDocument Load(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    private static XDocument Load(string path)
    {
        using var stream = File.OpenRead(path);
        return XDocument.Load(stream);
    }

    // The TargetFrameworkAttribute argument of an assembly, read from its metadata without loading it.
    private static string? TargetFrameworkOf(Stream image)
    {
        using var pe = new PEReader(image, PEStreamOptions.LeaveOpen);
        if (!pe.HasMetadata)
        {
            return null;
        }

        var metadata = pe.GetMetadataReader();
        if (!metadata.IsAssembly)
        {
            return null;
        }

        foreach (var handle in metadata.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attribute = metadata.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != HandleKind.MemberReference
                || metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent is not { Kind: HandleKind.TypeReference } parent)
            {
                continue;
            }

            var type = metadata.GetTypeReference((TypeReferenceHandle)parent);
            if (metadata.GetString(type.Namespace) == "System.Runtime.Versioning" && metadata.GetString(type.Name) == "TargetFrameworkAttribute")
            {
                var blob = metadata.GetBlobReader(attribute.Value);
                blob.ReadUInt16();
                return blob.ReadSerializedString();
            }
        }

        return null;
    }
}
