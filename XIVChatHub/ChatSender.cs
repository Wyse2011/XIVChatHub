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
        // Auto-translate phrases become "<at:group,key>" placeholders first, so the rest is plain
        // text that can be checked the normal way.
        text = AutoTranslate.ToPlaceholders(text);

        if (Validate(text) is { } error)
        {
            Plugin.ChatGui.PrintError($"[XIVChatHub] {error}");
            return;
        }

        var uiModule = UIModule.Instance();
        if (uiModule == null)
            return;

        // Strip anything the game wouldn't allow a player to type (raw payload bytes etc.).
        // If sanitising changed the text, refuse rather than send something different.
        var check = Utf8String.FromString(text);
        try
        {
            var original = check->ToString();
            check->SanitizeString((AllowedEntities)0x27F, null);
            if (check->ToString() != original)
            {
                Plugin.ChatGui.PrintError("[XIVChatHub] Message contained characters the game doesn't allow.");
                return;
            }
        }
        finally
        {
            check->Dtor(true);
        }

        // Now swap the placeholders for the game's real auto-translate payloads and send.
        var bytes = AutoTranslate.ReplacePlaceholders(Encoding.UTF8.GetBytes(text));
        bytes = [.. bytes, 0]; // null-terminated, as the game expects
        var str = Utf8String.FromSequence(bytes);
        try
        {
            uiModule->ProcessChatBoxEntry(str);
        }
        finally
        {
            str->Dtor(true);
        }
    }
}
