// -----------------------------------------------------------------------
// <copyright file="evaluator-coreSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.runtime_and_facade;

using FluentAssertions;
using NodaTime;
using NodaTime.Testing;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Runtime;
using OpaNet.Rego.Syntax;
using Reqnroll;

/// <summary>
/// Step definitions for <c>evaluator-core.feature</c> (Stage 4.1). The policy is parsed, compiled through
/// <see cref="CompilerPipeline.CreateDefault"/> on <see cref="Capabilities.Opa_1_23_0"/>, the query is compiled by
/// <see cref="QueryCompiler"/>, and an <see cref="Evaluator"/> over an empty <see cref="InMemoryStore"/> evaluates it
/// with an injected <see cref="FakeClock"/> and <see cref="SeededRandom"/>.
/// </summary>
[Binding]
public sealed class EvaluatorCoreSteps
{
    private const string ModuleName = "x.rego";

    private static readonly TimeSpan BuiltinEnteredTimeout = TimeSpan.FromSeconds(30);

    private readonly IReqnrollOutputHelper output;
    private readonly BuiltinServices services = new(new FakeClock(Instant.FromUtc(2026, 1, 1, 0, 0)), new SeededRandom(1));
    private readonly Dictionary<string, IBuiltinImplementation> builtins = new(StringComparer.Ordinal)
    {
        ["equal"] = new TestBuiltin("equal", (_, a) => RegoBoolean.Of(a[0] == a[1])),
        ["count"] = new TestBuiltin("count", (_, a) => a[0] is IReadOnlyCollection<RegoValue> c ? RegoNumber.FromInt64(c.Count) : null),
    };

    private string? policy;
    private RegoValue? input;
    private ResultSet? result;
    private Exception? error;
    private ManualResetEventSlim? builtinEntered;
    private bool builtinEnteredBeforeCancel;
    private BuiltinRegistry? registry;

    public EvaluatorCoreSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    // ---------------- evaluation setup ----------------
    [Given(@"^the evaluator-core policy:$")]
    public void GivenPolicy(string text)
    {
        this.policy = text;
    }

    [Given(@"^the evaluator-core input is '(.*)'$")]
    public void GivenInput(string json)
    {
        this.input = RegoJson.Parse(json);
    }

    [Given(@"^a test-only builtin ""([^""]+)"" that waits on its CancellationToken$")]
    public void GivenBlockingBuiltin(string name)
    {
        var entered = this.builtinEntered = new ManualResetEventSlim();
        this.builtins[name] = new TestBuiltin(name, (ctx, _) =>
        {
            entered.Set();
            ctx.CancellationToken.WaitHandle.WaitOne();
            ctx.CancellationToken.ThrowIfCancellationRequested();
            return RegoNumber.FromInt64(1);
        });
    }

    // ---------------- evaluation ----------------
    [When(@"^""([^""]+)"" is evaluated by the evaluator core$")]
    public void WhenEvaluated(string query) => this.Capture(() => this.Evaluate(query, CancellationToken.None));

    [When(@"^'([^']+)' is evaluated by the evaluator core$")]
    public void WhenEvaluatedQuoted(string query) => this.WhenEvaluated(query);

    [When(@"^""([^""]+)"" is evaluated by the evaluator core with a token cancelled after the builtin is entered$")]
    public void WhenEvaluatedAndCancelled(string query)
    {
        var entered = this.builtinEntered ?? throw new InvalidOperationException("No blocking builtin was given.");
        try
        {
            using var cts = new CancellationTokenSource();

            var task = Task.Run(() => this.Evaluate(query, cts.Token));
            this.builtinEnteredBeforeCancel = entered.Wait(BuiltinEnteredTimeout);
            cts.Cancel();

            // task.Wait(timeout) would rethrow the expected RegoEvalException as AggregateException, so wait without observing the fault.
            var completed = Task.WhenAny(task, Task.Delay(BuiltinEnteredTimeout)).GetAwaiter().GetResult() == task;
            completed.Should().BeTrue("evaluation must stop after cancellation");

            this.Capture(() => task.GetAwaiter().GetResult());
        }
        finally
        {
            entered.Dispose();
        }
    }

    // ---------------- evaluation assertions ----------------
    [Then(@"^the evaluator-core result is a set serialized as ""([^""]+)""$")]
    public void ThenSetSerializedAs(string json)
    {
        var value = this.SingleValue();
        value.Should().BeOfType<RegoSet>();
        RegoJson.ToJsonString(value).Should().Be(json);
    }

    [Then(@"^the evaluator-core result is true$")]
    public void ThenResultIsTrue()
    {
        this.SingleValue().Should().Be(RegoBoolean.True);
    }

