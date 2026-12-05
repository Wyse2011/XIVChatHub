using System.Reflection;
using System.Text.RegularExpressions;
using Dalamud.Game.Command;

namespace XIVChatHub;

/// <summary>One slash command that can be suggested.</summary>
public sealed record CommandSuggestion(
    string Command,          // "/penumbra"
    string[] Aliases,        // other spellings that also match ("/s", "/say"…)
    string Description,      // one line
    string? Source,          // plugin name ("Penumbra", "Dalamud"), "Chat", "Emote", or null for other game commands
    bool Hidden = false,     // plugin marked it "don't show in help" (still suggested, ranked lower)
    CommandKind Kind = CommandKind.Game,
    string Usage = "");      // longer "how to use it" text for the Command Guide

public enum CommandKind { Chat, Plugin, Emote, Game }

/// <summary>An installed plugin: what it is, whether it's running, its commands, and how to open it.</summary>
public sealed record PluginEntry(
    string Name,
    string InternalName,
    string Summary,
    string Author,
    string Version,
    bool Loaded,
    bool HasMainUi,
    bool HasConfigUi,
    Dalamud.Plugin.IExposedPlugin? Handle,
    List<CommandSuggestion> Commands);

/// <summary>
/// Every slash command we can autocomplete: the game's own (from its TextCommand sheet, with
/// descriptions) and every command registered by each installed Dalamud plugin, with the name of
/// the plugin that owns it and its help text. Rebuilt every few seconds so newly loaded plugins
/// show up.
/// </summary>
public sealed partial class CommandCatalog
{
    private List<CommandSuggestion> all = [];
    private long builtAt = -1; // -1 = never built (or invalidated)
    private const long RefreshMs = 5_000;

    public int GameCount { get; private set; }
    public int PluginCount { get; private set; }
    public int EmoteCount { get; private set; }

    /// <summary>Every installed plugin (plus Dalamud itself), with its commands. Loaded ones first.</summary>
    public IReadOnlyList<PluginEntry> Plugins
    {
        get
        {
            _ = All; // make sure it's fresh
            return plugins;
        }
    }
    private List<PluginEntry> plugins = [];
    public int LockedEmoteCount { get; private set; }

    /// <summary>Forces a rebuild next time (e.g. you just unlocked an emote).</summary>
    public void Invalidate() => builtAt = -1;

    // Chat-channel commands, always available (the game's own sheet has them too, but these come
    // with plain-English descriptions and are listed first).
    private static readonly CommandSuggestion[] ChatCommands = BuildChatCommands();

    private static CommandSuggestion[] BuildChatCommands()
    {
        var list = new List<CommandSuggestion>
        {
            Chat("/say", ["/s"], "Say: talk to people near you",
                "/say message  (or /s message)\nEveryone close to you sees it."),
            Chat("/yell", ["/y"], "Yell: talk to people in a wider area",
                "/yell message  (or /y message)\nReaches further than Say, but not the whole zone."),
            Chat("/shout", ["/sh"], "Shout: talk to everyone in the zone",
                "/shout message  (or /sh message)\nEveryone in the zone sees it. Use sparingly!"),
            Chat("/party", ["/p"], "Party chat",
                "/party message  (or /p message)\nOnly your party sees it."),
            Chat("/alliance", ["/a"], "Alliance chat",
                "/alliance message  (or /a message)\nOnly works in an alliance raid."),
            Chat("/freecompany", ["/fc"], "Free Company chat",
                "/fc message\nEveryone in your Free Company who's online sees it."),
            Chat("/tell", ["/t"], "Whisper someone",
                "/tell First Last@World message\nThe @World part can be left off for people on your home world.\n" +
                "Tip: /tell <t> message whispers your current target."),
            Chat("/reply", ["/r"], "Reply to the last person who whispered you",
                "/reply message  (or /r message)\nSends a tell to whoever whispered you last."),
            Chat("/beginner", ["/n", "/novice"], "Novice Network chat",
                "/n message\nOnly works if you're in the Novice Network (new players and mentors)."),
            Chat("/pvpteam", [], "PvP Team chat", "/pvpteam message\nOnly your PvP team sees it."),
            Chat("/echo", ["/e"], "A message only you can see",
                "/echo message  (or /e message)\nShows a line in your own chat that nobody else sees. Handy in macros."),
            Chat("/emote", ["/em"], "Custom emote (needs text after it)",
                "/em waves hello  →  \"Your Name waves hello.\"\nNeeds text after it: describe what your character does. " +
                "It's sent to people nearby, like Say."),
        };
        for (var i = 1; i <= 8; i++)
            list.Add(Chat($"/linkshell{i}", [$"/l{i}"], $"Linkshell {i} chat",
                $"/l{i} message\nOnly members of your linkshell in slot {i} see it."));
        for (var i = 1; i <= 8; i++)
            list.Add(Chat($"/cwlinkshell{i}", [$"/cwl{i}"], $"Cross-world Linkshell {i} chat",
                $"/cwl{i} message\nOnly members of your cross-world linkshell in slot {i} see it (any world)."));
        return list.ToArray();
    }

