using System.Numerics;
using System.Text.RegularExpressions;

namespace XIVChatHub;

public enum AlertSoundKind
{
    None,
    /// <summary>One of the game's &lt;se.1&gt;–&lt;se.16&gt; chat sounds.</summary>
    Game,
    /// <summary>A .wav or .mp3 file on your computer.</summary>
    File,
}

public enum HighlightStyle
{
    /// <summary>Tint the whole message and colour the matched words.</summary>
    MessageAndWords,
    /// <summary>Only colour the matched words.</summary>
    WordsOnly,
    /// <summary>Only tint the whole message.</summary>
    MessageOnly,
}

/// <summary>One chat alert: "when someone says X in these channels, highlight it and make a sound".</summary>
[Serializable]
public class AlertRule
{
    public bool Enabled { get; set; } = true;
    public string Name { get; set; } = "New alert";

    /// <summary>Words or phrases, comma-separated (or a regular expression if <see cref="IsRegex"/>).</summary>
    public string Pattern { get; set; } = "";
    public bool IsRegex { get; set; }
    public bool WholeWord { get; set; } = true;
    public bool CaseSensitive { get; set; }

    /// <summary>Empty = every channel. Otherwise ChannelId names, plus "Tell" for whispers.</summary>
    public HashSet<string> Channels { get; set; } = new();

    public bool IgnoreMyOwnMessages { get; set; } = true;

    /// <summary>Phrases that cancel a match inside them, e.g. "Blood Rose" for a "Rose" alert.</summary>
    public List<string> IgnorePhrases { get; set; } = new();

    public Vector4 Color { get; set; } = new(1f, 0.78f, 0.25f, 1f);
    public HighlightStyle Highlight { get; set; } = HighlightStyle.MessageAndWords;

    /// <summary>Outline the matched words (in this colour) so they stand out even more.</summary>
    public bool Outline { get; set; }
    public Vector4 OutlineColor { get; set; } = new(0f, 0f, 0f, 1f);

    public AlertSoundKind Sound { get; set; } = AlertSoundKind.Game;
    public int GameSound { get; set; } = 2;
    public string SoundFile { get; set; } = "";
    /// <summary>0–100, custom files only (game sounds follow the game's volume).</summary>
    public int Volume { get; set; } = 80;

    /// <summary>Also show a Dalamud pop-up notification.</summary>
    public bool Popup { get; set; }

    /// <summary>Count as a mention on the channel button, even if the channel is muted.</summary>
    public bool CountAsMention { get; set; } = true;

    public const string TellChannel = "Tell";
}

/// <summary>Built-in alert for your own character's name.</summary>
[Serializable]
public class NameAlertSettings
{
    public bool Enabled { get; set; } = true;
    public bool FirstName { get; set; } = true;
    public bool LastName { get; set; }
    public bool FullName { get; set; } = true;
    /// <summary>Extra nicknames people call you (comma-separated), e.g. "Wy, Wysey".</summary>
    public string Nicknames { get; set; } = "";
    public AlertRule Rule { get; set; } = new() { Name = "My name", Color = new Vector4(0.98f, 0.66f, 0.10f, 1f) };
}

/// <summary>A match found in a message.</summary>
public readonly record struct AlertHit(int Start, int Length);

/// <summary>The result of checking one message against all alerts.</summary>
public sealed class AlertResult
{
    public static readonly AlertResult None = new([], null);

    public AlertResult(List<AlertHit> hits, AlertRule? rule, List<(AlertHit Hit, AlertRule Rule)>? ruleHits = null)
    {
        Hits = hits;
        Rule = rule;
        RuleHits = ruleHits ?? [];
    }

    /// <summary>Each match with the alert that made it (before merging), for "ignore this" menus.</summary>
    public List<(AlertHit Hit, AlertRule Rule)> RuleHits { get; }

    /// <summary>Every matched range (merged across rules), for word highlighting.</summary>
    public List<AlertHit> Hits { get; }
    /// <summary>The first rule that matched (its colour/sound/style win).</summary>
    public AlertRule? Rule { get; }
    public bool Matched => Rule != null;
}

