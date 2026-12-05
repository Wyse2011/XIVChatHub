using System.Globalization;
using System.Text;
using Lumina.Excel;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;

namespace XIVChatHub;

/// <summary>One auto-translate phrase from the game's Tab menu.</summary>
public sealed record AutoTranslatePhrase(uint Group, uint Key, string Text, string Category);

/// <summary>A category in the Tab menu ("Greetings", "Questions", "Jobs"…).</summary>
public sealed record AutoTranslateCategory(uint Group, string Title, List<AutoTranslatePhrase> Phrases);

/// <summary>
/// The game's auto-translate dictionary (the Tab menu in the vanilla chat box), read from its
/// Completion sheet: plain phrases ("Hello!", "Thank you.") plus categories that pull from other
/// sheets (jobs, places, items, mounts…). Phrases are sent as the game's own "Fixed" payload so
/// every player sees them in their own language.
/// Based on how Chat 2 does it (thanks!).
/// </summary>
public static class AutoTranslate
{
    /// <summary>Marks a phrase in the message box; the game's own green/red auto-translate arrows.</summary>
    public const char Open = '';
    public const char Close = '';

    private static List<AutoTranslateCategory> categories = [];
    private static List<AutoTranslatePhrase> all = [];
    private static HashSet<(uint, uint)> valid = [];
    private static Dictionary<string, AutoTranslatePhrase> byText = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, AutoTranslatePhrase> recentlyInserted = new(StringComparer.Ordinal);
    private static int loading;

    public static bool IsLoaded { get; private set; }
    public static IReadOnlyList<AutoTranslateCategory> Categories => categories;
    public static IReadOnlyList<AutoTranslatePhrase> All => all;

