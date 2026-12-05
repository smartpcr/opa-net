// -----------------------------------------------------------------------
// <copyright file="PolicyBenchmarks.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Benchmarks;

using BenchmarkDotNet.Attributes;
using OpaNet.Rego;
using OpaNet.Rego.Runtime;

/// <summary>
/// Compile and evaluate benchmarks over <see cref="PolicySet"/>. Each method returns its decision so
/// <c>BenchmarkSmokeTests</c> can invoke it once and assert the result; no timing threshold is set (A19, NG-8).
/// </summary>
[MemoryDiagnoser]
public class PolicyBenchmarks
{
    private PreparedQuery authzAllow = null!;
    private PreparedQuery rbacAllow = null!;
    private PreparedQuery inventory = null!;
    private RegoValue adminInput = null!;
    private RegoValue suspendedInput = null!;
    private RegoValue rbacInput = null!;
    private RegoValue inventoryInput = null!;

    /// <summary>Compiles the policy set once and parses the inputs, outside the measured region.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var engine = PolicySet.BuildEngine();
        this.authzAllow = engine.Prepare("data.authz.allow");
        this.rbacAllow = engine.Prepare("data.rbac.allow");
        this.inventory = engine.Prepare("data.inventory");
        this.adminInput = RegoJson.Parse(PolicySet.AdminInput);
        this.suspendedInput = RegoJson.Parse(PolicySet.SuspendedInput);
        this.rbacInput = RegoJson.Parse(PolicySet.RbacInput);
        this.inventoryInput = RegoJson.Parse(PolicySet.InventoryInput);
    }

    /// <summary>Parses, compiles and type-checks the whole policy set.</summary>
    /// <returns>The compiled engine.</returns>
    [Benchmark]
    public RegoEngine CompilePolicySet() => PolicySet.BuildEngine();

    /// <summary>Evaluates <c>data.authz.allow</c> for an admin: <see langword="true"/> via the first <c>or</c> operand.</summary>
    /// <returns>The result set (allowed).</returns>
    [Benchmark]
    public Task<ResultSet> AuthzAdminAllowed() => this.authzAllow.EvaluateAsync(this.adminInput);

    /// <summary>Evaluates <c>data.authz.allow</c> for a suspended user: the <c>not</c> operand fails, so it is undefined.</summary>
    /// <returns>The result set (undefined).</returns>
    [Benchmark]
    public Task<ResultSet> AuthzSuspendedUndefined() => this.authzAllow.EvaluateAsync(this.suspendedInput);

    /// <summary>Evaluates <c>data.rbac.allow</c> through two nested iterations over <c>data</c>.</summary>
    /// <returns>The result set (allowed).</returns>
    [Benchmark]
    public Task<ResultSet> RbacGrantAllowed() => this.rbacAllow.EvaluateAsync(this.rbacInput);

    /// <summary>Evaluates the whole <c>data.inventory</c> package: a partial set and an aggregate over an array comprehension.</summary>
    /// <returns>The result set (one object with <c>expensive</c> and <c>total</c>).</returns>
    [Benchmark]
    public Task<ResultSet> InventoryPackage() => this.inventory.EvaluateAsync(this.inventoryInput);
}