/// <summary>Compiles alert rules into regexes and checks messages against them.</summary>
public sealed class AlertEngine
{
    private readonly Func<NameAlertSettings> nameAlert;
    private readonly Func<List<AlertRule>> rules;
    private List<(AlertRule Rule, Regex Regex, Regex? Ignore)> compiled = [];
    private string compiledKey = "";

    /// <summary>Bumped whenever rules change, so cached results on messages can be recomputed.</summary>
    public int Version { get; private set; }

    /// <summary>Your character's name, set by the plugin when you log in.</summary>
    public string? CharacterName { get; set; }

    public AlertEngine(Func<NameAlertSettings> nameAlert, Func<List<AlertRule>> rules)
    {
        this.nameAlert = nameAlert;
        this.rules = rules;
    }

    /// <summary>Errors from the last compile (bad regex etc.), by rule.</summary>
    public Dictionary<AlertRule, string> Errors { get; } = new();

    /// <summary>Recompiles if rules changed; returns the current version.</summary>
    public int Refresh()
    {
        EnsureCompiled();
        return Version;
    }

    /// <summary>Call after editing alert settings.</summary>
    public void Invalidate() => compiledKey = "";

    private void EnsureCompiled()
    {
        // Cheap change detection: rebuild when anything that affects matching changes.
        var key = BuildKey();
        if (key == compiledKey)
            return;

        compiledKey = key;
        Errors.Clear();
        var list = new List<(AlertRule, Regex, Regex?)>();

        var na = nameAlert();
        if (na.Enabled)
        {
            var words = new List<string>();
            if (!string.IsNullOrWhiteSpace(CharacterName))
            {
                var parts = CharacterName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (na.FullName) words.Add(CharacterName);
                if (na.FirstName && parts.Length > 0) words.Add(parts[0]);
                if (na.LastName && parts.Length > 1) words.Add(parts[^1]);
            }
            words.AddRange(SplitWords(na.Nicknames));
            if (words.Count > 0)
            {
                var r = Compile(na.Rule, words);
                if (r != null) list.Add((na.Rule, r, CompileIgnore(na.Rule)));
            }
        }

        foreach (var rule in rules())
        {
            if (!rule.Enabled || string.IsNullOrWhiteSpace(rule.Pattern))
                continue;
            var r = rule.IsRegex ? CompileRegex(rule, rule.Pattern) : Compile(rule, SplitWords(rule.Pattern));
            if (r != null) list.Add((rule, r, CompileIgnore(rule)));
        }

        compiled = list;
        Version++;
    }

    private string BuildKey()
    {
        var na = nameAlert();
        var sb = new System.Text.StringBuilder();
        sb.Append(CharacterName).Append('|').Append(na.Enabled).Append(na.FirstName).Append(na.LastName)
          .Append(na.FullName).Append(na.Nicknames).Append(RuleKey(na.Rule));
        foreach (var r in rules())
            sb.Append('|').Append(r.Enabled).Append(r.Pattern).Append(r.IsRegex).Append(RuleKey(r));
        return sb.ToString();
    }

    private static string RuleKey(AlertRule r) =>
        $"{r.WholeWord}{r.CaseSensitive}{r.IgnoreMyOwnMessages}{string.Join(',', r.Channels.Order())}|{string.Join('\u0001', r.IgnorePhrases)}";

    private static IEnumerable<string> SplitWords(string s) =>
        s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(w => w.Length > 0);

    private Regex? Compile(AlertRule rule, IEnumerable<string> words)
    {
        // Longest first so "Wyse Wyverna" wins over "Wyse".
        var alternatives = words.Distinct().OrderByDescending(w => w.Length).Select(Regex.Escape).ToArray();
        if (alternatives.Length == 0)
            return null;
        var body = $"(?:{string.Join('|', alternatives)})";
        return CompileRegex(rule, rule.WholeWord ? WholeWord(body) : body);
    }

