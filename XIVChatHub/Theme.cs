using System.Numerics;

namespace XIVChatHub;

/// <summary>Every colour XIVChatHub draws with. Saved in the config; edit in Settings → Appearance.</summary>
[Serializable]
public class Theme
{
    // Window
    public Vector4 RailBackground { get; set; }
    public Vector4 MainBackground { get; set; }
    public Vector4 HeaderBackground { get; set; }
    public Vector4 InputBackground { get; set; }
    public Vector4 Divider { get; set; }

    // Text
    public Vector4 Text { get; set; }
    public Vector4 MutedText { get; set; }
    public Vector4 HeaderText { get; set; }
    public Vector4 InputText { get; set; }

    // Rail
    public Vector4 ButtonIdle { get; set; }
    public Vector4 SelectionPill { get; set; }
    public Vector4 UnreadBadge { get; set; }
    public Vector4 UnreadBadgeText { get; set; }
    public Vector4 WhisperAlertA { get; set; }
    public Vector4 WhisperAlertB { get; set; }
    public Vector4 ActionButton { get; set; }

    /// <summary>How the selected rail button is drawn.</summary>
    public ButtonStyle SelectedStyle { get; set; } = ButtonStyle.ChannelColor;
    /// <summary>Selected button fill/text (for <see cref="ButtonStyle.Custom"/>).</summary>
    public Vector4 ButtonSelected { get; set; } = new(0.35f, 0.40f, 0.95f, 1f);
    public Vector4 ButtonSelectedText { get; set; } = new(1f, 1f, 1f, 1f);
    /// <summary>Hovered button fill (Tinted and Custom styles).</summary>
    public Vector4 ButtonHover { get; set; } = new(0.25f, 0.25f, 0.30f, 1f);
    /// <summary>Idle button text: the channel's colour, or <see cref="ButtonText"/>.</summary>
    public bool ButtonTextByChannel { get; set; } = true;
    public Vector4 ButtonText { get; set; } = new(0.86f, 0.87f, 0.88f, 1f);
    /// <summary>Corner roundness of the wide rail rows (pixels).</summary>
    public float ButtonRounding { get; set; } = 8f;

    // Chat
    public Vector4 TellColor { get; set; }
    public Vector4 EmoteColor { get; set; }
    public Vector4 OtherColor { get; set; }
    public Vector4 SpellError { get; set; }

    /// <summary>Colour for auto-translate phrases in chat (the game shows them in green).</summary>
    public Vector4 AutoTranslateColor { get; set; } = new(0.55f, 0.92f, 0.55f, 1f);

    /// <summary>Colour for web links in chat.</summary>
    public Vector4 LinkColor { get; set; } = new(0.40f, 0.72f, 1f, 1f);

    /// <summary>Roleplay colours: "speech", *actions*, ((out of character)).</summary>
    public Vector4 RpQuoteColor { get; set; } = new(1f, 0.93f, 0.70f, 1f);
    public Vector4 RpActionColor { get; set; } = new(0.72f, 0.80f, 1f, 1f);
    public Vector4 RpOocColor { get; set; } = new(0.60f, 0.62f, 0.66f, 1f);

    // Text style
    /// <summary>Draw an outline around all chat text (names, messages, timestamps, the channel bar…).</summary>
    public bool OutlineText { get; set; }
    public Vector4 OutlineColor { get; set; } = new(0f, 0f, 0f, 1f);
    /// <summary>Outline thickness in pixels (0.5–3).</summary>
    public float OutlineThickness { get; set; } = 1f;
    /// <summary>Use one colour for every bit of chat text instead of channel/person colours.</summary>
    public bool UseSingleTextColor { get; set; }
    public Vector4 SingleTextColor { get; set; } = new(1f, 1f, 1f, 1f);

    /// <summary>If true, message text uses its channel's colour; otherwise it uses <see cref="Text"/>.</summary>
    public bool ColorMessageTextByChannel { get; set; }

    /// <summary>In ALL, message text is always its channel's colour (beats "one colour for all text").</summary>
    public bool AllTextByChannel { get; set; } = true;

    /// <summary>Overrides for channel colours. Missing entries fall back to the built-in colour.</summary>
    public Dictionary<ChannelId, Vector4> ChannelColors { get; set; } = new();

    public Vector4 ChannelColor(ChannelId id) =>
        ChannelColors.TryGetValue(id, out var c) ? c : Channels.Get(id).Color;

