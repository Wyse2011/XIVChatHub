using System;
using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.UI.Info;

namespace XIVChatHub;

/// <summary>Your linkshells' real names (the game knows them), instead of "Linkshell 1".</summary>
public static unsafe class LinkshellNames
{
    private static readonly Dictionary<ChannelId, string> Cache = new();
    private static long refreshedTick = -100_000;

    /// <summary>The linkshell's name, or null if it isn't a linkshell or the game hasn't said.</summary>
    public static string? For(ChannelId id)
    {
        if (id is not (>= ChannelId.Ls1 and <= ChannelId.Ls8 or >= ChannelId.Cwls1 and <= ChannelId.Cwls8))
            return null;
        if (Environment.TickCount64 - refreshedTick > 5000)
            Refresh();
        return Cache.TryGetValue(id, out var n) ? n : null;
    }

    private static void Refresh()
    {
        refreshedTick = Environment.TickCount64;
        try
        {
            var chat = InfoProxyChat.Instance();
            for (uint i = 0; i < 8; i++)
            {
                var id = ChannelId.Ls1 + (int)i;
                string? name = null;
                if (chat != null)
                {
                    var p = chat->GetLinkShellName(i);
                    name = p.HasValue ? p.ToString() : null;
                }
                Set(id, name);
            }
            var cw = InfoProxyCrossWorldLinkshell.Instance();
            for (uint i = 0; i < 8; i++)
            {
                var id = ChannelId.Cwls1 + (int)i;
                string? name = null;
                if (cw != null)
                {
                    var u = cw->GetCrossworldLinkshellName(i);
                    if (u != null) name = u->ToString();
                }
                Set(id, name);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't read linkshell names");
        }
    }

    private static void Set(ChannelId id, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) Cache.Remove(id);
        else Cache[id] = name.Trim();
    }

    /// <summary>"Rosebud" for a linkshell with a name, otherwise the usual channel name.</summary>
    public static string Display(ChannelDef def) => For(def.Id) ?? def.Name;
}
