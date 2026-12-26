namespace TLPlus.Core;

// Recognize reserved verbs before any key, destination or outgoing checks.
// Even malformed arguments must stay on the local side of this boundary.
internal sealed record LibraryCommand(string Verb, string Argument)
{
    internal static LibraryCommand? Parse(string input)
    {
        var text = input.Trim();
        int i = 0;
        while (i < text.Length && char.IsAsciiLetter(text[i])) i++;
        var verb = text[..i].ToLowerInvariant();
        if (verb is not ("enable" or "disable" or "list" or "search" or "glossary")) return null;
        if (i < text.Length && !char.IsWhiteSpace(text[i]))
            throw new InvalidDataException($"Use a space after /tl {verb}.");
        string argument = text[i..].Trim();
        if (verb is "list" or "glossary")
        {
            if (argument != "") throw new InvalidDataException($"/tl {verb} takes no arguments.");
        }
        else if (!ChatText.IsSafeLocal(argument))
            throw new InvalidDataException(verb == "search" ? "Use /tl search <term>." : $"Use /tl {verb} <booklet, …> or all.");
        return new(verb, argument);
    }

    internal LanguageBook Toggle(LanguageBook library, out string feedback)
    {
        bool enabled = Verb == "enable";
        string action = enabled ? "Enabled" : "Disabled";
        if (GlossaryText.Fold(Argument) == "ALL")
        {
            feedback = $"{action} all {library.Booklets.Count} booklets.";
            return library.Toggle(enabled);
        }
        HashSet<string> ids = [];
        foreach (var name in Argument.Split([',', '，'], StringSplitOptions.TrimEntries))
        {
            if (name.Length == 0) throw new InvalidDataException("Missing booklet name. Use /tl list.");
            string key = GlossaryText.Fold(name);
            var matches = library.Booklets.Values.Where(b => GlossaryText.Fold(b.Name) == key ||
                GlossaryText.Fold(b.Shorthand) == key || GlossaryText.Fold(b.Id) == key).ToArray();
            if (matches.Length != 1)
                throw new InvalidDataException($"{(matches.Length == 0 ? "Unknown" : "Ambiguous")} booklet ‘{name}’. Use /tl list.");
            ids.Add(matches[0].Id);
        }
        feedback = $"{action} {string.Join(", ", ids.Select(id => library.Booklets[id].Name))}.";
        return library.Toggle(enabled, ids);
    }
}
