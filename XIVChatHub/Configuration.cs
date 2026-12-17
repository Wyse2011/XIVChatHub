using Dalamud.Configuration;
using Newtonsoft.Json;

namespace XIVChatHub;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Hide the game's own chat log while XIVChatHub is open.</summary>
    public bool HideVanillaChat { get; set; } = false;

    /// <summary>
    /// When XIVChatHub is open or the game's chat is hidden: when the game would open its chat box
    /// (Enter, "/", reply…), type in XIVChatHub instead.
    /// </summary>
    public bool EnterOpensChatHub { get; set; } = true;

    /// <summary>Suggest slash commands (game + plugins) while typing "/…".</summary>
    public bool CommandAutocomplete { get; set; } = true;

    /// <summary>Width of the channel bar on the left. Narrow = icon buttons; wide (110+) = named rows.</summary>
    public float RailWidth { get; set; } = 72f;

    /// <summary>What whisper buttons show.</summary>
    public WhisperLabelMode WhisperLabel { get; set; } = WhisperLabelMode.Initials;

    /// <summary>Your nicknames for whisper partners (key: "name@world", lower-case).</summary>
    public Dictionary<string, string> WhisperNicknames { get; set; } = new();

    public string? NicknameFor(string key) =>
        WhisperNicknames.TryGetValue(key.ToLowerInvariant(), out var n) && !string.IsNullOrWhiteSpace(n) ? n : null;

    /// <summary>The Help window has been shown once (it opens by itself the first time).</summary>
    public bool HelpShown { get; set; }

    /// <summary>The chat that was open last ("c:Party", "w:Name@World", "p:3"), reopened after a reload or update.</summary>
    public string LastView { get; set; } = "";

    /// <summary>Web links in chat can be clicked to open them in your browser.</summary>
    public bool ClickableLinks { get; set; } = true;

    /// <summary>Keep the chat window underneath other plugins' windows (Lifestream etc.), like the game's chat.</summary>
    public bool StayBehindOtherWindows { get; set; } = true;

    /// <summary>
    /// Game windows (map, inventory…) show on top of the chat: the chat isn't drawn where they
    /// are, and clicks there go to the game.
    /// </summary>
    public bool GameWindowsOnTop { get; set; } = true;

    /// <summary>Retainer names by retainer id (remembered, since the game only loads them at a summoning bell).</summary>
    public Dictionary<ulong, string> RetainerNames { get; set; } = new();

    /// <summary>The Notebook: your own notes and saved commands.</summary>
    public List<Note> Notes { get; set; } = new();

    /// <summary>In ALL, clicking someone's name sends them tells from ALL (instead of opening their tab).</summary>
    public bool ClickNameTellsInAll { get; set; } = true;

    /// <summary>Hovering an item link shows the game's own item tooltip (with other plugins' rows).</summary>
    public bool GameItemTooltip { get; set; } = true;

    /// <summary>Like the game: after Enter sends a message, leave the box (Enter again to type).</summary>
    public bool LeaveBoxAfterSending { get; set; } = true;

    /// <summary>Battle log: whose actions to show (group keys from <see cref="Battle.Groups"/>).</summary>
    public HashSet<string>? BattleWho { get; set; }
    /// <summary>Battle log: kinds of battle line to leave out (ChatKinds keys).</summary>
    public HashSet<string> BattleHiddenKinds { get; set; } = new();
    /// <summary>Use the battle log's "who" filter for battle lines in ALL too.</summary>
    public bool BattleFilterInAll { get; set; } = true;

    /// <summary>Item names in links use the game's rarity colours.</summary>
    public bool ItemRarityColors { get; set; } = true;

    /// <summary>Keep the game's own coloured words inside messages (e.g. amounts, names in system lines).</summary>
    public bool GameTextColors { get; set; } = true;

    /// <summary>Draw the game's little icons inside messages (role icons, gil…).</summary>
    public bool ShowGameIcons { get; set; } = true;
    /// <summary>Party chat: show the speaker's party slot number before their name.</summary>
    public bool ShowPartyNumbers { get; set; } = true;
    /// <summary>Put the game's cross-world mark after the names of people from other worlds (off: the game doesn't either).</summary>
    public bool ShowCrossWorldMarkOnNames { get; set; }
    /// <summary>How names are shown on messages (like the game's "Display names as").</summary>
    public NameFormat NameFormat { get; set; } = NameFormat.Full;

    /// <summary>Feeds: ALL-style views with their own filters (like the game's extra log tabs).</summary>
    public List<FeedConfig> Feeds { get; set; } = new();

    /// <summary>Put the window exactly where the game's chat log is in your HUD Layout, at its size.</summary>
    public bool FollowHudLayout { get; set; }

    /// <summary>The rail's bottom section (Guide, Notebook, buttons) is tucked away behind an arrow.</summary>
    public bool FooterCollapsed { get; set; }

    /// <summary>Minimum time between messages XIVChatHub sends (the game drops chat sent faster).</summary>
    public int SendGapMs { get; set; } = 1200;

    /// <summary>/isearch is done by XIVChatHub (item name suggestions, results with where each item is).</summary>
    public bool OwnItemSearch { get; set; } = true;

    /// <summary>Colour "speech", *actions* and ((OOC)) in messages.</summary>
    public bool RoleplayColors { get; set; } = true;

    /// <summary>Your notes about people (by "Name@World"), shown when you hover their name.</summary>
    public Dictionary<string, string> PersonNotes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Show "123 words · 2 parts" while you write a longer message.</summary>
    public bool ShowWordCount { get; set; } = true;

    /// <summary>Flash the game's taskbar button for tells and alerts while you're in another window.</summary>
    public bool FlashWhenTabbedOut { get; set; } = true;

    /// <summary>Do Not Disturb: no sounds, pop-ups, shakes or flashing.</summary>
    public bool DoNotDisturb { get; set; }
    public bool DndLetTellsThrough { get; set; }
    public bool DndLetAlertsThrough { get; set; }
    /// <summary>While Do Not Disturb is on, answer tells automatically (once per person every 15 minutes).</summary>
    public bool AwayReplyEnabled { get; set; }
    public string AwayReply { get; set; } = "Sorry, I'm busy right now. I'll get back to you soon!";

    /// <summary>Messages you pinned, per chat.</summary>
    public List<PinnedMessage> PinnedMessages { get; set; } = new();

    /// <summary>Show a "New messages" line where you left off in each chat.</summary>
    public bool ShowNewMessagesLine { get; set; } = true;

    /// <summary>Hide gil-seller spam in Shout, Yell, Say, Novice Network and tells from strangers.</summary>
    public bool SpamFilter { get; set; } = true;
    public List<string> BlockedWords { get; set; } = new();
    /// <summary>"Name" or "Name@World": nothing they say is shown.</summary>
    public List<string> BlockedPeople { get; set; } = new();
    /// <summary>The same line from the same person within 10 minutes shows once, with ×N.</summary>
    public bool CollapseRepeats { get; set; } = true;

    /// <summary>Drag over message text to highlight and copy part of it.</summary>
    public bool SelectableText { get; set; } = true;

    /// <summary>A "Today / Yesterday / Mon 14 Dec" line between days.</summary>
    public bool ShowDaySeparators { get; set; } = true;

    /// <summary>Font for chat text (easier-to-read options included).</summary>
    public ChatFontChoice ChatFont { get; set; } = ChatFontChoice.Default;

    /// <summary>Drafts you saved for later, per chat.</summary>
    public List<SavedDraft> SavedDrafts { get; set; } = new();

    /// <summary>After you've been away from the game a while, sum up what you missed.</summary>
    public bool ShowAwaySummary { get; set; } = true;

    /// <summary>Pop-out windows that were open (view keys like "w:Name@World").</summary>
    public List<string> Popouts { get; set; } = new();

    /// <summary>Each character keeps its own settings (pads, alerts, colours, layout…).</summary>
    public bool PerCharacterSettings { get; set; }
    /// <summary>Which character's settings are loaded right now.</summary>
    public string ActiveProfile { get; set; } = "";

    /// <summary>Save your chat to disk so updates, reloads and restarts don't wipe it.</summary>
    public bool KeepChatBetweenSessions { get; set; } = true;

    /// <summary>Fade the window after a while with nothing happening (like the game's log).</summary>
    public FadeMode FadeMode { get; set; } = FadeMode.Off;
    public float FadeAfterSeconds { get; set; } = 15f;
    /// <summary>How visible it stays when faded (0 = gone, 1 = no fade).</summary>
    public float FadeOpacity { get; set; } = 0.15f;

    /// <summary>Keep XIVChatHub on screen in GPose (Dalamud hides plugin windows there by default).</summary>
    public bool ShowInGpose { get; set; } = true;

    /// <summary>
    /// Chats that can't be sent while in GPose (ChannelId names, plus "Tell"). Null until first
    /// load, then defaults to tells only. You can change it in Settings → General → GPose.
    /// </summary>
    public HashSet<string>? GposeBlocked { get; set; }

    /// <summary>Number the parts of long posts " (1/3)".</summary>
    public bool NumberParts { get; set; } = true;

    /// <summary>How many lines the message box grows to before it scrolls.</summary>
    public int MaxInputLines { get; set; } = 8;

    /// <summary>Lock the chat window so it can't be moved or resized.</summary>
    public bool LockWindow { get; set; }

    /// <summary>Open the XIVChatHub window automatically when the plugin loads / you log in.</summary>
    public bool OpenOnLoad { get; set; } = true;

    /// <summary>Open the XIVChatHub window if it's closed when someone whispers you.</summary>
    public bool OpenOnWhisper { get; set; } = true;

    /// <summary>Show every channel on the rail, even ones nobody has spoken in yet.</summary>
    public bool ShowEmptyChannels { get; set; } = false;

    /// <summary>On load, pull in everything the game's chat log already holds.</summary>
    public bool LoadGameHistory { get; set; } = true;

    public bool ShakeOnWhisper { get; set; } = true;
    public bool SoundOnWhisper { get; set; } = true;

    /// <summary>Game sound effect played for a new whisper (the &lt;se.1&gt;..&lt;se.16&gt; sounds).</summary>
    public int WhisperSoundEffect { get; set; } = 6;

    public bool ShowTimestamps { get; set; } = true;
    public bool Use24HourClock { get; set; } = true;
    /// <summary>Timestamps in server time (UTC) instead of your computer's time, like "/chatlog time server".</summary>
    public bool ServerTimeStamps { get; set; }

    /// <summary>Group consecutive messages from the same sender under one header, like Discord.</summary>
    public bool GroupMessages { get; set; } = true;

    public int MaxMessagesPerChannel { get; set; } = 1000;

    // ------------------------------------------------------------------ ALL feed filter

    /// <summary>
    /// Chat kinds (keys from <see cref="ChatKinds"/>) hidden from the ALL feed. Null until first
    /// load, then filled with the defaults (battle spam hidden). Kept null-by-default so saved
    /// choices aren't merged with defaults on load.
    /// </summary>
    public HashSet<string>? HiddenInAll { get; set; }

    /// <summary>LogKind ids not in the catalogue that you've hidden from ALL.</summary>
    public HashSet<int> HiddenUnknownTypesInAll { get; set; } = new();

    /// <summary>Lines containing any of these (case-insensitive) are hidden from ALL.</summary>
    public List<string> HideLinesContaining { get; set; } = new();

    /// <summary>Show example lines under each toggle in the ALL-feed settings.</summary>
    public bool ShowFilterExamples { get; set; } = true;

    // ------------------------------------------------------------------ notifications

    /// <summary>Channels (ChannelId names) whose new messages don't count as unread.</summary>
    public HashSet<string> MutedChannels { get; set; } = new();

    /// <summary>Whisper partners ("Name@World", lower-case) whose tells don't badge, shake, ping or open the window.</summary>
    public HashSet<string> MutedWhispers { get; set; } = new();

    public bool IsMuted(ChannelId id) => MutedChannels.Contains(id.ToString());
    public bool IsWhisperMuted(string key) => MutedWhispers.Contains(key.ToLowerInvariant());

    /// <summary>Channels the user has hidden from the rail (by ChannelId name).</summary>
    public HashSet<string> HiddenChannels { get; set; } = new();

    /// <summary>Whisper partners pinned to the rail, kept across sessions ("Name@World").</summary>
    public List<string> PinnedWhispers { get; set; } = new();

    // ------------------------------------------------------------------ appearance

    /// <summary>All the colours. Edit in Settings → Appearance.</summary>
    public Theme Theme { get; set; } = Theme.DiscordDark();

    /// <summary>Typing text takes the colour of the channel it'll be sent to.</summary>
    public bool ColorInputByChannel { get; set; } = true;

    /// <summary>Channel header size in pixels. 0 = automatic (a bit bigger than the chat text).</summary>
    public float HeaderSizePx { get; set; } = 0f;

    /// <summary>Message text size in pixels. 0 = Dalamud's default size.</summary>
    public float TextSizePx { get; set; } = 0f;

    // ------------------------------------------------------------------ people

    /// <summary>Custom colours for specific people, used in every channel.</summary>
    public List<PlayerColor> PlayerColors { get; set; } = new();

    // ------------------------------------------------------------------ spelling

    public bool SpellCheckEnabled { get; set; } = true;

    /// <summary>Your own dictionary ("Add to dictionary" in the right-click menu).</summary>
    public SortedSet<string> UserDictionary { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ alerts

    /// <summary>Built-in alert for your character's name (and nicknames).</summary>
    public NameAlertSettings NameAlert { get; set; } = new();

    /// <summary>Your own keyword alerts.</summary>
    public List<AlertRule> Alerts { get; set; } = new();

    // ------------------------------------------------------------------ pads

    /// <summary>Pads: views that follow a set of people (Inkwell / Snooper style).</summary>
    public List<PadConfig> Pads { get; set; } = new();

    // ------------------------------------------------------------------ helpers

    /// <summary>Fills in defaults for settings that need them (call once after loading).</summary>
    public void ApplyDefaults()
    {
        HiddenInAll ??= new HashSet<string>(ChatKinds.DefaultHiddenKeys);
        GposeBlocked ??= new HashSet<string> { AlertRule.TellChannel };
        BattleWho ??= new HashSet<string>(Battle.DefaultWho);
    }

    /// <summary>Should a line of this type and text appear in the ALL feed?</summary>
    public bool ShowInAll(int logKind, string text)
    {
        var kind = ChatKinds.ForType(logKind);
        if (kind != null ? HiddenInAll!.Contains(kind.Key) : HiddenUnknownTypesInAll.Contains(logKind))
            return false;

        foreach (var f in HideLinesContaining)
            if (f.Length > 0 && text.Contains(f, StringComparison.OrdinalIgnoreCase))
                return false;

        return true;
    }

    [JsonIgnore] private Dictionary<string, PlayerColor>? playerColorIndex;

    /// <summary>Finds a custom colour for this person: exact Name@World first, then any-world entries.</summary>
    public PlayerColor? FindPlayerColor(string name, string world)
    {
        if (string.IsNullOrEmpty(name) || PlayerColors.Count == 0)
            return null;

        if (playerColorIndex == null)
        {
            playerColorIndex = new Dictionary<string, PlayerColor>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in PlayerColors)
                playerColorIndex[string.IsNullOrEmpty(p.World) ? p.Name.Trim() : $"{p.Name.Trim()}@{p.World.Trim()}"] = p;
        }

        if (!string.IsNullOrEmpty(world) && playerColorIndex.TryGetValue($"{name}@{world}", out var exact))
            return exact;
        return playerColorIndex.GetValueOrDefault(name);
    }

    /// <summary>Call after changing <see cref="PlayerColors"/> so lookups see the change.</summary>
    public void PlayerColorsChanged() => playerColorIndex = null;

    public void Save()
    {
        PlayerColorsChanged();
        Plugin.PluginInterface.SavePluginConfig(this);
    }
}

