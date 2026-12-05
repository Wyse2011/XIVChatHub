using System.Reflection;
using System.Text.RegularExpressions;

namespace XIVChatHub;

/// <summary>A word in the input that the checker looked at.</summary>
public readonly record struct SpellToken(int Start, int Length, string Word);

/// <summary>
/// English spell checker for the chat box.
/// <para>
/// Words come from SymSpell's English frequency list (about 83,000 words with usage counts, MIT
/// licence), a list of chat and FFXIV words, names pulled from the game's data (places, jobs,
/// worlds, duties, items), names of people seen in chat, and your own dictionary.
/// Suggestions are every known word within 1–2 edits (insert, delete, swap, replace), most common
/// word first.
/// </para>
/// This class has no Dalamud dependencies, so it can be tested on its own.
/// </summary>
public sealed partial class SpellChecker
{
    private const string Alphabet = "abcdefghijklmnopqrstuvwxyz'";

    private readonly Dictionary<string, long> frequency = new(StringComparer.Ordinal);
    private readonly HashSet<string> known = new(StringComparer.Ordinal);        // extra + game words + names
    private readonly HashSet<string> sessionIgnored = new(StringComparer.Ordinal);
    private readonly Lock gate = new();
    private HashSet<string> userWords = new(StringComparer.Ordinal);

    public bool IsLoaded { get; private set; }
    public int WordCount
    {
        get { lock (gate) return frequency.Count + known.Count; }
    }

    // --------------------------------------------------------------------- loading

    /// <summary>Loads the bundled dictionaries from embedded resources.</summary>
    public void LoadBundled()
    {
        var asm = Assembly.GetExecutingAssembly();
        using (var s = OpenResource(asm, "en_words.txt"))
            LoadFrequencyList(s);
        using (var s = OpenResource(asm, "extra_words.txt"))
            LoadWordList(s);
        IsLoaded = true;
    }

