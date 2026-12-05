// -----------------------------------------------------------------------
// <copyright file="LspExtensionTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer.Lsp;

/// <summary>
/// A JSON-RPC target every <c>/lsp</c> session registers next to the language server's methods. Register instances
/// as singletons; one instance is shared by all sessions.
/// </summary>
/// <param name="Target">An object whose public methods (or <c>[JsonRpcMethod]</c> methods) become JSON-RPC methods.</param>
public sealed record LspExtensionTarget(object Target);
