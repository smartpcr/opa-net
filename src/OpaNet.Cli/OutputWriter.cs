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

    /// <summary>Writes <c>{"errors": [{"message", "code", "location"}]}</c>.</summary>
    public static string JsonErrors(IEnumerable<Diagnostic> errors) => Write(w =>
    {
        w.WriteStartObject();
        w.WriteStartArray("errors");
        foreach (var error in errors)
        {
            w.WriteStartObject();
            w.WriteString("message", error.Message);
            w.WriteString("code", error.Code);
            if (error.Location is { } location)
            {
                w.WriteStartObject("location");
                w.WriteString("file", location.File);
                w.WriteNumber("row", location.Row);
                w.WriteNumber("col", location.Col);
                w.WriteEndObject();
            }

            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteEndObject();
    });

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

    /// <summary>
    /// Attaches upstream <c>ParserErrorDetail.Lines()</c> to parse errors without details: the offending source line
    /// with leading tabs removed, and a caret under the error column.
    /// </summary>
    /// <param name="errors">The errors to enrich.</param>
    /// <param name="sourceOf">Returns the source text of a file, or <see langword="null"/> when unknown.</param>
    public static List<Diagnostic> WithParseDetails(IEnumerable<Diagnostic> errors, Func<string, string?> sourceOf) =>
        errors.Select(error =>
        {
            if (error.Code != DiagnosticCodes.ParseError || error.Details.Count > 0 || error.Location is not { Row: > 0 } location
                || sourceOf(location.File) is not { } source)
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
