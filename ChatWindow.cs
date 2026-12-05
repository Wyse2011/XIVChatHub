using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace XIVChatHub;

public sealed class ChatWindow : Window
{
    // Discord-ish palette.
    private static readonly Vector4 RailBg = Rgb(0x1E1F22);
    private static readonly Vector4 MainBg = Rgb(0x313338);
    private static readonly Vector4 HeaderBg = Rgb(0x2B2D31);
    private static readonly Vector4 InputBg = Rgb(0x383A40);
    private static readonly Vector4 IdleButton = Rgb(0x313338);
    private static readonly Vector4 TextNormal = Rgb(0xDBDEE1);
    private static readonly Vector4 TextMuted = Rgb(0x949BA4);
    private static readonly Vector4 BadgeRed = Rgb(0xF23F43);
    private static readonly Vector4 AlertA = Rgb(0xF0B232); // whisper alert pulses between these
    private static readonly Vector4 AlertB = Rgb(0xF23F43);
    private static readonly Vector4 White = new(1, 1, 1, 1);

    private const float RailWidth = 72f;
    private const float ButtonSize = 48f;
    private const float HeaderHeight = 40f;
    private const float ShakeDurationMs = 700f;
    private const long ReShakeIntervalMs = 5000;

    private readonly Plugin plugin;
    private Configuration Config => plugin.Config;
    private ChatStore Store => plugin.Store;

