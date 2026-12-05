using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace XIVChatHub;

/// <summary>
/// The Command Guide: every command and text tag you can use, by category, with a short
/// description, a "how to use it" tooltip, and click-to-insert into the message box.
/// </summary>
public sealed class CommandGuideWindow : Window
{
    private readonly Plugin plugin;
    private string search = "";

    public CommandGuideWindow(Plugin plugin) : base("XIVChatHub · Command Guide###XIVChatHubGuide")
    {
        this.plugin = plugin;
        Size = new Vector2(560, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(380, 300), MaximumSize = new Vector2(2000, 2000) };
    }

    private Theme T => plugin.Config.Theme;

    // ------------------------------------------------------------------ text tags

    /// <summary>A text tag the game replaces when the message is sent, like &lt;t&gt;.</summary>
    private sealed record Tag(string Text, string Description, string Usage);

    private static readonly Tag[] Tags = BuildTags();

    private static Tag[] BuildTags()
    {
        var list = new List<Tag>
        {
            new("<t>", "Your current target's name", "Replaced with the name of whatever you have targeted.\ne.g. /p Healing <t>!  →  \"Healing Kai Moon!\""),
            new("<tt>", "Your target's target", "The name of whatever your target is targeting.\ne.g. /p Boss is on <tt>"),
            new("<me>", "Your own name", "Replaced with your character's name."),
            new("<f>", "Your focus target", "The name of your focus target (set one with /focustarget or the target menu)."),
            new("<mo>", "Whatever your mouse is over", "The name of the character under your mouse cursor."),
            new("<r>", "Last person who whispered you", "The name of the last person who sent you a tell."),
            new("<pos>", "Your current map position", "Your coordinates, e.g. \"Limsa Lominsa Lower Decks ( 9.5 , 11.2 )\"."),
            new("<flag>", "Your map flag", "A clickable link to the flag you placed on your map.\ne.g. /p Meet at <flag>"),
            new("<hp>", "Your HP", "Your current HP. Use <hpp> for a percentage."),
            new("<hpp>", "Your HP %", "Your current HP as a percentage."),
            new("<mp>", "Your MP", "Your current MP. Use <mpp> for a percentage."),
            new("<mpp>", "Your MP %", "Your current MP as a percentage."),
            new("<wait.3>", "Wait (macros only)", "Pauses a macro for that many seconds (1–60) after a line.\ne.g. /ac \"Sprint\" <wait.2>\nOnly works in macros, not typed chat."),
        };
        for (var i = 1; i <= 8; i++)
            list.Add(new($"<{i}>", $"Party member {i}", $"The name of the person in slot {i} of your party list (<1> is you)."));
        for (var i = 1; i <= 16; i++)
            list.Add(new($"<se.{i}>", $"Sound effect {i}", $"Plays chat sound {i} for everyone who receives the message (if they have chat sounds on).\ne.g. /p Pull in 5 <se.{i}>"));
        return list.ToArray();
    }

    // ------------------------------------------------------------------ drawing

