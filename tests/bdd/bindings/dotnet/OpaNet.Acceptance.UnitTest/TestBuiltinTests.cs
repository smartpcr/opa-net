// -----------------------------------------------------------------------
// <copyright file="TestBuiltinTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 2.6: <c>engine.build</c> <c>customBuiltins</c> and <c>engine.eval</c> <c>cancelWhenBuiltinEntered</c>
/// (D-17 (b)): each behavior, both <c>decl</c> forms, the forms refused (HC-17), cancellation and cleanup.
/// </summary>
[TestClass]
public sealed class TestBuiltinTests
{
    private const string Blocking = """
        modules:
          p.rego: "package p\nallow if test.block()\n"
        customBuiltins:
          - { name: test.block, decl: { args: [], result: boolean }, behavior: block }
        """;

    [TestMethod]
    public void CancelWhenBuiltinEntered_BlockingBuiltin_IsACancelError()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", Blocking).Value("ok").Should().Be(true);

        var eval = Step(run, "engine.eval", "query: data.p.allow\ncancelWhenBuiltinEntered: test.block");

        ((OrderedMap)eval.Value("error")!).Value("code").Should().Be("eval_cancel_error");
        ((OrderedMap)eval.Value("error")!).Value("type").Should().Be("RegoEvalException");
        eval.Value("defined").Should().Be(false);
        ((OrderedMap)eval.Value("builtinCalls")!).Value("test.block").Should().Be(1L);
    }

    [TestMethod]
    public void TimeoutMs_BlockingBuiltin_IsACancelError()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", Blocking);

        var eval = Step(run, "engine.eval", "query: data.p.allow\ntimeoutMs: 100");

        ((OrderedMap)eval.Value("error")!).Value("code").Should().Be("eval_cancel_error");
        eval.Value("durationMs").Should().NotBeNull();
    }

    // The step's own budget bounds the wait for an entry that never comes: the step times out, it does not hang.
    [TestMethod]
    public void CancelWhenBuiltinEntered_NeverEntered_TheStepTimeoutBoundsTheWait()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", """
            modules:
              p.rego: "package p\nallow if test.block()\nother if test.never()\n"
            customBuiltins:
              - { name: test.block, decl: { args: [], result: boolean }, behavior: block }
              - { name: test.never, decl: { args: [], result: boolean }, behavior: return }
            """);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        var act = () => Step(run, "engine.eval", "query: data.p.allow\ncancelWhenBuiltinEntered: test.never", timeout.Token);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain("timed out");
    }

    [TestMethod]
    public void ShortCircuitedBuiltin_IsNeverCalled()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", """
            name: short
            regoVersion: 2
            modules:
              short.rego: "package sc\n\np if true or t.count()\n"
            customBuiltins:
              - name: t.count
                decl: { args: [], result: boolean }
                behavior: throw
            """).Value("ok").Should().Be(true);

        var eval = Step(run, "engine.eval", "engine: short\nquery: data.sc.p");

        eval.Value("value").Should().Be(true);
        eval.Value("error").Should().BeNull();
        ((OrderedMap)eval.Value("builtinCalls")!).Value("t.count").Should().Be(0L);
    }

    [TestMethod]
    public void Return_LongFormLiteralAndShortFormZeroValue()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", """
            modules:
              p.rego: "package p\nv := acme.lookup(\"k\")\nn := t.count()\n"
            customBuiltins:
              - name: acme.lookup
                decl: { type: function, args: [{ type: string }], result: { type: string } }
                behavior: return
                returns: value-for-k
              - name: t.count
                decl: { args: [], result: number }
                behavior: return
            """).Value("ok").Should().Be(true);

        Step(run, "engine.eval", "query: data.p.v").Value("value").Should().Be("value-for-k");
        var count = Step(run, "engine.eval", "query: data.p.n");
        count.Value("value").Should().Be(0L);
        ((OrderedMap)count.Value("builtinCalls")!).Value("t.count").Should().Be(1L);
    }

    // A string with a spaced operator is a literal, not an expression over the arguments.
    [TestMethod]
    public void Return_SpacedHyphenStringLiteral_IsReturnedAsWritten()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", """
            modules:
              p.rego: "package p\nv := t.label()\n"
            customBuiltins:
              - { name: t.label, decl: { args: [], result: string }, behavior: return, returns: a - b }
            """).Value("ok").Should().Be(true);

        Step(run, "engine.eval", "query: data.p.v").Value("value").Should().Be("a - b");
    }

    [TestMethod]
    [DataRow("boolean", "false")]
    [DataRow("string", "\"\"")]
    [DataRow("'null'", "null")]
    [DataRow("array", "[]")]
    [DataRow("object", "{}")]
    public void Return_NoReturns_IsTheResultTypesZeroValue(string result, string zero)
    {
        var (run, _) = Begin();
        Step(run, "engine.build", $$"""
            modules:
              p.rego: "package p\nv := t.zero()\n"
            customBuiltins:
              - { name: t.zero, decl: { args: [], result: {{result}} }, behavior: return }
            """).Value("ok").Should().Be(true);

        var value = Step(run, "engine.eval", "query: data.p.v").Value("value");

        Support.JsonText.Write(value, "value").Should().Be(zero);
    }

    [TestMethod]
    public void Throw_StrictBuiltinErrors_IsABuiltinErrorCarryingTheMessage()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", """
            modules:
              p.rego: "package p\nv := t.fail(1)\n"
            customBuiltins:
              - { name: t.fail, decl: { args: [number], result: number }, behavior: throw, message: lookup refused }
            """);

        var strict = Step(run, "engine.eval", "query: data.p.v\nstrictBuiltinErrors: true");
        var lenient = Step(run, "engine.eval", "query: data.p.v");

        var error = (OrderedMap)strict.Value("error")!;
        error.Value("code").Should().Be("eval_builtin_error");
        ((string)error.Value("message")!).Should().Contain("lookup refused");
        lenient.Value("error").Should().BeNull();
        lenient.Value("defined").Should().Be(false);
    }

    [TestMethod]
    public void SleepMs_WaitsThenReturns_AndIsCancellable()
    {
        var (run, _) = Begin();
        Step(run, "engine.build", """
            modules:
              p.rego: "package p\nv := t.slow()\nw := t.stuck()\n"
            customBuiltins:
              - { name: t.slow, decl: { args: [], result: string }, behavior: sleepMs, sleepMs: 20, returns: done }
              - { name: t.stuck, decl: { args: [], result: string }, behavior: sleepMs, sleepMs: 600000 }
            """);

        var slow = Step(run, "engine.eval", "query: data.p.v");
        var stuck = Step(run, "engine.eval", "query: data.p.w\ncancelWhenBuiltinEntered: t.stuck");

        slow.Value("value").Should().Be("done");
        ((OrderedMap)stuck.Value("error")!).Value("code").Should().Be("eval_cancel_error");
    }

    [TestMethod]
    [DataRow("{ name: t.x, decl: { args: [number], result: number }, behavior: return, returns: 2 * x }", "customBuiltins[0].returns")]
        [DataRow("{ name: t.x, decl: { args: [number], result: number }, behavior: return, returns: 2*x }", "customBuiltins[0].returns")]    [DataRow("{ name: t.x, decl: { args: [number], result: number }, behavior: return, returns: argument }", "customBuiltins[0].returns")]
    [DataRow("{ name: t.x, decl: { args: [number], result: number }, behavior: return, returns: 'args[0]' }", "customBuiltins[0].returns")]
    [DataRow("{ name: t.x, decl: { args: [string], result: string }, behavior: return, returns: { k: v } }", "customBuiltins[0].returns")]
    [DataRow("{ name: t.x, decl: { args: [], result: number }, behavior: return, returns: one }", "customBuiltins[0].returns")]
    [DataRow("{ name: t.x, decl: { args: [], result: set }, behavior: return, returns: [a] }", "customBuiltins[0].returns")]
    [DataRow("{ name: t.x, decl: { args: [], result: number }, behavior: return, recordContext: true }", "customBuiltins[0].recordContext")]
    [DataRow("{ name: t.x, decl: { args: [], result: number }, behavior: echo }", "customBuiltins[0].behavior")]
    [DataRow("{ name: t.x, decl: { args: [], result: number, doc: x }, behavior: return }", "customBuiltins[0].decl.doc")]
    [DataRow("{ name: t.x, decl: { args: [], result: integer }, behavior: return }", "customBuiltins[0].decl.result")]
    [DataRow("{ name: t.x, decl: { args: [], result: number }, behavior: return, message: m }", "customBuiltins[0].message")]
    [DataRow("{ name: t.x, decl: { args: [], result: number }, behavior: block, returns: 1 }", "customBuiltins[0].returns")]
    [DataRow("{ name: t.x, decl: { args: [], result: number }, behavior: return, sleepMs: 5 }", "customBuiltins[0].sleepMs")]
    [DataRow("{ name: t.x, decl: { args: [], result: number }, behavior: sleepMs }", "customBuiltins[0].sleepMs")]
    [DataRow("{ decl: { args: [], result: number }, behavior: return }", "customBuiltins[0].name")]
    [DataRow("{ name: t.x, decl: { type: function, args: [{ type: number, ignoredKey: true }], result: { type: number } }, behavior: return }", "customBuiltins[0].decl.args[0].ignoredKey")]
    [DataRow("{ name: t.x, decl: { type: function, args: [], result: { type: number, recordContext: true } }, behavior: return }", "customBuiltins[0].decl.result.recordContext")]
    [DataRow("{ name: t.x, decl: { type: function, args: [], result: { type: set, of: { type: string, x: 1 } } }, behavior: return }", "customBuiltins[0].decl.result.of.x")]
    [DataRow("{ name: t.x, decl: { type: function, args: [], result: { type: array, of: { type: any } } }, behavior: return }", "customBuiltins[0].decl.result.of")]
    [DataRow("{ name: t.x, decl: { type: function, args: [], result: { type: any, of: [{ type: number, n: 1 }] } }, behavior: return }", "customBuiltins[0].decl.result.of[0].n")]
    [DataRow("{ name: t.x, decl: { type: function, args: [], result: { type: object, static: [{ key: a, value: { type: number }, doc: d }] } }, behavior: return }", "customBuiltins[0].decl.result.static[0].doc")]
    [DataRow("{ name: t.x, decl: { type: function, args: [], result: { type: object, dynamic: { key: { type: string }, value: { type: any, y: 2 } } } }, behavior: return }", "customBuiltins[0].decl.result.dynamic.value.y")]
    public void UnsupportedForm_FailsTheStepNamingIt(string builtin, string parameter)
    {
        var (run, _) = Begin();

        var act = () => Step(run, "engine.build", $"modules:\n  p.rego: \"package p\\n\"\ncustomBuiltins:\n  - {builtin}");

        act.Should().Throw<ActionException>().Which.Message.Should().Contain($"'{parameter}'");
    }

    [TestMethod]
    public void LongForm_EveryCompositeKind_Builds()
    {
        var (run, _) = Begin();
        var built = Step(run, "engine.build", """
            modules:
              p.rego: "package p\nv := t.shape([1], {\"a\"}, {\"k\": 1})\n"
            customBuiltins:
              - name: t.shape
                decl:
                  type: function
                  args:
                    - { type: array, static: [{ type: number }], dynamic: { type: any, of: [{ type: number }, { type: string }] } }
                    - { type: set, of: { type: string } }
                    - { type: object, static: [{ key: k, value: { type: number } }], dynamic: { key: { type: string }, value: { type: any } } }
                  result: { type: string }
                behavior: return
                returns: ok
            """);

        built.Value("ok").Should().Be(true);
        Step(run, "engine.eval", "query: data.p.v").Value("value").Should().Be("ok");
    }

    [TestMethod]
    public void SameNameAsAProductBuiltin_TheSpecsSignatureReplacesTheProfiles()
    {
        var (run, _) = Begin();
        var built = Step(run, "engine.build", """
            modules:
              p.rego: "package p\nv := count()\n"
            customBuiltins:
              - { name: count, decl: { args: [], result: boolean }, behavior: return, returns: true }
            """);

        built.Value("ok").Should().Be(true);
        var eval = Step(run, "engine.eval", "query: data.p.v");
        eval.Value("value").Should().Be(true);
        ((OrderedMap)eval.Value("builtinCalls")!).Value("count").Should().Be(1L);
    }

    [TestMethod]
    public void SameNameTwice_FailsTheStep()
    {
        var (run, _) = Begin();

        var act = () => Step(run, "engine.build", """
            customBuiltins:
              - { name: t.x, decl: { args: [], result: number }, behavior: return }
              - { name: t.x, decl: { args: [], result: number }, behavior: throw }
            """);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain("'t.x' is registered twice");
    }

    // A capabilities file that already declares the builtin, here with another arity, gets the spec's declaration in
    // its place; one that lacks it gets the spec's appended.
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void CapabilitiesFile_DeclaresOrLacksTheBuiltin_Builds(bool declared)
    {
        using var temp = new TempDirFixture();
        var decl = declared ? """{"name":"test.block","decl":{"type":"function","args":[{"type":"number"}],"result":{"type":"string"}}}""" : string.Empty;
        File.WriteAllText(Path.Combine(temp.Path, "caps.json"), $$"""{"builtins":[{{decl}}],"features":["rego_v1","rego_v2","keywords_in_refs","template_strings"]}""");
        var (run, context) = Begin();
        context.AddWorkspace(temp.Path, _ => { });

        var built = Step(run, "engine.build", Blocking + "\ncapabilities: caps.json");

        built.Value("ok").Should().Be(true);
        ((List<object?>)built.Value("profile")!).Should().Equal("test.block");
        var eval = Step(run, "engine.eval", "query: data.p.allow\ncancelWhenBuiltinEntered: test.block");
        ((OrderedMap)eval.Value("error")!).Value("code").Should().Be("eval_cancel_error");
    }

    [TestMethod]
    public void Dispose_ClosesTheProbeAndReleasesTheEngine()
    {
        var (run, context) = Begin();
        Step(run, "engine.build", Blocking);
        Step(run, "engine.eval", "query: data.p.allow\ncancelWhenBuiltinEntered: test.block");
        var probe = ((EngineEntry)context.Items[EngineEntry.KeyOf("default")]!).Probe!;
        var pending = probe.WhenEntered("test.block", after: probe.Entries("test.block"));

        var disposed = Step(run, "engine.dispose", string.Empty);

        pending.IsCanceled.Should().BeTrue("engine.dispose closes the probe");
        disposed.Value("unreachable").Should().Be(true);
        probe.WhenEntered("test.block", after: 1).IsCanceled.Should().BeTrue("a closed probe accepts no new wait");
    }

    private static (AcceptanceRun Run, AcceptanceCase Case) Begin()
    {
        var run = FakeActionRequest.NewRun();
        return (run, run.Begin(CaseKey.From(FakeActionRequest.For("case.begin", string.Empty, run))));
    }

    private static OrderedMap Step(AcceptanceRun run, string action, string yaml, CancellationToken cancellation = default)
    {
        var request = FakeActionRequest.For(action, yaml, run, cancellation: cancellation);
        return (OrderedMap)(action switch
        {
            "engine.build" => OpaNetActions.EngineBuild(request),
            "engine.eval" => OpaNetActions.EngineEval(request),
            "engine.dispose" => OpaNetActions.EngineDispose(request),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        })!;
    }
}
