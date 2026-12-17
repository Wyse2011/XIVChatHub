using Dalamud.Game.Text;

namespace XIVChatHub;

public sealed class ChatEntry
{
    public required DateTime Time { get; init; }
    public required XivChatType Type { get; init; }
    /// <summary>Display name of the sender (empty for system lines).</summary>
    public required string Sender { get; init; }
    /// <summary>Sender's home world, when the game tells us (lets you click a name to whisper).</summary>
    public string SenderWorld { get; init; } = "";
    public required string Text { get; init; }
    /// <summary>For outgoing tells: who it went to.</summary>
    public string Target { get; init; } = "";
    public string TargetWorld { get; init; } = "";
    /// <summary>How many more times the same person said exactly this (shown as ×N).</summary>
    public int Repeats { get; set; }
    public DateTime LastRepeat { get; set; }
    /// <summary>The words as the game sent them (to spot repeats).</summary>
    public string RawText { get; init; } = "";

    /// <summary>Game marks shown before the sender's name (party slot number etc.).</summary>
    public string SenderPrefix { get; init; } = "";
    /// <summary>Battle lines: who did it, and who it happened to.</summary>
    public XivChatRelationKind SourceKind { get; init; }
    public XivChatRelationKind TargetKind { get; init; }

    /// <summary>The other person in a tell (them, whichever direction it went).</summary>
    public (string Name, string World) TellPartner => Outgoing ? (Target, TargetWorld) : (Sender, SenderWorld);
    /// <summary>Alert matches for this line (recomputed when alert rules change).</summary>
    public AlertResult Alert { get; set; } = AlertResult.None;
    public int AlertVersion { get; set; } = -1;

    /// <summary>You wrote this line (any channel). Your own lines never count as unread.</summary>
    public bool FromSelf { get; init; }
    /// <summary>For tells: true if you sent it.</summary>
    public bool Outgoing { get; init; }

    /// <summary>Game links in the text (items, players, map flags, plugin links…), by character position.</summary>
    public IReadOnlyList<GameLink> Items { get; init; } = [];
}

public enum GameLinkKind { Item, Player, Map, PartyFinder, Plugin, Quest, Status, Color, Icon }

/// <summary>A clickable link inside a chat line, kept from the game's message.</summary>
public sealed class GameLink
{
    public int Start { get; init; }
    public int Length { get; init; }
    public GameLinkKind Kind { get; init; }

    /// <summary>Item id (base), quest id, status id or Party Finder listing id.</summary>
    public uint Id { get; init; }
    /// <summary>Item id as the game sent it (with HQ / collectable offsets).</summary>
    public uint RawId { get; init; }
    public bool Hq { get; init; }

    /// <summary>Player name and home world.</summary>
    public string? Name { get; init; }
    public string? World { get; init; }

    /// <summary>The map flag, for map links.</summary>
    public Dalamud.Game.Text.SeStringHandling.Payloads.MapLinkPayload? Map { get; init; }

    /// <summary>Plugin links: who handles it, and the message it came in.</summary>
    public string? Plugin { get; init; }
    public uint CommandId { get; init; }
    public Dalamud.Game.Text.SeStringHandling.SeString? Message { get; init; }

    /// <summary>For <see cref="GameLinkKind.Color"/>: the game's colour for these words (not a link).</summary>
    public System.Numerics.Vector4 Color { get; init; }

    /// <summary>For <see cref="GameLinkKind.Icon"/>: which game icon (role, gil, cross-world…).</summary>
    public uint IconId { get; init; }
}

public sealed class WhisperThread
{
    public required string Key { get; init; }      // "Name@World" — what /tell needs
    public required string Name { get; init; }
    public required string World { get; init; }
    public List<ChatEntry> Messages { get; } = new();
    public int Unread { get; set; }
    /// <summary>Environment.TickCount64 when the last unseen tell arrived (drives the shake).</summary>
    public long AlertTick { get; set; }
    public DateTime LastActivity { get; set; } = DateTime.Now;

