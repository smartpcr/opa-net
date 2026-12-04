// -----------------------------------------------------------------------
// <copyright file="AstJsonWriter.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Ast;

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Writes the <c>opa parse --format json</c> shape of a <see cref="Module"/> (architecture.md 2.1), porting the
/// field order and omission rules of upstream <c>policy_jsonv2.go</c>, <c>term_jsonv2.go</c> and
/// <c>annotations_jsonv2.go</c>. Object items and set elements are emitted in <see cref="AstComparer"/> order.
/// </summary>
public static class AstJsonWriter
{
    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Writes <paramref name="module"/> as indented JSON.</summary>
    /// <param name="module">The module.</param>
    /// <param name="includeLocations">
    /// Whether to emit <c>location</c> on nodes (<c>--json-include locations</c>). Comment locations are always emitted.
    /// </param>
    public static string Write(Module module, bool includeLocations = false)
    {
        ArgumentNullException.ThrowIfNull(module);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            new Emitter(writer, includeLocations).Module(module);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>Writes <paramref name="module"/> to <paramref name="writer"/>.</summary>
    public static void Write(Utf8JsonWriter writer, Module module, bool includeLocations = false)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(module);
        new Emitter(writer, includeLocations).Module(module);
    }

    private sealed class Emitter(Utf8JsonWriter w, bool includeLocations)
    {
        public void Module(Module module)
        {
            w.WriteStartObject();
            w.WritePropertyName("package");
            this.Package(module.Package);
            this.Array("imports", module.Imports, this.Import);
            this.Array("annotations", module.Annotations, this.Annotations);
            this.Array("rules", module.Rules, this.Rule);
            this.Array("comments", module.Comments, this.Comment);
            w.WriteEndObject();
        }

        private void Package(Package package)
        {
            w.WriteStartObject();
            this.LocationField(package);
            w.WritePropertyName("path");
            this.Terms(package.Path.Terms);
            w.WriteEndObject();
        }

        private void Import(Import import)
        {
            w.WriteStartObject();
            w.WritePropertyName("path");
            this.Term(import.Path);
            this.LocationField(import);
            if (includeLocations && import.AliasLocation is not null)
            {
                w.WritePropertyName("alias_location");
                this.Location(import.AliasLocation);
            }

            if (!string.IsNullOrEmpty(import.Alias))
            {
                w.WriteString("alias", import.Alias);
            }

            w.WriteEndObject();
        }

        private void Rule(Rule rule)
        {
            w.WriteStartObject();
            if (rule.Default)
            {
                w.WriteBoolean("default", true);
            }

            if (rule.Else is not null)
            {
                w.WritePropertyName("else");
                this.Rule(rule.Else);
            }

            w.WritePropertyName("head");
            this.Head(rule.Head);
            w.WritePropertyName("body");
            this.Body(rule.Body);
            this.Array("annotations", rule.Annotations, this.Annotations);
            this.LocationField(rule);
            w.WriteEndObject();
        }

        private void Head(Head head)
        {
            w.WriteStartObject();
            if (!string.IsNullOrEmpty(head.Name))
            {
                w.WriteString("name", head.Name);
            }

            w.WritePropertyName("ref");
            this.Terms(head.Reference.Terms);
            this.Array("args", head.Args, this.Term);
            this.TermField("key", head.Key);
            this.TermField("value", head.Value);
            if (head.Assign)
            {
                w.WriteBoolean("assign", true);
            }

            this.LocationField(head);
            w.WriteEndObject();
        }

        private void Body(Body body)
        {
            w.WriteStartArray();
            foreach (var expr in body.Exprs)
            {
                this.Expr(expr);
            }

            w.WriteEndArray();
        }

        private void Expr(Expr expr)
        {
            w.WriteStartObject();
            w.WriteNumber("index", expr.Index);
            this.LocationField(expr);
            if (expr.Negated)
            {
                w.WriteBoolean("negated", true);
            }

            if (expr.Generated)
            {
                w.WriteBoolean("generated", true);
            }

            w.WritePropertyName("terms");
            switch (expr.Terms)
            {
                case Term term:
                    this.Term(term);
                    break;
                case CallTerms call:
                    this.Terms(call.Terms);
                    break;
                case SomeDecl some:
                    w.WriteStartObject();
                    w.WritePropertyName("symbols");
                    this.Terms(some.Symbols);
                    this.LocationField(some);
                    w.WriteEndObject();
                    break;
                case Every every:
                    this.Every(every);
                    break;
                case Not not:
                    w.WriteStartObject();
                    w.WriteString("type", "not");
                    w.WritePropertyName("body");
                    this.Body(not.Body);
                    w.WriteBoolean("explicit_body", not.ExplicitBody);
                    // cmd/parse.go's NodeToggle has no Not entry, so `opa parse` never writes its location.
                    w.WriteEndObject();
                    break;
                case LogicalAnd and:
                    this.Logical("and", and.Lhs, and.Rhs, and.ExplicitLhs, and.ExplicitRhs);
                    break;
                case LogicalOr or:
                    this.Logical("or", or.Lhs, or.Rhs, or.ExplicitLhs, or.ExplicitRhs);
                    break;
            }

            this.Array("with", expr.With, this.With);
            w.WriteEndObject();
        }

