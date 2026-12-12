// -----------------------------------------------------------------------
// <copyright file="HandlerErrors.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Support;

using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;

/// <summary>
/// The error model inside handlers (architecture 4.7). An expected product failure (a compile error, an evaluation
/// error, a rejected bundle) is data: the driver records it with <see cref="CaptureBuilder.Error"/> or
/// <see cref="CaptureBuilder.Errors"/> and the step succeeds. A harness or setup problem is a failed step
/// (<see cref="Failed"/>, <see cref="Unsupported"/>). A step that ran out of time is a timed-out step
/// (<see cref="TimedOut"/>).
/// </summary>
public static class HandlerErrors
{
    /// <summary>Describes where a step runs: its case key, or <c>(no case)</c> outside one.</summary>
    public static string Where(ActionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Ref is { Case.Length: > 0 } stepRef ? CaseKey.From(stepRef).ToString() : "(no case)";
    }

    /// <summary>A harness or setup error: <c>"&lt;action&gt;: &lt;case&gt;: &lt;message&gt;"</c>.</summary>
    public static ActionException Failed(ActionRequest request, string message) =>
        ActionException.Failed($"{request.Action}: {Where(request)}: {message}");

    /// <summary>
    /// A declared parameter the product cannot honour yet (HC-17, F-13): <c>"&lt;action&gt;.&lt;param&gt;: not supported by
    /// OpaNet yet (&lt;owner&gt;)"</c>. Never ignore such a parameter, so a case cannot pass while proving nothing.
    /// </summary>
    /// <param name="action">The action name.</param>
    /// <param name="parameter">The parameter (or <c>services</c> key) name.</param>
    /// <param name="owner">The product stage that will honour it, such as <c>PG-17</c>.</param>
    public static ActionException Unsupported(string action, string parameter, string owner) =>
        ActionException.Failed($"{action}.{parameter}: not supported by OpaNet yet ({owner})");

    /// <summary>A step that ran out of its time budget (<see cref="ActionRequest.Cancellation"/>).</summary>
    public static ActionException TimedOut(ActionRequest request, string? detail = null) =>
        ActionException.TimedOut($"{request.Action}: {Where(request)}: timed out{(detail is null ? string.Empty : ": " + detail)}");

    /// <summary>
    /// Runs a handler body and maps what escapes it: an <see cref="ActionException"/> passes through; cancellation of
    /// <see cref="ActionRequest.Cancellation"/> becomes <see cref="TimedOut"/>; any other exception, including a
    /// cancellation the step did not ask for, becomes a <see cref="Failed"/> step naming the action, the case and the
    /// exception.
    /// </summary>
    public static object? Run(ActionRequest request, Func<object?> body)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            return body();
        }
        catch (ActionException)
        {
            throw;
        }
        catch (OperationCanceledException exception) when (request.Cancellation.IsCancellationRequested)
        {
            throw TimedOut(request, exception.Message);
        }
        catch (Exception exception)
        {
            throw Failed(request, $"{exception.GetType().Name}: {exception.Message}");
        }
    }
}

/// <summary>An expected product failure recorded as capture data: OPA's error code, its message and location.</summary>
/// <param name="Code">The OPA error code, such as <c>rego_type_error</c> or <c>eval_cancel_error</c>.</param>
/// <param name="Message">The message.</param>
/// <param name="File">The file of the location, if known.</param>
/// <param name="Row">The 1-based row, if known.</param>
/// <param name="Col">The 1-based column, if known.</param>
/// <param name="Details">The detail lines OPA prints under the message (a type error's <c>left  : number</c>); none when empty.</param>
/// <param name="Type">The name of the exception type the caller observed, such as <c>RegoEvalException</c>, when known.</param>
public sealed record ProductError(string Code, string Message, string? File = null, int? Row = null, int? Col = null, IReadOnlyList<string>? Details = null, string? Type = null)
{
    /// <summary>
    /// Returns <c>{ code, message, location: { file, row, col }, details: [...], type }</c>; <c>location</c> only when one
    /// is known, <c>details</c> only when there are any, <c>type</c> only when known.
    /// </summary>
    public OrderedMap ToMap()
    {
        var map = new OrderedMap();
        map.Set("code", this.Code);
        map.Set("message", this.Message);
        if (this.File is not null || this.Row is not null || this.Col is not null)
        {
            var location = new OrderedMap();
            location.Set("file", this.File);
            location.Set("row", (long?)this.Row);
            location.Set("col", (long?)this.Col);
            map.Set("location", location);
        }

        if (this.Details is { Count: > 0 } details)
        {
            map.Set("details", details.Cast<object?>().ToList());
        }

        if (this.Type is not null)
        {
            map.Set("type", this.Type);
        }

        return map;
    }
}
