// -----------------------------------------------------------------------
// <copyright file="EvalEngineCustomization.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer.Eval;

/// <summary>
/// An in-process hook that adjusts the <see cref="RegoEngineBuilder"/> of every <c>/api/v1/eval</c> request, for
/// example to register a test-only builtin together with the capabilities that declare it. Register instances as
/// singletons; they run in registration order, before the designer capabilities profile, so they cannot re-enable a
/// network builtin the profile removes. Request bodies cannot add one.
/// </summary>
/// <param name="Configure">The callback.</param>
public sealed record EvalEngineCustomization(Action<RegoEngineBuilder> Configure);