    public string Initials
    {
        get
        {
            var parts = Name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length switch
            {
                0 => "?",
                1 => parts[0][..1].ToUpperInvariant(),
                _ => (parts[0][..1] + parts[^1][..1]).ToUpperInvariant(),
            };
        }
    }
}

/// <summary>What the user is looking at: a channel, or a whisper thread.</summary>
public readonly record struct ViewKey(ChannelId? Channel, string? Whisper, int? Pad = null, int? Feed = null)
{
    public static ViewKey Of(ChannelId c) => new(c, null);
    /// <summary>A feed: like ALL (sends to your game channel) but with its own filters.</summary>
    public static ViewKey OfFeed(int id) => new(ChannelId.General, null, null, id);
    public static ViewKey OfWhisper(string key) => new(null, key);
    public static ViewKey OfPad(int id) => new(null, null, id);
    public bool IsWhisper => Whisper != null;
    public bool IsPad => Pad != null;
}

/// <summary>
/// Holds every message XIVChatHub has seen this session. Chat events arrive on the game thread and
/// drawing happens on the render thread, so everything goes through <see cref="Lock"/>.
/// </summary>
public sealed class ChatStore
{
    public readonly object Lock = new(); // Monitor-based, re-entrant (the UI nests calls)

    private readonly Configuration config;
    private readonly Dictionary<ChannelId, List<ChatEntry>> channels = new();
    private readonly Dictionary<ChannelId, int> unread = new();
    private readonly Dictionary<ChannelId, int> mentions = new();
    private readonly Dictionary<string, WhisperThread> whispers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whisper threads in rail order (newest conversation at the bottom of the stack).</summary>
    public List<WhisperThread> WhisperOrder { get; } = new();

    public ViewKey Selected { get; set; } = ViewKey.Of(ChannelId.General);

    /// <summary>Every line a player said (any channel, tells, emotes), for pads. Newest last.</summary>
    public List<ChatEntry> PlayerLines { get; } = new();

    /// <summary>The most recent line seen of each LogKind (real examples for the filter settings).</summary>
    public Dictionary<int, ChatEntry> LastSeen { get; } = new();

    /// <summary>Raised (under lock) when a new incoming tell arrives for a thread that isn't open.</summary>
    public event Action<WhisperThread>? WhisperAlert;

    public ChatStore(Configuration config)
    {
        this.config = config;
        foreach (var c in Channels.All)
        {
            channels[c.Id] = new List<ChatEntry>();
            unread[c.Id] = 0;
            mentions[c.Id] = 0;
        }

        foreach (var key in config.PinnedWhispers)
            GetOrCreateThread(key);
    }

    public IReadOnlyList<ChatEntry> Messages(ChannelId id) => channels[id];
    public int Unread(ChannelId id) => unread[id];
    /// <summary>Unseen alert matches in a channel (shown even if the channel is muted).</summary>
    public int Mentions(ChannelId id) => mentions[id];
    public WhisperThread? Thread(string key) => whispers.GetValueOrDefault(key);

    /// <summary>True if any message has arrived in this channel this session (used to hide empty linkshells).</summary>
    public bool HasActivity(ChannelId id) => channels[id].Count > 0;

    /// <param name="fromHistory">
    /// True for lines read from the game's existing log on load: they fill channels and whisper
    /// tabs but don't count as unread or trigger whisper alerts.
    /// </param>
    /// <summary>Every line (any type), for feeds.</summary>
    public List<ChatEntry> Everything { get; } = new();

    /// <summary>When the last (non-battle) line arrived, for fading the window when idle.</summary>
    public long LastAddTick { get; private set; }