    /// <summary>Loads the dictionary on a background thread (it's large).</summary>
    public static void LoadInBackground()
    {
        if (Interlocked.Exchange(ref loading, 1) == 1)
            return;
        Task.Run(() =>
        {
            try
            {
                Load();
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "Couldn't load auto-translate phrases");
            }
        });
    }

    private static void Load()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var titles = new Dictionary<uint, string>();
        var phrases = new Dictionary<uint, List<AutoTranslatePhrase>>();
        var validSet = new HashSet<(uint, uint)>();

        foreach (var row in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Completion>())
        {
            uint group = row.Group;
            var title = row.GroupTitle.ExtractText().Trim();
            if (title.Length > 0 && !titles.ContainsKey(group))
                titles[group] = title;

            var lookup = LookupString(row.LookupTable);
            if (lookup == "@")
                continue;

            if (!phrases.TryGetValue(group, out var list))
                phrases[group] = list = [];

            try
            {
                if (lookup.Length == 0)
                {
                    // A plain phrase: "Hello!", "Thank you." …
                    var text = row.Text.ExtractText().Trim();
                    if (text.Length == 0) continue;
                    list.Add(new AutoTranslatePhrase(group, row.RowId, text, ""));
                    validSet.Add((group, row.RowId));
                }
                else
                {
                    // A reference to another sheet, e.g. "ClassJob[col-0,1-40]".
                    foreach (var (key, text) in ReadLookup(lookup.Replace(" ", "")))
                    {
                        list.Add(new AutoTranslatePhrase(group, key, text, ""));
                        validSet.Add((group, key));
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, $"Auto-translate lookup '{lookup}' skipped");
            }
        }

        var cats = phrases
            .Where(kv => kv.Value.Count > 0)
            .OrderBy(kv => kv.Key)
            .Select(kv =>
            {
                var title = titles.GetValueOrDefault(kv.Key, $"Group {kv.Key}").Trim('【', '】', ' ');
                var list = kv.Value.Select(p => p with { Category = title }).ToList();
                return new AutoTranslateCategory(kv.Key, title, list);
            })
            .ToList();

        var flat = cats.SelectMany(c => c.Phrases).ToList();
        var index = new Dictionary<string, AutoTranslatePhrase>(StringComparer.Ordinal);
        foreach (var p in flat)
            index.TryAdd(p.Text, p);

        categories = cats;
        all = flat;
        valid = validSet;
        byText = index;
        IsLoaded = true;
        Plugin.Log.Information($"Auto-translate: {flat.Count} phrases in {cats.Count} categories ({sw.ElapsedMilliseconds} ms)");
    }

    /// <summary>The LookupTable column as text, with numbers written out (e.g. "Item[1-100]").</summary>
    private static string LookupString(ReadOnlySeString s)
    {
        var sb = new StringBuilder();
        foreach (var p in s)
        {
            if (p.Type == ReadOnlySePayloadType.Text)
                sb.Append(Encoding.UTF8.GetString(p.Body.Span));
            else if (p.MacroCode == MacroCode.Num && p.TryGetExpression(out var num) && num.TryGetInt(out var val))
                sb.Append(val.ToString(CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>Reads "Sheet", "Sheet[1-5,7]", "Sheet[col-2]", "Sheet[col-0,noun]"… into (row, text) pairs.</summary>
    private static IEnumerable<(uint Key, string Text)> ReadLookup(string lookup)
    {
        var bracket = lookup.IndexOf('[');
        var sheetName = bracket < 0 ? lookup : lookup[..bracket];
        var columns = new List<int>();
        var ranges = new List<(uint Start, uint End)>();

        if (bracket >= 0)
        {
            var inner = lookup[(bracket + 1)..].TrimEnd(']');
            foreach (var part in inner.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.StartsWith("col-") && int.TryParse(part[4..], out var col))
                    columns.Add(col);
                else if (part.Contains('-'))
                {
                    var ab = part.Split('-');
                    if (ab.Length == 2 && uint.TryParse(ab[0], out var a) && uint.TryParse(ab[1], out var b))
                        ranges.Add((a, b));
                }
                else if (uint.TryParse(part, out var single))
                    ranges.Add((single, single));
                // "noun" and anything else: ignored
            }
        }
        if (columns.Count == 0)
            columns.Add(0);

        var sheet = Plugin.DataManager.Excel.GetSheet<RawRow>(null, sheetName);
        IEnumerable<RawRow> rows;
        if (ranges.Count == 0)
        {
            rows = sheet;
        }
        else
        {
            var picked = new List<RawRow>();
            foreach (var (start, end) in ranges)
                for (var i = start; i <= end; i++)
                    if (sheet.TryGetRow(i, out var r))
                        picked.Add(r);
            rows = picked;
        }

        foreach (var r in rows)
            foreach (var col in columns)
            {
                var text = r.ReadStringColumn(col).ExtractText().Trim();
                if (text.Length > 0)
                    yield return (r.RowId, text);
            }
    }

    // ------------------------------------------------------------------ searching & inserting

    public static List<AutoTranslatePhrase> Search(string query, int max = 200)
    {
        var q = query.Trim();
        if (q.Length == 0 || !IsLoaded)
            return [];
        return all
            .Select(p => (p, rank: p.Text.Equals(q, StringComparison.OrdinalIgnoreCase) ? 0
                : p.Text.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 1
                : p.Text.Contains(q, StringComparison.OrdinalIgnoreCase) ? 2
                : p.Category.Contains(q, StringComparison.OrdinalIgnoreCase) ? 3 : -1))
            .Where(x => x.rank >= 0)
            .OrderBy(x => x.rank).ThenBy(x => x.p.Text.Length)
            .Take(max)
            .Select(x => x.p)
            .ToList();
    }

    /// <summary>The text to put in the message box for a phrase (between the game's arrows).</summary>
    public static string Marked(AutoTranslatePhrase p)
    {
        lock (recentlyInserted)
            recentlyInserted[p.Text] = p;
        return $"{Open} {p.Text} {Close}";
    }

    // ------------------------------------------------------------------ sending

    /// <summary>
    /// Turns marked phrases (" Hello! ") into "&lt;at:group,key&gt;" placeholders. Unknown
    /// marked text is sent as plain text. The result is plain text, so it can be sanitised.
    /// </summary>
    public static string ToPlaceholders(string text)
    {
        if (text.IndexOf(Open) < 0)
            return text;

        var sb = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            var open = text.IndexOf(Open, i);
            if (open < 0) { sb.Append(text, i, text.Length - i); break; }
            var close = text.IndexOf(Close, open + 1);
            if (close < 0) { sb.Append(text, i, text.Length - i); break; }

            sb.Append(text, i, open - i);
            var phraseText = text[(open + 1)..close].Trim();
            AutoTranslatePhrase? p;
            lock (recentlyInserted)
                if (!recentlyInserted.TryGetValue(phraseText, out p))
                    byText.TryGetValue(phraseText, out p);
            if (p != null && valid.Contains((p.Group, p.Key)))
                sb.Append($"<at:{p.Group},{p.Key}>");
            else
                sb.Append(phraseText);
            i = close + 1;
        }
        return sb.ToString().Replace(Open.ToString(), "").Replace(Close.ToString(), "");
    }

    /// <summary>Replaces "&lt;at:group,key&gt;" placeholders in UTF-8 bytes with the game's Fixed payload.</summary>
    public static byte[] ReplacePlaceholders(byte[] bytes)
    {
        var search = "<at:"u8.ToArray();
        var output = new List<byte>(bytes.Length);
        var i = 0;
        while (i < bytes.Length)
        {
            if (i + search.Length < bytes.Length && bytes.AsSpan(i, search.Length).SequenceEqual(search))
            {
                var end = Array.IndexOf(bytes, (byte)'>', i);
                if (end > i)
                {
                    var tag = Encoding.UTF8.GetString(bytes, i + 4, end - i - 4);
                    var parts = tag.Split(',', 2);
                    if (parts.Length == 2 && uint.TryParse(parts[0], out var group) && uint.TryParse(parts[1], out var key) &&
                        valid.Contains((group, key)))
                    {
                        output.AddRange(FixedPayload(group, key));
                        i = end + 1;
                        continue;
                    }
                }
            }
            output.Add(bytes[i]);
            i++;
        }
        return output.ToArray();
    }

    private static byte[] FixedPayload(uint group, uint key) =>
        new Lumina.Text.SeStringBuilder()
            .BeginMacro(MacroCode.Fixed)
            .AppendUIntExpression(group - 1)
            .AppendUIntExpression(key)
            .EndMacro()
            .ToArray();
}
