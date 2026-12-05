using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace XIVChatHub;

public sealed unsafe class ChatWindow : Window
{
    private const float RailWidth = 72f;
    private const float ButtonSize = 48f;
    private const float ShakeDurationMs = 700f;
    private const long ReShakeIntervalMs = 5000;

    private readonly Plugin plugin;
    private Configuration Config => plugin.Config;
    private Theme T => plugin.Config.Theme;
    private ChatStore Store => plugin.Store;

    private string input = string.Empty;
    private string newWhisperTarget = string.Empty;
    private bool refocusInput;
    private bool scrollToBottom = true;
    private ViewKey lastView = ViewKey.Of(ChannelId.General);

    private ChatEntry? contextEntry;
    private bool openContextMenu;

    // Text-box callback state.
    private readonly ImGui.ImGuiInputTextCallbackPtrDelegate inputCallback;
    private bool pendingCursorEnd;

    // Slash-command autocomplete.
    private List<CommandSuggestion> suggestions = [];
    private string suggestionQuery = "";
    private int suggestionIndex;
    private bool suggestionsHovered;
    private string? dismissedQuery;

    // Spell check: the word that was right-clicked and its suggestions.
    private SpellToken? spellTarget;
    private List<string> spellSuggestions = [];
    private bool openSpellMenu;

