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

    /// <summary>Size Dalamud uses by default (what 0 in the config means).</summary>
    public static float DefaultSize => Plugin.PluginInterface.UiBuilder.FontDefaultSizePx;

    public static float Resolve(float configured) =>
        configured <= 0 ? DefaultSize : Math.Clamp(configured, MinSize, MaxSize);

    /// <summary>Makes sure the font matches the configured size. Cheap when nothing changed.</summary>
    public void Ensure(float configuredSize)
    {
        var size = Resolve(configuredSize);
        if (Math.Abs(size - builtSize) < 0.01f && handle != null)
            return;

        handle?.Dispose();
        builtSize = size;
        handle = Plugin.PluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(e =>
            e.OnPreBuild(tk =>
            {
                var font = tk.AddDalamudDefaultFont(size);
                // Game icons (cross-world mark, auto-translate arrows, etc.) used in chat text.
                tk.AddGameSymbol(new SafeFontConfig { SizePx = size, MergeFont = font });
            }));
    }

    /// <summary>Pushes the chat font. Returns null (use the normal font) until it's finished building.</summary>
    public IDisposable? Push() => handle is { Available: true } ? handle.Push() : null;

    public void Dispose()
    {
        handle?.Dispose();
        handle = null;
    }
}