    private static Stream OpenResource(Assembly asm, string fileName)
    {
        var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(fileName, StringComparison.OrdinalIgnoreCase))
                   ?? throw new FileNotFoundException($"Embedded dictionary '{fileName}' is missing.");
        return asm.GetManifestResourceStream(name)!;
    }

    /// <summary>"word count" per line.</summary>
    public void LoadFrequencyList(Stream stream)
    {
        using var reader = new StreamReader(stream);
        var local = new Dictionary<string, long>(90_000, StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            var space = line.IndexOf(' ');
            if (space <= 0) continue;
            var word = line[..space].Trim().ToLowerInvariant();
            if (word.Length == 0) continue;
            long.TryParse(line.AsSpan(space + 1), out var count);
            local[word] = Math.Max(local.GetValueOrDefault(word), count);
        }

        lock (gate)
            foreach (var (w, c) in local)
                frequency[w] = Math.Max(frequency.GetValueOrDefault(w), c);
    }

    /// <summary>One word per line, '#' comments.</summary>
    public void LoadWordList(Stream stream)
    {
        using var reader = new StreamReader(stream);
        var words = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            line = line.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            words.Add(line);
        }
        AddKnownWords(words);
    }

    /// <summary>Adds known-good words (game names, chat slang…). Multi-word names are split.</summary>
    public void AddKnownWords(IEnumerable<string> phrases)
    {
        var add = new List<string>();
        foreach (var phrase in phrases)
            foreach (Match m in WordRegex().Matches(phrase))
            {
                var w = Normalize(m.Value);
                if (w.Length > 1)
                    add.Add(w);
            }

        lock (gate)
            foreach (var w in add)
                known.Add(w);
    }

    /// <summary>Replaces the user's personal dictionary (stored in the plugin config).</summary>
    public void SetUserWords(IEnumerable<string> words)
    {
        var set = new HashSet<string>(words.Select(Normalize).Where(w => w.Length > 0), StringComparer.Ordinal);
        lock (gate)
            userWords = set;
    }

    public void IgnoreForSession(string word)
    {
        lock (gate)
            sessionIgnored.Add(Normalize(word));
    }

    // --------------------------------------------------------------------- checking

    public bool IsCorrect(string word)
    {
        var w = Normalize(word);
        if (w.Length <= 1)
            return true;

        lock (gate)
        {
            if (IsKnown(w))
                return true;

            // Possessives and contractions built on a known word: "Alisaie's", "should've".
            foreach (var suffix in ContractionSuffixes)
            {
                if (w.Length > suffix.Length + 1 && w.EndsWith(suffix, StringComparison.Ordinal) &&
                    IsKnown(w[..^suffix.Length]))
                    return true;
            }

            return false;
        }
    }

    private static readonly string[] ContractionSuffixes = ["'s", "'ve", "'ll", "'re", "'d", "'m", "n't", "s'"];

    private bool IsKnown(string w) =>
        frequency.ContainsKey(w) || known.Contains(w) || userWords.Contains(w) || sessionIgnored.Contains(w);

    private long Score(string w)
    {
        if (frequency.TryGetValue(w, out var f)) return f;
        if (known.Contains(w) || userWords.Contains(w)) return 50_000_000; // treat as fairly common
        return -1;
    }

    /// <summary>
    /// Finds the words in <paramref name="text"/> that should be checked, skipping slash commands,
    /// &lt;placeholders&gt;, URLs, ALL-CAPS abbreviations and words joined to numbers.
    /// </summary>
    public static List<SpellToken> Tokenize(string text)
    {
        var tokens = new List<SpellToken>();
        if (string.IsNullOrEmpty(text))
            return tokens;

        var skip = new List<(int Start, int End)>();
        foreach (Match m in SkipRegex().Matches(text))
            skip.Add((m.Index, m.Index + m.Length));

        foreach (Match m in WordRegex().Matches(text))
        {
            var start = m.Index;
            var word = m.Value;

            // Trim quote-style apostrophes: 'hello' → hello
            while (word.Length > 0 && word[0] == '\'') { word = word[1..]; start++; }
            while (word.Length > 0 && word[^1] == '\'' && !word.EndsWith("s'", StringComparison.Ordinal)) word = word[..^1];
            if (word.Length <= 1)
                continue;

            var end = start + word.Length;
            if (skip.Any(s => start < s.End && end > s.Start))
                continue;

            // Glued to digits or symbols: a8s, p4s, e12s, foo_bar
            if (start > 0 && (char.IsDigit(text[start - 1]) || text[start - 1] is '_' or '/' or '@' or '#' or '<'))
                continue;
            if (end < text.Length && (char.IsDigit(text[end]) || text[end] is '_' or '@'))
                continue;

            // ALL CAPS abbreviations (DPS, LB3, PF)
            if (word.Length >= 2 && word.All(c => !char.IsLetter(c) || char.IsUpper(c)))
                continue;

            tokens.Add(new SpellToken(start, word.Length, word));
        }

        return tokens;
    }

    /// <summary>Tokens in the text that aren't spelled correctly.</summary>
    public List<SpellToken> FindErrors(string text)
    {
        if (!IsLoaded)
            return [];
        return Tokenize(text).Where(t => !IsCorrect(t.Word)).ToList();
    }

    // --------------------------------------------------------------------- suggestions

    public List<string> Suggest(string word, int max = 6)
    {
        var w = Normalize(word);
        if (w.Length == 0)
            return [];

        var found = new Dictionary<string, (int Distance, long Score)>(StringComparer.Ordinal);

        lock (gate)
        {
            var edits1 = Edits(w).ToHashSet(StringComparer.Ordinal);
            foreach (var e in edits1)
            {
                var s = Score(e);
                if (s < 0) continue;
                // Just a missing apostrophe ("dont" → "don't") is almost always what was meant.
                var distance = e.Replace("'", "") == w ? 0 : 1;
                found[e] = (distance, s);
            }

            // Only go two edits out if one edit didn't find much (and the word isn't huge).
            if (found.Count < 3 && w.Length <= 14)
            {
                foreach (var e1 in edits1)
                    foreach (var e2 in Edits(e1))
                    {
                        if (found.ContainsKey(e2) || e2 == w) continue;
                        var s = Score(e2);
                        if (s >= 0) found[e2] = (2, s);
                    }
            }
        }

        return found
            .OrderBy(kv => kv.Value.Distance)
            .ThenByDescending(kv => kv.Value.Score)
            .Take(max)
            .Select(kv => MatchCase(word, kv.Key))
            .ToList();
    }

    /// <summary>All strings one edit away (Damerau-Levenshtein: delete, transpose, replace, insert).</summary>
    private static IEnumerable<string> Edits(string w)
    {
        for (var i = 0; i <= w.Length; i++)
        {
            var left = w[..i];
            var right = w[i..];

            if (right.Length > 0)
                yield return left + right[1..];                                   // delete
            if (right.Length > 1)
                yield return left + right[1] + right[0] + right[2..];             // transpose
            foreach (var c in Alphabet)
            {
                if (right.Length > 0 && c != right[0])
                    yield return left + c + right[1..];                           // replace
                yield return left + c + right;                                    // insert
            }
        }
    }

    private static string MatchCase(string original, string suggestion)
    {
        if (original.Length > 1 && original.All(c => !char.IsLetter(c) || char.IsUpper(c)))
            return suggestion.ToUpperInvariant();
        if (original.Length > 0 && char.IsUpper(original[0]))
            return char.ToUpperInvariant(suggestion[0]) + suggestion[1..];
        return suggestion;
    }

    /// <summary>Lower-case, curly apostrophes made straight.</summary>
    public static string Normalize(string word) =>
        word.Trim().Replace('’', '\'').Replace('‘', '\'').ToLowerInvariant();

    // Letters plus inner apostrophes (straight or curly).
    [GeneratedRegex(@"\p{L}[\p{L}'’]*")]
    private static partial Regex WordRegex();

    // Things never to check: URLs, <placeholders>, the command word of a "/command", and
    // auto-translate phrases (between the game's \uE040 … \uE041 arrows).
    [GeneratedRegex(@"(?:https?://|www\.)\S+|<[^>]*>|(?:^|\s)/\S+|\uE040[^\uE041]*\uE041")]
    private static partial Regex SkipRegex();
}
