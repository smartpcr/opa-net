// -----------------------------------------------------------------------
// <copyright file="JsonTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

using System.Text.Json;
using OpaNet.Rego.Runtime;

/// <summary>
/// FUZ-004: reads each JSON document through the runtime value conversion (<see cref="RegoJson"/>). A malformed document
/// fails with <see cref="JsonException"/>; a well-formed one writes back to text that reads back to the same value.
/// </summary>
public sealed class JsonTarget : IFuzzTarget
{
    /// <summary>The expected-error code of a document <see cref="RegoJson"/> rejects.</summary>
    public const string RejectedCode = nameof(JsonException);

    /// <inheritdoc/>
    public string Name => "json";

    /// <inheritdoc/>
    public string Generate(Random random, int iteration)
    {
        var document = RegoProgramGenerator.GenerateInput(random);
        return random.Next(2) == 0 ? document : FuzzMutator.Mutate(random, document);
    }

    /// <inheritdoc/>
    public FuzzResult Execute(string input, CancellationToken cancellationToken)
    {
        RegoValue value;
        try
        {
            value = RegoJson.Parse(input);
        }
        catch (JsonException)
        {
            return FuzzResult.Error(RejectedCode);
        }

        var text = RegoJson.ToJsonString(value);
        if (RegoJson.Parse(text) != value)
        {
            throw new FuzzInvariantException($"the value does not read back from its own JSON text {text}");
        }

        return FuzzResult.Ok;
    }
}
