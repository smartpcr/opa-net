// -----------------------------------------------------------------------
// <copyright file="TestInventory.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

using System.Globalization;
using System.Reflection;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// The moved-test inventory of architecture 9.5 ("Test inventory rule"). <see cref="Describe(Assembly)"/> lists every
/// <c>[TestMethod]</c> of every concrete <c>[TestClass]</c> as <c>Namespace.Class.Method</c>, and every
/// <c>[DataRow]</c> of it as <c>Namespace.Class.Method [row]</c> where <c>row</c> is the row's <c>DisplayName</c>, or
/// else its arguments formatted invariantly and joined by <c>,</c>. Methods of a class marked
/// <see cref="BaselineInfrastructureAttribute"/> are left out. Lines are ordinal-sorted, unique and end with <c>\n</c>.
/// Capture and comparison use this same filter; the comparison is containment (<see cref="Missing"/>), not equality.
/// </summary>
public static class TestInventory
{
    /// <summary>Returns the inventory of the test classes in <paramref name="assembly"/>.</summary>
    public static string Describe(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return Describe(assembly.GetTypes());
    }

    /// <summary>Returns the inventory of the test classes among <paramref name="types"/>.</summary>
    public static string Describe(IEnumerable<Type> types)
    {
        ArgumentNullException.ThrowIfNull(types);

        var lines = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            if (!IsTestClass(type) || IsInfrastructure(type))
            {
                continue;
            }

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!method.IsDefined(typeof(TestMethodAttribute), inherit: false))
                {
                    continue;
                }

                var name = Escape($"{type.FullName}.{method.Name}");
                lines.Add(name);
                foreach (var row in method.GetCustomAttributes<DataRowAttribute>(inherit: false))
                {
                    lines.Add($"{name} [{Escape(RowName(row))}]");
                }
            }
        }

        var builder = new StringBuilder();
        foreach (var line in lines)
        {
            builder.Append(line).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>Returns every type of <paramref name="assembly"/> that carries the infrastructure marker, ordinal by full name.</summary>
    public static IReadOnlyList<Type> InfrastructureTypes(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return assembly.GetTypes().Where(IsInfrastructure).OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The containment rule: every line of <paramref name="baseline"/> that is absent from <paramref name="fresh"/>
    /// (a removed, renamed or no longer discovered test), ordinal-sorted.
    /// </summary>
    public static IReadOnlyList<string> Missing(string baseline, string fresh) => Difference(baseline, fresh);

    /// <summary>Every line of <paramref name="fresh"/> absent from <paramref name="baseline"/> (tests added later; informational).</summary>
    public static IReadOnlyList<string> Added(string baseline, string fresh) => Difference(fresh, baseline);

    private static bool IsTestClass(Type type) =>
        type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters && type.IsDefined(typeof(TestClassAttribute), inherit: false);

    private static bool IsInfrastructure(Type type) => type.IsDefined(typeof(BaselineInfrastructureAttribute), inherit: false);

    private static IReadOnlyList<string> Difference(string from, string without)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(without);

        var present = Lines(without).ToHashSet(StringComparer.Ordinal);
        return Lines(from).Where(l => !present.Contains(l)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
    }

    private static IEnumerable<string> Lines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Where(l => l.Length > 0);

    private static string RowName(DataRowAttribute row)
    {
        if (!string.IsNullOrEmpty(row.DisplayName))
        {
            return row.DisplayName;
        }

        return string.Join(",", (row.Data ?? [null]).Select(FormatArgument));
    }

    private static string FormatArgument(object? value) => value switch
    {
        null => "null",
        string s => s,
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        System.Collections.IEnumerable items => "[" + string.Join(",", items.Cast<object?>().Select(FormatArgument)) + "]",
        _ => value.ToString() ?? string.Empty,
    };

    // One test per line: line breaks and tabs inside a name or row are written as escapes.
    private static string Escape(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);
}
