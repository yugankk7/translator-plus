using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace TLPlus.Core;

internal sealed class OutputLimitException : InvalidOperationException;

// Only these fixed strings reach native chat. Provider bodies, exception
// messages, paths, message text and credentials must never be echoed.
internal static class TranslationFailure
{
    internal const string RateLimit = "OpenAI rate or quota limit (429). Wait or check billing.";
    internal const string Timeout = "OpenAI request timed out. Check your connection.";

    public static string Describe(Exception error) => error switch
    {
        OutputLimitException => $"The model reached the {OpenAiTranslator.OutputLimit}-token limit before finishing. Try another model in /tl.",
        CryptographicException => "Cannot read the saved key. Replace it in /tl on this Windows account.",
        OperationCanceledException or TimeoutException => Timeout,
        HttpRequestException http => http.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "OpenAI rejected the key (401). Replace it in /tl.",
            HttpStatusCode.Forbidden => "OpenAI denied access (403). Check project and model permissions.",
            HttpStatusCode.BadRequest or HttpStatusCode.NotFound =>
                "OpenAI rejected the request or model. Check the Responses API model in /tl.",
            HttpStatusCode.TooManyRequests => RateLimit,
            HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => "OpenAI request timed out.",
            >= HttpStatusCode.InternalServerError => "OpenAI service unavailable. Try later.",
            null => "Could not reach OpenAI. Check your connection.",
            _ => "Unexpected HTTP response from OpenAI."
        },
        InvalidOperationException or JsonException or KeyNotFoundException =>
            "OpenAI returned an incomplete or invalid translation.",
        _ => "Translation failed. Check your TL+ settings."
    };
}
