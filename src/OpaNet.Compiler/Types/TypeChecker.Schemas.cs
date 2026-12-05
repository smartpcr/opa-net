// -----------------------------------------------------------------------
// <copyright file="TypeChecker.Schemas.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Ported from open-policy-agent/opa v1/ast/check.go at commit 7c0ba9d (tag v1.23.0), Apache-2.0: the schema part of
// checkRule, getSchemaType, processAnnotation, getPrefix, override and getObjectType.
namespace OpaNet.Rego.Compiler.Types;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline;

/// <content>Schema annotations: types for <c>input</c> and <c>data</c> paths in a rule's environment.</content>
public sealed partial class TypeChecker
{
    // checkRule's annotation loop body: puts the schema's type at the annotated path, merging it into the type of
    // the shortest prefix already in the environment, e.g. the input schema's object type.
    private Diagnostic? ApplySchemaAnnotation(TypeEnv env, SchemaAnnotation annot, Rule rule)
    {
        RegoType? refType;
        try
        {
            refType = this.GetSchemaType(annot);
        }
        catch (SchemaException e)
        {
            return Diagnostic.Error(DiagnosticCodes.TypeError, e.Message, rule.Location);
        }

        if (refType is null)
        {
            return null;
        }

        var reference = annot.Path;
        var (prefix, t) = GetPrefix(env, reference);
        if (t is null || prefix!.Terms.Count == reference.Terms.Count)
        {
            env.Tree.Put(reference.Terms, refType);
        }
        else
        {
            env.Tree.Put(prefix.Terms, Override(reference.Terms.Skip(prefix.Terms.Count).ToList(), t, refType));
        }

        return null;
    }

    // getSchemaType + processAnnotation: types of schemas from the set are cached by path.
    private RegoType? GetSchemaType(SchemaAnnotation annot)
    {
        if (annot.Schema is { } path)
        {
            var key = RegoText.Format(path);
            if (this.schemaTypes.TryGetValue(key, out var cached))
            {
                return cached;
            }

            if (this.schemas is null)
            {
                return null;
            }

            var schema = this.schemas.Get(path) ?? throw new SchemaException("undefined schema: " + key);
            return this.schemaTypes[key] = SchemaSet.LoadType(schema);
        }

        return SchemaSet.LoadType(annot.Definition);
    }

    // getPrefix: the shortest prefix of the ref that has a type.
    private static (Ref? Prefix, RegoType? Type) GetPrefix(TypeEnv env, Ref reference)
    {
        if (reference.Terms.Count == 1 && env.GetByRef(reference) is { } whole)
        {
            return (reference, whole);
        }

        for (var i = 1; i < reference.Terms.Count; i++)
        {
            var prefix = new Ref(reference.Terms.Take(i).ToList());
            if (env.GetByRef(prefix) is { } t)
            {
                return (prefix, t);
            }
        }

        return (null, null);
    }

    // override: replaces the type at the path within object type t by o, adding the missing keys.
    private static RegoType Override(IReadOnlyList<Term> path, RegoType t, RegoType o)
    {
        if (RegoTypes.UnwrapRecursive(t) is not ObjectType obj)
        {
            return GetObjectType(path, o, DynamicAnyAny);
        }

        var found = false;
        var props = new List<StaticProperty>();
        foreach (var prop in obj.Static)
        {
            var value = prop.Value;
            if (path.Count > 0 && RegoTypes.ComparePropertyKeys(path[0].Value, prop.Key) == 0)
            {
                found = true;
                value = path.Count == 1 ? o : Override(path.Skip(1).ToList(), value ?? RegoTypes.A, o);
            }

            props.Add(prop with { Value = value });
        }

        if (!found)
        {
            props.AddRange(GetObjectType(path, o, obj.Dynamic).Static);
        }

        return RegoTypes.NewObject(props, obj.Dynamic);
    }

    // getObjectType: {path[0]: {path[1]: ... o}}, each level with dynamic properties d.
    private static ObjectType GetObjectType(IReadOnlyList<Term> path, RegoType o, DynamicProperty? d)
    {
        RegoType tpe = o;
        for (var i = path.Count - 1; i >= 0; i--)
        {
            tpe = RegoTypes.NewObject([new StaticProperty(path[i].Value, tpe)], d);
        }

        return (ObjectType)tpe;
    }
}
