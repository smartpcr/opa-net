// -----------------------------------------------------------------------
// <copyright file="ApiSurface.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// Describes the public and protected surface of a set of types as text, for the preservation baselines of the moves
/// (architecture 9.5): one line per type and per public or protected member signature (constructors, methods,
/// operators, properties with their visible accessors, fields with constant values, events), plus the same for every
/// public or protected nested type. Lines are ordinal-sorted and each ends with <c>\n</c>. The assembly name never
/// appears, so a type that moves to another assembly in the same namespace describes identically. Reference-type
/// nullability annotations are not part of the description.
/// </summary>
public static class ApiSurface
{
    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>Returns the description of <paramref name="types"/> and their visible nested types.</summary>
    public static string Describe(IEnumerable<Type> types)
    {
        ArgumentNullException.ThrowIfNull(types);

        var lines = new List<string>();
        var seen = new HashSet<Type>();
        foreach (var type in types)
        {
            ArgumentNullException.ThrowIfNull(type, nameof(types));
            DescribeType(type, lines, seen);
        }

        lines.Sort(StringComparer.Ordinal);
        var builder = new StringBuilder();
        foreach (var line in lines)
        {
            builder.Append(line).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>Formats <paramref name="type"/> the way <see cref="Describe"/> does (namespace-qualified, C#-like generics).</summary>
    public static string FormatType(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (type.IsByRef || type.IsPointer || type.IsArray)
        {
            var element = FormatType(type.GetElementType()!);
            return type.IsByRef ? element
                : type.IsPointer ? element + "*"
                : element + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        }

        if (type.IsGenericParameter)
        {
            return type.Name;
        }

        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            return FormatType(underlying) + "?";
        }

        return FormatNamed(type, type.IsGenericType ? type.GetGenericArguments() : Type.EmptyTypes);
    }

    private static void DescribeType(Type type, List<string> lines, HashSet<Type> seen)
    {
        if (!seen.Add(type))
        {
            return;
        }

        var owner = FormatType(type);
        lines.Add($"{owner}: type {TypeHeader(type)}");

        var accessors = new HashSet<MethodInfo>();
        foreach (var property in type.GetProperties(Declared))
        {
            accessors.UnionWith(property.GetAccessors(nonPublic: true));
            if (Property(property) is { } text)
            {
                lines.Add($"{owner}: property {text}");
            }
        }

        foreach (var @event in type.GetEvents(Declared))
        {
            var add = @event.GetAddMethod(nonPublic: true);
            accessors.UnionWith(new[] { add, @event.GetRemoveMethod(nonPublic: true), @event.GetRaiseMethod(nonPublic: true) }.OfType<MethodInfo>());
            if (add is not null && Access(add) is { } access)
            {
                lines.Add($"{owner}: event {access}{MethodModifiers(add)}{FormatType(@event.EventHandlerType!)} {@event.Name}");
            }
        }

        foreach (var constructor in type.GetConstructors(Declared))
        {
            if (Access(constructor) is { } access)
            {
                lines.Add($"{owner}: constructor {access}{(constructor.IsStatic ? "static " : string.Empty)}{StripArity(type.Name)}({Parameters(constructor)})");
            }
        }

        foreach (var method in type.GetMethods(Declared))
        {
            if (!accessors.Contains(method) && Access(method) is { } access)
            {
                lines.Add($"{owner}: method {access}{MethodModifiers(method)}{ReturnPrefix(method.ReturnParameter)}{FormatType(method.ReturnType)} {method.Name}{GenericParameters(method)}({Parameters(method)})");
            }
        }

        foreach (var field in type.GetFields(Declared))
        {
            if (field.IsSpecialName || FieldAccess(field) is not { } access)
            {
                continue;
            }

            var modifiers = field.IsLiteral ? "const " : (field.IsStatic ? "static " : string.Empty) + (field.IsInitOnly ? "readonly " : string.Empty);
            var value = field.IsLiteral ? " = " + FormatValue(field.GetRawConstantValue()) : string.Empty;
            lines.Add($"{owner}: field {access}{modifiers}{FormatType(field.FieldType)} {field.Name}{value}");
        }

        foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (nested.IsNestedPublic || nested.IsNestedFamily || nested.IsNestedFamORAssem)
            {
                DescribeType(nested, lines, seen);
            }
        }
    }

    private static string TypeHeader(Type type)
    {
        var access = type.IsPublic || type.IsNestedPublic ? "public"
            : type.IsNestedFamily ? "protected"
            : type.IsNestedFamORAssem ? "protected internal"
            : "internal";
        string kind;
        if (type.IsInterface)
        {
            kind = "interface";
        }
        else if (type.IsEnum)
        {
            kind = "enum " + FormatType(Enum.GetUnderlyingType(type));
        }
        else if (typeof(Delegate).IsAssignableFrom(type.BaseType))
        {
            var invoke = type.GetMethod("Invoke")!;
            kind = $"delegate {FormatType(invoke.ReturnType)} ({Parameters(invoke)})";
        }
        else
        {
            var record = type.IsValueType
                ? IsRecordStruct(type)
                : type.GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance) is not null;
            kind = (record ? "record " : string.Empty) + (type.IsValueType ? "struct" : "class");
            if (!type.IsValueType)
            {
                kind = (type.IsAbstract && type.IsSealed ? "static " : type.IsAbstract ? "abstract " : type.IsSealed ? "sealed " : string.Empty) + kind;
            }
        }

        var bases = new List<string>();
        if (type.BaseType is { } baseType && baseType != typeof(object) && baseType != typeof(ValueType) && baseType != typeof(Enum)
            && !typeof(Delegate).IsAssignableFrom(baseType))
        {
            bases.Add(FormatType(baseType));
        }

        // An enum's interfaces all come from System.Enum and vary with the runtime, not with the type.
        if (!type.IsEnum)
        {
            bases.AddRange(type.GetInterfaces().Select(FormatType).Order(StringComparer.Ordinal));
        }

        return $"{access} {kind}{(bases.Count == 0 ? string.Empty : " : " + string.Join(", ", bases))}";
    }

