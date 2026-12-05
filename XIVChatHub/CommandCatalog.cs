using System.Reflection;
using System.Text.RegularExpressions;
using Dalamud.Game.Command;

namespace XIVChatHub;

/// <summary>One slash command that can be suggested.</summary>
public sealed record CommandSuggestion(
    string Command,          // "/penumbra"
    string[] Aliases,        // other spellings that also match ("/s", "/say"…)
    string Description,      // one line
    string? Source,          // plugin name ("Penumbra", "Dalamud"), or null for the game
    bool Hidden = false);    // plugin marked it "don't show in help" (still suggested, ranked lower)

/// <summary>
/// Every slash command we can autocomplete: the game's own (from its TextCommand sheet, with
/// descriptions) and every command registered by each installed Dalamud plugin, with the name of
/// the plugin that owns it and its help text. Rebuilt every few seconds so newly loaded plugins
/// show up.
/// </summary>
public sealed partial class CommandCatalog
{
    private List<CommandSuggestion> all = [];
    private long builtAt = long.MinValue;
    private const long RefreshMs = 5_000;

    public int GameCount { get; private set; }
    public int PluginCount { get; private set; }
    public string? LastError { get; private set; }

    public IReadOnlyList<CommandSuggestion> All
    {
        get
        {
            if (Environment.TickCount64 - builtAt > RefreshMs)
                Rebuild();
            return all;
        }
    }

    /// <summary>Plugin commands grouped by plugin, for the settings list.</summary>
    public IEnumerable<IGrouping<string, CommandSuggestion>> ByPlugin =>
        All.Where(s => s.Source != null).GroupBy(s => s.Source!).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

    public void Rebuild()
    {
        builtAt = Environment.TickCount64;
        LastError = null;
        var list = new List<CommandSuggestion>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // ---- Plugin commands: everything registered with Dalamud, by every plugin.
        var pluginCount = 0;
        try
        {
            var plugins = Plugin.PluginInterface.InstalledPlugins.ToList();
            var byInternal = plugins
                .GroupBy(p => p.InternalName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
            var guessKeys = plugins.Where(p => p.IsLoaded)
                .Select(p => (p.Name, Keys: new[] { Key(p.InternalName), Key(p.Name) }))
                .ToList();

            foreach (var (cmd, info) in Plugin.CommandManager.Commands)
            {
                if (!seen.Add(cmd))
                    continue;

                // Ask Dalamud which plugin registered it; fall back to matching names.
                string? source = null;
                var owner = OwnerOf(cmd, info);
                if (owner != null)
                    source = byInternal.TryGetValue(owner, out var name) ? name : owner;
                source ??= GuessPlugin(cmd, guessKeys) ?? "Plugin";

                list.Add(new CommandSuggestion(cmd, [], FirstLine(info.HelpMessage), source, !info.ShowInHelp));
                pluginCount++;
            }
        }
        catch (Exception ex)
        {
            LastError = $"Plugin commands: {ex.Message}";
            Plugin.Log.Warning(ex, "Couldn't list plugin commands");
        }

        // ---- Game commands.
        var gameCount = 0;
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
                gameCount++;
            }
        }
        catch (Exception ex)
        {
            LastError = (LastError == null ? "" : LastError + " ") + $"Game commands: {ex.Message}";
            Plugin.Log.Warning(ex, "Couldn't read the game's command list");
        }

        GameCount = gameCount;
        PluginCount = pluginCount;
        all = list;
    }

    /// <summary>Matches for what's typed: "/" alone lists everything; "/pe" → /penumbra first.</summary>
    public List<CommandSuggestion> Find(string typed, int max = 300)
    {
        var q = typed.Trim().ToLowerInvariant();
        if (!q.StartsWith('/'))
            return [];

        var ranked = new List<(CommandSuggestion S, int Rank)>();
        foreach (var s in All)
        {
            var rank = Rank(s, q);
            if (rank >= 0)
                ranked.Add((s, rank + (s.Hidden ? 10 : 0)));
        }

        return ranked
            .OrderBy(r => r.Rank)
            // With just "/", show plugin commands first (they're the ones you forget), then the game's.
            .ThenBy(r => q == "/" && r.S.Source == null ? 1 : 0)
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
    public bool IsExact(string typed)
    {
        var q = typed.Trim().ToLowerInvariant();
        return q.Length > 1 && All.Any(s => Rank(s, q) == 0);
    }

    // ------------------------------------------------------------------ who owns a command

    private static Func<string, IReadOnlyCommandInfo, string?>? ownerLookup;
    private static bool ownerLookupTried;

    /// <summary>
    /// Dalamud's public API doesn't say which plugin registered a command, but its internal
    /// CommandManager does (the plugin installer uses it). Reach it by reflection; if Dalamud
    /// ever changes that, we just fall back to guessing from names.
    /// </summary>
    private static string? OwnerOf(string command, IReadOnlyCommandInfo info)
    {
        if (!ownerLookupTried)
        {
            ownerLookupTried = true;
            ownerLookup = BuildOwnerLookup();
        }

        try
        {
            var name = ownerLookup?.Invoke(command, info);
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch
        {
            return null;
        }
    }

    private static Func<string, IReadOnlyCommandInfo, string?>? BuildOwnerLookup()
    {
        try
        {
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var scoped = (object)Plugin.CommandManager;

            // The service we were given wraps the real CommandManager in a private field.
            var service = scoped.GetType().GetField("commandManagerService", any)?.GetValue(scoped);
            if (service == null)
            {
                // Fallback: Dalamud.Service<CommandManager>.Get()
                var dalamud = typeof(IReadOnlyCommandInfo).Assembly;
                var cmType = dalamud.GetType("Dalamud.Game.Command.CommandManager");
                var serviceType = cmType == null ? null : dalamud.GetType("Dalamud.Service`1")?.MakeGenericType(cmType);
                service = serviceType?.GetMethod("Get", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, null);
            }
            if (service == null)
                return null;

            var method = service.GetType().GetMethod("GetHandlerAssemblyName", any, [typeof(string), typeof(IReadOnlyCommandInfo)]);
            if (method == null)
                return null;

            return (cmd, info) => method.Invoke(service, [cmd, info]) as string;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Command owner lookup unavailable; guessing plugin names instead");
            return null;
        }
    }

    /// <summary>Guess from names: "/penumbra" → Penumbra, "/glam" → Glamourer, "/xl…" → Dalamud.</summary>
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