    public void Add(ChatEntry entry, string? whisperKey, bool fromHistory = false)
    {
        lock (Lock)
        {
            var max = Math.Max(50, config.MaxMessagesPerChannel);

            // Whispers get their own thread on the rail.
            if (whisperKey != null)
            {
                var thread = GetOrCreateThread(whisperKey);
                Append(thread.Messages, entry, max);
                thread.LastActivity = entry.Time;

                var viewing = Selected.Whisper != null &&
                              string.Equals(Selected.Whisper, thread.Key, StringComparison.OrdinalIgnoreCase);
                if (entry.Outgoing)
                    thread.Unread = 0; // replying means you've read it
                else if (!entry.FromSelf && !viewing && !fromHistory && !config.IsWhisperMuted(thread.Key))
                {
                    thread.Unread++;
                    thread.AlertTick = Environment.TickCount64;
                    WhisperAlert?.Invoke(thread);
                }
            }

            var channel = Channels.ForType(entry.Type);
            if (channel.HasValue)
            {
                Append(channels[channel.Value], entry, max);
                var seeingIt = Selected.Channel == channel.Value ||
                               (Selected.Channel == ChannelId.General && config.ShowInAll((int)entry.Type, entry.Text));
                if (entry.Alert.Rule is { CountAsMention: true } && !entry.FromSelf && !fromHistory && !seeingIt)
                    mentions[channel.Value]++;

                if (entry.FromSelf)
                    unread[channel.Value] = 0; // you just talked there, so you've seen it
                else if (Selected.Channel != channel.Value && channel.Value is not ChannelId.System and not ChannelId.Battle && !fromHistory &&
                         !config.IsMuted(channel.Value))
                    unread[channel.Value]++;
            }

            LastSeen[(int)entry.Type] = entry;
            if (channel != ChannelId.Battle && !fromHistory)
                LastAddTick = Environment.TickCount64;

            // Feeds pick from everything.
            Append(Everything, entry, max * 4);

            // Pads look through everything players said (including your own lines).
            if (!string.IsNullOrEmpty(entry.Sender))
                Append(PlayerLines, entry, max * 5);

            // Lines hidden from ALL aren't stored there, so battle spam can't push chat out.
            // (Hiding a type later also hides it on screen straight away; see ChatWindow.)
            if (config.ShowInAll((int)entry.Type, entry.Text))
                Append(channels[ChannelId.General], entry, max * 2);
        }
    }

    public WhisperThread GetOrCreateThread(string key)
    {
        lock (Lock)
        {
            if (whispers.TryGetValue(key, out var t))
                return t;

            var at = key.IndexOf('@');
            t = new WhisperThread
            {
                Key = key,
                Name = at >= 0 ? key[..at] : key,
                World = at >= 0 ? key[(at + 1)..] : "",
            };
            whispers[key] = t;
            WhisperOrder.Add(t);
            return t;
        }
    }

    /// <summary>Moves a whisper button to a new position in the stack.</summary>
    public void MoveThread(string key, int newIndex)
    {
        lock (Lock)
        {
            if (!whispers.TryGetValue(key, out var t))
                return;
            var old = WhisperOrder.IndexOf(t);
            if (old < 0)
                return;
            WhisperOrder.RemoveAt(old);
            WhisperOrder.Insert(Math.Clamp(newIndex, 0, WhisperOrder.Count), t);
            SyncPinnedOrder();
        }
    }

    /// <summary>Saves pinned conversations in their on-screen order, so it survives restarts.</summary>
    private void SyncPinnedOrder()
    {
        var pinned = new HashSet<string>(config.PinnedWhispers, StringComparer.OrdinalIgnoreCase);
        var ordered = WhisperOrder.Where(t => pinned.Contains(t.Key)).Select(t => t.Key).ToList();
        if (!ordered.SequenceEqual(config.PinnedWhispers, StringComparer.OrdinalIgnoreCase))
        {
            config.PinnedWhispers = ordered;
            config.Save();
        }
    }

