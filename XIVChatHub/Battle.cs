using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Text;

namespace XIVChatHub;

/// <summary>
/// The battle log: damage, healing, buffs… filtered by who was involved, like the game's
/// Battle tab (You, Party, Alliance, Others, Pets, Enemies, NPCs).
/// </summary>
public static class Battle
{
    public sealed record Group(string Key, string Label, string Tip, XivChatRelationKind[] Kinds);

    public static readonly Group[] Groups =
    [
        new("you", "You", "Things you do, and things done to you", [XivChatRelationKind.LocalPlayer]),
        new("party", "Party", "Your party members", [XivChatRelationKind.PartyMember]),
        new("pets", "Pets", "Your pets and companions, and your party's", [XivChatRelationKind.PetOrCompanion, XivChatRelationKind.PetOrCompanionParty]),
        new("alliance", "Alliance", "Alliance members and their pets", [XivChatRelationKind.AllianceMember, XivChatRelationKind.PetOrCompanionAlliance]),
        new("others", "Others", "Everyone else around you, and their pets", [XivChatRelationKind.OtherPlayer, XivChatRelationKind.PetOrCompanionOther]),
        new("enemies", "Enemies", "Enemies, engaged or not", [XivChatRelationKind.EngagedEnemy, XivChatRelationKind.UnengagedEnemy]),
        new("npcs", "NPCs", "Friendly NPCs (e.g. Trust and duty allies)", [XivChatRelationKind.FriendlyNpc]),
    ];

    public static readonly string[] DefaultWho = ["you", "party", "pets"];

    public static bool IsBattle(XivChatType type) =>
        ChatKinds.ForType((int)type) is { Category: ChatKinds.CatBattle };

    public static IEnumerable<ChatKind> Kinds => ChatKinds.All.Where(k => k.Category == ChatKinds.CatBattle);

    private static string? GroupOf(XivChatRelationKind kind) =>
        Groups.FirstOrDefault(g => g.Kinds.Contains(kind))?.Key;

    /// <summary>Shown when whoever did it, or whoever it happened to, is in a ticked group.</summary>
    public static bool Shows(ChatEntry e, Configuration config)
    {
        var kind = ChatKinds.ForType((int)e.Type);
        if (kind is not { Category: ChatKinds.CatBattle })
            return true;
        if (config.BattleHiddenKinds.Contains(kind.Key))
            return false;

        var who = config.BattleWho!;
        var src = GroupOf(e.SourceKind);
        var dst = GroupOf(e.TargetKind);
        if (src == null && dst == null)
            return true; // the game didn't say who: keep it
        return (src != null && who.Contains(src)) || (dst != null && who.Contains(dst));
    }
}
