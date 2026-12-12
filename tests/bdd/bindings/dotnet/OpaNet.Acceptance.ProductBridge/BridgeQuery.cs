// -----------------------------------------------------------------------
// <copyright file="BridgeQuery.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using System.Collections.Concurrent;
using System.Text.Json;
using OpaNet.Acceptance.Product;
using OpaNet.Rego;
using OpaNet.Rego.Runtime;

/// <summary>
/// <see cref="IProductQuery"/> over one <see cref="PreparedQuery"/>, which is immutable and thread-safe: unlike
/// <see cref="BridgeEngine.EvaluateAsync"/> there is no gate, so concurrent callers reach the product concurrently.
/// </summary>
internal sealed class BridgeQuery : IProductQuery
{
    private static readonly EvalOptions Options = new();

    private readonly PreparedQuery query;
    private readonly BridgeEngine owner;

    // engine.evalMany reuses a handful of inputs round-robin; each is parsed once.
    private readonly ConcurrentDictionary<string, RegoValue> inputs = new(StringComparer.Ordinal);

    public BridgeQuery(PreparedQuery query, BridgeEngine owner)
    {
        this.query = query;
        this.owner = owner;
    }

    public async Task<QueryOutcome> EvaluateAsync(string? inputJson, CancellationToken cancellationToken)
    {
        var input = inputJson is null ? null : this.inputs.GetOrAdd(inputJson, Parse);
        this.owner.Entered();
        try
        {
            var results = await this.query.EvaluateAsync(input, Options, cancellationToken).ConfigureAwait(false);
            return results.Results is [var first, ..] && first.Expressions is [var expression, ..]
                ? new QueryOutcome(BridgeEngine.Json(w => expression.Value.WriteJson(w)), null)
                : new QueryOutcome(null, null);
        }
        catch (RegoEvalException e)
        {
            return new QueryOutcome(null, e.Code);
        }
        finally
        {
            this.owner.Exited();
        }
    }

    private static RegoValue Parse(string json)
    {
        using var document = JsonDocument.Parse(json, BridgeEngine.InputOptions);
        return RegoValue.FromJson(document.RootElement);
    }
}
