// -----------------------------------------------------------------------
// <copyright file="AcceptanceDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// Base of the drivers that do the work behind the <c>OpaNetActions</c> handlers (AD-13). A handler stays thin:
/// it reads its parameters with <see cref="StepReader.For(Bdd.Suite.Actions.ActionRequest, string?)"/>, calls a
/// driver built with the case's <see cref="AcceptanceCase"/> and <see cref="ServiceSeams"/>, and returns the
/// driver's <see cref="CaptureBuilder.Build"/>. Because a driver takes no <c>ActionRequest</c> plumbing beyond the
/// <see cref="StepReader"/>, it is unit-testable with a fake request and the default seams.
/// </summary>
public abstract class AcceptanceDriver
{
    /// <summary>Initializes a new instance of the <see cref="AcceptanceDriver"/> class.</summary>
    /// <param name="context">The case the driver works for.</param>
    /// <param name="seams">The deterministic services the driver hands the product.</param>
    protected AcceptanceDriver(AcceptanceCase context, ServiceSeams seams)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(seams);
        this.Case = context;
        this.Seams = seams;
    }

    /// <summary>Gets the case the driver works for; its resources are released at <c>case.end</c>.</summary>
    public AcceptanceCase Case { get; }

    /// <summary>Gets the deterministic services.</summary>
    public ServiceSeams Seams { get; }

    /// <summary>
    /// Resolves a path a step gives: an absolute path as is, a relative one against the case's most recent workspace
    /// (<see cref="AcceptanceCase.Workspace"/>).
    /// </summary>
    /// <param name="step">The step, for the error message.</param>
    /// <param name="name">The parameter the path came from.</param>
    /// <param name="path">The path.</param>
    /// <returns>The full path.</returns>
    /// <exception cref="Bdd.Suite.Actions.ActionException">The path is relative and the case has no workspace.</exception>
    protected string ResolvePath(StepReader step, string name, string path)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (Path.IsPathRooted(path))
        {
            return path;
        }

        var workspace = this.Case.Workspace
            ?? throw step.Fail($"parameter '{name}' is the relative path '{path}', but the case has no fixture.workspace");
        return Path.GetFullPath(Path.Combine(workspace, path));
    }

    /// <summary>
    /// Reads a <c>regoVersion</c> parameter: 1 or 2, defaulting to the product's V2. Rego v0 fails the step: OpaNet
    /// parses v1 and v2 only.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <returns>1 or 2.</returns>
    protected static int RegoVersion(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return step.Int32("regoVersion") switch
        {
            null => 2,
            1 => 1,
            2 => 2,
            var other => throw step.Fail($"parameter 'regoVersion' is {other}; OpaNet parses Rego v1 and v2 only"),
        };
    }

    /// <summary>
    /// Reads <c>modules</c> (file name to source) and <c>modulePaths</c> (workspace files). A module path is named as
    /// given, except that an absolute path inside the case's workspace is named by its workspace-relative path, as
    /// <c>opa</c> names a module by the path it was loaded from (POL-008).
    /// </summary>
    protected List<ModuleSource> ReadModules(StepReader step)
    {
        var modules = new List<ModuleSource>();
        if (step.Map("modules") is { } map)
        {
            foreach (var name in map.Keys)
            {
                modules.Add(new ModuleSource(name, map.Value(name) as string
                    ?? throw step.Fail($"parameter 'modules.{name}' must be the module's Rego source")));
            }
        }

        foreach (var path in step.TextList("modulePaths") ?? [])
        {
            var full = this.ResolvePath(step, "modulePaths", path);
            if (Directory.Exists(full))
            {
                // As opa's loader: every .rego file below the folder, named by the folder path plus its relative path
                // (D-17 (g), first reached by CMP-004 in Stage 4.4). Links are not followed.
                var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
                var files = Directory.EnumerateFiles(full, "*.rego", options)
                    .Select(file => Path.GetRelativePath(full, file).Replace('\\', '/'))
                    .Order(StringComparer.Ordinal);
                foreach (var relative in files)
                {
                    var name = this.ModuleName(path).TrimEnd('/', '\\') + "/" + relative;
                    modules.Add(new ModuleSource(name, File.ReadAllText(Path.Combine(full, relative))));
                }

                continue;
            }

            if (!File.Exists(full))
            {
                throw step.Fail($"parameter 'modulePaths': {full} does not exist");
            }

            modules.Add(new ModuleSource(this.ModuleName(path), File.ReadAllText(full)));
        }

        return modules;
    }

    private string ModuleName(string path)
    {
        if (!Path.IsPathRooted(path) || this.Case.Workspace is not { } workspace)
        {
            return path;
        }

        var relative = Path.GetRelativePath(workspace, Path.GetFullPath(path));
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)
            ? path
            : relative.Replace('\\', '/');
    }

    // supported and v1.23.0 name the built-in profiles; anything else is a capabilities file.
    protected string? ReadCapabilities(StepReader step)
    {
        var capabilities = step.Text("capabilities");
        if (capabilities is null or "supported" or "v1.23.0" or "1.23.0")
        {
            return capabilities;
        }

        var full = this.ResolvePath(step, "capabilities", capabilities);
        return File.Exists(full) ? File.ReadAllText(full) : throw step.Fail($"parameter 'capabilities': {full} does not exist");
    }

    // A map of reference to schema (an inline object, or the path of a schema file), or the path of a schema file
    // (the input schema) or a directory of them (schema.<relative path>), as opa's --schema reads it.
    protected List<KeyValuePair<string, string>> ReadSchemas(StepReader step)
    {
        if (!step.Has("schemas"))
        {
            return [];
        }

        var raw = step.Request.Step!.Value("schemas");
        switch (raw)
        {
            case OrderedMap map:
                return [.. map.Keys.Select(reference => KeyValuePair.Create(reference, map.Value(reference) switch
                {
                    string path => this.ReadFile(step, $"schemas.{reference}", path),
                    var schema => JsonText.Write(schema, $"{step.Action}.schemas.{reference}"),
                }))];
            case string path:
                var full = this.ResolvePath(step, "schemas", path);
                if (Directory.Exists(full))
                {
                    return [.. Directory.EnumerateFiles(full, "*.json", SearchOption.AllDirectories)
                        .Order(StringComparer.Ordinal)
                        .Select(file => KeyValuePair.Create(
                            Path.ChangeExtension(Path.GetRelativePath(full, file), null)!.Replace('\\', '.').Replace('/', '.'),
                            File.ReadAllText(file)))];
                }

                return [KeyValuePair.Create("input", this.ReadFile(step, "schemas", path))];
            default:
                throw step.Fail("parameter 'schemas' must be a map of reference to schema, or a schema file or directory path");
        }
    }

    /// <summary>Reads the workspace file a parameter names.</summary>
    protected string ReadFile(StepReader step, string name, string path)
    {
        var full = this.ResolvePath(step, name, path);
        return File.Exists(full) ? File.ReadAllText(full) : throw step.Fail($"parameter '{name}': {full} does not exist");
    }
}
