using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace XIVChatHub;

public sealed class SettingsWindow : Window
{
    private readonly Plugin plugin;

    public SettingsWindow(Plugin plugin) : base("XIVChatHub Settings###XIVChatHubSettings")
    {
        this.plugin = plugin;
        Size = new Vector2(420, 480);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var c = plugin.Config;
        var changed = false;

        ImGui.TextDisabled("Window");
        changed |= Checkbox("Open XIVChatHub when the plugin loads", c.OpenOnLoad, v => c.OpenOnLoad = v);
        changed |= Checkbox("Hide the game's chat log while XIVChatHub is open", c.HideVanillaChat, v => c.HideVanillaChat = v);
        if (c.HideVanillaChat)
            ImGui.TextWrapped("Tip: the game still owns the Enter key, so click XIVChatHub's message box to type.");


        ImGui.Spacing();
        ImGui.TextDisabled("History");
        changed |= Checkbox("Load the game's existing chat log when XIVChatHub starts", c.LoadGameHistory, v => c.LoadGameHistory = v);
        if (ImGui.Button("Reload history from the game now"))
            plugin.ReloadGameHistory();
        ImGui.SameLine();
        ImGui.TextDisabled("(replaces what's shown)");

        ImGui.Spacing();
        ImGui.TextDisabled("Whispers");
        changed |= Checkbox("Open XIVChatHub when someone whispers you", c.OpenOnWhisper, v => c.OpenOnWhisper = v);
        changed |= Checkbox("Shake the whisper icon on a new message", c.ShakeOnWhisper, v => c.ShakeOnWhisper = v);
        changed |= Checkbox("Play a sound on a new whisper", c.SoundOnWhisper, v => c.SoundOnWhisper = v);
        if (c.SoundOnWhisper)
        {
            var se = c.WhisperSoundEffect;
            ImGui.SetNextItemWidth(160);
            if (ImGui.SliderInt("Sound (<se.#>)", ref se, 1, 16))
            {
                c.WhisperSoundEffect = se;
                changed = true;
            }
        }

        ImGui.Spacing();
        ImGui.TextDisabled("Messages");
        changed |= Checkbox("Show timestamps", c.ShowTimestamps, v => c.ShowTimestamps = v);
        changed |= Checkbox("24-hour clock", c.Use24HourClock, v => c.Use24HourClock = v);
        changed |= Checkbox("Group messages from the same person", c.GroupMessages, v => c.GroupMessages = v);
        changed |= Checkbox("Show system messages in General", c.ShowSystemInGeneral, v => c.ShowSystemInGeneral = v);
        var max = c.MaxMessagesPerChannel;
        ImGui.SetNextItemWidth(160);
        if (ImGui.InputInt("Messages kept per channel", ref max, 100))
        {
            c.MaxMessagesPerChannel = Math.Clamp(max, 50, 10000);
            changed = true;
        }

        ImGui.Spacing();
        ImGui.TextDisabled("Channel rail");
        changed |= Checkbox("Show channels nobody has talked in yet", c.ShowEmptyChannels, v => c.ShowEmptyChannels = v);
        if (c.HiddenChannels.Count > 0)
        {
            ImGui.TextUnformatted("Hidden channels (click to show again):");
            foreach (var id in c.HiddenChannels.ToArray())
            {
                if (ImGui.SmallButton($"Show {id}"))
                {
                    c.HiddenChannels.Remove(id);
                    changed = true;
                }
            }
        }

        if (changed)
            c.Save();
    }

    private static bool Checkbox(string label, bool value, Action<bool> set)
    {
        var v = value;
        if (!ImGui.Checkbox(label, ref v))
            return false;
        set(v);
        return true;
    }
}
