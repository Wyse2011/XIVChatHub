using Dalamud.Game.Command;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FFXIVClientStructs.FFXIV.Client.System.String;

namespace XIVChatHub;

public sealed unsafe class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IPartyList PartyList { get; private set; } = null!;
    [PluginService] internal static INotificationManager Notifications { get; private set; } = null!;
    [PluginService] internal static IUnlockState UnlockState { get; private set; } = null!;
    [PluginService] internal static ITargetManager TargetManager { get; private set; } = null!;

    private const string Command = "/xivchathub";
    private const string ShortCommand = "/chathub";

    // The vanilla chat log is made of these addons; we hide them while XIVChatHub is the active chat.
    private static readonly string[] VanillaChatAddons =
        ["ChatLog", "ChatLogPanel_0", "ChatLogPanel_1", "ChatLogPanel_2", "ChatLogPanel_3"];

    private readonly HashSet<string> hiddenByUs = new();

    public Configuration Config { get; }
    public ChatStore Store { get; }
    public SpellChecker Spelling { get; } = new();
    public TextFont ChatFont { get; } = new();
    public HeaderFont HeaderFont { get; } = new();
    public AlertEngine Alerts { get; private set; } = null!;
    public CommandCatalog Commands { get; } = new();
    public PadManager Pads { get; private set; } = null!;

    private readonly HashSet<string> namesTaughtToSpellChecker = new(StringComparer.OrdinalIgnoreCase);
    public WindowSystem WindowSystem { get; } = new("XIVChatHub");
    public ChatWindow ChatWindow { get; }
    public SettingsWindow SettingsWindow { get; }
    public CommandGuideWindow GuideWindow { get; }
    public NotesWindow NotesWindow { get; }
    public HelpWindow HelpWindow { get; }

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Config.ApplyDefaults();
        Alerts = new AlertEngine(() => Config.NameAlert, () => Config.Alerts);
        Pads = new PadManager(this);
        Store = new ChatStore(Config);
        Store.WhisperAlert += OnWhisperAlert;

        // Dictionaries load in the background; spell check switches on when they're ready.
        Task.Run(LoadSpellChecker);
        AutoTranslate.LoadInBackground();

        ChatWindow = new ChatWindow(this);
        SettingsWindow = new SettingsWindow(this);
        GuideWindow = new CommandGuideWindow(this);
        NotesWindow = new NotesWindow(this);
        HelpWindow = new HelpWindow(this);
        WindowSystem.AddWindow(ChatWindow);
        WindowSystem.AddWindow(SettingsWindow);
        WindowSystem.AddWindow(GuideWindow);
        WindowSystem.AddWindow(NotesWindow);
        WindowSystem.AddWindow(HelpWindow);

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Toggle the XIVChatHub window. \"/xivchathub config\" opens settings. \"/xivchathub tell Name@World\" opens a whisper tab. \"/xivchathub reload\" re-reads the game's chat history. \"/xivchathub lock\" / \"unlock\" locks the window in place. \"/xivchathub guide\" opens the Command Guide. \"/xivchathub notes\" opens your Notebook. \"/xivchathub next\" / \"prev\" switch chats and \"/xivchathub type\" starts typing (handy on a hotbar for controllers). \"/xivchathub help\" shows how everything works.",
        });
        CommandManager.AddHandler(ShortCommand, new CommandInfo(OnCommand)
        {
            HelpMessage = "Short alias for /xivchathub.",
        });

        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi += ChatWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += SettingsWindow.Toggle;

        // Read what the game's chat log already has, then start listening for new lines, in the
        // same game tick so nothing is missed or doubled up.
        Framework.RunOnFrameworkThread(() =>
        {
            RestoreChat();
            RestoreLastView();
            RestorePopouts();
            ChatGui.ChatMessage += OnChatMessage;
        });
        // New emote (or anything) unlocked, or a different character: refresh command suggestions.
        UnlockState.Unlock += OnUnlock;
        ClientState.Login += Commands.Invalidate;
        ClientState.Logout += OnLogout;
        Framework.Update += OnFrameworkUpdate;

        ChatWindow.IsOpen = Config.OpenOnLoad;

        ApplyGposeVisibility();
    }

    public void Dispose()
    {
        Framework.Update -= OnFrameworkUpdate;
        // Give the game its chat log back (unloading, updating or disabling the plugin).
        try { RestoreVanillaChat(); } catch { /* the game may already be closing */ }
        UnlockState.Unlock -= OnUnlock;
        ClientState.Login -= Commands.Invalidate;
        ClientState.Logout -= OnLogout;
        try { Archive.Save(force: true); } catch { /* closing */ }
        ChatGui.ChatMessage -= OnChatMessage;

        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= ChatWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= SettingsWindow.Toggle;

        ChatWindow.SaveOpenDraft();
        Config.Save();
        ChatFont.Dispose();
        HeaderFont.Dispose();
        AlertSound.Stop();
        CommandManager.RemoveHandler(Command);
        CommandManager.RemoveHandler(ShortCommand);
        WindowSystem.RemoveAllWindows();

        // Hand the chat log back to the game. Must happen on the game thread.
        Framework.RunOnFrameworkThread(RestoreVanillaChat).Wait();
    }

    /// <summary>Dalamud hides plugin windows in GPose unless told not to.</summary>
    public void ApplyGposeVisibility() => PluginInterface.UiBuilder.DisableGposeUiHide = Config.ShowInGpose;

    private void OnCommand(string command, string args)
    {
        var a = args.Trim();
        if (a.Equals("config", StringComparison.OrdinalIgnoreCase) || a.Equals("settings", StringComparison.OrdinalIgnoreCase))
        {
            SettingsWindow.Toggle();
            return;
        }

        if (a.Equals("guide", StringComparison.OrdinalIgnoreCase))
        {
            GuideWindow.Toggle();
            return;
        }

        if (a.Equals("notes", StringComparison.OrdinalIgnoreCase) || a.Equals("notebook", StringComparison.OrdinalIgnoreCase))
        {
            NotesWindow.Toggle();
            return;
        }

        if (a.Equals("dnd", StringComparison.OrdinalIgnoreCase))
        {
            Config.DoNotDisturb = !Config.DoNotDisturb;
            Config.Save();
            ChatGui.Print($"[XIVChatHub] Do Not Disturb is {(Config.DoNotDisturb ? "on" : "off")}.");
            return;
        }

        if (a.Equals("log", StringComparison.OrdinalIgnoreCase))
        {
            ChatWindow.SaveLog();
            return;
        }

        if (a.Equals("stats", StringComparison.OrdinalIgnoreCase))
        {
            PrintStats();
            return;
        }

        if (a.Equals("next", StringComparison.OrdinalIgnoreCase) || a.Equals("prev", StringComparison.OrdinalIgnoreCase))
        {
            ChatWindow.CycleView(a.Equals("next", StringComparison.OrdinalIgnoreCase) ? 1 : -1);
            return;
        }

        if (a.Equals("type", StringComparison.OrdinalIgnoreCase))
        {
            ChatWindow.FocusInput();
            return;
        }

        if (a.Equals("help", StringComparison.OrdinalIgnoreCase))
        {
            HelpWindow.Toggle();
            return;
        }

        if (a.Equals("lock", StringComparison.OrdinalIgnoreCase) || a.Equals("unlock", StringComparison.OrdinalIgnoreCase))
        {
            var want = a.Equals("lock", StringComparison.OrdinalIgnoreCase);
            if (Config.LockWindow != want)
                ChatWindow.ToggleLock();
            ChatGui.Print($"[XIVChatHub] Chat window {(want ? "locked" : "unlocked")}.");
            return;
        }

        if (a.Equals("commands", StringComparison.OrdinalIgnoreCase) || a.Equals("plugins", StringComparison.OrdinalIgnoreCase))
        {
            Commands.Rebuild();
            ChatGui.Print($"[XIVChatHub] Found {Commands.PluginCount} plugin commands, {Commands.EmoteCount} unlocked emotes " +
                          $"({Commands.LockedEmoteCount} locked, hidden) and {Commands.GameCount} other game commands." +
                          (Commands.LastError != null ? $" Problem: {Commands.LastError}" : ""));
            SettingsWindow.OpenTab(SettingsWindow.Tab.Commands);
            return;
        }

        if (a.Equals("reload", StringComparison.OrdinalIgnoreCase) || a.Equals("history", StringComparison.OrdinalIgnoreCase))
        {
            ReloadGameHistory();
            return;
        }

        if (a.StartsWith("tell ", StringComparison.OrdinalIgnoreCase))
        {
            var target = a[5..].Trim();
            if (target.Length > 0)
            {
                ChatWindow.OpenWhisper(NormalizeTellTarget(target));
                return;
            }
        }

        ChatWindow.Toggle();
    }

    // ---------------------------------------------------------------- incoming chat

    private void OnChatMessage(IHandleableChatMessage message)
    {
        try
        {
            Ingest(message.LogKind, message.Sender, message.Message, DateTime.Now, fromHistory: false,
                sentByMe: message.SourceKind == XivChatRelationKind.LocalPlayer,
                source: message.SourceKind, target: message.TargetKind);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to process chat message");
        }
    }

    /// <summary>Turns one game chat line into a ChatHub entry (live or from the game's history).</summary>
    private void Ingest(XivChatType type, SeString senderSe, SeString messageSe, DateTime time, bool fromHistory,
                        bool sentByMe = false, XivChatRelationKind source = XivChatRelationKind.None,
                        XivChatRelationKind target = XivChatRelationKind.None)
    {
        var player = senderSe.Payloads.OfType<PlayerPayload>().FirstOrDefault();
        var senderName = player?.PlayerName ?? CleanName(senderSe.TextValue);
        var senderWorld = player?.World.ValueNullable?.Name.ExtractText() ?? "";

        // Your own lines never notify. The game usually says so via SourceKind; the name check
        // covers channels where it doesn't. (Outgoing tells are handled separately below.)
        // Several independent signs that a line is yours (any one is enough):
        //  - the game flagged it (SourceKind, checked by the caller);
        //  - the name matches your character;
        //  - it's in a player channel but the name isn't a clickable player link — the game
        //    links everyone's name except your own (and your name may be shown abbreviated,
        //    e.g. "Wyse ★", depending on your log name settings);
        //  - it's an echo of something you just sent from XIVChatHub.
        var playerChannel = Channels.ForType(type) is { } pch && pch != ChannelId.System;
        sentByMe |= IsMe(senderName, senderWorld) ||
                    (player == null && playerChannel && senderName.Length > 0) ||
                    WasJustSentByMe(messageSe.TextValue);

        // People's names aren't misspellings.
        if (player != null && namesTaughtToSpellChecker.Add(senderName))
            Spelling.AddKnownWords([senderName]);

        string? whisperKey = null;
        var outgoing = type == XivChatType.TellOutgoing;
        if (Channels.IsTell(type))
        {
            // For outgoing tells the game puts the *recipient* in the sender field, which is
            // exactly what we want for grouping the conversation.
            // Same-world tells can come without a world; that means your home world.
            if (string.IsNullOrEmpty(senderWorld))
                senderWorld = PlayerState.HomeWorld.ValueNullable?.Name.ExtractText() ?? "";
            whisperKey = string.IsNullOrEmpty(senderWorld) ? senderName : $"{senderName}@{senderWorld}";
        }

        // Spam, blocked words and blocked people: not shown, no sounds.
        if (Spam.Reason(type, senderName, senderWorld, messageSe.TextValue, sentByMe || outgoing, Config) is { } why)
        {
            Spam.Remember($"{time:HH:mm} {senderName}: {messageSe.TextValue}  ({why})");
            return;
        }

        // The same thing said again (recruiting shouts…): count it on the earlier line instead.
        if (Config.CollapseRepeats && !fromHistory && !sentByMe && !outgoing && !Channels.IsTell(type) &&
            senderName.Length > 0 && Store.FindRepeat(type, senderName, messageSe.TextValue, TimeSpan.FromMinutes(10)) is { } same)
        {
            same.Repeats++;
            same.LastRepeat = time;
            return;
        }

        // Links, icons and colours are extras: if anything about them fails, keep the plain line.
        IReadOnlyList<GameLink> links;
        string shownText;
        try
        {
            links = FindLinks(messageSe, out shownText);
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Couldn't read links in a chat line");
            links = [];
            shownText = messageSe.TextValue;
        }
        var entry = new ChatEntry
        {
            Time = time,
            Type = type,
            SourceKind = source,
            TargetKind = target,
            // Your own lines show your full name (the game may abbreviate it), so your colour applies.
            Sender = outgoing || sentByMe ? (PlayerState.CharacterName ?? senderName) : senderName,
            // Your own lines carry your home world, so a colour you gave yourself (Name@World) matches.
            SenderWorld = outgoing || (sentByMe && string.IsNullOrEmpty(senderWorld)) ? MyHomeWorld() : senderWorld,
            Target = outgoing ? senderName : "",
            TargetWorld = outgoing ? senderWorld : "",
            Text = shownText,
            RawText = messageSe.TextValue,
            Items = links,
            SenderPrefix = SenderMarks(senderSe.TextValue),
            Outgoing = outgoing,
            FromSelf = sentByMe || outgoing,
        };

        // Chat alerts: highlight + sound when someone says one of your words.
        Alerts.CharacterName = PlayerState.CharacterName;
        entry.Alert = Alerts.Check(entry.Text, AlertEngine.ChannelKey(type), entry.FromSelf);
        entry.AlertVersion = Alerts.Version;

        Store.Add(entry, whisperKey, fromHistory);

        // Keep our own copy on disk (not while replaying that copy).
        // Battle spam isn't kept, so it can't push your conversations out of the saved copy.
        if (!replayingArchive && Archive.IsOpen && Config.KeepChatBetweenSessions && !Battle.IsBattle(type))
            Archive.Add(new ChatArchive.Line
            {
                T = new DateTimeOffset(time).ToUnixTimeMilliseconds(),
                K = (int)type & 0x7F,
                S = Convert.ToBase64String(senderSe.Encode()),
                M = Convert.ToBase64String(messageSe.Encode()),
                Me = sentByMe,
                Src = (int)source,
                Dst = (int)target,
            });
        Pads.OnNewLine(entry, fromHistory);

        if (entry.Alert.Rule is { } rule && !fromHistory)
            FireAlert(rule, entry);
    }

    private void OnUnlock(Lumina.Excel.RowRef rowRef) => Commands.Invalidate();

    // ---------------------------------------------------------------- alerts

    private void FireAlert(AlertRule rule, ChatEntry entry)
    {
        if (Config.DoNotDisturb && !Config.DndLetAlertsThrough)
            return;
        if (Config.FlashWhenTabbedOut)
            WindowFlash.Flash();
        AlertSound.Play(rule);

        if (rule.Popup)
        {
            var where = Channels.IsTell(entry.Type) ? "a tell"
                : Channels.ForType(entry.Type) is { } ch ? Channels.Get(ch).Name
                : "chat";
            Notifications.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
            {
                Title = string.IsNullOrEmpty(entry.Sender) ? $"{rule.Name} ({where})" : $"{entry.Sender} in {where}",
                Content = entry.Text.Length > 200 ? entry.Text[..200] + "…" : entry.Text,
                Type = Dalamud.Interface.ImGuiNotification.NotificationType.Info,
            });
        }
    }

    // ---------------------------------------------------------------- spell check

    private void LoadSpellChecker()
    {
        try
        {
            Spelling.LoadBundled();
            Spelling.SetUserWords(Config.UserDictionary);
            Spelling.AddKnownWords(GameWords());
            Log.Information($"Spell check ready ({Spelling.WordCount} words)");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Couldn't load the spell check dictionaries");
        }
    }

    /// <summary>Names from the game's own data so places, jobs, duties and items aren't flagged.</summary>
    private static IEnumerable<string> GameWords()
    {
        var words = new List<string>();
        void From<T>(Func<T, Lumina.Text.ReadOnly.ReadOnlySeString> name) where T : struct, Lumina.Excel.IExcelRow<T>
        {
            try
            {
                var sheet = DataManager.GetExcelSheet<T>();
                foreach (var row in sheet)
                {
                    var text = name(row).ExtractText();
                    if (!string.IsNullOrWhiteSpace(text))
                        words.Add(text);
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, $"Couldn't read {typeof(T).Name} names for spell check");
            }
        }

        From<Lumina.Excel.Sheets.PlaceName>(r => r.Name);
        From<Lumina.Excel.Sheets.ClassJob>(r => r.Name);
        From<Lumina.Excel.Sheets.ClassJob>(r => r.Abbreviation);
        From<Lumina.Excel.Sheets.World>(r => r.Name);
        From<Lumina.Excel.Sheets.ContentFinderCondition>(r => r.Name);
        From<Lumina.Excel.Sheets.Item>(r => r.Name);
        From<Lumina.Excel.Sheets.Mount>(r => r.Singular);
        From<Lumina.Excel.Sheets.Companion>(r => r.Singular);
        From<Lumina.Excel.Sheets.ENpcResident>(r => r.Singular);
        return words;
    }

    // ---------------------------------------------------------------- game chat history

    /// <summary>
    /// Pulls every line the game's own chat log is currently holding (everything since you logged
    /// in, up to the game's limit) into ChatHub. Must run on the framework thread.
    /// </summary>
    /// <summary>After a reload or update, reopen the chat that was open before.</summary>
    private void RestoreLastView()
    {
        var saved = Config.LastView;
        if (saved.Length < 3 || saved[1] != ':')
            return;
        var value = saved[2..];
        try
        {
            switch (saved[0])
            {
                case 'c' when Enum.TryParse<ChannelId>(value, out var ch):
                    Store.Select(ViewKey.Of(ch));
                    break;
                case 'w' when value.Contains('@'):
                    // The conversation may not be in the game's log any more; reopen it anyway.
                    Store.GetOrCreateThread(value);
                    Store.Select(ViewKey.OfWhisper(value));
                    break;
                case 'f' when int.TryParse(value, out var fid) && Config.Feeds.Any(f => f.Id == fid):
                    Store.Select(ViewKey.OfFeed(fid));
                    break;
                case 'p' when int.TryParse(value, out var id) && Pads.Get(id) != null:
                    Store.Select(ViewKey.OfPad(id));
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Couldn't reopen the last chat");
        }
    }

    /// <summary>"/xivchathub stats": what's stored where (to check history loading).</summary>
    private void PrintStats()
    {
        lock (Store.Lock)
        {
            var perChannel = Channels.All.Select(d => (d.Name, Count: Store.Messages(d.Id).Count)).Where(x => x.Count > 0)
                                     .Select(x => $"{x.Name} {x.Count}");
            ChatGui.Print($"[XIVChatHub] Channels: {string.Join(", ", perChannel)}");
            var tells = Store.WhisperOrder.Sum(t => t.Messages.Count);
            ChatGui.Print($"[XIVChatHub] Whispers: {Store.WhisperOrder.Count} conversations, {tells} lines. Pads see {Store.PlayerLines.Count} player lines.");
            var byType = Store.Everything.GroupBy(e => (int)e.Type).OrderByDescending(g => g.Count()).Take(10)
                              .Select(g => $"{(Enum.IsDefined(typeof(XivChatType), (ushort)g.Key) ? ((XivChatType)g.Key).ToString() : "type " + g.Key)} {g.Count()}");
            ChatGui.Print($"[XIVChatHub] Everything ({Store.Everything.Count}): {string.Join(", ", byType)}");
        }
        var (inLog, loaded, skipped) = lastHistoryReport;
        ChatGui.Print($"[XIVChatHub] Game log at last load: {inLog} lines, {loaded} added, {skipped} unreadable.");
    }

    // ---------------------------------------------------------------- pop-out windows

    private readonly Dictionary<string, PopoutWindow> popouts = new();

    /// <summary>Opens (or brings back) a chat in its own window.</summary>
    public void OpenPopout(ViewKey view)
    {
        var key = ChatWindow.KeyOf(view);
        if (key.Length == 0) return;
        if (!popouts.TryGetValue(key, out var win))
        {
            win = new PopoutWindow(this, view, key.Replace(':', '_'));
            popouts[key] = win;
            WindowSystem.AddWindow(win);
            if (!Config.Popouts.Contains(key))
            {
                Config.Popouts.Add(key);
                Config.Save();
            }
        }
        win.IsOpen = true;
    }

    public void ClosePopout(PopoutWindow win)
    {
        var key = ChatWindow.KeyOf(win.View);
        Config.Popouts.Remove(key);
        Config.Save();
        // Removed on the next frame (not while it's drawing).
        Framework.RunOnTick(() =>
        {
            if (popouts.Remove(key, out var w))
                WindowSystem.RemoveWindow(w);
        });
    }

    private void RestorePopouts()
    {
        foreach (var key in Config.Popouts.ToList())
            if (ChatWindow.ParseView(key) is { } view)
                OpenPopout(view);
    }

    public ChatArchive Archive { get; } = new();
    private (int InLog, int Loaded, int Skipped) lastHistoryReport;
    private bool replayingArchive;
    private bool chatRestored;

    private static string? CharacterKey()
    {
        var name = PlayerState.CharacterName;
        return string.IsNullOrEmpty(name) ? null : $"{name}@{MyHomeWorld()}";
    }

    /// <summary>
    /// Fills the window: first XIVChatHub's own saved chat for this character, then anything newer
    /// from the game's log. Only once per login. Must run on the framework thread.
    /// </summary>
    private void RestoreChat()
    {
        if (chatRestored || !ClientState.IsLoggedIn || CharacterKey() is not { } who)
            return;
        chatRestored = true;
        UseCharacterProfile(who);

        var savedCount = 0;
        var already = new Dictionary<(int Kind, string Text), List<long>>();
        if (Config.KeepChatBetweenSessions)
        {
            Archive.Max = Math.Max(500, Config.MaxMessagesPerChannel * 10);
            var saved = Archive.Load(who);
            savedCount = saved.Count;
            replayingArchive = true;
            try
            {
                foreach (var l in saved)
                {
                    try
                    {
                        var msg = SeString.Parse(Convert.FromBase64String(l.M));
                        Ingest((XivChatType)(l.K & 0x7F), SeString.Parse(Convert.FromBase64String(l.S)), msg,
                            DateTimeOffset.FromUnixTimeMilliseconds(l.T).LocalDateTime, fromHistory: true, sentByMe: l.Me,
                            source: (XivChatRelationKind)l.Src, target: (XivChatRelationKind)l.Dst);
                        var key = (l.K & 0x7F, msg.TextValue);
                        if (!already.TryGetValue(key, out var times)) already[key] = times = new List<long>();
                        times.Add(l.T / 1000);
                    }
                    catch (Exception ex)
                    {
                        Log.Debug(ex, "Skipped a saved chat line");
                    }
                }
            }
            finally
            {
                replayingArchive = false;
            }
        }

        // Then everything in the game's log since you logged in that isn't in the saved copy yet.
        if (Config.LoadGameHistory)
            LoadGameHistory(already);
        Archive.SortByTime();
        Store.SortByTime();

        // Say what came back, so it's obvious if something didn't.
        var (inLog, loadedFromGame, skipped) = lastHistoryReport;
        Log.Information($"Chat restored: {savedCount} saved lines, {loadedFromGame} from the game's log ({inLog} there, {skipped} skipped)");
        if (skipped > 0)
            ChatGui.PrintError($"[XIVChatHub] {skipped} older chat lines couldn't be read (details in /xllog).");
    }

    private static string ProfilePath(string who) =>
        Path.Combine(PluginInterface.GetPluginConfigDirectory(), "Profiles",
            string.Concat(who.Where(c => char.IsLetterOrDigit(c) || c is '@' or '-' or '_')) + ".json");

    /// <summary>
    /// "Each character keeps its own settings": save the settings of the character you were, and
    /// load this character's (first time: they start as a copy of the current ones).
    /// </summary>
    public void UseCharacterProfile(string who)
    {
        if (!Config.PerCharacterSettings || Config.ActiveProfile == who)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ProfilePath(who))!);
            if (Config.ActiveProfile.Length > 0)
                File.WriteAllText(ProfilePath(Config.ActiveProfile), Newtonsoft.Json.JsonConvert.SerializeObject(Config));
            var path = ProfilePath(who);
            if (File.Exists(path))
            {
                Newtonsoft.Json.JsonConvert.PopulateObject(File.ReadAllText(path), Config,
                    new Newtonsoft.Json.JsonSerializerSettings { ObjectCreationHandling = Newtonsoft.Json.ObjectCreationHandling.Replace });
                Config.ApplyDefaults();
            }
            Config.PerCharacterSettings = true;
            Config.ActiveProfile = who;
            Config.Save();
            Log.Information($"Using {who}'s XIVChatHub settings");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Couldn't switch character settings");
        }
    }

    /// <summary>Turning per-character settings on: the current settings become this character's.</summary>
    public void StartCharacterProfiles()
    {
        if (CharacterKey() is { } who)
        {
            Config.ActiveProfile = who;
            Config.Save();
        }
    }

    private void OnLogout(int type, int code)
    {
        // Keep this character's settings in their own file too.
        if (Config.PerCharacterSettings && Config.ActiveProfile.Length > 0)
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ProfilePath(Config.ActiveProfile))!);
                File.WriteAllText(ProfilePath(Config.ActiveProfile), Newtonsoft.Json.JsonConvert.SerializeObject(Config));
            }
            catch (Exception ex) { Log.Warning(ex, "Couldn't save character settings"); }
        Archive.Close();
        chatRestored = false;
    }

    private int LoadGameHistory(Dictionary<(int Kind, string Text), List<long>>? skipIfSaved = null)
    {
        var logModule = RaptureLogModule.Instance();
        if (logModule == null)
            return 0;

        var count = (int)logModule->GetLogMessageCount();
        var loaded = 0;
        var skipped = 0;
        for (var i = 0; i < count; i++)
        {
            try
            {
                if (!logModule->GetLogMessageDetail(i, out var sender, out var message, out var logKind,
                        out var casterKind, out var targetKind, out var timestamp))
                    continue;

                var time = timestamp > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(timestamp).LocalDateTime
                    : DateTime.Now;
                var messageSe = SeString.Parse(message);
                // Already in our saved copy (same kind and words within a few seconds).
                if (skipIfSaved != null && skipIfSaved.TryGetValue(((int)logKind & 0x7F, messageSe.TextValue), out var savedTimes) &&
                    savedTimes.Any(t => Math.Abs(t - timestamp) <= 3))
                    continue;

                Ingest((XivChatType)(logKind & 0x7F), SeString.Parse(sender), messageSe, time, fromHistory: true,
                    source: (XivChatRelationKind)casterKind, target: (XivChatRelationKind)targetKind);
                loaded++;
            }
            catch (Exception ex)
            {
                skipped++;
                if (skipped <= 5) Log.Warning(ex, $"Skipped chat history line {i}");
            }
        }

        Log.Information($"Loaded {loaded} chat lines from the game's log ({count} in the log, {skipped} skipped)");
        lastHistoryReport = (count, loaded, skipped);
        return loaded;
    }

    /// <summary>Clears ChatHub and re-reads the game's chat log (keeps whisper tabs that are pinned).</summary>
    public void ReloadGameHistory()
    {
        Framework.RunOnFrameworkThread(() =>
        {
            // Start over from the saved copy plus the game's log (nothing is lost).
            Archive.Save(force: true);
            Store.ClearAll();
            chatRestored = false;
            RestoreChat();
            var (_, fromGame, _) = lastHistoryReport;
            ChatGui.Print($"[XIVChatHub] Reloaded your chat: {Store.Everything.Count} lines ({fromGame} added from the game's log).");
        });
    }

    private void OnWhisperAlert(WhisperThread thread)
    {
        if (Config.IsWhisperMuted(thread.Key))
            return;
        if (Config.DoNotDisturb)
        {
            SendAwayReply(thread.Key);
            if (!Config.DndLetTellsThrough)
                return;
        }
        if (Config.FlashWhenTabbedOut)
            WindowFlash.Flash();
        if (Config.OpenOnWhisper)
            ChatWindow.IsOpen = true;
        if (!Config.SoundOnWhisper)
            return;
        var se = Math.Clamp(Config.WhisperSoundEffect, 1, 16);
        // Same sounds as <se.1> .. <se.16> in macros.
        Framework.RunOnFrameworkThread(() => UIGlobals.PlayChatSoundEffect((uint)se));
    }

    /// <summary>
    /// Every game link in a message (items, players, map flags, Party Finder, quests, statuses,
    /// plugin links) and where it sits in the plain text.
    /// </summary>
    /// <summary>Party slot numbers and similar game marks at the start of a sender's name.</summary>
    private static string SenderMarks(string sender)
    {
        var i = 0;
        while (i < sender.Length && sender[i] >= '\uE000' && sender[i] <= '\uF8FF') i++;
        return sender[..i];
    }

    /// <summary>Space kept in the text where a game icon is drawn.</summary>
    public const string IconSpace = "\u00A0\u00A0\u00A0\u00A0";

    /// <summary>The game's colour for a coloured-text marker, or null if it can't be looked up.</summary>
    private static System.Numerics.Vector4? SafeColor(UIForegroundPayload fg)
    {
        try
        {
            var row = DataManager.GetExcelSheet<Lumina.Excel.Sheets.UIColor>().GetRowOrDefault(fg.ColorKey);
            if (row is not { } r) return null;
            var rgba = r.Dark; // the colour the game uses on its dark UI
            return new System.Numerics.Vector4(((rgba >> 24) & 0xFF) / 255f, ((rgba >> 16) & 0xFF) / 255f,
                                               ((rgba >> 8) & 0xFF) / 255f, 1f);
        }
        catch
        {
            return null;
        }
    }

    private static IReadOnlyList<GameLink> FindLinks(SeString se, out string shownText)
    {
        var text = new System.Text.StringBuilder();
        List<GameLink>? links = null;
        var pos = 0;
        Payload? open = null;
        var openStart = 0;

        void Close(int end)
        {
            if (open == null || end <= openStart) { open = null; return; }
            var len = end - openStart;
            GameLink? link = open switch
            {
                ItemPayload i => new GameLink { Start = openStart, Length = len, Kind = GameLinkKind.Item, Id = i.ItemId, RawId = i.RawItemId, Hq = i.IsHQ },
                PlayerPayload pl => new GameLink { Start = openStart, Length = len, Kind = GameLinkKind.Player, Name = pl.PlayerName, World = pl.World.ValueNullable?.Name.ExtractText() },
                MapLinkPayload m => new GameLink { Start = openStart, Length = len, Kind = GameLinkKind.Map, Map = m },
                PartyFinderPayload pf => new GameLink { Start = openStart, Length = len, Kind = GameLinkKind.PartyFinder, Id = pf.ListingId },
                DalamudLinkPayload dl => new GameLink { Start = openStart, Length = len, Kind = GameLinkKind.Plugin, Plugin = dl.Plugin, CommandId = dl.CommandId, Message = se },
                QuestPayload q => new GameLink { Start = openStart, Length = len, Kind = GameLinkKind.Quest, Id = q.Quest.RowId },
                StatusPayload st => new GameLink { Start = openStart, Length = len, Kind = GameLinkKind.Status, Id = st.Status.RowId },
                _ => null,
            };
            if (link != null)
                (links ??= []).Add(link);
            open = null;
        }

        // Coloured words (the game's in-line colours in system messages).
        var colorStack = new Stack<(System.Numerics.Vector4 Color, int Start)>();
        void EndColor(int end)
        {
            if (colorStack.Count == 0) return;
            var (c, start) = colorStack.Pop();
            if (end > start)
                (links ??= []).Add(new GameLink { Start = start, Length = end - start, Kind = GameLinkKind.Color, Color = c });
            // The colour underneath carries on from here.
            if (colorStack.Count > 0)
            {
                var (under, _) = colorStack.Pop();
                colorStack.Push((under, end));
            }
        }

        foreach (var p in se.Payloads)
        {
            if (p is UIForegroundPayload fg)
            {
                if (fg.IsEnabled && fg.ColorKey != 0)
                {
                    // Close the run of the colour underneath, then start this one.
                    if (colorStack.Count > 0)
                    {
                        var (under, ustart) = colorStack.Pop();
                        if (pos > ustart)
                            (links ??= []).Add(new GameLink { Start = ustart, Length = pos - ustart, Kind = GameLinkKind.Color, Color = under });
                        colorStack.Push((under, pos));
                    }
                    if (SafeColor(fg) is { } col)
                        colorStack.Push((col, pos));
                }
                else
                {
                    EndColor(pos);
                }
            }

            switch (p)
            {
                case ItemPayload or PlayerPayload or MapLinkPayload or PartyFinderPayload or DalamudLinkPayload or QuestPayload or StatusPayload:
                    Close(pos);
        while (colorStack.Count > 0)
            EndColor(pos);
                    open = p;
                    openStart = pos;
                    break;
                case RawPayload raw when open != null && raw.Equals(RawPayload.LinkTerminator):
                    Close(pos);
                    break;
            }
            if (p is IconPayload { Icon: BitmapFontIcon.CrossWorld })
            {
                // The game's cross-world mark between a name and its world: it's in our font as a character.
                var mark = ((char)SeIconChar.CrossWorld).ToString();
                text.Append(mark);
                pos += mark.Length;
            }
            else if (p is IconPayload icon)
            {
                (links ??= []).Add(new GameLink { Start = pos, Length = IconSpace.Length, Kind = GameLinkKind.Icon, IconId = (uint)icon.Icon });
                text.Append(IconSpace);
                pos += IconSpace.Length;
            }
            else if (p is ITextProvider tp)
            {
                text.Append(tp.Text);
                pos += tp.Text?.Length ?? 0;
            }
        }
        Close(pos);

        shownText = text.ToString();
        return links ?? (IReadOnlyList<GameLink>)[];
    }

    public string HomeWorldName => MyHomeWorld();

    private static string MyHomeWorld() => PlayerState.HomeWorld.ValueNullable?.Name.ExtractText() ?? "";

    /// <summary>True if this name (and world, when known) is the logged-in character.</summary>
    private static bool IsMe(string name, string world)
    {
        var me = PlayerState.CharacterName;
        if (string.IsNullOrEmpty(me) || !string.Equals(name, me, StringComparison.OrdinalIgnoreCase))
            return false;
        if (string.IsNullOrEmpty(world))
            return true;
        var home = PlayerState.HomeWorld.ValueNullable?.Name.ExtractText();
        return string.IsNullOrEmpty(home) || string.Equals(world, home, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Strips the cross-world / party-number glyphs the game prefixes onto names.</summary>
    internal static string CleanName(string raw)
    {
        var chars = raw.Where(c => c < '' || c > '').ToArray();
        return new string(chars).Trim();
    }

    /// <summary>"First Last" → "First Last@HomeWorld"; leaves "First Last@World" alone.</summary>
    internal static string NormalizeTellTarget(string target)
    {
        target = target.Trim();
        if (target.Contains('@'))
            return target;
        var world = PlayerState.HomeWorld.ValueNullable?.Name.ExtractText();
        return string.IsNullOrEmpty(world) ? target : $"{target}@{world}";
    }

    // ---------------------------------------------------------------- sending

    /// <summary>Queues text to be sent through the game's chat box on the next framework tick.</summary>
    /// <summary>
    /// Sends a message. Messages go out one at a time with a short gap, because the game silently
    /// drops chat that's sent too quickly (e.g. part 2 of a long post right after part 1).
    /// </summary>
    // Who got an away reply, and when (one every 15 minutes per person).
    private readonly Dictionary<string, long> awayReplied = new(StringComparer.OrdinalIgnoreCase);

    private void SendAwayReply(string who)
    {
        if (!Config.AwayReplyEnabled || string.IsNullOrWhiteSpace(Config.AwayReply))
            return;
        var now = Environment.TickCount64;
        if (awayReplied.TryGetValue(who, out var last) && now - last < 15 * 60_000)
            return;
        awayReplied[who] = now;
        Send($"/tell {who} {Config.AwayReply.Trim()}");
    }

    public void Send(string text)
    {
        lock (sendQueue)
            sendQueue.Enqueue(text);
    }

    private readonly Queue<string> sendQueue = new();
    private long lastSendTick;

    /// <summary>Messages still waiting to go out (shown under the message box).</summary>
    public int PendingSends
    {
        get { lock (sendQueue) return sendQueue.Count; }
    }

    /// <summary>Framework thread, every frame: send the next queued message once the gap has passed.</summary>
    private void PumpSendQueue()
    {
        string next;
        lock (sendQueue)
        {
            if (sendQueue.Count == 0)
                return;
            var gap = Math.Clamp(Config.SendGapMs, 0, 5000);
            if (Environment.TickCount64 - lastSendTick < gap)
                return;
            next = sendQueue.Dequeue();
        }
        lastSendTick = Environment.TickCount64;
        // Commands that don't produce chat (e.g. /em is fine, /isearch too) still count; keeping
        // every send spaced out is simplest and matches what the game tolerates.
        RememberSent(next);
        try { ChatSender.Send(next); }
        catch (Exception ex) { Log.Warning(ex, "Sending failed"); }
    }

    // Recently sent message bodies, so their echo from the game is recognised as yours.
    private readonly List<(string Body, long Tick)> recentlySent = new();
    private readonly Lock sentLock = new();

    private void RememberSent(string text)
    {
        // "/fc hello there" → "hello there"; plain text stays as is.
        var body = text;
        if (body.StartsWith('/'))
        {
            var space = body.IndexOf(' ');
            if (space < 0) return; // a bare command: nothing will echo back
            body = body[(space + 1)..];
            // "/tell Name@World hi": the name is part of the command, not the message
            var cmd = text[..space].ToLowerInvariant();
            if (cmd is "/t" or "/tell")
            {
                var at = body.IndexOf('@');
                var next = at >= 0 ? body.IndexOf(' ', at) : -1;
                body = next >= 0 ? body[(next + 1)..] : body;
            }
        }
        body = body.Trim();
        if (body.Length == 0) return;

        lock (sentLock)
        {
            var now = Environment.TickCount64;
            recentlySent.RemoveAll(x => now - x.Tick > 15_000);
            recentlySent.Add((body, now));
        }
    }

    private bool WasJustSentByMe(string text)
    {
        var t = text.Trim();
        lock (sentLock)
        {
            var now = Environment.TickCount64;
            var i = recentlySent.FindIndex(x => now - x.Tick <= 15_000 && string.Equals(x.Body, t, StringComparison.Ordinal));
            if (i < 0) return false;
            recentlySent.RemoveAt(i); // each send matches one echo
            return true;
        }
    }

    // ---------------------------------------------------------------- vanilla chat visibility

    /// <summary>
    /// True once you're in the game and its chat log has appeared (not on the title screen,
    /// character select or the first loading screen). XIVChatHub only shows from then on.
    /// </summary>
    public bool ChatReady { get; private set; }
    private long inWorldSince = -1;

    private void UpdateChatReady()
    {
        if (!ClientState.IsLoggedIn || ObjectTable.LocalPlayer == null)
        {
            inWorldSince = -1;
            // Back at the title screen / character select: wait for the chat log again.
            if (!ClientState.IsLoggedIn)
                ChatReady = false;
            return;
        }
        if (ChatReady)
            return;

        // Safety net: if the chat log stays hidden (another plugin hides it, say), show anyway
        // a few seconds after your character is in the world.
        var now = Environment.TickCount64;
        if (inWorldSince < 0) inWorldSince = now;
        var chatLog = (AtkUnitBase*)GameGui.GetAddonByName("ChatLog").Address;
        var chatShown = chatLog != null && (chatLog->IsVisible || hiddenByUs.Contains("ChatLog"));
        if (!chatShown && now - inWorldSince < 5000)
            return;

        ChatReady = true;
        // First time: show how everything works (now that there's something to see).
        if (!Config.HelpShown)
        {
            HelpWindow.IsOpen = true;
            Config.HelpShown = true;
            Config.Save();
        }
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        PumpSendQueue();
        UpdateChatReady();
        if (ChatReady)
            ChatWindow.WatchForFlagClick();
        if (ChatReady && !chatRestored)
            RestoreChat(); // loaded at the title screen: fill in once you're in
        Archive.SaveOccasionally();
        Pads.Update(); // who you're targeting, for pads that follow your target

        // Enter, "/" or Reply would open the game's chat box: type in XIVChatHub instead whenever
        // it's your chat (its window is open, or the game's chat is hidden).
        if (Config.EnterOpensChatHub && ChatReady && (Config.HideVanillaChat || ChatWindow.IsOpen))
            TakeOverGameChatInput();

        var shouldHide = Config.HideVanillaChat && ChatWindow.IsOpen && ChatReady;
        if (shouldHide)
            HideVanillaChat();
        else if (hiddenByUs.Count > 0)
            RestoreVanillaChat();
    }

    /// <summary>
    /// If the game just opened its own chat box (Enter, "/", reply key…), close it and move
    /// whatever was typed into XIVChatHub's message box instead.
    /// </summary>
    private void TakeOverGameChatInput()
    {
        var atk = RaptureAtkModule.Instance();
        if (atk == null || !atk->IsTextInputActive())
            return;

        var chatLog = (AtkUnitBase*)GameGui.GetAddonByName("ChatLog").Address;
        var stage = AtkStage.Instance();
        if (chatLog == null || stage == null)
            return;

        var focus = stage->GetFocus();
        var textInput = FindTextInput(chatLog);
        if (focus == null || !IsInside(focus, chatLog, textInput))
            return; // some other text box (market board search etc.) — leave it alone

        var typed = "";
        var hasLinks = false;
        if (textInput != null)
        {
            // The raw text keeps the game's link codes (an item you just "Link"ed, a <flag>…),
            // so links come across as real links.
            var raw = textInput->RawString;
            if (raw.StringPtr.Value != null && raw.BufUsed > 1)
            {
                var bytes = new ReadOnlySpan<byte>(raw.StringPtr.Value, (int)raw.BufUsed - 1).ToArray();
                typed = ChatLinks.FromGame(bytes);
                hasLinks = typed.IndexOf(ChatLinks.Open) >= 0;
            }
            if (string.IsNullOrEmpty(typed))
                typed = textInput->EvaluatedString.ToString();
            textInput->SetText("");
        }

        stage->ClearFocus();
        // XIVChatHub decides whether this keystroke also reached its own box (so "/" is never lost
        // and never doubled).
        ChatWindow.TakeOverInput(hasLinks ? typed : CleanTyped(typed));
    }

    private static AtkComponentTextInput* FindTextInput(AtkUnitBase* addon)
    {
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || (ushort)node->Type < 1000)
                continue;
            var component = ((AtkComponentNode*)node)->Component;
            if (component != null && component->GetComponentType() == ComponentType.TextInput)
                return (AtkComponentTextInput*)component;
        }
        return null;
    }

    /// <summary>Is the focused node part of the chat log (its own tree, or its text box's)?</summary>
    private static bool IsInside(AtkResNode* focus, AtkUnitBase* addon, AtkComponentTextInput* textInput)
    {
        for (var n = focus; n != null; n = n->ParentNode)
        {
            if (n == addon->RootNode)
                return true;
        }

        if (textInput != null)
        {
            var uld = &((AtkComponentBase*)textInput)->UldManager;
            for (var i = 0; i < uld->NodeListCount; i++)
                if (uld->NodeList[i] == focus)
                    return true;
        }
        return false;
    }

    /// <summary>Drops the game's control characters from text read out of its text box.</summary>
    private static string CleanTyped(string s) =>
        new string(s.Where(c => !char.IsControl(c) && (c < '\uE000' || c > '\uF8FF')).ToArray());

    private void HideVanillaChat()
    {
        foreach (var name in VanillaChatAddons)
        {
            var addon = (AtkUnitBase*)GameGui.GetAddonByName(name).Address;
            if (addon == null || !addon->IsVisible)
                continue;
            addon->IsVisible = false;
            hiddenByUs.Add(name);
        }
    }

    private void RestoreVanillaChat()
    {
        foreach (var name in hiddenByUs)
        {
            var addon = (AtkUnitBase*)GameGui.GetAddonByName(name).Address;
            if (addon != null)
                addon->IsVisible = true;
        }
        hiddenByUs.Clear();
    }
}