        private void Every(Every every)
        {
            w.WriteStartObject();
            w.WritePropertyName("key");
            if (every.Key is null)
            {
                w.WriteNullValue();
            }
            else
            {
                this.Term(every.Key);
            }

            this.TermField("value", every.Value);
            this.TermField("domain", every.Domain);
            w.WritePropertyName("body");
            this.Body(every.Body);
            this.LocationField(every);
            w.WriteEndObject();
        }

        private void Logical(string type, Body lhs, Body rhs, bool explicitLhs, bool explicitRhs)
        {
            w.WriteStartObject();
            w.WriteString("type", type);
            w.WritePropertyName("lhs");
            this.Body(lhs);
            w.WritePropertyName("rhs");
            this.Body(rhs);
            if (explicitLhs)
            {
                w.WriteBoolean("explicit_lhs", true);
            }

            if (explicitRhs)
            {
                w.WriteBoolean("explicit_rhs", true);
            }

            // `opa parse --json-include locations` toggles every node kind but And/Or (cmd/parse.go NodeToggle).
            w.WriteEndObject();
        }

        private void With(With with)
        {
            w.WriteStartObject();
            this.TermField("target", with.Target);
            this.TermField("value", with.Value);
            this.LocationField(with);
            w.WriteEndObject();
        }

        private void Comment(Comment comment)
        {
            // Upstream's Comment has no JSON tags: capitalised keys, base64 text, and the location always written.
            w.WriteStartObject();
            w.WriteBase64String("Text", comment.Text.Span);
            w.WritePropertyName("Location");
            if (comment.Location is null)
            {
                w.WriteNullValue();
            }
            else
            {
                this.Location(comment.Location);
            }

            w.WriteEndObject();
        }

        private void Annotations(Annotations a)
        {
            w.WriteStartObject();
            if (!string.IsNullOrEmpty(a.Description))
            {
                w.WriteString("description", a.Description);
            }

            if (a.Entrypoint)
            {
                w.WriteBoolean("entrypoint", true);
            }

            this.Array("organizations", a.Organizations, w.WriteStringValue);
            this.Array("related_resources", a.RelatedResources, r =>
            {
                w.WriteStartObject();
                w.WriteString("ref", r.Ref);
                if (!string.IsNullOrEmpty(r.Description))
                {
                    w.WriteString("description", r.Description);
                }

                w.WriteEndObject();
            });
            this.Array("authors", a.Authors, author =>
            {
                w.WriteStartObject();
                w.WriteString("name", author.Name);
                if (!string.IsNullOrEmpty(author.Email))
                {
                    w.WriteString("email", author.Email);
                }

                w.WriteEndObject();
            });
            this.Array("schemas", a.Schemas, this.Schema);
            if (a.Custom is { Count: > 0 })
            {
                w.WritePropertyName("custom");
                this.Json(a.Custom);
            }

            w.WriteString("scope", a.Scope);
            if (!string.IsNullOrEmpty(a.Title))
            {
                w.WriteString("title", a.Title);
            }

            this.LocationField(a);
            w.WriteEndObject();
        }

        private void Schema(SchemaAnnotation schema)
        {
            w.WriteStartObject();

            // Path terms are parsed from the YAML key on their own, so upstream never emits their locations.
            w.WritePropertyName("path");
            w.WriteStartArray();
            foreach (var term in schema.Path.Terms)
            {
                w.WriteStartObject();
                w.WriteString("type", term.Value.TypeName);
                w.WritePropertyName("value");
                this.Value(term.Value);
                w.WriteEndObject();
            }

            w.WriteEndArray();
            if (schema.Schema is not null)
            {
                w.WritePropertyName("schema");
                this.Terms(schema.Schema.Terms);
            }

            if (schema.Definition is not null)
            {
                w.WritePropertyName("definition");
                this.Json(schema.Definition);
            }

            w.WriteEndObject();
        }

        private void Term(Term term)
        {
            w.WriteStartObject();
            this.LocationField(term);
            w.WriteString("type", term.Value.TypeName);
            w.WritePropertyName("value");
            this.Value(term.Value);
            w.WriteEndObject();
        }

