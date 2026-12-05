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

    // Chat
    public Vector4 TellColor { get; set; }
    public Vector4 EmoteColor { get; set; }
    public Vector4 OtherColor { get; set; }
    public Vector4 SpellError { get; set; }

    /// <summary>Colour for auto-translate phrases in chat (the game shows them in green).</summary>
    public Vector4 AutoTranslateColor { get; set; } = new(0.55f, 0.92f, 0.55f, 1f);

    /// <summary>Colour for web links in chat.</summary>
    public Vector4 LinkColor { get; set; } = new(0.40f, 0.72f, 1f, 1f);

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
    };

    public static readonly (string Name, Func<Theme> Make)[] Presets =
    [
        ("Discord Dark", DiscordDark),
        ("Discord Light", DiscordLight),
        ("Midnight", Midnight),
        ("Eorzea (classic, see-through)", Eorzea),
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