    private string input = string.Empty;
    private string newWhisperTarget = string.Empty;
    private bool refocusInput;
    private bool scrollToBottom = true;
    private ViewKey lastView = ViewKey.Of(ChannelId.General);
    private ChatEntry? contextEntry;
    private bool openContextMenu;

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

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, MainBg);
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
            DrawMain();
        }
    }

    // =====================================================================================
    // Left rail
    // =====================================================================================

    private void DrawRail()
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, RailBg);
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
                var r = RailButton($"ch{def.Id}", def.Short, def.Name, def.Color, selected, unread, false, 0);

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
                var r = RailButton($"dm{t.Key}", t.Initials, tooltip, Channels.TellColor, selected, t.Unread, alert, t.AlertTick);

                if (r.Clicked)
                    Store.Select(view);
                if (r.RightClicked)
                    ImGui.OpenPopup($"ctx_dm{t.Key}");
                if (ImGui.BeginPopup($"ctx_dm{t.Key}"))
                {
                    var pinned = IsWhisperPinned(t.Key);
                    if (ImGui.MenuItem(pinned ? "Unpin" : "Pin (keep after restart)"))
                        TogglePin(t.Key);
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

        // Shake: a decaying side-to-side wobble right after a new whisper lands.
        var shake = 0f;
        if (alert && Config.ShakeOnWhisper)
        {
            // Big shake when the tell lands, then a nudge every few seconds until you look at it.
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
            fill = Vector4.Lerp(AlertA, AlertB, t);
            textCol = White;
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
            fill = IdleButton;
            textCol = accent;
        }

        dl.AddRectFilled(pos, pos + new Vector2(ButtonSize), ImGui.ColorConvertFloat4ToU32(fill), rounding);

        var ts = ImGui.CalcTextSize(label);
        dl.AddText(pos + (new Vector2(ButtonSize) - ts) / 2f, ImGui.ColorConvertFloat4ToU32(textCol), label);

        // Pill on the far left edge: tall when selected, medium on hover, a dot when unread.
        var pillH = selected ? 40f : hovered ? 20f : unread > 0 ? 8f : 0f;
        if (pillH > 0)
        {
            var cy = basePos.Y + ButtonSize / 2f;
            dl.AddRectFilled(new Vector2(start.X, cy - pillH / 2f), new Vector2(start.X + 4f, cy + pillH / 2f),
                ImGui.ColorConvertFloat4ToU32(White), 2f, ImDrawFlags.RoundCornersRight);
        }

        // Red unread badge, bottom right, cut out of the rail colour like Discord's.
        if (unread > 0)
        {
            var text = unread > 99 ? "99+" : unread.ToString();
            var tsz = ImGui.CalcTextSize(text);
            var w = MathF.Max(18f, tsz.X + 10f);
            var br = pos + new Vector2(ButtonSize + 2f, ButtonSize + 2f);
            var tl = br - new Vector2(w, 18f);
            dl.AddRectFilled(tl - new Vector2(3), br + new Vector2(3), ImGui.ColorConvertFloat4ToU32(RailBg), 12f);
            dl.AddRectFilled(tl, br, ImGui.ColorConvertFloat4ToU32(BadgeRed), 9f);
            dl.AddText(tl + new Vector2((w - tsz.X) / 2f, (18f - tsz.Y) / 2f), ImGui.ColorConvertFloat4ToU32(White), text);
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

        var green = Rgb(0x23A55A);
        dl.AddRectFilled(pos, pos + new Vector2(ButtonSize), ImGui.ColorConvertFloat4ToU32(hovered ? green : IdleButton),
            hovered ? 15f : ButtonSize / 2f);

        using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
        {
            var s = icon.ToIconString();
            var ts = ImGui.CalcTextSize(s);
            dl.AddText(pos + (new Vector2(ButtonSize) - ts) / 2f, ImGui.ColorConvertFloat4ToU32(hovered ? White : green), s);
        }

        if (hovered)
            ImGui.SetTooltip(tooltip);

        ImGui.SetCursorScreenPos(new Vector2(start.X, pos.Y + ButtonSize + ImGui.GetStyle().ItemSpacing.Y));
        ImGui.Dummy(Vector2.Zero);
        return clicked;
    }

    private static void RailSeparator()
    {
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var cx = p.X + RailWidth / 2f;
        dl.AddRectFilled(new Vector2(cx - 16, p.Y), new Vector2(cx + 16, p.Y + 2), ImGui.ColorConvertFloat4ToU32(Rgb(0x35363C)), 1f);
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
        ImGui.TextColored(TextMuted, "World is optional for people on your home world.");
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

        var inputHeight = ImGui.GetFrameHeight() + 24f;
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
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        dl.AddRectFilled(p, p + new Vector2(w, HeaderHeight), ImGui.ColorConvertFloat4ToU32(HeaderBg));
        dl.AddLine(p + new Vector2(0, HeaderHeight), p + new Vector2(w, HeaderHeight), ImGui.ColorConvertFloat4ToU32(RailBg), 1f);

        var textY = (HeaderHeight - ImGui.GetTextLineHeight()) / 2f;
        ImGui.SetCursorScreenPos(p + new Vector2(16, textY));

        if (thread != null)
        {
            ImGui.TextColored(TextMuted, "@");
            ImGui.SameLine(0, 6);
            ImGui.TextColored(Channels.TellColor, thread.Name);
            if (!string.IsNullOrEmpty(thread.World))
            {
                ImGui.SameLine(0, 8);
                ImGui.TextColored(TextMuted, thread.World);
            }

            // Right-aligned actions.
            var pinLabel = IsWhisperPinned(thread.Key) ? "Unpin" : "Pin";
            var bw = ImGui.CalcTextSize(pinLabel).X + ImGui.CalcTextSize("Close").X + ImGui.GetStyle().FramePadding.X * 4 + 8 + 16;
            ImGui.SetCursorScreenPos(p + new Vector2(w - bw, (HeaderHeight - ImGui.GetFrameHeight()) / 2f));
            if (ImGui.SmallButton(pinLabel))
                TogglePin(thread.Key);
            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton("Close"))
                Store.CloseThread(thread.Key);
        }
        else
        {
            var def = Channels.Get(view.Channel!.Value);
            ImGui.TextColored(TextMuted, "#");
            ImGui.SameLine(0, 6);
            ImGui.TextColored(TextNormal, def.Name.ToLowerInvariant().Replace(' ', '-'));
            if (def.Id == ChannelId.General)
            {
                ImGui.SameLine(0, 12);
                ImGui.TextColored(TextMuted, "everything, in one place");
            }
        }

        ImGui.SetCursorScreenPos(p + new Vector2(0, HeaderHeight + 1));
    }

    private void DrawMessages(IReadOnlyList<ChatEntry> messages, bool showChannelTag)
    {
        if (messages.Count == 0)
        {
            ImGui.TextColored(TextMuted, "Nothing here yet.");
            return;
        }

        ChatEntry? prev = null;
        for (var i = 0; i < messages.Count; i++)
        {
            var e = messages[i];
            var startsGroup = !Config.GroupMessages || prev == null || prev.Sender != e.Sender || prev.Type != e.Type ||
                              (e.Time - prev.Time).TotalMinutes > 5 || string.IsNullOrEmpty(e.Sender);
            prev = e;

            ImGui.PushID(i);
            if (startsGroup)
            {
                if (i > 0)
                    ImGui.Dummy(new Vector2(0, 4));
                DrawGroupHeader(e, showChannelTag);
            }

            if (!string.IsNullOrEmpty(e.Sender))
            {
                ImGui.PushStyleColor(ImGuiCol.Text, e.Type == Dalamud.Game.Text.XivChatType.TellOutgoing || e.Type == Dalamud.Game.Text.XivChatType.TellIncoming
                    ? Channels.TellColor : TextNormal);
                ImGui.TextWrapped(e.Text);
                ImGui.PopStyleColor();
                MessageContextMenu(e);
            }
            ImGui.PopID();
        }

        DrawMessageContextPopup();
    }

    private void DrawGroupHeader(ChatEntry e, bool showChannelTag)
    {
        var color = Channels.ColorFor(e.Type);

        if (showChannelTag)
        {
            var tag = ChannelTag(e);
            if (tag != null)
            {
                ImGui.TextColored(color, tag);
                ImGui.SameLine(0, 6);
            }
        }

        if (string.IsNullOrEmpty(e.Sender))
        {
            // System-style line: no author, the text itself is the "header".
            if (Config.ShowTimestamps)
            {
                ImGui.TextColored(TextMuted, FormatTime(e.Time));
                ImGui.SameLine(0, 8);
            }
            ImGui.PushStyleColor(ImGuiCol.Text, color);
            ImGui.TextWrapped(e.Text);
            ImGui.PopStyleColor();
            MessageContextMenu(e);
            return;
        }

        var name = e.Outgoing ? $"{e.Sender}  >>  {e.Target}" : e.Sender;
        ImGui.TextColored(color, name);
        if (ImGui.IsItemClicked(ImGuiMouseButton.Left) && !e.Outgoing && !string.IsNullOrEmpty(e.SenderWorld))
            OpenWhisper($"{e.Sender}@{e.SenderWorld}");
        if (ImGui.IsItemHovered() && !string.IsNullOrEmpty(e.SenderWorld))
            ImGui.SetTooltip($"{e.Sender} · {e.SenderWorld}\nClick to whisper");

        if (Config.ShowTimestamps)
        {
            ImGui.SameLine(0, 8);
            ImGui.TextColored(TextMuted, FormatTime(e.Time));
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
            if (ImGui.MenuItem("Copy text"))
                ImGui.SetClipboardText(e.Text);
            if (!string.IsNullOrEmpty(e.Sender) && ImGui.MenuItem("Copy name"))
                ImGui.SetClipboardText(e.Sender);
            if (!string.IsNullOrEmpty(e.Sender) && !string.IsNullOrEmpty(e.SenderWorld) && !e.Outgoing &&
                ImGui.MenuItem($"Whisper {e.Sender}"))
                OpenWhisper($"{e.Sender}@{e.SenderWorld}");
        }
        ImGui.EndPopup();
    }

    private void DrawInput(ViewKey view, WhisperThread? thread)
    {
        var def = view.Channel.HasValue ? Channels.Get(view.Channel.Value) : null;
        var canSend = thread != null || def?.SendPrefix != null;

        string hint;
        if (thread != null) hint = $"Message @{thread.Name}";
        else if (def!.Id == ChannelId.General) hint = "Message your active game channel, or type a /command";
        else if (def.SendPrefix != null) hint = $"Message #{def.Name.ToLowerInvariant().Replace(' ', '-')}";
        else hint = "You can't send messages here — type a /command or pick another channel";

        ImGui.SetCursorPos(ImGui.GetCursorPos() + new Vector2(16, 6));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, InputBg);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 8f);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(12, 8));
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - 16);

        if (refocusInput)
        {
            ImGui.SetKeyboardFocusHere();
            refocusInput = false;
        }

        var submitted = ImGui.InputTextWithHint("##chatinput", hint, ref input, ChatSender.MaxBytes,
            ImGuiInputTextFlags.EnterReturnsTrue);

        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor();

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

    private static Vector4 Rgb(uint rgb) =>
        new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);

    /// <summary>Dark text on bright fills, white text on dark ones.</summary>
    private static Vector4 ReadableOn(Vector4 bg)
    {
        var lum = 0.299f * bg.X + 0.587f * bg.Y + 0.114f * bg.Z;
        return lum > 0.6f ? Rgb(0x1E1F22) : White;
    }
}
