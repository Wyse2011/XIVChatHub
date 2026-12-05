using Dalamud.Configuration;
using Newtonsoft.Json;

namespace XIVChatHub;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Hide the game's own chat log while XIVChatHub is open.</summary>
    public bool HideVanillaChat { get; set; } = false;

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

    /// <summary>Group consecutive messages from the same sender under one header, like Discord.</summary>
    public bool GroupMessages { get; set; } = true;

    public int MaxMessagesPerChannel { get; set; } = 1000;

    /// <summary>Show system/battle/etc. messages in the General feed.</summary>
    public bool ShowSystemInGeneral { get; set; } = true;

    /// <summary>Channels the user has hidden from the rail (by ChannelId name).</summary>
    public HashSet<string> HiddenChannels { get; set; } = new();

    /// <summary>Whisper partners pinned to the rail, kept across sessions ("Name@World").</summary>
    public List<string> PinnedWhispers { get; set; } = new();

    // ------------------------------------------------------------------ appearance

    /// <summary>All the colours. Edit in Settings → Appearance.</summary>
    public Theme Theme { get; set; } = Theme.DiscordDark();

    /// <summary>Message text size in pixels. 0 = Dalamud's default size.</summary>
    public float TextSizePx { get; set; } = 0f;

    // ------------------------------------------------------------------ people

    /// <summary>Custom colours for specific people, used in every channel.</summary>
    public List<PlayerColor> PlayerColors { get; set; } = new();

    // ------------------------------------------------------------------ spelling

    public bool SpellCheckEnabled { get; set; } = true;

    /// <summary>Your own dictionary ("Add to dictionary" in the right-click menu).</summary>
    public SortedSet<string> UserDictionary { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ helpers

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
