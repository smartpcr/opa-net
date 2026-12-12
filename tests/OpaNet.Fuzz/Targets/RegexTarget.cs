// -----------------------------------------------------------------------
// <copyright file="RegexTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

/// <summary>The <c>regex.*</c> builtins over seeded patterns (catastrophic backtracking, bad syntax) and subjects.</summary>
public sealed class RegexTarget : BuiltinCallTarget
{
    private static readonly string[] Patterns =
    [
        "^a+$", "(a+)+$", "(a|aa)*b", "[", "(?i)abc", "\\p{L}+", "\\d{2,}", "a{1000}", "(?P<n>x)", "^$", ".*", "\\", "[^\\]]",
        "(?:", "\\bword\\b", "\u00e9+", "*",
    ];

    private static readonly string[] Subjects = ["a", "aaaa", "b", "abc", "ABC", "\u00e9", "12", "word", " ", "\n", "{", "}", ""];

    /// <inheritdoc/>
    public override string Name => "regex";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, int> Builtins { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["regex.is_valid"] = 1,
        ["regex.match"] = 2,
        ["regex.split"] = 2,
        ["regex.globs_match"] = 2,
        ["regex.find_n"] = 3,
        ["regex.replace"] = 3,
        ["regex.find_all_string_submatch_n"] = 3,
        ["regex.template_match"] = 4,
    };

    /// <inheritdoc/>
    protected override IEnumerable<string> GenerateArgs(Random random, string builtin) => builtin switch
    {
        "regex.is_valid" => [Text(random, Patterns)],
        "regex.match" or "regex.split" or "regex.globs_match" => [Text(random, Patterns), Text(random, Subjects)],
        "regex.replace" => [Text(random, Subjects), Text(random, Patterns), Text(random, Subjects)],
        "regex.template_match" => [Text(random, "urn:{", "[a-z]+", "}", "foo"), Text(random, Subjects), "\"{\"", "\"}\""],
        _ => [Text(random, Patterns), Text(random, Subjects), random.Next(-2, 5).ToString(System.Globalization.CultureInfo.InvariantCulture)],
    };
}
