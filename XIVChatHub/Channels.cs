using System.Numerics;
using Dalamud.Game.Text;

namespace XIVChatHub;

public enum ChannelId
{
    General,
    Say,
    Shout,
    Yell,
    Party,
    Alliance,
    FreeCompany,
    Ls1, Ls2, Ls3, Ls4, Ls5, Ls6, Ls7, Ls8,
    Cwls1, Cwls2, Cwls3, Cwls4, Cwls5, Cwls6, Cwls7, Cwls8,
    Novice,
    PvPTeam,
    System,
}

/// <summary>Static description of a rail channel: how it looks, what it receives, and how to send to it.</summary>
public sealed record ChannelDef(
    ChannelId Id,
    string Name,          // shown in the header and tooltip, e.g. "Free Company"
    string Short,         // text inside the rail button, e.g. "FC"
    Vector4 Color,
    string? SendPrefix,   // e.g. "/fc " ; null = can't type here (System), "" = game's current channel (General)
    XivChatType[] Types);

public static class Channels
{
    private static Vector4 Hex(uint rgb) =>
        new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);

    // Colours roughly match the game's default chat colours so things feel familiar.
    private static readonly Vector4 LsColor = Hex(0xD4FF7D);
    private static readonly Vector4 CwlsColor = Hex(0xB7E36C);

    public static readonly ChannelDef[] All =
    [
        new(ChannelId.General, "General", "ALL", Hex(0x5865F2), "", []),
        new(ChannelId.Say, "Say", "S", Hex(0xF7F7F7), "/s ", [XivChatType.Say]),
        new(ChannelId.Shout, "Shout", "SH", Hex(0xFFA666), "/sh ", [XivChatType.Shout]),
        new(ChannelId.Yell, "Yell", "Y", Hex(0xFFFF00), "/y ", [XivChatType.Yell]),
        new(ChannelId.Party, "Party", "PT", Hex(0x66E5FF), "/p ", [XivChatType.Party, XivChatType.CrossParty]),
        new(ChannelId.Alliance, "Alliance", "AL", Hex(0xFF7F00), "/a ", [XivChatType.Alliance]),
        new(ChannelId.FreeCompany, "Free Company", "FC", Hex(0xABDBE5), "/fc ", [XivChatType.FreeCompany]),
        new(ChannelId.Ls1, "Linkshell 1", "LS1", LsColor, "/l1 ", [XivChatType.Ls1]),
        new(ChannelId.Ls2, "Linkshell 2", "LS2", LsColor, "/l2 ", [XivChatType.Ls2]),
        new(ChannelId.Ls3, "Linkshell 3", "LS3", LsColor, "/l3 ", [XivChatType.Ls3]),
        new(ChannelId.Ls4, "Linkshell 4", "LS4", LsColor, "/l4 ", [XivChatType.Ls4]),
        new(ChannelId.Ls5, "Linkshell 5", "LS5", LsColor, "/l5 ", [XivChatType.Ls5]),
        new(ChannelId.Ls6, "Linkshell 6", "LS6", LsColor, "/l6 ", [XivChatType.Ls6]),
        new(ChannelId.Ls7, "Linkshell 7", "LS7", LsColor, "/l7 ", [XivChatType.Ls7]),
        new(ChannelId.Ls8, "Linkshell 8", "LS8", LsColor, "/l8 ", [XivChatType.Ls8]),
        new(ChannelId.Cwls1, "Cross-world Linkshell 1", "CW1", CwlsColor, "/cwl1 ", [XivChatType.CrossLinkShell1]),
        new(ChannelId.Cwls2, "Cross-world Linkshell 2", "CW2", CwlsColor, "/cwl2 ", [XivChatType.CrossLinkShell2]),
        new(ChannelId.Cwls3, "Cross-world Linkshell 3", "CW3", CwlsColor, "/cwl3 ", [XivChatType.CrossLinkShell3]),
        new(ChannelId.Cwls4, "Cross-world Linkshell 4", "CW4", CwlsColor, "/cwl4 ", [XivChatType.CrossLinkShell4]),
        new(ChannelId.Cwls5, "Cross-world Linkshell 5", "CW5", CwlsColor, "/cwl5 ", [XivChatType.CrossLinkShell5]),
        new(ChannelId.Cwls6, "Cross-world Linkshell 6", "CW6", CwlsColor, "/cwl6 ", [XivChatType.CrossLinkShell6]),
        new(ChannelId.Cwls7, "Cross-world Linkshell 7", "CW7", CwlsColor, "/cwl7 ", [XivChatType.CrossLinkShell7]),
        new(ChannelId.Cwls8, "Cross-world Linkshell 8", "CW8", CwlsColor, "/cwl8 ", [XivChatType.CrossLinkShell8]),
        new(ChannelId.Novice, "Novice Network", "NN", Hex(0xD4FF7D), "/beginner ", [XivChatType.NoviceNetwork]),
        new(ChannelId.PvPTeam, "PvP Team", "PVP", Hex(0xABDBE5), "/pvpteam ", [XivChatType.PvPTeam]),
        new(ChannelId.System, "System", "SYS", Hex(0xCCCCCC), null,
            [XivChatType.SystemMessage, XivChatType.SystemError, XivChatType.ErrorMessage, XivChatType.Notice,
             XivChatType.Urgent, XivChatType.Echo, XivChatType.Debug, XivChatType.RetainerSale,
             XivChatType.GatheringSystemMessage]),
    ];

    public static readonly Vector4 TellColor = Hex(0xFFB8DE);
    public static readonly Vector4 EmoteColor = Hex(0xBAFFF0);
    public static readonly Vector4 OtherColor = Hex(0xB5BAC1);

    private static readonly Dictionary<XivChatType, ChannelId> ByType = BuildLookup();

    private static Dictionary<XivChatType, ChannelId> BuildLookup()
    {
        var d = new Dictionary<XivChatType, ChannelId>();
        foreach (var c in All)
            foreach (var t in c.Types)
                d[t] = c.Id;
        return d;
    }

    public static ChannelDef Get(ChannelId id) => All[(int)id];

    /// <summary>Returns the rail channel a message type belongs to, or null if it only shows in General.</summary>
    public static ChannelId? ForType(XivChatType type) => ByType.TryGetValue(type, out var id) ? id : null;

    public static bool IsTell(XivChatType type) =>
        type is XivChatType.TellIncoming or XivChatType.TellOutgoing;

    public static bool IsEmote(XivChatType type) =>
        type is XivChatType.StandardEmote or XivChatType.CustomEmote;

    /// <summary>Colour used for a message line in the General feed.</summary>
    public static Vector4 ColorFor(XivChatType type)
    {
        if (IsTell(type)) return TellColor;
        if (IsEmote(type)) return EmoteColor;
        var ch = ForType(type);
        return ch.HasValue ? Get(ch.Value).Color : OtherColor;
    }
}
