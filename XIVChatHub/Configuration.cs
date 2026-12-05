using Dalamud.Configuration;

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

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
