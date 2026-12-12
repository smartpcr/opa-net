// -----------------------------------------------------------------------
// <copyright file="DesignerOptionsTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpaNet.Rego.Designer;

/// <summary>
/// The designer host's options binding: each input is an <c>appsettings.json</c> text, bound to
/// <see cref="DesignerOptions"/> the way the host binds it (<c>AddOptions&lt;DesignerOptions&gt;().BindConfiguration("Designer")</c>).
/// The outcome is <c>ok</c>, <see cref="InvalidConfiguration"/> for text the JSON configuration provider rejects, or
/// <see cref="BindError"/> for a value the binder cannot convert.
/// </summary>
public sealed class DesignerOptionsTarget : IFuzzTarget
{
    /// <summary>The expected-error code of configuration text the JSON provider rejects.</summary>
    public const string InvalidConfiguration = "invalid_configuration";

    /// <summary>The expected-error code of a value the configuration binder cannot convert.</summary>
    public const string BindError = "bind_error";

    private static readonly string[] Keys =
    [
        nameof(DesignerOptions.CanvasEnabled), nameof(DesignerOptions.EvalEnabled), nameof(DesignerOptions.AllowNetworkBuiltins),
        nameof(DesignerOptions.MaxRequestBodyBytes), nameof(DesignerOptions.DefaultEvalTimeoutMs), nameof(DesignerOptions.MaxEvalTimeoutMs),
        "evalenabled", "Unknown",
    ];

    private static readonly string[] Values =
    [
        "true", "false", "\"True\"", "\"yes\"", "0", "-1", "1048576", "2147483648", "9223372036854775808", "1e400", "1.5", "null", "\"\"",
        "[]", "{}", "\"\\u0000\"",
    ];

    /// <inheritdoc/>
    public string Name => "designerOptions";

    /// <inheritdoc/>
    public string Generate(Random random, int iteration)
    {
        var pairs = Enumerable.Range(0, random.Next(1, 5))
            .Select(_ => $"{JsonSerializer.Serialize(Keys[random.Next(Keys.Length)])}: {Values[random.Next(Values.Length)]}");
        var text = $"{{\"{DesignerOptions.SectionName}\": {{{string.Join(", ", pairs)}}}}}";
        return random.Next(4) == 0 ? FuzzMutator.Mutate(random, text) : text;
    }

    /// <inheritdoc/>
    public FuzzResult Execute(string input, CancellationToken cancellationToken)
    {
        IConfiguration configuration;
        try
        {
            configuration = new ConfigurationBuilder().AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(input))).Build();
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or JsonException)
        {
            return FuzzResult.Error(InvalidConfiguration);
        }

        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddOptions<DesignerOptions>().BindConfiguration(DesignerOptions.SectionName);
        using var provider = services.BuildServiceProvider();
        try
        {
            _ = provider.GetRequiredService<IOptions<DesignerOptions>>().Value;
            return FuzzResult.Ok;
        }
        catch (InvalidOperationException)
        {
            return FuzzResult.Error(BindError);
        }
    }
}
