using Dalamud.Interface.ManagedFontAtlas;

namespace XIVChatHub;

/// <summary>
/// The font used for chat text, built at the size chosen in settings so it stays sharp (no
/// blurry scaling). Rebuilt whenever the size changes.
/// </summary>
public sealed class TextFont : IDisposable
{
    public const float MinSize = 10f;
    public const float MaxSize = 40f;

    private IFontHandle? handle;
    private float builtSize = -1f;
    private ChatFontChoice builtChoice;

    /// <summary>Size Dalamud uses by default (what 0 in the config means).</summary>
    public static float DefaultSize => Plugin.PluginInterface.UiBuilder.FontDefaultSizePx;

    public static float Resolve(float configured) =>
        configured <= 0 ? DefaultSize : Math.Clamp(configured, MinSize, MaxSize);

    /// <summary>Makes sure the font matches the configured size. Cheap when nothing changed.</summary>
    public void Ensure(float configuredSize, ChatFontChoice choice = ChatFontChoice.Default)
    {
        var size = Resolve(configuredSize);
        if (Math.Abs(size - builtSize) < 0.01f && choice == builtChoice && handle != null)
            return;

        handle?.Dispose();
        builtSize = size;
        builtChoice = choice;
        var file = choice switch
        {
            ChatFontChoice.AtkinsonHyperlegible => "AtkinsonHyperlegible-Regular.ttf",
            ChatFontChoice.OpenDyslexic => "OpenDyslexic-Regular.ttf",
            _ => null,
        };
        var bytes = file != null ? LoadResource(file) : null;
        handle = Plugin.PluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(e =>
            e.OnPreBuild(tk =>
            {
                var font = bytes != null
                    ? tk.AddFontFromMemory(bytes, new SafeFontConfig { SizePx = size }, file!)
                    : tk.AddDalamudDefaultFont(size);
                // Game icons (cross-world mark, auto-translate arrows, etc.) used in chat text.
                tk.AddGameSymbol(new SafeFontConfig { SizePx = size, MergeFont = font });
            }));
    }

    private static byte[]? LoadResource(string name)
    {
        try
        {
            var asm = typeof(TextFont).Assembly;
            var res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(name, StringComparison.OrdinalIgnoreCase));
            if (res == null) return null;
            using var s = asm.GetManifestResourceStream(res)!;
            using var ms = new System.IO.MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Pushes the chat font. Returns null (use the normal font) until it's finished building.</summary>
    public IDisposable? Push() => handle is { Available: true } ? handle.Push() : null;

    public void Dispose()
    {
        handle?.Dispose();
        handle = null;
    }
}

/// <summary>
/// The bold header font: the game's own UI font (Axis) in bold, a bit larger than chat text, so
/// it's obvious which channel you're in. Rebuilt when the size changes.
/// </summary>
public sealed class HeaderFont : IDisposable
{
    private IFontHandle? handle;
    private float builtSize = -1f;

    /// <summary>0 = automatic (about a third bigger than the chat text).</summary>
    public static float Resolve(float configured, float chatSize) =>
        configured <= 0 ? MathF.Round(Math.Clamp(chatSize * 1.35f, 16f, 48f)) : Math.Clamp(configured, 12f, 48f);

    public void Ensure(float size)
    {
        if (Math.Abs(size - builtSize) < 0.01f && handle != null)
            return;
        handle?.Dispose();
        builtSize = size;
        handle = Plugin.PluginInterface.UiBuilder.FontAtlas.NewGameFontHandle(
            new Dalamud.Interface.GameFonts.GameFontStyle(Dalamud.Interface.GameFonts.GameFontFamily.Axis, size) { Bold = true });
    }

    public IDisposable? Push() => handle is { Available: true } ? handle.Push() : null;

    public void Dispose()
    {
        handle?.Dispose();
        handle = null;
    }
}

/// <summary>Which font chat text uses.</summary>
public enum ChatFontChoice
{
    /// <summary>Dalamud's normal font.</summary>
    Default,
    /// <summary>Atkinson Hyperlegible: made for easy reading (letters that are hard to mix up).</summary>
    AtkinsonHyperlegible,
    /// <summary>OpenDyslexic: weighted letters some people with dyslexia find easier.</summary>
    OpenDyslexic,
}