    private static CommandSuggestion Chat(string cmd, string[] aliases, string desc, string usage) =>
        new(cmd, aliases, desc, "Chat", Kind: CommandKind.Chat, Usage: usage);
    public string? LastError { get; private set; }

    public IReadOnlyList<CommandSuggestion> All
    {
        get
        {
            if (builtAt < 0 || Environment.TickCount64 - builtAt > RefreshMs)
                Rebuild();
            return all;
        }
    }

    /// <summary>Plugin commands grouped by plugin, for the settings list.</summary>
    public IEnumerable<IGrouping<string, CommandSuggestion>> ByPlugin =>
        All.Where(s => s.Kind == CommandKind.Plugin).GroupBy(s => s.Source!).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

    public void Rebuild()
    {
        builtAt = Environment.TickCount64;
        LastError = null;
        var list = new List<CommandSuggestion>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // ---- Chat-channel commands first.
        foreach (var c in ChatCommands)
        {
            seen.Add(c.Command);
            foreach (var a in c.Aliases) seen.Add(a);
            list.Add(c);
        }

        // ---- Plugin commands: everything registered with Dalamud, by every plugin.
        var pluginCount = 0;
        try
        {
            var plugins = Plugin.PluginInterface.InstalledPlugins.ToList();
            var byInternal = plugins
                .GroupBy(p => p.InternalName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
            var summaryByName = plugins
                .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => Summary(g.First()), StringComparer.OrdinalIgnoreCase);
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

                // No help text? Use the plugin's own one-line description instead.
                var desc = FirstLine(info.HelpMessage);
                if (desc.Length == 0 && summaryByName.TryGetValue(source, out var summary) && summary.Length > 0)
                    desc = $"{source}: {summary}";
                list.Add(new CommandSuggestion(cmd, [], desc, source, !info.ShowInHelp, CommandKind.Plugin,
                    Usage: string.IsNullOrWhiteSpace(info.HelpMessage) ? desc : info.HelpMessage.Trim()));
                pluginCount++;
            }
        }
        catch (Exception ex)
        {
            LastError = $"Plugin commands: {ex.Message}";
            Plugin.Log.Warning(ex, "Couldn't list plugin commands");
        }

