using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace XIVChatHub;

/// <summary>
/// Plays alert sounds: the game's own &lt;se.1&gt;–&lt;se.16&gt; chat sounds, or a .wav/.mp3 file through
/// Windows' built-in MCI player (winmm.dll; nothing extra to install, also works under Wine).
/// Everything runs on the game's framework thread.
/// </summary>
public static class AlertSound
{
    private const string Alias = "xivchathub_alert";
    private static long lastPlayTick;

    /// <summary>Plays a rule's sound. Throttled so a burst of matching lines doesn't stack up sounds.</summary>
    public static void Play(AlertRule rule, bool force = false)
    {
        var now = Environment.TickCount64;
        if (!force && now - lastPlayTick < 400)
            return;
        lastPlayTick = now;

        switch (rule.Sound)
        {
            case AlertSoundKind.Game:
                PlayGame(rule.GameSound);
                break;
            case AlertSoundKind.File:
                PlayFile(rule.SoundFile, rule.Volume);
                break;
        }
    }

    public static void PlayGame(int effect)
    {
        var se = (uint)Math.Clamp(effect, 1, 16);
        Plugin.Framework.RunOnFrameworkThread(() => UIGlobals.PlayChatSoundEffect(se));
    }

    public static void PlayFile(string path, int volume)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        if (!File.Exists(path))
        {
            Plugin.Log.Warning($"Alert sound file not found: {path}");
            return;
        }

        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            try
            {
                Mci($"close {Alias}");
                // "mpegvideo" handles both mp3 and wav and supports volume.
                var err = Mci($"open \"{path}\" type mpegvideo alias {Alias}");
                if (err != 0)
                {
                    Plugin.Log.Warning($"Couldn't open alert sound {path} (MCI error {err})");
                    return;
                }
                Mci($"setaudio {Alias} volume to {Math.Clamp(volume, 0, 100) * 10}");
                Mci($"play {Alias} from 0");
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Couldn't play alert sound");
            }
        });
    }

    /// <summary>Releases the MCI device (call on unload).</summary>
    public static void Stop()
    {
        try
        {
            Mci($"close {Alias}");
        }
        catch
        {
            // winmm not available — nothing to close.
        }
    }

    private static int Mci(string command) => mciSendString(command, null, 0, IntPtr.Zero);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "mciSendStringW")]
    private static extern int mciSendString(string command, StringBuilder? returnValue, int returnLength, IntPtr hwndCallback);
}
