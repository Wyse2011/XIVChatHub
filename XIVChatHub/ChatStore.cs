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
    /// <summary>For tells: true if you sent it.</summary>
    public bool Outgoing { get; init; }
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
public readonly record struct ViewKey(ChannelId? Channel, string? Whisper)
{
    public static ViewKey Of(ChannelId c) => new(c, null);
    public static ViewKey OfWhisper(string key) => new(null, key);
    public bool IsWhisper => Whisper != null;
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
    private readonly Dictionary<string, WhisperThread> whispers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whisper threads in rail order (newest conversation at the bottom of the stack).</summary>
    public List<WhisperThread> WhisperOrder { get; } = new();

    public ViewKey Selected { get; set; } = ViewKey.Of(ChannelId.General);

    /// <summary>Raised (under lock) when a new incoming tell arrives for a thread that isn't open.</summary>
    public event Action<WhisperThread>? WhisperAlert;

    public ChatStore(Configuration config)
    {
        this.config = config;
        foreach (var c in Channels.All)
        {
            channels[c.Id] = new List<ChatEntry>();
            unread[c.Id] = 0;
        }

        foreach (var key in config.PinnedWhispers)
            GetOrCreateThread(key);
    }

    public IReadOnlyList<ChatEntry> Messages(ChannelId id) => channels[id];
    public int Unread(ChannelId id) => unread[id];
    public WhisperThread? Thread(string key) => whispers.GetValueOrDefault(key);

    /// <summary>True if any message has arrived in this channel this session (used to hide empty linkshells).</summary>
    public bool HasActivity(ChannelId id) => channels[id].Count > 0;

    /// <param name="fromHistory">
    /// True for lines read from the game's existing log on load: they fill channels and whisper
    /// tabs but don't count as unread or trigger whisper alerts.
    /// </param>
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
                if (!entry.Outgoing && !viewing && !fromHistory)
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
                if (Selected.Channel != channel.Value && channel.Value != ChannelId.System && !fromHistory)
                    unread[channel.Value]++;
            }

            var isPlayerChat = channel.HasValue && channel.Value != ChannelId.System;
            var showInGeneral = isPlayerChat || whisperKey != null || Channels.IsEmote(entry.Type) ||
                                config.ShowSystemInGeneral;
            if (showInGeneral)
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
                unread[view.Channel.Value] = 0;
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
    public void ClearAll()
    {
        lock (Lock)
        {
            foreach (var id in channels.Keys)
            {
                channels[id].Clear();
                unread[id] = 0;
            }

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
