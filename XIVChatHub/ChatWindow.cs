using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace XIVChatHub;

public sealed unsafe class ChatWindow : Window
{
    public const float RailMin = 56f;
    public const float RailMax = 280f;
    public const float RailCompact = 72f;
    public const float RailWide = 180f;
    /// <summary>At this width and above the bar shows named rows instead of icon buttons.</summary>
    private const float WideThreshold = 110f;

    private float RailWidth => Math.Clamp(Config.RailWidth, RailMin, RailMax);
    private bool WideRail => RailWidth >= WideThreshold;
    /// <summary>Icon button size in the narrow bar.</summary>
    private float ButtonSize => Math.Clamp(RailWidth - 24f, 32f, 48f);
    private const float RowHeight = 36f;
    private const float ShakeDurationMs = 700f;
    private const long ReShakeIntervalMs = 5000;

    private readonly Plugin plugin;
    private Configuration Config => plugin.Config;
    private Theme T => fadedTheme ?? plugin.Config.Theme;

    // ---- fading when idle (like the game's log window)
    private Theme? fadedTheme;
    private float fadeAmount = 1f;   // 1 = fully shown
    private bool fadeAlphaPushed;
    private bool hoveredLastFrame;
    private long lastInteractTick = Environment.TickCount64;

    private void UpdateFade()
    {
        fadedTheme = null;
        if (Config.FadeMode == FadeMode.Off)
        {
            fadeAmount = 1f;
            return;
        }
        var now = Environment.TickCount64;
        if (IsTyping || hoveredLastFrame || refocusInput || ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel))
            lastInteractTick = now;
        var lastActive = Math.Max(lastInteractTick, Store.LastAddTick);
        var awake = now - lastActive < Math.Max(1f, Config.FadeAfterSeconds) * 1000f;
        var target = awake ? 1f : Math.Clamp(Config.FadeOpacity, 0f, 1f);
        var dt = ImGui.GetIO().DeltaTime;
        fadeAmount += (target - fadeAmount) * Math.Min(1f, dt * (awake ? 12f : 3f));
        if (fadeAmount > 0.995f)
        {
            fadeAmount = 1f;
            return;
        }
        if (Config.FadeMode == FadeMode.Backgrounds)
        {
            var t = plugin.Config.Theme.Clone();
            Vector4 F(Vector4 c) => c with { W = c.W * fadeAmount };
            t.RailBackground = F(t.RailBackground);
            t.MainBackground = F(t.MainBackground);
            t.HeaderBackground = F(t.HeaderBackground);
            t.InputBackground = F(t.InputBackground);
            t.Divider = F(t.Divider);
            t.ButtonIdle = F(t.ButtonIdle);
            fadedTheme = t;
        }
    }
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
    private int pendingCursorAt = -1;   // put the cursor here (raw char index) when the box next focuses
    private bool pendingSelectAll;
    private int selRawStart, selRawEnd; // current selection in the box (raw char indices)
    private (int Start, int End) menuSel;  // selection when the right-click menu opened

    // Slash-command autocomplete.
    private List<CommandSuggestion> suggestions = [];
    private string suggestionQuery = "";
    private int suggestionIndex;
    private int suggestionScroll;
    private bool suggestionsHovered;
    private string? dismissedQuery;

    // Spell check: the word that was right-clicked and its suggestions.
    private SpellToken? spellTarget;
    private List<string> spellSuggestions = [];
    private bool openSpellMenu;

    public ChatWindow(Plugin plugin) : base("XIVChatHub###XIVChatHubMain")
    {
        this.plugin = plugin;
        Flags = BaseFlags;
        Size = new Vector2(720, 420);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(360, 220), MaximumSize = new Vector2(4000, 4000) };
        // Escape shouldn't close a chat window you're typing in.
        RespectCloseHotkey = false;
        inputCallback = OnInputCallback;

        // No title bar: moving, locking, settings and closing live in the bottom-left corner.
        AllowPinning = false;
        AllowClickthrough = false;
    }

    private const ImGuiWindowFlags BaseFlags =
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse |
        ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;

    // Window position this frame, and whether the Move handle is being dragged.
    private Vector2 windowPos;
    private bool movingWindow;

    public void ToggleLock()
    {
        Config.LockWindow = !Config.LockWindow;
        Config.Save();
    }

    /// <summary>True while the message box has keyboard focus (as of the last frame).</summary>
    public bool IsTyping { get; private set; }

    /// <summary>
    /// Puts something from the Command Guide into the message box. A command replaces any command
    /// already at the start ("hello" → "/p hello"); a text tag like &lt;t&gt; is added at the end.
    /// </summary>
    public void InsertText(string text, bool isCommand)
    {
        input = Logical(input);
        if (isCommand)
        {
            var rest = input;
            if (rest.StartsWith('/'))
            {
                var space = rest.IndexOf(' ');
                rest = space < 0 ? "" : rest[(space + 1)..];
            }
            input = text + " " + rest.TrimStart();
        }
        else
        {
            input = input.Length == 0 || input.EndsWith(' ') ? input + text : input + " " + text;
        }

        dismissedQuery = input; // don't pop the suggestion list over it
        IsOpen = true;
        refocusInput = true;
    }

    /// <summary>Called when the game tried to open its own chat box: type here instead.</summary>
    public void TakeOverInput(string typed)
    {
        IsOpen = true;

        if (IsTyping)
        {
            // You were already typing here. The game grabbed a keystroke too (usually "/").
            // If our box also got it, skip it; if only the game got it, add it at the cursor.
            if (!string.IsNullOrEmpty(typed) && !JustTyped(typed))
                lock (pendingInsertLock) pendingInsert += typed;
            return;
        }

        if (!string.IsNullOrEmpty(typed))
            input += typed;
        refocusInput = true;
        if (!Config.StayBehindOtherWindows)
            BringToFront();
    }

    // Characters the message box itself received recently (to tell whether a key the game
    // grabbed reached us too).
    private readonly Queue<(char C, long Tick)> recentChars = new();
    private readonly Lock pendingInsertLock = new();
    private string pendingInsert = "";

    private bool JustTyped(string typed)
    {
        var now = Environment.TickCount64;
        lock (recentChars)
        {
            while (recentChars.Count > 0 && now - recentChars.Peek().Tick > 400)
                recentChars.Dequeue();
            // Every character the game got must have just been typed here too.
            var recent = recentChars.Select(x => x.C).ToList();
            foreach (var c in typed)
            {
                var i = recent.IndexOf(c);
                if (i < 0) return false;
                recent.RemoveAt(i);
            }
            return true;
        }
    }

    // ALL can be set to send tells to one person (like the game's tell channel), so you can
    // whisper while still seeing everything.
    private string? allTellTarget;

    /// <summary>Send tells to this person from ALL (switches to ALL if needed).</summary>
    public void TellFromAll(string key)
    {
        allTellTarget = key;
        if (Store.Selected.Channel != ChannelId.General)
            Store.Select(ViewKey.Of(ChannelId.General));
        IsOpen = true;
        refocusInput = true;
    }

    private static string ShortName(string key)
    {
        var at = key.IndexOf('@');
        return at < 0 ? key : key[..at];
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

        plugin.ChatFont.Ensure(Config.TextSizePx, Config.ChatFont);

        // Locked: no moving, no resizing.
        Flags = Config.LockWindow ? BaseFlags | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize : BaseFlags;

        // Like the game's own chat log: stay underneath other windows (Lifestream's buttons and
        // the like) even while you're typing or clicking in it.
        if (Config.StayBehindOtherWindows)
            Flags |= ImGuiWindowFlags.NoBringToFrontOnFocus;

        // Finished dragging with the Move handle: let ImGui own the position again.
        if (!movingWindow)
            Position = null;

        // Sit exactly where the game's chat log is (HUD Layout), at its size.
        if (Config.FollowHudLayout && !movingWindow && GameLinks.ChatLogRect() is { } hud)
        {
            Position = ImGui.GetMainViewport().Pos + hud.Pos;
            PositionCondition = ImGuiCond.Always;
            Size = hud.Size / Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
            SizeCondition = ImGuiCond.Always;
        }
        else if (SizeCondition == ImGuiCond.Always)
        {
            SizeCondition = ImGuiCond.FirstUseEver;
        }

        UpdateFade();
        rpColorsOn = Config.RoleplayColors;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, T.MainBackground);
        var altSeeThrough = ImGui.GetIO().KeyAlt && GameLinks.ItemTooltipShowing;
        if (altSeeThrough || (Config.FadeMode == FadeMode.Everything && fadeAmount < 1f))
        {
            var alpha = Config.FadeMode == FadeMode.Everything ? Math.Max(0.02f, fadeAmount) : 1f;
            if (altSeeThrough) alpha = Math.Min(alpha, 0.45f);
            ImGui.PushStyleVar(ImGuiStyleVar.Alpha, alpha);
            fadeAlphaPushed = true;
        }
    }

    /// <summary>Not before you're in the game and its chat log has shown up.</summary>
    public override bool DrawConditions() => plugin.ChatReady;

    public override void PostDraw()
    {
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();
        if (fadeAlphaPushed)
        {
            ImGui.PopStyleVar();
            fadeAlphaPushed = false;
        }
        LetGameWindowsShowOnTop();
    }

    // ------------------------------------------------------------------ game windows on top

    // Where the chat was last frame (screen coordinates), and its ImGui window.
    private Vector2 lastWinMin, lastWinMax;
    private ImGuiWindow* chatRootWindow;

    /// <summary>
    /// Plugins are drawn over the whole game UI, so the game's map, inventory etc. would sit under
    /// the chat. To put them "in front": cut their rectangles out of everything the chat drew this
    /// frame, and let the mouse through there.
    /// </summary>
    private void LetGameWindowsShowOnTop()
    {
        if (!Config.GameWindowsOnTop || chatRootWindow == null || lastWinMax == Vector2.Zero)
            return;

        List<(Vector2 Min, Vector2 Max, string Name)> holes;
        // Holding Alt over the game's item tooltip: the chat goes see-through instead of leaving a gap.
        try { holes = GameWindows.Overlapping(lastWinMin, lastWinMax, includeTooltips: !ImGui.GetIO().KeyAlt); }
        catch { return; }

        var mouse = ImGui.GetMousePos();
        (Vector2 Min, Vector2 Max)? mouseHole = null;
        foreach (var h in holes)
            if (mouse.X >= h.Min.X && mouse.X < h.Max.X && mouse.Y >= h.Min.Y && mouse.Y < h.Max.Y)
            {
                mouseHole = (h.Min, h.Max);
                break;
            }

        var ctx = ImGui.GetCurrentContext();
        ref var windows = ref ctx.Windows;
        for (var i = 0; i < windows.Size; i++)
        {
            var w = windows[i];
            if (w.IsNull || w.Handle->RootWindow != chatRootWindow || w.Handle->Active == 0)
                continue;

            if (holes.Count > 0)
                CutHoles(w.Handle->DrawList, holes);

            // The mouse is over a game window: let the click/scroll go to the game.
            if (mouseHole is { } mh)
                ImGuiP.SetWindowHitTestHole(w, mh.Min, mh.Max - mh.Min);
            else
                w.Handle->HitTestHoleSize = default;
        }
    }

    /// <summary>Removes the hole rectangles from every draw command's clip rectangle.</summary>
    private static void CutHoles(ImDrawList* list, List<(Vector2 Min, Vector2 Max, string Name)> holes)
    {
        if (list == null)
            return;
        var dl = new ImDrawListPtr(list);
        ref var cmds = ref dl.CmdBuffer;
        var n = cmds.Size;
        if (n == 0)
            return;

        var original = new ImDrawCmd[n];
        for (var i = 0; i < n; i++)
            original[i] = cmds[i];

        var result = new List<ImDrawCmd>(n + 8);
        var pieces = new List<Vector4>(8);
        var next = new List<Vector4>(8);
        foreach (var cmd in original)
        {
            if (cmd.UserCallback != null)
            {
                result.Add(cmd);
                continue;
            }

            pieces.Clear();
            pieces.Add(cmd.ClipRect);
            foreach (var h in holes)
            {
                next.Clear();
                foreach (var r in pieces)
                    Subtract(r, h.Min, h.Max, next);
                (pieces, next) = (next, pieces);
                if (pieces.Count == 0)
                    break;
            }

            foreach (var r in pieces)
            {
                var c = cmd;
                c.ClipRect = r;
                result.Add(c);
            }
        }

        if (result.Count == 0)
        {
            // Everything is covered: keep one empty command so the list stays valid.
            var c = original[0];
            c.ElemCount = 0;
            result.Add(c);
        }

        cmds.Resize(result.Count);
        for (var i = 0; i < result.Count; i++)
            cmds.Ref(i) = result[i];
    }

    /// <summary>Rectangle r (x1, y1, x2, y2) minus a hole, as up to four rectangles.</summary>
    private static void Subtract(Vector4 r, Vector2 hMin, Vector2 hMax, List<Vector4> output)
    {
        if (hMin.X >= r.Z || hMax.X <= r.X || hMin.Y >= r.W || hMax.Y <= r.Y)
        {
            output.Add(r);
            return;
        }
        if (hMin.Y > r.Y) output.Add(new Vector4(r.X, r.Y, r.Z, hMin.Y));             // above
        if (hMax.Y < r.W) output.Add(new Vector4(r.X, hMax.Y, r.Z, r.W));             // below
        var top = MathF.Max(r.Y, hMin.Y);
        var bottom = MathF.Min(r.W, hMax.Y);
        if (hMin.X > r.X) output.Add(new Vector4(r.X, top, hMin.X, bottom));          // left
        if (hMax.X < r.Z) output.Add(new Vector4(hMax.X, top, r.Z, bottom));          // right
    }

    public override void Draw()
    {
        TrackAway();
        lastWinMin = ImGui.GetWindowPos();
        lastWinMax = lastWinMin + ImGui.GetWindowSize();
        hoveredLastFrame = ImGui.IsMouseHoveringRect(lastWinMin, lastWinMax, false) &&
                           ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByPopup);
        chatRootWindow = ImGuiP.GetCurrentWindow().Handle;
        lock (Store.Lock)
        {
            // Whatever is on screen counts as read.
            Store.MarkRead(Store.Selected);
            if (Store.Selected.Pad is { } viewingPad)
                plugin.Pads.MarkRead(viewingPad);
            if (Store.Selected != lastView)
            {
                SaveDraft(lastView);
                lastViewedAt[lastView] = DateTime.Now;
                newSince = lastViewedAt.TryGetValue(Store.Selected, out var seen) ? seen : null;
                lastView = Store.Selected;
                LoadDraft(lastView);
                RememberView(lastView);
                scrollToBottom = true;
                refocusInput = true;
            }
            AutosavePadDraft();

            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, WideRail ? 4 : 8));
            DrawRail();
            ImGui.PopStyleVar();

            ImGui.SameLine(0, 0);
            DrawRailSplitter();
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
        windowPos = ImGui.GetWindowPos();

        ImGui.PushStyleColor(ImGuiCol.ChildBg, T.RailBackground);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var railOpen = ImGui.BeginChild("##rail", new Vector2(RailWidth, 0), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        ImGui.PopStyleVar();
        if (railOpen)
        {
            // Channels and whispers scroll; the control strip below stays put.
            var footerH = FooterHeight();
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(0, 10));
            if (ImGui.BeginChild("##railitems", new Vector2(RailWidth, -footerH), false,
                    ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.AlwaysUseWindowPadding))
                DrawRailItems();
            ImGui.EndChild();
            ImGui.PopStyleVar();

            DrawRailFooter(footerH);
        }
        ImGui.EndChild();
        ImGui.PopStyleColor();
    }

    private void DrawRailItems()
    {
        {
            foreach (var def in Channels.All)
            {
                if (def.Id != ChannelId.General)
                    DrawFeedButtonsOnce();
                if (!ShouldShowChannel(def.Id))
                    continue;

                var view = ViewKey.Of(def.Id);
                var selected = Store.Selected == view;
                var unread = def.Id == ChannelId.General ? 0 : Store.Unread(def.Id);
                var muted = Config.IsMuted(def.Id);
                var shown = LinkshellNames.Display(def);
                var label = WideRail ? (def.Id == ChannelId.General ? "ALL" : shown) : def.Short;
                var tipName = shown == def.Name ? def.Name : $"{shown} ({def.Name})";
                var r = RailButton($"ch{def.Id}", label, muted ? $"{tipName} (muted)" : tipName,
                    T.ChannelColor(def.Id), selected, unread, false, 0, muted, Store.Mentions(def.Id),
                    greyed: GposeGreyed(channel: def.Id), draft: HasDraft(view));

                if (r.Clicked)
                    Store.Select(view);
                if (r.RightClicked)
                    ImGui.OpenPopup($"ctx_ch{def.Id}");
                if (ImGui.BeginPopup($"ctx_ch{def.Id}"))
                {
                    if (ImGui.MenuItem("Pop out into its own window"))
                        plugin.OpenPopout(view);
                    if (def.Id == ChannelId.General && ImGui.MenuItem("New feed (your own filtered ALL)"))
                        CreateFeed();
                    if (ImGui.MenuItem("Mark as read"))
                        Store.MarkRead(view);
                    if (def.Id is not ChannelId.General and not ChannelId.System and not ChannelId.Battle &&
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
                var r = RailButton($"dm{t.Key}", WhisperLabel(t), dmMuted ? $"{tooltip} (muted)" : tooltip, accent,
                    selected, t.Unread, alert, t.AlertTick, dmMuted, dragKey: t.Key, greyed: GposeGreyed(whisper: true),
                    draft: HasDraft(view));

                if (r.Clicked)
                    Store.Select(view);
                if (r.RightClicked)
                    ImGui.OpenPopup($"ctx_dm{t.Key}");
                if (ImGui.BeginPopup($"ctx_dm{t.Key}"))
                {
                    if (ImGui.MenuItem("Pop out into its own window"))
                        plugin.OpenPopout(ViewKey.OfWhisper(t.Key));
                    var pinned = IsWhisperPinned(t.Key);
                    if (ImGui.MenuItem(pinned ? "Unpin" : "Pin (keep after restart)"))
                        TogglePin(t.Key);
                    var idx = Store.WhisperOrder.IndexOf(t);
                    var last = Store.WhisperOrder.Count - 1;
                    if (ImGui.BeginMenu("Move", last > 0))
                    {
                        if (ImGui.MenuItem("Up", "", false, idx > 0)) Store.MoveThread(t.Key, idx - 1);
                        if (ImGui.MenuItem("Down", "", false, idx < last)) Store.MoveThread(t.Key, idx + 1);
                        if (ImGui.MenuItem("To the top", "", false, idx > 0)) Store.MoveThread(t.Key, 0);
                        if (ImGui.MenuItem("To the bottom", "", false, idx < last)) Store.MoveThread(t.Key, last);
                        ImGui.TextDisabled("Tip: you can also drag buttons.");
                        ImGui.EndMenu();
                    }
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
                    if (ImGui.BeginMenu("Nickname"))
                    {
                        NicknameEditor(t);
                        ImGui.EndMenu();
                    }
                    if (ImGui.MenuItem("Close conversation"))
                    {
                        Store.CloseThread(t.Key);
                        DiscardDraft(ViewKey.OfWhisper(t.Key));
                    }
                    ImGui.EndPopup();
                }
            }

            // A whisper button was dropped on another: take its place.
            if (pendingMove is { } move)
            {
                pendingMove = null;
                var target = Store.Thread(move.To);
                if (target != null)
                    Store.MoveThread(move.From, Store.WhisperOrder.IndexOf(target));
            }
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
                draggingWhisper = null;

            DrawPadButtons();

        }
    }

    // ------------------------------------------------------------------ bottom-left control strip

    private const float FooterIcon = 28f;
    private const float FooterGap = 6f;
    private const int FooterButtons = 6;

    private int FooterColumns => Math.Max(1, (int)((RailWidth - 12f + FooterGap) / (FooterIcon + FooterGap)));

    private const float GuideRowHeight = 30f;

    private const float FooterToggleHeight = 18f;

    private float FooterHeight()
    {
        if (Config.FooterCollapsed)
            return FooterToggleHeight + 6f;
        var rows = (int)Math.Ceiling(FooterButtons / (float)Math.Min(FooterButtons, FooterColumns));
        return FooterToggleHeight + (GuideRowHeight + 6f) * 4 + 8f + rows * FooterIcon + (rows - 1) * FooterGap + 16f;
    }

    /// <summary>The little arrow strip at the top of the footer: hide / show the buttons below it.</summary>
    private void DrawFooterToggle(Vector2 p)
    {
        var dl = ImGui.GetWindowDrawList();
        var size = new Vector2(RailWidth, FooterToggleHeight);
        ImGui.SetCursorScreenPos(p);
        var clicked = ImGui.InvisibleButton("##footertoggle", size);
        var hovered = ImGui.IsItemHovered();
        if (hovered)
            dl.AddRectFilled(p, p + size, U32(T.ButtonIdle with { W = 0.6f }));
        using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
        {
            var s = (Config.FooterCollapsed ? FontAwesomeIcon.ChevronUp : FontAwesomeIcon.ChevronDown).ToIconString();
            var ts = ImGui.CalcTextSize(s) * 0.75f;
            dl.AddText(ImGui.GetFont(), ImGui.GetFontSize() * 0.75f, p + (size - ts) / 2f, U32(hovered ? T.HeaderText : T.MutedText), s);
        }
        if (hovered)
            ImGui.SetTooltip(Config.FooterCollapsed
                ? "Show the Command Guide, Notebook and buttons"
                : "Tuck the Command Guide, Notebook and buttons away");
        if (clicked)
        {
            Config.FooterCollapsed = !Config.FooterCollapsed;
            Config.Save();
        }
    }

    /// <summary>Move · Lock · Settings · Help · Close, anchored to the bottom-left of the window.</summary>
    private void DrawRailFooter(float height)
    {
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var footerStart = p;
        dl.AddRectFilled(p, p + new Vector2(RailWidth, height), U32(T.HeaderBackground with { W = 1f }));
        dl.AddLine(p, p + new Vector2(RailWidth, 0), U32(T.Divider), 1f);

        DrawFooterToggle(p);
        if (Config.FooterCollapsed)
        {
            ImGui.SetCursorScreenPos(p + new Vector2(0, height));
            return;
        }
        p += new Vector2(0, FooterToggleHeight);

        // New whisper / New pad.
        var rowSize = new Vector2(RailWidth - 12f, GuideRowHeight);
        if (DrawFooterWideButton("##newdm_f", p + new Vector2(6f, 4f), rowSize, FontAwesomeIcon.Plus, WideRail ? "New whisper" : "Whisper",
                false, "Start a whisper"))
        {
            newWhisperTarget = string.Empty;
            ImGui.OpenPopup("##newdm");
        }
        DrawNewWhisperPopup();
        if (DrawFooterWideButton("##newpad_f", p + new Vector2(6f, 4f + GuideRowHeight + 6f), rowSize, FontAwesomeIcon.UserFriends,
                WideRail ? "New pad" : "Pad", false,
                "New pad: follow a group of people and see everything they say (adds your current target)"))
            NewPadFromTarget();

        // A thin line between the "new" buttons and the tools.
        var lineY = p.Y + 4f + (GuideRowHeight + 6f) * 2 + 1f;
        dl.AddLine(new Vector2(p.X + 10f, lineY), new Vector2(p.X + RailWidth - 10f, lineY), U32(T.Divider), 1f);
        p += new Vector2(0, (GuideRowHeight + 6f) * 2 + 6f);

        // Command Guide: every command and text tag, by category.
        DrawGuideButton(p + new Vector2(6f, 8f), new Vector2(RailWidth - 12f, GuideRowHeight));
        DrawNotesButton(p + new Vector2(6f, 8f + GuideRowHeight + 6f), new Vector2(RailWidth - 12f, GuideRowHeight));

        var cols = Math.Min(FooterButtons, FooterColumns);
        var rowW = cols * FooterIcon + (cols - 1) * FooterGap;
        var origin = p + new Vector2((RailWidth - rowW) / 2f, 8f + (GuideRowHeight + 6f) * 2 + 2f);

        Vector2 Slot(int i) => origin + new Vector2(i % cols * (FooterIcon + FooterGap), i / cols * (FooterIcon + FooterGap));

        var locked = Config.LockWindow;

        // Move: drag to reposition the window (there's no title bar to grab).
        var move = FooterButton("move", Slot(0), FontAwesomeIcon.ArrowsAlt,
            locked ? "Locked. Unlock to move the window." : "Drag to move the window", disabled: locked);
        if (!locked && move.Active)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            var delta = ImGui.GetIO().MouseDelta;
            if (delta != Vector2.Zero || movingWindow)
            {
                Position = windowPos + delta;
                PositionCondition = ImGuiCond.Always;
            }
            movingWindow = true;
        }
        else
        {
            movingWindow = false;
        }

        if (FooterButton("lock", Slot(1), locked ? FontAwesomeIcon.Lock : FontAwesomeIcon.LockOpen,
                locked ? "Locked: click to allow moving and resizing" : "Lock the window in place",
                highlight: locked).Clicked)
            ToggleLock();

        if (FooterButton("settings", Slot(2), FontAwesomeIcon.Cog, "Settings").Clicked)
            plugin.SettingsWindow.Toggle();

        if (FooterButton("help", Slot(3), FontAwesomeIcon.QuestionCircle, "Help: how to change colours, set up pads, and more",
                highlight: plugin.HelpWindow.IsOpen).Clicked)
            plugin.HelpWindow.Toggle();

        if (FooterButton("dnd", Slot(4), FontAwesomeIcon.Moon,
                Config.DoNotDisturb ? "Do Not Disturb is on: no sounds, pop-ups or flashing. Click to turn it off."
                                    : "Do Not Disturb: no sounds, pop-ups or flashing (right-click for options)",
                highlight: Config.DoNotDisturb).Clicked)
        {
            Config.DoNotDisturb = !Config.DoNotDisturb;
            Config.Save();
        }
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            ImGui.OpenPopup("##dndopts");
        if (ImGui.BeginPopup("##dndopts"))
        {
            var dnd = Config.DoNotDisturb;
            if (ImGui.Checkbox("Do Not Disturb", ref dnd)) { Config.DoNotDisturb = dnd; Config.Save(); }
            var lt = Config.DndLetTellsThrough;
            if (ImGui.Checkbox("Still let tells through", ref lt)) { Config.DndLetTellsThrough = lt; Config.Save(); }
            var la = Config.DndLetAlertsThrough;
            if (ImGui.Checkbox("Still let alert words through", ref la)) { Config.DndLetAlertsThrough = la; Config.Save(); }
            var ar = Config.AwayReplyEnabled;
            if (ImGui.Checkbox("Answer tells automatically:", ref ar)) { Config.AwayReplyEnabled = ar; Config.Save(); }
            var msg = Config.AwayReply;
            ImGui.SetNextItemWidth(300);
            if (ImGui.InputText("##awayreply", ref msg, 400)) Config.AwayReply = msg;
            if (ImGui.IsItemDeactivatedAfterEdit()) Config.Save();
            ImGui.TextColored(T.MutedText, "Once per person every 15 minutes, only while Do Not Disturb is on.");
            ImGui.EndPopup();
        }

        if (FooterButton("close", Slot(5), FontAwesomeIcon.Times, "Close XIVChatHub (reopen with /xivchathub)").Clicked)
            IsOpen = false;

        ImGui.SetCursorScreenPos(footerStart + new Vector2(0, height));
    }

    private void DrawNotesButton(Vector2 pos, Vector2 size)
    {
        if (DrawFooterWideButton("##notes", pos, size, FontAwesomeIcon.StickyNote, WideRail ? "Notebook" : "Notes",
                plugin.NotesWindow.IsOpen,
                "Notebook: your own notes and saved commands (triggers, partner notes…). Click a line to use it."))
            plugin.NotesWindow.Toggle();
    }

    private bool DrawFooterWideButton(string id, Vector2 pos, Vector2 size, FontAwesomeIcon fa, string label, bool open, string tip)
    {
        var dl = ImGui.GetWindowDrawList();
        ImGui.SetCursorScreenPos(pos);
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var fill = open ? T.ActionButton : hovered ? T.ButtonIdle with { W = 1f } : T.ButtonIdle with { W = T.ButtonIdle.W * 0.6f };
        dl.AddRectFilled(pos, pos + size, U32(fill), 6f);
        var col = open ? ReadableOn(T.ActionButton) : hovered ? T.HeaderText : T.ActionButton;
        string icon;
        Vector2 iconSize;
        using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
        {
            icon = fa.ToIconString();
            iconSize = ImGui.CalcTextSize(icon);
        }
        var labelSize = ImGui.CalcTextSize(label);
        var showLabel = iconSize.X + 6f + labelSize.X <= size.X - 8f;
        var total = showLabel ? iconSize.X + 6f + labelSize.X : iconSize.X;
        var x = pos.X + (size.X - total) / 2f;
        using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
            Txt(dl, new Vector2(x, pos.Y + (size.Y - iconSize.Y) / 2f), col, icon);
        if (showLabel)
            Txt(dl, new Vector2(x + iconSize.X + 6f, pos.Y + (size.Y - labelSize.Y) / 2f), col, label);
        if (hovered)
            ImGui.SetTooltip(tip);
        return clicked;
    }

    /// <summary>Puts a whole line from the Notebook into the message box (replacing what's there).</summary>
    public void SetInputText(string text)
    {
        input = text;
        dismissedQuery = text;
        ClearPost();
        ImGuiP.ClearActiveID();
        IsOpen = true;
        refocusInput = true;
    }

    private void DrawGuideButton(Vector2 pos, Vector2 size)
    {
        var dl = ImGui.GetWindowDrawList();
        ImGui.SetCursorScreenPos(pos);
        var clicked = ImGui.InvisibleButton("##guide", size);
        var hovered = ImGui.IsItemHovered();
        var open = plugin.GuideWindow.IsOpen;

        var fill = open ? T.ActionButton : hovered ? T.ButtonIdle with { W = 1f } : T.ButtonIdle with { W = T.ButtonIdle.W * 0.6f };
        dl.AddRectFilled(pos, pos + size, U32(fill), 6f);
        var col = open ? ReadableOn(T.ActionButton) : hovered ? T.HeaderText : T.ActionButton;

        var label = WideRail ? "Command Guide" : "Guide";
        string icon;
        Vector2 iconSize;
        using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
        {
            icon = FontAwesomeIcon.BookOpen.ToIconString();
            iconSize = ImGui.CalcTextSize(icon);
        }
        var labelSize = ImGui.CalcTextSize(label);
        var showLabel = iconSize.X + 6f + labelSize.X <= size.X - 8f;
        var total = showLabel ? iconSize.X + 6f + labelSize.X : iconSize.X;
        var x = pos.X + (size.X - total) / 2f;

        using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
            Txt(dl, new Vector2(x, pos.Y + (size.Y - iconSize.Y) / 2f), col, icon);
        if (showLabel)
            Txt(dl, new Vector2(x + iconSize.X + 6f, pos.Y + (size.Y - labelSize.Y) / 2f), col, label);

        if (hovered)
            ImGui.SetTooltip("Command Guide: every chat command, emote, plugin command and text tag (<t>, <flag>…), " +
                             "with how to use them. Click one to put it in your message box.");
        if (clicked)
            plugin.GuideWindow.Toggle();
    }

    private readonly record struct FooterResult(bool Clicked, bool Active);

    private FooterResult FooterButton(string id, Vector2 pos, FontAwesomeIcon icon, string tooltip,
                                      bool disabled = false, bool highlight = false)
    {
        var dl = ImGui.GetWindowDrawList();
        ImGui.SetCursorScreenPos(pos);
        var clicked = ImGui.InvisibleButton($"##f{id}", new Vector2(FooterIcon));
        var hovered = ImGui.IsItemHovered();
        var active = ImGui.IsItemActive();

        if ((hovered || active) && !disabled)
            dl.AddRectFilled(pos, pos + new Vector2(FooterIcon), U32(T.ButtonIdle with { W = 1f }), 6f);

        var color = disabled ? T.MutedText with { W = T.MutedText.W * 0.5f }
            : highlight ? T.ActionButton
            : hovered ? T.HeaderText
            : T.MutedText;

        using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
        {
            var s = icon.ToIconString();
            var ts = ImGui.CalcTextSize(s);
            Txt(dl, pos + (new Vector2(FooterIcon) - ts) / 2f, U32(color), s);
        }

        if (hovered && !active)
            ImGui.SetTooltip(tooltip);

        return new FooterResult(clicked && !disabled, active && !disabled);
    }

    // ------------------------------------------------------------------ Ctrl+Right-click on the map

    private long lastTypingTick;
    private long flagPendingTick;
    private (uint, uint, float, float)? flagBefore;

    /// <summary>
    /// Like the game: while you're typing, Ctrl+Right-click on the map links that spot in your
    /// message. The game places its flag there; we pick that flag up and put it in the box.
    /// </summary>
    private bool rightWasDown;

    /// <summary>
    /// Called every game frame (not just when the chat draws): Ctrl+Right-click on the open map
    /// puts the flag in your message, like the game's own chat box. Read straight from Windows,
    /// because a click on the game's map doesn't reach XIVChatHub's window.
    /// </summary>
    public void WatchForFlagClick()
    {
        var down = WindowFlash.IsDown(WindowFlash.RightButton);
        var pressed = down && !rightWasDown;
        rightWasDown = down;
        if (!pressed || !WindowFlash.IsDown(WindowFlash.Control) || !GameLinks.MapOpen() || !WindowFlash.GameIsForeground())
            return;
        flagBefore = GameLinks.CurrentFlag() is { } f ? (f.Territory, f.Map, f.X, f.Y) : null;
        flagPendingTick = Environment.TickCount64;
        Plugin.Log.Debug("Ctrl+Right-click on the map: waiting for the flag");
    }

    private void HandleFlagLinking()
    {
        var now = Environment.TickCount64;
        if (IsTyping) lastTypingTick = now;
        if (flagPendingTick == 0)
            return;

        // Give the game a moment to place its flag, then put it in the box (like the game puts
        // "<flag>" in its chat box). Opens the box if you weren't typing.
        var flag = GameLinks.CurrentFlag();
        var changed = flag is { } nf && (flagBefore is not { } ob || ob != (nf.Territory, nf.Map, nf.X, nf.Y));
        if (!changed && now - flagPendingTick < 600)
            return;
        flagPendingTick = 0;
        Plugin.Log.Debug(changed ? $"Flag placed: {flag!.Value.Label}" : "Flag not readable; using <flag>");

        var piece = changed
            ? ChatLinks.Register("Flag: " + flag!.Value.Label, System.Text.Encoding.UTF8.GetBytes("<flag>"))
            : "<flag>"; // couldn't read the flag: the game fills <flag> in when you send

        // The game may have opened its own chat box with "<flag>" already (and we took it over).
        var current = Logical(input);
        var at = current.LastIndexOf("<flag>", StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
        {
            if (piece != "<flag>")
            {
                input = Wrap(current[..at] + piece + current[(at + 6)..]);
                lastHardBreaks = SoftWrap.HardBreaks(Logical(input));
                ImGuiP.ClearActiveID();
                pendingCursorEnd = true;
            }
        }
        else
        {
            InsertText(piece, isCommand: false);
        }
        IsOpen = true;
        refocusInput = true;
    }

    // ------------------------------------------------------------------ keyboard / controller

    /// <summary>Every chat on the rail, top to bottom (for Ctrl+Tab and "/xivchathub next").</summary>
    private List<ViewKey> RailOrder()
    {
        var list = new List<ViewKey> { ViewKey.Of(ChannelId.General) };
        list.AddRange(Config.Feeds.Select(f => ViewKey.OfFeed(f.Id)));
        list.AddRange(Channels.All.Where(d => d.Id != ChannelId.General && ShouldShowChannel(d.Id)).Select(d => ViewKey.Of(d.Id)));
        list.AddRange(Store.WhisperOrder.Select(t => ViewKey.OfWhisper(t.Key)));
        list.AddRange(plugin.Pads.Pads.Select(p => ViewKey.OfPad(p.Id)));
        return list;
    }

    /// <summary>Moves to the next (or previous) chat on the rail.</summary>
    public void CycleView(int step)
    {
        var list = RailOrder();
        if (list.Count == 0) return;
        var i = list.IndexOf(Store.Selected);
        i = ((i < 0 ? 0 : i + step) % list.Count + list.Count) % list.Count;
        Store.Select(list[i]);
        IsOpen = true;
    }

    /// <summary>Starts typing (for a hotbar macro / controller).</summary>
    public void FocusInput()
    {
        IsOpen = true;
        refocusInput = true;
    }

    private static readonly ChannelId[] CycleChannels =
        [ChannelId.Say, ChannelId.Party, ChannelId.FreeCompany, ChannelId.Alliance, ChannelId.Yell, ChannelId.Shout,
         ChannelId.Ls1, ChannelId.Ls2, ChannelId.Ls3, ChannelId.Ls4, ChannelId.Ls5, ChannelId.Ls6, ChannelId.Ls7, ChannelId.Ls8,
         ChannelId.Cwls1, ChannelId.Cwls2, ChannelId.Cwls3, ChannelId.Cwls4, ChannelId.Cwls5, ChannelId.Cwls6, ChannelId.Cwls7, ChannelId.Cwls8,
         ChannelId.Novice];

    /// <summary>
    /// Ctrl+Tab / Ctrl+Shift+Tab: next / previous chat on the rail.
    /// Alt+Up / Alt+Down (in ALL): cycle the game channel ALL sends to, like the game's "cycle chat mode".
    /// </summary>
    // Alt+S / Alt+P…: the channel for just the next message (the game's "temporarily switch chat mode").
    private ChannelId? tempChannel;
    private int replyCycle;
    private int lsCycle;

    private void HandleViewKeys()
    {
        if (!IsTyping) return;
        var io = ImGui.GetIO();

        // Ctrl+1…9: the lines of your pinned Notebook notes.
        if (io.KeyCtrl && !io.KeyAlt && !io.KeyShift)
            for (var n = 0; n < 9; n++)
                if (ImGui.IsKeyPressed(ImGuiKey.Key1 + n, false))
                {
                    var lines = plugin.NotesWindow.QuickLines();
                    if (n < lines.Count)
                        SetInputText(NotesWindow.Fill(lines[n]));
                    else
                        ShowInputError($"No quick line {n + 1}: pin a note in the Notebook and its lines become Ctrl+1…9.");
                    return;
                }

        // The game's chat keys, while typing in ALL (or a feed).
        if (io.KeyAlt && !io.KeyCtrl && Store.Selected.Channel == ChannelId.General && Store.Selected.Whisper == null && Store.Selected.Pad == null)
        {
            ChannelId? pick = null;
            if (ImGui.IsKeyPressed(ImGuiKey.S, false)) pick = ChannelId.Say;
            else if (ImGui.IsKeyPressed(ImGuiKey.H, false)) pick = ChannelId.Shout;
            else if (ImGui.IsKeyPressed(ImGuiKey.P, false)) pick = ChannelId.Party;
            else if (ImGui.IsKeyPressed(ImGuiKey.Y, false)) pick = ChannelId.Yell;
            else if (ImGui.IsKeyPressed(ImGuiKey.F, false)) pick = ChannelId.FreeCompany;
            else if (ImGui.IsKeyPressed(ImGuiKey.C, false)) pick = ChannelId.Alliance;
            else if (ImGui.IsKeyPressed(ImGuiKey.L, false))
            {
                var shells = Enumerable.Range(0, 8).Select(i => ChannelId.Ls1 + i).Where(Store.HasActivity).ToList();
                if (shells.Count == 0) shells.Add(ChannelId.Ls1);
                lsCycle = ((lsCycle + (io.KeyShift ? -1 : 1)) % shells.Count + shells.Count) % shells.Count;
                pick = shells[lsCycle];
            }
            else if (ImGui.IsKeyPressed(ImGuiKey.R, false))
            {
                // Reply, pressing again cycles through the people you've talked to.
                var people = Store.WhisperOrder.OrderByDescending(t => t.LastActivity).Select(t => t.Key).ToList();
                if (people.Count > 0)
                {
                    replyCycle = allTellTarget == null ? 0 : (replyCycle + 1) % people.Count;
                    tempChannel = null;
                    TellFromAll(people[replyCycle]);
                }
                return;
            }
            if (pick is { } pc)
            {
                tempChannel = tempChannel == pc ? null : pc; // press again to cancel
                return;
            }
        }
        if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.Tab, false))
        {
            CycleView(io.KeyShift ? -1 : 1);
            refocusInput = true;
            return;
        }
        if (io.KeyAlt && Store.Selected.Channel == ChannelId.General && Store.Selected.Whisper == null &&
            (ImGui.IsKeyPressed(ImGuiKey.UpArrow) || ImGui.IsKeyPressed(ImGuiKey.DownArrow)))
        {
            var step = ImGui.IsKeyPressed(ImGuiKey.DownArrow) ? 1 : -1;
            // Only channels you're actually in (seen activity), plus the everyday ones.
            var usable = CycleChannels.Where(c => c is ChannelId.Say or ChannelId.Party or ChannelId.FreeCompany or ChannelId.Yell or ChannelId.Shout ||
                                                  Store.HasActivity(c)).ToList();
            var cur = GameActiveChannel();
            var i = cur is { } c0 ? usable.IndexOf(c0) : -1;
            i = ((i + step) % usable.Count + usable.Count) % usable.Count;
            allTellTarget = null;
            SwitchChannel(usable[i], ViewKey.Of(ChannelId.General));
        }
    }

    // ------------------------------------------------------------------ feeds

    private int feedButtonsFrame = -1;
    private int? editingFeed;
    private bool openFeedEditor;

    private FeedConfig? CurrentFeed(ViewKey view) =>
        view.Feed is { } id ? Config.Feeds.FirstOrDefault(f => f.Id == id) : null;

    private void CreateFeed()
    {
        var id = Config.Feeds.Count == 0 ? 1 : Config.Feeds.Max(f => f.Id) + 1;
        var feed = new FeedConfig
        {
            Id = id,
            Name = $"Feed {id}",
            // Start from what ALL shows now.
            Shown = ChatKinds.All.Where(k => !Config.HiddenInAll!.Contains(k.Key)).Select(k => k.Key).ToHashSet(),
        };
        Config.Feeds.Add(feed);
        Config.Save();
        Store.Select(ViewKey.OfFeed(id));
        editingFeed = id;
        openFeedEditor = true;
    }

    /// <summary>Feed buttons sit right under ALL.</summary>
    private void DrawFeedButtonsOnce()
    {
        var frame = ImGui.GetFrameCount();
        if (feedButtonsFrame == frame)
            return;
        feedButtonsFrame = frame;

        foreach (var f in Config.Feeds.ToList())
        {
            var view = ViewKey.OfFeed(f.Id);
            var selected = Store.Selected == view;
            var shortName = f.Name.Length <= 3 ? f.Name.ToUpperInvariant() : f.Name[..3].ToUpperInvariant();
            var r = RailButton($"feed{f.Id}", WideRail ? f.Name : shortName, $"{f.Name} (feed)", f.Color, selected, 0, false, 0,
                draft: HasDraft(view));
            if (r.Clicked)
                Store.Select(view);
            if (r.RightClicked)
                ImGui.OpenPopup($"ctx_feed{f.Id}");
            if (ImGui.BeginPopup($"ctx_feed{f.Id}"))
            {
                if (ImGui.MenuItem("Pop out into its own window"))
                    plugin.OpenPopout(view);
                if (ImGui.MenuItem("Choose what it shows…"))
                {
                    editingFeed = f.Id;
                    openFeedEditor = true;
                }
                var name = f.Name;
                ImGui.SetNextItemWidth(180);
                if (ImGui.InputText("Name##feedname", ref name, 40))
                    f.Name = name.Length == 0 ? "Feed" : name;
                if (ImGui.IsItemDeactivatedAfterEdit()) Config.Save();
                if (ImGui.BeginMenu("Colour"))
                {
                    var c = f.Color;
                    if (ImGui.ColorPicker4($"##feedcol{f.Id}", ref c, ImGuiColorEditFlags.NoSidePreview))
                        f.Color = c;
                    if (ImGui.IsItemDeactivatedAfterEdit()) Config.Save();
                    ImGui.EndMenu();
                }
                ImGui.Separator();
                if (ImGui.MenuItem("Delete feed"))
                {
                    Config.Feeds.Remove(f);
                    if (Store.Selected.Feed == f.Id)
                        Store.Select(ViewKey.Of(ChannelId.General));
                    Config.Save();
                }
                ImGui.EndPopup();
            }
        }
        DrawFeedEditor();
    }

    private void DrawFeedEditor()
    {
        if (openFeedEditor)
        {
            ImGui.OpenPopup("##feededitor");
            openFeedEditor = false;
        }
        ImGui.SetNextWindowSizeConstraints(new Vector2(320, 200), new Vector2(520, 640));
        if (!ImGui.BeginPopup("##feededitor"))
            return;
        var f = Config.Feeds.FirstOrDefault(x => x.Id == editingFeed);
        if (f == null)
        {
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }
        ImGui.TextColored(f.Color, f.Name);
        ImGui.TextColored(T.MutedText, "Tick what this feed shows.");
        ImGui.Separator();
        var changed = false;
        foreach (var cat in ChatKinds.Categories)
        {
            var kinds = ChatKinds.All.Where(k => k.Category == cat).ToList();
            if (kinds.Count == 0) continue;
            var all = kinds.All(k => f.Shown.Contains(k.Key));
            if (ImGui.Checkbox($"{cat}##cat{cat}", ref all))
            {
                foreach (var k in kinds) { if (all) f.Shown.Add(k.Key); else f.Shown.Remove(k.Key); }
                changed = true;
            }
            ImGui.Indent();
            foreach (var k in kinds)
            {
                var on = f.Shown.Contains(k.Key);
                if (ImGui.Checkbox($"{k.Name}##k{k.Key}", ref on))
                {
                    if (on) f.Shown.Add(k.Key); else f.Shown.Remove(k.Key);
                    changed = true;
                }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("e.g. " + k.Example);
            }
            ImGui.Unindent();
        }
        var other = f.ShowOther;
        if (ImGui.Checkbox("Anything else", ref other))
        {
            f.ShowOther = other;
            changed = true;
        }
        if (changed) Config.Save();
        ImGui.EndPopup();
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

    // Whisper drag-to-reorder.
    private string? draggingWhisper;
    private (string From, string To)? pendingMove;

    /// <summary>Lets a whisper button be dragged, and accept another dropped on it.</summary>
    private void WhisperDragDrop(string key, string label)
    {
        if (ImGui.BeginDragDropSource(ImGuiDragDropFlags.None))
        {
            ImGui.SetDragDropPayload("XCH_WHISPER", ReadOnlySpan<byte>.Empty, ImGuiCond.None);
            draggingWhisper = key;
            ImGui.TextUnformatted($"Move {label}");
            ImGui.EndDragDropSource();
        }

        if (ImGui.BeginDragDropTarget())
        {
            var payload = ImGui.AcceptDragDropPayload("XCH_WHISPER", ImGuiDragDropFlags.None);
            if (payload.Handle != null && draggingWhisper != null && draggingWhisper != key)
                pendingMove = (draggingWhisper, key);
            ImGui.EndDragDropTarget();
        }
    }

    /// <summary>
    /// One button on the channel bar. Narrow bar: a Discord-server-style icon (circle that turns
    /// into a rounded square). Wide bar: a full-width row with the name, like Discord's channel list.
    /// </summary>
    private RailResult RailButton(string id, string label, string tooltip, Vector4 accent,
                                  bool selected, int unread, bool alert, long alertTick, bool muted = false,
                                  int mentions = 0, string? dragKey = null, bool shake = true, bool greyed = false,
                                  bool draft = false)
    {
        var dl = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var wide = WideRail;
        var size = wide ? new Vector2(RailWidth - 20f, RowHeight) : new Vector2(ButtonSize);
        var basePos = wide ? new Vector2(start.X + 10f, start.Y) : new Vector2(start.X + (RailWidth - size.X) / 2f, start.Y);

        ImGui.SetCursorScreenPos(basePos);
        ImGui.InvisibleButton($"##{id}", size);
        var hovered = ImGui.IsItemHovered();
        var clicked = ImGui.IsItemClicked(ImGuiMouseButton.Left);
        var rightClicked = ImGui.IsItemClicked(ImGuiMouseButton.Right);
        if (dragKey != null)
            WhisperDragDrop(dragKey, label);

        // Shake: big wobble when the tell lands, then a nudge every few seconds until you look.
        var wobble = 0f;
        if (alert && shake && Config.ShakeOnWhisper && !Config.DoNotDisturb)
        {
            var elapsed = Environment.TickCount64 - alertTick;
            if (elapsed >= ShakeDurationMs)
                elapsed %= ReShakeIntervalMs;
            if (elapsed is >= 0 and < (long)ShakeDurationMs)
            {
                var p = elapsed / ShakeDurationMs;
                wobble = MathF.Sin(elapsed / 1000f * 55f) * 6f * (1f - p);
            }
        }
        var pos = basePos with { X = basePos.X + wobble };

        // Narrow: circle when idle, rounded square when hovered/selected. Wide: rounded rows.
        var rounding = wide ? Math.Clamp(T.ButtonRounding, 0f, size.Y / 2f) : selected || hovered ? 15f : size.X / 2f;
        var idleOpaque = T.ButtonIdle with { W = MathF.Max(T.ButtonIdle.W, 0.85f) };

        Vector4 fill;
        Vector4 textCol;
        if (alert)
        {
            var t = 0.5f + 0.5f * MathF.Sin((float)ImGui.GetTime() * 6f);
            fill = Vector4.Lerp(T.WhisperAlertA, T.WhisperAlertB, t);
            textCol = ReadableOn(fill);
            if (!wide) rounding = 15f;
        }
        else if (selected)
        {
            switch (T.SelectedStyle)
            {
                case ButtonStyle.Tinted:
                    fill = Vector4.Lerp(idleOpaque, accent with { W = idleOpaque.W }, 0.32f);
                    textCol = Vector4.Lerp(accent, Vector4.One, 0.25f) with { W = 1f };
                    break;
                case ButtonStyle.Custom:
                    fill = T.ButtonSelected;
                    textCol = T.ButtonSelectedText;
                    break;
                default:
                    fill = accent;
                    textCol = ReadableOn(accent);
                    break;
            }
        }
        else if (hovered)
        {
            switch (T.SelectedStyle)
            {
                case ButtonStyle.Tinted:
                    fill = Vector4.Lerp(idleOpaque, accent with { W = idleOpaque.W }, 0.16f);
                    textCol = T.ButtonTextByChannel ? accent : T.ButtonText;
                    break;
                case ButtonStyle.Custom:
                    fill = T.ButtonHover;
                    textCol = T.ButtonTextByChannel ? accent : T.ButtonText;
                    break;
                default:
                    fill = accent * new Vector4(0.85f, 0.85f, 0.85f, 1f);
                    textCol = ReadableOn(fill);
                    break;
            }
        }
        else
        {
            fill = T.ButtonIdle;
            var idleText = T.ButtonTextByChannel ? accent : T.ButtonText;
            textCol = muted ? idleText with { W = idleText.W * 0.35f } : idleText;
        }

        // Greyed out (e.g. tells while in GPose): still clickable to read, but faded.
        if (greyed)
        {
            fill = fill with { W = fill.W * 0.35f };
            textCol = textCol with { W = textCol.W * 0.4f };
            tooltip += "\n(can't send this while in GPose; you can still read it)";
        }

        dl.AddRectFilled(pos, pos + size, U32(fill), rounding);
        if (selected && !alert && T.SelectedStyle == ButtonStyle.Tinted)
            dl.AddRect(pos, pos + size, U32(accent with { W = 0.9f }), rounding, ImDrawFlags.None, 1.5f);

        // Badge text (unread count, or "@N" for alert matches — shown even when muted).
        string? badge = null;
        if (unread > 0 || mentions > 0)
        {
            var count = mentions > 0 ? mentions : unread;
            badge = (mentions > 0 ? "@" : "") + (count > 99 ? "99+" : count.ToString());
        }
        var badgeW = badge == null ? 0f : MathF.Max(18f, ImGui.CalcTextSize(badge).X + 10f);

        if (wide)
        {
            // Name on the left; badge and mute mark on the right.
            var right = pos.X + size.X - 8f;
            if (badge != null)
            {
                var btl = new Vector2(right - badgeW, pos.Y + (size.Y - 18f) / 2f);
                dl.AddRectFilled(btl, btl + new Vector2(badgeW, 18f), U32(T.UnreadBadge), 9f);
                var tsz = ImGui.CalcTextSize(badge);
                Txt(dl, btl + new Vector2((badgeW - tsz.X) / 2f, (18f - tsz.Y) / 2f), U32(T.UnreadBadgeText), badge);
                right -= badgeW + 6f;
            }
            if (muted && !selected)
            {
                var c = new Vector2(right - 6f, pos.Y + size.Y / 2f);
                dl.AddCircle(c, 5f, U32(T.MutedText), 0, 1.5f);
                dl.AddLine(c + new Vector2(-4, 4), c + new Vector2(4, -4), U32(T.MutedText), 1.5f);
                right -= 16f;
            }
            var textX = pos.X + 12f;
            var fitted = Fit(label, right - textX - 4f);
            Txt(dl, new Vector2(textX, pos.Y + (size.Y - ImGui.GetTextLineHeight()) / 2f), U32(textCol), fitted);
        }
        else
        {
            var fitted = Fit(label, size.X - 6f);
            var ts = ImGui.CalcTextSize(fitted);
            Txt(dl, pos + (size - ts) / 2f, U32(textCol), fitted);

            // Muted: a small slashed circle in the corner, like a muted bell.
            if (muted && !selected)
            {
                var c = pos + new Vector2(size.X - 9f, 9f);
                dl.AddCircleFilled(c, 7f, U32(T.RailBackground with { W = 1f }));
                dl.AddCircle(c, 5f, U32(T.MutedText), 0, 1.5f);
                dl.AddLine(c + new Vector2(-4, 4), c + new Vector2(4, -4), U32(T.MutedText), 1.5f);
            }

            // Badge bottom right, cut out of the bar colour like Discord's.
            if (badge != null)
            {
                var tsz = ImGui.CalcTextSize(badge);
                var br = pos + size + new Vector2(2f, 2f);
                var tl = br - new Vector2(badgeW, 18f);
                dl.AddRectFilled(tl - new Vector2(3), br + new Vector2(3), U32(T.RailBackground with { W = 1f }), 12f);
                dl.AddRectFilled(tl, br, U32(T.UnreadBadge), 9f);
                Txt(dl, tl + new Vector2((badgeW - tsz.X) / 2f, (18f - tsz.Y) / 2f), U32(T.UnreadBadgeText), badge);
            }
        }

        // Unsent draft waiting here: a small pencil in the bottom-left corner.
        if (draft)
        {
            var pc = wide ? new Vector2(pos.X + size.X - 14f, pos.Y + 4f) : pos + new Vector2(-2f, size.Y - 14f);
            using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
            {
                var icon = FontAwesomeIcon.PencilAlt.ToIconString();
                dl.AddCircleFilled(pc + new Vector2(6f, 6f), 8f, U32(T.RailBackground with { W = 1f }));
                dl.AddText(ImGui.GetFont(), 12f, pc, U32(T.ActionButton), icon);
            }
            tooltip += "\n(unsent draft saved here)";
        }

        // Pill on the far left edge: tall when selected, medium on hover, a dot when unread.
        var full = size.Y - 8f;
        var pillH = selected ? full : hovered ? full / 2f : unread > 0 || mentions > 0 ? 8f : 0f;
        if (pillH > 0)
        {
            var cy = basePos.Y + size.Y / 2f;
            dl.AddRectFilled(new Vector2(start.X, cy - pillH / 2f), new Vector2(start.X + 4f, cy + pillH / 2f),
                U32(T.SelectionPill), 2f, ImDrawFlags.RoundCornersRight);
        }

        if (hovered)
            ImGui.SetTooltip(tooltip);

        // Return the cursor to the bar's left edge for the next item.
        ImGui.SetCursorScreenPos(new Vector2(start.X, basePos.Y + size.Y + ImGui.GetStyle().ItemSpacing.Y));
        ImGui.Dummy(Vector2.Zero);

        return new RailResult(clicked, rightClicked);
    }

    private bool RailIconButton(string id, FontAwesomeIcon icon, string label, string tooltip)
    {
        var dl = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var wide = WideRail;
        var size = wide ? new Vector2(RailWidth - 20f, RowHeight) : new Vector2(ButtonSize);
        var pos = wide ? new Vector2(start.X + 10f, start.Y) : new Vector2(start.X + (RailWidth - size.X) / 2f, start.Y);

        ImGui.SetCursorScreenPos(pos);
        var clicked = ImGui.InvisibleButton($"##{id}", size);
        var hovered = ImGui.IsItemHovered();

        dl.AddRectFilled(pos, pos + size, U32(hovered ? T.ActionButton : T.ButtonIdle),
            wide ? 8f : hovered ? 15f : size.X / 2f);
        var col = U32(hovered ? ReadableOn(T.ActionButton) : T.ActionButton);

        string s;
        Vector2 iconSize;
        using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
        {
            s = icon.ToIconString();
            iconSize = ImGui.CalcTextSize(s);
            var iconPos = wide
                ? new Vector2(pos.X + 12f, pos.Y + (size.Y - iconSize.Y) / 2f)
                : pos + (size - iconSize) / 2f;
            Txt(dl, iconPos, col, s);
        }
        if (wide)
        {
            var textX = pos.X + 12f + iconSize.X + 10f;
            Txt(dl, new Vector2(textX, pos.Y + (size.Y - ImGui.GetTextLineHeight()) / 2f), col,
                Fit(label, pos.X + size.X - textX - 6f));
        }

        if (hovered && !wide)
            ImGui.SetTooltip(tooltip);

        ImGui.SetCursorScreenPos(new Vector2(start.X, pos.Y + size.Y + ImGui.GetStyle().ItemSpacing.Y));
        ImGui.Dummy(Vector2.Zero);
        return clicked;
    }

    private void RailSeparator()
    {
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var half = WideRail ? (RailWidth - 24f) / 2f : 16f;
        var cx = p.X + RailWidth / 2f;
        dl.AddRectFilled(new Vector2(cx - half, p.Y + 2), new Vector2(cx + half, p.Y + 4), U32(T.Divider), 1f);
        ImGui.Dummy(new Vector2(RailWidth, 6));
    }

    /// <summary>Drag handle between the channel bar and the chat. Double-click flips narrow/wide.</summary>
    private void DrawRailSplitter()
    {
        var height = ImGui.GetContentRegionAvail().Y;
        var p = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##railsplit", new Vector2(5, MathF.Max(1, height)));
        var hovered = ImGui.IsItemHovered();
        var active = ImGui.IsItemActive();

        if (Config.LockWindow)
        {
            if (hovered) ImGui.SetTooltip("Window is locked. Unlock it to resize the channel bar.");
            return;
        }

        if (hovered || active)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEw);
            ImGui.GetWindowDrawList().AddRectFilled(p + new Vector2(1, 0), p + new Vector2(4, height),
                U32(T.SelectionPill with { W = active ? 0.6f : 0.3f }));
            if (hovered && !active)
                ImGui.SetTooltip("Drag to resize the channel bar · double-click to switch narrow/wide");
        }

        if (active && ImGui.GetIO().MouseDelta.X != 0)
            Config.RailWidth = Math.Clamp(RailWidth + ImGui.GetIO().MouseDelta.X, RailMin, RailMax);
        if (ImGui.IsItemDeactivated())
            Config.Save();
        if (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            Config.RailWidth = WideRail ? RailCompact : RailWide;
            Config.Save();
        }
    }

    /// <summary>What a whisper button says, per the "whisper buttons show" setting.</summary>
    private string WhisperLabel(WhisperThread t)
    {
        var first = t.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? t.Name;
        return Config.WhisperLabel switch
        {
            WhisperLabelMode.FirstName => first,
            WhisperLabelMode.FullName => t.Name,
            WhisperLabelMode.Nickname => Config.NicknameFor(t.Key) ?? first,
            _ => t.Initials,
        };
    }

    private void NicknameEditor(WhisperThread t)
    {
        var key = t.Key.ToLowerInvariant();
        var nick = Config.WhisperNicknames.GetValueOrDefault(key, "");
        ImGui.SetNextItemWidth(180);
        if (ImGui.InputTextWithHint("##nick", t.Name.Split(' ')[0], ref nick, 32))
        {
            if (string.IsNullOrWhiteSpace(nick)) Config.WhisperNicknames.Remove(key);
            else Config.WhisperNicknames[key] = nick.Trim();
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
            Config.Save();

        if (Config.WhisperLabel != WhisperLabelMode.Nickname)
        {
            ImGui.TextDisabled("Whisper buttons aren't set to show nicknames.");
            if (ImGui.Button("Show nicknames on whisper buttons"))
            {
                Config.WhisperLabel = WhisperLabelMode.Nickname;
                Config.Save();
            }
        }
    }

    /// <summary>Shortens text with "…" so it fits in <paramref name="maxWidth"/>.</summary>
    private static string Fit(string text, float maxWidth)
    {
        if (maxWidth <= 0 || ImGui.CalcTextSize(text).X <= maxWidth)
            return text;
        for (var n = text.Length - 1; n > 0; n--)
        {
            var candidate = text[..n].TrimEnd() + "…";
            if (ImGui.CalcTextSize(candidate).X <= maxWidth)
                return candidate;
        }
        return text[..1];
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
        if (newWhisperTarget.Trim().Length >= 1)
            foreach (var (key, where) in PeopleMatching(newWhisperTarget, 8))
                if (ImGui.Selectable($"{key}  ({where})##pick{key}"))
                {
                    OpenWhisper(key);
                    ImGui.CloseCurrentPopup();
                }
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
        currentPad = view.Pad is { } pid ? plugin.Pads.Get(pid) : null;
        if (view.IsPad && currentPad == null)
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
        if (currentPad != null)
            DrawPadToolbar(currentPad);
        if (view.Channel == ChannelId.Battle)
            DrawBattleToolbar();

        var inputHeight = InputAreaHeight();
        DrawSearchRow();
        DrawAwaySummary();
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16, 8));
        if (ImGui.BeginChild("##messages", new Vector2(0, -inputHeight), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            IReadOnlyList<ChatEntry> messages =
                currentPad != null ? Store.PlayerLines.Where(e => plugin.Pads.Shows(currentPad, e)).ToList()
                : thread != null ? thread.Messages
                : CurrentFeed(view) is { } feed ? Store.Everything.Where(feed.Shows).ToList()
                : Store.Messages(view.Channel!.Value);
            messages = ApplySearch(messages);
            if (currentPad != null && messages.Count == 0)
                ImGui.TextColored(T.MutedText, currentPad.People.Count == 0 && !currentPad.FollowTarget
                    ? "Add people to this pad and everything they say shows up here, in every channel."
                    : "Nothing from these people yet this session.");
            else
                DrawMessages(messages, isAll: view.Channel == ChannelId.General, showTags: currentPad != null);

            HandleScrollKeys();
            if (scrollToBottom || ImGui.GetScrollY() >= ImGui.GetScrollMaxY() - 4f)
                ImGui.SetScrollHereY(1f);
            scrollToBottom = false;
        }
        ImGui.EndChild();
        ImGui.PopStyleVar();

        DrawInput(view, thread);

        ImGui.EndChild();
    }

    /// <summary>Page Up / Page Down scroll the log (also while typing); Ctrl+Home / Ctrl+End jump to the top / newest.</summary>
    private void HandleScrollKeys()
    {
        if (!IsTyping && !hoveredLastFrame)
            return;
        var io = ImGui.GetIO();
        var page = ImGui.GetWindowHeight() * 0.85f;
        if (ImGui.IsKeyPressed(ImGuiKey.PageUp))
            ImGui.SetScrollY(MathF.Max(0f, ImGui.GetScrollY() - page));
        else if (ImGui.IsKeyPressed(ImGuiKey.PageDown))
            ImGui.SetScrollY(MathF.Min(ImGui.GetScrollMaxY(), ImGui.GetScrollY() + page));
        else if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.Home))
            ImGui.SetScrollY(0f);
        else if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.End))
            scrollToBottom = true;
    }

    private void DrawHeader(ViewKey view, WhisperThread? thread)
    {
        // Bold, larger title so it's obvious where you're typing.
        plugin.HeaderFont.Ensure(HeaderFont.Resolve(Config.HeaderSizePx, TextFont.Resolve(Config.TextSizePx)));
        float titleH;
        using (plugin.HeaderFont.Push())
            titleH = ImGui.GetTextLineHeight();
        var normalH = ImGui.GetTextLineHeight();
        var headerHeight = MathF.Max(44f, titleH + 18f);

        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        dl.AddRectFilled(p, p + new Vector2(w, headerHeight), U32(T.HeaderBackground));
        dl.AddLine(p + new Vector2(0, headerHeight), p + new Vector2(w, headerHeight), U32(T.Divider), 1f);

        var titleY = p.Y + (headerHeight - titleH) / 2f;
        var subY = p.Y + (headerHeight - normalH) / 2f;
        ImGui.SetCursorScreenPos(new Vector2(p.X + 16, titleY));

        // Big bold part.
        void Title(Vector4 col, string text, bool exact = false, PlayerColor? person = null)
        {
            ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, titleY));
            using (plugin.HeaderFont.Push())
                WithOutline(person, () => Label(col, text, exact));
        }

        // Normal-size part, centred vertically next to the title.
        void Sub(Vector4 col, string text, float gap)
        {
            ImGui.SameLine(0, gap);
            ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, subY));
            Label(col, text);
        }

        if (thread != null)
        {
            var pc = Config.FindPlayerColor(thread.Name, thread.World);
            Title(T.TellColor, "@");
            ImGui.SameLine(0, 6);
            Title(pc?.Color ?? T.TellColor, thread.Name, exact: pc != null, person: pc);
            if (!string.IsNullOrEmpty(thread.World))
                Sub(T.MutedText, thread.World, 10);

            // Right-aligned actions.
            var pinLabel = IsWhisperPinned(thread.Key) ? "Unpin" : "Pin";
            var bw = ImGui.CalcTextSize(pinLabel).X + ImGui.CalcTextSize("Close").X + ImGui.GetStyle().FramePadding.X * 4 + 8 + 16;
            ImGui.SetCursorScreenPos(p + new Vector2(w - bw, (headerHeight - ImGui.GetFrameHeight()) / 2f));
            if (ImGui.SmallButton(pinLabel))
                TogglePin(thread.Key);
            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton("Close"))
            {
                Store.CloseThread(thread.Key);
                DiscardDraft(ViewKey.OfWhisper(thread.Key));
            }
        }
        else if (currentPad is { } pad)
        {
            Title(pad.Color, pad.Name, exact: true);
            var who = pad.People.Count == 1 ? "1 person" : $"{pad.People.Count} people";
            Sub(T.MutedText, $"pad · {(pad.FollowTarget ? $"{who} + your target" : who)} · sends to {PadSendLabel(pad)}", 12);
        }
        else
        {
            var def = Channels.Get(view.Channel!.Value);
            var color = def.Id == ChannelId.General ? T.HeaderText : T.ChannelColor(def.Id);
            if (CurrentFeed(view) is { } hf)
            {
                Title(T.MutedText, "#");
                ImGui.SameLine(0, 4);
                Title(hf.Color, hf.Name.ToLowerInvariant().Replace(' ', '-'), exact: true);
                Sub(T.MutedText, $"feed · {hf.Shown.Count} kinds of line · typing goes to your game chat channel · right-click its button to change", 12);
                ImGui.SetCursorScreenPos(p + new Vector2(0, headerHeight + 1));
                return;
            }
            Title(T.MutedText, "#");
            ImGui.SameLine(0, 4);
            Title(color, def.Id == ChannelId.General ? "all" : LinkshellNames.Display(def).ToLowerInvariant().Replace(' ', '-'));
            if (def.Id == ChannelId.General)
                Sub(T.MutedText, "everything, in one place · typing goes to your game chat channel", 12);
            else if (def.SendPrefix is { Length: > 0 } prefix)
                Sub(T.MutedText, $"typing sends {prefix.Trim()}", 12);
        }

        ImGui.SetCursorScreenPos(p + new Vector2(0, headerHeight + 1));
    }

    // How tall each message was when last drawn, so off-screen ones can be skipped.
    private readonly record struct BlockKey(float Width, float FontSize, bool StartsGroup, bool NewLine, int Repeats);
    private sealed record BlockHeight(BlockKey Key, float Height);
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ChatEntry, BlockHeight> blockHeights = new();

    /// <summary>What's on screen in the current chat (for saving it as a log).</summary>
    private List<ChatEntry> shownMessages = new();

    private void DrawMessages(IReadOnlyList<ChatEntry> messages, bool isAll, bool showTags = false)
    {
        BeginSelectionFrame();
        shownMessages = new List<ChatEntry>(messages.Count);
        newLineY = -1f;
        var battleView = Store.Selected.Channel == ChannelId.Battle && Store.Selected.Whisper == null && Store.Selected.Pad == null;
        var alertVersion = plugin.Alerts.Refresh();
        if (messages.Count == 0)
        {
            Label(T.MutedText, "Nothing here yet.");
            return;
        }

        // What part of the list is on screen (with a margin).
        var visibleTop = ImGui.GetScrollY() - 400f;
        var visibleBottom = ImGui.GetScrollY() + ImGui.GetWindowHeight() + 400f;

        ChatEntry? prev = null;
        DateTime? dayPrev = null;
        for (var i = 0; i < messages.Count; i++)
        {
            var e = messages[i];

            // Types hidden after they were stored disappear right away.
            if (isAll && Store.Selected.Feed == null && !Config.ShowInAll((int)e.Type, e.Text))
                continue;
            // Battle lines: only the people you picked (in the Battle log, and in ALL if set).
            if ((battleView || (isAll && Config.BattleFilterInAll)) && !Battle.Shows(e, Config))
                continue;
            shownMessages.Add(e);
            selOrder[e] = shownMessages.Count - 1;

            // A line between days ("Today", "Yesterday", "Mon 14 Dec").
            var newDay = Config.ShowDaySeparators && (dayPrev == null || dayPrev.Value != e.Time.Date);
            if (newDay)
                DrawDaySeparator(e.Time.Date);
            dayPrev = e.Time.Date;

            // Where you left off.
            var newLineHere = false;
            if (Config.ShowNewMessagesLine && newSince is { } ns && newLineY < 0 && e.Time > ns && !e.FromSelf)
            {
                newLineHere = true;
                DrawNewMessagesLine();
            }

            var startsGroup = newLineHere || newDay || !Config.GroupMessages || prev == null || prev.Sender != e.Sender || prev.Type != e.Type ||
                              prev.Target != e.Target || (e.Time - prev.Time).TotalMinutes > 5 ||
                              string.IsNullOrEmpty(e.Sender);
            prev = e;

            // Off screen? Just leave its space (measured when it was last drawn): long chats stay fast.
            var blockTop = ImGui.GetCursorPosY();
            var key = new BlockKey(MathF.Round(ImGui.GetContentRegionAvail().X), ImGui.GetFontSize(), startsGroup, newLineHere, e.Repeats);
            if (blockHeights.TryGetValue(e, out var known) && known.Key == key &&
                (blockTop + known.Height < visibleTop || blockTop > visibleBottom))
            {
                if (newLineHere) newLineY = blockTop;
                ImGui.SetCursorPosY(blockTop + known.Height);
                ImGui.Dummy(Vector2.Zero);
                continue;
            }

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
                DrawGroupHeader(e, pc, showChannelTag: isAll || showTags);
            }

            if (!string.IsNullOrEmpty(e.Sender))
            {
                var textColor = MessageTextColor(e, pc, out var personal, out var keepColor);
                WithOutline(personal ? pc : null, () => DrawMessageText(e, textColor, exact: personal || keepColor));
                MessageContextMenu(e);
                if (e.Repeats > 0)
                {
                    Label(T.MutedText, $"\u00D7{e.Repeats + 1} (said again, last at {FormatTime(e.LastRepeat)})");
                }
            }
            ImGui.PopID();
            blockHeights.AddOrUpdate(e, new BlockHeight(key, ImGui.GetCursorPosY() - blockTop));
        }

        EndSelectionFrame();
        DrawMessagesToolbar();
        DrawMessageContextPopup();
        DrawNoteEditor();
        DrawLinkMenu();
        EndLinkFrame();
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

    /// <param name="personal">True when the colour is a person's own colour (it then beats "one colour for all text").</param>
    private Vector4 MessageTextColor(ChatEntry e, PlayerColor? pc, out bool personal, out bool keepColor)
    {
        personal = false;
        keepColor = false;
        // ALL: colour every line with its channel, so party, FC, say… are easy to tell apart.
        if (T.AllTextByChannel && Store.Selected.Channel == ChannelId.General)
        {
            if (Channels.IsTell(e.Type) && !(!e.Outgoing && pc is { ColorTellText: true }))
            {
                keepColor = true;
                return T.TellColor;
            }
            if (!Channels.IsTell(e.Type) && pc is not { ColorMessages: true })
            {
                keepColor = true;
                return T.ColorFor(e.Type);
            }
        }
        // Tells stay the tell colour; a person's colour only tints their own tells' text if asked.
        if (Channels.IsTell(e.Type))
        {
            if (!e.Outgoing && pc is { ColorTellText: true }) { personal = true; return pc.Color; }
            return T.TellColor;
        }
        if (pc is { ColorMessages: true }) { personal = true; return pc.Color; }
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
                Label(channelColor, tag);
                ImGui.SameLine(0, 6);
            }
        }

        if (string.IsNullOrEmpty(e.Sender))
        {
            // System-style line: no author, the text itself is the "header".
            if (Config.ShowTimestamps)
            {
                Label(T.MutedText, FormatTime(e.Time));
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(e.Time.ToString("dddd d MMMM yyyy, HH:mm:ss"));
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(e.Time.ToString("dddd d MMMM yyyy, HH:mm:ss"));
                ImGui.SameLine(0, 8);
            }
            DrawMessageText(e, channelColor);
            MessageContextMenu(e);
            return;
        }

        if (e.Outgoing)
        {
            // "You >> Them": your name in your colour, theirs in theirs, the arrow in the tell colour.
            var mine = Config.FindPlayerColor(e.Sender, e.SenderWorld);
            WithOutline(mine, () => Label(mine?.Color ?? channelColor, e.Sender, exact: mine != null));
            ImGui.SameLine(0, 6);
            Label(channelColor, ">>");
            ImGui.SameLine(0, 6);
            WithOutline(pc, () => Label(pc?.Color ?? channelColor, e.Target, exact: pc != null));
        }
        else
        {
            if (Config.ShowPartyNumbers && e.SenderPrefix.Length > 0)
            {
                Label(channelColor, e.SenderPrefix);
                ImGui.SameLine(0, 2);
            }
            WithOutline(pc, () => Label(pc?.Color ?? channelColor, FormatName(e.Sender), exact: pc != null));
            var inAll = Store.Selected.Channel == ChannelId.General && Config.ClickNameTellsInAll;
            if (ImGui.IsItemClicked(ImGuiMouseButton.Left) && !suggestionsHovered && !string.IsNullOrEmpty(e.SenderWorld))
            {
                if (inAll) TellFromAll($"{e.Sender}@{e.SenderWorld}");
                else OpenWhisper($"{e.Sender}@{e.SenderWorld}");
            }
            if (ImGui.IsItemHovered() && !string.IsNullOrEmpty(e.SenderWorld))
                ImGui.SetTooltip($"{e.Sender} · {e.SenderWorld}\n" +
                                 (Config.PersonNotes.TryGetValue(PersonKey(e.Sender, e.SenderWorld), out var note) && note.Trim().Length > 0
                                     ? $"Your note: {note.Trim()}\n" : "") +
                                 (inAll ? "Click to send them tells from here (ALL)" : "Click to whisper") + " · right-click for options");
            if (Config.ShowCrossWorldMarkOnNames && !string.IsNullOrEmpty(e.SenderWorld) &&
                !string.Equals(e.SenderWorld, plugin.HomeWorldName, StringComparison.OrdinalIgnoreCase))
            {
                ImGui.SameLine(0, 2);
                Label(T.MutedText, ((char)Dalamud.Game.Text.SeIconChar.CrossWorld).ToString());
                if (ImGui.IsItemHovered()) ImGui.SetTooltip($"From {e.SenderWorld}");
            }
            MessageContextMenu(e);
        }

        if (Config.ShowTimestamps)
        {
            ImGui.SameLine(0, 8);
            Label(T.MutedText, FormatTime(e.Time));
        }
    }

    // ------------------------------------------------------------------ message text + alert highlight

    /// <summary>
    /// Draws a message's text, wrapped. Lines that triggered an alert get a tinted background
    /// with a coloured bar on the left (like a Discord mention) and/or their matched words
    /// highlighted, depending on the alert's style.
    /// </summary>
    private void DrawMessageText(ChatEntry e, Vector4 color, bool exact = false)
    {
        drawingEntry = e;
        if (!exact)
            color = Chat(color);
        var rule = e.Alert.Rule;
        var words = rule != null && rule.Highlight != HighlightStyle.MessageOnly && e.Alert.Hits.Count > 0;
        var hasAt = e.Text.IndexOf(AutoTranslate.Open) >= 0;
        // Our own renderer handles outlines, alert word highlights and auto-translate colouring.
        var hasLink = Config.ClickableLinks &&
                      (e.Text.Contains("http", StringComparison.OrdinalIgnoreCase) || e.Text.Contains("www.", StringComparison.OrdinalIgnoreCase));
        var hasRp = rpColorsOn && Channels.ForType(e.Type) is not (ChannelId.System or ChannelId.Battle) &&
                    (e.Text.IndexOf('"') >= 0 || e.Text.IndexOf('*') >= 0 || e.Text.IndexOf('\u201C') >= 0 || e.Text.Contains("(("));
        // With selectable text everything goes through our renderer (it knows where each letter is).
        var custom = Config.SelectableText || ActiveOutline != null || words || hasAt || hasLink || hasRp || e.Items.Count > 0;

        if (rule == null && !custom)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, color);
            ImGui.TextWrapped(e.Text);
            ImGui.PopStyleColor();
            return;
        }

        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var hits = words ? e.Alert.Hits : [];
        var height = custom
            ? GetLayout(e.Text, hits, width, e.Items).Lines * ImGui.GetTextLineHeight()
            : ImGui.CalcTextSize(e.Text, false, width).Y;

        // Alert tint: background + coloured bar on the left, like a Discord mention.
        if (rule != null && rule.Highlight != HighlightStyle.WordsOnly)
        {
            var dl = ImGui.GetWindowDrawList();
            var tl = start - new Vector2(10, 1);
            var br = start + new Vector2(width + 6, height + 1);
            dl.AddRectFilled(tl, br, U32(rule.Color with { W = 0.14f }), 3f);
            dl.AddRectFilled(tl, new Vector2(tl.X + 3, br.Y), U32(rule.Color), 1.5f);
        }

        if (custom)
        {
            DrawRichText(e.Text, color, hits, rule?.Color ?? color, width, rule is { Outline: true } ? rule.OutlineColor : null, e.Items);
        }
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Text, color);
            ImGui.TextWrapped(e.Text);
            ImGui.PopStyleColor();
        }
    }

    // Piece kinds for the word renderer.
    private const byte KindNormal = 0, KindAlert = 1, KindAutoTranslate = 2, KindLink = 3, KindQuote = 4, KindAction = 5,
                       KindOoc = 6, KindLinkBase = 16;

    /// <summary>Roleplay colours on? (Set each frame; part of the layout cache key.)</summary>
    private static bool rpColorsOn;

    /// <summary>"speech", *actions* and ((out of character)) in their own colours.</summary>
    private static void MarkRoleplay(string text, byte[] kinds)
    {
        void Mark(int from, int to, byte kind)
        {
            for (var k = from; k <= to && k < kinds.Length; k++)
                if (kinds[k] == KindNormal) kinds[k] = kind;
        }
        // ((OOC))
        for (var i = text.IndexOf("((", StringComparison.Ordinal); i >= 0; i = text.IndexOf("((", i + 2, StringComparison.Ordinal))
        {
            var end = text.IndexOf("))", i + 2, StringComparison.Ordinal);
            if (end < 0) break;
            Mark(i, end + 1, KindOoc);
            i = end;
        }
        // *actions*
        for (var i = text.IndexOf('*'); i >= 0; i = text.IndexOf('*', i + 1))
        {
            var end = text.IndexOf('*', i + 1);
            if (end < 0 || end == i + 1) break;
            Mark(i, end, KindAction);
            i = end;
        }
        // "speech" and “speech”
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is not ('"' or '\u201C')) continue;
            var close = c == '"' ? '"' : '\u201D';
            var end = text.IndexOf(close, i + 1);
            if (end < 0) break;
            Mark(i, end, KindQuote);
            i = end;
        }
    }

    /// <summary>Web addresses: http(s)://… or www.…</summary>
    private static readonly System.Text.RegularExpressions.Regex LinkRegex = new(
        @"\b(?:https?://|www\.)[^\s<>""]+",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Link spans in the text, with trailing punctuation (". , ) ! ?") left off.</summary>
    private static IEnumerable<(int Start, int Length, string Url)> Links(string text)
    {
        foreach (System.Text.RegularExpressions.Match m in LinkRegex.Matches(text))
        {
            var v = m.Value;
            while (v.Length > 0 && ".,;:!?'\")]}".Contains(v[^1]))
            {
                // Keep a closing bracket that has its opening partner inside the link (wiki links).
                if (v[^1] == ')' && v.Count(ch => ch == '(') >= v.Count(ch => ch == ')')) break;
                v = v[..^1];
            }
            if (v.Length < 8) continue;
            var url = v.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + v : v;
            yield return (m.Index, v.Length, url);
        }
    }

    /// <summary>What each character is: normal, part of an alert match, or inside an auto-translate phrase.</summary>
    private static byte[] Kinds(string text, List<AlertHit> hits, IReadOnlyList<GameLink>? items = null)
    {
        var kinds = new byte[text.Length];
        // Auto-translate phrases sit between the game's arrows.
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != AutoTranslate.Open) continue;
            var close = text.IndexOf(AutoTranslate.Close, i + 1);
            var end = close < 0 ? text.Length - 1 : close;
            for (var k = i; k <= end; k++) kinds[k] = KindAutoTranslate;
            i = end;
        }
        // Alert matches win.
        foreach (var h in hits)
            for (var k = h.Start; k < Math.Min(text.Length, h.Start + h.Length); k++)
                kinds[k] = KindAlert;
        // …except inside a web link, which stays one clickable piece.
        if (text.Contains("http", StringComparison.OrdinalIgnoreCase) || text.Contains("www.", StringComparison.OrdinalIgnoreCase))
            foreach (var (start, length, _) in Links(text))
                for (var k = start; k < start + length; k++)
                    kinds[k] = KindLink;
        if (rpColorsOn)
            MarkRoleplay(text, kinds);

        // Game links (items, players, map flags…) win over everything; each gets its own kind so
        // the drawing knows which link a piece belongs to.
        if (items != null)
            for (var pass = 0; pass < 2; pass++)
            for (var li = 0; li < items.Count && li < 230; li++)
            {
                var it = items[li];
                // Icons go last so a link around them (a player name) can't paint over them.
                if ((it.Kind == GameLinkKind.Icon) != (pass == 1)) continue;
                for (var k = Math.Max(0, it.Start); k < Math.Min(text.Length, it.Start + it.Length); k++)
                {
                    // Game colours only tint plain words; links and alert words keep their look.
                    if (it.Kind == GameLinkKind.Color && kinds[k] != KindNormal) continue;
                    kinds[k] = (byte)(KindLinkBase + li);
                }
            }
        return kinds;
    }

    /// <summary>Splits text into pieces (words and spaces, each with one kind) so lines can wrap.</summary>
    private static IEnumerable<(string Piece, byte Kind)> Pieces(string text, List<AlertHit> hits, IReadOnlyList<GameLink>? items = null)
    {
        var kinds = Kinds(text, hits, items);
        var i = 0;
        while (i < text.Length)
        {
            var space = char.IsWhiteSpace(text[i]);
            var kind = kinds[i];
            var j = i;
            while (j < text.Length && char.IsWhiteSpace(text[j]) == space && kinds[j] == kind) j++;
            yield return (text[i..j], space && kind == KindAlert ? KindNormal : kind);
            i = j;
        }
    }

    /// <summary>Lays out pieces into lines no wider than <paramref name="width"/>.</summary>
    private static List<(string Piece, byte Kind, float X, int Line)> Layout(string text, List<AlertHit> hits, float width, IReadOnlyList<GameLink>? items = null)
    {
        var placed = new List<(string, byte, float, int)>();
        float x = 0;
        var line = 0;
        foreach (var (piece, kind) in Pieces(text, hits, items))
        {
            var isSpace = piece.Length > 0 && char.IsWhiteSpace(piece[0]);
            var w = ImGui.CalcTextSize(piece, false, -1f).X;
            if (x > 0 && x + w > width)
            {
                if (isSpace) continue; // never start a line with a space
                line++;
                x = 0;
            }

            // A single piece wider than the whole line (a long link): break it by characters.
            if (!isSpace && w > width && width > 20f)
            {
                var rest = piece;
                while (rest.Length > 0)
                {
                    var n = 1;
                    while (n < rest.Length && ImGui.CalcTextSize(rest[..(n + 1)], false, -1f).X <= width - x) n++;
                    var part = rest[..n];
                    placed.Add((part, kind, x, line));
                    rest = rest[n..];
                    x += ImGui.CalcTextSize(part, false, -1f).X;
                    if (rest.Length > 0)
                    {
                        line++;
                        x = 0;
                    }
                }
                continue;
            }

            placed.Add((piece, kind, x, line));
            x += w;
        }
        return placed;
    }

    /// <summary>
    /// Wrapped text drawn word by word: outline, alert word highlights and auto-translate colour.
    /// Skips drawing when off screen.
    /// </summary>
    private void DrawRichText(string text, Vector4 color, List<AlertHit> hits, Vector4 hitColor, float width,
                              Vector4? hitOutline = null, IReadOnlyList<GameLink>? items = null)
    {
        var dl = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        var lineH = ImGui.GetTextLineHeight();
        var layout = GetLayout(text, hits, width, items);
        var size = new Vector2(width, layout.Lines * lineH);

        if (ImGui.IsRectVisible(origin, origin + size))
        {
            if (Config.SelectableText)
                HandleTextSelection(text, layout.Items, origin, size, lineH, dl);

            // A link of several words hovers (and acts) as one.
            var hoveredLink = -1;
            if (items != null && ImGui.IsWindowHovered() && !suggestionsHovered)
                foreach (var (piece, kind, x, line) in layout.Items)
                {
                    if (kind < KindLinkBase || kind - KindLinkBase >= items.Count) continue;
                    if (items[kind - KindLinkBase].Kind is GameLinkKind.Color or GameLinkKind.Icon) continue;
                    var lp = origin + new Vector2(x, line * lineH);
                    if (ImGui.IsMouseHoveringRect(lp, lp + new Vector2(ImGui.CalcTextSize(piece, false, -1f).X, lineH)))
                    {
                        hoveredLink = kind - KindLinkBase;
                        break;
                    }
                }
            var linkActed = false;
            foreach (var (piece, kind, x, line) in layout.Items)
            {
                if (piece.Length == 0 || (char.IsWhiteSpace(piece[0]) && kind != KindAutoTranslate && kind < KindLinkBase))
                    continue;
                var p = origin + new Vector2(x, line * lineH);
                switch (kind)
                {
                    case KindAlert:
                        var psz = ImGui.CalcTextSize(piece, false, -1f);
                        dl.AddRectFilled(p - new Vector2(2, 0), p + psz + new Vector2(2, 0), U32(hitColor with { W = 0.30f }), 3f);
                        if (hitOutline is { } ho)
                        {
                            // The alert's own outline wins for its words.
                            var previous = personOutline;
                            personOutline = ho;
                            Txt(dl, p, hitColor, piece);
                            personOutline = previous;
                        }
                        else
                        {
                            Txt(dl, p, hitColor, piece);
                        }
                        break;
                    case KindAutoTranslate:
                        if (!char.IsWhiteSpace(piece[0]))
                            Txt(dl, p, T.AutoTranslateColor, piece);
                        break;
                    case KindQuote:
                        Txt(dl, p, T.RpQuoteColor, piece);
                        break;
                    case KindAction:
                        Txt(dl, p, T.RpActionColor, piece);
                        break;
                    case KindOoc:
                        Txt(dl, p, T.RpOocColor, piece);
                        break;
                    case KindLink:
                        DrawLinkPiece(dl, p, text, piece, color);
                        break;
                    case >= KindLinkBase when items != null && kind - KindLinkBase < items.Count:
                        var isHovered = kind - KindLinkBase == hoveredLink;
                        DrawGameLinkPiece(dl, p, piece, color, items[kind - KindLinkBase], isHovered, isHovered && !linkActed);
                        if (isHovered) linkActed = true;
                        break;
                    default:
                        Txt(dl, p, color, piece);
                        break;
                }
            }
        }

        // Reserve the space (and give hover/right-click something to hit).
        ImGui.Dummy(size);
    }

    /// <summary>One piece of a web link: underlined, and (if enabled) clickable.</summary>
    private void DrawLinkPiece(ImDrawListPtr dl, Vector2 p, string text, string piece, Vector4 normalColor)
    {
        var sz = ImGui.CalcTextSize(piece, false, -1f);
        if (!Config.ClickableLinks)
        {
            Txt(dl, p, normalColor, piece);
            return;
        }

        var col = T.LinkColor;
        var hovered = ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(p, p + sz);
        if (hovered)
            col = Vector4.Lerp(col, Vector4.One, 0.35f) with { W = col.W };
        Txt(dl, p, col, piece);
        dl.AddLine(p + new Vector2(0, sz.Y - 1f), p + new Vector2(sz.X, sz.Y - 1f), U32(col), 1f);

        if (!hovered)
            return;
        // Which link is this? (A long link may be split over several lines.)
        string? url = null;
        foreach (var (start, length, u) in Links(text))
            if (text.AsSpan(start, length).IndexOf(piece.AsSpan()) >= 0) { url = u; break; }
        if (url == null)
            return;

        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        ImGui.SetTooltip($"{url}\nClick to open in your browser · Shift+click to copy");
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            if (ImGui.GetIO().KeyShift)
            {
                ImGui.SetClipboardText(url);
                Plugin.Notifications.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
                {
                    Content = "Link copied.",
                    Type = Dalamud.Interface.ImGuiNotification.NotificationType.Info,
                });
            }
            else
            {
                try { Dalamud.Utility.Util.OpenLink(url); }
                catch (Exception ex) { Plugin.Log.Warning(ex, "Couldn't open link"); }
            }
        }
    }

    // ------------------------------------------------------------------ selecting text in messages

    // The selection runs from (anchor message, char) to (caret message, char); it can cover many messages.
    private ChatEntry? selAnchorEntry, selCaretEntry;
    private int selAnchor, selCaret;
    private bool selDragging, selMoved, clickUsedForSelection;
    private Vector2 selMouseStart;
    private ChatEntry? drawingEntry;
    private Dictionary<ChatEntry, int> selOrder = new(ReferenceEqualityComparer.Instance);
    private Dictionary<ChatEntry, int> selOrderPrev = new(ReferenceEqualityComparer.Instance);

    private bool HasTextSelection =>
        selAnchorEntry != null && selCaretEntry != null && (!ReferenceEquals(selAnchorEntry, selCaretEntry) || selAnchor != selCaret);

    private void ClearTextSelection()
    {
        selAnchorEntry = selCaretEntry = null;
        selDragging = false;
    }

    private int OrderOf(ChatEntry e) =>
        selOrder.TryGetValue(e, out var i) ? i : selOrderPrev.TryGetValue(e, out var j) ? j : -1;

    /// <summary>The two ends in reading order: (first message, char) and (last message, char).</summary>
    private bool SelectionRange(out ChatEntry first, out int firstChar, out ChatEntry last, out int lastChar)
    {
        first = last = null!;
        firstChar = lastChar = 0;
        if (selAnchorEntry is not { } a || selCaretEntry is not { } c) return false;
        var ia = OrderOf(a);
        var ic = OrderOf(c);
        if (ia < 0 || ic < 0) return false;
        if (ia < ic || (ia == ic && selAnchor <= selCaret))
        {
            (first, firstChar, last, lastChar) = (a, selAnchor, c, selCaret);
        }
        else
        {
            (first, firstChar, last, lastChar) = (c, selCaret, a, selAnchor);
        }
        return true;
    }

    private string SelectedText()
    {
        if (!SelectionRange(out var first, out var fc, out var last, out var lc)) return "";
        var i0 = OrderOf(first);
        var i1 = OrderOf(last);
        if (i0 == i1)
        {
            var t = first.Text;
            var a = Math.Clamp(Math.Min(fc, lc), 0, t.Length);
            var b = Math.Clamp(Math.Max(fc, lc), 0, t.Length);
            return SceneLogText(t[a..b]);
        }

        // Several messages: one line each, with who said it.
        var sb = new System.Text.StringBuilder();
        for (var i = i0; i <= i1 && i < shownMessages.Count; i++)
        {
            var e = shownMessages[i];
            var t = e.Text;
            var from = i == i0 ? Math.Clamp(fc, 0, t.Length) : 0;
            var to = i == i1 ? Math.Clamp(lc, 0, t.Length) : t.Length;
            if (to <= from) continue;
            var part = SceneLogText(t[from..to]);
            if (sb.Length > 0) sb.Append('\n');
            if (!string.IsNullOrEmpty(e.Sender) && from == 0)
                sb.Append('[').Append(e.Time.ToString("HH:mm")).Append("] ").Append(ShortName(e.Sender)).Append(": ");
            sb.Append(part);
        }
        return sb.ToString();
    }

    /// <summary>Drag over messages to highlight text, across as many messages as you like; Ctrl+C (or right-click → Copy selected text) copies it.</summary>
    private void HandleTextSelection(string text, List<(string Piece, byte Kind, float X, int Line)> items, Vector2 origin,
                                     Vector2 size, float lineH, ImDrawListPtr dl)
    {
        var entry = drawingEntry;
        if (entry == null || !ReferenceEquals(entry.Text, text)) return;

        // Where each piece starts in the text.
        var offsets = new int[items.Count];
        var run = 0;
        for (var i = 0; i < items.Count; i++)
        {
            var at = text.IndexOf(items[i].Piece, run, StringComparison.Ordinal);
            if (at < 0) at = run;
            offsets[i] = at;
            run = at + items[i].Piece.Length;
        }

        int HitChar(Vector2 m)
        {
            if (m.Y < origin.Y) return 0;
            if (m.Y >= origin.Y + size.Y) return text.Length;
            var line = (int)((m.Y - origin.Y) / lineH);
            int? lastOnLine = null;
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].Line < line) continue;
                if (items[i].Line > line) return lastOnLine is { } lo ? offsets[lo] + items[lo].Piece.Length : offsets[i];
                var x0 = origin.X + items[i].X;
                var piece = items[i].Piece;
                if (m.X < x0) return offsets[i];
                var w = ImGui.CalcTextSize(piece, false, -1f).X;
                if (m.X <= x0 + w)
                {
                    for (var k = 1; k <= piece.Length; k++)
                    {
                        var wk = ImGui.CalcTextSize(piece[..k], false, -1f).X;
                        var wprev = ImGui.CalcTextSize(piece[..(k - 1)], false, -1f).X;
                        if (m.X < x0 + (wprev + wk) / 2f) return offsets[i] + k - 1;
                    }
                    return offsets[i] + piece.Length;
                }
                lastOnLine = i;
            }
            return text.Length;
        }

        var mouse = ImGui.GetMousePos();
        var over = ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(origin, origin + size) && !suggestionsHovered;
        if (over && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            selAnchorEntry = selCaretEntry = entry;
            selAnchor = selCaret = HitChar(mouse);
            selDragging = true;
            selMoved = false;
            selMouseStart = mouse;
            clickUsedForSelection = true;
        }

        // While dragging, the message under the mouse (by height) holds the moving end.
        if (selDragging && selAnchorEntry != null && ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            if (Vector2.Distance(mouse, selMouseStart) > 3f) selMoved = true;
            if (selMoved && mouse.Y >= origin.Y && mouse.Y < origin.Y + size.Y)
            {
                selCaretEntry = entry;
                selCaret = HitChar(mouse);
            }
        }

        // The highlight, behind the letters.
        if (!HasTextSelection || !SelectionRange(out var first, out var fc, out var last, out var lc)) return;
        var me = OrderOf(entry);
        var i0 = OrderOf(first);
        var i1 = OrderOf(last);
        if (me < i0 || me > i1) return;
        var a = me == i0 ? fc : 0;
        var b = me == i1 ? lc : text.Length;
        if (b <= a) return;
        var col = U32(T.ActionButton with { W = 0.35f });
        for (var i = 0; i < items.Count; i++)
        {
            var o = offsets[i];
            var piece = items[i].Piece;
            if (o + piece.Length <= a || o >= b) continue;
            var from = Math.Max(0, a - o);
            var to = Math.Min(piece.Length, b - o);
            var x0 = origin.X + items[i].X + ImGui.CalcTextSize(piece[..from], false, -1f).X;
            var x1 = origin.X + items[i].X + ImGui.CalcTextSize(piece[..to], false, -1f).X;
            var y = origin.Y + items[i].Line * lineH;
            dl.AddRectFilled(new Vector2(x0, y), new Vector2(x1, y + lineH), col);
        }
    }

    /// <summary>Start of a frame of messages: a click somewhere else clears the selection.</summary>
    private void BeginSelectionFrame()
    {
        clickUsedForSelection = false;
        (selOrderPrev, selOrder) = (selOrder, selOrderPrev);
        selOrder.Clear();
    }

    private void EndSelectionFrame()
    {
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !clickUsedForSelection && ImGui.IsWindowHovered())
            ClearTextSelection();
        if (selDragging && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            selDragging = false;
            if (!selMoved) ClearTextSelection(); // a plain click (links still work)
        }
        // Dragging past the top or bottom: scroll so you can keep selecting.
        if (selDragging && selMoved)
        {
            var my = ImGui.GetMousePos().Y;
            var top = ImGui.GetWindowPos().Y;
            var bottom = top + ImGui.GetWindowHeight();
            if (my < top + 20) ImGui.SetScrollY(ImGui.GetScrollY() - 12f);
            else if (my > bottom - 20) ImGui.SetScrollY(ImGui.GetScrollY() + 12f);
        }
        // Ctrl+C copies what you highlighted (unless you're selecting inside the message box).
        if (HasTextSelection && ImGui.GetIO().KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.C, false) &&
            (!IsTyping || selRawStart == selRawEnd))
            ImGui.SetClipboardText(SelectedText());
    }

    // ------------------------------------------------------------------ for pop-out windows

    public static string KeyOf(ViewKey view) => ViewString(view);

    public static ViewKey? ParseView(string s)
    {
        if (s.Length < 3 || s[1] != ':') return null;
        var v = s[2..];
        return s[0] switch
        {
            'c' when Enum.TryParse<ChannelId>(v, out var ch) => ViewKey.Of(ch),
            'w' => ViewKey.OfWhisper(v),
            'p' when int.TryParse(v, out var p) => ViewKey.OfPad(p),
            'f' when int.TryParse(v, out var f) => ViewKey.OfFeed(f),
            _ => null,
        };
    }

    /// <summary>The lines a chat shows (as in the main window, without searching).</summary>
    public List<ChatEntry> MessagesFor(ViewKey view)
    {
        lock (Store.Lock)
        {
            if (view.Pad is { } pid && plugin.Pads.Get(pid) is { } pad)
                return Store.PlayerLines.Where(e => plugin.Pads.Shows(pad, e)).ToList();
            if (view.Whisper is { } w)
                return Store.Thread(w)?.Messages.ToList() ?? [];
            if (CurrentFeed(view) is { } feed)
                return Store.Everything.Where(feed.Shows).Where(e => Battle.Shows(e, Config)).ToList();
            if (view.Channel is { } ch)
            {
                var list = Store.Messages(ch).AsEnumerable();
                if (ch == ChannelId.General)
                    list = list.Where(e => Config.ShowInAll((int)e.Type, e.Text) && (!Config.BattleFilterInAll || Battle.Shows(e, Config)));
                else if (ch == ChannelId.Battle)
                    list = list.Where(e => Battle.Shows(e, Config));
                return list.ToList();
            }
            return [];
        }
    }

    public string TitleFor(ViewKey view) =>
        view.Pad is { } pid ? plugin.Pads.Get(pid)?.Name ?? "Pad"
        : view.Whisper is { } w ? "@" + ShortName(w)
        : CurrentFeed(view) is { } f ? f.Name
        : view.Channel is { } ch ? (ch == ChannelId.General ? "ALL" : LinkshellNames.Display(Channels.Get(ch)))
        : "Chat";

    public Vector4 NameColorFor(ChatEntry e) => PersonColor(e)?.Color ?? T.ColorFor(e.Type);
    public Vector4 TextColorFor(ChatEntry e) => Channels.IsTell(e.Type) ? T.TellColor : T.ColorFor(e.Type);
    public string TimeText(DateTime t) => FormatTime(t);
    public string CleanText(string s) => SceneLogText(s);

    /// <summary>Sends from a pop-out: to wherever that chat sends (long messages go in parts).</summary>
    public bool SendFrom(ViewKey view, string text, out string? error)
    {
        error = null;
        text = text.Trim();
        if (text.Length == 0) return false;
        var def = view.Channel is { } ch ? Channels.Get(ch) : null;
        var thread = view.Whisper is { } w ? Store.Thread(w) : null;
        var pad = view.Pad is { } pid ? plugin.Pads.Get(pid) : null;
        if (PlanSend(text, def, thread, pad) is not { } p)
        {
            error = inputError ?? "You can't send from this chat.";
            return false;
        }
        if (!p.Chunkable)
        {
            plugin.Send(p.Prefix + p.Body);
            return true;
        }
        var parts = Chunker.Split(p.Body, System.Text.Encoding.UTF8.GetByteCount(p.Prefix), Config.NumberParts);
        foreach (var part in parts)
            plugin.Send(p.Prefix + part);
        RecordHistory(text);
        return true;
    }

    // ------------------------------------------------------------------ new messages line, search, pins

    private readonly Dictionary<ViewKey, DateTime> lastViewedAt = new();
    private DateTime? newSince;
    private float newLineY = -1f;
    private bool searchOpen, searchAll, focusSearch;
    private string searchText = "";

    // ---- "While you were away"
    private DateTime? awayStart;
    private DateTime? summarySince;
    private List<(string Label, ViewKey View)> awayItems = new();

    /// <summary>Notices when you leave the game for a while, and sums up what came in when you're back.</summary>
    private void TrackAway()
    {
        if (!Config.ShowAwaySummary) return;
        var fg = WindowFlash.GameIsForeground();
        if (!fg)
        {
            awayStart ??= DateTime.Now;
            return;
        }
        if (awayStart is not { } since) return;
        awayStart = null;
        if (DateTime.Now - since < TimeSpan.FromMinutes(2)) return;
        BuildAwaySummary(since);
    }

    private void BuildAwaySummary(DateTime since)
    {
        var items = new List<(string, ViewKey)>();
        lock (Store.Lock)
        {
            var recent = Store.Everything.Where(e => e.Time >= since && !e.FromSelf).ToList();
            foreach (var g in recent.Where(e => Channels.IsTell(e.Type) && !e.Outgoing)
                                    .GroupBy(e => string.IsNullOrEmpty(e.SenderWorld) ? e.Sender : $"{e.Sender}@{e.SenderWorld}"))
                items.Add(($"{g.Count()} {(g.Count() == 1 ? "tell" : "tells")} from {ShortName(g.Key)}", ViewKey.OfWhisper(g.Key)));
            foreach (var g in recent.Where(e => e.Alert.Rule != null && !Channels.IsTell(e.Type))
                                    .GroupBy(e => Channels.ForType(e.Type)))
                if (g.Key is { } ch)
                    items.Add(($"{g.Count()} {(g.Count() == 1 ? "alert" : "alerts")} in {LinkshellNames.Display(Channels.Get(ch))}", ViewKey.Of(ch)));
        }
        if (items.Count == 0) return;
        awayItems = items;
        summarySince = since;
    }

    private void DrawAwaySummary()
    {
        if (summarySince is not { } since || awayItems.Count == 0) return;
        ImGui.SetCursorPos(ImGui.GetCursorPos() + new Vector2(16, 6));
        var mins = (int)(DateTime.Now - since).TotalMinutes;
        Label(T.ActionButton, $"While you were away ({(mins >= 60 ? $"{mins / 60} h {mins % 60} min" : $"{mins} min")}):");
        foreach (var (label, view) in awayItems.ToList())
        {
            ImGui.SameLine(0, 8);
            if (ImGui.SmallButton(label + "##away" + label))
            {
                Store.Select(view);
                awayItems.Remove((label, view));
            }
        }
        ImGui.SameLine(0, 12);
        if (ImGui.SmallButton("Dismiss##away"))
        {
            summarySince = null;
            awayItems.Clear();
        }
    }

    private void DrawDaySeparator(DateTime day)
    {
        var today = DateTime.Today;
        var label = day == today ? "Today" : day == today.AddDays(-1) ? "Yesterday"
                  : day.Year == today.Year ? day.ToString("ddd d MMM") : day.ToString("ddd d MMM yyyy");
        ImGui.Dummy(new Vector2(0, 4));
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var ls = ImGui.CalcTextSize(label);
        var mid = p.Y + ls.Y / 2f;
        var cx = p.X + w / 2f;
        dl.AddLine(new Vector2(p.X, mid), new Vector2(cx - ls.X / 2f - 8, mid), U32(T.Divider), 1f);
        dl.AddLine(new Vector2(cx + ls.X / 2f + 8, mid), new Vector2(p.X + w, mid), U32(T.Divider), 1f);
        dl.AddText(new Vector2(cx - ls.X / 2f, p.Y), U32(T.MutedText), label);
        ImGui.Dummy(new Vector2(0, ls.Y + 2));
    }

    private void DrawNewMessagesLine()
    {
        newLineY = ImGui.GetCursorPosY();
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos() + new Vector2(0, 6);
        var w = ImGui.GetContentRegionAvail().X;
        var red = T.UnreadBadge;
        var label = "New";
        var ls = ImGui.CalcTextSize(label);
        dl.AddLine(p, p + new Vector2(w - ls.X - 12, 0), U32(red), 1f);
        dl.AddText(p + new Vector2(w - ls.X, -ls.Y / 2f), U32(red), label);
        ImGui.Dummy(new Vector2(0, 12));
    }

    /// <summary>The search row above the messages (Ctrl+F).</summary>
    private void DrawSearchRow()
    {
        if (ImGui.GetIO().KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.F, false) && (hoveredLastFrame || IsTyping))
        {
            searchOpen = true;
            focusSearch = true;
        }
        if (!searchOpen)
            return;
        ImGui.SetCursorPos(ImGui.GetCursorPos() + new Vector2(16, 6));
        if (focusSearch)
        {
            ImGui.SetKeyboardFocusHere();
            focusSearch = false;
        }
        ImGui.SetNextItemWidth(MathF.Max(120f, ImGui.GetContentRegionAvail().X - 200f));
        ImGui.InputTextWithHint("##chatsearch", "Search messages and names…", ref searchText, 200);
        if (ImGui.IsItemFocused() && ImGui.IsKeyPressed(ImGuiKey.Escape))
            searchOpen = false;
        ImGui.SameLine();
        ImGui.Checkbox("All chats##searchall", ref searchAll);
        ImGui.SameLine();
        if (ImGui.SmallButton("Close##search"))
        {
            searchOpen = false;
            searchText = "";
        }
    }

    /// <summary>The messages to show, narrowed down by the search box.</summary>
    private IReadOnlyList<ChatEntry> ApplySearch(IReadOnlyList<ChatEntry> messages)
    {
        var q = searchText.Trim();
        if (!searchOpen || q.Length == 0)
            return messages;
        var source = searchAll ? Store.Everything : messages;
        return source.Where(e => e.Text.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                 e.Sender.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>Small buttons at the top right of the messages: search, pins, save log; and "jump to new".</summary>
    private void DrawMessagesToolbar()
    {
        var winPos = ImGui.GetWindowPos();
        var winW = ImGui.GetWindowWidth();
        var cursor = ImGui.GetCursorPos();

        // Jump back up to where you left off.
        if (newLineY >= 0 && newLineY < ImGui.GetScrollY())
        {
            ImGui.SetCursorScreenPos(winPos + new Vector2(winW / 2f - 80f, 6f));
            ImGui.PushStyleColor(ImGuiCol.Button, T.UnreadBadge);
            ImGui.PushStyleColor(ImGuiCol.Text, T.UnreadBadgeText);
            if (ImGui.SmallButton("Jump to new messages"))
                ImGui.SetScrollY(MathF.Max(0f, newLineY - 10f));
            ImGui.PopStyleColor(2);
        }

        var viewStr = ViewString(Store.Selected);
        var pins = Config.PinnedMessages.Where(p => p.View == viewStr).OrderBy(p => p.Time).ToList();
        var size = ImGui.GetFrameHeight();
        var x = winW - 20f - (size + 4f) * 4;
        bool Icon(string id, FontAwesomeIcon icon, string tip, bool on = false)
        {
            ImGui.SetCursorScreenPos(winPos + new Vector2(x, 6f));
            x += size + 4f;
            ImGui.PushStyleColor(ImGuiCol.Button, on ? T.ActionButton : T.ButtonIdle with { W = 0.8f });
            ImGui.PushStyleColor(ImGuiCol.Text, on ? ReadableOn(T.ActionButton) : T.MutedText);
            bool clicked;
            using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
                clicked = ImGui.Button(icon.ToIconString() + "##" + id, new Vector2(size));
            ImGui.PopStyleColor(2);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(tip);
            return clicked;
        }
        if (Icon("tsearch", FontAwesomeIcon.Search, "Search (Ctrl+F)", searchOpen))
        {
            searchOpen = !searchOpen;
            focusSearch = searchOpen;
        }
        if (Icon("tpins", FontAwesomeIcon.Thumbtack, pins.Count == 0 ? "Pinned messages (right-click a message to pin it)" : $"Pinned messages ({pins.Count})", pins.Count > 0))
            ImGui.OpenPopup("##pins");
        var drafts = Config.SavedDrafts.Where(d => d.View == viewStr).OrderByDescending(d => d.Saved).ToList();
        if (Icon("tdrafts", FontAwesomeIcon.FileAlt, drafts.Count == 0 ? "Saved drafts (keep unfinished posts for later)" : $"Saved drafts ({drafts.Count})", drafts.Count > 0))
            ImGui.OpenPopup("##drafts");
        if (Icon("tlog", FontAwesomeIcon.Save, "Save this chat as a log (text file and web page)"))
            SaveLog();

        ImGui.SetNextWindowSizeConstraints(new Vector2(320, 60), new Vector2(560, 480));
        if (ImGui.BeginPopup("##drafts"))
        {
            var current = Logical(input).Trim();
            ImGui.BeginDisabled(current.Length == 0);
            if (ImGui.Button("Save what's in the box as a draft"))
            {
                Config.SavedDrafts.Add(new SavedDraft { View = viewStr, Text = current });
                Config.Save();
            }
            ImGui.EndDisabled();
            ImGui.Separator();
            if (drafts.Count == 0)
                ImGui.TextColored(T.MutedText, "No saved drafts in this chat.");
            foreach (var d in drafts)
            {
                ImGui.PushID(d.GetHashCode());
                var preview = d.Text.Replace('\n', ' ');
                if (preview.Length > 70) preview = preview[..67] + "…";
                ImGui.TextColored(T.MutedText, $"{d.Saved:MMM d, HH:mm} · {d.Text.Split((char[])[' ', '\n'], StringSplitOptions.RemoveEmptyEntries).Length} words");
                ImGui.TextUnformatted(preview);
                if (ImGui.SmallButton("Use"))
                {
                    // Keep what you had in the box too, so nothing is lost.
                    if (current.Length > 0 && current != d.Text.Trim())
                        Config.SavedDrafts.Add(new SavedDraft { View = viewStr, Text = current });
                    Config.SavedDrafts.Remove(d);
                    Config.Save();
                    SetInputText(d.Text);
                    ImGui.CloseCurrentPopup();
                }
                ImGui.SameLine();
                if (ImGui.SmallButton("Delete"))
                {
                    Config.SavedDrafts.Remove(d);
                    Config.Save();
                }
                ImGui.Separator();
                ImGui.PopID();
            }
            ImGui.EndPopup();
        }

        ImGui.SetNextWindowSizeConstraints(new Vector2(320, 60), new Vector2(560, 480));
        if (ImGui.BeginPopup("##pins"))
        {
            if (pins.Count == 0)
                ImGui.TextColored(T.MutedText, "Nothing pinned here. Right-click a message → Pin message.");
            foreach (var pin in pins)
            {
                ImGui.PushID(pin.GetHashCode());
                ImGui.TextColored(T.MutedText, $"{pin.Time:MMM d, HH:mm}  {pin.Sender}");
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 500f);
                ImGui.TextUnformatted(SceneLogText(pin.Text));
                ImGui.PopTextWrapPos();
                if (ImGui.SmallButton("Copy")) ImGui.SetClipboardText(pin.Text);
                ImGui.SameLine();
                if (ImGui.SmallButton("Unpin"))
                {
                    Config.PinnedMessages.Remove(pin);
                    Config.Save();
                }
                ImGui.Separator();
                ImGui.PopID();
            }
            ImGui.EndPopup();
        }
        // Back to the end of the messages, with an empty item there: "stick to the bottom"
        // scrolls to the last item drawn, which must not be these buttons at the top.
        ImGui.SetCursorPos(cursor);
        ImGui.Dummy(Vector2.Zero);
    }

    // ------------------------------------------------------------------ notes on people, replies, logs

    private string noteKey = "", noteName = "", noteText = "";
    private bool openNoteEditor;

    private static string PersonKey(string name, string? world) =>
        string.IsNullOrEmpty(world) ? name : $"{name}@{world}";

    private void DrawNoteEditor()
    {
        if (openNoteEditor)
        {
            ImGui.OpenPopup("##personnote");
            openNoteEditor = false;
        }
        if (!ImGui.BeginPopup("##personnote"))
            return;
        ImGui.TextColored(T.HeaderText, $"Your note about {noteName}");
        ImGui.TextColored(T.MutedText, "Only you see this. It shows when you hover their name.");
        ImGui.InputTextMultiline("##notetext", ref noteText, 2000, new Vector2(320, 110));
        if (ImGui.Button("Save"))
        {
            if (noteText.Trim().Length == 0) Config.PersonNotes.Remove(noteKey);
            else Config.PersonNotes[noteKey] = noteText.Trim();
            Config.Save();
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
            ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    /// <summary>Starts a reply that quotes the message, sent where the message came from.</summary>
    private void ReplyTo(ChatEntry e)
    {
        var snippet = SceneLogText(e.Text).Trim();
        if (snippet.Length > 50) snippet = snippet[..47].TrimEnd() + "…";
        var quote = $"> {FormatName(e.Sender)}: \u201C{snippet}\u201D ";

        // In ALL, answer in the same channel (just this once).
        if (Store.Selected.Channel == ChannelId.General && Store.Selected.Whisper == null && Store.Selected.Pad == null)
        {
            if (Channels.IsTell(e.Type) && !string.IsNullOrEmpty(e.SenderWorld))
                TellFromAll($"{e.Sender}@{e.SenderWorld}");
            else if (Channels.ForType(e.Type) is { } ch && Channels.Get(ch).SendPrefix != null && ch != ChannelId.General)
                tempChannel = ch;
        }
        var rest = Logical(input);
        input = Wrap(quote + rest);
        lastHardBreaks = SoftWrap.HardBreaks(Logical(input));
        ClearPost();
        ImGuiP.ClearActiveID();
        refocusInput = true;
    }

    private static string SceneLogText(string s) =>
        new string(s.Where(c => c < '\uE000' || c > '\uF8FF').ToArray()).Replace(Plugin.IconSpace, " ");

    /// <summary>Saves what's on screen in this chat as a text file and a web page, then shows them.</summary>
    public void SaveLog()
    {
        var view = Store.Selected;
        var title = currentPad != null ? currentPad.Name
            : view.Whisper is { } w ? "Tells with " + ShortName(w)
            : CurrentFeed(view) is { } f ? f.Name
            : view.Channel is { } ch ? (ch == ChannelId.General ? "ALL" : LinkshellNames.Display(Channels.Get(ch)))
            : "Chat";
        var path = SceneLog.Save(title, shownMessages, Config,
            e => Config.FindPlayerColor(e.Sender, e.SenderWorld)?.Color ?? T.ColorFor(e.Type),
            e => Channels.IsTell(e.Type) ? T.TellColor : T.ColorFor(e.Type));
        if (path == null)
            ShowInputError("Nothing to save in this chat yet.");
        else
            Plugin.ChatGui.Print($"[XIVChatHub] Saved \"{title}\" ({shownMessages.Count} lines) to {path}");
    }

    // ------------------------------------------------------------------ game links

    private GameLink? menuLink;
    private bool openLinkMenu;
    private bool itemHoveredThisFrame;

    /// <summary>One piece of a game link (item, player, map flag, Party Finder, plugin link…).</summary>
    private void DrawGameLinkPiece(ImDrawListPtr dl, Vector2 p, string piece, Vector4 color, GameLink link,
                                   bool hovered, bool act)
    {
        if (link.Kind == GameLinkKind.Icon)
        {
            DrawGameIcon(dl, p, link.IconId);
            return;
        }
        if (link.Kind == GameLinkKind.Color)
        {
            Txt(dl, p, Config.GameTextColors ? link.Color with { W = color.W } : color, piece);
            return;
        }
        var sz = ImGui.CalcTextSize(piece, false, -1f);
        var baseCol = link.Kind is GameLinkKind.Map or GameLinkKind.PartyFinder or GameLinkKind.Plugin ? T.LinkColor
                    : link.Kind == GameLinkKind.Item && Config.ItemRarityColors && ItemLocations.RarityColor(link.Id) is { } rc ? rc
                    : color;
        var col = hovered ? Vector4.Lerp(baseCol, Vector4.One, 0.35f) with { W = baseCol.W } : baseCol;
        Txt(dl, p, col, piece);
        if (hovered || link.Kind is GameLinkKind.Map or GameLinkKind.PartyFinder or GameLinkKind.Plugin)
            dl.AddLine(p + new Vector2(0, sz.Y - 1f), p + new Vector2(sz.X, sz.Y - 1f), U32(col with { W = col.W * (hovered ? 1f : 0.5f) }), 1f);
        if (!hovered || !act)
            return;

        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        var left = ImGui.IsMouseClicked(ImGuiMouseButton.Left);
        var right = ImGui.IsMouseClicked(ImGuiMouseButton.Right);

        switch (link.Kind)
        {
            case GameLinkKind.Item:
                itemHoveredThisFrame = true;
                var tried = Config.GameItemTooltip && GameLinks.ShowItemTooltip(link.RawId);
                // Give the game a moment to open its tooltip; if it doesn't, show ours (and say why).
                if (!(tried && (GameLinks.ItemTooltipShowing || GameLinks.MsSinceTooltipRequest < 300)))
                    ItemLocationsTooltip(link, Config.GameItemTooltip
                        ? GameLinks.LastTooltipProblem ?? "the game's own tooltip didn't open" : null);
                if (left || right) OpenLinkMenu(link);
                break;

            case GameLinkKind.Player:
                ImGui.SetTooltip($"{link.Name}{(link.World != null ? " · " + link.World : "")}\nClick for options");
                if (left || right) OpenLinkMenu(link);
                break;

            case GameLinkKind.Map:
                ImGui.SetTooltip($"{link.Map?.PlaceName} {link.Map?.CoordinateString}\nClick to open the map at this flag");
                if (left) GameLinks.OpenMap(link);
                break;

            case GameLinkKind.PartyFinder:
                ImGui.SetTooltip("Click to open this Party Finder listing");
                if (left) GameLinks.OpenPartyFinder(link);
                break;

            case GameLinkKind.Plugin:
                ImGui.SetTooltip($"Link from {link.Plugin}\nClick to use it");
                if (left && !GameLinks.RunPluginLink(link))
                    ShowInputError($"{link.Plugin} isn't handling this link any more (was it reloaded?).");
                break;

            case GameLinkKind.Quest:
                ImGui.SetTooltip("Quest: " + GameLinks.QuestName(link.Id) + "\nClick to open it in your Journal");
                if (left) GameLinks.OpenQuest(link.Id);
                break;

            case GameLinkKind.Status:
                var (name, desc) = GameLinks.StatusInfo(link.Id);
                ImGui.BeginTooltip();
                ImGui.TextUnformatted(name);
                if (desc.Length > 0)
                {
                    ImGui.PushTextWrapPos(ImGui.GetFontSize() * 24f);
                    ImGui.TextColored(T.MutedText, desc);
                    ImGui.PopTextWrapPos();
                }
                ImGui.EndTooltip();
                break;
        }
    }

    private readonly Dictionary<uint, byte[]> iconBytes = new();

    /// <summary>Draws one of the game's little icons (role, gil, cross-world…) with Dalamud's text renderer.</summary>
    private void DrawGameIcon(ImDrawListPtr dl, Vector2 p, uint iconId)
    {
        if (!Config.ShowGameIcons || iconId == 0) return;
        if (!iconBytes.TryGetValue(iconId, out var bytes))
        {
            bytes = new Dalamud.Game.Text.SeStringHandling.SeString(
                new Dalamud.Game.Text.SeStringHandling.Payloads.IconPayload((Dalamud.Game.Text.SeStringHandling.BitmapFontIcon)iconId)).Encode();
            iconBytes[iconId] = bytes;
        }
        var cursor = ImGui.GetCursorScreenPos();
        try
        {
            var size = ImGui.GetFontSize();
            var dp = new Dalamud.Interface.ImGuiSeStringRenderer.SeStringDrawParams
            {
                TargetDrawList = dl,
                ScreenOffset = p,
                FontSize = size,
                WrapWidth = 4096f,
            };
            Dalamud.Interface.Utility.ImGuiHelpers.SeStringWrapped(bytes, ref dp);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Icon draw failed");
        }
        ImGui.SetCursorScreenPos(cursor);
    }

    /// <summary>The name as the "Display names as" setting wants it.</summary>
    private string FormatName(string name)
    {
        var parts = name.Split(' ', 2);
        if (parts.Length < 2 || Config.NameFormat == NameFormat.Full) return name;
        return Config.NameFormat switch
        {
            NameFormat.SurnameShort => $"{parts[0]} {parts[1][0]}.",
            NameFormat.ForenameShort => $"{parts[0][0]}. {parts[1]}",
            NameFormat.Initials => $"{parts[0][0]}. {parts[1][0]}.",
            _ => name,
        };
    }

    private void OpenLinkMenu(GameLink link)
    {
        GameLinks.HideItemTooltip();
        menuLink = link;
        openLinkMenu = true;
    }

    /// <summary>Called after drawing messages: hide the game's item tooltip once nothing is hovered.</summary>
    private void EndLinkFrame()
    {
        if (!itemHoveredThisFrame)
            GameLinks.HideItemTooltip();
        itemHoveredThisFrame = false;
        GameLinks.Tick();
    }

    /// <summary>XIVChatHub's own item box: where you keep it (also with Shift held).</summary>
    private void ItemLocationsTooltip(GameLink link, string? nativeProblem = null)
    {
        var where = ItemLocations.Find(link.Id, Config);
        ImGui.BeginTooltip();
        ImGui.TextUnformatted(ItemLocations.Name(link.Id) + (link.Hq ? " (HQ)" : ""));
        ImGui.Separator();
        if (where.Count == 0)
            ImGui.TextColored(T.MutedText, "Not found in your inventory, saddlebag, retainers or dresser.");
        foreach (var (place, count) in where)
            ImGui.TextUnformatted(count > 0 ? $"{place}  ×{count}" : place);
        if (!ItemLocations.RetainersKnown)
            ImGui.TextColored(T.MutedText, "Retainer names show after you use a summoning bell once.");
        ImGui.Spacing();
        ImGui.TextColored(T.MutedText, "Click for options");
        if (nativeProblem != null)
            ImGui.TextColored(T.MutedText, $"(Game tooltip: {nativeProblem})");
        ImGui.EndTooltip();
    }

    /// <summary>The menu for an item or player link.</summary>
    private void DrawLinkMenu()
    {
        if (openLinkMenu)
        {
            ImGui.OpenPopup("##linkmenu");
            openLinkMenu = false;
        }
        if (!ImGui.BeginPopup("##linkmenu"))
            return;
        var link = menuLink;
        if (link?.Kind == GameLinkKind.Item)
            DrawItemMenu(link);
        else if (link?.Kind == GameLinkKind.Player)
            DrawPlayerMenu(link);
        ImGui.EndPopup();
    }

    private void DrawItemMenu(GameLink link)
    {
        var name = ItemLocations.Name(link.Id);
        ImGui.TextColored(T.HeaderText, name + (link.Hq ? " (HQ)" : ""));
        ImGui.Separator();

        if (ImGui.BeginMenu("Where I keep it"))
        {
            var where = ItemLocations.Find(link.Id, Config);
            if (where.Count == 0) ImGui.TextDisabled("Not found");
            foreach (var (place, count) in where)
                ImGui.TextUnformatted(count > 0 ? $"{place}  ×{count}" : place);
            ImGui.EndMenu();
        }
        if (ImGui.MenuItem("Link in chat"))
            InsertText(ChatLinks.Item(link.RawId), isCommand: false);
        if (ImGui.MenuItem("Search for item (/isearch)"))
            plugin.Send($"/isearch {name}");
        if (ImGui.MenuItem("Try On"))
            GameLinks.TryOn(link.Id);
        var recipe = GameLinks.RecipeFor(link.Id);
        if (ImGui.MenuItem("Open its recipe", "", false, recipe != null) && recipe is { } rid)
            GameLinks.OpenRecipe(rid);
        if (ImGui.MenuItem("Recipes that use it"))
            GameLinks.RecipesUsing(link.Id);
        if (ImGui.MenuItem("Copy item name"))
            ImGui.SetClipboardText(name);
        ImGui.Separator();
        if (ImGui.MenuItem("Universalis (market prices)"))
            Dalamud.Utility.Util.OpenLink($"https://universalis.app/market/{link.Id}");
        if (ImGui.MenuItem("Garland Tools"))
            Dalamud.Utility.Util.OpenLink($"https://www.garlandtools.org/db/#item/{link.Id}");
        if (ImGui.MenuItem("Teamcraft"))
            Dalamud.Utility.Util.OpenLink($"https://ffxivteamcraft.com/db/en/item/{link.Id}");
    }

    private void DrawPlayerMenu(GameLink link)
    {
        if (string.IsNullOrEmpty(link.Name)) return;
        var key = link.World != null ? $"{link.Name}@{link.World}" : Plugin.NormalizeTellTarget(link.Name);
        ImGui.TextColored(T.HeaderText, link.Name + (link.World != null ? " · " + link.World : ""));
        ImGui.Separator();

        if (ImGui.MenuItem("Send Tell (open their tab)"))
            OpenWhisper(key);
        if (ImGui.MenuItem("Tell from ALL"))
            TellFromAll(key);

        var nearby = GameLinks.FindNearby(link.Name, link.World);
        if (ImGui.MenuItem("Target", "", false, nearby != null) && nearby != null)
            GameLinks.Target(nearby);
        if (ImGui.MenuItem("Examine", "", false, nearby != null) && nearby != null)
            GameLinks.Examine(nearby);
        if (ImGui.MenuItem("Adventurer Plate", "", false, nearby != null) && nearby != null)
            GameLinks.AdventurerPlate(nearby);
        if (nearby == null)
            ImGui.TextDisabled("(target, examine and plate need them nearby)");

        ImGui.Separator();
        if (ImGui.MenuItem("Copy name"))
            ImGui.SetClipboardText(link.Name);
        if (ImGui.MenuItem("Find on the Lodestone"))
            Dalamud.Utility.Util.OpenLink("https://na.finalfantasyxiv.com/lodestone/character/?q=" +
                                          GameLinks.Url(link.Name) + (link.World != null ? "&worldname=" + GameLinks.Url(link.World) : ""));
    }

    // ------------------------------------------------------------------ outlined text

    /// <summary>Chat text colour, or the single text colour if that's switched on.</summary>
    private Vector4 Chat(Vector4 c) => T.UseSingleTextColor ? T.SingleTextColor with { W = T.SingleTextColor.W * c.W } : c;

    /// <summary>Draws text at a position, with the theme's outline if that's switched on.</summary>
    /// <summary>A person's own outline colour, while drawing their name/text (see <see cref="WithOutline"/>).</summary>
    private Vector4? personOutline;

    /// <summary>Outline colour to use right now: the person's, else the theme's (if outlines are on).</summary>
    private Vector4? ActiveOutline => personOutline ?? (T.OutlineText ? T.OutlineColor : null);

    /// <summary>Runs <paramref name="draw"/> with this person's outline (if they have one).</summary>
    private void WithOutline(PlayerColor? pc, Action draw)
    {
        var previous = personOutline;
        if (pc is { Outline: true })
            personOutline = pc.OutlineColor;
        try { draw(); }
        finally { personOutline = previous; }
    }

    private void Txt(ImDrawListPtr dl, Vector2 pos, Vector4 col, string text)
    {
        if (ActiveOutline is { } outline && col.W > 0.05f)
        {
            var oc = U32(outline with { W = outline.W * col.W });
            var t = Math.Clamp(T.OutlineThickness, 0.5f, 3f);
            for (var dx = -1; dx <= 1; dx++)
                for (var dy = -1; dy <= 1; dy++)
                    if (dx != 0 || dy != 0)
                        dl.AddText(pos + new Vector2(dx * t, dy * t), oc, text);
        }
        dl.AddText(pos, U32(col), text);
    }

    private void Txt(ImDrawListPtr dl, Vector2 pos, uint col, string text) =>
        Txt(dl, pos, ImGui.ColorConvertU32ToFloat4(col), text);

    /// <summary>A line of chat text in a colour (outlined if enabled). Works with SameLine like ImGui.TextColored.</summary>
    /// <param name="exact">Use this colour as is (a person's colour), even with "one colour for all text" on.</param>
    private void Label(Vector4 col, string text, bool exact = false)
    {
        if (!exact)
            col = Chat(col);
        if (ActiveOutline == null)
        {
            ImGui.TextColored(col, text);
            return;
        }
        Txt(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos(), col, text);
        ImGui.Dummy(ImGui.CalcTextSize(text));
    }

    // Word layout for wrapped text is cached per message, so outlined/highlighted chat stays fast.
    private sealed class LayoutCache
    {
        public float Width;
        public float FontSize;
        public int HitsKey;
        public List<(string Piece, byte Kind, float X, int Line)> Items = [];
        public int Lines;
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, LayoutCache> layoutCache = new();

    private LayoutCache GetLayout(string text, List<AlertHit> hits, float width, IReadOnlyList<GameLink>? itemLinks = null)
    {
        var size = ImGui.GetFontSize();
        var hk = (hits.Aggregate(17, (h, x) => h * 31 + x.Start * 7 + x.Length) * 13 + (itemLinks?.Count ?? 0)) * 2 + (rpColorsOn ? 1 : 0);
        if (layoutCache.TryGetValue(text, out var c) && Math.Abs(c.Width - width) < 0.5f && c.FontSize == size && c.HitsKey == hk)
            return c;
        var items = Layout(text, hits, width, itemLinks);
        c = new LayoutCache { Width = width, FontSize = size, HitsKey = hk, Items = items, Lines = items.Count == 0 ? 1 : items[^1].Line + 1 };
        layoutCache.AddOrUpdate(text, c);
        return c;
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
            if (HasTextSelection && ImGui.MenuItem("Copy selected text", "Ctrl+C"))
                ImGui.SetClipboardText(SelectedText());
            if (hasPerson && ImGui.MenuItem("Reply (quote it)"))
                ReplyTo(e);
            if (ImGui.MenuItem("Copy text"))
                ImGui.SetClipboardText(e.Text);
            if (ImGui.MenuItem("Save this chat as a log"))
                SaveLog();
            var viewStr = ViewString(Store.Selected);
            var pinned = Config.PinnedMessages.FirstOrDefault(p => p.View == viewStr && p.Time == e.Time && p.Text == e.Text);
            if (ImGui.MenuItem(pinned != null ? "Unpin message" : "Pin message"))
            {
                if (pinned != null) Config.PinnedMessages.Remove(pinned);
                else Config.PinnedMessages.Add(new PinnedMessage { View = viewStr, Time = e.Time, Sender = e.Sender, Text = e.Text });
                Config.Save();
            }
            if (!string.IsNullOrEmpty(e.Sender) && ImGui.MenuItem("Copy name"))
                ImGui.SetClipboardText(e.Sender);
            if (hasPerson && !string.IsNullOrEmpty(e.SenderWorld) && ImGui.MenuItem($"Whisper {e.Sender} (open their tab)"))
                OpenWhisper($"{e.Sender}@{e.SenderWorld}");
            if (hasPerson && !string.IsNullOrEmpty(e.SenderWorld) && ImGui.MenuItem($"Tell {e.Sender} from ALL"))
                TellFromAll($"{e.Sender}@{e.SenderWorld}");
            if (hasPerson && ImGui.BeginMenu("Target, Examine, Plate…"))
            {
                DrawPlayerMenu(new GameLink { Kind = GameLinkKind.Player, Name = e.Sender, World = string.IsNullOrEmpty(e.SenderWorld) ? null : e.SenderWorld });
                ImGui.EndMenu();
            }
            if (hasPerson && ImGui.MenuItem($"Note about {e.Sender}…"))
            {
                noteKey = PersonKey(e.Sender, e.SenderWorld);
                noteName = e.Sender;
                noteText = Config.PersonNotes.TryGetValue(noteKey, out var existing) ? existing : "";
                openNoteEditor = true;
            }
            if (hasPerson && ImGui.MenuItem($"Block {e.Sender}"))
            {
                var who = PersonKey(e.Sender, e.SenderWorld);
                if (!Config.BlockedPeople.Contains(who, StringComparer.OrdinalIgnoreCase))
                    Config.BlockedPeople.Add(who);
                Config.Save();
                Plugin.ChatGui.Print($"[XIVChatHub] Blocked {who}. Their new messages won't show (undo in Settings → General → Blocked).");
            }
            if (hasPerson && ImGui.BeginMenu($"Colour for {e.Sender}"))
            {
                PlayerColorEditor(e.Sender, e.SenderWorld);
                ImGui.EndMenu();
            }
            if (hasPerson && ImGui.BeginMenu($"Add {e.Sender} to a pad"))
            {
                var person = string.IsNullOrEmpty(e.SenderWorld) ? e.Sender : $"{e.Sender}@{e.SenderWorld}";
                foreach (var p in plugin.Pads.Pads)
                {
                    var member = plugin.Pads.IsMember(p, e.Sender, e.SenderWorld);
                    if (ImGui.MenuItem(p.Name, "", member, !member))
                        plugin.Pads.AddPerson(p, person);
                }
                if (plugin.Pads.Pads.Count > 0)
                    ImGui.Separator();
                if (ImGui.MenuItem("New pad with them"))
                {
                    var created = plugin.Pads.Create(e.Sender.Split(' ')[0], [person]);
                    Store.Select(ViewKey.OfPad(created.Id));
                }
                ImGui.EndMenu();
            }
            if (e.Outgoing && Channels.IsTell(e.Type) && ImGui.BeginMenu($"Colour for {e.Target}"))
            {
                PlayerColorEditor(e.Target, e.TargetWorld);
                ImGui.EndMenu();
            }

            // An alert fired on this line: offer to ignore it when it's part of a phrase ("Blood Rose").
            if (e.Alert.RuleHits.Count > 0 && ImGui.BeginMenu("Don't alert for…"))
            {
                foreach (var (hit, rule) in e.Alert.RuleHits.DistinctBy(h => (h.Hit.Start, h.Rule)))
                {
                    var word = e.Text.Substring(hit.Start, hit.Length);
                    ImGui.TextDisabled($"\"{word}\" ({rule.Name})");
                    foreach (var phrase in IgnoreCandidates(e.Text, hit))
                    {
                        if (ImGui.MenuItem($"  \"{phrase}\"##{rule.Name}{hit.Start}{phrase}"))
                            AddIgnorePhrase(rule, phrase);
                    }
                    ImGui.SetNextItemWidth(200);
                    if (ImGui.InputTextWithHint($"##ign{rule.Name}{hit.Start}", "or type a phrase, Enter", ref ignoreCustom, 60,
                            ImGuiInputTextFlags.EnterReturnsTrue) && ignoreCustom.Trim().Length > 0)
                    {
                        AddIgnorePhrase(rule, ignoreCustom.Trim());
                        ignoreCustom = "";
                        ImGui.CloseCurrentPopup();
                    }
                    ImGui.Spacing();
                }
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

        var outline = pc.Outline;
        if (ImGui.Checkbox("Outline", ref outline)) { pc.Outline = outline; Config.Save(); }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Give their name (and any text you colour for them) an outline in this colour,\n" +
                             "even if outlines are off in Appearance. Thickness follows Appearance → Text style.");
        if (pc.Outline)
        {
            ImGui.SameLine();
            var oc = pc.OutlineColor;
            if (ImGui.ColorEdit4("Outline colour##pco", ref oc, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoAlpha))
                pc.OutlineColor = oc;
            if (ImGui.IsItemDeactivatedAfterEdit())
                Config.Save();
        }

        ColorPreview(pc, name);

        var msgs = pc.ColorMessages;
        if (ImGui.Checkbox("Colour their messages too", ref msgs)) { pc.ColorMessages = msgs; Config.Save(); }
        var tells = pc.ColorTellText;
        if (ImGui.Checkbox("Colour the text of their tells too", ref tells)) { pc.ColorTellText = tells; Config.Save(); }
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

    /// <summary>
    /// How this person will look in chat with the current theme: their name (and text, if
    /// coloured) on the chat background, with the outline if it's switched on.
    /// </summary>
    private void ColorPreview(PlayerColor pc, string name)
    {
        var dl = ImGui.GetWindowDrawList();
        var lineH = ImGui.GetTextLineHeight();
        var width = MathF.Max(ImGui.GetContentRegionAvail().X, 240f);
        var p = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, lineH * 3 + 16);
        dl.AddRectFilled(p, p + size, U32(T.MainBackground with { W = 1f }), 6f);
        dl.AddRect(p, p + size, U32(T.Divider), 6f);

        var x = p.X + 10;
        var y = p.Y + 6;
        Txt(dl, new Vector2(x, y), T.MutedText, "Preview");
        y += lineH + 2;

        // Line 1: [FC] Name 12:34
        var tag = "[FC] ";
        Txt(dl, new Vector2(x, y), Chat(T.ChannelColor(ChannelId.FreeCompany)), tag);
        var nx = x + ImGui.CalcTextSize(tag).X;
        WithOutline(pc, () => Txt(dl, new Vector2(nx, y), pc.Color, name));
        Txt(dl, new Vector2(nx + ImGui.CalcTextSize(name).X + 8, y), Chat(T.MutedText), FormatTime(DateTime.Now));
        y += lineH;

        // Line 2: their message text
        var text = pc.ColorMessages ? pc.Color : Chat(T.ColorMessageTextByChannel ? T.ChannelColor(ChannelId.FreeCompany) : T.Text);
        var msgY = y;
        WithOutline(pc.ColorMessages ? pc : null, () => Txt(dl, new Vector2(x, msgY), text, "Hey! Want to run some maps?"));

        ImGui.Dummy(size);
        if (T.UseSingleTextColor)
            ImGui.TextDisabled("\"One colour for all text\" is on: people's colours still win.");
    }

    // =====================================================================================
    // Input box + spell check
    // =====================================================================================

    // ------------------------------------------------------------------ message box state

    // The message box wraps text itself: it inserts "soft" line breaks (\r\n) that are never sent.
    // Real line breaks (Shift/Ctrl+Enter) are plain \n and start a new paragraph / part.
    private const string SoftBreak = "\r\n";
    private float wrapWidth = 300f;
    private float wrapWidthApplied = -1f;
    private bool barVisible;

    // A long post being sent part by part.
    private List<string>? postFinal;      // the parts as they'll be sent (with " (1/3)")
    private List<string>? postBodies;     // the same parts without markers (shown in the box)
    private int postIndex;
    private string? postSource;           // the box text when the post was planned (to spot edits)
    private string postTypedPrefix = "";  // a /command typed in front, kept on what's left

    private string? inputError;
    private long inputErrorTick;

    /// <summary>The message box text without soft wraps (what will actually be sent).</summary>
    private static string Logical(string s) => SoftWrap.Logical(s);

    private int lastHardBreaks;
    private int lastCursorChar;

    private void ShowInputError(string message)
    {
        inputError = message;
        inputErrorTick = Environment.TickCount64;
        refocusInput = true; // stay in the box so you can fix it
    }

    private void ClearPost()
    {
        postFinal = null;
        postBodies = null;
        postIndex = 0;
        postSource = null;
        postTypedPrefix = "";
    }

    /// <summary>Wraps text to the box width with soft breaks (needs the chat font pushed).</summary>
    private string Wrap(string logical) => SoftWrap.Wrap(logical, t => ImGui.CalcTextSize(t).X, wrapWidth);

    private static int CharIndex(ReadOnlySpan<byte> bytes, int byteIndex) =>
        System.Text.Encoding.UTF8.GetCharCount(bytes[..Math.Clamp(byteIndex, 0, bytes.Length)]);

    private static int ByteIndex(string s, int charIndex) =>
        System.Text.Encoding.UTF8.GetByteCount(s.AsSpan(0, Math.Clamp(charIndex, 0, s.Length)));

    /// <summary>Re-wraps the box's own buffer while you type, keeping the cursor in the same place.</summary>
    private void RewrapBuffer(ImGuiInputTextCallbackDataPtr data, bool afterEdit)
    {
        var bytes = data.BufTextSpan;
        var raw = System.Text.Encoding.UTF8.GetString(bytes);
        var cursor = CharIndex(bytes, data.CursorPos);

        var (logical, logicalCursor) = SoftWrap.Repair(raw, cursor, afterEdit ? lastHardBreaks : int.MaxValue);
        var wrapped = Wrap(logical);
        wrapWidthApplied = wrapWidth;
        lastHardBreaks = SoftWrap.HardBreaks(logical);
        if (wrapped == raw)
            return;

        var newCursor = SoftWrap.MapCursor(wrapped, logicalCursor);
        data.DeleteChars(0, data.BufTextLen);
        data.InsertChars(0, wrapped);
        var cb = ByteIndex(wrapped, newCursor);
        data.CursorPos = cb;
        data.SelectionStart = data.SelectionEnd = cb;
        lastCursorChar = newCursor;
    }

    /// <summary>Height of the message box area (box + status bar + margins), for laying out the chat above it.</summary>
    private float InputAreaHeight()
    {
        var lineH = ImGui.GetTextLineHeight();
        var lines = Math.Clamp(input.Count(c => c == '\n') + 1, 1, Math.Max(1, Config.MaxInputLines));
        var box = lines * lineH + 16f;
        return box + (barVisible ? lineH + 10f : 0f) + 14f;
    }

    /// <summary>What a message would be sent as: the command put in front of every part, and the text.</summary>
    private (string Prefix, string Body, bool Chunkable, string TypedPrefix)? PlanSend(string text, ChannelDef? def, WhisperThread? thread, PadConfig? pad)
    {
        text = text.Trim();
        if (text.StartsWith('/'))
        {
            var space = text.IndexOfAny([' ', '\n']);
            var cmd = space < 0 ? text : text[..space];
            var rest = space < 0 ? "" : text[(space + 1)..].TrimStart();
            var lower = cmd.ToLowerInvariant();

            if (CommandChannels.ContainsKey(lower) || lower is "/em" or "/emote" or "/e" or "/echo" or "/r" or "/reply")
                return (cmd + " ", rest, true, cmd + " ");

            if (lower is "/t" or "/tell")
            {
                // Target: "<t>", "First Last" or "First Last@World".
                var words = rest.Split(' ', 3);
                int take;
                if (words.Length > 0 && words[0].StartsWith('<')) take = 1;
                else if (words.Length > 0 && words[0].Contains('@')) take = 1;
                else take = Math.Min(2, words.Length);
                var target = string.Join(' ', words.Take(take));
                var body = string.Join(' ', words.Skip(take));
                var prefix = $"{cmd} {target} ";
                return (prefix, body, true, prefix);
            }

            // Any other command (/gs, /xlsettings…) is sent once, as typed.
            return (text, "", false, "");
        }

        if (pad != null) return (PadSendPrefix(pad), text, true, "");
        if (thread != null) return ($"/tell {thread.Key} ", text, true, "");
        if (def?.Id == ChannelId.General && tempChannel is { } tc && Channels.Get(tc).SendPrefix is { } tp) return (tp, text, true, "");
        if (def?.Id == ChannelId.General && allTellTarget != null) return ($"/tell {allTellTarget} ", text, true, "");
        if (def?.SendPrefix != null) return (def.SendPrefix, text, true, "");
        return null;
    }

    // ------------------------------------------------------------------ message box

    private void DrawInput(ViewKey view, WhisperThread? thread)
    {
        var def = view.Channel.HasValue ? Channels.Get(view.Channel.Value) : null;
        var pad = currentPad;

        // GPose: some kinds of chat can't be sent. Show the box, but locked, with a note.
        var gposeBlocked = Plugin.ClientState.IsGPosing && !CanSendInGpose(def, thread, pad);

        string hint;
        if (gposeBlocked) hint = thread != null || (pad?.SendTo.StartsWith("tell:") ?? false)
            ? "Tells can't be sent while in GPose"
            : "This chat can't be sent while in GPose";
        else if (pad != null) hint = $"Message ({PadSendLabel(pad)}) from {pad.Name}";
        else if (thread != null) hint = $"Message @{thread.Name}";
        else if (def!.Id == ChannelId.General && tempChannel is { } th) hint = $"Message #{Channels.Get(th).Name.ToLowerInvariant().Replace(' ', '-')} (just this one)";
        else if (def.Id == ChannelId.General && allTellTarget != null) hint = $"Tell @{ShortName(allTellTarget)} (from ALL)";
        else if (def.Id == ChannelId.General) hint = GameActiveChannelHint();
        else if (def.SendPrefix != null) hint = $"Message #{LinkshellNames.Display(def).ToLowerInvariant().Replace(' ', '-')}";
        else hint = "You can't send messages here — type a /command or pick another channel";

        var logical = Logical(input);
        var plan = PlanSend(logical, def, thread, pad);

        // ---- status bar above the box: errors, or progress through a long post
        string? barText = null;
        Vector4 barColor = T.MutedText;
        var showCancel = false;
        List<string>? previewParts = null;
        if (inputError != null && Environment.TickCount64 - inputErrorTick < 6000)
        {
            barText = inputError;
            barColor = T.SpellError;
        }
        else if (postFinal != null && postSource == logical.Trim())
        {
            barText = $"Long post: part {postIndex + 1} of {postFinal.Count} is next. Press Enter to send it.";
            barColor = T.ActionButton;
            showCancel = true;
            previewParts = postFinal.Skip(postIndex).ToList();
        }
        else if (plan is { Chunkable: true } pl && pl.Body.Length > 0)
        {
            var parts = Chunker.SplitDetailed(pl.Body, Chunker.Bytes(pl.Prefix), Config.NumberParts).Final;
            if (parts.Count > 1)
            {
                barText = $"Long post: it will be sent in {parts.Count} parts. Enter sends part 1, then Enter again for each next part.";
                previewParts = parts;
            }
        }
        // A word count while you write something longer.
        if (barText == null && Config.ShowWordCount && IsTyping)
        {
            var words = Logical(input).Split((char[])[' ', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries).Length;
            if (words >= 25)
            {
                barText = $"{words} words";
                barColor = T.MutedText;
            }
        }
                if (barText == null && plugin.PendingSends > 0)
        {
            var n = plugin.PendingSends;
            barText = n == 1 ? "Sending… (spacing messages out so the game doesn't drop them)"
                             : $"Sending… {n} messages waiting (spaced out so the game doesn't drop them)";
            barColor = T.MutedText;
        }
        var showStopTell = false;
        if (barText == null && def?.Id == ChannelId.General && thread == null && pad == null && allTellTarget != null)
        {
            barText = $"Sending tells to {allTellTarget} from ALL. /s, /p, /fc… or Stop to go back.";
            barColor = T.TellColor;
            showStopTell = true;
        }
        if (barText == null || showStopTell)
            inputError = null;
        barVisible = barText != null;

        if (barText != null)
        {
            ImGui.SetCursorPos(ImGui.GetCursorPos() + new Vector2(18, 4));
            Label(barColor, barText);
            if (previewParts != null && ImGui.IsItemHovered())
            {
                ImGui.BeginTooltip();
                ImGui.PushTextWrapPos(ImGui.GetFontSize() * 30f);
                for (var i = 0; i < previewParts.Count; i++)
                {
                    ImGui.TextColored(T.ActionButton, $"Part {i + 1 + (postFinal != null && postSource == logical.Trim() ? postIndex : 0)}");
                    ImGui.TextUnformatted(previewParts[i]);
                    ImGui.Spacing();
                }
                ImGui.PopTextWrapPos();
                ImGui.EndTooltip();
            }
            if (showStopTell)
            {
                ImGui.SameLine(0, 12);
                if (ImGui.SmallButton("Stop"))
                {
                    allTellTarget = null;
                    refocusInput = true;
                }
            }
            if (showCancel)
            {
                ImGui.SameLine(0, 12);
                if (ImGui.SmallButton("Discard the rest"))
                {
                    ClearPost();
                    input = "";
                }
            }
        }

        // ---- the box
        var framePadding = new Vector2(12, 8);
        ImGui.SetCursorPos(new Vector2(16, ImGui.GetCursorPos().Y + 6));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, T.InputBackground);
        ImGui.PushStyleColor(ImGuiCol.Text, Config.ColorInputByChannel ? InputColor(def, thread) : T.InputText);
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, T.MutedText);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 8f);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, framePadding);

        var atButtonW = ImGui.GetFrameHeight() + 8f;
        var boxW = ImGui.GetContentRegionAvail().X - 16 - atButtonW - 6;

        // ALL (and feeds) send to the game's channel: a picker for it, left of the box.
        if (def?.Id == ChannelId.General && thread == null && pad == null)
        {
            var pickerW = DrawChannelPicker(ImGui.GetTextLineHeight() + framePadding.Y * 2);
            ImGui.SameLine(0, 6);
            boxW -= pickerW + 6;
        }
        var lineH = ImGui.GetTextLineHeight();
        var lineCount = input.Count(c => c == '\n') + 1;
        var maxLines = Math.Max(1, Config.MaxInputLines);
        var boxH = Math.Clamp(lineCount, 1, maxLines) * lineH + framePadding.Y * 2;
        wrapWidth = MathF.Max(40f, boxW - framePadding.X * 2 - (lineCount > maxLines ? ImGui.GetStyle().ScrollbarSize : 0f) - 4f);

        // When you're not typing in it, keep the text wrapped to the current width.
        if (!IsTyping)
        {
            var logicalNow = Logical(input);
            var wrapped = Wrap(logicalNow);
            if (wrapped != input) input = wrapped;
            lastHardBreaks = SoftWrap.HardBreaks(logicalNow);
            lastCursorChar = input.Length;
        }

        if (refocusInput && !gposeBlocked)
        {
            ImGui.SetKeyboardFocusHere();
            refocusInput = false;
            pendingCursorEnd = true; // don't let ImGui select everything on focus
        }

        UpdateSuggestions();
        HandleHistoryKeys();
        HandleViewKeys();
        HandleFlagLinking();
        // Esc in an empty box while telling from ALL: back to the normal channel.
        if (IsTyping && allTellTarget != null && suggestions.Count == 0 && Logical(input).Length == 0 &&
            ImGui.IsKeyPressed(ImGuiKey.Escape))
            allTellTarget = null;

        // Shift+Enter makes a new line too (ImGui only knows Ctrl+Enter).
        var io = ImGui.GetIO();
        var fakedCtrl = IsTyping && io.KeyShift && !io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.Enter);
        if (fakedCtrl) io.KeyCtrl = true;

        var wasTyping = IsTyping;
        ImGui.BeginDisabled(gposeBlocked);
        var submitted = ImGui.InputTextMultiline("##chatinput", ref input, 6000, new Vector2(boxW, boxH),
            ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.CtrlEnterForNewLine |
            ImGuiInputTextFlags.CallbackAlways | ImGuiInputTextFlags.CallbackCompletion |
            ImGuiInputTextFlags.CallbackHistory | ImGuiInputTextFlags.CallbackEdit |
            ImGuiInputTextFlags.CallbackCharFilter,
            inputCallback);
        ImGui.EndDisabled();

        if (fakedCtrl) io.KeyCtrl = false;

        var rightClickedBox = !gposeBlocked && ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right);
        if (rightClickedBox)
        {
            // Remember what was selected: opening the menu takes focus away from the box.
            menuSel = wasTyping ? (Math.Min(selRawStart, selRawEnd), Math.Max(selRawStart, selRawEnd)) : (input.Length, input.Length);
            menuSel = (Math.Clamp(menuSel.Start, 0, input.Length), Math.Clamp(menuSel.End, 0, input.Length));
            spellTarget = null;
            spellSuggestions = [];
        }

        // Ctrl+C / Ctrl+X: copy the text without the box's own line wrapping.
        if (wasTyping && io.KeyCtrl && (ImGui.IsKeyPressed(ImGuiKey.C) || ImGui.IsKeyPressed(ImGuiKey.X)))
            CleanClipboard();

        var inputActive = ImGui.IsItemActive();
        IsTyping = inputActive;
        var inputMin = ImGui.GetItemRectMin();
        var inputMax = ImGui.GetItemRectMax();

        // Placeholder text (multi-line boxes don't have one built in).
        if (Logical(input).Length == 0)
            Txt(ImGui.GetWindowDrawList(), inputMin + framePadding, gposeBlocked ? T.SpellError : T.MutedText, hint);

        if (!gposeBlocked && lineCount <= maxLines)
            DrawSpellCheck(framePadding);
        if (rightClickedBox)
            openSpellMenu = true; // Cut / Copy / Paste (plus spelling fixes when on a misspelled word)

        // Auto-translate button at the end of the message box (Tab does the same).
        ImGui.SameLine(0, 6);
        ImGui.PushStyleColor(ImGuiCol.Button, T.InputBackground);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, T.ButtonIdle with { W = 1f });
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, T.ActionButton);
        bool atClicked;
        ImGui.BeginDisabled(gposeBlocked);
        using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
            atClicked = ImGui.Button(FontAwesomeIcon.Language.ToIconString() + "##at", new Vector2(atButtonW, MathF.Min(inputMax.Y - inputMin.Y, ImGui.GetFrameHeight() + 4)));
        ImGui.EndDisabled();
        ImGui.PopStyleColor(3);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Auto-translate (Tab): phrases everyone sees in their own language");
        if (atClicked)
            openAtPicker = true;

        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(3);

        DrawSpellMenu();
        DrawSuggestions(inputActive, inputMin, inputMax);
        DrawAutoTranslatePicker(inputMin, inputMax);

        if (!submitted || gposeBlocked)
            return;

        logical = Logical(input);

        // Enter while a suggestion is highlighted fills it in (unless the command is already complete).
        if (suggestions.Count > 0 && !plugin.Commands.IsExact(logical) && ItemSearchQuery(logical) == null)
        {
            AcceptSuggestion(suggestions[suggestionIndex]);
            return;
        }

        // Like the game: Enter on an empty box leaves it; after sending, leave it too (if set).
        refocusInput = !Config.LeaveBoxAfterSending;
        ImGuiP.ClearActiveID(); // let go of the keyboard; refocusInput brings it back when needed
        scrollToBottom = true;
        var text = logical.Trim();
        if (text.Length == 0)
        {
            ClearPost();
            input = "";
            refocusInput = false;
            return;
        }

        // /cl (/clearlog): empty XIVChatHub too, then let the game clear its own log.
        if (text.Equals("/cl", StringComparison.OrdinalIgnoreCase) || text.Equals("/clearlog", StringComparison.OrdinalIgnoreCase))
        {
            RecordHistory(text);
            Store.ClearMessages();
            plugin.Archive.Clear();
            foreach (var padCfg in Config.Pads)
                plugin.Pads.MarkRead(padCfg.Id);
            plugin.Send("/clearlog");
            ClearPost();
            input = "";
            return;
        }

        // /chatlog name|time|fontsize|call: change XIVChatHub's matching settings too.
        if (text.StartsWith("/chatlog ", StringComparison.OrdinalIgnoreCase))
            ApplyChatlogCommand(text[9..].Trim());

        // /isearch: XIVChatHub's own item search (with where things are).
        if (Config.OwnItemSearch && ItemSearchQuery(text) is { } searchFor)
        {
            RecordHistory(text);
            RunItemSearch(searchFor);
            ClearPost();
            input = "";
            return;
        }

        // "/t First Last" (or Name@World) with no message: tell that person from here.
        if (BareTellTarget(text) is { } tellKey)
        {
            RecordHistory(text);
            if (view.Channel == ChannelId.General) TellFromAll(tellKey);
            else OpenWhisper(tellKey);
            ClearPost();
            input = "";
            return;
        }

        // "/s", "/fc", "/p"… on their own switch channel, like the game's chat box.
        if (CommandChannels.TryGetValue(text, out var switchTo))
        {
            allTellTarget = null;
            RecordHistory(text);
            SwitchChannel(switchTo, view);
            ClearPost();
            input = "";
            return;
        }

        plan = PlanSend(text, def, thread, pad);
        if (plan is not { } p)
        {
            ShowInputError("You can't send messages here. Type a /command, or pick another channel.");
            return;
        }

        // A typed /tell (or other blocked chat) while in GPose.
        if (Plugin.ClientState.IsGPosing && IsGposeBlockedPrefix(p.Prefix))
        {
            ShowInputError("That chat can't be sent while in GPose.");
            return;
        }

        if (!p.Chunkable)
        {
            var single = text.Replace('\n', ' ');
            if (ChatSender.Validate(single) is { } err)
            {
                ShowInputError(err);
                return;
            }
            RecordHistory(text);
            plugin.Send(single);
            ClearPost();
            input = "";
            return;
        }

        // Long posts go out one part per Enter.
        if (postFinal == null || postSource != text)
        {
            var (bodies, final) = Chunker.SplitDetailed(p.Body, Chunker.Bytes(p.Prefix), Config.NumberParts);
            if (final.Count == 0)
            {
                ClearPost();
                input = "";
                return;
            }
            postBodies = bodies;
            postFinal = final;
            postIndex = 0;
            postTypedPrefix = p.TypedPrefix;
        }

        var outgoing = p.Prefix + postFinal[postIndex];
        if (ChatSender.Validate(outgoing) is { } error)
        {
            ShowInputError(error);
            return;
        }

        if (postIndex == 0)
            RecordHistory(text);
        plugin.Send(outgoing);
        postIndex++;
        inputError = null;

        if (postIndex >= postFinal.Count)
        {
            ClearPost();
            input = "";
        }
        else
        {
            // Leave what's still to send in the box, so the next Enter sends the next part.
            refocusInput = true;
            var remaining = postTypedPrefix + string.Join("\n", postBodies!.Skip(postIndex));
            input = remaining;
            postSource = remaining.Trim();
        }
    }

    // ------------------------------------------------------------------ GPose

    /// <summary>Key used for GPose rules: a ChannelId name, or "Tell".</summary>
    private static string GposeKeyForPrefix(string prefix)
    {
        var cmd = prefix.Trim().Split(' ')[0].ToLowerInvariant();
        if (cmd is "/t" or "/tell" or "/r" or "/reply") return AlertRule.TellChannel;
        if (cmd is "/em" or "/emote") return ChannelId.Say.ToString(); // custom emotes go to people nearby, like Say
        return CommandChannels.TryGetValue(cmd, out var ch) ? ch.ToString() : "";
    }

    private bool IsGposeBlockedPrefix(string prefix)
    {
        var key = GposeKeyForPrefix(prefix);
        return key.Length > 0 && Config.GposeBlocked!.Contains(key);
    }

    /// <summary>Can this view's chat be sent while in GPose?</summary>
    private bool CanSendInGpose(ChannelDef? def, WhisperThread? thread, PadConfig? pad)
    {
        if (thread != null) return !Config.GposeBlocked!.Contains(AlertRule.TellChannel);
        if (pad != null) return !IsGposeBlockedPrefix(PadSendPrefix(pad));
        if (def == null || def.Id is ChannelId.General or ChannelId.System or ChannelId.Battle) return true;
        return !Config.GposeBlocked!.Contains(def.Id.ToString());
    }

    /// <summary>For the channel bar: is this channel / whisper / pad unusable right now (GPose)?</summary>
    private bool GposeGreyed(ChannelId? channel = null, bool whisper = false, PadConfig? pad = null)
    {
        if (!Plugin.ClientState.IsGPosing) return false;
        if (whisper) return Config.GposeBlocked!.Contains(AlertRule.TellChannel);
        if (pad != null) return IsGposeBlockedPrefix(PadSendPrefix(pad));
        if (channel is { } c && c is not ChannelId.General and not ChannelId.System and not ChannelId.Battle) return Config.GposeBlocked!.Contains(c.ToString());
        return false;
    }

    /// <summary>Remember which chat is open, so a reload or update comes back to it.</summary>
    private static string ViewString(ViewKey view) =>
        view.Feed is { } fid ? $"f:{fid}"
        : view.Pad is { } id ? $"p:{id}"
        : view.Whisper is { } w ? $"w:{w}"
        : view.Channel is { } c ? $"c:{c}"
        : "";

    private void RememberView(ViewKey view)
    {
        var key = ViewString(view);
        if (Config.LastView == key)
            return;
        Config.LastView = key;
        Config.Save();
    }

    // ------------------------------------------------------------------ sent history (Up / Down)

    private readonly List<string> sentHistory = new();
    private int historyIndex = -1;       // which one is in the box; -1 = not browsing
    private string? historyShown;        // the text we put there
    private bool editedSinceRecall;      // you typed/deleted since the last recall: stop browsing
    private const int HistoryLimit = 10;
    private string? historyReplace;      // waiting to be swapped into the box

    /// <summary>Remembers what you sent, like the game's chat box does.</summary>
    private void RecordHistory(string text)
    {
        tempChannel = null; // "just this one" is used up
        newSince = null;    // you've joined in: no "New messages" line any more
        text = text.Trim();
        historyIndex = -1;
        historyShown = null;
        if (text.Length == 0)
            return;
        if (sentHistory.Count > 0 && sentHistory[^1] == text)
            return;
        sentHistory.Remove(text);
        sentHistory.Add(text);
        while (sentHistory.Count > HistoryLimit)
            sentHistory.RemoveAt(0);
    }

    /// <summary>
    /// Up in an empty box brings back your last message; keep pressing for older ones, Down for
    /// newer (past the newest empties the box). Only while the box is empty or still showing a
    /// recalled message, so it never throws away something you're writing.
    /// </summary>
    private void HandleHistoryKeys()
    {
        if (!IsTyping || sentHistory.Count == 0 || suggestions.Count > 0)
            return;
        var io = ImGui.GetIO();
        if (io.KeyCtrl || io.KeyAlt || io.KeyShift)
            return;

        var current = Logical(input).Trim();
        // Still browsing as long as you haven't typed or deleted anything since the last recall.
        var browsing = historyIndex >= 0 && !editedSinceRecall && historyReplace == null;
        if (!browsing && historyReplace == null)
            historyIndex = -1;
        if (historyReplace != null)
            return; // the last recall hasn't reached the box yet

        if (ImGui.IsKeyPressed(ImGuiKey.UpArrow) && (current.Length == 0 || browsing))
        {
            historyIndex = historyIndex < 0 ? sentHistory.Count - 1 : Math.Max(0, historyIndex - 1);
            ShowHistory(sentHistory[historyIndex]);
        }
        else if (ImGui.IsKeyPressed(ImGuiKey.DownArrow) && browsing)
        {
            if (historyIndex < sentHistory.Count - 1)
            {
                historyIndex++;
                ShowHistory(sentHistory[historyIndex]);
            }
            else
            {
                historyIndex = -1;
                historyShown = null;
                historyReplace = "";
                editedSinceRecall = false;
            }
        }
    }

    private void ShowHistory(string text)
    {
        ClearPost();
        inputError = null;
        historyShown = text;
        historyReplace = text;
        editedSinceRecall = false;
    }

    // ------------------------------------------------------------------ drafts

    /// <summary>What you were writing in one chat, and how far through a long post you were.</summary>
    private sealed class Draft
    {
        public string Text = "";
        public List<string>? PostFinal;
        public List<string>? PostBodies;
        public int PostIndex;
        public string? PostSource;
        public string PostTypedPrefix = "";
    }

    private readonly Dictionary<ViewKey, Draft> drafts = new();
    private long padDraftSavedTick;

    /// <summary>Does this chat have unsent text waiting? (Shown as a pencil on its button.)</summary>
    private bool HasDraft(ViewKey view)
    {
        if (view == Store.Selected) return false;
        if (drafts.TryGetValue(view, out var d)) return d.Text.Trim().Length > 0;
        return view.Pad is { } id && (plugin.Pads.Get(id)?.Draft.Trim().Length ?? 0) > 0;
    }

    private void SaveDraft(ViewKey view)
    {
        var text = Logical(input);
        drafts[view] = new Draft
        {
            Text = text,
            PostFinal = postFinal,
            PostBodies = postBodies,
            PostIndex = postIndex,
            PostSource = postSource,
            PostTypedPrefix = postTypedPrefix,
        };

        // Pads keep their draft between sessions.
        if (view.Pad is { } id && plugin.Pads.Get(id) is { } pad && pad.Draft != text)
        {
            pad.Draft = text;
            Config.Save();
        }
    }

    private void LoadDraft(ViewKey view)
    {
        // Drop ImGui's copy of the old text so the box shows this chat's draft.
        ImGuiP.ClearActiveID();
        suggestions = [];
        dismissedQuery = null;
        inputError = null;

        if (drafts.TryGetValue(view, out var d))
        {
            input = d.Text;
            postFinal = d.PostFinal;
            postBodies = d.PostBodies;
            postIndex = d.PostIndex;
            postSource = d.PostSource;
            postTypedPrefix = d.PostTypedPrefix;
            return;
        }

        ClearPost();
        input = view.Pad is { } id ? plugin.Pads.Get(id)?.Draft ?? "" : "";
    }

    /// <summary>While writing in a pad, save its draft every few seconds (in case the game closes).</summary>
    private void AutosavePadDraft()
    {
        if (Store.Selected.Pad is not { } id || plugin.Pads.Get(id) is not { } pad)
            return;
        var now = Environment.TickCount64;
        if (now - padDraftSavedTick < 3000)
            return;
        padDraftSavedTick = now;
        var text = Logical(input);
        if (pad.Draft != text)
        {
            pad.Draft = text;
            Config.Save();
        }
    }

    /// <summary>Called when the plugin unloads: keep the open pad's draft.</summary>
    public void SaveOpenDraft() => SaveDraft(Store.Selected);

    /// <summary>A conversation was closed or a pad deleted: throw its draft away.</summary>
    private void DiscardDraft(ViewKey view)
    {
        drafts.Remove(view);
        if (lastView != view)
            return;
        // It was the open one: don't carry its text into whatever opens next.
        input = "";
        ClearPost();
        lastView = Store.Selected;
        LoadDraft(lastView);
        scrollToBottom = true;
    }

    // ------------------------------------------------------------------ alert exceptions

    private string ignoreCustom = "";

    /// <summary>Phrases around a match to offer as exceptions: "Blood Rose", "Rose Garden", "Blood Rose Garden".</summary>
    private static List<string> IgnoreCandidates(string text, AlertHit hit)
    {
        static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '\'' or '-';

        // Word before.
        var i = hit.Start - 1;
        while (i >= 0 && char.IsWhiteSpace(text[i])) i--;
        var prevEnd = i + 1;
        while (i >= 0 && IsWordChar(text[i])) i--;
        var prevStart = i + 1;

        // Word after.
        var j = hit.Start + hit.Length;
        while (j < text.Length && char.IsWhiteSpace(text[j])) j++;
        var nextStart = j;
        while (j < text.Length && IsWordChar(text[j])) j++;
        var nextEnd = j;

        var list = new List<string>();
        var hasPrev = prevEnd > prevStart && prevEnd <= hit.Start;
        var hasNext = nextEnd > nextStart && nextStart >= hit.Start + hit.Length;
        if (hasPrev) list.Add(text[prevStart..(hit.Start + hit.Length)]);
        if (hasNext) list.Add(text[hit.Start..nextEnd]);
        if (hasPrev && hasNext) list.Add(text[prevStart..nextEnd]);
        return list.Select(p => System.Text.RegularExpressions.Regex.Replace(p, @"\s+", " ").Trim())
                   .Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void AddIgnorePhrase(AlertRule rule, string phrase)
    {
        if (!rule.IgnorePhrases.Contains(phrase, StringComparer.OrdinalIgnoreCase))
            rule.IgnorePhrases.Add(phrase);
        Config.Save();
        plugin.Alerts.Invalidate();
    }

    // ------------------------------------------------------------------ pads

    private PadConfig? currentPad;
    private string padAddName = "";

    private static string PadShort(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length >= 2)
            return string.Concat(words.Take(3).Select(w => char.ToUpperInvariant(w[0])));
        return name.Length <= 3 ? name : name[..3];
    }

    private void DrawPadButtons()
    {
        var pads = plugin.Pads.Pads;
        if (pads.Count == 0)
            return;

        RailSeparator();
        foreach (var pad in pads.ToArray())
        {
            var view = ViewKey.OfPad(pad.Id);
            var selected = Store.Selected == view;
            var state = plugin.Pads.State(pad.Id);
            var blinking = pad.Blink && state.Unread > 0 && !selected;
            var people = pad.People.Count == 0 ? "nobody yet" : string.Join(", ", pad.People.Select(p => p.Split('@')[0]));
            var tooltip = $"Pad: {pad.Name}\n{people}{(pad.FollowTarget ? " + your target" : "")}";
            var r = RailButton($"pad{pad.Id}", WideRail ? pad.Name : PadShort(pad.Name), tooltip, pad.Color,
                selected, state.Unread, blinking, state.AlertTick, shake: false, greyed: GposeGreyed(pad: pad),
                draft: HasDraft(view));

            if (r.Clicked)
                Store.Select(view);
            if (r.RightClicked)
                ImGui.OpenPopup($"ctx_pad{pad.Id}");
            if (ImGui.BeginPopup($"ctx_pad{pad.Id}"))
            {
                if (ImGui.MenuItem("Pop out into its own window"))
                    plugin.OpenPopout(ViewKey.OfPad(pad.Id));
                if (ImGui.BeginMenu("Rename"))
                {
                    var name = pad.Name;
                    ImGui.SetNextItemWidth(180);
                    if (ImGui.InputText("##padname", ref name, 40) && name.Trim().Length > 0)
                        pad.Name = name;
                    if (ImGui.IsItemDeactivatedAfterEdit())
                        Config.Save();
                    ImGui.EndMenu();
                }
                if (ImGui.BeginMenu("Colour"))
                {
                    var c = pad.Color;
                    if (ImGui.ColorPicker4("##padcol", ref c, ImGuiColorEditFlags.NoSidePreview | ImGuiColorEditFlags.NoAlpha))
                        pad.Color = c;
                    if (ImGui.IsItemDeactivatedAfterEdit())
                        Config.Save();
                    ImGui.EndMenu();
                }
                var idx = pads.IndexOf(pad);
                if (ImGui.MenuItem("Move up", "", false, idx > 0)) plugin.Pads.Move(pad.Id, idx - 1);
                if (ImGui.MenuItem("Move down", "", false, idx < pads.Count - 1)) plugin.Pads.Move(pad.Id, idx + 1);
                if (ImGui.MenuItem("Mark as read")) plugin.Pads.MarkRead(pad.Id);
                ImGui.Separator();
                if (ImGui.MenuItem("Delete pad"))
                {
                    plugin.Pads.Delete(pad.Id);
                    DiscardDraft(ViewKey.OfPad(pad.Id));
                }
                ImGui.EndPopup();
            }
        }
    }

    /// <summary>New pad; if you're targeting a player, they're added and the pad is named after them.</summary>
    private void NewPadFromTarget()
    {
        var t = plugin.Pads.FollowedTarget;
        var pad = t is { } target
            ? plugin.Pads.Create(target.Name.Split(' ')[0], [string.IsNullOrEmpty(target.World) ? target.Name : $"{target.Name}@{target.World}"])
            : plugin.Pads.Create();
        Store.Select(ViewKey.OfPad(pad.Id));
    }

    private static readonly (string Label, string Prefix)[] PadChannels = BuildPadChannels();

    private static (string, string)[] BuildPadChannels()
    {
        var list = new List<(string, string)>
        {
            ("Say", "/s "), ("Party", "/p "), ("Free Company", "/fc "), ("Alliance", "/a "),
            ("Yell", "/y "), ("Shout", "/sh "), ("Emote (/em)", "/em "), ("Novice Network", "/n "),
        };
        for (var i = 1; i <= 8; i++) list.Add(($"Linkshell {i}", $"/l{i} "));
        for (var i = 1; i <= 8; i++) list.Add(($"Cross-world LS {i}", $"/cwl{i} "));
        return list.ToArray();
    }

    private static string PadSendPrefix(PadConfig pad) =>
        pad.SendTo.StartsWith("tell:") ? $"/tell {pad.SendTo[5..]} " : pad.SendTo;

    private static string PadSendLabel(PadConfig pad)
    {
        if (pad.SendTo.StartsWith("tell:"))
            return $"tell {pad.SendTo[5..].Split('@')[0]}";
        return PadChannels.FirstOrDefault(c => c.Prefix == pad.SendTo).Label ?? pad.SendTo.Trim();
    }

    /// <summary>The bar under a pad's header: add people, follow target, send-to, alerts, and the people tags.</summary>
    /// <summary>Battle log filters: who (You, Party…) and what (Damage, Healing…).</summary>
    private void DrawBattleToolbar()
    {
        var changed = false;
        var who = Config.BattleWho!;

        ImGui.SetCursorPos(ImGui.GetCursorPos() + new Vector2(16, 6));
        ImGui.BeginGroup();
        Label(T.MutedText, "Who:");
        foreach (var g in Battle.Groups)
        {
            ImGui.SameLine(0, 6);
            var on = who.Contains(g.Key);
            if (ToggleChip(g.Label + "##bw" + g.Key, on))
            {
                if (on) who.Remove(g.Key); else who.Add(g.Key);
                changed = true;
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(g.Tip + "\n(shows what they do, and what's done to them)");
        }

        Label(T.MutedText, "What:");
        foreach (var k in Battle.Kinds)
        {
            ImGui.SameLine(0, 6);
            var on = !Config.BattleHiddenKinds.Contains(k.Key);
            if (ToggleChip(k.Name + "##bk" + k.Key, on))
            {
                if (on) Config.BattleHiddenKinds.Add(k.Key); else Config.BattleHiddenKinds.Remove(k.Key);
                changed = true;
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("e.g. " + k.Example);
        }
        ImGui.EndGroup();
        ImGui.Dummy(new Vector2(0, 2));
        if (changed)
            Config.Save();
    }

    /// <summary>A small on/off button.</summary>
    private bool ToggleChip(string label, bool on)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, on ? T.ActionButton with { W = 0.85f } : T.ButtonIdle);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, on ? T.ActionButton : T.ButtonIdle with { W = 1f });
        ImGui.PushStyleColor(ImGuiCol.Text, on ? ReadableOn(T.ActionButton) : T.MutedText);
        var clicked = ImGui.SmallButton(label);
        ImGui.PopStyleColor(3);
        return clicked;
    }

    private void DrawPadToolbar(PadConfig pad)
    {
        var pm = plugin.Pads;
        var target = pm.FollowedTarget;
        var changed = false;

        ImGui.SetCursorPos(ImGui.GetCursorPos() + new Vector2(16, 6));
        ImGui.BeginGroup();

        ImGui.BeginDisabled(target == null);
        if (ImGui.SmallButton("+ Target") && target is { } t)
            pm.AddPerson(pad, string.IsNullOrEmpty(t.World) ? t.Name : $"{t.Name}@{t.World}");
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(target is { } tt ? $"Add {tt.Name} to this pad" : "Target a player first");

        ImGui.SameLine();
        var me = PadManager.Me();
        var meIn = me != null && pad.People.Any(p => string.Equals(p.Split('@')[0], me.Split('@')[0], StringComparison.OrdinalIgnoreCase));
        ImGui.BeginDisabled(me == null || meIn);
        if (ImGui.SmallButton("+ Me") && me != null)
            pm.AddPerson(pad, me);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(me == null ? "Log in first" : meIn ? "You're already in this pad" : "Add yourself to this pad (your lines show here)");

        ImGui.SameLine();
        if (ImGui.SmallButton("+ By name"))
        {
            padAddName = "";
            ImGui.OpenPopup("##padaddname");
        }
        if (ImGui.BeginPopup("##padaddname"))
        {
            ImGui.TextUnformatted("Add who?");
            if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
            ImGui.SetNextItemWidth(220);
            var go = ImGui.InputTextWithHint("##padname", "First Last (or First Last@World)", ref padAddName, 64, ImGuiInputTextFlags.EnterReturnsTrue);
            go |= ImGui.Button("Add");
            if (go && padAddName.Trim().Contains(' '))
            {
                pm.AddPerson(pad, padAddName.Trim());
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }

        ImGui.SameLine();
        var follow = pad.FollowTarget;
        if (ImGui.Checkbox("Follow target", ref follow)) { pad.FollowTarget = follow; changed = true; }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Also show whoever you have targeted right now (like Snooper).");

        ImGui.SameLine();
        var mine = pad.IncludeMyLines;
        if (ImGui.Checkbox("My lines", ref mine)) { pad.IncludeMyLines = mine; changed = true; }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Include what you say, and tells you send to people in this pad.");

        ImGui.SameLine();
        ImGui.SetNextItemWidth(150);
        if (ImGui.BeginCombo("##padsend", $"Send: {PadSendLabel(pad)}"))
        {
            foreach (var (label, prefix) in PadChannels)
                if (ImGui.Selectable(label, pad.SendTo == prefix)) { pad.SendTo = prefix; changed = true; }
            if (pad.People.Count > 0)
            {
                ImGui.Separator();
                foreach (var person in pad.People)
                {
                    var key = "tell:" + Plugin.NormalizeTellTarget(person);
                    if (ImGui.Selectable($"Tell {person.Split('@')[0]}", pad.SendTo == key)) { pad.SendTo = key; changed = true; }
                }
            }
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("Alerts"))
            ImGui.OpenPopup("##padalerts");
        if (ImGui.BeginPopup("##padalerts"))
        {
            ImGui.TextUnformatted($"When someone in \"{pad.Name}\" posts:");
            var blink = pad.Blink;
            if (ImGui.Checkbox("Blink the pad's button", ref blink)) { pad.Blink = blink; changed = true; }
            var sound = pad.Sound;
            if (ImGui.Checkbox("Play a sound", ref sound)) { pad.Sound = sound; changed = true; }
            if (pad.Sound)
            {
                ImGui.SameLine();
                var se = pad.SoundEffect;
                ImGui.SetNextItemWidth(120);
                if (ImGui.SliderInt("##padse", ref se, 1, 16, "<se.%d>")) { pad.SoundEffect = se; AlertSound.PlayGame(se); }
                if (ImGui.IsItemDeactivatedAfterEdit()) changed = true;
            }
            var away = pad.AlertOnlyWhenAway;
            if (ImGui.Checkbox("Only when I'm not looking at this pad", ref away)) { pad.AlertOnlyWhenAway = away; changed = true; }
            ImGui.EndPopup();
        }

        // People tags (click to remove), wrapping to new lines as needed.
        ImGui.Dummy(new Vector2(0, 2));
        string? remove = null;
        var first = true;
        foreach (var person in pad.People)
        {
            var at = person.IndexOf('@');
            var name = at >= 0 ? person[..at] : person;
            var world = at >= 0 ? person[(at + 1)..] : "";
            var label = $"{name}  ×";
            var w = ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2;
            if (!first)
            {
                ImGui.SameLine();
                if (ImGui.GetContentRegionAvail().X < w) ImGui.NewLine();
            }
            first = false;
            var col = Config.FindPlayerColor(name, world)?.Color ?? pad.Color;
            ImGui.PushStyleColor(ImGuiCol.Text, col);
            if (ImGui.SmallButton($"{label}##{person}"))
                remove = person;
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(world.Length > 0 ? $"{name} · {world}\nClick to remove" : $"{name}\nClick to remove");
        }
        if (pad.FollowTarget)
        {
            if (!first) ImGui.SameLine();
            first = false;
            ImGui.TextColored(T.MutedText, target is { } ft ? $"+ following your target: {ft.Name}" : "+ following your target (no one targeted)");
        }
        if (first)
            ImGui.TextColored(T.MutedText, "Nobody here yet: target someone and click + Target, or add them by name.");

        ImGui.EndGroup();
        ImGui.Dummy(new Vector2(0, 2));

        if (remove != null)
            pm.RemovePerson(pad, remove);
        if (changed)
            Config.Save();
    }

    // ------------------------------------------------------------------ auto-translate picker

    private bool openAtPicker;
    private string atSearch = "";
    private int atCategory;
    private bool atFocusSearch;

    /// <summary>
    /// The game's Tab menu: categories on the left (Greetings, Questions…), phrases on the right,
    /// and a search box. Clicking a phrase adds it to your message as real auto-translate.
    /// </summary>
    private void DrawAutoTranslatePicker(Vector2 inputMin, Vector2 inputMax)
    {
        if (openAtPicker)
        {
            openAtPicker = false;
            atSearch = "";
            atFocusSearch = true;
            AutoTranslate.LoadInBackground();
            ImGui.OpenPopup("##atpicker");
        }

        var size = new Vector2(MathF.Min(560f, MathF.Max(380f, inputMax.X - inputMin.X)), 340f);
        var top = inputMin.Y - size.Y - 6;
        if (top < ImGui.GetMainViewport().Pos.Y) top = inputMax.Y + 6;
        ImGui.SetNextWindowPos(new Vector2(inputMax.X - size.X, top), ImGuiCond.Appearing);
        ImGui.SetNextWindowSize(size, ImGuiCond.Appearing);

        if (!ImGui.BeginPopup("##atpicker"))
            return;

        ImGui.TextColored(T.AutoTranslateColor, "Auto-translate");
        ImGui.SameLine();
        ImGui.TextDisabled("· everyone sees these in their own language");

        if (!AutoTranslate.IsLoaded)
        {
            ImGui.TextDisabled("Loading phrases…");
            ImGui.EndPopup();
            return;
        }

        if (atFocusSearch)
        {
            ImGui.SetKeyboardFocusHere();
            atFocusSearch = false;
        }
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##atsearch", "Search all phrases (e.g. hello, thank, tank)…", ref atSearch, 60);

        AutoTranslatePhrase? chosen = null;
        var listH = ImGui.GetContentRegionAvail().Y;

        if (atSearch.Trim().Length > 0)
        {
            if (ImGui.BeginChild("##atresults", new Vector2(0, listH), true))
            {
                var results = AutoTranslate.Search(atSearch);
                if (results.Count == 0)
                    ImGui.TextDisabled("No phrases match.");
                foreach (var p in results)
                {
                    ImGui.PushID($"{p.Group}:{p.Key}");
                    if (ImGui.Selectable($"{p.Text}##r"))
                        chosen = p;
                    ImGui.SameLine();
                    ImGui.TextDisabled(p.Category);
                    ImGui.PopID();
                }
            }
            ImGui.EndChild();
        }
        else
        {
            var cats = AutoTranslate.Categories;
            atCategory = Math.Clamp(atCategory, 0, Math.Max(0, cats.Count - 1));
            var leftW = MathF.Min(190f, ImGui.GetContentRegionAvail().X * 0.42f);

            if (ImGui.BeginChild("##atcats", new Vector2(leftW, listH), true))
            {
                for (var i = 0; i < cats.Count; i++)
                {
                    if (ImGui.Selectable($"{i + 1}: {cats[i].Title}##c{i}", i == atCategory))
                        atCategory = i;
                }
            }
            ImGui.EndChild();
            ImGui.SameLine();
            if (ImGui.BeginChild("##atphrases", new Vector2(0, listH), true))
            {
                if (cats.Count > 0)
                {
                    var cat = cats[atCategory];
                    ImGui.TextDisabled($"{cat.Title}  ({atCategory + 1}/{cats.Count})");
                    for (var i = 0; i < cat.Phrases.Count; i++)
                    {
                        var p = cat.Phrases[i];
                        if (ImGui.Selectable($"{p.Text}##p{i}"))
                            chosen = p;
                    }
                }
            }
            ImGui.EndChild();
        }

        if (chosen != null)
        {
            var marked = AutoTranslate.Marked(chosen);
            var current = Logical(input);
            input = current.Length == 0 || current.EndsWith(' ') ? current + marked + " " : current + " " + marked + " ";
            dismissedQuery = input;
            ImGuiP.ClearActiveID();
            ImGui.CloseCurrentPopup();
            refocusInput = true;
        }

        ImGui.EndPopup();
    }

    // ------------------------------------------------------------------ slash-command autocomplete

    private const int VisibleSuggestions = 8;

    /// <summary>Works out which commands to suggest for what's typed ("/" → everything, "/pe" → /penumbra…).</summary>
    private void UpdateSuggestions()
    {
        var q = Logical(input);

        // "/t Ro" → people you know, so names and worlds are spelled right.
        if (TellNameQuery(q) is { } who && q != dismissedQuery)
        {
            if (q == suggestionQuery) return;
            suggestionQuery = q;
            var cmd = q[..q.IndexOf(' ')];
            suggestions = PeopleMatching(who, 20)
                .Select(p => new CommandSuggestion($"{cmd} {p.Key}", [], p.Where, "Person", Kind: CommandKind.Chat))
                .ToList();
            suggestionIndex = 0;
            suggestionScroll = 0;
            return;
        }

        // "/isearch dye" → item names (yours first), so you don't have to guess the spelling.
        if (Config.OwnItemSearch && ItemSearchQuery(q) is { } iq && q != dismissedQuery)
        {
            if (q == suggestionQuery) return;
            suggestionQuery = q;
            suggestions = ItemSuggestions(q[..q.IndexOf(' ')], iq);
            suggestionIndex = 0;
            suggestionScroll = 0;
            return;
        }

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
        suggestions = plugin.Commands.Find(q);
        suggestionIndex = 0;
        suggestionScroll = 0;
    }

    /// <summary>The game's /chatlog settings, mirrored in XIVChatHub (the command still goes to the game).</summary>
    private void ApplyChatlogCommand(string args)
    {
        var a = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (a.Length == 0) return;
        switch (a[0].ToLowerInvariant())
        {
            case "name" when a.Length > 1 && int.TryParse(a[1], out var n) && n is >= 0 and <= 3:
                Config.NameFormat = (NameFormat)n;
                break;
            case "time":
                var last = a[^1].ToLowerInvariant();
                if (last == "12") Config.Use24HourClock = false;
                else if (last == "24") Config.Use24HourClock = true;
                else if (last == "server") Config.ServerTimeStamps = true;
                else if (last == "local") Config.ServerTimeStamps = false;
                else if (last == "on") Config.ShowTimestamps = true;
                else if (last == "off") Config.ShowTimestamps = false;
                else Config.ShowTimestamps = !Config.ShowTimestamps; // "/chatlog time 1" toggles
                break;
            case "fontsize" when a.Length > 1 && float.TryParse(a[^1], out var px) && px is >= 8 and <= 48:
                Config.TextSizePx = px;
                break;
            case "call" when a.Length > 1:
                var v = a[1].ToLowerInvariant();
                if (v == "on") Config.SoundOnWhisper = true;
                else if (v == "off") Config.SoundOnWhisper = false;
                else if (v == "t") Config.SoundOnWhisper = !Config.SoundOnWhisper;
                break;
            default:
                return;
        }
        Config.Save();
    }

    /// <summary>The name being typed after /t or /tell (before the message starts), or null.</summary>
    private static string? TellNameQuery(string text)
    {
        var space = text.IndexOf(' ');
        if (space < 0) return null;
        var cmd = text[..space].ToLowerInvariant();
        if (cmd is not ("/t" or "/tell")) return null;
        var rest = text[(space + 1)..];
        if (rest.Length == 0 || rest.StartsWith('<')) return null;
        // "First Last@World message": stop suggesting once the message has started.
        var spaces = rest.Count(c => c == ' ');
        if (spaces >= 2 || (spaces == 1 && rest.Contains('@') && rest.EndsWith(' '))) return null;
        return rest;
    }

    /// <summary>Everyone you might want to tell: people you've whispered, your party, people nearby, recent speakers, pad members.</summary>
    private List<(string Key, string Where)> PeopleMatching(string query, int max)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? name, string? world, string where)
        {
            if (string.IsNullOrWhiteSpace(name) || !name.Contains(' ')) return;
            var key = string.IsNullOrEmpty(world) ? Plugin.NormalizeTellTarget(name) : $"{name}@{world}";
            found.TryAdd(key, where);
        }
        foreach (var t in Store.WhisperOrder) found.TryAdd(t.Key, "you've whispered");
        try
        {
            foreach (var m in Plugin.PartyList)
                Add(m.Name.TextValue, m.World.ValueNullable?.Name.ExtractText(), "in your party");
            foreach (var o in Plugin.ObjectTable)
                if (o is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter pc)
                    Add(pc.Name.TextValue, pc.HomeWorld.ValueNullable?.Name.ExtractText(), "nearby");
        }
        catch { /* not in game */ }
        lock (Store.Lock)
            for (var i = Store.PlayerLines.Count - 1; i >= 0 && i >= Store.PlayerLines.Count - 800; i--)
            {
                var e = Store.PlayerLines[i];
                if (!e.FromSelf) Add(e.Sender, e.SenderWorld, "talked recently");
            }
        foreach (var pad in plugin.Pads.Pads)
            foreach (var person in pad.People)
                found.TryAdd(person, $"in pad {pad.Name}");

        var q = query.Trim();
        return found
            .Where(kv => q.Length == 0 || kv.Key.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderBy(kv => kv.Key.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .Select(kv => (kv.Key, kv.Value))
            .ToList();
    }

    /// <summary>The words after /isearch (or /itemsearch), or null.</summary>
    private static string? ItemSearchQuery(string text)
    {
        var space = text.IndexOf(' ');
        if (space < 0) return null;
        var cmd = text[..space].ToLowerInvariant();
        return cmd is "/isearch" or "/itemsearch" ? text[(space + 1)..] : null;
    }

    private List<CommandSuggestion> ItemSuggestions(string cmd, string query)
    {
        if (query.Trim().Length < 2 || ItemLocations.IsItemName(query))
            return [];
        var found = ItemLocations.Search(query, 40)
            .Select(i => (i.Id, i.Name, Where: ItemLocations.Summary(ItemLocations.Find(i.Id, Config))))
            .OrderBy(i => i.Where.Length == 0 ? 1 : 0) // things you own first
            .Take(25)
            .Select(i => new CommandSuggestion($"{cmd} {i.Name}", [], i.Where.Length > 0 ? i.Where : "You don't have any",
                                               "Item", Kind: CommandKind.Game))
            .ToList();
        return found;
    }

    /// <summary>
    /// /isearch, done by XIVChatHub: every matching item you own, as item links (hover for the
    /// game's tooltip), with where each one is.
    /// </summary>
    private void RunItemSearch(string query)
    {
        query = query.Trim().Trim('"');
        if (query.Length < 2)
        {
            ShowInputError("Type at least two letters of the item's name.");
            return;
        }
        var matches = ItemLocations.Search(query, 2000)
            .Select(i => (i.Id, i.Name, Where: ItemLocations.Find(i.Id, Config)))
            .Where(i => i.Where.Count > 0)
            .ToList();

        Plugin.ChatGui.Print(new Dalamud.Game.Text.XivChatEntry
        {
            Type = Dalamud.Game.Text.XivChatType.SystemMessage,
            Message = $"{matches.Count} {(matches.Count == 1 ? "match" : "matches")} found containing \u201c{query}\u201d.",
        });
        foreach (var m in matches.Take(60))
        {
            var sb = new Dalamud.Game.Text.SeStringHandling.SeStringBuilder();
            sb.AddText("  ");
            sb.Append(Dalamud.Game.Text.SeStringHandling.SeString.CreateItemLink(m.Id, Dalamud.Utility.ItemKind.Normal));
            sb.AddText("  \u2014 " + ItemLocations.Summary(m.Where));
            Plugin.ChatGui.Print(new Dalamud.Game.Text.XivChatEntry
            {
                Type = Dalamud.Game.Text.XivChatType.SystemMessage,
                Message = sb.Build(),
            });
        }
        if (matches.Count > 60)
            Plugin.ChatGui.Print(new Dalamud.Game.Text.XivChatEntry
            {
                Type = Dalamud.Game.Text.XivChatType.SystemMessage,
                Message = $"…and {matches.Count - 60} more. Try more of the name.",
            });
        if (!ItemLocations.RetainersKnown)
            Plugin.ChatGui.Print(new Dalamud.Game.Text.XivChatEntry
            {
                Type = Dalamud.Game.Text.XivChatType.SystemMessage,
                Message = "(Retainer names show after you use a summoning bell once.)",
            });
    }

    private void MoveSuggestion(int delta)
    {
        if (suggestions.Count == 0)
            return;
        suggestionIndex = ((suggestionIndex + delta) % suggestions.Count + suggestions.Count) % suggestions.Count;
        // Keep the highlighted one in view.
        if (suggestionIndex < suggestionScroll)
            suggestionScroll = suggestionIndex;
        else if (suggestionIndex >= suggestionScroll + VisibleSuggestions)
            suggestionScroll = suggestionIndex - VisibleSuggestions + 1;
    }

    private void AcceptSuggestion(CommandSuggestion s)
    {
        input = s.Command + " ";
        dismissedQuery = null;
        suggestions = [];
        ImGuiP.ClearActiveID();
        refocusInput = true;
    }

    /// <summary>Tab / Shift+Tab and Up/Down move through suggestions; also puts the cursor at the end after we change the text.</summary>
    private int OnInputCallback(ImGuiInputTextCallbackDataPtr data)
    {
        switch (data.EventFlag)
        {
            case ImGuiInputTextFlags.CallbackCharFilter:
                editedSinceRecall = true;
                lock (recentChars)
                    recentChars.Enqueue(((char)data.EventChar, Environment.TickCount64));
                return 0; // keep the character

            case ImGuiInputTextFlags.CallbackEdit:
                editedSinceRecall = true;
                RewrapBuffer(data, afterEdit: true);
                break;

            case ImGuiInputTextFlags.CallbackAlways when historyReplace != null:
                // Up/Down picked an earlier message: swap it into the box, cursor at the end.
                data.DeleteChars(0, data.BufTextLen);
                data.InsertChars(0, historyReplace);
                historyReplace = null;
                RewrapBuffer(data, afterEdit: true);
                data.CursorPos = data.BufTextLen;
                data.SelectionStart = data.SelectionEnd = data.CursorPos;
                break;

            case ImGuiInputTextFlags.CallbackAlways:
                string insert;
                lock (pendingInsertLock)
                {
                    insert = pendingInsert;
                    pendingInsert = "";
                }
                if (insert.Length > 0)
                {
                    data.InsertChars(data.CursorPos, insert);
                    RewrapBuffer(data, afterEdit: true);
                    break;
                }
                if (Math.Abs(wrapWidthApplied - wrapWidth) > 0.5f)
                    RewrapBuffer(data, afterEdit: false);
                else
                {
                    // Keep the cursor off the middle of a soft break, moving the way you were going.
                    var span = data.BufTextSpan;
                    var raw = System.Text.Encoding.UTF8.GetString(span);
                    var cc = CharIndex(span, data.CursorPos);
                    var nc = SoftWrap.NormalizeCursor(raw, cc, lastCursorChar);
                    if (nc != cc && !data.HasSelection())
                    {
                        data.CursorPos = ByteIndex(raw, nc);
                        data.SelectionStart = data.SelectionEnd = data.CursorPos;
                    }
                    lastCursorChar = nc;
                }
                if (pendingSelectAll)
                {
                    data.SelectionStart = 0;
                    data.SelectionEnd = data.CursorPos = data.BufTextLen;
                    pendingSelectAll = false;
                    pendingCursorEnd = false;
                }
                else if (pendingCursorAt >= 0)
                {
                    var rawNow = System.Text.Encoding.UTF8.GetString(data.BufTextSpan);
                    data.CursorPos = ByteIndex(rawNow, Math.Min(pendingCursorAt, rawNow.Length));
                    data.SelectionStart = data.SelectionEnd = data.CursorPos;
                    lastCursorChar = Math.Min(pendingCursorAt, rawNow.Length);
                    pendingCursorAt = -1;
                    pendingCursorEnd = false;
                }
                else if (pendingCursorEnd)
                {
                    data.CursorPos = data.BufTextLen;
                    data.SelectionStart = data.SelectionEnd = data.CursorPos;
                    pendingCursorEnd = false;
                }

                // Track the selection for the right-click menu.
                {
                    var selSpan = data.BufTextSpan;
                    selRawStart = CharIndex(selSpan, data.SelectionStart);
                    selRawEnd = CharIndex(selSpan, data.SelectionEnd);
                }
                break;

            case ImGuiInputTextFlags.CallbackCompletion when suggestions.Count == 0:
                // Tab with no command list showing: open auto-translate, like the game's chat box.
                openAtPicker = true;
                break;

            case ImGuiInputTextFlags.CallbackCompletion when suggestions.Count > 0:
                MoveSuggestion(ImGui.GetIO().KeyShift ? -1 : 1);
                break;

            case ImGuiInputTextFlags.CallbackHistory when suggestions.Count > 0:
                if (data.EventKey == ImGuiKey.UpArrow)
                    MoveSuggestion(-1);
                else if (data.EventKey == ImGuiKey.DownArrow)
                    MoveSuggestion(1);
                break;
        }
        return 0;
    }

    /// <summary>
    /// The suggestion list, floating just above the message box (like Discord's). Drawn on the
    /// foreground layer so nothing can cover or clip it; mouse handling is done by hand.
    /// </summary>
    private void DrawSuggestions(bool inputActive, Vector2 inputMin, Vector2 inputMax)
    {
        if (suggestions.Count == 0 || !(inputActive || suggestionsHovered))
        {
            suggestionsHovered = false;
            // Typing a command that matches nothing: say so, so it's clear the list is working.
            var typed = Logical(input);
            if (inputActive && Config.CommandAutocomplete && typed.StartsWith('/') && !typed.Contains(' ') &&
                typed != dismissedQuery && typed.Length > 1)
            {
                var msg = $"No commands match {typed}";
                var sz = ImGui.CalcTextSize(msg) + new Vector2(20, 12);
                var tl0 = new Vector2(inputMin.X, inputMin.Y - sz.Y - 6);
                var fdl = ImGui.GetForegroundDrawList();
                fdl.AddRectFilled(tl0, tl0 + sz, U32(T.HeaderBackground with { W = 0.98f }), 6f);
                fdl.AddRect(tl0, tl0 + sz, U32(T.Divider), 6f, ImDrawFlags.None, 1f);
                Txt(fdl, tl0 + new Vector2(10, 6), T.MutedText, msg);
            }
            return;
        }

        if (inputActive && ImGui.IsKeyPressed(ImGuiKey.Escape))
        {
            dismissedQuery = Logical(input);
            suggestions = [];
            suggestionsHovered = false;
            return;
        }

        var lineH = ImGui.GetTextLineHeight();
        var rowH = lineH * 2 + 6;
        var headerH = lineH + 10;
        var shown = Math.Min(VisibleSuggestions, suggestions.Count);
        var width = inputMax.X - inputMin.X;
        var height = headerH + shown * rowH + 8;

        var top = inputMin.Y - height - 6;
        if (top < ImGui.GetMainViewport().Pos.Y)
            top = inputMax.Y + 6; // no room above (window at the top of the screen): show below
        var tl = new Vector2(inputMin.X, top);
        var br = tl + new Vector2(width, height);

        var dl = ImGui.GetForegroundDrawList();
        dl.AddRectFilled(tl, br, U32(T.HeaderBackground with { W = 0.98f }), 8f);
        dl.AddRect(tl, br, U32(T.Divider), 8f, ImDrawFlags.None, 1f);

        var header = suggestions.Count > shown
            ? $"COMMANDS MATCHING {Logical(input).ToUpperInvariant()}  ({suggestionIndex + 1}/{suggestions.Count})"
            : $"COMMANDS MATCHING {Logical(input).ToUpperInvariant()}";
        Txt(dl, tl + new Vector2(10, 5), U32(T.MutedText), header);
        const string keys = "Tab: next · Shift+Tab: back · Enter: use · Esc: hide";
        var keysW = ImGui.CalcTextSize(keys).X;
        if (keysW + ImGui.CalcTextSize(header).X + 40 < width)
            Txt(dl, new Vector2(br.X - keysW - 10, tl.Y + 5), U32(T.MutedText with { W = T.MutedText.W * 0.7f }), keys);

        // Mouse: hover highlights, wheel scrolls, click uses.
        var mouse = ImGui.GetMousePos();
        suggestionsHovered = mouse.X >= tl.X && mouse.X <= br.X && mouse.Y >= tl.Y && mouse.Y <= br.Y;
        if (suggestionsHovered)
        {
            var wheel = ImGui.GetIO().MouseWheel;
            if (wheel != 0)
                suggestionScroll = Math.Clamp(suggestionScroll - (int)MathF.Sign(wheel), 0, Math.Max(0, suggestions.Count - shown));
        }

        CommandSuggestion? clicked = null;
        for (var row = 0; row < shown; row++)
        {
            var i = suggestionScroll + row;
            if (i >= suggestions.Count) break;
            var s = suggestions[i];

            var rtl = new Vector2(tl.X + 4, tl.Y + headerH + row * rowH);
            var rbr = new Vector2(br.X - 4, rtl.Y + rowH);
            var rowHovered = mouse.X >= rtl.X && mouse.X <= rbr.X && mouse.Y >= rtl.Y && mouse.Y < rbr.Y;
            if (rowHovered && ImGui.GetIO().MouseDelta != Vector2.Zero)
                suggestionIndex = i;
            if (rowHovered && ImGui.IsMouseReleased(ImGuiMouseButton.Left))
                clicked = s;

            if (i == suggestionIndex)
                dl.AddRectFilled(rtl, rbr, U32(T.ButtonIdle with { W = 1f }), 5f);

            // Line 1: command, its short forms, and where it comes from.
            var x = rtl.X + 8;
            var y = rtl.Y + 3;
            Txt(dl, new Vector2(x, y), U32(T.HeaderText), s.Command);
            x += ImGui.CalcTextSize(s.Command).X + 10;
            if (s.Aliases.Length > 0)
            {
                var aliases = string.Join("  ", s.Aliases);
                Txt(dl, new Vector2(x, y), U32(T.MutedText), aliases);
                x += ImGui.CalcTextSize(aliases).X + 10;
            }
            var source = s.Source ?? "Game";
            var sourceW = ImGui.CalcTextSize(source).X;
            Txt(dl, new Vector2(MathF.Max(x, rbr.X - sourceW - 8), y),
                U32(s.Source == null ? T.MutedText : T.ActionButton), source);

            // Line 2: what it does.
            var desc = string.IsNullOrEmpty(s.Description) ? "(no description)" : s.Description;
            dl.PushClipRect(rtl, rbr, true);
            Txt(dl, new Vector2(rtl.X + 8, y + lineH + 1), U32(T.MutedText), desc);
            dl.PopClipRect();
        }

        // Scroll bar hint when there are more than fit.
        if (suggestions.Count > shown)
        {
            var trackTop = tl.Y + headerH;
            var trackH = shown * rowH;
            var thumbH = MathF.Max(12, trackH * shown / suggestions.Count);
            var thumbY = trackTop + (trackH - thumbH) * suggestionScroll / Math.Max(1, suggestions.Count - shown);
            dl.AddRectFilled(new Vector2(br.X - 4, thumbY), new Vector2(br.X - 2, thumbY + thumbH), U32(T.MutedText), 1f);
        }

        if (clicked != null)
            AcceptSuggestion(clicked);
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

        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var lineH = ImGui.GetTextLineHeight();
        var mouse = ImGui.GetMousePos();
        var rightClicked = ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right);

        var dl = ImGui.GetWindowDrawList();
        dl.PushClipRect(min, max, true);
        foreach (var err in errors)
        {
            // Which line it's on, and how far along that line.
            var line = 0;
            for (var i = 0; i < err.Start; i++)
                if (input[i] == '\n') line++;
            var lineStart = err.Start == 0 ? 0 : input.LastIndexOf('\n', err.Start - 1) + 1;
            var before = input[lineStart..err.Start].Replace("\r", "");

            var x0 = min.X + framePadding.X + ImGui.CalcTextSize(before, false, -1f).X;
            var x1 = x0 + ImGui.CalcTextSize(err.Word, false, -1f).X;
            var y = min.Y + framePadding.Y + line * lineH + ImGui.GetFontSize() + 1f;
            Squiggle(dl, x0, x1, y, U32(T.SpellError));

            if (rightClicked && mouse.X >= x0 - 2 && mouse.X <= x1 + 2 && mouse.Y >= y - lineH && mouse.Y <= y + 4)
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

    /// <summary>"/t First Last", "/tell Name@World" with nothing after the name → that person's key.</summary>
    private static string? BareTellTarget(string text)
    {
        var space = text.IndexOf(' ');
        if (space < 0) return null;
        var cmd = text[..space].ToLowerInvariant();
        if (cmd is not ("/t" or "/tell")) return null;
        var rest = text[(space + 1)..].Trim();
        if (rest.Length == 0 || rest.StartsWith('<')) return null;
        var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Character names are always two words; a world may follow with "@".
        if (words.Length != 2) return null;
        if (words[0].Contains('@')) return null;
        return Plugin.NormalizeTellTarget(rest);
    }

    /// <summary>The channel button left of ALL's box: shows where you're sending, click to change.</summary>
    private float DrawChannelPicker(float height)
    {
        string label;
        Vector4 col;
        if (tempChannel is { } tcp)
        {
            label = Channels.Get(tcp).Short + "*";
            col = T.ChannelColor(tcp);
        }
        else if (allTellTarget != null)
        {
            label = "@" + ShortName(allTellTarget).Split(' ')[0];
            col = T.TellColor;
        }
        else if (GameActiveChannel() is { } ch)
        {
            label = Channels.Get(ch).Short;
            col = T.ChannelColor(ch);
        }
        else
        {
            label = "TELL";
            col = T.TellColor;
        }

        var w = MathF.Max(height, ImGui.CalcTextSize(label).X + 20f);
        ImGui.PushStyleColor(ImGuiCol.Button, T.InputBackground);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, T.ButtonIdle with { W = 1f });
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, T.ActionButton);
        ImGui.PushStyleColor(ImGuiCol.Text, col);
        if (ImGui.Button(label + "##chpick", new Vector2(w, height)))
            ImGui.OpenPopup("##chpickmenu");
        ImGui.PopStyleColor(4);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Where ALL sends: click to change (same as typing /s, /p, /fc…)");

        if (ImGui.BeginPopup("##chpickmenu"))
        {
            void Item(ChannelId id)
            {
                var d = Channels.Get(id);
                ImGui.PushStyleColor(ImGuiCol.Text, T.ChannelColor(id));
                if (ImGui.MenuItem(LinkshellNames.Display(d)))
                {
                    allTellTarget = null;
                    SwitchChannel(id, ViewKey.Of(ChannelId.General));
                    refocusInput = true;
                }
                ImGui.PopStyleColor();
            }
            foreach (var id in new[] { ChannelId.Say, ChannelId.Yell, ChannelId.Shout, ChannelId.Party, ChannelId.Alliance,
                                       ChannelId.FreeCompany, ChannelId.Novice, ChannelId.PvPTeam })
                Item(id);
            if (ImGui.BeginMenu("Linkshells"))
            {
                for (var i = 0; i < 8; i++) Item(ChannelId.Ls1 + i);
                ImGui.EndMenu();
            }
            if (ImGui.BeginMenu("Cross-world Linkshells"))
            {
                for (var i = 0; i < 8; i++) Item(ChannelId.Cwls1 + i);
                ImGui.EndMenu();
            }
            var threads = Store.WhisperOrder.ToList();
            if (ImGui.BeginMenu("Tell…", threads.Count > 0))
            {
                foreach (var t in threads)
                    if (ImGui.MenuItem(t.Key))
                        TellFromAll(t.Key);
                ImGui.EndMenu();
            }
            ImGui.EndPopup();
        }
        return w;
    }

    /// <summary>
    /// A bare channel command was entered. In ALL this changes the game's active channel (what ALL
    /// sends to); anywhere else it opens that channel's own view.
    /// </summary>
    private void SwitchChannel(ChannelId ch, ViewKey view)
    {
        if (view.Channel != ChannelId.General)
        {
            Store.Select(ViewKey.Of(ch));
            return;
        }

        int chatType = ch switch
        {
            ChannelId.Say => 1,
            ChannelId.Party => 2,
            ChannelId.Alliance => 3,
            ChannelId.Yell => 4,
            ChannelId.Shout => 5,
            ChannelId.FreeCompany => 6,
            ChannelId.PvPTeam => 7,
            ChannelId.Novice => 8,
            >= ChannelId.Cwls1 and <= ChannelId.Cwls8 => 9 + (ch - ChannelId.Cwls1),
            >= ChannelId.Ls1 and <= ChannelId.Ls8 => 19 + (ch - ChannelId.Ls1),
            _ => -1,
        };
        if (chatType < 0)
            return;
        uint lsIndex = ch switch
        {
            >= ChannelId.Cwls1 and <= ChannelId.Cwls8 => (uint)(ch - ChannelId.Cwls1),
            >= ChannelId.Ls1 and <= ChannelId.Ls8 => (uint)(ch - ChannelId.Ls1),
            _ => 0u,
        };

        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            var shell = FFXIVClientStructs.FFXIV.Client.UI.Shell.RaptureShellModule.Instance();
            if (shell != null)
                shell->ChangeChatChannel(chatType, lsIndex, null, true);
        });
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
            return T.TellColor;

        if (currentPad != null)
        {
            var prefix = PadSendPrefix(currentPad).Trim();
            if (prefix.StartsWith("/tell", StringComparison.OrdinalIgnoreCase)) return T.TellColor;
            if (prefix.Equals("/em", StringComparison.OrdinalIgnoreCase)) return T.EmoteColor;
            return CommandChannels.TryGetValue(prefix, out var pch) ? T.ChannelColor(pch) : T.InputText;
        }

        if (def == null || def.Id is ChannelId.System or ChannelId.Battle)
            return T.InputText;
        if (def.Id != ChannelId.General)
            return T.ChannelColor(def.Id);

        if (tempChannel is { } tcc)
            return T.ChannelColor(tcc);
        if (allTellTarget != null)
            return T.TellColor;
        // ALL sends to the game's active channel, so match that.
        return GameActiveChannelColor() ?? T.InputText;
    }

    /// <summary>ALL's placeholder: name the game channel your message will go to.</summary>
    private string GameActiveChannelHint()
    {
        var shell = FFXIVClientStructs.FFXIV.Client.UI.Shell.RaptureShellModule.Instance();
        if (shell == null)
            return "Message your active game channel, or type a /command";
        if (shell->ChatType == 0)
        {
            var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentChatLog.Instance();
            var who = agent != null ? agent->TellPlayerName.ToString() : "";
            if (string.IsNullOrWhiteSpace(who))
                return "Message your current tell";
            var world = agent->TellWorldId > 0
                ? Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.World>().GetRowOrDefault(agent->TellWorldId)?.Name.ExtractText()
                : null;
            return $"Tell @{who}{(string.IsNullOrEmpty(world) ? "" : "@" + world)}";
        }
        var ch = GameActiveChannel();
        if (ch is not { } id)
            return "Message your active game channel, or type a /command";
        var def = Channels.Get(id);
        return $"Message #{LinkshellNames.Display(def).ToLowerInvariant().Replace(' ', '-')}";
    }

    /// <summary>The game channel its own chat box is set to (null for tells or unknown).</summary>
    private ChannelId? GameActiveChannel()
    {
        var shell = FFXIVClientStructs.FFXIV.Client.UI.Shell.RaptureShellModule.Instance();
        if (shell == null)
            return null;
        return shell->ChatType switch
        {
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

        DrawEditMenuItems();

        if (spellTarget is { } target)
        {
            ImGui.Separator();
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

    /// <summary>Cut / Copy / Paste / Select all, for the message box's right-click menu.</summary>
    private void DrawEditMenuItems()
    {
        var (s, e) = menuSel;
        s = Math.Clamp(s, 0, input.Length);
        e = Math.Clamp(e, s, input.Length);
        var hasSel = Logical(input[s..e]).Length > 0;
        string clip;
        try { clip = ImGui.GetClipboardText() ?? ""; } catch { clip = ""; }

        if (ImGui.MenuItem("Cut", "Ctrl+X", false, hasSel))
        {
            ImGui.SetClipboardText(Logical(input[s..e]));
            ReplaceRange(s, e, "");
        }
        if (ImGui.MenuItem("Copy", "Ctrl+C", false, hasSel))
        {
            ImGui.SetClipboardText(Logical(input[s..e]));
            refocusInput = true;
        }
        if (ImGui.MenuItem("Paste", "Ctrl+V", false, clip.Length > 0))
            ReplaceRange(s, e, clip.Replace("\r\n", "\n").Replace('\r', '\n'));
        if (ImGui.MenuItem("Select all", "Ctrl+A", false, Logical(input).Length > 0))
        {
            pendingSelectAll = true;
            refocusInput = true;
        }
    }

    /// <summary>Replaces part of the box's text (raw indices) and puts the cursor after it.</summary>
    private void ReplaceRange(int start, int end, string text)
    {
        var before = Logical(input[..start]);
        var after = Logical(input[end..]);
        var logical = before + text + after;
        input = Wrap(logical);
        lastHardBreaks = SoftWrap.HardBreaks(logical);
        pendingCursorAt = SoftWrap.MapCursor(input, before.Length + text.Length);
        ImGuiP.ClearActiveID();
        refocusInput = true;
    }

    /// <summary>Copies from the box include its soft line wraps; take them back out.</summary>
    private static void CleanClipboard()
    {
        try
        {
            var clip = ImGui.GetClipboardText();
            if (!string.IsNullOrEmpty(clip) && clip.Contains(SoftWrap.Break))
                ImGui.SetClipboardText(SoftWrap.Logical(clip));
        }
        catch
        {
            // clipboard busy: leave it
        }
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

    private string FormatTime(DateTime t)
    {
        // "Server time" in the game is UTC.
        if (Config.ServerTimeStamps) t = t.ToUniversalTime();
        return Config.Use24HourClock ? t.ToString("HH:mm") : t.ToString("h:mm tt");
    }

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
