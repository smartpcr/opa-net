// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Engine.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;

/// <summary>The embedding facade: RegoEngineBuilder, RegoEngine, PreparedQuery.</summary>
public static partial class OpaNetActions
{
    /// <summary>Builds a named engine through RegoEngineBuilder from modules, data, bundles and options, and records the build result.</summary>
    /// <remarks>
    /// <para>Action <c>engine.build</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, default default): The engine name later steps refer to.</item>
    /// <item><c>modules</c> (object): Map of file name to Rego source.</item>
    /// <item><c>modulePaths</c> (array): Rego files or folders in the workspace.</item>
    /// <item><c>data</c> (any): Base data document mounted at data.</item>
    /// <item><c>dataPaths</c> (array)</item>
    /// <item><c>bundles</c> (array): Bundle folders or .tar.gz files.</item>
    /// <item><c>regoVersion</c> (integer)(one of 0, 1, 2): Default 2 (D1). 0 is accepted only to assert that it is rejected.</item>
    /// <item><c>capabilities</c> (string): supported (default), v1.23.0, or a capabilities file path.</item>
    /// <item><c>builtinPackages</c> (array)</item>
    /// <item><c>printStatements</c> (boolean, default false)</item>
    /// <item><c>strict</c> (boolean, default false)</item>
    /// <item><c>schemas</c> (any): Schema documents by id, or a folder path.</item>
    /// <item><c>typeCheckAnnotations</c> (boolean, default false)</item>
    /// <item><c>customBuiltins</c> (array): Test builtins to register: { name, decl, behavior (return|block|throw|sleepMs) }.</item>
    /// <item><c>unsafeBuiltins</c> (array)</item>
    /// <item><c>interQueryCache</c> (object): { maxSizeBytes, valueCacheEntries, staleEvictionSec }.</item>
    /// <item><c>services</c> (object): Injected seams: clock, seed, dns, http, printSink.</item>
    /// <item><c>options</c> (object): Any other RegoEngineBuilder option by name.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>ok</c>, <c>name</c>, <c>errors</c>, <c>errorCount</c>, <c>profile</c>, <c>missingBuiltins</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? EngineBuild(ActionRequest request) =>
        throw new NotImplementedException("engine.build: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Prepares a query on a named engine and evaluates it once, recording the decision, error, trace, metrics and print output.</summary>
    /// <remarks>
    /// <para>Action <c>engine.eval</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>engine</c> (string, default default)</item>
    /// <item><c>query</c> (string, required)</item>
    /// <item><c>input</c> (any)</item>
    /// <item><c>inputPath</c> (string)</item>
    /// <item><c>noInput</c> (boolean, default false): Evaluate with input absent (distinct from input null).</item>
    /// <item><c>trace</c> (string, default false)(one of False, notes, full)</item>
    /// <item><c>timeoutMs</c> (integer)</item>
    /// <item><c>now</c> (string): EvalOptions.Now as ISO-8601.</item>
    /// <item><c>seed</c> (integer)</item>
    /// <item><c>strictBuiltinErrors</c> (boolean, default false)</item>
    /// <item><c>metrics</c> (boolean, default false)</item>
    /// <item><c>cancelAfterMs</c> (integer): Cancel the CancellationToken after this delay; 0 means already cancelled.</item>
    /// <item><c>cancelWhenBuiltinEntered</c> (string): Cancel once this test builtin signals it was entered.</item>
    /// <item><c>repeat</c> (integer, default 1): Evaluate this many times with the same prepared query; results come from the last.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>defined</c>, <c>value</c>, <c>results</c>, <c>resultCount</c>, <c>error</c>, <c>trace</c>, <c>metrics</c>, <c>printOutput</c>, <c>durationMs</c>, <c>traceCounts</c>, <c>builtinCalls</c>, <c>ndCacheEntries</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? EngineEval(ActionRequest request) =>
        throw new NotImplementedException("engine.eval: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Runs many evaluations concurrently against one or more engines and records how many succeeded, failed or disagreed.</summary>
    /// <remarks>
    /// <para>Action <c>engine.evalMany</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>engine</c> (string, default default)</item>
    /// <item><c>query</c> (string, required)</item>
    /// <item><c>inputs</c> (array): Inputs used round-robin; one empty input when absent.</item>
    /// <item><c>expect</c> (array): Expected value per input, or per engine version when swapTo is set.</item>
    /// <item><c>parallelism</c> (integer, default 8)</item>
    /// <item><c>iterations</c> (integer, default 1000)</item>
    /// <item><c>swapTo</c> (string)</item>
    /// <item><c>cancelRatio</c> (number): Fraction of evaluations cancelled at a random point (seeded).</item>
    /// <item><c>seed</c> (integer, default 42)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>total</c>, <c>ok</c>, <c>errors</c>, <c>cancelled</c>, <c>mismatches</c>, <c>mixedVersions</c>, <c>errorCodes</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? EngineEvalMany(ActionRequest request) =>
        throw new NotImplementedException("engine.evalMany: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Reads an engine's compiled facts - annotations, rule index decisions, required capabilities, options - for assertions.</summary>
    /// <remarks>
    /// <para>Action <c>engine.inspect</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>engine</c> (string, default default)</item>
    /// <item><c>what</c> (string, required)(one of annotations, ruleIndex, requiredCapabilities, options, profile, stages)</item>
    /// <item><c>path</c> (string): A rule or package path to narrow to.</item>
    /// </list>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? EngineInspect(ActionRequest request) =>
        throw new NotImplementedException("engine.inspect: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Disposes a named engine and reports what it left behind - live activities, timers, threads.</summary>
    /// <remarks>
    /// <para>Action <c>engine.dispose</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>engine</c> (string, default default)</item>
    /// <item><c>collect</c> (boolean, default true): Force a full GC and check the engine is unreachable.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>disposed</c>, <c>unreachable</c>, <c>liveActivities</c>, <c>threadDelta</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? EngineDispose(ActionRequest request) =>
        throw new NotImplementedException("engine.dispose: not implemented in the C# binding yet (tests/bdd/README.md)");
}