    /// <summary>
    /// Whole-word match: not touching letters or digits, and not part of a hyphenated word
    /// ("Wyse-BTN", "Mega-Wyse"). Apostrophes and punctuation are fine ("Wyse's", "Wyse!").
    /// </summary>
    private static string WholeWord(string body) =>
        $@"(?<![\p{{L}}\p{{N}}])(?<![\p{{L}}\p{{N}}]-){body}(?![\p{{L}}\p{{N}}])(?!-[\p{{L}}\p{{N}}])";

    private Regex? CompileIgnore(AlertRule rule)
    {
        var phrases = rule.IgnorePhrases.Select(p => p.Trim()).Where(p => p.Length > 0)
            .OrderByDescending(p => p.Length).Select(Regex.Escape).ToArray();
        if (phrases.Length == 0)
            return null;
        try
        {
            return new Regex(WholeWord($"(?:{string.Join('|', phrases)})"),
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private Regex? CompileRegex(AlertRule rule, string pattern)
    {
        try
        {
            var opts = RegexOptions.CultureInvariant | (rule.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
            return new Regex(pattern, opts, TimeSpan.FromMilliseconds(50));
        }
        catch (ArgumentException ex)
        {
            Errors[rule] = ex.Message;
            return null;
        }
    }

    /// <summary>Checks a message. <paramref name="channelKey"/> is a ChannelId name or "Tell".</summary>
    public AlertResult Check(string text, string? channelKey, bool fromSelf)
    {
        EnsureCompiled();
        if (compiled.Count == 0 || string.IsNullOrEmpty(text))
            return AlertResult.None;

        AlertRule? first = null;
        var hits = new List<AlertHit>();
        var ruleHits = new List<(AlertHit, AlertRule)>();
        foreach (var (rule, regex, ignore) in compiled)
        {
            if (fromSelf && rule.IgnoreMyOwnMessages)
                continue;
            if (rule.Channels.Count > 0 && (channelKey == null || !rule.Channels.Contains(channelKey)))
                continue;

            MatchCollection matches;
            try
            {
                matches = regex.Matches(text);
                if (matches.Count == 0)
                    continue;
            }
            catch (RegexMatchTimeoutException)
            {
                continue;
            }

            // Ranges of any "ignore when part of" phrases in this message.
            var ignored = new List<(int Start, int End)>();
            if (ignore != null)
            {
                try
                {
                    foreach (Match im in ignore.Matches(text))
                        ignored.Add((im.Index, im.Index + im.Length));
                }
                catch (RegexMatchTimeoutException) { }
            }

            var any = false;
            foreach (Match m in matches)
            {
                if (m.Length == 0) continue;
                if (ignored.Any(r => m.Index < r.End && m.Index + m.Length > r.Start))
                    continue; // e.g. "Rose" inside "Blood Rose"
                var hit = new AlertHit(m.Index, m.Length);
                hits.Add(hit);
                ruleHits.Add((hit, rule));
                any = true;
            }
            if (any)
                first ??= rule;
        }

        return first == null ? AlertResult.None : new AlertResult(Merge(hits), first, ruleHits);
    }

    /// <summary>Sorts and merges overlapping ranges.</summary>
    private static List<AlertHit> Merge(List<AlertHit> hits)
    {
        if (hits.Count < 2)
            return hits;
        hits.Sort((a, b) => a.Start.CompareTo(b.Start));
        var merged = new List<AlertHit> { hits[0] };
        foreach (var h in hits.Skip(1))
        {
            var last = merged[^1];
            if (h.Start <= last.Start + last.Length)
                merged[^1] = new AlertHit(last.Start, Math.Max(last.Start + last.Length, h.Start + h.Length) - last.Start);
            else
                merged.Add(h);
        }
        return merged;
    }

    /// <summary>The key alert rules use for a message's channel.</summary>
    public static string? ChannelKey(Dalamud.Game.Text.XivChatType type)
    {
        if (XIVChatHub.Channels.IsTell(type)) return AlertRule.TellChannel;
        var ch = XIVChatHub.Channels.ForType(type);
        return ch?.ToString();
    }
}
