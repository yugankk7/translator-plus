using System.Text.Json;

namespace TLPlus.Core;

// Only the current estimate is persisted. Responses report usage, not an account balance.
public sealed record CreditEstimate(decimal RemainingUsd, bool Incomplete = false)
{
    internal string Summary => FormattableString.Invariant($"Estimated OpenAI credits remaining · ${RemainingUsd:N4} USD") +
        (Incomplete ? " (incomplete)" : "");
}

internal sealed class CreditMeter(CreditEstimate initial)
{
    private readonly Lock gate = new();
    private volatile CreditEstimate current = initial with { RemainingUsd = Math.Max(0m, initial.RemainingUsd) };
    internal CreditEstimate Current => current;

    // Standard text prices, USD per million tokens. Keep in sync with the model picker.
    // Source: https://github.com/BerriAI/litellm/blob/main/model_prices_and_context_window.json
    // Check for rate changes at https://developers.openai.com/api/docs/pricing/
    private readonly record struct Rates(decimal Input, decimal Cached, decimal Output);
    private static Rates? Prices(string model) => model switch
    {
        "gpt-4.1-mini" => new(0.40m, 0.10m, 1.60m),
        "gpt-4.1-nano" => new(0.10m, 0.025m, 0.40m),
        "gpt-4.1" => new(2m, 0.50m, 8m),
        "gpt-4o-mini" => new(0.15m, 0.075m, 0.60m),
        "gpt-4o" => new(2.50m, 1.25m, 10m),
        "gpt-5.4-mini" => new(0.75m, 0.075m, 4.50m),
        "gpt-5.4-nano" => new(0.20m, 0.02m, 1.25m),
        "gpt-5.4" => new(2.50m, 0.25m, 15m),
        "gpt-6-luna" => new(0.10m, 0.01m, 0.50m),
        "gpt-6-sol" => new(2m, 0.20m, 10m),
        "gpt-6-astra" => new(10m, 1m, 50m),
        "gpt-6.1-terra" => new(1m, 0.05m, 5m),
        "gpt-6.1-sol" or "gpt-6.2-sol" => new(2m, 0.10m, 10m),
        "gpt-6.2-astra" or "gpt-6.3-astra" => new(8m, 0.40m, 40m),
        _ => null
    };

    internal static bool HasPrices(string model) => Prices(model) != null;

    private static int? Tokens(JsonElement obj, string field) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(field, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var count) && count >= 0 ? count : null;

    private static decimal? Cost(string model, JsonElement response)
    {
        if (Prices(model) is not { } rates || response.ValueKind != JsonValueKind.Object ||
            !response.TryGetProperty("usage", out var usage) || Tokens(usage, "input_tokens") is not int input ||
            Tokens(usage, "output_tokens") is not int output) return null;
        int cached = 0;
        if (usage.TryGetProperty("input_tokens_details", out var details))
        {
            if (Tokens(details, "cached_tokens") is not int count || count > input) return null;
            cached = count;
        }
        // Output already includes reasoning tokens.
        return ((input - cached) * rates.Input + cached * rates.Cached + output * rates.Output) / 1_000_000m;
    }

    internal void Record(string model, JsonElement response)
    {
        var cost = Cost(model, response);
        lock (gate)
        {
            current = cost == null ? current with { Incomplete = true } :
                current with { RemainingUsd = Math.Max(0m, current.RemainingUsd - cost.Value) };
        }
    }
}