    /// <summary>Colour for a message line, honouring channel overrides.</summary>
    public Vector4 ColorFor(Dalamud.Game.Text.XivChatType type)
    {
        if (Channels.IsTell(type)) return TellColor;
        if (Channels.IsEmote(type)) return EmoteColor;
        var ch = Channels.ForType(type);
        return ch.HasValue ? ChannelColor(ch.Value) : OtherColor;
    }

    public Theme Clone()
    {
        var t = (Theme)MemberwiseClone();
        t.ChannelColors = new Dictionary<ChannelId, Vector4>(ChannelColors);
        return t;
    }

    // ------------------------------------------------------------------------- presets

    public static Vector4 Rgb(uint rgb, float a = 1f) =>
        new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, a);

    public static Theme DiscordDark() => new()
    {
        RailBackground = Rgb(0x1E1F22),
        MainBackground = Rgb(0x313338),
        HeaderBackground = Rgb(0x2B2D31),
        InputBackground = Rgb(0x383A40),
        Divider = Rgb(0x35363C),
        Text = Rgb(0xDBDEE1),
        MutedText = Rgb(0x949BA4),
        HeaderText = Rgb(0xF2F3F5),
        InputText = Rgb(0xDBDEE1),
        ButtonIdle = Rgb(0x313338),
        SelectionPill = Rgb(0xFFFFFF),
        UnreadBadge = Rgb(0xF23F43),
        UnreadBadgeText = Rgb(0xFFFFFF),
        WhisperAlertA = Rgb(0xF0B232),
        WhisperAlertB = Rgb(0xF23F43),
        ActionButton = Rgb(0x23A55A),
        TellColor = Rgb(0xFFB8DE),
        EmoteColor = Rgb(0xBAFFF0),
        OtherColor = Rgb(0xB5BAC1),
        SpellError = Rgb(0xF23F43),
    };

    public static Theme DiscordLight() => new()
    {
        RailBackground = Rgb(0xE3E5E8),
        MainBackground = Rgb(0xFFFFFF),
        HeaderBackground = Rgb(0xF2F3F5),
        InputBackground = Rgb(0xEBEDEF),
        Divider = Rgb(0xD4D7DC),
        Text = Rgb(0x313338),
        MutedText = Rgb(0x5C5E66),
        HeaderText = Rgb(0x060607),
        InputText = Rgb(0x313338),
        ButtonIdle = Rgb(0xFFFFFF),
        SelectionPill = Rgb(0x060607),
        UnreadBadge = Rgb(0xF23F43),
        UnreadBadgeText = Rgb(0xFFFFFF),
        WhisperAlertA = Rgb(0xF0B232),
        WhisperAlertB = Rgb(0xF23F43),
        ActionButton = Rgb(0x23A55A),
        TellColor = Rgb(0xC4308A),
        EmoteColor = Rgb(0x1F8A70),
        OtherColor = Rgb(0x5C5E66),
        SpellError = Rgb(0xDA373C),
        // Game default channel colours are too pale on white, so the light theme darkens them.
        ChannelColors = new()
        {
            [ChannelId.Say] = Rgb(0x313338),
            [ChannelId.Shout] = Rgb(0xC9600F),
            [ChannelId.Yell] = Rgb(0x9A8A00),
            [ChannelId.Party] = Rgb(0x0E7FA8),
            [ChannelId.Alliance] = Rgb(0xC25E00),
            [ChannelId.FreeCompany] = Rgb(0x3D7C8C),
            [ChannelId.Novice] = Rgb(0x4E8A00),
            [ChannelId.PvPTeam] = Rgb(0x3D7C8C),
            [ChannelId.System] = Rgb(0x5C5E66),
        },
    };

    public static Theme Midnight() => new()
    {
        RailBackground = Rgb(0x0B0D17),
        MainBackground = Rgb(0x12152A),
        HeaderBackground = Rgb(0x0F1224),
        InputBackground = Rgb(0x1B1F3B),
        Divider = Rgb(0x262B50),
        Text = Rgb(0xD6DAF5),
        MutedText = Rgb(0x7D84B2),
        HeaderText = Rgb(0xFFFFFF),
        InputText = Rgb(0xD6DAF5),
        ButtonIdle = Rgb(0x1B1F3B),
        SelectionPill = Rgb(0x9FA8FF),
        UnreadBadge = Rgb(0xFF4D6D),
        UnreadBadgeText = Rgb(0xFFFFFF),
        WhisperAlertA = Rgb(0xFFB347),
        WhisperAlertB = Rgb(0xFF4D6D),
        ActionButton = Rgb(0x5B6CFF),
        TellColor = Rgb(0xFF9ED2),
        EmoteColor = Rgb(0x8FF0DC),
        OtherColor = Rgb(0x9AA0C8),
        SpellError = Rgb(0xFF4D6D),
    };

    /// <summary>Semi-transparent, closer to the game's own chat window.</summary>
    public static Theme Eorzea() => new()
    {
        RailBackground = Rgb(0x000000, 0.70f),
        MainBackground = Rgb(0x000000, 0.55f),
        HeaderBackground = Rgb(0x000000, 0.65f),
        InputBackground = Rgb(0x000000, 0.70f),
        Divider = Rgb(0x5A4A2E),
        Text = Rgb(0xEEEEEE),
        MutedText = Rgb(0xA89A7C),
        HeaderText = Rgb(0xE8D7A8),
        InputText = Rgb(0xFFFFFF),
        ButtonIdle = Rgb(0x2A241A, 0.9f),
        SelectionPill = Rgb(0xE8D7A8),
        UnreadBadge = Rgb(0xD9423A),
        UnreadBadgeText = Rgb(0xFFFFFF),
        WhisperAlertA = Rgb(0xF0B232),
        WhisperAlertB = Rgb(0xD9423A),
        ActionButton = Rgb(0xC8A24A),
        TellColor = Rgb(0xFFB8DE),
        EmoteColor = Rgb(0xBAFFF0),
        OtherColor = Rgb(0xCCCCCC),
        SpellError = Rgb(0xFF5A50),
        ColorMessageTextByChannel = true,
        SelectedStyle = ButtonStyle.Tinted,
        ButtonHover = Rgb(0x3A3122, 0.95f),
    };

    /// <summary>Shared shape for the extra presets.</summary>
    private static Theme Make(uint rail, uint main, uint header, uint input, uint divider, uint text, uint muted,
                              uint headerText, uint idle, uint accent, ButtonStyle style, uint selected, uint selectedText,
                              uint hover, float alpha = 1f, bool channelText = true, uint buttonText = 0xDDDDDD) => new()
    {
        RailBackground = Rgb(rail, alpha),
        MainBackground = Rgb(main, alpha * 0.92f),
        HeaderBackground = Rgb(header, alpha),
        InputBackground = Rgb(input, alpha),
        Divider = Rgb(divider),
        Text = Rgb(text),
        MutedText = Rgb(muted),
        HeaderText = Rgb(headerText),
        InputText = Rgb(text),
        ButtonIdle = Rgb(idle, MathF.Max(alpha, 0.85f)),
        SelectionPill = Rgb(accent),
        UnreadBadge = Rgb(0xE5484D),
        UnreadBadgeText = Rgb(0xFFFFFF),
        WhisperAlertA = Rgb(0xF0B232),
        WhisperAlertB = Rgb(0xE5484D),
        ActionButton = Rgb(accent),
        TellColor = Rgb(0xFFB8DE),
        EmoteColor = Rgb(0xBAFFF0),
        OtherColor = Rgb(muted),
        SpellError = Rgb(0xFF5A50),
        SelectedStyle = style,
        ButtonSelected = Rgb(selected),
        ButtonSelectedText = Rgb(selectedText),
        ButtonHover = Rgb(hover, MathF.Max(alpha, 0.85f)),
        ButtonTextByChannel = channelText,
        ButtonText = Rgb(buttonText),
    };

    public static Theme Crystarium() => Make(0x0A1424, 0x0E1B30, 0x0C182B, 0x14243D, 0x24406A, 0xDCEBFF, 0x7FA3C8,
        0xBFE6FF, 0x13233B, 0x7FD6FF, ButtonStyle.Tinted, 0x1E4466, 0xFFFFFF, 0x1A3250, alpha: 0.88f);

    public static Theme Ishgard() => Make(0x1C222B, 0x242B36, 0x1F2630, 0x2C3542, 0x3A4656, 0xE6ECF3, 0x93A1B3,
        0xFFFFFF, 0x2A323E, 0x9EC3E6, ButtonStyle.Custom, 0x4A6385, 0xFFFFFF, 0x364253);

    public static Theme UlDah() => Make(0x1A140C, 0x221A10, 0x1D160D, 0x2A2114, 0x5A4A2E, 0xF1E6CF, 0xB39C72,
        0xF4D58A, 0x2A2116, 0xD9B25A, ButtonStyle.Custom, 0xC8A24A, 0x1A140C, 0x3A2E1C, alpha: 0.9f);

    public static Theme Gridania() => Make(0x0E1A12, 0x132219, 0x101E15, 0x1A2C20, 0x2E4A36, 0xE2F2E4, 0x8FB397,
        0xC9F0B8, 0x18281D, 0x7FD08A, ButtonStyle.Tinted, 0x24432C, 0xFFFFFF, 0x1F3526, alpha: 0.9f);

    public static Theme RoseGarden() => Make(0x1E0F18, 0x261420, 0x21111B, 0x30192A, 0x55304A, 0xF6E3EE, 0xC08AA8,
        0xFFC2E0, 0x2E1726, 0xF08CC0, ButtonStyle.Custom, 0x8A3B5E, 0xFFFFFF, 0x3E2034, alpha: 0.92f);

    public static Theme Void() => Make(0x000000, 0x000000, 0x000000, 0x0C0C0C, 0x262626, 0xEDEDED, 0x8A8A8A,
        0xFFFFFF, 0x111111, 0xBBBBBB, ButtonStyle.Tinted, 0x222222, 0xFFFFFF, 0x1A1A1A, alpha: 0.80f);

    public static Theme Mono() => Make(0x17181A, 0x1E1F22, 0x1A1B1E, 0x26282C, 0x33353A, 0xE4E6EA, 0x8E929A,
        0xFFFFFF, 0x24262A, 0x5865F2, ButtonStyle.Custom, 0x5865F2, 0xFFFFFF, 0x2E3035, channelText: false);

    /// <summary>Solid black, white text, bright yellow highlights: as easy to see as possible.</summary>
    public static Theme HighContrast()
    {
        var t = Make(0x000000, 0x000000, 0x000000, 0x0A0A0A, 0xFFFFFF, 0xFFFFFF, 0xD0D0D0,
            0xFFFFFF, 0x141414, 0xFFE000, ButtonStyle.Custom, 0xFFE000, 0x000000, 0x333333, alpha: 1f);
        t.TellColor = Rgb(0xFF9EE0);
        t.LinkColor = Rgb(0x7FD8FF);
        t.RpQuoteColor = Rgb(0xFFF59E);
        t.RpActionColor = Rgb(0xA8D8FF);
        t.RpOocColor = Rgb(0xC8C8C8);
        t.UnreadBadge = Rgb(0xFF3B3B);
        return t;
    }

    public static readonly (string Name, Func<Theme> Make)[] Presets =
    [
        ("Discord Dark", DiscordDark),
        ("Discord Light", DiscordLight),
        ("Midnight", Midnight),
        ("Eorzea (classic, see-through)", Eorzea),
        ("Crystarium (icy blue, see-through)", Crystarium),
        ("Ishgard (slate)", Ishgard),
        ("Ul'dah (sand and gold)", UlDah),
        ("Gridania (forest)", Gridania),
        ("Rose Garden", RoseGarden),
        ("Void (black, see-through)", Void),
        ("Mono (plain buttons)", Mono),
        ("High contrast (black, white and yellow)", HighContrast),
    ];
}