    public void CloseThread(string key)
    {
        lock (Lock)
        {
            if (!whispers.Remove(key, out var t))
                return;
            WhisperOrder.Remove(t);
            config.PinnedWhispers.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            config.Save();
            if (Selected.Whisper != null && string.Equals(Selected.Whisper, key, StringComparison.OrdinalIgnoreCase))
                Selected = ViewKey.Of(ChannelId.General);
        }
    }

    /// <summary>Selects a view and clears its unread state.</summary>
    public void Select(ViewKey view)
    {
        lock (Lock)
        {
            Selected = view;
            MarkRead(view);
        }
    }

    public void MarkRead(ViewKey view)
    {
        lock (Lock)
        {
            if (view.Channel.HasValue)
            {
                unread[view.Channel.Value] = 0;
                mentions[view.Channel.Value] = 0;
            }
            else if (view.Whisper != null && whispers.TryGetValue(view.Whisper, out var t))
                t.Unread = 0;
        }
    }

    public int TotalUnreadWhispers()
    {
        lock (Lock)
            return WhisperOrder.Sum(t => t.Unread);
    }

    /// <summary>Empties every channel and drops unpinned whisper tabs.</summary>
    /// <summary>The same words from the same person, recently, in the same kind of chat.</summary>
    public ChatEntry? FindRepeat(Dalamud.Game.Text.XivChatType type, string sender, string text, TimeSpan within)
    {
        lock (Lock)
        {
            var cutoff = DateTime.Now - within;
            for (var i = Everything.Count - 1; i >= 0 && i >= Everything.Count - 300; i--)
            {
                var e = Everything[i];
                if (e.Time < cutoff && e.LastRepeat < cutoff) break;
                if (e.Type == type && e.Sender == sender && e.RawText == text)
                    return e;
            }
            return null;
        }
    }

    /// <summary>After restoring saved chat: put every list back in time order.</summary>
    public void SortByTime()
    {
        lock (Lock)
        {
            static void Sort(List<ChatEntry> l)
            {
                var sorted = l.OrderBy(e => e.Time).ToList();
                l.Clear();
                l.AddRange(sorted);
            }
            foreach (var l in channels.Values) Sort(l);
            foreach (var t in WhisperOrder) Sort(t.Messages);
            Sort(PlayerLines);
            Sort(Everything);
        }
    }

    /// <summary>/cl: empties every channel, whisper and pad, but keeps all the buttons.</summary>
    public void ClearMessages()
    {
        lock (Lock)
        {
            foreach (var id in channels.Keys)
            {
                channels[id].Clear();
                unread[id] = 0;
                mentions[id] = 0;
            }
            PlayerLines.Clear();
            Everything.Clear();
            foreach (var t in WhisperOrder)
            {
                t.Messages.Clear();
                t.Unread = 0;
            }
        }
    }

    public void ClearAll()
    {
        lock (Lock)
        {
            foreach (var id in channels.Keys)
            {
                channels[id].Clear();
                unread[id] = 0;
                mentions[id] = 0;
            }
            PlayerLines.Clear();

            foreach (var t in WhisperOrder.ToArray())
            {
                var pinned = config.PinnedWhispers.Any(k => string.Equals(k, t.Key, StringComparison.OrdinalIgnoreCase));
                if (pinned)
                {
                    t.Messages.Clear();
                    t.Unread = 0;
                }
                else
                {
                    whispers.Remove(t.Key);
                    WhisperOrder.Remove(t);
                }
            }

            if (Selected.Whisper != null && !whispers.ContainsKey(Selected.Whisper))
                Selected = ViewKey.Of(ChannelId.General);
        }
    }

    public void ClearChannel(ChannelId id)
    {
        lock (Lock)
        {
            channels[id].Clear();
            unread[id] = 0;
        }
    }

    private static void Append(List<ChatEntry> list, ChatEntry e, int max)
    {
        list.Add(e);
        if (list.Count > max)
            list.RemoveRange(0, list.Count - max);
    }
}