public enum WhisperLabelMode
{
    Initials,
    FirstName,
    FullName,
    /// <summary>Your nickname for them; first name if you haven't set one.</summary>
    Nickname,
}


/// <summary>One page in the Notebook.</summary>
public sealed class Note
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "New note";
    /// <summary>Optional heading it's filed under (a partner's name, "Triggers"…).</summary>
    public string Group { get; set; } = "";
    public string Text { get; set; } = "";
    public bool Pinned { get; set; }
}

public enum FadeMode
{
    Off,
    /// <summary>Backgrounds fade; text stays readable (like the game).</summary>
    Backgrounds,
    /// <summary>The whole window fades.</summary>
    Everything,
}

public enum NameFormat
{
    Full,
    /// <summary>Wyse K.</summary>
    SurnameShort,
    /// <summary>W. Ker'rac</summary>
    ForenameShort,
    /// <summary>W. K.</summary>
    Initials,
}

/// <summary>A feed: everything of the chosen kinds, in one view.</summary>
public sealed class FeedConfig
{
    public int Id { get; set; }
    public string Name { get; set; } = "Feed";
    public System.Numerics.Vector4 Color { get; set; } = new(0.55f, 0.75f, 1f, 1f);
    /// <summary>ChatKinds keys shown in this feed.</summary>
    public HashSet<string> Shown { get; set; } = new();
    /// <summary>Show lines of types XIVChatHub doesn't have a name for.</summary>
    public bool ShowOther { get; set; }

    public bool Shows(ChatEntry e)
    {
        var kind = ChatKinds.ForType((int)e.Type);
        return kind != null ? Shown.Contains(kind.Key) : ShowOther;
    }
}

/// <summary>A message kept at hand in one chat.</summary>
public sealed class PinnedMessage
{
    public string View { get; set; } = "";
    public DateTime Time { get; set; }
    public string Sender { get; set; } = "";
    public string Text { get; set; } = "";
}

/// <summary>An unfinished message kept for later.</summary>
public sealed class SavedDraft
{
    public string View { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime Saved { get; set; } = DateTime.Now;
}
