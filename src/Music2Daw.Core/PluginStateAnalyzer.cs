namespace Music2Daw.Core;

public static class PluginStateAnalyzer
{
    private static readonly HashSet<string> KnownSequencedPresets = new(StringComparer.OrdinalIgnoreCase)
    {
        "Open Your Mind"
    };

    private static readonly string[] SequencedTerms =
    [
        "sequence",
        "sequencer",
        "arp",
        "arpeggio",
        "rhythmic",
        "rhythm",
        "pattern",
        "gated",
        "groove",
        "loop"
    ];

    public static PluginStateAnalysis Analyze(byte[] state)
    {
        var hints = ExtractTextHints(state);
        var knownPreset = hints.FirstOrDefault(KnownSequencedPresets.Contains);
        if (knownPreset is not null)
            return new PluginStateAnalysis(hints, true, $"Known sequenced preset: {knownPreset}");

        foreach (var hint in hints)
        {
            var term = SequencedTerms.FirstOrDefault(term => ContainsTerm(hint, term));
            if (term is not null)
                return new PluginStateAnalysis(hints, true, $"State text contains sequence-oriented term '{term}': {hint}");
        }

        return new PluginStateAnalysis(hints, false, string.Empty);
    }

    private static IReadOnlyList<string> ExtractTextHints(byte[] state)
    {
        if (state.Length == 0)
            return [];

        var hints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ExtractAscii(state, hints);
        ExtractUtf16(state, 0, hints);
        ExtractUtf16(state, 1, hints);
        return hints.Order(StringComparer.OrdinalIgnoreCase).Take(32).ToArray();
    }

    private static void ExtractAscii(byte[] state, ISet<string> hints)
    {
        var start = -1;
        for (var index = 0; index <= state.Length; index++)
        {
            var printable = index < state.Length && state[index] is >= 32 and <= 126;
            if (printable && start < 0)
                start = index;
            if (printable || start < 0)
                continue;

            AddHint(System.Text.Encoding.ASCII.GetString(state, start, index - start), hints);
            start = -1;
        }
    }

    private static void ExtractUtf16(byte[] state, int alignment, ISet<string> hints)
    {
        var characters = new List<char>();
        for (var index = alignment; index + 1 < state.Length; index += 2)
        {
            if (state[index] is >= 32 and <= 126 && state[index + 1] == 0)
            {
                characters.Add((char)state[index]);
                continue;
            }

            AddHint(new string(characters.ToArray()), hints);
            characters.Clear();
        }
        AddHint(new string(characters.ToArray()), hints);
    }

    private static void AddHint(string value, ISet<string> hints)
    {
        var hint = value.Trim();
        if (hint.Length is >= 4 and <= 96 && hint.Any(char.IsLetter))
            hints.Add(hint);
    }

    private static bool ContainsTerm(string value, string term)
    {
        var index = value.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        while (index >= 0)
        {
            var beforeBoundary = index == 0 || !char.IsLetterOrDigit(value[index - 1]);
            var after = index + term.Length;
            var afterBoundary = after == value.Length || !char.IsLetterOrDigit(value[after]);
            if (beforeBoundary && afterBoundary)
                return true;
            index = value.IndexOf(term, index + 1, StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }
}

public sealed record PluginStateAnalysis(
    IReadOnlyList<string> TextHints,
    bool IsLikelySequenced,
    string SequenceRiskReason);
