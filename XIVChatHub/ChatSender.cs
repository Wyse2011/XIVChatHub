using System.Text;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace XIVChatHub;

/// <summary>
/// Sends text through the game's own chat box handler, exactly as if it had been typed into the
/// vanilla input — so "/p hi" goes to party, "/tell Name@World hi" whispers, "/gs change 1" runs.
/// </summary>
public static unsafe class ChatSender
{
    public const int MaxBytes = 500;

    /// <summary>Returns null on success, or a reason the message couldn't be sent.</summary>
    public static string? Validate(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "Message is empty.";
        if (text.Contains('\n') || text.Contains('\r'))
            return "Messages can't contain line breaks.";
        if (Encoding.UTF8.GetByteCount(text) > MaxBytes)
            return $"Message is too long (max {MaxBytes} bytes).";
        return null;
    }

    /// <summary>Must be called on the framework thread.</summary>
    public static void Send(string text)
    {
        if (Validate(text) is { } error)
        {
            Plugin.ChatGui.PrintError($"[XIVChatHub] {error}");
            return;
        }

        var uiModule = UIModule.Instance();
        if (uiModule == null)
            return;

        var str = Utf8String.FromString(text);
        try
        {
            // Strip anything the game wouldn't allow a player to type (raw payload bytes etc.).
            // If sanitising changed the text, refuse rather than send something different.
            var original = str->ToString();
            str->SanitizeString((AllowedEntities)0x27F, null);
            if (str->ToString() != original)
            {
                Plugin.ChatGui.PrintError("[XIVChatHub] Message contained characters the game doesn't allow.");
                return;
            }

            uiModule->ProcessChatBoxEntry(str);
        }
        finally
        {
            str->Dtor(true);
        }
    }
}
