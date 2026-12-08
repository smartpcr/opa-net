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
/// <param name="Actions">The actions of the case's own steps (<c>setup</c>, <c>steps</c>, <c>cleanup</c>, and the step a <c>wait</c> polls), distinct, in first-use order.</param>
/// <param name="HookActions">The actions of the suite hooks that run around the case (<c>beforeEach</c>, <c>afterEach</c>).</param>
/// <param name="Values">Every scalar parameter value of the case's steps, sentences excluded (used to find fixture references).</param>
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

    private static readonly string[] HookLists = ["beforeAll", "beforeEach", "afterEach", "afterAll"];

    private static readonly HashSet<string> SentenceKeys = new(StringComparer.Ordinal)
    {
        "given", "when", "then", "and", "but", "name", "description", "action",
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

        var hookActions = new List<string>();
        foreach (var hook in HookLists)
        {
            CollectActions(root.List(hook), hookActions);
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
            var values = new List<string>();
            foreach (var list in StepLists)
            {
                CollectActions(test.List(list), actions);
                CollectValues(test.List(list), values);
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

    private static void CollectActions(List<object?>? steps, List<string> actions)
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

            if (step.TryGet("forStep", out var polled) && polled is OrderedMap polledStep)
            {
                CollectActions([polledStep], actions);
            }
        }
    }

    private static void CollectValues(List<object?>? steps, List<string> values)
    {
        if (steps is null)
        {
            return;
        }

        foreach (var step in steps.OfType<OrderedMap>())
        {
            foreach (var key in step.Keys.Where(k => !SentenceKeys.Contains(k)))
            {
                CollectScalars(step.Value(key), values);
            }
        }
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
}
