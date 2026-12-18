namespace TLPlus.Core;

// Adapter contract: local display must never send to the server. Outgoing delivery
// must validate the captured destination/session before a single explicit send.
public interface IChatPort
{
    Task ShowLocalAsync(string speaker, string translation, CancellationToken ct);
    Task SendExplicitAsync(string capturedDestination, string translation, CancellationToken ct);
}

public sealed class TranslationEngine(ITranslator translator, IChatPort chat, TranslationSettings settings)
{
    private readonly SemaphoreSlim apiSlot = new(1, 1);
    private static readonly string[] Glossary =
    [
        "軽減 = mitigation", "暗黒 = Dark Knight / DRK", "飯 = raid food",
        "1飯 = a food buff duration", "ギブ = vote abandon", "消化 = weekly reclears",
        "練習 = practice/prog", "安定 = consistent", "傭兵 = mercenary",
        "w / www = casual laughter", "お疲れ様でした = polite end-of-session thanks"
    ];

    // Call from adapter background worker, never synchronously from chat event.
    // The adapter determines eligible channels and whether event is plugin-generated.
    public async Task<bool> IncomingAsync(string speaker, string text, bool eligiblePlayerChat,
        bool generatedByPlugin, IReadOnlyList<string> context, CancellationToken ct)
    {
        if (!eligiblePlayerChat || generatedByPlugin || string.IsNullOrWhiteSpace(text) ||
            text.Length > 1000) return false;
        // Japanese-to-English baseline; other language detection belongs in a later phase.
        if (settings.ReadLanguage.Equals("English", StringComparison.OrdinalIgnoreCase)
            && !ChatText.ContainsJapanese(text)) return false;
        var request = new TranslationRequest(Direction.Incoming, text,
            settings.ReadLanguage, context.ToArray(), Glossary);
        var translation = await TranslateAsync(request, ct);
        ct.ThrowIfCancellationRequested();
        await chat.ShowLocalAsync(speaker, translation, ct);
        return true;
    }

    // Invoke only following explicit /tl command. A fixed, validated destination
    // token must be captured at the time of command; never derive it from model output.
    public async Task OutgoingAsync(string text, string capturedDestination,
        IReadOnlyList<string> context, CancellationToken ct)
    {
        if (!ChatText.IsSafeOutgoing(text) || string.IsNullOrWhiteSpace(capturedDestination))
            throw new ArgumentException("Invalid translation input or destination.");
        var request = new TranslationRequest(Direction.Outgoing, text,
            settings.WriteLanguage, context.ToArray(), Glossary);
        var translation = await TranslateAsync(request, ct);
        if (!ChatText.IsSafeOutgoing(translation))
            throw new InvalidOperationException("Translation cannot safely be sent.");
        ct.ThrowIfCancellationRequested();
        await chat.SendExplicitAsync(capturedDestination, translation, ct);
    }

    private async Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct)
    {
        await apiSlot.WaitAsync(ct);
        try { return await translator.TranslateAsync(request, ct); }
        finally { apiSlot.Release(); }
    }
}