    public ChatWindow(Plugin plugin) : base("XIVChatHub###XIVChatHubMain")
    {
        this.plugin = plugin;
        Flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        Size = new Vector2(720, 420);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(360, 220), MaximumSize = new Vector2(4000, 4000) };
        // Escape shouldn't close a chat window you're typing in.
        RespectCloseHotkey = false;
        inputCallback = OnInputCallback;
    }

    /// <summary>Called when the game tried to open its own chat box: type here instead.</summary>
    public void TakeOverInput(string typed)
    {
        IsOpen = true;
        if (!string.IsNullOrEmpty(typed))
            input += typed;
        refocusInput = true;
        BringToFront();
    }

    public void OpenWhisper(string key)
    {
        var t = Store.GetOrCreateThread(key);
        Store.Select(ViewKey.OfWhisper(t.Key));
        IsOpen = true;
        refocusInput = true;
    }

    public override void PreDraw()
    {
        var unread = Store.TotalUnreadWhispers();
        WindowName = unread > 0 ? $"XIVChatHub  ({unread} unread whisper{(unread == 1 ? "" : "s")})###XIVChatHubMain" : "XIVChatHub###XIVChatHubMain";

        plugin.ChatFont.Ensure(Config.TextSizePx);

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, T.MainBackground);
    }

    public override void PostDraw()
    {
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();
    }

    public override void Draw()
    {
        lock (Store.Lock)
        {
            // Whatever is on screen counts as read.
            Store.MarkRead(Store.Selected);
            if (Store.Selected != lastView)
            {
                lastView = Store.Selected;
                scrollToBottom = true;
                refocusInput = true;
            }

            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, 8));
            DrawRail();
            ImGui.PopStyleVar();

            ImGui.SameLine(0, 0);
            using (plugin.ChatFont.Push())
                DrawMain();
        }
    }

    // =====================================================================================
    // Left rail
    // =====================================================================================

    private void DrawRail()
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, T.RailBackground);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(0, 10));
        if (ImGui.BeginChild("##rail", new Vector2(RailWidth, 0), false,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            foreach (var def in Channels.All)
            {
                if (!ShouldShowChannel(def.Id))
                    continue;

                var view = ViewKey.Of(def.Id);
                var selected = Store.Selected == view;
                var unread = def.Id == ChannelId.General ? 0 : Store.Unread(def.Id);
                var muted = Config.IsMuted(def.Id);
                var r = RailButton($"ch{def.Id}", def.Short, muted ? $"{def.Name} (muted)" : def.Name,
                    T.ChannelColor(def.Id), selected, unread, false, 0, muted, Store.Mentions(def.Id));

                if (r.Clicked)
                    Store.Select(view);
                if (r.RightClicked)
                    ImGui.OpenPopup($"ctx_ch{def.Id}");
                if (ImGui.BeginPopup($"ctx_ch{def.Id}"))
                {
                    if (ImGui.MenuItem("Mark as read"))
                        Store.MarkRead(view);
                    if (def.Id is not ChannelId.General and not ChannelId.System &&
                        ImGui.MenuItem(muted ? "Unmute notifications" : "Mute notifications"))
                    {
                        if (muted) Config.MutedChannels.Remove(def.Id.ToString());
                        else Config.MutedChannels.Add(def.Id.ToString());
                        Store.MarkRead(view);
                        Config.Save();
                    }
                    if (ImGui.MenuItem("Clear messages"))
                        Store.ClearChannel(def.Id);
                    if (ImGui.BeginMenu("Colour"))
                    {
                        var c = T.ChannelColor(def.Id);
                        if (ImGui.ColorPicker4($"##chcol{def.Id}", ref c, ImGuiColorEditFlags.NoSidePreview | ImGuiColorEditFlags.AlphaBar))
                            T.ChannelColors[def.Id] = c;
                        if (ImGui.IsItemDeactivatedAfterEdit())
                            Config.Save();
                        if (T.ChannelColors.ContainsKey(def.Id) && ImGui.Button("Reset to default"))
                        {
                            T.ChannelColors.Remove(def.Id);
                            Config.Save();
                        }
                        ImGui.EndMenu();
                    }
                    if (def.Id != ChannelId.General && ImGui.MenuItem("Hide from rail"))
                    {
                        Config.HiddenChannels.Add(def.Id.ToString());
                        Config.Save();
                        if (selected)
                            Store.Select(ViewKey.Of(ChannelId.General));
                    }
                    ImGui.EndPopup();
                }
            }

            if (Store.WhisperOrder.Count > 0)
                RailSeparator();

            // Iterate a copy: closing a thread from its context menu mutates the list.
            foreach (var t in Store.WhisperOrder.ToArray())
            {
                var view = ViewKey.OfWhisper(t.Key);
                var selected = Store.Selected == view;
                var alert = t.Unread > 0 && !selected;
                var tooltip = string.IsNullOrEmpty(t.World) ? t.Name : $"{t.Name}  ·  {t.World}";
                var pc = Config.FindPlayerColor(t.Name, t.World);
                var accent = pc is { ColorWhisperButton: true } ? pc.Color : T.TellColor;
                var dmMuted = Config.IsWhisperMuted(t.Key);
                var r = RailButton($"dm{t.Key}", t.Initials, dmMuted ? $"{tooltip} (muted)" : tooltip, accent,
                    selected, t.Unread, alert, t.AlertTick, dmMuted);

                if (r.Clicked)
                    Store.Select(view);
                if (r.RightClicked)
                    ImGui.OpenPopup($"ctx_dm{t.Key}");
                if (ImGui.BeginPopup($"ctx_dm{t.Key}"))
                {
                    var pinned = IsWhisperPinned(t.Key);
                    if (ImGui.MenuItem(pinned ? "Unpin" : "Pin (keep after restart)"))
                        TogglePin(t.Key);
                    if (ImGui.MenuItem(dmMuted ? "Unmute notifications" : "Mute notifications"))
                    {
                        if (dmMuted) Config.MutedWhispers.Remove(t.Key.ToLowerInvariant());
                        else Config.MutedWhispers.Add(t.Key.ToLowerInvariant());
                        Store.MarkRead(view);
                        Config.Save();
                    }
                    if (ImGui.BeginMenu($"Colour for {t.Name}"))
                    {
                        PlayerColorEditor(t.Name, t.World);
                        ImGui.EndMenu();
                    }
                    if (ImGui.MenuItem("Close conversation"))
                        Store.CloseThread(t.Key);
                    ImGui.EndPopup();
                }
            }

            RailSeparator();

            if (RailIconButton("newdm", FontAwesomeIcon.Plus, "Start a whisper"))
            {
                newWhisperTarget = string.Empty;
                ImGui.OpenPopup("##newdm");
            }
            DrawNewWhisperPopup();

            if (RailIconButton("settings", FontAwesomeIcon.Cog, "XIVChatHub settings"))
                plugin.SettingsWindow.Toggle();
        }
        ImGui.EndChild();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
    }

    private bool ShouldShowChannel(ChannelId id)
    {
        if (id == ChannelId.General)
            return true;
        if (Config.HiddenChannels.Contains(id.ToString()))
            return false;
        if (Store.Selected.Channel == id)
            return true;
        if (Config.ShowEmptyChannels)
            return true;
        // The everyday channels are always on the rail; the rest appear once something is said in them.
        return id is ChannelId.Say or ChannelId.Party or ChannelId.FreeCompany || Store.HasActivity(id);
    }

    private readonly record struct RailResult(bool Clicked, bool RightClicked);

    private RailResult RailButton(string id, string label, string tooltip, Vector4 accent,
                                  bool selected, int unread, bool alert, long alertTick, bool muted = false,
                                  int mentions = 0)
    {
        var dl = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var basePos = new Vector2(start.X + (RailWidth - ButtonSize) / 2f, start.Y);

        ImGui.SetCursorScreenPos(basePos);
        ImGui.InvisibleButton($"##{id}", new Vector2(ButtonSize, ButtonSize));
        var hovered = ImGui.IsItemHovered();
        var clicked = ImGui.IsItemClicked(ImGuiMouseButton.Left);
        var rightClicked = ImGui.IsItemClicked(ImGuiMouseButton.Right);

        // Shake: big wobble when the tell lands, then a nudge every few seconds until you look.
        var shake = 0f;
        if (alert && Config.ShakeOnWhisper)
        {
            var elapsed = Environment.TickCount64 - alertTick;
            if (elapsed >= ShakeDurationMs)
                elapsed %= ReShakeIntervalMs;
            if (elapsed is >= 0 and < (long)ShakeDurationMs)
            {
                var p = elapsed / ShakeDurationMs;
                shake = MathF.Sin(elapsed / 1000f * 55f) * 6f * (1f - p);
            }
        }
        var pos = basePos with { X = basePos.X + shake };

        // Discord morph: circle when idle, rounded square when hovered/selected.
        var rounding = selected || hovered ? 15f : ButtonSize / 2f;

        Vector4 fill;
        Vector4 textCol;
        if (alert)
        {
            var t = 0.5f + 0.5f * MathF.Sin((float)ImGui.GetTime() * 6f);
            fill = Vector4.Lerp(T.WhisperAlertA, T.WhisperAlertB, t);
            textCol = ReadableOn(fill);
            rounding = 15f;
        }
        else if (selected)
        {
            fill = accent;
            textCol = ReadableOn(accent);
        }
        else if (hovered)
        {
            fill = accent * new Vector4(0.85f, 0.85f, 0.85f, 1f);
            textCol = ReadableOn(fill);
        }
        else
        {
            fill = T.ButtonIdle;
            textCol = muted ? accent with { W = accent.W * 0.35f } : accent;
        }

        dl.AddRectFilled(pos, pos + new Vector2(ButtonSize), U32(fill), rounding);

        var ts = ImGui.CalcTextSize(label);
        dl.AddText(pos + (new Vector2(ButtonSize) - ts) / 2f, U32(textCol), label);

        // Muted: a small diagonal slash in the corner, like a muted bell.
        if (muted && !selected)
        {
            var c = pos + new Vector2(ButtonSize - 9f, 9f);
            dl.AddCircleFilled(c, 7f, U32(T.RailBackground with { W = 1f }));
            dl.AddCircle(c, 5f, U32(T.MutedText), 0, 1.5f);
            dl.AddLine(c + new Vector2(-4, 4), c + new Vector2(4, -4), U32(T.MutedText), 1.5f);
        }

        // Pill on the far left edge: tall when selected, medium on hover, a dot when unread.
        var pillH = selected ? 40f : hovered ? 20f : unread > 0 || mentions > 0 ? 8f : 0f;
        if (pillH > 0)
        {
            var cy = basePos.Y + ButtonSize / 2f;
            dl.AddRectFilled(new Vector2(start.X, cy - pillH / 2f), new Vector2(start.X + 4f, cy + pillH / 2f),
                U32(T.SelectionPill), 2f, ImDrawFlags.RoundCornersRight);
        }

        // Unread badge, bottom right, cut out of the rail colour like Discord's.
        // Alert matches show as "@N" and appear even on muted channels.
        if (unread > 0 || mentions > 0)
        {
            var count = mentions > 0 ? mentions : unread;
            var text = (mentions > 0 ? "@" : "") + (count > 99 ? "99+" : count.ToString());
            var tsz = ImGui.CalcTextSize(text);
            var w = MathF.Max(18f, tsz.X + 10f);
            var br = pos + new Vector2(ButtonSize + 2f, ButtonSize + 2f);
            var tl = br - new Vector2(w, 18f);
            dl.AddRectFilled(tl - new Vector2(3), br + new Vector2(3), U32(T.RailBackground with { W = 1f }), 12f);
            dl.AddRectFilled(tl, br, U32(T.UnreadBadge), 9f);
            dl.AddText(tl + new Vector2((w - tsz.X) / 2f, (18f - tsz.Y) / 2f), U32(T.UnreadBadgeText), text);
        }

        if (hovered)
            ImGui.SetTooltip(tooltip);

        // Return the cursor to the rail's left edge for the next item.
        ImGui.SetCursorScreenPos(new Vector2(start.X, basePos.Y + ButtonSize + ImGui.GetStyle().ItemSpacing.Y));
        ImGui.Dummy(Vector2.Zero);

        return new RailResult(clicked, rightClicked);
    }

    private bool RailIconButton(string id, FontAwesomeIcon icon, string tooltip)
    {
        var dl = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var pos = new Vector2(start.X + (RailWidth - ButtonSize) / 2f, start.Y);

        ImGui.SetCursorScreenPos(pos);
        var clicked = ImGui.InvisibleButton($"##{id}", new Vector2(ButtonSize, ButtonSize));
        var hovered = ImGui.IsItemHovered();

        dl.AddRectFilled(pos, pos + new Vector2(ButtonSize), U32(hovered ? T.ActionButton : T.ButtonIdle),
            hovered ? 15f : ButtonSize / 2f);

        using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
        {
            var s = icon.ToIconString();
            var ts = ImGui.CalcTextSize(s);
            dl.AddText(pos + (new Vector2(ButtonSize) - ts) / 2f, U32(hovered ? ReadableOn(T.ActionButton) : T.ActionButton), s);
        }

        if (hovered)
            ImGui.SetTooltip(tooltip);

        ImGui.SetCursorScreenPos(new Vector2(start.X, pos.Y + ButtonSize + ImGui.GetStyle().ItemSpacing.Y));
        ImGui.Dummy(Vector2.Zero);
        return clicked;
    }

    private void RailSeparator()
    {
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var cx = p.X + RailWidth / 2f;
        dl.AddRectFilled(new Vector2(cx - 16, p.Y), new Vector2(cx + 16, p.Y + 2), U32(T.Divider), 1f);
        ImGui.Dummy(new Vector2(RailWidth, 2));
    }

    private void DrawNewWhisperPopup()
    {
        if (!ImGui.BeginPopup("##newdm"))
            return;

        ImGui.TextUnformatted("Whisper who?");
        ImGui.SetNextItemWidth(240);
        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        var go = ImGui.InputTextWithHint("##newdmtarget", "First Last@World", ref newWhisperTarget, 64,
            ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.TextDisabled("World is optional for people on your home world.");
        go |= ImGui.Button("Open");

        if (go && newWhisperTarget.Trim().Contains(' '))
        {
            OpenWhisper(Plugin.NormalizeTellTarget(newWhisperTarget));
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    // =====================================================================================
    // Main pane: header, messages, input
    // =====================================================================================

    private void DrawMain()
    {
        var view = Store.Selected;
        WhisperThread? thread = view.Whisper != null ? Store.Thread(view.Whisper) : null;
        if (view.IsWhisper && thread == null)
        {
            Store.Select(ViewKey.Of(ChannelId.General));
            view = Store.Selected;
        }

        if (!ImGui.BeginChild("##main", Vector2.Zero, false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            ImGui.EndChild();
            return;
        }

        DrawHeader(view, thread);

        var inputHeight = ImGui.GetTextLineHeight() + 16f /* frame padding */ + 14f /* margins */;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16, 8));
        if (ImGui.BeginChild("##messages", new Vector2(0, -inputHeight), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            var messages = thread != null ? (IReadOnlyList<ChatEntry>)thread.Messages : Store.Messages(view.Channel!.Value);
            DrawMessages(messages, isAll: view.Channel == ChannelId.General);

            if (scrollToBottom || ImGui.GetScrollY() >= ImGui.GetScrollMaxY() - 4f)
                ImGui.SetScrollHereY(1f);
            scrollToBottom = false;
        }
        ImGui.EndChild();
        ImGui.PopStyleVar();

        DrawInput(view, thread);

        ImGui.EndChild();
    }

    private void DrawHeader(ViewKey view, WhisperThread? thread)
    {
        var headerHeight = MathF.Max(40f, ImGui.GetTextLineHeight() + 20f);
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        dl.AddRectFilled(p, p + new Vector2(w, headerHeight), U32(T.HeaderBackground));
        dl.AddLine(p + new Vector2(0, headerHeight), p + new Vector2(w, headerHeight), U32(T.Divider), 1f);

        ImGui.SetCursorScreenPos(p + new Vector2(16, (headerHeight - ImGui.GetTextLineHeight()) / 2f));

        if (thread != null)
        {
            var pc = Config.FindPlayerColor(thread.Name, thread.World);
            ImGui.TextColored(T.MutedText, "@");
            ImGui.SameLine(0, 6);
            ImGui.TextColored(pc?.Color ?? T.TellColor, thread.Name);
            if (!string.IsNullOrEmpty(thread.World))
            {
                ImGui.SameLine(0, 8);
                ImGui.TextColored(T.MutedText, thread.World);
            }

            // Right-aligned actions.
            var pinLabel = IsWhisperPinned(thread.Key) ? "Unpin" : "Pin";
            var bw = ImGui.CalcTextSize(pinLabel).X + ImGui.CalcTextSize("Close").X + ImGui.GetStyle().FramePadding.X * 4 + 8 + 16;
            ImGui.SetCursorScreenPos(p + new Vector2(w - bw, (headerHeight - ImGui.GetFrameHeight()) / 2f));
            if (ImGui.SmallButton(pinLabel))
                TogglePin(thread.Key);
            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton("Close"))
                Store.CloseThread(thread.Key);
        }
        else
        {
            var def = Channels.Get(view.Channel!.Value);
            ImGui.TextColored(T.MutedText, "#");
            ImGui.SameLine(0, 6);
            ImGui.TextColored(T.HeaderText, def.Name.ToLowerInvariant().Replace(' ', '-'));
            if (def.Id == ChannelId.General)
            {
                ImGui.SameLine(0, 12);
                ImGui.TextColored(T.MutedText, "everything, in one place");
            }
        }

        ImGui.SetCursorScreenPos(p + new Vector2(0, headerHeight + 1));
    }

    private void DrawMessages(IReadOnlyList<ChatEntry> messages, bool isAll)
    {
        var alertVersion = plugin.Alerts.Refresh();
        if (messages.Count == 0)
        {
            ImGui.TextColored(T.MutedText, "Nothing here yet.");
            return;
        }

        ChatEntry? prev = null;
        for (var i = 0; i < messages.Count; i++)
        {
            var e = messages[i];

            // Types hidden after they were stored disappear right away.
            if (isAll && !Config.ShowInAll((int)e.Type, e.Text))
                continue;

            var startsGroup = !Config.GroupMessages || prev == null || prev.Sender != e.Sender || prev.Type != e.Type ||
                              prev.Target != e.Target || (e.Time - prev.Time).TotalMinutes > 5 ||
                              string.IsNullOrEmpty(e.Sender);
            prev = e;

            var pc = PersonColor(e);

            // Alert rules changed since this line arrived? Re-check it (highlight only, no sound).
            if (e.AlertVersion != alertVersion)
            {
                e.Alert = plugin.Alerts.Check(e.Text, AlertEngine.ChannelKey(e.Type), e.FromSelf);
                e.AlertVersion = alertVersion;
            }

            ImGui.PushID(i);
            if (startsGroup)
            {
                if (i > 0)
                    ImGui.Dummy(new Vector2(0, 4));
                DrawGroupHeader(e, pc, showChannelTag: isAll);
            }

            if (!string.IsNullOrEmpty(e.Sender))
            {
                DrawMessageText(e, MessageTextColor(e, pc));
                MessageContextMenu(e);
            }
            ImGui.PopID();
        }

        DrawMessageContextPopup();
    }

    /// <summary>
    /// The custom colour that applies to a line: for tells it's the other person's (whichever
    /// direction), otherwise the sender's.
    /// </summary>
    private PlayerColor? PersonColor(ChatEntry e)
    {
        if (Channels.IsTell(e.Type))
        {
            var (name, world) = e.TellPartner;
            return Config.FindPlayerColor(name, world);
        }
        return e.Outgoing ? null : Config.FindPlayerColor(e.Sender, e.SenderWorld);
    }

    private Vector4 MessageTextColor(ChatEntry e, PlayerColor? pc)
    {
        if (Channels.IsTell(e.Type))
            return pc is { ColorTells: true } ? pc.Color : T.TellColor;
        if (pc is { ColorMessages: true }) return pc.Color;
        return T.ColorMessageTextByChannel ? T.ColorFor(e.Type) : T.Text;
    }

    private void DrawGroupHeader(ChatEntry e, PlayerColor? pc, bool showChannelTag)
    {
        var channelColor = T.ColorFor(e.Type);
        var isTell = Channels.IsTell(e.Type);
        // In tells, the person's colour replaces the tell colour throughout (if they want that).
        if (isTell && pc is { ColorTells: true })
            channelColor = pc.Color;

        if (showChannelTag)
        {
            var tag = ChannelTag(e);
            if (tag != null)
            {
                ImGui.TextColored(channelColor, tag);
                ImGui.SameLine(0, 6);
            }
        }

        if (string.IsNullOrEmpty(e.Sender))
        {
            // System-style line: no author, the text itself is the "header".
            if (Config.ShowTimestamps)
            {
                ImGui.TextColored(T.MutedText, FormatTime(e.Time));
                ImGui.SameLine(0, 8);
            }
            DrawMessageText(e, channelColor);
            MessageContextMenu(e);
            return;
        }

        if (e.Outgoing)
        {
            ImGui.TextColored(isTell ? T.TellColor : channelColor, $"{e.Sender}  >>");
            ImGui.SameLine(0, 6);
            ImGui.TextColored(pc?.Color ?? channelColor, e.Target);
        }
        else
        {
            ImGui.TextColored(pc?.Color ?? channelColor, e.Sender);
            if (ImGui.IsItemClicked(ImGuiMouseButton.Left) && !string.IsNullOrEmpty(e.SenderWorld))
                OpenWhisper($"{e.Sender}@{e.SenderWorld}");
            if (ImGui.IsItemHovered() && !string.IsNullOrEmpty(e.SenderWorld))
                ImGui.SetTooltip($"{e.Sender} · {e.SenderWorld}\nClick to whisper · right-click for options");
            MessageContextMenu(e);
        }

        if (Config.ShowTimestamps)
        {
            ImGui.SameLine(0, 8);
            ImGui.TextColored(T.MutedText, FormatTime(e.Time));
        }
    }

    // ------------------------------------------------------------------ message text + alert highlight

    /// <summary>
    /// Draws a message's text, wrapped. Lines that triggered an alert get a tinted background
    /// with a coloured bar on the left (like a Discord mention) and/or their matched words
    /// highlighted, depending on the alert's style.
    /// </summary>
    private void DrawMessageText(ChatEntry e, Vector4 color)
    {
        var rule = e.Alert.Rule;
        if (rule == null)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, color);
            ImGui.TextWrapped(e.Text);
            ImGui.PopStyleColor();
            return;
        }

        var tint = rule.Highlight != HighlightStyle.WordsOnly;
        var words = rule.Highlight != HighlightStyle.MessageOnly && e.Alert.Hits.Count > 0;

        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;

        if (tint)
        {
            // Measure first so the background goes behind the text.
            var height = words ? RichTextHeight(e.Text, width) : ImGui.CalcTextSize(e.Text, false, width).Y;
            var dl = ImGui.GetWindowDrawList();
            var tl = start - new Vector2(10, 1);
            var br = start + new Vector2(width + 6, height + 1);
            dl.AddRectFilled(tl, br, U32(rule.Color with { W = 0.14f }), 3f);
            dl.AddRectFilled(tl, new Vector2(tl.X + 3, br.Y), U32(rule.Color), 1.5f);
        }

        if (words)
        {
            DrawRichText(e.Text, color, e.Alert.Hits, rule.Color, width);
        }
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Text, color);
            ImGui.TextWrapped(e.Text);
            ImGui.PopStyleColor();
        }
    }

    /// <summary>Splits text into (piece, highlighted) runs, breaking at spaces so lines can wrap.</summary>
    private static IEnumerable<(string Piece, bool Hit)> Pieces(string text, List<AlertHit> hits)
    {
        var pos = 0;
        foreach (var run in Runs())
        {
            // Break each run into words and spaces.
            var i = 0;
            while (i < run.Text.Length)
            {
                var space = char.IsWhiteSpace(run.Text[i]);
                var j = i;
                while (j < run.Text.Length && char.IsWhiteSpace(run.Text[j]) == space) j++;
                yield return (run.Text[i..j], run.Hit && !space);
                i = j;
            }
        }

        IEnumerable<(string Text, bool Hit)> Runs()
        {
            foreach (var h in hits)
            {
                if (h.Start > pos) yield return (text[pos..h.Start], false);
                var end = Math.Min(text.Length, h.Start + h.Length);
                if (end > h.Start) yield return (text[h.Start..end], true);
                pos = Math.Max(pos, end);
            }
            if (pos < text.Length) yield return (text[pos..], false);
        }
    }

    /// <summary>Lays out pieces into lines no wider than <paramref name="width"/>.</summary>
    private static List<(string Piece, bool Hit, float X, int Line)> Layout(string text, List<AlertHit> hits, float width)
    {
        var placed = new List<(string, bool, float, int)>();
        float x = 0;
        var line = 0;
        foreach (var (piece, hit) in Pieces(text, hits))
        {
            var isSpace = piece.Length > 0 && char.IsWhiteSpace(piece[0]);
            var w = ImGui.CalcTextSize(piece, false, -1f).X;
            if (x > 0 && x + w > width)
            {
                if (isSpace) continue; // never start a line with a space
                line++;
                x = 0;
            }
            placed.Add((piece, hit, x, line));
            x += w;
        }
        return placed;
    }

    private static float RichTextHeight(string text, float width)
    {
        var layout = Layout(text, [], width);
        var lines = layout.Count == 0 ? 1 : layout[^1].Line + 1;
        return lines * ImGui.GetTextLineHeight();
    }

    private static void DrawRichText(string text, Vector4 color, List<AlertHit> hits, Vector4 hitColor, float width)
    {
        var dl = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        var lineH = ImGui.GetTextLineHeight();
        var layout = Layout(text, hits, width);

        foreach (var (piece, hit, x, line) in layout)
        {
            var p = origin + new Vector2(x, line * lineH);
            if (hit)
            {
                var size = ImGui.CalcTextSize(piece, false, -1f);
                dl.AddRectFilled(p - new Vector2(2, 0), p + size + new Vector2(2, 0), U32(hitColor with { W = 0.30f }), 3f);
                dl.AddText(p, U32(hitColor), piece);
            }
            else
            {
                dl.AddText(p, U32(color), piece);
            }
        }

        var lines = layout.Count == 0 ? 1 : layout[^1].Line + 1;
        // Reserve the space (and give hover/right-click something to hit).
        ImGui.Dummy(new Vector2(width, lines * lineH));
    }

    private static string? ChannelTag(ChatEntry e)
    {
        if (Channels.IsTell(e.Type)) return "[Tell]";
        if (Channels.IsEmote(e.Type)) return null;
        var ch = Channels.ForType(e.Type);
        return ch.HasValue && ch.Value != ChannelId.System ? $"[{Channels.Get(ch.Value).Short}]" : null;
    }

    private void MessageContextMenu(ChatEntry e)
    {
        if (ImGui.IsItemHovered() && ImGui.IsMouseReleased(ImGuiMouseButton.Right))
        {
            // Opened later, outside the per-message PushID, so Begin/OpenPopup share one ID.
            contextEntry = e;
            openContextMenu = true;
        }
    }

    private void DrawMessageContextPopup()
    {
        if (openContextMenu)
        {
            ImGui.OpenPopup("##msgctx");
            openContextMenu = false;
        }

        if (!ImGui.BeginPopup("##msgctx"))
            return;
        var e = contextEntry;
        if (e != null)
        {
            var hasPerson = !string.IsNullOrEmpty(e.Sender) && !e.Outgoing;
            if (ImGui.MenuItem("Copy text"))
                ImGui.SetClipboardText(e.Text);
            if (!string.IsNullOrEmpty(e.Sender) && ImGui.MenuItem("Copy name"))
                ImGui.SetClipboardText(e.Sender);
            if (hasPerson && !string.IsNullOrEmpty(e.SenderWorld) && ImGui.MenuItem($"Whisper {e.Sender}"))
                OpenWhisper($"{e.Sender}@{e.SenderWorld}");
            if (hasPerson && ImGui.BeginMenu($"Colour for {e.Sender}"))
            {
                PlayerColorEditor(e.Sender, e.SenderWorld);
                ImGui.EndMenu();
            }
            if (e.Outgoing && Channels.IsTell(e.Type) && ImGui.BeginMenu($"Colour for {e.Target}"))
            {
                PlayerColorEditor(e.Target, e.TargetWorld);
                ImGui.EndMenu();
            }

            ImGui.Separator();
            var kind = ChatKinds.ForType((int)e.Type);
            if (ImGui.MenuItem(kind != null ? $"Hide \"{kind.Name}\" from ALL" : $"Hide this type (#{(int)e.Type}) from ALL"))
            {
                if (kind != null) Config.HiddenInAll!.Add(kind.Key);
                else Config.HiddenUnknownTypesInAll.Add((int)e.Type);
                Config.Save();
            }
            if (ImGui.MenuItem("Filter settings for ALL…"))
                plugin.SettingsWindow.OpenTab(SettingsWindow.Tab.AllFeed);
        }
        ImGui.EndPopup();
    }

    /// <summary>Inline editor for one person's custom colour (used in right-click menus).</summary>
    private void PlayerColorEditor(string name, string world)
    {
        var pc = Config.FindPlayerColor(name, world);
        if (pc == null)
        {
            ImGui.TextDisabled($"{name} has no custom colour.");
            if (ImGui.Button("Give them a colour"))
            {
                Config.PlayerColors.Add(new PlayerColor { Name = name, World = world, Color = PleasantColor(name) });
                Config.Save();
            }
            return;
        }

        var c = pc.Color;
        if (ImGui.ColorPicker4("##pc", ref c, ImGuiColorEditFlags.NoSidePreview | ImGuiColorEditFlags.NoAlpha))
        {
            pc.Color = c;
            Config.PlayerColorsChanged();
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
            Config.Save();

        var msgs = pc.ColorMessages;
        if (ImGui.Checkbox("Colour their messages too", ref msgs)) { pc.ColorMessages = msgs; Config.Save(); }
        var tells = pc.ColorTells;
        if (ImGui.Checkbox("Colour our tells", ref tells)) { pc.ColorTells = tells; Config.Save(); }
        var btn = pc.ColorWhisperButton;
        if (ImGui.Checkbox("Colour their whisper button", ref btn)) { pc.ColorWhisperButton = btn; Config.Save(); }
        var anyWorld = string.IsNullOrEmpty(pc.World);
        if (ImGui.Checkbox("Match this name on any world", ref anyWorld)) { pc.World = anyWorld ? "" : world; Config.Save(); }

        if (ImGui.Button("Remove custom colour"))
        {
            Config.PlayerColors.Remove(pc);
            Config.Save();
        }
    }

    // =====================================================================================
    // Input box + spell check
    // =====================================================================================

    private void DrawInput(ViewKey view, WhisperThread? thread)
    {
        var def = view.Channel.HasValue ? Channels.Get(view.Channel.Value) : null;
        var canSend = thread != null || def?.SendPrefix != null;

        string hint;
        if (thread != null) hint = $"Message @{thread.Name}";
        else if (def!.Id == ChannelId.General) hint = "Message your active game channel, or type a /command";
        else if (def.SendPrefix != null) hint = $"Message #{def.Name.ToLowerInvariant().Replace(' ', '-')}";
        else hint = "You can't send messages here — type a /command or pick another channel";

        var framePadding = new Vector2(12, 8);
        ImGui.SetCursorPos(ImGui.GetCursorPos() + new Vector2(16, 6));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, T.InputBackground);
        ImGui.PushStyleColor(ImGuiCol.Text, Config.ColorInputByChannel ? InputColor(def, thread) : T.InputText);
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, T.MutedText);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 8f);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, framePadding);
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - 16);

        if (refocusInput)
        {
            ImGui.SetKeyboardFocusHere();
            refocusInput = false;
            pendingCursorEnd = true; // don't let ImGui select everything on focus
        }

        UpdateSuggestions();

        var submitted = ImGui.InputTextWithHint("##chatinput", hint, ref input, ChatSender.MaxBytes,
            ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.CallbackAlways |
            ImGuiInputTextFlags.CallbackCompletion | ImGuiInputTextFlags.CallbackHistory,
            inputCallback);
        var inputActive = ImGui.IsItemActive();
        var inputMin = ImGui.GetItemRectMin();
        var inputMax = ImGui.GetItemRectMax();

        DrawSpellCheck(framePadding);

        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(3);

        DrawSpellMenu();
        DrawSuggestions(inputActive, inputMin, inputMax);

        if (!submitted)
            return;

        // Enter while a suggestion is highlighted fills it in (unless the command is already complete).
        if (suggestions.Count > 0 && !plugin.Commands.IsExact(input))
        {
            AcceptSuggestion(suggestions[suggestionIndex]);
            return;
        }

        var text = input.Trim();
        input = string.Empty;
        refocusInput = true;
        scrollToBottom = true;
        if (text.Length == 0)
            return;

        // Anything starting with "/" is passed straight through, so commands always work.
        string outgoing;
        if (text.StartsWith('/'))
            outgoing = text;
        else if (thread != null)
            outgoing = $"/tell {thread.Key} {text}";
        else if (canSend)
            outgoing = def!.SendPrefix + text;
        else
            return;

        if (ChatSender.Validate(outgoing) is { } error)
        {
            Plugin.ChatGui.PrintError($"[XIVChatHub] {error}");
            input = text; // give it back so they can fix it
            return;
        }

        plugin.Send(outgoing);
    }

    // ------------------------------------------------------------------ slash-command autocomplete

    /// <summary>Works out which commands to suggest for what's typed ("/pe" → /penumbra…).</summary>
    private void UpdateSuggestions()
    {
        var q = input;
        var wanted = Config.CommandAutocomplete && q.StartsWith('/') && !q.Contains(' ') && q != dismissedQuery;
        if (!wanted)
        {
            suggestions = [];
            suggestionQuery = "";
            if (!q.StartsWith('/')) dismissedQuery = null;
            return;
        }

        if (q == suggestionQuery)
            return;
        suggestionQuery = q;
        suggestions = plugin.Commands.Find(q, 8);
        suggestionIndex = 0;
    }

    private void AcceptSuggestion(CommandSuggestion s)
    {
        input = s.Command + " ";
        dismissedQuery = null;
        suggestions = [];
        ImGuiP.ClearActiveID();
        refocusInput = true;
    }

    /// <summary>Handles Tab (accept), Up/Down (choose) and putting the cursor at the end after we change the text.</summary>
    private int OnInputCallback(ImGuiInputTextCallbackDataPtr data)
    {
        switch (data.EventFlag)
        {
            case ImGuiInputTextFlags.CallbackAlways:
                if (pendingCursorEnd)
                {
                    data.CursorPos = data.BufTextLen;
                    data.SelectionStart = data.SelectionEnd = data.CursorPos;
                    pendingCursorEnd = false;
                }
                break;

            case ImGuiInputTextFlags.CallbackCompletion when suggestions.Count > 0:
            {
                var text = suggestions[suggestionIndex].Command + " ";
                data.DeleteChars(0, data.BufTextLen);
                data.InsertChars(0, text);
                suggestions = [];
                break;
            }

            case ImGuiInputTextFlags.CallbackHistory when suggestions.Count > 0:
                if (data.EventKey == ImGuiKey.UpArrow)
                    suggestionIndex = (suggestionIndex - 1 + suggestions.Count) % suggestions.Count;
                else if (data.EventKey == ImGuiKey.DownArrow)
                    suggestionIndex = (suggestionIndex + 1) % suggestions.Count;
                break;
        }
        return 0;
    }

    /// <summary>The suggestion list, floating just above the message box (like Discord's).</summary>
    private void DrawSuggestions(bool inputActive, Vector2 inputMin, Vector2 inputMax)
    {
        if (suggestions.Count == 0 || !(inputActive || suggestionsHovered))
        {
            suggestionsHovered = false;
            return;
        }

        if (inputActive && ImGui.IsKeyPressed(ImGuiKey.Escape))
        {
            dismissedQuery = input;
            suggestions = [];
            return;
        }

        var lineH = ImGui.GetTextLineHeight();
        var rowH = lineH * 2 + 6;
        var headerH = lineH + 8;
        var height = headerH + suggestions.Count * rowH + 10;
        var width = inputMax.X - inputMin.X;

        ImGui.SetCursorScreenPos(new Vector2(inputMin.X, inputMin.Y - height - 6));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, T.HeaderBackground with { W = 1f });
        ImGui.PushStyleColor(ImGuiCol.Border, T.Divider);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 8f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8, 6));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4, 0));

        if (ImGui.BeginChild("##cmdsuggest", new Vector2(width, height), true,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            ImGui.TextColored(T.MutedText, $"COMMANDS MATCHING {input.ToUpperInvariant()}   ·   Tab/Enter to use, Up/Down to choose, Esc to hide");
            ImGui.Dummy(new Vector2(0, 4));

            var dl = ImGui.GetWindowDrawList();
            for (var i = 0; i < suggestions.Count; i++)
            {
                var s = suggestions[i];
                var pos = ImGui.GetCursorScreenPos();
                ImGui.PushID(i);
                if (ImGui.Selectable("##s", i == suggestionIndex, ImGuiSelectableFlags.None, new Vector2(0, rowH)))
                    AcceptSuggestion(s);
                if (ImGui.IsItemHovered())
                    suggestionIndex = i;
                ImGui.PopID();

                // Line 1: command, its aliases, and which plugin it's from.
                var x = pos.X + 6;
                var y = pos.Y + 3;
                dl.AddText(new Vector2(x, y), U32(T.HeaderText), s.Command);
                x += ImGui.CalcTextSize(s.Command).X + 10;
                if (s.Aliases.Length > 0)
                {
                    var aliases = string.Join("  ", s.Aliases);
                    dl.AddText(new Vector2(x, y), U32(T.MutedText), aliases);
                    x += ImGui.CalcTextSize(aliases).X + 10;
                }
                var source = s.Source ?? "Game";
                var sourceSize = ImGui.CalcTextSize(source);
                var sx = MathF.Max(x, pos.X + width - 24 - sourceSize.X);
                dl.AddText(new Vector2(sx, y), U32(s.Source == null ? T.MutedText : T.ActionButton), source);

                // Line 2: what it does.
                var desc = string.IsNullOrEmpty(s.Description) ? "(no description)" : s.Description;
                dl.PushClipRect(pos, pos + new Vector2(width - 20, rowH), true);
                dl.AddText(new Vector2(pos.X + 6, y + lineH + 1), U32(T.MutedText), desc);
                dl.PopClipRect();
            }
        }
        suggestionsHovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
        ImGui.EndChild();

        ImGui.PopStyleVar(3);
        ImGui.PopStyleColor(2);
    }

    /// <summary>
    /// Draws red squiggles under misspelled words in the input box (on top of the text box the
    /// game-style way: by measuring where each word lands) and handles right-click → suggestions.
    /// </summary>
    private void DrawSpellCheck(Vector2 framePadding)
    {
        if (!Config.SpellCheckEnabled || input.Length == 0)
            return;

        var errors = plugin.Spelling.FindErrors(input);
        if (errors.Count == 0)
            return;

        var id = ImGuiP.GetItemID();
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();

        // When the box is being edited and the text is wider than the box, ImGui scrolls it.
        var scrollX = 0f;
        if (ImGui.IsItemActive())
        {
            var ctx = ImGui.GetCurrentContext();
            if (ctx.InputTextState.ID == id)
                scrollX = ctx.InputTextState.ScrollX;
        }

        var originX = min.X + framePadding.X - scrollX;
        var baseline = min.Y + framePadding.Y + ImGui.GetFontSize() + 1f;
        var mouse = ImGui.GetMousePos();
        var rightClicked = ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right);

        var dl = ImGui.GetWindowDrawList();
        dl.PushClipRect(new Vector2(min.X + framePadding.X - 1, min.Y), new Vector2(max.X - framePadding.X + 1, max.Y), true);
        foreach (var err in errors)
        {
            var x0 = originX + ImGui.CalcTextSize(input[..err.Start], false, -1f).X;
            var x1 = x0 + ImGui.CalcTextSize(err.Word, false, -1f).X;
            Squiggle(dl, x0, x1, baseline, U32(T.SpellError));

            if (rightClicked && mouse.X >= x0 - 2 && mouse.X <= x1 + 2)
            {
                spellTarget = err;
                spellSuggestions = plugin.Spelling.Suggest(err.Word);
                openSpellMenu = true;
            }
        }
        dl.PopClipRect();
    }

    // ------------------------------------------------------------------ typing colour

    // "/p", "/fc"… typed at the start of a message → where it will really go.
    private static readonly Dictionary<string, ChannelId> CommandChannels = BuildCommandChannels();

    private static Dictionary<string, ChannelId> BuildCommandChannels()
    {
        var d = new Dictionary<string, ChannelId>(StringComparer.OrdinalIgnoreCase)
        {
            ["/s"] = ChannelId.Say, ["/say"] = ChannelId.Say,
            ["/sh"] = ChannelId.Shout, ["/shout"] = ChannelId.Shout,
            ["/y"] = ChannelId.Yell, ["/yell"] = ChannelId.Yell,
            ["/p"] = ChannelId.Party, ["/party"] = ChannelId.Party,
            ["/a"] = ChannelId.Alliance, ["/alliance"] = ChannelId.Alliance,
            ["/fc"] = ChannelId.FreeCompany, ["/freecompany"] = ChannelId.FreeCompany,
            ["/n"] = ChannelId.Novice, ["/beginner"] = ChannelId.Novice, ["/novice"] = ChannelId.Novice,
            ["/pvpteam"] = ChannelId.PvPTeam,
        };
        for (var i = 1; i <= 8; i++)
        {
            d[$"/l{i}"] = d[$"/linkshell{i}"] = ChannelId.Ls1 + (i - 1);
            d[$"/cwl{i}"] = d[$"/cwlinkshell{i}"] = ChannelId.Cwls1 + (i - 1);
        }
        return d;
    }

    /// <summary>Colour for the text being typed: the channel it's headed to.</summary>
    private Vector4 InputColor(ChannelDef? def, WhisperThread? thread)
    {
        // A command at the start wins, because that's where the game will actually send it.
        if (input.StartsWith('/'))
        {
            var space = input.IndexOf(' ');
            var cmd = space < 0 ? input : input[..space];
            if (CommandChannels.TryGetValue(cmd, out var ch))
                return T.ChannelColor(ch);
            if (cmd is "/t" or "/tell" or "/r" or "/reply")
                return T.TellColor;
            if (cmd is "/em" or "/emote")
                return T.EmoteColor;
            return T.InputText; // other commands (/gs, /echo…)
        }

        if (thread != null)
        {
            var pc = Config.FindPlayerColor(thread.Name, thread.World);
            return pc is { ColorTells: true } ? pc.Color : T.TellColor;
        }

        if (def == null || def.Id == ChannelId.System)
            return T.InputText;
        if (def.Id != ChannelId.General)
            return T.ChannelColor(def.Id);

        // ALL sends to the game's active channel, so match that.
        return GameActiveChannelColor() ?? T.InputText;
    }

    /// <summary>The colour of the channel the game's own chat box is set to, if known.</summary>
    private Vector4? GameActiveChannelColor()
    {
        var shell = FFXIVClientStructs.FFXIV.Client.UI.Shell.RaptureShellModule.Instance();
        if (shell == null)
            return null;

        // Numbering from the game's chat-mode list (same as ChatTwo's InputChannel).
        ChannelId? ch = shell->ChatType switch
        {
            0 => null, // tell
            1 => ChannelId.Say,
            2 => ChannelId.Party,
            3 => ChannelId.Alliance,
            4 => ChannelId.Yell,
            5 => ChannelId.Shout,
            6 => ChannelId.FreeCompany,
            7 => ChannelId.PvPTeam,
            8 => ChannelId.Novice,
            >= 9 and <= 16 => ChannelId.Cwls1 + (shell->ChatType - 9),
            >= 19 and <= 26 => ChannelId.Ls1 + (shell->ChatType - 19),
            _ => null,
        };
        if (shell->ChatType == 0)
            return T.TellColor;
        return ch.HasValue ? T.ChannelColor(ch.Value) : null;
    }

    private static void Squiggle(ImDrawListPtr dl, float x0, float x1, float y, uint color)
    {
        const float step = 2f;
        const float amp = 1.5f;
        var up = true;
        for (var x = x0; x < x1; x += step)
        {
            var nx = MathF.Min(x + step, x1);
            dl.AddLine(new Vector2(x, y + (up ? 0 : amp)), new Vector2(nx, y + (up ? amp : 0)), color, 1.2f);
            up = !up;
        }
    }

    private void DrawSpellMenu()
    {
        if (openSpellMenu)
        {
            ImGui.OpenPopup("##spellfix");
            openSpellMenu = false;
        }

        if (!ImGui.BeginPopup("##spellfix"))
            return;

        if (spellTarget is { } target)
        {
            if (spellSuggestions.Count == 0)
                ImGui.TextDisabled("No suggestions");

            foreach (var s in spellSuggestions)
            {
                if (ImGui.MenuItem(s))
                    ReplaceWord(target, s);
            }

            ImGui.Separator();
            if (ImGui.MenuItem($"Add \"{target.Word}\" to dictionary"))
            {
                Config.UserDictionary.Add(SpellChecker.Normalize(target.Word));
                Config.Save();
                plugin.Spelling.SetUserWords(Config.UserDictionary);
                refocusInput = true;
            }
            if (ImGui.MenuItem($"Ignore \"{target.Word}\" this session"))
            {
                plugin.Spelling.IgnoreForSession(target.Word);
                refocusInput = true;
            }
        }
        ImGui.EndPopup();
    }

    private void ReplaceWord(SpellToken target, string replacement)
    {
        // Only replace if the text hasn't changed under us.
        if (target.Start + target.Length <= input.Length &&
            string.CompareOrdinal(input, target.Start, target.Word, 0, target.Length) == 0)
        {
            input = input[..target.Start] + replacement + input[(target.Start + target.Length)..];
        }

        // Drop ImGui's copy of the text so the box shows the corrected string, then go back to typing.
        ImGuiP.ClearActiveID();
        refocusInput = true;
    }

    // =====================================================================================
    // helpers
    // =====================================================================================

    private bool IsWhisperPinned(string key) =>
        Config.PinnedWhispers.Any(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));

    private void TogglePin(string key)
    {
        if (IsWhisperPinned(key))
            Config.PinnedWhispers.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        else
            Config.PinnedWhispers.Add(key);
        Config.Save();
    }

    private string FormatTime(DateTime t) => Config.Use24HourClock ? t.ToString("HH:mm") : t.ToString("h:mm tt");

    private static uint U32(Vector4 c) => ImGui.ColorConvertFloat4ToU32(c);

    /// <summary>Dark text on bright fills, white text on dark ones.</summary>
    private static Vector4 ReadableOn(Vector4 bg)
    {
        var lum = 0.299f * bg.X + 0.587f * bg.Y + 0.114f * bg.Z;
        return lum > 0.6f ? Theme.Rgb(0x1E1F22) : new Vector4(1, 1, 1, 1);
    }

    /// <summary>A bright, readable starting colour for a person, picked from their name.</summary>
    internal static Vector4 PleasantColor(string seed)
    {
        var hue = (uint)seed.GetHashCode() % 360 / 360f;
        float r = 0, g = 0, b = 0;
        ImGui.ColorConvertHSVtoRGB(hue, 0.55f, 1f, ref r, ref g, ref b);
        return new Vector4(r, g, b, 1f);
    }
}
