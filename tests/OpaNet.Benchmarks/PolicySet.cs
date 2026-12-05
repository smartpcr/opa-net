// -----------------------------------------------------------------------
// <copyright file="PolicySet.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Benchmarks;

using System.Text.Json;
using OpaNet.Rego;

/// <summary>
/// The fixed policy set every benchmark runs against. It is kept small and stable so numbers stay comparable
/// across commits: the brief's v2 <c>and</c>/<c>or</c>/<c>not</c> sample, a data-driven RBAC lookup and a
/// comprehension over the input.
/// </summary>
public static class PolicySet
{
    /// <summary>The brief's v2 authorization sample (S1).</summary>
    public const string Authz = """
        package authz

        allow if input.user.admin or not (input.user.suspended or input.user.locked)
        """;

    /// <summary>Role bindings and grants looked up through <c>data</c>.</summary>
    public const string Rbac = """
        package rbac

        default allow := false

        allow if {
            some role in data.bindings[input.user]
            some grant in data.grants[role]
            grant.action == input.action
            grant.resource == input.resource
        }
        """;

    /// <summary>A set comprehension plus aggregates over the input.</summary>
    public const string Inventory = """
        package inventory

        expensive contains item.name if {
            some item in input.items
            item.price > 100
        }

        total := sum([item.price | some item in input.items])
        """;

    /// <summary>The base document mounted at <c>data</c>.</summary>
    public const string Data = """
        {
          "bindings": { "alice": ["reader", "auditor"], "bob": ["writer"] },
          "grants": {
            "reader": [ { "action": "read", "resource": "reports" } ],
            "auditor": [ { "action": "read", "resource": "logs" } ],
            "writer": [ { "action": "write", "resource": "reports" } ]
          }
        }
        """;

    /// <summary>Input for which <c>data.authz.allow</c> is <see langword="true"/> through the first <c>or</c> operand.</summary>
    public const string AdminInput = """{"user":{"admin":true}}""";

    /// <summary>Input for which <c>data.authz.allow</c> is undefined.</summary>
    public const string SuspendedInput = """{"user":{"suspended":true}}""";

    /// <summary>Input for which <c>data.rbac.allow</c> is <see langword="true"/> through alice's auditor role.</summary>
    public const string RbacInput = """{"user":"alice","action":"read","resource":"logs"}""";

    /// <summary>Input for the inventory policy: two of the four items cost more than 100; the prices sum to 466.</summary>
    public const string InventoryInput = """
        {"items":[
          {"name":"desk","price":250},
          {"name":"lamp","price":40},
          {"name":"chair","price":150},
          {"name":"pen","price":26}
        ]}
        """;

    /// <summary>Builds an engine over the whole policy set and its data.</summary>
    /// <returns>The compiled engine.</returns>
    public static RegoEngine BuildEngine()
    {
        using var data = JsonDocument.Parse(Data);
        return new RegoEngineBuilder()
            .AddModule("authz.rego", Authz)
            .AddModule("rbac.rego", Rbac)
            .AddModule("inventory.rego", Inventory)
            .AddData(data)
            .Build();
    }
}
