using System.Text;
using System.Text.RegularExpressions;

namespace XIVChatHub;

/// <summary>
/// Splits a long post into parts that each fit in one chat message (Inkwell style): every
/// paragraph (line) starts a new part, and long paragraphs break at sentence ends, then at
/// spaces, and only mid-word as a last resort. Optionally numbers parts " (1/3)".
/// No Dalamud dependencies, so it can be tested on its own.
/// </summary>
public static partial class Chunker
{
    /// <summary>The game's limit for one chat message, in UTF-8 bytes (including the /command).</summary>
    public const int MessageLimit = 500;

    /// <summary>Room kept for a " (12/34)" marker when numbering.</summary>
    private const int MarkerReserve = 8;

    public static int Bytes(string s) => Encoding.UTF8.GetByteCount(s);

    /// <summary>
    /// Like <see cref="Split"/>, but also returns each part's text without its " (1/3)" marker
    /// (for showing what's left in the message box).
    /// </summary>
    public static (List<string> Bodies, List<string> Final) SplitDetailed(string body, int prefixBytes, bool number)
    {
        var paragraphs = body.Replace("\r", "").Split('\n')
            .Select(p => WhitespaceRegex().Replace(p, " ").Trim())
            .Where(p => p.Length > 0)
            .ToList();
        if (paragraphs.Count == 0)
            return ([], []);

        var max = MessageLimit - prefixBytes;
        var bodies = SplitAll(paragraphs, max);
        if (!number || bodies.Count == 1)
            return (bodies, bodies.ToList());

        bodies = SplitAll(paragraphs, max - MarkerReserve);
        var final = bodies.Select((b, i) => $"{b} ({i + 1}/{bodies.Count})").ToList();
        return (bodies, final);
    }

    /// <param name="body">The text to send (no /command). Line breaks mark paragraphs.</param>
    /// <param name="prefixBytes">Bytes used by the command in front of every part ("/p " = 3).</param>
    /// <param name="number">Add " (1/3)" to each part when there's more than one.</param>
    public static List<string> Split(string body, int prefixBytes, bool number)
    {
        var paragraphs = body.Replace("\r", "").Split('\n')
            .Select(p => WhitespaceRegex().Replace(p, " ").Trim())
            .Where(p => p.Length > 0)
            .ToList();
        if (paragraphs.Count == 0)
            return [];

        var max = MessageLimit - prefixBytes;
        var parts = SplitAll(paragraphs, max);
        if (number && parts.Count > 1)
        {
            parts = SplitAll(paragraphs, max - MarkerReserve);
            for (var i = 0; i < parts.Count; i++)
                parts[i] = $"{parts[i]} ({i + 1}/{parts.Count})";
        }
        return parts;
    }

    private static List<string> SplitAll(List<string> paragraphs, int max)
    {
        var parts = new List<string>();
        foreach (var p in paragraphs)
            parts.AddRange(SplitParagraph(p, Math.Max(20, max)));
        return parts;
    }

    private static IEnumerable<string> SplitParagraph(string text, int max)
    {
        while (Bytes(text) > max)
        {
            var cut = BestCut(text, max);
            yield return text[..cut].TrimEnd();
            text = text[cut..].TrimStart();
        }
        if (text.Length > 0)
            yield return text;
    }

    /// <summary>Where to cut so the first piece fits: after a sentence, else at a space, else mid-word.</summary>
    private static int BestCut(string text, int max)
    {
        // Longest prefix (in chars) that fits in max bytes.
        var fit = 0;
        var bytes = 0;
        while (fit < text.Length)
        {
            var b = Encoding.UTF8.GetByteCount(text.AsSpan(fit, char.IsHighSurrogate(text[fit]) && fit + 1 < text.Length ? 2 : 1));
            if (bytes + b > max) break;
            bytes += b;
            fit += char.IsHighSurrogate(text[fit]) && fit + 1 < text.Length ? 2 : 1;
        }
        if (fit >= text.Length)
            return text.Length;

        var window = text[..fit];

        // Prefer the end of a sentence in the last ~60% of the window.
        var minGood = (int)(fit * 0.4);
        for (var i = window.Length - 1; i >= minGood; i--)
        {
            if ((window[i] is '.' or '!' or '?' or '…' && (i + 1 >= text.Length || char.IsWhiteSpace(text[i + 1]))) ||
                window[i] is '。' or '！' or '？')
                return i + 1;
        }

        // Then the last space.
        var space = window.LastIndexOf(' ');
        if (space > 0)
            return space;

        // One enormous word: cut it.
        return fit;
    }

    [GeneratedRegex(@"[ \t]+")]
    private static partial Regex WhitespaceRegex();
}
