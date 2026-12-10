// -----------------------------------------------------------------------
// <copyright file="ProductQuery.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Product;

/// <summary>
/// A <c>PreparedQuery</c> in the product load context, evaluated concurrently by <c>engine.evalMany</c>: every call
/// goes straight to <c>PreparedQuery.EvaluateAsync</c>, with no gate between concurrent callers.
/// </summary>
public interface IProductQuery
{
    /// <summary>Evaluates the query once.</summary>
    /// <param name="inputJson">The input as JSON text, or <see langword="null"/> for an undefined input.</param>
    /// <param name="cancellationToken">Handed to the product unchanged; cancellation surfaces as <c>eval_cancel_error</c>.</param>
    /// <returns>The value of the first expression of the first result, or the product's error code.</returns>
    Task<QueryOutcome> EvaluateAsync(string? inputJson, CancellationToken cancellationToken);
}

/// <summary>One evaluation of an <see cref="IProductQuery"/>.</summary>
/// <param name="ValueJson">The first expression value of the first result as JSON; <see langword="null"/> when undefined or failed.</param>
/// <param name="ErrorCode">The <c>RegoEvalException</c> code, or <see langword="null"/> when the evaluation completed.</param>
public sealed record QueryOutcome(string? ValueJson, string? ErrorCode);