    [Then(@"^""([^""]+)"" without the with modifier is undefined against the same input$")]
    public void ThenUndefinedWithoutWith(string query)
    {
        this.Evaluate(query, CancellationToken.None).IsUndefined.Should().BeTrue("input.user is absent from the empty input");
    }

    [Then(@"^the evaluator core raises RegoEvalException ""([^""]+)"" with message ""([^""]+)""$")]
    public void ThenRaises(string code, string message)
    {
        var ex = this.error.Should().BeOfType<RegoEvalException>().Subject;
        this.output.WriteLine(ex.ToString());
        (ex.Code, ex.Message).Should().Be((code, message));
    }

    [Then(@"^no evaluator-core result is returned$")]
    public void ThenNoResult()
    {
        this.result.Should().BeNull();
    }

    [Then(@"^the test-only builtin was entered before cancellation$")]
    public void ThenBuiltinEntered()
    {
        this.builtinEnteredBeforeCancel.Should().BeTrue("the token must be cancelled only after the builtin is entered");
    }

    // ---------------- builtin registry ----------------
    [Given(@"^a BuiltinRegistry containing only ""([^""]+)""$")]
    public void GivenRegistryWithOnly(string name)
    {
        this.registry = BuiltinRegistry.Create([new TestBuiltin(name, (_, _) => null)]);
        this.registry.Names.Should().Equal(name);
    }

    [When(@"^ValidateAgainst runs with Capabilities\.Opa_1_23_0$")]
    public void WhenValidateAgainst()
    {
        var reg = this.registry ?? throw new InvalidOperationException("No registry was given.");
        this.Capture(() =>
        {
            reg.ValidateAgainst(Capabilities.Opa_1_23_0);
            return null;
        });
    }

    [Then(@"^RegoConfigurationException is thrown with code ""([^""]+)""$")]
    public void ThenConfigurationException(string code)
    {
        this.ConfigurationError.Code.Should().Be(code);
    }

    [Then(@"^MissingBuiltins has (\d+) names including ""([^""]+)""$")]
    public void ThenMissingBuiltinsCount(int count, string name)
    {
        this.ConfigurationError.MissingBuiltins.Should().HaveCount(count).And.Contain(name).And.OnlyHaveUniqueItems();
    }

    [Then(@"^MissingBuiltins does not include ""([^""]+)""$")]
    public void ThenMissingBuiltinsExcludes(string name)
    {
        this.ConfigurationError.MissingBuiltins.Should().NotContain(name);
    }

    private RegoConfigurationException ConfigurationError =>
        this.error.Should().BeOfType<RegoConfigurationException>().Subject;

    private void Capture(Func<ResultSet?> action)
    {
        try
        {
            this.result = action();
        }
        catch (Exception ex) when (ex is RegoEvalException or RegoConfigurationException)
        {
            this.error = ex;
        }
    }

    private RegoValue SingleValue()
    {
        this.error.Should().BeNull();
        var set = this.result ?? throw new InvalidOperationException("Nothing was evaluated.");
        set.IsUndefined.Should().BeFalse();
        return set.Results.Should().ContainSingle().Which.Expressions.Should().ContainSingle().Which.Value;
    }

    private ResultSet Evaluate(string query, CancellationToken token)
    {
        var text = this.policy ?? throw new InvalidOperationException("No policy was given.");
        var (module, diagnostics) = AstLowerer.Lower(Parser.ParseText(text));
        diagnostics.Should().BeEmpty("the policy must parse cleanly");
        var compiled = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0)
            .Compile(new Dictionary<string, Module>(StringComparer.Ordinal) { [ModuleName] = module! });
        compiled.Errors.Should().BeEmpty("the policy must compile cleanly");

        var (wrapper, queryDiagnostics) = AstLowerer.Lower(Parser.ParseText($"package __q\n\n__r if {{ {query} }}\n"));
        queryDiagnostics.Should().BeEmpty("the query must parse cleanly");
        var compiledQuery = new QueryCompiler(compiled).Compile(wrapper!.Rules.Single().Body);
        compiledQuery.Errors.Should().BeEmpty("the query must compile cleanly");

        var evaluator = new Evaluator(compiled, BuiltinRegistry.Create(this.builtins.Values), new InMemoryStore(), this.services);
        return evaluator.Evaluate(compiledQuery, this.input, null, token);
    }

    private sealed class TestBuiltin(string name, Func<BuiltinContext, RegoValue[], RegoValue?> body) : IBuiltinImplementation
    {
        public string Name { get; } = name;

        public RegoValue? Invoke(BuiltinContext context, ReadOnlySpan<RegoValue> args) => body(context, args.ToArray());
    }
}