        // ---- Emotes: only the ones this character has unlocked.
        var emoteCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var emoteCount = 0;
        var lockedCount = 0;
        try
        {
            foreach (var emote in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Emote>())
            {
                if (emote.TextCommand.ValueNullable is not { } tc)
                    continue;
                var command = tc.Command.ExtractText().Trim();
                var name = emote.Name.ExtractText().Trim();
                if (!command.StartsWith('/') || name.Length == 0)
                    continue;

                var aliases = new[] { tc.ShortCommand, tc.Alias, tc.ShortAlias }
                    .Select(a => a.ExtractText().Trim())
                    .Where(a => a.StartsWith('/') && !a.Equals(command, StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                // Remember every emote command (unlocked or not) so the general game list skips them.
                emoteCommands.Add(command);
                foreach (var a in aliases) emoteCommands.Add(a);

                if (!Plugin.UnlockState.IsEmoteUnlocked(emote))
                {
                    lockedCount++;
                    continue;
                }
                if (!seen.Add(command))
                    continue;
                foreach (var a in aliases) seen.Add(a);

                var category = emote.EmoteCategory.ValueNullable?.Name.ExtractText();
                var desc = string.IsNullOrWhiteSpace(category) ? $"Emote: {name}" : $"Emote: {name}  ·  {category}";
                var usage = $"{name} emote.\n{command} on its own, or with someone targeted to do it at them.\n" +
                            $"{command} motion plays only the animation, with no chat message.";
                list.Add(new CommandSuggestion(command, aliases, desc, "Emote", Kind: CommandKind.Emote, Usage: usage));
                emoteCount++;
            }
        }
        catch (Exception ex)
        {
            LastError = (LastError == null ? "" : LastError + " ") + $"Emotes: {ex.Message}";
            Plugin.Log.Warning(ex, "Couldn't read emotes");
        }

        // ---- Other game commands.
        var gameCount = 0;
        try
        {
            foreach (var row in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.TextCommand>())
            {
                var command = row.Command.ExtractText().Trim();
                if (!command.StartsWith('/') || emoteCommands.Contains(command) || !seen.Add(command))
                    continue;

                var aliases = new[] { row.ShortCommand, row.Alias, row.ShortAlias }
                    .Select(a => a.ExtractText().Trim())
                    .Where(a => a.StartsWith('/') && !a.Equals(command, StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                foreach (var a in aliases) seen.Add(a);

                var full = row.Description.ExtractText().Replace("\r", "").Trim();
                list.Add(new CommandSuggestion(command, aliases, FirstLine(full), null, Usage: full));
                gameCount++;
            }
        }
        catch (Exception ex)
        {
            LastError = (LastError == null ? "" : LastError + " ") + $"Game commands: {ex.Message}";
            Plugin.Log.Warning(ex, "Couldn't read the game's command list");
        }

        // ---- Plugin directory (every installed plugin, with its commands).
        try
        {
            var byPlugin = list.Where(x => x.Kind == CommandKind.Plugin)
                .GroupBy(x => x.Source!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.OrderBy(x => x.Command, StringComparer.OrdinalIgnoreCase).ToList(),
                              StringComparer.OrdinalIgnoreCase);

            var entries = new List<PluginEntry>
            {
                new("Dalamud", "Dalamud", "The plugin framework itself: plugin installer, settings, logs and dev tools.",
                    "goatcorp", "", true, false, false, null, byPlugin.GetValueOrDefault("Dalamud") ?? []),
            };
            foreach (var p in Plugin.PluginInterface.InstalledPlugins
                         .GroupBy(p => p.InternalName, StringComparer.OrdinalIgnoreCase)
                         .Select(g => g.OrderByDescending(x => x.IsLoaded).First()))
            {
                entries.Add(new PluginEntry(
                    p.Name, p.InternalName, Summary(p), p.Manifest.Author ?? "", p.Version?.ToString() ?? "",
                    p.IsLoaded, p.HasMainUi, p.HasConfigUi, p,
                    byPlugin.GetValueOrDefault(p.Name) ?? []));
            }
            // Commands whose owner didn't match a plugin by name (rare): list them under their source.
            foreach (var (src, cmds) in byPlugin)
                if (!entries.Any(e => e.Name.Equals(src, StringComparison.OrdinalIgnoreCase)))
                    entries.Add(new PluginEntry(src, src, "", "", "", true, false, false, null, cmds));

            plugins = entries
                .OrderByDescending(e => e.Name == "Dalamud")
                .ThenByDescending(e => e.Loaded)
                .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex)
        {
            LastError = (LastError == null ? "" : LastError + " ") + $"Plugin list: {ex.Message}";
            Plugin.Log.Warning(ex, "Couldn't list installed plugins");
        }

        GameCount = gameCount;
        PluginCount = pluginCount;
        EmoteCount = emoteCount;
        LockedEmoteCount = lockedCount;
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
            // With just "/": chat channels, then plugins, then emotes, then other game commands.
            .ThenBy(r => q == "/" ? (int)r.S.Kind : 0)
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

    /// <summary>A plugin's one-line description (its punchline, else the first line of its description).</summary>
    private static string Summary(Dalamud.Plugin.IExposedPlugin p)
    {
        try
        {
            var m = p.Manifest;
            if (!string.IsNullOrWhiteSpace(m.Punchline)) return FirstLine(m.Punchline);
            return FirstLine(m.Description);
        }
        catch
        {
            return "";
        }
    }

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
