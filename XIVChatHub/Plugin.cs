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

    private readonly HashSet<string> namesTaughtToSpellChecker = new(StringComparer.OrdinalIgnoreCase);
    public WindowSystem WindowSystem { get; } = new("XIVChatHub");
    public ChatWindow ChatWindow { get; }
    public SettingsWindow SettingsWindow { get; }

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Store = new ChatStore(Config);
        Store.WhisperAlert += OnWhisperAlert;

        // Dictionaries load in the background; spell check switches on when they're ready.
        Task.Run(LoadSpellChecker);

        ChatWindow = new ChatWindow(this);
        SettingsWindow = new SettingsWindow(this);
        WindowSystem.AddWindow(ChatWindow);
        WindowSystem.AddWindow(SettingsWindow);

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Toggle the XIVChatHub window. \"/xivchathub config\" opens settings. \"/xivchathub tell Name@World\" opens a whisper tab. \"/xivchathub reload\" re-reads the game's chat history.",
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
            if (Config.LoadGameHistory)
                LoadGameHistory();
            ChatGui.ChatMessage += OnChatMessage;
        });
        Framework.Update += OnFrameworkUpdate;

        ChatWindow.IsOpen = Config.OpenOnLoad;
    }

    public void Dispose()
    {
        Framework.Update -= OnFrameworkUpdate;
        ChatGui.ChatMessage -= OnChatMessage;

        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= ChatWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= SettingsWindow.Toggle;

        ChatFont.Dispose();
        CommandManager.RemoveHandler(Command);
        CommandManager.RemoveHandler(ShortCommand);
        WindowSystem.RemoveAllWindows();

        // Hand the chat log back to the game. Must happen on the game thread.
        Framework.RunOnFrameworkThread(RestoreVanillaChat).Wait();
    }

    private void OnCommand(string command, string args)
    {
        var a = args.Trim();
        if (a.Equals("config", StringComparison.OrdinalIgnoreCase) || a.Equals("settings", StringComparison.OrdinalIgnoreCase))
        {
            SettingsWindow.Toggle();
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
            Ingest(message.LogKind, message.Sender, message.Message, DateTime.Now, fromHistory: false);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to process chat message");
        }
    }

    /// <summary>Turns one game chat line into a ChatHub entry (live or from the game's history).</summary>
    private void Ingest(XivChatType type, SeString senderSe, SeString messageSe, DateTime time, bool fromHistory)
    {
        var player = senderSe.Payloads.OfType<PlayerPayload>().FirstOrDefault();
        var senderName = player?.PlayerName ?? CleanName(senderSe.TextValue);
        var senderWorld = player?.World.ValueNullable?.Name.ExtractText() ?? "";

        // People's names aren't misspellings.
        if (player != null && namesTaughtToSpellChecker.Add(senderName))
            Spelling.AddKnownWords([senderName]);

        string? whisperKey = null;
        var outgoing = type == XivChatType.TellOutgoing;
        if (Channels.IsTell(type))
        {
            // For outgoing tells the game puts the *recipient* in the sender field, which is
            // exactly what we want for grouping the conversation.
            var world = senderWorld;
            if (string.IsNullOrEmpty(world))
                world = PlayerState.HomeWorld.ValueNullable?.Name.ExtractText() ?? "";
            whisperKey = string.IsNullOrEmpty(world) ? senderName : $"{senderName}@{world}";
        }

        Store.Add(new ChatEntry
        {
            Time = time,
            Type = type,
            Sender = outgoing ? (PlayerState.CharacterName ?? "You") : senderName,
            SenderWorld = outgoing ? "" : senderWorld,
            Target = outgoing ? senderName : "",
            Text = messageSe.TextValue,
            Outgoing = outgoing,
        }, whisperKey, fromHistory);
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
    private int LoadGameHistory()
    {
        var logModule = RaptureLogModule.Instance();
        if (logModule == null)
            return 0;

        var count = (int)logModule->GetLogMessageCount();
        var loaded = 0;
        for (var i = 0; i < count; i++)
        {
            try
            {
                if (!logModule->GetLogMessageDetail(i, out var sender, out var message, out var logKind,
                        out _, out _, out var timestamp))
                    continue;

                var time = timestamp > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(timestamp).LocalDateTime
                    : DateTime.Now;

                Ingest((XivChatType)logKind, SeString.Parse(sender), SeString.Parse(message), time, fromHistory: true);
                loaded++;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, $"Skipped chat history line {i}");
            }
        }

        Log.Information($"Loaded {loaded} chat lines from the game's log");
        return loaded;
    }

    /// <summary>Clears ChatHub and re-reads the game's chat log (keeps whisper tabs that are pinned).</summary>
    public void ReloadGameHistory()
    {
        Framework.RunOnFrameworkThread(() =>
        {
            Store.ClearAll();
            var n = LoadGameHistory();
            ChatGui.Print($"[XIVChatHub] Loaded {n} lines of chat history from the game.");
        });
    }

    private void OnWhisperAlert(WhisperThread thread)
    {
        if (Config.OpenOnWhisper)
            ChatWindow.IsOpen = true;
        if (!Config.SoundOnWhisper)
            return;
        var se = Math.Clamp(Config.WhisperSoundEffect, 1, 16);
        // Same sounds as <se.1> .. <se.16> in macros.
        Framework.RunOnFrameworkThread(() => UIGlobals.PlayChatSoundEffect((uint)se));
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
    public void Send(string text) => Framework.RunOnFrameworkThread(() => ChatSender.Send(text));

    // ---------------------------------------------------------------- vanilla chat visibility

    private void OnFrameworkUpdate(IFramework framework)
    {
        var shouldHide = Config.HideVanillaChat && ChatWindow.IsOpen && ClientState.IsLoggedIn;
        if (shouldHide)
            HideVanillaChat();
        else if (hiddenByUs.Count > 0)
            RestoreVanillaChat();
    }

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