        private void Value(AstValue value)
        {
            switch (value)
            {
                case NullValue:
                    // Upstream encodes null as an empty object, "the representation callers have come to expect".
                    w.WriteStartObject();
                    w.WriteEndObject();
                    break;
                case BooleanValue b:
                    w.WriteBooleanValue(b.Value);
                    break;
                case NumberValue n:
                    w.WriteRawValue(n.Text.Length == 0 ? "0" : n.Text);
                    break;
                case StringValue s:
                    w.WriteStringValue(s.Value);
                    break;
                case Var v:
                    w.WriteStringValue(v.Name);
                    break;
                case Ref r:
                    this.Terms(r.Terms);
                    break;
                case ArrayValue a:
                    this.Terms(a.Elements);
                    break;
                case SetValue s:
                    this.Terms(AstComparer.Sorted(s.Elements));
                    break;
                case Call c:
                    this.Terms(c.Terms);
                    break;
                case ObjectValue o:
                    w.WriteStartArray();
                    foreach (var item in AstComparer.SortedItems(o))
                    {
                        w.WriteStartArray();
                        this.Term(item.Key);
                        this.Term(item.Value);
                        w.WriteEndArray();
                    }

                    w.WriteEndArray();
                    break;
                case ArrayComprehension ac:
                    this.Comprehension(null, ac.Term, ac.Body);
                    break;
                case SetComprehension sc:
                    this.Comprehension(null, sc.Term, sc.Body);
                    break;
                case ObjectComprehension oc:
                    this.Comprehension(oc.Key, oc.Value, oc.Body);
                    break;
                case TemplateString ts:
                    this.Template(ts);
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported AST value {value.GetType().Name}.");
            }
        }

        private void Comprehension(Term? key, Term term, Body body)
        {
            w.WriteStartObject();
            if (key is null)
            {
                this.TermField("term", term);
            }
            else
            {
                this.TermField("key", key);
                this.TermField("value", term);
            }

            w.WritePropertyName("body");
            this.Body(body);
            w.WriteEndObject();
        }

        private void Template(TemplateString template)
        {
            w.WriteStartObject();

            // Parts has no omitempty tag; a template without parts is a nil slice upstream, written as null.
            w.WritePropertyName("parts");
            if (template.Parts.Count == 0)
            {
                w.WriteNullValue();
            }
            else
            {
                w.WriteStartArray();
                foreach (var part in template.Parts)
                {
                    if (part is Expr expr)
                    {
                        this.Expr(expr);
                    }
                    else
                    {
                        this.Term((Term)part);
                    }
                }

                w.WriteEndArray();
            }

            w.WriteBoolean("multi_line", template.MultiLine);
            w.WriteEndObject();
        }

        private void Terms(IReadOnlyList<Term> terms)
        {
            w.WriteStartArray();
            foreach (var term in terms)
            {
                this.Term(term);
            }

            w.WriteEndArray();
        }

        private void TermField(string name, Term? term)
        {
            if (term is not null)
            {
                w.WritePropertyName(name);
                this.Term(term);
            }
        }

        private void Array<T>(string name, IReadOnlyList<T> items, Action<T> write)
        {
            if (items.Count == 0)
            {
                return;
            }

            w.WritePropertyName(name);
            w.WriteStartArray();
            foreach (var item in items)
            {
                write(item);
            }

            w.WriteEndArray();
        }

        private void LocationField(AstNode node)
        {
            if (includeLocations && node.Location is not null)
            {
                w.WritePropertyName("location");
                this.Location(node.Location);
            }
        }

        private void Location(Location location)
        {
            w.WriteStartObject();
            w.WriteString("file", location.File);
            w.WriteNumber("row", location.Row);
            w.WriteNumber("col", location.Col);
            // Location.Text is []byte upstream, so encoding/json writes it base64-encoded. `opa parse` keeps the text
            // only with --json-include locations (IncludeLocationText); comment locations otherwise omit it.
            if (includeLocations && !string.IsNullOrEmpty(location.Text))
            {
                w.WriteBase64String("text", System.Text.Encoding.UTF8.GetBytes(location.Text));
            }

            w.WriteEndObject();
        }

        // Go's encoding/json writes map[string]any with sorted keys at every level.
        private void Json(JsonNode? node)
        {
            switch (node)
            {
                case null:
                    w.WriteNullValue();
                    break;
                case JsonObject obj:
                    w.WriteStartObject();
                    foreach (var (key, value) in obj.OrderBy(p => p.Key, Comparer<string>.Create(AstComparer.CompareUtf8)))
                    {
                        w.WritePropertyName(key);
                        this.Json(value);
                    }

                    w.WriteEndObject();
                    break;
                case JsonArray array:
                    w.WriteStartArray();
                    foreach (var item in array)
                    {
                        this.Json(item);
                    }

                    w.WriteEndArray();
                    break;
                default:
                    node.WriteTo(w);
                    break;
            }
        }
    }
}
