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
/// public or protected nested type. Generic types and methods carry their parameters' variance and constraints
/// (<c>where T : class</c>), so tightening a constraint changes the description. Lines are ordinal-sorted and each ends with <c>\n</c>. The assembly name never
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
                lines.Add($"{owner}: method {access}{MethodModifiers(method)}{ReturnPrefix(method.ReturnParameter)}{FormatType(method.ReturnType)} {method.Name}{GenericParameters(method)}({Parameters(method)}){MethodConstraints(method)}");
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
        var generics = GenericDeclaration(type);
        string kind;
        if (type.IsInterface)
        {
            kind = "interface" + generics;
        }
        else if (type.IsEnum)
        {
            kind = "enum" + generics + " " + FormatType(Enum.GetUnderlyingType(type));
        }
        else if (typeof(Delegate).IsAssignableFrom(type.BaseType))
        {
            var invoke = type.GetMethod("Invoke")!;
            kind = $"delegate{generics} {FormatType(invoke.ReturnType)} ({Parameters(invoke)})";
        }
        else
        {
            var record = type.IsValueType
                ? IsRecordStruct(type)
                : type.GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance) is not null;
            kind = (record ? "record " : string.Empty) + (type.IsValueType ? "struct" : "class") + generics;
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

        var constraints = type.IsGenericTypeDefinition ? Constraints(type.GetGenericArguments()) : string.Empty;
        return $"{access} {kind}{(bases.Count == 0 ? string.Empty : " : " + string.Join(", ", bases))}{constraints}";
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

    private static string MethodConstraints(MethodInfo method) =>
        method.IsGenericMethodDefinition ? Constraints(method.GetGenericArguments()) : string.Empty;

    // A type's generic parameters with their variance: "<in T, out U>"; empty for a non-generic type.
    private static string GenericDeclaration(Type type) =>
        type.IsGenericTypeDefinition
            ? "<" + string.Join(", ", type.GetGenericArguments().Select(a => Variance(a.GenericParameterAttributes) + a.Name)) + ">"
            : string.Empty;

    private static string Variance(GenericParameterAttributes attributes) =>
        (attributes & GenericParameterAttributes.VarianceMask) switch
        {
            GenericParameterAttributes.Covariant => "out ",
            GenericParameterAttributes.Contravariant => "in ",
            _ => string.Empty,
        };

    // C#-like constraint clauses, one " where T : ..." per constrained parameter in declaration order. Within a clause:
    // class / struct / unmanaged first, then the type constraints ordinal-sorted, then new(), then allows ref struct.
    private static string Constraints(Type[] parameters)
    {
        var builder = new StringBuilder();
        foreach (var parameter in parameters)
        {
            var attributes = parameter.GenericParameterAttributes;
            var isValueType = (attributes & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0;
            var clauses = new List<string>();
            if (isValueType)
            {
                var unmanaged = parameter.GetCustomAttributesData()
                    .Any(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.IsUnmanagedAttribute");
                clauses.Add(unmanaged ? "unmanaged" : "struct");
            }
            else if ((attributes & GenericParameterAttributes.ReferenceTypeConstraint) != 0)
            {
                clauses.Add("class");
            }

            // struct and unmanaged are encoded with an implicit System.ValueType constraint, which C# never spells out.
            clauses.AddRange(parameter.GetGenericParameterConstraints()
                .Where(c => !(isValueType && c == typeof(ValueType)))
                .Select(FormatType)
                .Order(StringComparer.Ordinal));

            // struct implies new(); the flag is set for it but C# does not allow both.
            if (!isValueType && (attributes & GenericParameterAttributes.DefaultConstructorConstraint) != 0)
            {
                clauses.Add("new()");
            }

            if ((attributes & GenericParameterAttributes.AllowByRefLike) != 0)
            {
                clauses.Add("allows ref struct");
            }

            if (clauses.Count > 0)
            {
                builder.Append(" where ").Append(parameter.Name).Append(" : ").Append(string.Join(", ", clauses));
            }
        }

        return builder.ToString();
    }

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
        string s => "\"" + EscapeLiteral(s, '"') + "\"",
        char c => "'" + EscapeLiteral(c.ToString(), '\'') + "'",
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    // Keeps a literal on one line so the "one line per member" contract holds and the text is line-ending independent.
    private static string EscapeLiteral(string text, char quote)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            var escaped = ch switch
            {
                '\\' => "\\\\",
                '\r' => "\\r",
                '\n' => "\\n",
                '\t' => "\\t",
                _ when ch == quote => "\\" + ch,
                _ when char.IsControl(ch) || ch is '\u2028' or '\u2029' => "\\u" + ((int)ch).ToString("x4", CultureInfo.InvariantCulture),
                _ => null,
            };

            if (escaped is null)
            {
                builder.Append(ch);
            }
            else
            {
                builder.Append(escaped);
            }
        }

        return builder.ToString();
    }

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
