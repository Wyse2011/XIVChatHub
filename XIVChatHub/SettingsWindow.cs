using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace XIVChatHub;

public sealed class SettingsWindow : Window
{
    private readonly Plugin plugin;
    private int presetIndex;
    private string newPersonName = "";
    private string newPersonWorld = "";
    private string newWord = "";
    private string wordFilter = "";

    public SettingsWindow(Plugin plugin) : base("XIVChatHub Settings###XIVChatHubSettings")
    {
        this.plugin = plugin;
        Size = new Vector2(520, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    private Configuration C => plugin.Config;

    public override void Draw()
    {
        if (!ImGui.BeginTabBar("##settingstabs"))
            return;

        if (ImGui.BeginTabItem("General"))
        {
            DrawGeneral();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Appearance"))
        {
            DrawAppearance();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("People"))
        {
            DrawPeople();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Spelling"))
        {
            DrawSpelling();
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    // =====================================================================================
    // General
    // =====================================================================================

    private void DrawGeneral()
    {
        var c = C;
        var changed = false;

        Section("Window");
        changed |= Checkbox("Open XIVChatHub when the plugin loads", c.OpenOnLoad, v => c.OpenOnLoad = v);
        changed |= Checkbox("Hide the game's chat log while XIVChatHub is open", c.HideVanillaChat, v => c.HideVanillaChat = v);
        if (c.HideVanillaChat)
            ImGui.TextWrapped("Tip: the game still owns the Enter key, so click XIVChatHub's message box to type.");

        Section("History");
        changed |= Checkbox("Load the game's existing chat log when XIVChatHub starts", c.LoadGameHistory, v => c.LoadGameHistory = v);
        if (ImGui.Button("Reload history from the game now"))
            plugin.ReloadGameHistory();
        ImGui.SameLine();
        ImGui.TextDisabled("(replaces what's shown)");

        Section("Whispers");
        changed |= Checkbox("Open XIVChatHub when someone whispers you", c.OpenOnWhisper, v => c.OpenOnWhisper = v);
        changed |= Checkbox("Shake the whisper icon on a new message", c.ShakeOnWhisper, v => c.ShakeOnWhisper = v);
        changed |= Checkbox("Play a sound on a new whisper", c.SoundOnWhisper, v => c.SoundOnWhisper = v);
        if (c.SoundOnWhisper)
        {
            var se = c.WhisperSoundEffect;
            ImGui.SetNextItemWidth(160);
            if (ImGui.SliderInt("Sound (<se.#>)", ref se, 1, 16))
            {
                c.WhisperSoundEffect = se;
                changed = true;
            }
        }

        Section("Messages");
        changed |= Checkbox("Show timestamps", c.ShowTimestamps, v => c.ShowTimestamps = v);
        changed |= Checkbox("24-hour clock", c.Use24HourClock, v => c.Use24HourClock = v);
        changed |= Checkbox("Group messages from the same person", c.GroupMessages, v => c.GroupMessages = v);
        changed |= Checkbox("Show system messages in General", c.ShowSystemInGeneral, v => c.ShowSystemInGeneral = v);
        var max = c.MaxMessagesPerChannel;
        ImGui.SetNextItemWidth(160);
        if (ImGui.InputInt("Messages kept per channel", ref max, 100))
        {
            c.MaxMessagesPerChannel = Math.Clamp(max, 50, 10000);
            changed = true;
        }

        Section("Channel rail");
        changed |= Checkbox("Show channels nobody has talked in yet", c.ShowEmptyChannels, v => c.ShowEmptyChannels = v);
        if (c.HiddenChannels.Count > 0)
        {
            ImGui.TextUnformatted("Hidden channels (click to show again):");
            foreach (var id in c.HiddenChannels.ToArray())
            {
                if (ImGui.SmallButton($"Show {id}"))
                {
                    c.HiddenChannels.Remove(id);
                    changed = true;
                }
            }
        }

        if (changed)
            c.Save();
    }

    // =====================================================================================
    // Appearance
    // =====================================================================================

    private void DrawAppearance()
    {
        var t = C.Theme;

        Section("Text size");
        var size = TextFont.Resolve(C.TextSizePx);
        ImGui.SetNextItemWidth(220);
        if (ImGui.SliderFloat("##textsize", ref size, TextFont.MinSize, TextFont.MaxSize, "%.0f px"))
            C.TextSizePx = MathF.Round(size);
        if (ImGui.IsItemDeactivatedAfterEdit())
            C.Save();
        ImGui.SameLine();
        if (ImGui.Button("Smaller")) { C.TextSizePx = Math.Max(TextFont.MinSize, size - 1); C.Save(); }
        ImGui.SameLine();
        if (ImGui.Button("Larger")) { C.TextSizePx = Math.Min(TextFont.MaxSize, size + 1); C.Save(); }
        ImGui.SameLine();
        if (ImGui.Button("Default##size")) { C.TextSizePx = 0; C.Save(); }
        ImGui.TextDisabled("Applies to messages, the header and the message box.");

        Section("Theme");
        ImGui.SetNextItemWidth(240);
        var names = Theme.Presets.Select(p => p.Name).ToArray();
        ImGui.Combo("##preset", ref presetIndex, names, names.Length);
        ImGui.SameLine();
        if (ImGui.Button("Apply preset"))
        {
            C.Theme = Theme.Presets[presetIndex].Make();
            C.Save();
            t = C.Theme;
        }
        ImGui.TextDisabled("Applying a preset replaces all the colours below.");

        var changed = false;

        Section("Backgrounds");
        changed |= Color("Channel rail", t.RailBackground, v => t.RailBackground = v);
        changed |= Color("Messages", t.MainBackground, v => t.MainBackground = v);
        changed |= Color("Header bar", t.HeaderBackground, v => t.HeaderBackground = v);
        changed |= Color("Message box", t.InputBackground, v => t.InputBackground = v);
        changed |= Color("Dividers", t.Divider, v => t.Divider = v);
        ImGui.TextDisabled("Lower the alpha (A) for a see-through window.");

        Section("Text");
        changed |= Color("Message text", t.Text, v => t.Text = v);
        changed |= Color("Timestamps and hints", t.MutedText, v => t.MutedText = v);
        changed |= Color("Channel name in header", t.HeaderText, v => t.HeaderText = v);
        changed |= Color("Typing text", t.InputText, v => t.InputText = v);
        changed |= Checkbox("Colour message text with its channel colour", t.ColorMessageTextByChannel, v => t.ColorMessageTextByChannel = v);

        Section("Channel rail");
        changed |= Color("Idle button", t.ButtonIdle, v => t.ButtonIdle = v);
        changed |= Color("Selected marker", t.SelectionPill, v => t.SelectionPill = v);
        changed |= Color("Unread badge", t.UnreadBadge, v => t.UnreadBadge = v);
        changed |= Color("Unread badge text", t.UnreadBadgeText, v => t.UnreadBadgeText = v);
        changed |= Color("New whisper (pulse colour 1)", t.WhisperAlertA, v => t.WhisperAlertA = v);
        changed |= Color("New whisper (pulse colour 2)", t.WhisperAlertB, v => t.WhisperAlertB = v);
        changed |= Color("+ and settings buttons", t.ActionButton, v => t.ActionButton = v);

        Section("Chat types");
        changed |= Color("Tells / whispers", t.TellColor, v => t.TellColor = v);
        changed |= Color("Emotes", t.EmoteColor, v => t.EmoteColor = v);
        changed |= Color("Other (battle, loot, …)", t.OtherColor, v => t.OtherColor = v);
        changed |= Color("Spelling mistakes", t.SpellError, v => t.SpellError = v);

        Section("Channels");
        foreach (var def in Channels.All)
        {
            var id = def.Id;
            changed |= Color(def.Name, t.ChannelColor(id), v => t.ChannelColors[id] = v);
            if (t.ChannelColors.ContainsKey(id))
            {
                ImGui.SameLine();
                if (ImGui.SmallButton($"Reset##{id}"))
                {
                    t.ChannelColors.Remove(id);
                    changed = true;
                }
            }
        }

        if (changed)
            C.Save();
    }

    // =====================================================================================
    // People
    // =====================================================================================

    private void DrawPeople()
    {
        ImGui.TextWrapped("Give people you talk to a lot their own colour. It's used for their name in every " +
                          "channel (Say, Party, FC…), and optionally their messages and whisper button. " +
                          "Tip: right-click anyone's name in chat → Colour for…");

        Section("Add someone");
        ImGui.SetNextItemWidth(180);
        ImGui.InputTextWithHint("##pname", "First Last", ref newPersonName, 40);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(120);
        ImGui.InputTextWithHint("##pworld", "World (optional)", ref newPersonWorld, 30);
        ImGui.SameLine();
        if (ImGui.Button("Add") && newPersonName.Trim().Length > 0)
        {
            var name = newPersonName.Trim();
            C.PlayerColors.Add(new PlayerColor
            {
                Name = name,
                World = newPersonWorld.Trim(),
                Color = ChatWindow.PleasantColor(name),
            });
            C.Save();
            newPersonName = newPersonWorld = "";
        }

        Section($"Coloured people ({C.PlayerColors.Count})");
        if (C.PlayerColors.Count == 0)
        {
            ImGui.TextDisabled("Nobody yet.");
            return;
        }

        if (!ImGui.BeginTable("##people", 6, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingFixedFit))
            return;

        ImGui.TableSetupColumn("Colour");
        ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("World");
        ImGui.TableSetupColumn("Messages");
        ImGui.TableSetupColumn("Whisper btn");
        ImGui.TableSetupColumn("");
        ImGui.TableHeadersRow();

        PlayerColor? remove = null;
        var changed = false;
        for (var i = 0; i < C.PlayerColors.Count; i++)
        {
            var p = C.PlayerColors[i];
            ImGui.PushID(i);
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            var col = p.Color;
            if (ImGui.ColorEdit4("##c", ref col, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoAlpha))
            {
                p.Color = col;
                C.PlayerColorsChanged();
            }
            changed |= ImGui.IsItemDeactivatedAfterEdit();

            ImGui.TableNextColumn();
            ImGui.TextColored(p.Color, p.Name);

            ImGui.TableNextColumn();
            ImGui.TextDisabled(string.IsNullOrEmpty(p.World) ? "any" : p.World);

            ImGui.TableNextColumn();
            var m = p.ColorMessages;
            if (ImGui.Checkbox("##m", ref m)) { p.ColorMessages = m; changed = true; }

            ImGui.TableNextColumn();
            var b = p.ColorWhisperButton;
            if (ImGui.Checkbox("##b", ref b)) { p.ColorWhisperButton = b; changed = true; }

            ImGui.TableNextColumn();
            if (ImGui.SmallButton("Remove"))
                remove = p;

            ImGui.PopID();
        }
        ImGui.EndTable();

        if (remove != null)
        {
            C.PlayerColors.Remove(remove);
            changed = true;
        }
        if (changed)
            C.Save();
    }

    // =====================================================================================
    // Spelling
    // =====================================================================================

    private void DrawSpelling()
    {
        var c = C;
        if (Checkbox("Check spelling as I type", c.SpellCheckEnabled, v => c.SpellCheckEnabled = v))
            c.Save();

        ImGui.TextDisabled(plugin.Spelling.IsLoaded
            ? $"English dictionary loaded ({plugin.Spelling.WordCount:N0} words, including FFXIV names and chat slang)."
            : "Loading dictionary…");
        ImGui.TextWrapped("Misspelled words get a red squiggle. Right-click one for suggestions, or to add it " +
                          "to your dictionary. Slash commands, <t>-style placeholders, links, ALL-CAPS " +
                          "abbreviations and names of people you've seen in chat are never flagged.");

        Section("Your dictionary");
        ImGui.SetNextItemWidth(200);
        var add = ImGui.InputTextWithHint("##newword", "Add a word", ref newWord, 40, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        add |= ImGui.Button("Add##word");
        if (add && newWord.Trim().Length > 0)
        {
            c.UserDictionary.Add(SpellChecker.Normalize(newWord));
            c.Save();
            plugin.Spelling.SetUserWords(c.UserDictionary);
            newWord = "";
        }

        if (c.UserDictionary.Count == 0)
        {
            ImGui.TextDisabled("Empty. Words you add from the right-click menu show up here.");
            return;
        }

        ImGui.SetNextItemWidth(200);
        ImGui.InputTextWithHint("##filter", "Filter", ref wordFilter, 40);

        string? removeWord = null;
        if (ImGui.BeginChild("##words", new Vector2(0, 220), true))
        {
            foreach (var w in c.UserDictionary)
            {
                if (wordFilter.Length > 0 && !w.Contains(wordFilter, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (ImGui.SmallButton($"x##{w}"))
                    removeWord = w;
                ImGui.SameLine();
                ImGui.TextUnformatted(w);
            }
        }
        ImGui.EndChild();

        if (removeWord != null)
        {
            c.UserDictionary.Remove(removeWord);
            c.Save();
            plugin.Spelling.SetUserWords(c.UserDictionary);
        }
    }

    // =====================================================================================
    // helpers
    // =====================================================================================

    private static void Section(string title)
    {
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextDisabled(title);
        ImGui.Separator();
    }

    private static bool Checkbox(string label, bool value, Action<bool> set)
    {
        var v = value;
        if (!ImGui.Checkbox(label, ref v))
            return false;
        set(v);
        return true;
    }

    /// <summary>Colour swatch + picker. Applies live while dragging; returns true when an edit finishes (to save).</summary>
    private static bool Color(string label, Vector4 value, Action<Vector4> set)
    {
        var v = value;
        if (ImGui.ColorEdit4(label, ref v, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.AlphaPreviewHalf))
            set(v);
        return ImGui.IsItemDeactivatedAfterEdit();
    }
}
