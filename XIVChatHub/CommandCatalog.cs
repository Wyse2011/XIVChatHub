using System.Text.RegularExpressions;

namespace XIVChatHub;

/// <summary>One slash command that can be suggested.</summary>
public sealed record CommandSuggestion(
    string Command,          // "/penumbra"
    string[] Aliases,        // other spellings that also match ("/s", "/say"…)
    string Description,      // one line
    string? Source);         // "Penumbra", "Dalamud", or null for the game

/// <summary>
/// Every slash command we can autocomplete: the game's own (from its TextCommand sheet, with
/// descriptions) and every command registered by loaded Dalamud plugins (with the plugin's name
/// and help text). Rebuilt every so often so newly loaded plugins show up.
/// </summary>
public sealed partial class CommandCatalog
{
    private List<CommandSuggestion> all = [];
    private long builtAt = long.MinValue;
    private const long RefreshMs = 15_000;

    public IReadOnlyList<CommandSuggestion> All
    {
        get
        {
            if (Environment.TickCount64 - builtAt > RefreshMs)
                Rebuild();
            return all;
        }
    }

    public void Rebuild()
    {
        builtAt = Environment.TickCount64;
        var list = new List<CommandSuggestion>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // ---- Plugin commands (first, so they win if a name clashes).
        try
        {
            var plugins = Plugin.PluginInterface.InstalledPlugins
                .Where(p => p.IsLoaded)
                .Select(p => (p.Name, Keys: new[] { Key(p.InternalName), Key(p.Name) }))
                .ToList();

            foreach (var (cmd, info) in Plugin.CommandManager.Commands)
            {
                if (!info.ShowInHelp && string.IsNullOrEmpty(info.HelpMessage))
                    continue;
                if (!seen.Add(cmd))
                    continue;
                list.Add(new CommandSuggestion(cmd, [], FirstLine(info.HelpMessage), GuessPlugin(cmd, plugins)));
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't list plugin commands");
        }

        // ---- Game commands.
        try
        {
            foreach (var row in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.TextCommand>())
            {
                var command = row.Command.ExtractText().Trim();
                if (!command.StartsWith('/') || !seen.Add(command))
                    continue;

                var aliases = new[] { row.ShortCommand, row.Alias, row.ShortAlias }
                    .Select(a => a.ExtractText().Trim())
                    .Where(a => a.StartsWith('/') && !a.Equals(command, StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                foreach (var a in aliases) seen.Add(a);

                list.Add(new CommandSuggestion(command, aliases, FirstLine(row.Description.ExtractText()), null));
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't read the game's command list");
        }

        all = list;
    }

    /// <summary>Best matches for what's typed (e.g. "/pe"): prefix matches first, then "contains".</summary>
    public List<CommandSuggestion> Find(string typed, int max = 8)
    {
        var q = typed.Trim().ToLowerInvariant();
        if (!q.StartsWith('/'))
            return [];

        var ranked = new List<(CommandSuggestion S, int Rank)>();
        foreach (var s in All)
        {
            var rank = Rank(s, q);
            if (rank >= 0)
                ranked.Add((s, rank));
        }

        return ranked
            .OrderBy(r => r.Rank)
            .ThenBy(r => r.S.Command.Length)
            .ThenBy(r => r.S.Command, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .Select(r => r.S)
            .ToList();
    }

    /// <summary>0 = exact, 1 = command starts with it, 2 = alias starts with it, 3 = name/plugin contains it, -1 = no.</summary>
    private static int Rank(CommandSuggestion s, string q)
    {
        var cmd = s.Command.ToLowerInvariant();
        if (cmd == q || s.Aliases.Any(a => a.Equals(q, StringComparison.OrdinalIgnoreCase))) return 0;
        if (cmd.StartsWith(q)) return 1;
        if (s.Aliases.Any(a => a.StartsWith(q, StringComparison.OrdinalIgnoreCase))) return 2;
        var bare = q[1..];
        if (bare.Length >= 2 && (cmd.Contains(bare) ||
                                 (s.Source?.Contains(bare, StringComparison.OrdinalIgnoreCase) ?? false)))
            return 3;
        return -1;
    }

    /// <summary>True if this is exactly a known command or alias.</summary>
    public bool IsExact(string typed) =>
        All.Any(s => Rank(s, typed.Trim().ToLowerInvariant()) == 0);

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Dalamud doesn't say which plugin owns a command, so guess from the names:
    /// "/penumbra" → Penumbra, "/glam" → Glamourer, "/xl…" → Dalamud.
    /// </summary>
    private static string? GuessPlugin(string command, List<(string Name, string[] Keys)> plugins)
    {
        var c = Key(command);
        if (c.StartsWith("xl") || c is "dalamud" or "dalamudui")
            return "Dalamud";

        (string Name, int Score)? best = null;
        foreach (var (name, keys) in plugins)
        {
            foreach (var k in keys)
            {
                if (k.Length == 0) continue;
                var score =
                    c == k ? 100 :
                    k.StartsWith(c) && c.Length >= 4 ? 80 :
                    c.StartsWith(k) && k.Length >= 4 ? 70 :
                    k.Contains(c) && c.Length >= 5 ? 60 :
                    c.Contains(k) && k.Length >= 5 ? 50 : 0;
                if (score > 0 && (best == null || score > best.Value.Score))
                    best = (name, score);
            }
        }
        return best?.Name;
    }

    private static string Key(string s) => KeyRegex().Replace(s.ToLowerInvariant(), "");

    private static string FirstLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var line = text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                       .FirstOrDefault() ?? "";
        return line.Length > 110 ? line[..110] + "…" : line;
    }

    [GeneratedRegex("[^a-z0-9]")]
    private static partial Regex KeyRegex();
}
