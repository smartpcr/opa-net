// -----------------------------------------------------------------------
// <copyright file="ProductLoadContext.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Product;

using System.Reflection;
using System.Runtime.Loader;

/// <summary>
/// The load context of the product closure (implementation plan Stage 2.3): <c>OpaNet*</c>, JsonSchema.Net 9,
/// YamlDotNet 18 and their dependencies, loaded from the <see cref="FolderName"/> folder beside this assembly, which
/// <c>AcceptanceProduct.targets</c> fills from <c>OpaNet.Acceptance.ProductBridge</c>'s output. BddSuite's context
/// keeps JsonSchema.Net 7 and YamlDotNet 16. Only the framework, NodaTime, <c>Microsoft.Extensions.*</c>,
/// <c>Bdd.Suite</c> and the harness assemblies are shared, so <see cref="Support.ServiceSeams"/> and the
/// <see cref="IProductHost"/> contracts are the same types on both sides.
/// </summary>
public sealed class ProductLoadContext : AssemblyLoadContext
{
    /// <summary>The folder, beside <c>OpaNet.Acceptance.dll</c>, that holds the product closure.</summary>
    public const string FolderName = "product";

    /// <summary>The bridge assembly that implements <see cref="IProductHost"/>.</summary>
    public const string BridgeAssemblyName = "OpaNet.Acceptance.ProductBridge";

    /// <summary>The <see cref="IProductHost"/> implementation in <see cref="BridgeAssemblyName"/>.</summary>
    public const string BridgeTypeName = "OpaNet.Acceptance.ProductBridge.ProductBridgeHost";

    private static readonly Lazy<ProductLoadContext> LazyShared = new(() => new ProductLoadContext(DefaultFolder()));
    private static readonly Lazy<IProductHost> LazyHost = new(() => Shared.CreateHost());

    private readonly AssemblyDependencyResolver resolver;
    private readonly AssemblyLoadContext harness;

    /// <summary>Initializes a new instance of the <see cref="ProductLoadContext"/> class.</summary>
    /// <param name="folder">The folder holding the bridge and the product closure.</param>
    /// <exception cref="InvalidOperationException">The folder holds no bridge assembly.</exception>
    public ProductLoadContext(string folder)
        : base("OpaNet.Acceptance.Product", isCollectible: false)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        this.BridgePath = Path.Combine(folder, BridgeAssemblyName + ".dll");
        if (!File.Exists(this.BridgePath))
        {
            throw new InvalidOperationException(
                $"product load context: {this.BridgePath} is missing; build the harness project that imports AcceptanceProduct.targets");
        }

        this.resolver = new AssemblyDependencyResolver(this.BridgePath);
        this.harness = GetLoadContext(typeof(ProductLoadContext).Assembly) ?? Default;
    }

    /// <summary>Gets the process-wide product context, over the folder beside this assembly.</summary>
    public static ProductLoadContext Shared => LazyShared.Value;

    /// <summary>Gets the process-wide product, created in <see cref="Shared"/> on first use.</summary>
    public static IProductHost Host => LazyHost.Value;

    /// <summary>Gets the path of the bridge assembly.</summary>
    public string BridgePath { get; }

    /// <summary>Gets whether <paramref name="name"/> is shared with the harness's context rather than loaded here.</summary>
    /// <param name="name">The simple assembly name.</param>
    public static bool IsShared(string? name) =>
        name is not null &&
        (name is "OpaNet.Acceptance" or "OpaNet.TestFixtures" or "NodaTime" or "Bdd.Suite" ||
         name.StartsWith("Bdd.Suite.", StringComparison.Ordinal) ||
         name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal));

    /// <summary>Loads the bridge and returns a new <see cref="IProductHost"/>.</summary>
    public IProductHost CreateHost()
    {
        var bridge = this.LoadFromAssemblyPath(this.BridgePath);
        var type = bridge.GetType(BridgeTypeName, throwOnError: true)!;
        return (IProductHost)Activator.CreateInstance(type)!;
    }

    /// <inheritdoc/>
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (IsShared(assemblyName.Name))
        {
            try
            {
                return this.harness.LoadFromAssemblyName(assemblyName);
            }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException)
            {
                // A shared-family assembly only the product uses (a Microsoft.Extensions.* the harness does not ship)
                // still loads, from the product folder.
            }
        }

        // The framework is not in the bridge's deps.json, so it resolves to null and falls back to the default context.
        var path = this.resolver.ResolveAssemblyToPath(assemblyName);
        return path is null ? null : this.LoadFromAssemblyPath(path);
    }

    /// <inheritdoc/>
    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = this.resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? IntPtr.Zero : this.LoadUnmanagedDllFromPath(path);
    }

    private static string DefaultFolder() =>
        Path.Combine(Path.GetDirectoryName(typeof(ProductLoadContext).Assembly.Location) ?? AppContext.BaseDirectory, FolderName);
}
