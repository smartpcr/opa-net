// -----------------------------------------------------------------------
// <copyright file="LedgerSuite.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Ledger;

using Bdd.Suite.Model;

/// <summary>One case of a suite as the ledger sees it: its tags, where they sit in the text, and what it uses.</summary>
/// <param name="Suite">The suite file name without extension, for example <c>01-rego-language</c>.</param>
/// <param name="Index">The case's index in the suite's <c>tests</c> list.</param>
/// <param name="Name">The case name.</param>
/// <param name="Tags">The case's own tags, classified.</param>
/// <param name="TagsSpan">The <c>tags</c> flow sequence located in the suite text.</param>
/// <param name="Actions">The actions of the case's own steps (<c>setup</c>, <c>steps</c>, <c>cleanup</c>, the step a <c>wait</c> polls, and the steps of the meta steps it uses), distinct, in first-use order.</param>
/// <param name="HookActions">The actions of the suite-level lists that run with the case (<c>setup</c>, <c>beforeEach</c>, <c>afterEach</c>, <c>teardown</c>).</param>
/// <param name="Values">Every scalar parameter value of the suite-level lists and the case's steps, sentences excluded (used to find fixture references).</param>
public sealed record LedgerCase(
    string Suite,
    int Index,
    string Name,
    TagSet Tags,
    FlowSequence TagsSpan,
    IReadOnlyList<string> Actions,
    IReadOnlyList<string> HookActions,
    IReadOnlyList<string> Values)
{
    /// <summary>Gets the actions a run of the case invokes: the hooks and its own steps, distinct.</summary>
    public IEnumerable<string> AllActions => this.HookActions.Concat(this.Actions).Distinct(StringComparer.Ordinal);
}

/// <summary>A suite file read for the ledger: its exact text and its cases.</summary>
public sealed class LedgerSuite
{
    private static readonly string[] StepLists = ["setup", "steps", "cleanup"];

    /// <summary>The suite-level step lists of suite.schema.json that run whenever a case of the suite runs.</summary>
    private static readonly string[] SuiteLists = ["setup", "beforeEach", "afterEach", "teardown"];

    private static readonly HashSet<string> SentenceKeys = new(StringComparer.Ordinal)
    {
        "given", "when", "then", "and", "but", "name", "description", "action", "meta",
    };

    private LedgerSuite(string name, string text, IReadOnlyList<LedgerCase> cases)
    {
        this.Name = name;
        this.Text = text;
        this.Cases = cases;
    }

    /// <summary>Gets the suite file name without extension.</summary>
    public string Name { get; }

    /// <summary>Gets the suite text exactly as read.</summary>
    public string Text { get; }

    /// <summary>Gets the cases in suite order.</summary>
    public IReadOnlyList<LedgerCase> Cases { get; }

