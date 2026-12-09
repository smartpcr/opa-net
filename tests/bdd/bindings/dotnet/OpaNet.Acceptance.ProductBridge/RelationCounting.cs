// -----------------------------------------------------------------------
// <copyright file="RelationCounting.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using System.Reflection;
using System.Reflection.Emit;
using OpaNet.Rego.Runtime;

/// <summary>
/// Counts calls of relation builtins (builtins with many results, such as <c>walk</c>). The evaluator recognises them
/// by the product's internal <c>IRelationBuiltin</c> interface and calls its <c>Enumerate</c> instead of
/// <see cref="IBuiltinImplementation.Invoke"/>, so a plain decorator would turn <c>walk</c> into a one-result builtin.
/// The decorator here is emitted to implement that interface too: the dynamic assembly carries
/// <c>IgnoresAccessChecksToAttribute</c> for the product runtime, as <c>System.Reflection.DispatchProxy</c> does for
/// non-public interfaces. Every call is forwarded unchanged; the counter is bumped once per call before it.
/// </summary>
internal static class RelationCounting
{
    private const string RelationInterfaceName = "OpaNet.Rego.Runtime.IRelationBuiltin";

    private static readonly Type? RelationInterface = typeof(IBuiltinImplementation).Assembly.GetType(RelationInterfaceName);

    private static readonly Lazy<ConstructorInfo> ProxyConstructor = new(Emit);

    /// <summary>Gets whether <paramref name="implementation"/> is a relation builtin.</summary>
    public static bool IsRelation(IBuiltinImplementation implementation) =>
        RelationInterface is { } relation && relation.IsInstanceOfType(implementation);

    /// <summary>Wraps a relation builtin so that each call runs <paramref name="onCall"/> first.</summary>
    public static IBuiltinImplementation Wrap(IBuiltinImplementation relation, Action onCall)
    {
        ArgumentNullException.ThrowIfNull(relation);
        ArgumentNullException.ThrowIfNull(onCall);
        return (IBuiltinImplementation)ProxyConstructor.Value.Invoke([relation, onCall]);
    }

    private static ConstructorInfo Emit()
    {
        var relation = RelationInterface
            ?? throw new InvalidOperationException($"{RelationInterfaceName} is not in {typeof(IBuiltinImplementation).Assembly.GetName().Name}");
        var name = new AssemblyName("OpaNet.Acceptance.ProductBridge.RelationCounting");
        var assembly = AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.Run);
        var module = assembly.DefineDynamicModule(name.Name!);

        // The runtime honours an attribute of this full name from any assembly; it lets the proxy implement the
        // product's internal interface and call its members.
        var ignores = module.DefineType(
            "System.Runtime.CompilerServices.IgnoresAccessChecksToAttribute",
            TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class,
            typeof(Attribute));
        var ignoresCtor = ignores.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(string)]);
        var il = ignoresCtor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(Attribute).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, Type.EmptyTypes)!);
        il.Emit(OpCodes.Ret);
        var ignoresType = ignores.CreateType();
        assembly.SetCustomAttribute(new CustomAttributeBuilder(
            ignoresType.GetConstructor([typeof(string)])!,
            [relation.Assembly.GetName().Name!]));

        var proxy = module.DefineType(
            "CountingRelationBuiltin",
            TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class,
            typeof(object),
            [relation, typeof(IBuiltinImplementation)]);
        var inner = proxy.DefineField("inner", relation, FieldAttributes.Private | FieldAttributes.InitOnly);
        var onCall = proxy.DefineField("onCall", typeof(Action), FieldAttributes.Private | FieldAttributes.InitOnly);

        var ctor = proxy.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [relation, typeof(Action)]);
        il = ctor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, inner);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Stfld, onCall);
        il.Emit(OpCodes.Ret);

        var members = typeof(IBuiltinImplementation).GetMethods()
            .Concat(relation.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly));
        foreach (var method in members)
        {
            var parameters = method.GetParameters().Select(p => p.ParameterType).ToArray();
            var body = proxy.DefineMethod(
                $"{method.DeclaringType!.Name}.{method.Name}",
                MethodAttributes.Private | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                method.ReturnType,
                parameters);
            il = body.GetILGenerator();

            // Name is not a call; Invoke and Enumerate are (the evaluator uses exactly one of them per call).
            if (!method.IsSpecialName)
            {
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, onCall);
                il.Emit(OpCodes.Callvirt, typeof(Action).GetMethod(nameof(Action.Invoke))!);
            }

            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, inner);
            for (var i = 1; i <= parameters.Length; i++)
            {
                il.Emit(OpCodes.Ldarg, i);
            }

            il.Emit(OpCodes.Callvirt, method);
            il.Emit(OpCodes.Ret);
            proxy.DefineMethodOverride(body, method);
        }

        return proxy.CreateType().GetConstructor([relation, typeof(Action)])!;
    }
}