    // A record struct has a compiler-generated PrintMembers method; a plain struct does not.
    private static bool IsRecordStruct(Type type) =>
        type.GetMethod("PrintMembers", BindingFlags.NonPublic | BindingFlags.Instance, [typeof(StringBuilder)]) is not null;

    private static string? Property(PropertyInfo property)
    {
        var getter = property.GetGetMethod(nonPublic: true);
        var setter = property.GetSetMethod(nonPublic: true);
        var getAccess = getter is null ? null : Access(getter);
        var setAccess = setter is null ? null : Access(setter);
        if (getAccess is null && setAccess is null)
        {
            return null;
        }

        // The property is as visible as its most visible accessor; an accessor less visible than that is qualified.
        var propertyAccess = getAccess == "public " || setAccess == "public " ? "public "
            : getAccess == "protected internal " || setAccess == "protected internal " ? "protected internal "
            : "protected ";
        var representative = getAccess == propertyAccess ? getter! : setter!;
        var accessorList = new StringBuilder();
        if (getAccess is not null)
        {
            accessorList.Append(getAccess == propertyAccess ? string.Empty : getAccess).Append("get; ");
        }

        if (setAccess is not null)
        {
            var init = setter!.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit));
            accessorList.Append(setAccess == propertyAccess ? string.Empty : setAccess).Append(init ? "init; " : "set; ");
        }

        var indexParameters = property.GetIndexParameters();
        var name = indexParameters.Length == 0 ? property.Name : $"this[{Parameters(indexParameters)}]";
        return $"{propertyAccess}{MethodModifiers(representative)}{ReturnPrefix(getter?.ReturnParameter)}{FormatType(property.PropertyType)} {name} {{ {accessorList}}}";
    }

    private static string? Access(MethodBase method) =>
        method.IsPublic ? "public "
        : method.IsFamily ? "protected "
        : method.IsFamilyOrAssembly ? "protected internal "
        : null;

    private static string? FieldAccess(FieldInfo field) =>
        field.IsPublic ? "public "
        : field.IsFamily ? "protected "
        : field.IsFamilyOrAssembly ? "protected internal "
        : null;

    private static string MethodModifiers(MethodInfo method)
    {
        if (method.IsStatic)
        {
            return method.IsAbstract ? "static abstract " : method.IsVirtual ? "static virtual " : "static ";
        }

        if (method.DeclaringType is { IsInterface: true })
        {
            return method.IsAbstract ? "abstract " : string.Empty;
        }

        var isOverride = method.GetBaseDefinition().DeclaringType != method.DeclaringType;
        if (isOverride)
        {
            return (method.IsFinal ? "sealed " : string.Empty) + (method.IsAbstract ? "abstract " : string.Empty) + "override ";
        }

        return method.IsAbstract ? "abstract "
            : method.IsVirtual && !method.IsFinal ? "virtual "
            : string.Empty;
    }

    private static string ReturnPrefix(ParameterInfo? returnParameter)
    {
        if (returnParameter is null || !returnParameter.ParameterType.IsByRef)
        {
            return string.Empty;
        }

        return returnParameter.GetRequiredCustomModifiers().Contains(typeof(InAttribute)) ? "ref readonly " : "ref ";
    }

    private static string GenericParameters(MethodInfo method) =>
        method.IsGenericMethodDefinition ? "<" + string.Join(", ", method.GetGenericArguments().Select(a => a.Name)) + ">" : string.Empty;

    private static string Parameters(MethodBase method) => Parameters(method.GetParameters());

    private static string Parameters(ParameterInfo[] parameters) =>
        string.Join(", ", parameters.Select(p =>
        {
            var prefix = p.IsDefined(typeof(ParamArrayAttribute), false) ? "params "
                : !p.ParameterType.IsByRef ? string.Empty
                : p.IsOut ? "out "
                : p.IsIn ? "in "
                : "ref ";
            var value = p.HasDefaultValue ? " = " + FormatValue(p.RawDefaultValue) : string.Empty;
            return $"{prefix}{FormatType(p.ParameterType)} {p.Name}{value}";
        }));

    private static string FormatValue(object? value) => value switch
    {
        null => "null",
        string s => "\"" + s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"",
        char c => "'" + c + "'",
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    private static string FormatNamed(Type type, Type[] arguments)
    {
        var definition = type.IsGenericType && !type.IsGenericTypeDefinition ? type.GetGenericTypeDefinition() : type;
        string prefix;
        var parentCount = 0;
        if (definition.IsNested)
        {
            var parent = definition.DeclaringType!;
            parentCount = parent.IsGenericTypeDefinition ? parent.GetGenericArguments().Length : 0;
            prefix = FormatNamed(parent, arguments.Take(parentCount).ToArray()) + "+";
        }
        else
        {
            prefix = string.IsNullOrEmpty(definition.Namespace) ? string.Empty : definition.Namespace + ".";
        }

        var own = arguments.Skip(parentCount).ToArray();
        var name = prefix + StripArity(definition.Name);
        return own.Length == 0 ? name : name + "<" + string.Join(", ", own.Select(FormatType)) + ">";
    }

    private static string StripArity(string name)
    {
        var tick = name.IndexOf('`', StringComparison.Ordinal);
        return tick < 0 ? name : name[..tick];
    }
}
