using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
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
    private string newLineFilter = "";

    public enum Tab { General, AllFeed, Alerts, Commands, Appearance, People, Spelling }
    private string commandFilter = "";

    private readonly FileDialogManager fileDialog = new();
    private string alertTestText = "hey, is anyone around?";
    private int alertTestChannel;
    private Tab? requestedTab;

    /// <summary>Opens the settings window on a specific tab.</summary>
    public void OpenTab(Tab tab)
    {
        requestedTab = tab;
        IsOpen = true;
    }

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

        TabItem(Tab.General, "General", DrawGeneral);
        TabItem(Tab.AllFeed, "ALL feed", DrawAllFeed);
        TabItem(Tab.Alerts, "Alerts", DrawAlerts);
        TabItem(Tab.Commands, "Plugins & commands", DrawCommands);
        TabItem(Tab.Appearance, "Appearance", DrawAppearance);
        TabItem(Tab.People, "People", DrawPeople);
        TabItem(Tab.Spelling, "Spelling", DrawSpelling);
        requestedTab = null;

        ImGui.EndTabBar();
        fileDialog.Draw();
    }

    private void TabItem(Tab tab, string label, Action draw)
    {
        var flags = requestedTab == tab ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        if (ImGui.BeginTabItem(label, flags))
        {
            if (ImGui.BeginChild($"##tab{tab}"))
                draw();
            ImGui.EndChild();
            ImGui.EndTabItem();
        }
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
        changed |= Checkbox("Lock the chat window (no moving or resizing)", c.LockWindow, v => c.LockWindow = v);
        changed |= Checkbox("Keep the chat behind other plugin windows", c.StayBehindOtherWindows, v => c.StayBehindOtherWindows = v);
        changed |= Checkbox("Keep my chat between updates, reloads and restarts", c.KeepChatBetweenSessions, v => c.KeepChatBetweenSessions = v);
        {
            var per = c.PerCharacterSettings;
            if (ImGui.Checkbox("Each character keeps its own settings (pads, alerts, colours, layout…)", ref per))
            {
                c.PerCharacterSettings = per;
                if (per) plugin.StartCharacterProfiles();
                changed = true;
            }
            Help("Your other characters start with a copy of today's settings the first time you log in on them, then each keeps its own.");
        }
        Help("Saves a copy of your chat (per character) in the plugin's own folder, and puts it back when XIVChatHub starts. /cl clears it too.");
        changed |= Checkbox("Use the game's chat log position and size (HUD Layout)", c.FollowHudLayout, v => c.FollowHudLayout = v);
        Help("XIVChatHub sits exactly where the game's chat log is in your HUD Layout, at the same size (including your UI scale). " +
             "Move or resize it in the game's HUD Layout instead.");
        Help("Like the game's own chat: windows and buttons from other plugins (Lifestream, etc.) stay on top, " +
             "even while you're typing here. Untick to bring the chat to the front when you use it.");

        changed |= Checkbox("Game windows (map, inventory…) show on top of the chat", c.GameWindowsOnTop, v => c.GameWindowsOnTop = v);
        Help("The chat leaves a gap wherever one of the game's own windows sits, and clicks there go to the game, " +
             "so the map or inventory works as if it were in front.");
        Help("Also: the lock button in the bottom-left corner of the chat window, or /xivchathub lock.");
        changed |= Checkbox("Hide the game's chat log while XIVChatHub is open", c.HideVanillaChat, v => c.HideVanillaChat = v);
        changed |= Checkbox("Enter, / and Reply type in XIVChatHub instead of the game's chat box", c.EnterOpensChatHub, v => c.EnterOpensChatHub = v);
        Help("Whenever XIVChatHub is open (or the game's chat is hidden): when the game would open its own " +
             "chat box, XIVChatHub takes the typing instead, including a \"/\" you just pressed.");
        changed |= Checkbox("Suggest commands as I type \"/\"", c.CommandAutocomplete, v => c.CommandAutocomplete = v);
        changed |= Checkbox("Make web links clickable (opens your browser)", c.ClickableLinks, v => c.ClickableLinks = v);
        changed |= Checkbox("Leave the message box after sending (like the game)", c.LeaveBoxAfterSending, v => c.LeaveBoxAfterSending = v);
        changed |= Checkbox("Show a word count while writing longer messages", c.ShowWordCount, v => c.ShowWordCount = v);
        changed |= Checkbox("Drag over message text to highlight and copy part of it", c.SelectableText, v => c.SelectableText = v);

        Section("Less noise");
        changed |= Checkbox("Hide gil-seller spam (Shout, Yell, Say, Novice Network, tells from strangers)", c.SpamFilter, v => c.SpamFilter = v);
        changed |= Checkbox("Show repeated lines once, with ×2, ×3…", c.CollapseRepeats, v => c.CollapseRepeats = v);
        ImGui.TextUnformatted("Blocked words (one per line; lines containing them are hidden):");
        {
            var words = string.Join("\n", c.BlockedWords);
            if (ImGui.InputTextMultiline("##blockedwords", ref words, 4000, new System.Numerics.Vector2(360, 70)))
            {
                c.BlockedWords = words.Split('\n').Select(w => w.Trim()).Where(w => w.Length > 0).ToList();
                changed = true;
            }
        }
        ImGui.TextUnformatted("Blocked people (Name or Name@World, one per line; right-click a message → Block to add):");
        {
            var people = string.Join("\n", c.BlockedPeople);
            if (ImGui.InputTextMultiline("##blockedpeople", ref people, 4000, new System.Numerics.Vector2(360, 70)))
            {
                c.BlockedPeople = people.Split('\n').Select(w => w.Trim()).Where(w => w.Length > 0).ToList();
                changed = true;
            }
        }
        if (ImGui.CollapsingHeader($"Recently hidden ({Spam.RecentlyHidden.Count})"))
        {
            lock (Spam.RecentlyHidden)
                foreach (var line in Enumerable.Reverse(Spam.RecentlyHidden))
                    ImGui.TextWrapped(line);
        }
        changed |= Checkbox("Show a \"New\" line where you left off in each chat", c.ShowNewMessagesLine, v => c.ShowNewMessagesLine = v);
        changed |= Checkbox("After 2+ minutes away from the game, sum up the tells and alerts you missed", c.ShowAwaySummary, v => c.ShowAwaySummary = v);
        changed |= Checkbox("Flash the game's taskbar button for tells and alerts while you're in another window", c.FlashWhenTabbedOut, v => c.FlashWhenTabbedOut = v);
        {
            var gap = c.SendGapMs / 1000f;
            ImGui.SetNextItemWidth(260);
            if (ImGui.SliderFloat("Gap between messages##sendgap", ref gap, 0.5f, 3f, "%.1f seconds"))
            {
                c.SendGapMs = (int)(gap * 1000);
                changed = true;
            }
            Help("The game quietly drops chat sent too quickly. XIVChatHub waits this long between messages, " +
                 "so the parts of a long post all arrive. Raise it if a part still goes missing.");
        }
        changed |= Checkbox("Battle lines in ALL follow the Battle log's \"Who\" filter", c.BattleFilterInAll, v => c.BattleFilterInAll = v);
        Help("The Battle button on the rail is the game's battle log: pick whose damage, healing and buffs you see. " +
             "Battle lines only show in ALL if you turn them on in the ALL feed settings.");
        Help("Enter opens the box, Enter sends and closes it, so your keys go back to the game. " +
             "Enter on an empty box always closes it. Long posts keep the box open until every part is sent.");
        changed |= Checkbox("Hovering an item shows the game's own item tooltip", c.GameItemTooltip, v => c.GameItemTooltip = v);
        changed |= Checkbox("/isearch: suggest item names and show where each item is", c.OwnItemSearch, v => c.OwnItemSearch = v);
        Help("Type /isearch and part of a name: matching items pop up (the ones you own first). " +
             "Enter lists everything you own that matches, with where it is. Untick to use the game's own /isearch.");
        changed |= Checkbox("Item names use the game's rarity colours (green, blue, purple…)", c.ItemRarityColors, v => c.ItemRarityColors = v);
        changed |= Checkbox("Keep the game's coloured words inside messages", c.GameTextColors, v => c.GameTextColors = v);
        changed |= Checkbox("Show the game's icons inside messages (role icons, gil…)", c.ShowGameIcons, v => c.ShowGameIcons = v);
        changed |= Checkbox("Party chat: show party slot numbers before names", c.ShowPartyNumbers, v => c.ShowPartyNumbers = v);
        changed |= Checkbox("Put the cross-world mark after names of people from other worlds", c.ShowCrossWorldMarkOnNames, v => c.ShowCrossWorldMarkOnNames = v);
        {
            var nf = (int)c.NameFormat;
            ImGui.SetNextItemWidth(260);
            if (ImGui.Combo("Display names as", ref nf, ["Full name (Wyse Ker'rac)", "Surname shortened (Wyse K.)", "Forename shortened (W. Ker'rac)", "Initials (W. K.)"], 4))
            {
                c.NameFormat = (NameFormat)nf;
                changed = true;
            }
        }

        ImGui.Spacing();
        ImGui.TextUnformatted("Fade the window when nothing's happening:");
        {
            var fm = (int)c.FadeMode;
            ImGui.SetNextItemWidth(260);
            if (ImGui.Combo("##fademode", ref fm, ["Never", "Backgrounds only (text stays)", "The whole window"], 3))
            {
                c.FadeMode = (FadeMode)fm;
                changed = true;
            }
            if (c.FadeMode != FadeMode.Off)
            {
                var secs = c.FadeAfterSeconds;
                ImGui.SetNextItemWidth(260);
                if (ImGui.SliderFloat("After##fadeafter", ref secs, 3f, 120f, "%.0f seconds"))
                {
                    c.FadeAfterSeconds = secs;
                    changed = true;
                }
                var op = c.FadeOpacity * 100f;
                ImGui.SetNextItemWidth(260);
                if (ImGui.SliderFloat("Faded to##fadeop", ref op, 0f, 90f, "%.0f%%"))
                {
                    c.FadeOpacity = op / 100f;
                    changed = true;
                }
            }
            Help("Comes straight back when a message arrives, you hover it, or you start typing.");
        }
        Help("The full in-game tooltip, including anything other plugins add to it (prices, where you keep it…). " +
             "Untick this for XIVChatHub's own small box listing where you keep the item.");
        changed |= Checkbox("In ALL, clicking a name sends them tells from ALL", c.ClickNameTellsInAll, v => c.ClickNameTellsInAll = v);
        Help("So you can whisper someone and still see everything. Untick to open their whisper tab instead. " +
             "You can also type \"/t First Last\" in ALL. /s, /p, /fc… or the Stop button go back to normal.");
        Help("Links are underlined; hover to see the full address before clicking. Shift+click copies it instead.");
        Help("Game commands and commands from your installed plugins, with what each one does.");

        Section("GPose");
        if (Checkbox("Show XIVChatHub in GPose", c.ShowInGpose, v => c.ShowInGpose = v))
        {
            changed = true;
            plugin.ApplyGposeVisibility();
        }
        if (c.ShowInGpose)
        {
            ImGui.TextWrapped("Chats you untick below are greyed out in GPose and their message box is locked " +
                              "(you can still read them). Tells are blocked by default.");
            if (ImGui.BeginTable("##gpose", 3, ImGuiTableFlags.SizingStretchSame))
            {
                var keys = new List<(string Key, string Name)> { (AlertRule.TellChannel, "Tells") };
                keys.AddRange(Channels.All.Where(d => d.Id is not ChannelId.General and not ChannelId.System and not ChannelId.Battle)
                                          .Select(d => (d.Id.ToString(), d.Name)));
                foreach (var (key, name) in keys)
                {
                    ImGui.TableNextColumn();
                    var works = !c.GposeBlocked!.Contains(key);
                    if (ImGui.Checkbox($"{name}##gp{key}", ref works))
                    {
                        if (works) c.GposeBlocked.Remove(key); else c.GposeBlocked.Add(key);
                        changed = true;
                    }
                }
                ImGui.EndTable();
            }
            ImGui.TextDisabled("Ticked = works in GPose.");
        }

        Section("Long messages");
        changed |= Checkbox("Number the parts of long posts (1/3)", c.NumberParts, v => c.NumberParts = v);
        Help("Posts longer than one chat message are split into parts; Enter sends the next part each time.");
        var lines = c.MaxInputLines;
        ImGui.SetNextItemWidth(160);
        if (ImGui.SliderInt("Message box grows up to (lines)", ref lines, 1, 20))
        {
            c.MaxInputLines = lines;
            changed = true;
        }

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

        Section("Notifications");
        ImGui.TextWrapped("Untick a channel to mute it: new messages there won't show an unread badge. " +
                          "(Right-click any channel or whisper button for the same option.)");
        if (ImGui.BeginTable("##mute", 3, ImGuiTableFlags.SizingStretchSame))
        {
            foreach (var def in Channels.All)
            {
                if (def.Id is ChannelId.General or ChannelId.System or ChannelId.Battle)
                    continue;
                ImGui.TableNextColumn();
                var on = !c.IsMuted(def.Id);
                if (ImGui.Checkbox(def.Name, ref on))
                {
                    if (on) c.MutedChannels.Remove(def.Id.ToString());
                    else c.MutedChannels.Add(def.Id.ToString());
                    changed = true;
                }
            }
            ImGui.EndTable();
        }
        if (c.MutedWhispers.Count > 0)
        {
            ImGui.TextUnformatted("Muted whispers (click to unmute):");
            foreach (var key in c.MutedWhispers.ToArray())
            {
                if (ImGui.SmallButton($"{key}##mw"))
                {
                    c.MutedWhispers.Remove(key);
                    changed = true;
                }
                ImGui.SameLine();
            }
            ImGui.NewLine();
        }

        Section("Messages");
        changed |= Checkbox("Show timestamps", c.ShowTimestamps, v => c.ShowTimestamps = v);
        changed |= Checkbox("24-hour clock", c.Use24HourClock, v => c.Use24HourClock = v);
        changed |= Checkbox("Show a line between days (Today, Yesterday…)", c.ShowDaySeparators, v => c.ShowDaySeparators = v);
        changed |= Checkbox("Server time (like the game's \"/chatlog time server\")", c.ServerTimeStamps, v => c.ServerTimeStamps = v);
        changed |= Checkbox("Group messages from the same person", c.GroupMessages, v => c.GroupMessages = v);
        ImGui.TextDisabled("Choose what appears in the ALL feed on the \"ALL feed\" tab.");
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
    // ALL feed
    // =====================================================================================

    private void DrawAllFeed()
    {
        var c = C;
        var hidden = c.HiddenInAll!;
        var changed = false;

        ImGui.TextWrapped("Choose which kinds of lines appear in the ALL feed. Channels on the rail (Party, FC…) " +
                          "always show their own messages; this only affects ALL. Tip: right-click any line in " +
                          "ALL → Hide this type.");
        changed |= Checkbox("Show an example under each option", c.ShowFilterExamples, v => c.ShowFilterExamples = v);

        // Real recent lines, so you can see exactly what each switch controls.
        Dictionary<int, ChatEntry> seen;
        lock (plugin.Store.Lock)
            seen = new Dictionary<int, ChatEntry>(plugin.Store.LastSeen);

        foreach (var cat in ChatKinds.Categories)
        {
            var kinds = ChatKinds.All.Where(k => k.Category == cat).ToArray();
            var shown = kinds.Count(k => !hidden.Contains(k.Key));

            ImGui.Spacing();
            if (!ImGui.CollapsingHeader($"{cat}  ({shown}/{kinds.Length} shown)###cat{cat}",
                    cat == ChatKinds.CatChat ? ImGuiTreeNodeFlags.None : ImGuiTreeNodeFlags.DefaultOpen))
                continue;

            ImGui.PushID(cat);
            if (ImGui.SmallButton("Show all"))
            {
                foreach (var k in kinds) hidden.Remove(k.Key);
                changed = true;
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Hide all"))
            {
                foreach (var k in kinds) hidden.Add(k.Key);
                changed = true;
            }

            foreach (var k in kinds)
            {
                var on = !hidden.Contains(k.Key);
                if (ImGui.Checkbox(k.Name, ref on))
                {
                    if (on) hidden.Remove(k.Key);
                    else hidden.Add(k.Key);
                    changed = true;
                }

                if (c.ShowFilterExamples)
                {
                    ImGui.Indent(28);
                    ImGui.PushTextWrapPos(0);
                    ImGui.TextColored(c.Theme.MutedText, $"e.g. {k.Example}");
                    var latest = k.Ids.Select(id => seen.GetValueOrDefault(id)).Where(e => e != null)
                                      .OrderByDescending(e => e!.Time).FirstOrDefault();
                    if (latest != null)
                        ImGui.TextColored(c.Theme.ColorFor(latest.Type), $"latest: {Describe(latest)}");
                    ImGui.PopTextWrapPos();
                    ImGui.Unindent(28);
                }
            }
            ImGui.PopID();
        }

        // Types the game used this session that aren't in the list.
        var unknown = seen.Keys.Where(id => ChatKinds.ForType(id) == null).OrderBy(id => id).ToArray();
        if (unknown.Length > 0 && ImGui.CollapsingHeader($"Other types seen this session ({unknown.Length})"))
        {
            foreach (var id in unknown)
            {
                var on = !c.HiddenUnknownTypesInAll.Contains(id);
                if (ImGui.Checkbox($"Type #{id}##u{id}", ref on))
                {
                    if (on) c.HiddenUnknownTypesInAll.Remove(id);
                    else c.HiddenUnknownTypesInAll.Add(id);
                    changed = true;
                }
                ImGui.SameLine();
                ImGui.TextColored(c.Theme.MutedText, Describe(seen[id]));
            }
        }

        Section("Hide lines that contain…");
        ImGui.TextWrapped("For one specific message inside a broad type. For example, job changes " +
                          "(\"You change to paladin.\") are ordinary System messages; hide just those with " +
                          "\"You change to\". Not case-sensitive.");
        ImGui.SetNextItemWidth(260);
        var add = ImGui.InputTextWithHint("##linefilter", "text to hide", ref newLineFilter, 100, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        add |= ImGui.Button("Add##linefilter");
        if (add && newLineFilter.Trim().Length > 0)
        {
            c.HideLinesContaining.Add(newLineFilter.Trim());
            newLineFilter = "";
            changed = true;
        }

        ImGui.TextDisabled("Quick add:");
        foreach (var (label, text) in new[] { ("Job changes", "You change to"), ("Gear set swaps", "gear set equipped") })
        {
            if (c.HideLinesContaining.Contains(text, StringComparer.OrdinalIgnoreCase))
                continue;
            ImGui.SameLine();
            if (ImGui.SmallButton(label))
            {
                c.HideLinesContaining.Add(text);
                changed = true;
            }
        }

        string? remove = null;
        foreach (var f in c.HideLinesContaining)
        {
            if (ImGui.SmallButton($"x##lf{f}"))
                remove = f;
            ImGui.SameLine();
            ImGui.TextUnformatted($"\"{f}\"");
        }
        if (remove != null)
        {
            c.HideLinesContaining.Remove(remove);
            changed = true;
        }

        if (changed)
            c.Save();
    }

    private static string Describe(ChatEntry e)
    {
        var text = string.IsNullOrEmpty(e.Sender) ? e.Text : $"{e.Sender}: {e.Text}";
        return text.Length > 140 ? text[..140] + "…" : text;
    }

    // =====================================================================================
    // Alerts
    // =====================================================================================

    private void DrawAlerts()
    {
        var c = C;
        var changed = false;

        ImGui.TextWrapped("Alerts highlight a message and play a sound when someone says a word you care about, " +
                          "like your name. Matching lines get a coloured bar and tint, the words light up, and " +
                          "the channel button shows an @ badge (even if the channel is muted).");

        // ---- My name
        Section("My name");
        var na = c.NameAlert;
        changed |= Checkbox("Alert me when someone says my name", na.Enabled, v => na.Enabled = v);
        if (na.Enabled)
        {
            var me = Plugin.PlayerState.CharacterName;
            ImGui.TextDisabled(string.IsNullOrEmpty(me) ? "(log in to see your character's name)" : $"Character: {me}");
            changed |= Checkbox("First name", na.FirstName, v => na.FirstName = v);
            ImGui.SameLine();
            changed |= Checkbox("Last name", na.LastName, v => na.LastName = v);
            ImGui.SameLine();
            changed |= Checkbox("Full name", na.FullName, v => na.FullName = v);
            ImGui.TextDisabled("Hyphenated names, like retainers (Wyse-BTN), don't count.");

            var nick = na.Nicknames;
            ImGui.SetNextItemWidth(300);
            if (ImGui.InputTextWithHint("Nicknames##nick", "comma-separated, e.g. Wy, Wysey", ref nick, 200))
                na.Nicknames = nick;
            changed |= ImGui.IsItemDeactivatedAfterEdit();

            ImGui.PushID("namerule");
            changed |= RuleOptions(na.Rule);
            ImGui.PopID();
        }

        // ---- Custom alerts
        Section($"Your alerts ({c.Alerts.Count})");
        if (ImGui.Button("+ Add alert"))
        {
            c.Alerts.Add(new AlertRule { Name = $"Alert {c.Alerts.Count + 1}" });
            changed = true;
        }
        ImGui.SameLine();
        ImGui.TextDisabled("e.g. your FC's name, \"maps\", \"LF healer\", a friend's name");

        AlertRule? delete = null;
        for (var i = 0; i < c.Alerts.Count; i++)
        {
            var rule = c.Alerts[i];
            ImGui.PushID($"rule{i}");

            var en = rule.Enabled;
            if (ImGui.Checkbox("##en", ref en)) { rule.Enabled = en; changed = true; }
            ImGui.SameLine();
            var label = string.IsNullOrWhiteSpace(rule.Pattern) ? rule.Name : $"{rule.Name}  —  {rule.Pattern}";
            ImGui.PushStyleColor(ImGuiCol.Text, rule.Enabled ? rule.Color : C.Theme.MutedText);
            var open = ImGui.CollapsingHeader($"{label}###hdr");
            ImGui.PopStyleColor();

            if (open)
            {
                ImGui.Indent(12);
                var name = rule.Name;
                ImGui.SetNextItemWidth(220);
                if (ImGui.InputText("Name", ref name, 60)) rule.Name = name;
                changed |= ImGui.IsItemDeactivatedAfterEdit();

                var pattern = rule.Pattern;
                ImGui.SetNextItemWidth(320);
                if (ImGui.InputTextWithHint("Words", rule.IsRegex ? "regular expression" : "word, another word, a phrase",
                        ref pattern, 500))
                    rule.Pattern = pattern;
                changed |= ImGui.IsItemDeactivatedAfterEdit();

                changed |= Checkbox("Whole words only", rule.WholeWord, v => rule.WholeWord = v);
                Help("\"map\" won't match \"maps\" or \"mapping\".");
                ImGui.SameLine();
                changed |= Checkbox("Match case", rule.CaseSensitive, v => rule.CaseSensitive = v);
                ImGui.SameLine();
                changed |= Checkbox("Regex", rule.IsRegex, v => rule.IsRegex = v);
                Help("Advanced: treat Words as a .NET regular expression.");

                if (plugin.Alerts.Errors.TryGetValue(rule, out var err))
                    ImGui.TextColored(C.Theme.SpellError, $"Pattern error: {err}");

                changed |= RuleOptions(rule);

                ImGui.Spacing();
                if (ImGui.SmallButton("Delete this alert"))
                    delete = rule;
                ImGui.Unindent(12);
            }
            ImGui.PopID();
        }
        if (delete != null)
        {
            c.Alerts.Remove(delete);
            changed = true;
        }

        // ---- Test box
        Section("Try it");
        var channelNames = Channels.All.Where(d => d.Id != ChannelId.General).Select(d => d.Name).Append("Tell").ToArray();
        ImGui.SetNextItemWidth(160);
        ImGui.Combo("##testch", ref alertTestChannel, channelNames, channelNames.Length);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##test", "type a message to test", ref alertTestText, 300);

        var chKey = alertTestChannel < channelNames.Length - 1
            ? Channels.All.Where(d => d.Id != ChannelId.General).ElementAt(alertTestChannel).Id.ToString()
            : AlertRule.TellChannel;
        plugin.Alerts.CharacterName = Plugin.PlayerState.CharacterName;
        var result = plugin.Alerts.Check(alertTestText, chKey, false);
        if (result.Rule is { } hit)
        {
            ImGui.TextColored(hit.Color, $"\"{hit.Name}\" would fire. Matched: " +
                string.Join(", ", result.Hits.Select(h => $"\"{alertTestText.Substring(h.Start, h.Length)}\"")));
            ImGui.SameLine();
            if (ImGui.SmallButton("Play its sound"))
                AlertSound.Play(hit, force: true);
        }
        else
        {
            ImGui.TextDisabled("No alert would fire for this.");
        }

        if (changed)
        {
            c.Save();
            plugin.Alerts.Invalidate();
        }
    }

    /// <summary>Channel, colour, highlight and sound options shared by every alert.</summary>
    private bool RuleOptions(AlertRule rule)
    {
        var changed = false;

        // Channels
        var all = rule.Channels.Count == 0;
        if (ImGui.RadioButton("All channels", all) && !all) { rule.Channels.Clear(); changed = true; }
        ImGui.SameLine();
        if (ImGui.RadioButton("Only these channels", !all) && all)
        {
            rule.Channels.UnionWith(["Say", "Party", "FreeCompany", AlertRule.TellChannel]);
            changed = true;
        }
        if (!all && ImGui.BeginTable("##ch", 4, ImGuiTableFlags.SizingStretchSame))
        {
            var keys = Channels.All.Where(d => d.Id != ChannelId.General)
                .Select(d => (Key: d.Id.ToString(), d.Name)).Prepend((AlertRule.TellChannel, "Tells"));
            foreach (var (key, name) in keys)
            {
                ImGui.TableNextColumn();
                var on = rule.Channels.Contains(key);
                if (ImGui.Checkbox($"{name}##{key}", ref on))
                {
                    if (on) rule.Channels.Add(key); else rule.Channels.Remove(key);
                    changed = true;
                }
            }
            ImGui.EndTable();
        }
        changed |= Checkbox("Ignore my own messages", rule.IgnoreMyOwnMessages, v => rule.IgnoreMyOwnMessages = v);

        // Exceptions: phrases that contain the word but shouldn't alert ("Blood Rose").
        var ignore = string.Join(", ", rule.IgnorePhrases);
        ImGui.SetNextItemWidth(320);
        if (ImGui.InputTextWithHint("Ignore when part of", "e.g. Blood Rose, Rose Garden", ref ignore, 500))
            rule.IgnorePhrases = ignore.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        changed |= ImGui.IsItemDeactivatedAfterEdit();
        Help("If the word is inside one of these phrases, it doesn't alert. Tip: right-click a highlighted message → Don't alert for…");

        // Look
        var col = rule.Color;
        if (ImGui.ColorEdit4("Highlight colour", ref col, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoAlpha))
            rule.Color = col;
        changed |= ImGui.IsItemDeactivatedAfterEdit();
        ImGui.SameLine();
        var style = (int)rule.Highlight;
        ImGui.SetNextItemWidth(220);
        if (ImGui.Combo("##style", ref style, ["Highlight message + words", "Highlight words only", "Highlight message only"], 3))
        {
            rule.Highlight = (HighlightStyle)style;
            changed = true;
        }

        changed |= Checkbox("Outline the words", rule.Outline, v => rule.Outline = v);
        Help("Gives the matched words an outline so they pop (not used with \"Highlight message only\").");
        if (rule.Outline)
        {
            ImGui.SameLine();
            var oc = rule.OutlineColor;
            if (ImGui.ColorEdit4("Outline colour##alertoutline", ref oc, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoAlpha))
                rule.OutlineColor = oc;
            changed |= ImGui.IsItemDeactivatedAfterEdit();
        }

        // Sound
        var kind = (int)rule.Sound;
        ImGui.SetNextItemWidth(150);
        if (ImGui.Combo("Sound", ref kind, ["No sound", "Game sound", "Sound file…"], 3))
        {
            rule.Sound = (AlertSoundKind)kind;
            changed = true;
        }
        if (rule.Sound == AlertSoundKind.Game)
        {
            ImGui.SameLine();
            var se = rule.GameSound;
            ImGui.SetNextItemWidth(140);
            if (ImGui.SliderInt("##se", ref se, 1, 16, "<se.%d>"))
            {
                rule.GameSound = se;
                AlertSound.PlayGame(se); // preview while choosing
            }
            changed |= ImGui.IsItemDeactivatedAfterEdit();
        }
        else if (rule.Sound == AlertSoundKind.File)
        {
            var path = rule.SoundFile;
            ImGui.SetNextItemWidth(320);
            if (ImGui.InputTextWithHint("##file", @"C:\Sounds\ping.wav  (.wav or .mp3)", ref path, 400))
                rule.SoundFile = path;
            changed |= ImGui.IsItemDeactivatedAfterEdit();
            ImGui.SameLine();
            if (ImGui.Button("Browse…"))
            {
                fileDialog.OpenFileDialog("Choose an alert sound", "Sound files{.wav,.mp3}", (ok, chosen) =>
                {
                    if (!ok) return;
                    rule.SoundFile = chosen;
                    C.Save();
                });
            }
            if (rule.SoundFile.Length > 0 && !File.Exists(rule.SoundFile))
                ImGui.TextColored(C.Theme.SpellError, "File not found.");

            var vol = rule.Volume;
            ImGui.SetNextItemWidth(200);
            if (ImGui.SliderInt("Volume", ref vol, 0, 100, "%d%%"))
                rule.Volume = vol;
            changed |= ImGui.IsItemDeactivatedAfterEdit();
        }
        if (rule.Sound != AlertSoundKind.None)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Test sound"))
                AlertSound.Play(rule, force: true);
        }

        changed |= Checkbox("Pop-up notification too", rule.Popup, v => rule.Popup = v);
        ImGui.SameLine();
        changed |= Checkbox("@ badge on the channel", rule.CountAsMention, v => rule.CountAsMention = v);

        return changed;
    }

    private static void Help(string text)
    {
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(text);
    }

    // =====================================================================================
    // Commands
    // =====================================================================================

    private void DrawCommands()
    {
        var c = C;
        var cat = plugin.Commands;
        if (Checkbox("Suggest commands as I type \"/\"", c.CommandAutocomplete, v => c.CommandAutocomplete = v))
            c.Save();
        ImGui.TextWrapped("Type / in XIVChatHub's message box to see suggestions. Tab / Shift+Tab (or Up/Down) " +
                          "move through them, Enter uses the highlighted one, Esc hides the list.");

        var plugins = cat.ByPlugin.ToList();
        Section("Found");
        ImGui.TextUnformatted($"{cat.PluginCount} plugin commands from {plugins.Count} plugins, {cat.EmoteCount} unlocked emotes " +
                              $"({cat.LockedEmoteCount} locked ones hidden), and {cat.GameCount} other game commands.");
        ImGui.SameLine();
        if (ImGui.SmallButton("Refresh"))
            cat.Rebuild();
        if (cat.LastError != null)
            ImGui.TextColored(c.Theme.SpellError, cat.LastError);

        ImGui.SetNextItemWidth(260);
        ImGui.InputTextWithHint("##cmdfilter", "Filter (command, plugin or description)", ref commandFilter, 60);

        bool Matches(CommandSuggestion s) =>
            commandFilter.Length == 0 ||
            s.Command.Contains(commandFilter, StringComparison.OrdinalIgnoreCase) ||
            (s.Source?.Contains(commandFilter, StringComparison.OrdinalIgnoreCase) ?? false) ||
            s.Description.Contains(commandFilter, StringComparison.OrdinalIgnoreCase) ||
            s.Aliases.Any(a => a.Contains(commandFilter, StringComparison.OrdinalIgnoreCase));

        Section("Chat channels");
        foreach (var s in cat.All.Where(x => x.Kind == CommandKind.Chat && Matches(x)))
            CommandRow(s);

        Section($"Emotes you've unlocked ({cat.EmoteCount})");
        if (ImGui.TreeNodeEx("Emotes###emotes", commandFilter.Length > 0 ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None))
        {
            foreach (var s in cat.All.Where(x => x.Kind == CommandKind.Emote && Matches(x)).OrderBy(x => x.Command, StringComparer.OrdinalIgnoreCase))
                CommandRow(s);
            ImGui.TreePop();
        }
        if (cat.EmoteCount == 0)
            ImGui.TextDisabled("(log in to a character to see your emotes)");

        Section($"Your plugins ({cat.Plugins.Count(p => p.Loaded)} running, {cat.Plugins.Count} installed)");
        ImGui.TextDisabled("What each plugin does, its commands, and buttons to open it.");
        foreach (var p in cat.Plugins)
        {
            var nameHit = commandFilter.Length == 0 ||
                          p.Name.Contains(commandFilter, StringComparison.OrdinalIgnoreCase) ||
                          p.Summary.Contains(commandFilter, StringComparison.OrdinalIgnoreCase);
            var cmds = nameHit ? p.Commands : p.Commands.Where(Matches).ToList();
            if (!nameHit && cmds.Count == 0)
                continue;

            ImGui.PushID($"plugin{p.InternalName}");
            if (!p.Loaded)
                ImGui.PushStyleColor(ImGuiCol.Text, C.Theme.MutedText);
            var label = p.Commands.Count > 0 ? $"{p.Name}  ({p.Commands.Count} command{(p.Commands.Count == 1 ? "" : "s")})" : p.Name;
            if (!p.Loaded) label += "  — not running";
            var open = ImGui.TreeNodeEx($"{label}###node",
                commandFilter.Length > 0 ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None);
            if (!p.Loaded)
                ImGui.PopStyleColor();

            // One-line summary next to the name, and quick buttons.
            if (p.Summary.Length > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(C.Theme.MutedText, p.Summary.Length > 70 ? p.Summary[..70] + "…" : p.Summary);
            }

            if (open)
            {
                ImGui.Indent(8);
                if (p.Summary.Length > 0)
                {
                    ImGui.PushTextWrapPos(0);
                    ImGui.TextUnformatted(p.Summary);
                    ImGui.PopTextWrapPos();
                }
                var meta = string.Join("  ·  ", new[] { p.Author.Length > 0 ? $"by {p.Author}" : "", p.Version.Length > 0 ? $"v{p.Version}" : "" }
                                                  .Where(x => x.Length > 0));
                if (meta.Length > 0)
                    ImGui.TextDisabled(meta);

                if (p.Loaded && p.Handle != null)
                {
                    if (p.HasMainUi && ImGui.SmallButton("Open"))
                        Try(() => p.Handle.OpenMainUi());
                    if (p.HasMainUi && p.HasConfigUi) ImGui.SameLine();
                    if (p.HasConfigUi && ImGui.SmallButton("Settings"))
                        Try(() => p.Handle.OpenConfigUi());
                }

                if (cmds.Count == 0)
                    ImGui.TextDisabled(p.Loaded ? "No slash commands." : "Enable it in /xlplugins to use its commands.");
                foreach (var s in cmds)
                    CommandRow(s);
                ImGui.Unindent(8);
                ImGui.TreePop();
            }
            ImGui.PopID();
        }

        Section("Game commands");
        if (ImGui.TreeNodeEx($"Game ({cat.GameCount})###game", commandFilter.Length > 0 ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None))
        {
            foreach (var s in cat.All.Where(x => x.Kind == CommandKind.Game && Matches(x)).OrderBy(x => x.Command, StringComparer.OrdinalIgnoreCase))
                CommandRow(s);
            ImGui.TreePop();
        }
    }

    private static void Try(Action a)
    {
        try { a(); }
        catch (Exception ex) { Plugin.Log.Warning(ex, "Couldn't open plugin window"); }
    }

    private void CommandRow(CommandSuggestion s)
    {
        ImGui.TextColored(C.Theme.HeaderText, s.Command);
        if (s.Aliases.Length > 0)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(string.Join("  ", s.Aliases));
        }
        if (s.Hidden)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("(hidden from help)");
        }
        if (!string.IsNullOrEmpty(s.Description))
        {
            ImGui.Indent(16);
            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(C.Theme.MutedText, s.Description);
            ImGui.PopTextWrapPos();
            ImGui.Unindent(16);
        }
    }

    // =====================================================================================
    // Appearance
    // =====================================================================================

    private string themeCode = "", themeCodeMessage = "";

    private void DrawAppearance()
    {
        var t = C.Theme;

        Section("Font");
        {
            var fc = (int)C.ChatFont;
            ImGui.SetNextItemWidth(320);
            if (ImGui.Combo("##chatfont", ref fc, ["Normal (Dalamud's font)", "Atkinson Hyperlegible (made for easy reading)", "OpenDyslexic (weighted letters)"], 3))
            {
                C.ChatFont = (ChatFontChoice)fc;
                C.Save();
            }
            ImGui.TextDisabled("Only the Latin alphabet in the easier-to-read fonts; other scripts show in the normal font's place as boxes.");
        }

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
        ImGui.TextDisabled("Applies to messages and the message box.");

        var hs = HeaderFont.Resolve(C.HeaderSizePx, TextFont.Resolve(C.TextSizePx));
        ImGui.SetNextItemWidth(220);
        if (ImGui.SliderFloat("##headersize", ref hs, 12f, 48f, "Header: %.0f px (bold)"))
            C.HeaderSizePx = MathF.Round(hs);
        if (ImGui.IsItemDeactivatedAfterEdit())
            C.Save();
        ImGui.SameLine();
        if (ImGui.Button("Auto##header")) { C.HeaderSizePx = 0; C.Save(); }
        ImGui.TextDisabled("The channel name at the top of the chat. Auto keeps it a bit bigger than your text.");

        Section("Text style");
        {
            var t0 = C.Theme;
            var styleChanged = false;
            if (ImGui.Button("White text, black outline"))
            {
                t0.UseSingleTextColor = true;
                t0.SingleTextColor = new Vector4(1, 1, 1, 1);
                t0.OutlineText = true;
                t0.OutlineColor = new Vector4(0, 0, 0, 1);
                t0.OutlineThickness = 1f;
                styleChanged = true;
            }
            Help("Readable on any background. Turns on the outline and one colour for all text.");
            ImGui.SameLine();
            if (ImGui.Button("Outline only (keep colours)"))
            {
                t0.UseSingleTextColor = false;
                t0.OutlineText = true;
                t0.OutlineColor = new Vector4(0, 0, 0, 1);
                styleChanged = true;
            }
            ImGui.SameLine();
            if (ImGui.Button("Plain"))
            {
                t0.UseSingleTextColor = false;
                t0.OutlineText = false;
                styleChanged = true;
            }

            styleChanged |= Checkbox("Outline text", t0.OutlineText, v => t0.OutlineText = v);
            if (t0.OutlineText)
            {
                ImGui.SameLine();
                styleChanged |= Color("##outlinecol", t0.OutlineColor, v => t0.OutlineColor = v);
                ImGui.SameLine();
                var th = t0.OutlineThickness;
                ImGui.SetNextItemWidth(140);
                if (ImGui.SliderFloat("Thickness", ref th, 0.5f, 3f, "%.1f px"))
                    t0.OutlineThickness = th;
                styleChanged |= ImGui.IsItemDeactivatedAfterEdit();
            }

            styleChanged |= Checkbox("One colour for all chat text", t0.UseSingleTextColor, v => t0.UseSingleTextColor = v);
            Help("Names, messages, timestamps and tags all use this colour. People you've given a colour " +
                 "(Settings → People) and alert highlights keep theirs. Leave it off to keep channel colours too.");
            if (t0.UseSingleTextColor)
            {
                ImGui.SameLine();
                styleChanged |= Color("##singlecol", t0.SingleTextColor, v => t0.SingleTextColor = v);
            }
            ImGui.TextDisabled("The outline applies to chat, the channel bar, the controls and the command list. " +
                               "The text you're typing isn't outlined (ImGui draws that box itself).");
            if (styleChanged)
                C.Save();
        }

        Section("Channel bar");
        var rail = Math.Clamp(C.RailWidth, ChatWindow.RailMin, ChatWindow.RailMax);
        ImGui.SetNextItemWidth(220);
        if (ImGui.SliderFloat("##railwidth", ref rail, ChatWindow.RailMin, ChatWindow.RailMax, "%.0f px wide"))
            C.RailWidth = MathF.Round(rail);
        if (ImGui.IsItemDeactivatedAfterEdit())
            C.Save();
        ImGui.SameLine();
        if (ImGui.Button("Narrow (icons)")) { C.RailWidth = ChatWindow.RailCompact; C.Save(); }
        ImGui.SameLine();
        if (ImGui.Button("Wide (names)")) { C.RailWidth = ChatWindow.RailWide; C.Save(); }
        ImGui.TextDisabled("Or drag the bar's right edge (double-click it to switch). 110 px and wider shows names.");

        var mode = (int)C.WhisperLabel;
        ImGui.SetNextItemWidth(220);
        if (ImGui.Combo("Whisper buttons show", ref mode, ["Initials (WK)", "First name", "Full name", "Nickname (or first name)"], 4))
        {
            C.WhisperLabel = (WhisperLabelMode)mode;
            C.Save();
        }
        ImGui.TextDisabled("Set someone's nickname by right-clicking their whisper button → Nickname.");

        Section("Theme");
        ImGui.SetNextItemWidth(240);
        var names = Theme.Presets.Select(p => p.Name).ToArray();
        ImGui.Combo("##preset", ref presetIndex, names, names.Length);
        ImGui.SameLine();
        if (ImGui.Button("Apply preset"))
        {
            // Keep your text style (outline / single colour) when switching colour presets.
            var old = C.Theme;
            var fresh = Theme.Presets[presetIndex].Make();
            fresh.OutlineText = old.OutlineText;
            fresh.OutlineColor = old.OutlineColor;
            fresh.OutlineThickness = old.OutlineThickness;
            fresh.UseSingleTextColor = old.UseSingleTextColor;
            fresh.SingleTextColor = old.SingleTextColor;
            C.Theme = fresh;
            C.Save();
            t = C.Theme;
        }
        ImGui.TextDisabled("Applying a preset replaces all the colours below (your text style is kept).");

        // Share a theme as a short code.
        if (ImGui.Button("Copy my theme as a code"))
        {
            var json = Newtonsoft.Json.JsonConvert.SerializeObject(C.Theme);
            ImGui.SetClipboardText("XCH1:" + Convert.ToBase64String(System.IO.Compression.ZLibStreamHelper.Compress(json)));
            themeCodeMessage = "Copied. Paste it to a friend; they paste it here and press Use.";
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(220);
        ImGui.InputTextWithHint("##themecode", "Paste a theme code", ref themeCode, 20000);
        ImGui.SameLine();
        if (ImGui.Button("Use##themecode"))
        {
            try
            {
                var code = themeCode.Trim();
                if (!code.StartsWith("XCH1:")) throw new FormatException();
                var json = System.IO.Compression.ZLibStreamHelper.Decompress(Convert.FromBase64String(code[5..]));
                var theme = Newtonsoft.Json.JsonConvert.DeserializeObject<Theme>(json) ?? throw new FormatException();
                C.Theme = theme;
                C.Save();
                t = C.Theme;
                themeCode = "";
                themeCodeMessage = "Theme applied.";
            }
            catch
            {
                themeCodeMessage = "That isn't a XIVChatHub theme code.";
            }
        }
        if (themeCodeMessage.Length > 0)
            ImGui.TextColored(C.Theme.MutedText, themeCodeMessage);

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
        if (Checkbox("Typing text uses the colour of the channel it's going to", C.ColorInputByChannel, v => C.ColorInputByChannel = v))
            C.Save();
        changed |= Color(C.ColorInputByChannel ? "Typing text (commands, and when the channel is unknown)" : "Typing text",
            t.InputText, v => t.InputText = v);
        changed |= Checkbox("In ALL, message text is its channel's colour (Party blue, FC teal…)", t.AllTextByChannel, v => t.AllTextByChannel = v);
        Help("Makes the mixed ALL feed easy to scan. Wins over \"one colour for all text\"; people's own text colours still win over it. The outline still applies.");
        changed |= Checkbox("Colour message text with its channel colour (in every chat)", t.ColorMessageTextByChannel, v => t.ColorMessageTextByChannel = v);

        Section("Channel rail");
        changed |= Color("Idle button", t.ButtonIdle, v => t.ButtonIdle = v);
        {
            var style = (int)t.SelectedStyle;
            ImGui.SetNextItemWidth(240);
            if (ImGui.Combo("Selected button style", ref style,
                    ["Filled with the channel's colour", "Soft tint + outline in the channel's colour", "My own colours (below)"], 3))
            {
                t.SelectedStyle = (ButtonStyle)style;
                changed = true;
            }
        }
        if (t.SelectedStyle == ButtonStyle.Custom)
        {
            changed |= Color("Selected button", t.ButtonSelected, v => t.ButtonSelected = v);
            changed |= Color("Selected button text", t.ButtonSelectedText, v => t.ButtonSelectedText = v);
        }
        if (t.SelectedStyle != ButtonStyle.ChannelColor)
            changed |= Color("Hovered button", t.ButtonHover, v => t.ButtonHover = v);
        changed |= Checkbox("Button names use their channel's colour", t.ButtonTextByChannel, v => t.ButtonTextByChannel = v);
        if (!t.ButtonTextByChannel)
            changed |= Color("Button names", t.ButtonText, v => t.ButtonText = v);
        {
            var r = t.ButtonRounding;
            ImGui.SetNextItemWidth(240);
            if (ImGui.SliderFloat("Button roundness (wide rail)", ref r, 0f, 16f, "%.0f px"))
            {
                t.ButtonRounding = r;
                changed = true;
            }
        }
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
        changed |= Color("Auto-translate phrases", t.AutoTranslateColor, v => t.AutoTranslateColor = v);
        changed |= Color("Web links", t.LinkColor, v => t.LinkColor = v);
        changed |= Checkbox("Roleplay colours: \"speech\", *actions*, ((OOC))", C.RoleplayColors, v => C.RoleplayColors = v);
        if (C.RoleplayColors)
        {
            changed |= Color("\"Speech\"", t.RpQuoteColor, v => t.RpQuoteColor = v);
            changed |= Color("*Actions*", t.RpActionColor, v => t.RpActionColor = v);
            changed |= Color("((Out of character))", t.RpOocColor, v => t.RpOocColor = v);
        }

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
                          "channel (Say, Party, FC…) and in tells, and optionally their message text and whisper button. " +
                          "You can give yourself a colour too. " +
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

        if (!ImGui.BeginTable("##people", 8, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingFixedFit))
            return;

        ImGui.TableSetupColumn("Colour");
        ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("World");
        ImGui.TableSetupColumn("Outline");
        ImGui.TableSetupColumn("Tell text");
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
            var ol = p.Outline;
            if (ImGui.Checkbox("##o", ref ol)) { p.Outline = ol; changed = true; }
            if (p.Outline)
            {
                ImGui.SameLine();
                var oc = p.OutlineColor;
                if (ImGui.ColorEdit4("##oc", ref oc, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoAlpha))
                    p.OutlineColor = oc;
                changed |= ImGui.IsItemDeactivatedAfterEdit();
            }

            ImGui.TableNextColumn();
            var tl = p.ColorTellText;
            if (ImGui.Checkbox("##t", ref tl)) { p.ColorTellText = tl; changed = true; }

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
