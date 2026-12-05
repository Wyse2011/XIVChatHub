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
                var r = RailButton($"ch{def.Id}", def.Short, def.Name, T.ChannelColor(def.Id), selected, unread, false, 0);

                if (r.Clicked)
                    Store.Select(view);
                if (r.RightClicked)
                    ImGui.OpenPopup($"ctx_ch{def.Id}");
                if (ImGui.BeginPopup($"ctx_ch{def.Id}"))
                {
                    if (ImGui.MenuItem("Mark as read"))
                        Store.MarkRead(view);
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
                var r = RailButton($"dm{t.Key}", t.Initials, tooltip, accent, selected, t.Unread, alert, t.AlertTick);

                if (r.Clicked)
                    Store.Select(view);
                if (r.RightClicked)
                    ImGui.OpenPopup($"ctx_dm{t.Key}");
                if (ImGui.BeginPopup($"ctx_dm{t.Key}"))
                {
                    var pinned = IsWhisperPinned(t.Key);
                    if (ImGui.MenuItem(pinned ? "Unpin" : "Pin (keep after restart)"))
                        TogglePin(t.Key);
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
                                  bool selected, int unread, bool alert, long alertTick)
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
            textCol = accent;
        }

        dl.AddRectFilled(pos, pos + new Vector2(ButtonSize), U32(fill), rounding);

        var ts = ImGui.CalcTextSize(label);
        dl.AddText(pos + (new Vector2(ButtonSize) - ts) / 2f, U32(textCol), label);

        // Pill on the far left edge: tall when selected, medium on hover, a dot when unread.
        var pillH = selected ? 40f : hovered ? 20f : unread > 0 ? 8f : 0f;
        if (pillH > 0)
        {
            var cy = basePos.Y + ButtonSize / 2f;
            dl.AddRectFilled(new Vector2(start.X, cy - pillH / 2f), new Vector2(start.X + 4f, cy + pillH / 2f),
                U32(T.SelectionPill), 2f, ImDrawFlags.RoundCornersRight);
        }

        // Unread badge, bottom right, cut out of the rail colour like Discord's.
        if (unread > 0)
        {
            var text = unread > 99 ? "99+" : unread.ToString();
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
            DrawMessages(messages, showChannelTag: view.Channel == ChannelId.General);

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

    private void DrawMessages(IReadOnlyList<ChatEntry> messages, bool showChannelTag)
    {
        if (messages.Count == 0)
        {
            ImGui.TextColored(T.MutedText, "Nothing here yet.");
            return;
        }

        ChatEntry? prev = null;
        for (var i = 0; i < messages.Count; i++)
        {
            var e = messages[i];
            var startsGroup = !Config.GroupMessages || prev == null || prev.Sender != e.Sender || prev.Type != e.Type ||
                              (e.Time - prev.Time).TotalMinutes > 5 || string.IsNullOrEmpty(e.Sender);
            prev = e;

            var pc = e.Outgoing ? null : Config.FindPlayerColor(e.Sender, e.SenderWorld);

            ImGui.PushID(i);
            if (startsGroup)
            {
                if (i > 0)
                    ImGui.Dummy(new Vector2(0, 4));
                DrawGroupHeader(e, pc, showChannelTag);
            }

            if (!string.IsNullOrEmpty(e.Sender))
            {
                ImGui.PushStyleColor(ImGuiCol.Text, MessageTextColor(e, pc));
                ImGui.TextWrapped(e.Text);
                ImGui.PopStyleColor();
                MessageContextMenu(e);
            }
            ImGui.PopID();
        }

        DrawMessageContextPopup();
    }

    private Vector4 MessageTextColor(ChatEntry e, PlayerColor? pc)
    {
        if (pc is { ColorMessages: true }) return pc.Color;
        if (Channels.IsTell(e.Type)) return T.TellColor;
        return T.ColorMessageTextByChannel ? T.ColorFor(e.Type) : T.Text;
    }

    private void DrawGroupHeader(ChatEntry e, PlayerColor? pc, bool showChannelTag)
    {
        var channelColor = T.ColorFor(e.Type);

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
            ImGui.PushStyleColor(ImGuiCol.Text, channelColor);
            ImGui.TextWrapped(e.Text);
            ImGui.PopStyleColor();
            MessageContextMenu(e);
            return;
        }

        if (e.Outgoing)
        {
            ImGui.TextColored(channelColor, $"{e.Sender}  >>");
            ImGui.SameLine(0, 6);
            var targetColor = Config.FindPlayerColor(e.Target, "")?.Color ?? channelColor;
            ImGui.TextColored(targetColor, e.Target);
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
        ImGui.PushStyleColor(ImGuiCol.Text, T.InputText);
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, T.MutedText);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 8f);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, framePadding);
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - 16);

        if (refocusInput)
        {
            ImGui.SetKeyboardFocusHere();
            refocusInput = false;
        }

        var submitted = ImGui.InputTextWithHint("##chatinput", hint, ref input, ChatSender.MaxBytes,
            ImGuiInputTextFlags.EnterReturnsTrue);

        DrawSpellCheck(framePadding);

        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(3);

        DrawSpellMenu();

        if (!submitted)
            return;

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