/// <summary>A custom colour for one person, shown wherever they talk.</summary>
[Serializable]
public class PlayerColor
{
    public string Name { get; set; } = "";
    /// <summary>Empty = match this name on any world.</summary>
    public string World { get; set; } = "";
    public Vector4 Color { get; set; } = new(1f, 0.8f, 0.3f, 1f);
    /// <summary>Also colour their message text, not just their name.</summary>
    public bool ColorMessages { get; set; }
    /// <summary>
    /// Also colour the text of their tells. Off by default: in tells their name gets their colour
    /// and the message text stays the theme's tell colour.
    /// </summary>
    public bool ColorTellText { get; set; }
    /// <summary>Give their name (and coloured text) its own outline, even if outlines are off globally.</summary>
    public bool Outline { get; set; }
    public Vector4 OutlineColor { get; set; } = new(0f, 0f, 0f, 1f);
    /// <summary>Use this colour for their whisper button too.</summary>
    public bool ColorWhisperButton { get; set; } = true;
}

/// <summary>How the selected channel/whisper/pad button looks.</summary>
public enum ButtonStyle
{
    /// <summary>Filled with the channel's own colour.</summary>
    ChannelColor,
    /// <summary>A soft tint of the channel colour with an outline in it.</summary>
    Tinted,
    /// <summary>Your own fill and text colour.</summary>
    Custom,
}