    public override void Draw()
    {
        var cat = plugin.Commands;

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##guidesearch", "Search everything (command, plugin, what it does)…", ref search, 80);
        ImGui.TextDisabled("Click something to put it in your message box. Hover for how to use it.");
        ImGui.Spacing();

        if (search.Trim().Length > 0)
        {
            DrawSearchResults(cat);
            return;
        }

        if (!ImGui.BeginTabBar("##guidetabs"))
            return;

        if (ImGui.BeginTabItem("Chat"))
        {
            List(cat.All.Where(s => s.Kind == CommandKind.Chat));
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"Emotes ({cat.EmoteCount})"))
        {
            if (cat.EmoteCount == 0)
                ImGui.TextDisabled("Log in to see the emotes you've unlocked.");
            else if (cat.LockedEmoteCount > 0)
                ImGui.TextDisabled($"Showing the emotes you've unlocked. {cat.LockedEmoteCount} more are still locked for this character.");
            List(cat.All.Where(s => s.Kind == CommandKind.Emote).OrderBy(s => s.Command, StringComparer.OrdinalIgnoreCase));
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Plugins"))
        {
            DrawPlugins(cat);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Game"))
        {
            ImGui.TextDisabled("Everything else the game understands.");
            List(cat.All.Where(s => s.Kind == CommandKind.Game).OrderBy(s => s.Command, StringComparer.OrdinalIgnoreCase));
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Text tags"))
        {
            ImGui.TextWrapped("Put these anywhere in a message; the game swaps them for the real thing when it's sent.");
            ImGui.Spacing();
            if (ImGui.BeginChild("##tags"))
                foreach (var t in Tags)
                    Row(t.Text, null, t.Description, t.Usage, () => plugin.ChatWindow.InsertText(t.Text, isCommand: false));
            ImGui.EndChild();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void DrawPlugins(CommandCatalog cat)
    {
        if (!ImGui.BeginChild("##plugins"))
        {
            ImGui.EndChild();
            return;
        }

        foreach (var p in cat.Plugins.Where(p => p.Loaded && p.Commands.Count > 0))
        {
            ImGui.PushID(p.InternalName);
            var open = ImGui.CollapsingHeader($"{p.Name}  ({p.Commands.Count})###h", ImGuiTreeNodeFlags.None);
            if (ImGui.IsItemHovered() && p.Summary.Length > 0)
                Tooltip(p.Name, p.Summary);
            if (open)
            {
                if (p.Summary.Length > 0)
                {
                    ImGui.PushTextWrapPos(0);
                    ImGui.TextColored(T.MutedText, p.Summary);
                    ImGui.PopTextWrapPos();
                }
                foreach (var s in p.Commands)
                    CommandRow(s);
            }
            ImGui.PopID();
        }

        var idle = cat.Plugins.Where(p => p.Loaded && p.Commands.Count == 0 && p.Name != "Dalamud").ToList();
        if (idle.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextDisabled($"No slash commands: {string.Join(", ", idle.Select(p => p.Name))}");
        }
        ImGui.EndChild();
    }

    private void DrawSearchResults(CommandCatalog cat)
    {
        var q = search.Trim();
        bool Hit(string? s) => s != null && s.Contains(q, StringComparison.OrdinalIgnoreCase);

        if (!ImGui.BeginChild("##results"))
        {
            ImGui.EndChild();
            return;
        }

        var any = false;
        foreach (var (title, items) in new[]
                 {
                     ("Chat", cat.All.Where(s => s.Kind == CommandKind.Chat)),
                     ("Emotes", cat.All.Where(s => s.Kind == CommandKind.Emote)),
                     ("Plugins", cat.All.Where(s => s.Kind == CommandKind.Plugin)),
                     ("Game", cat.All.Where(s => s.Kind == CommandKind.Game)),
                 })
        {
            var hits = items.Where(s => Hit(s.Command) || s.Aliases.Any(Hit) || Hit(s.Description) || Hit(s.Source) || Hit(s.Usage))
                            .OrderBy(s => s.Command, StringComparer.OrdinalIgnoreCase).ToList();
            if (hits.Count == 0) continue;
            any = true;
            ImGui.TextColored(T.ActionButton, title);
            foreach (var s in hits)
                CommandRow(s);
            ImGui.Spacing();
        }

        var tagHits = Tags.Where(t => Hit(t.Text) || Hit(t.Description) || Hit(t.Usage)).ToList();
        if (tagHits.Count > 0)
        {
            any = true;
            ImGui.TextColored(T.ActionButton, "Text tags");
            foreach (var t in tagHits)
                Row(t.Text, null, t.Description, t.Usage, () => plugin.ChatWindow.InsertText(t.Text, isCommand: false));
        }

        if (!any)
            ImGui.TextDisabled($"Nothing matches \"{q}\".");
        ImGui.EndChild();
    }

    private void List(IEnumerable<CommandSuggestion> items)
    {
        if (ImGui.BeginChild("##list"))
            foreach (var s in items)
                CommandRow(s);
        ImGui.EndChild();
    }

    private void CommandRow(CommandSuggestion s)
    {
        var aliases = s.Aliases.Length > 0 ? string.Join("  ", s.Aliases) : null;
        var usage = string.IsNullOrWhiteSpace(s.Usage) ? s.Description : s.Usage;
        if (s.Kind == CommandKind.Plugin && s.Source != null)
            usage += $"\n\nFrom {s.Source}.";
        Row(s.Command, aliases, string.IsNullOrEmpty(s.Description) ? "(no description)" : s.Description, usage,
            () => plugin.ChatWindow.InsertText(s.Command, isCommand: true));
    }

    /// <summary>One clickable row: name (+ short forms) on the left, what it does on the right.</summary>
    private void Row(string name, string? aliases, string description, string usage, Action onClick)
    {
        ImGui.PushID(name);
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var h = ImGui.GetTextLineHeightWithSpacing();
        if (ImGui.Selectable("##row", false, ImGuiSelectableFlags.None, new Vector2(width, h)))
            onClick();
        var hovered = ImGui.IsItemHovered();
        ImGui.PopID();

        var dl = ImGui.GetWindowDrawList();
        var nameCol = 150f;
        dl.AddText(start, ImGui.ColorConvertFloat4ToU32(T.HeaderText), name);
        var x = start.X + ImGui.CalcTextSize(name).X + 8;
        if (aliases != null)
        {
            dl.AddText(new Vector2(x, start.Y), ImGui.ColorConvertFloat4ToU32(T.MutedText), aliases);
            x += ImGui.CalcTextSize(aliases).X + 8;
        }
        var descX = MathF.Max(start.X + nameCol, x + 4);
        dl.PushClipRect(new Vector2(descX, start.Y), new Vector2(start.X + width, start.Y + h), true);
        dl.AddText(new Vector2(descX, start.Y), ImGui.ColorConvertFloat4ToU32(T.MutedText), description);
        dl.PopClipRect();

        if (hovered)
            Tooltip(name, usage + "\n\n(click to put it in your message box)");
    }

    private void Tooltip(string title, string body)
    {
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 28f);
        ImGui.TextColored(T.ActionButton, title);
        ImGui.TextUnformatted(body);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }
}
