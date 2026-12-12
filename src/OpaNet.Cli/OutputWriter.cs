// -----------------------------------------------------------------------
// <copyright file="OutputWriter.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli;

using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using OpaNet.Rego.Runtime;

/// <summary>
/// Writes the <c>opa</c> output shapes: <c>opa eval --format json</c> results (presentation.go <c>Output</c>) and
/// errors. JSON is indented by two spaces, does not escape HTML characters and ends with a new line, as Go's
/// <c>json.Encoder</c> with <c>SetIndent("", "  ")</c> and <c>SetEscapeHTML(false)</c> writes it.
/// </summary>
internal static class OutputWriter
{
    private static readonly JsonWriterOptions Options = new()
    {
        Indented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // The rego.v1 rule checks of parser_ext.go parseModule (rego_v1.go checkRegoV1Rule) build their errors with
    // NewError, so opa reports them with no ParserErrorDetail.
    private static readonly HashSet<string> ModuleCheckMessages =
    [
        "`if` keyword is required before rule body",
        "`if` keyword is required before function body",
        "`contains` keyword is required for partial set rules",
    ];

    /// <summary>Writes <c>{"result": [...]}</c>, or <c>{}</c> when the query is undefined.</summary>
    public static string JsonResult(ResultSet results) => Write(w =>
    {
        w.WriteStartObject();
        if (!results.IsUndefined)
        {
            w.WritePropertyName("result");
            WriteResults(w, results);
        }

        w.WriteEndObject();
    });

    /// <summary>Writes <c>undefined</c>, the single value, or the result array.</summary>
    public static string PrettyResult(ResultSet results)
    {
        if (results.IsUndefined)
        {
            return "undefined\n";
        }

        if (results.Results is [{ Expressions: [var single], Bindings.Count: 0 }])
        {
            return Write(w => RegoJson.Write(w, single.Value));
        }

        return Write(w => WriteResults(w, results));
    }

    /// <summary>
    /// Writes <c>{"errors": [{"message", "code", "location", "details"}]}</c> as opa writes its error reports: strings
    /// escaped as Go's <c>json.Marshal</c> escapes them, and <c>details</c> only for a parse error carrying the
    /// parser's source line and caret (<see cref="WithParseDetails"/>).
    /// </summary>
    public static string JsonErrors(IEnumerable<Diagnostic> errors) => Write(w =>
    {
        w.WriteStartObject();
        w.WriteStartArray("errors");
        foreach (var error in errors)
        {
            w.WriteStartObject();
            w.WritePropertyName("message");
            w.WriteRawValue(GoJsonString(error.Message), skipInputValidation: true);
            w.WritePropertyName("code");
            w.WriteRawValue(GoJsonString(error.Code), skipInputValidation: true);
            if (error.Location is { } location)
            {
                w.WriteStartObject("location");
                w.WritePropertyName("file");
                w.WriteRawValue(GoJsonString(location.File), skipInputValidation: true);
                w.WriteNumber("row", location.Row);
                w.WriteNumber("col", location.Col);
                w.WriteEndObject();
                if (ParseDetail(error, location) is var (line, idx))
                {
                    w.WriteStartObject("details");
                    w.WritePropertyName("line");
                    w.WriteRawValue(GoJsonString(line), skipInputValidation: true);
                    w.WriteNumber("idx", idx);
                    w.WriteEndObject();
                }
            }

            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteEndObject();
    });

    /// <summary>
    /// Quotes <paramref name="value"/> as Go's <c>json.Marshal</c> does: <c>"</c>, <c>\</c> and control characters
    /// escaped (<c>\b \f \n \r \t</c> short), <c>&lt;</c>, <c>&gt;</c>, <c>&amp;</c>, U+2028 and U+2029 as
    /// <c>\u00XX</c>/<c>\u20XX</c>, a lone surrogate as <c>\ufffd</c>, and every other character as itself.
    /// </summary>
    public static string GoJsonString(string value)
    {
        var builder = new StringBuilder(value.Length + 2).Append('"');
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            switch (c)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\b': builder.Append("\\b"); break;
                case '\f': builder.Append("\\f"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                case < ' ' or '<' or '>' or '&' or '\u2028' or '\u2029':
                    builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    break;
                default:
                    if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                    {
                        builder.Append(c).Append(value[++i]);
                    }
                    else if (char.IsSurrogate(c))
                    {
                        builder.Append("\\ufffd");
                    }
                    else
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        return builder.Append('"').ToString();
    }

    /// <summary>Formats errors as Go's <c>ast.Errors</c> / <c>loader.Errors</c> <c>Error()</c> text.</summary>
    public static string ErrorText(IReadOnlyList<Diagnostic> errors, bool duringLoading)
    {
        var suffix = duringLoading ? " during loading" : string.Empty;
        return errors.Count == 1
            ? $"1 error occurred{suffix}: {errors[0]}"
            : $"{errors.Count.ToString(CultureInfo.InvariantCulture)} errors occurred{suffix}:\n{string.Join("\n", errors)}";
    }

    /// <summary>Replaces <c>\r\n</c> with <c>\n</c>.</summary>
    public static string NormalizeNewLines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    // opa's ParserErrorDetail {line, idx}: the source line as written and the error's index in it. The details of
    // WithParseDetails hold that line without its leading tabs and a caret under the error, so the tabs it removed are
    // the columns before the error that the caret line does not indent.
    private static (string Line, int Idx)? ParseDetail(Diagnostic error, Location location)
    {
        if (error.Code != DiagnosticCodes.ParseError || location.Col < 1
            || error.Details is not [var line, var caret] || caret.TrimStart(' ') != "^")
        {
            return null;
        }

        var tabs = Math.Max(location.Col - caret.Length, 0);
        return (new string('\t', tabs) + line, location.Col - 1);
    }

    /// <summary>
    /// Attaches upstream <c>ParserErrorDetail.Lines()</c> to parse errors without details: the offending source line
    /// with leading tabs removed, and a caret under the error column. The rego.v1 rule checks get none, as in opa.
    /// </summary>
    /// <param name="errors">The errors to enrich.</param>
    /// <param name="sourceOf">Returns the source text of a file, or <see langword="null"/> when unknown.</param>
    public static List<Diagnostic> WithParseDetails(IEnumerable<Diagnostic> errors, Func<string, string?> sourceOf) =>
        errors.Select(error =>
        {
            if (error.Code != DiagnosticCodes.ParseError || error.Details.Count > 0 || error.Location is not { Row: > 0 } location
                || ModuleCheckMessages.Contains(error.Message) || sourceOf(location.File) is not { } source)
            {
                return error;
            }

            var lines = NormalizeNewLines(source).Split('\n');
            if (location.Row > lines.Length)
            {
                return error;
            }

            var line = lines[location.Row - 1];
            var trimmed = line.TrimStart('\t');
            var indent = Math.Max(location.Col - 1 - (line.Length - trimmed.Length), 0);
            return error with { Details = [trimmed, new string(' ', indent) + "^"] };
        }).ToList();

    private static void WriteResults(Utf8JsonWriter w, ResultSet results)
    {
        w.WriteStartArray();
        foreach (var result in results.Results)
        {
            w.WriteStartObject();
            w.WriteStartArray("expressions");
            foreach (var expression in result.Expressions)
            {
                w.WriteStartObject();
                w.WritePropertyName("value");
                RegoJson.Write(w, expression.Value);
                w.WriteString("text", expression.Text);
                w.WriteStartObject("location");
                w.WriteNumber("row", expression.Location.Row);
                w.WriteNumber("col", expression.Location.Col);
                w.WriteEndObject();
                w.WriteEndObject();
            }

            w.WriteEndArray();
            if (result.Bindings.Count > 0)
            {
                w.WriteStartObject("bindings");
                foreach (var name in result.Bindings.Keys.Order(StringComparer.Ordinal))
                {
                    w.WritePropertyName(name);
                    RegoJson.Write(w, result.Bindings[name]);
                }

                w.WriteEndObject();
            }

            w.WriteEndObject();
        }

        w.WriteEndArray();
    }

    private static string Write(Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, Options))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length) + "\n";
    }
}