    /// <summary>Reads a suite file.</summary>
    /// <param name="path">The suite file.</param>
    /// <returns>The suite.</returns>
    public static LedgerSuite Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Parse(Path.GetFileNameWithoutExtension(path), File.ReadAllText(path));
    }

    /// <summary>Parses suite text.</summary>
    /// <param name="name">The suite name used in reports.</param>
    /// <param name="text">The suite text.</param>
    /// <returns>The suite.</returns>
    /// <exception cref="FormatException">The suite has no <c>tests</c> list or a case's <c>tags</c> is not a flow sequence.</exception>
    public static LedgerSuite Parse(string name, string text)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(text);
        var document = SuiteDocument.Load(text);
        if (document.Value is not OrderedMap root || root.List("tests") is not { } tests)
        {
            throw new FormatException($"{name}: the suite has no 'tests' list");
        }

        var metaSteps = new Dictionary<string, OrderedMap>(StringComparer.Ordinal);
        foreach (var definition in (root.List("metaSteps") ?? []).OfType<OrderedMap>())
        {
            if (definition.Text("name") is { Length: > 0 } metaName)
            {
                metaSteps[metaName] = definition;
            }
        }

        var hookActions = new List<string>();
        var hookValues = new List<string>();
        var hookWalker = new StepWalker(name, metaSteps, hookActions, hookValues);
        foreach (var list in SuiteLists)
        {
            hookWalker.Walk(root.List(list));
        }

        var lineStarts = LineStarts(text);
        var cases = new List<LedgerCase>(tests.Count);
        for (var i = 0; i < tests.Count; i++)
        {
            if (tests[i] is not OrderedMap test)
            {
                throw new FormatException($"{name}: tests[{i}] is not a mapping");
            }

            var caseName = test.Text("name") ?? $"tests[{i}]";
            var pointer = $"/tests/{i}/tags";
            if (!document.TryAt(pointer, out var position) || test.List("tags") is not { } tagValues)
            {
                throw new FormatException($"{name}: case '{caseName}' has no 'tags' list");
            }

            var offset = lineStarts[position.Value.Line - 1] + position.Value.Column - 1;
            FlowSequence span;
            try
            {
                span = FlowSequence.Scan(text, offset);
            }
            catch (FormatException exception)
            {
                throw new FormatException($"{name}: case '{caseName}': 'tags' must be a flow sequence ({exception.Message})", exception);
            }

            var tags = tagValues.Select(t => Convert.ToString(t, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty).ToArray();
            if (!tags.SequenceEqual(span.Items.Select(item => item.Value), StringComparer.Ordinal))
            {
                throw new FormatException($"{name}: case '{caseName}': the located 'tags' text does not match the parsed tags");
            }

            var actions = new List<string>();
            var values = new List<string>(hookValues);
            var walker = new StepWalker($"{name}: case '{caseName}'", metaSteps, actions, values);
            foreach (var list in StepLists)
            {
                walker.Walk(test.List(list));
            }

            cases.Add(new LedgerCase(
                name,
                i,
                caseName,
                TagSet.Parse(tags),
                span,
                actions.Distinct(StringComparer.Ordinal).ToArray(),
                hookActions.Distinct(StringComparer.Ordinal).ToArray(),
                values));
        }

        return new LedgerSuite(name, text, cases);
    }

    private static List<int> LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }

        return starts;
    }

    private static void CollectScalars(object? node, List<string> values)
    {
        switch (node)
        {
            case string text:
                values.Add(text);
                break;
            case OrderedMap map:
                foreach (var key in map.Keys)
                {
                    CollectScalars(map.Value(key), values);
                }

                break;
            case List<object?> list:
                foreach (var item in list)
                {
                    CollectScalars(item, values);
                }

                break;
        }
    }

    /// <summary>
    /// Collects the actions and parameter values of a step list: each step's <c>action</c>, the step a <c>wait</c>
    /// polls (<c>forStep</c>), and the steps of every meta step it uses, resolved through the suite's
    /// <c>metaSteps</c>. A meta step the suite does not define, or one that uses itself, is an error, so a
    /// dependency can never be hidden from the ledger.
    /// </summary>
    private sealed class StepWalker(
        string where,
        IReadOnlyDictionary<string, OrderedMap> metaSteps,
        List<string> actions,
        List<string> values)
    {
        private readonly Stack<string> expanding = new();

        public void Walk(List<object?>? steps)
        {
            if (steps is null)
            {
                return;
            }

            foreach (var step in steps.OfType<OrderedMap>())
            {
                if (step.Text("action") is { Length: > 0 } action)
                {
                    actions.Add(action);
                }

                foreach (var key in step.Keys.Where(k => !SentenceKeys.Contains(k) && k != "forStep"))
                {
                    CollectScalars(step.Value(key), values);
                }

                if (step.TryGet("forStep", out var polled) && polled is OrderedMap polledStep)
                {
                    this.Walk([polledStep]);
                }

                if (step.Text("meta") is { Length: > 0 } metaName)
                {
                    this.Expand(metaName);
                }
            }
        }

        private void Expand(string metaName)
        {
            if (!metaSteps.TryGetValue(metaName, out var definition))
            {
                throw new FormatException($"{where}: meta step '{metaName}' is not defined in the suite's 'metaSteps'");
            }

            if (this.expanding.Contains(metaName, StringComparer.Ordinal))
            {
                throw new FormatException($"{where}: meta step '{metaName}' uses itself");
            }

            this.expanding.Push(metaName);
            this.Walk(definition.List("steps"));
            this.expanding.Pop();
        }
    }
}
