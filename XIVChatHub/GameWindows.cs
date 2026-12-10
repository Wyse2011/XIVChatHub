using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace XIVChatHub;

/// <summary>
/// The game's own windows (map, inventory, character…). Plugin windows are always drawn on top of
/// the game's UI, so to let those windows show, the chat steps aside when one of them covers it.
/// </summary>
public static unsafe class GameWindows
{
    // Never count these: the game's chat itself and things that are always on screen.
    private static readonly string[] IgnoredPrefixes = ["_", "ChatLog", "ChatInput", "NamePlate", "Tooltip", "ItemDetail", "ActionDetail"];

    /// <summary>Screen rectangles of open game windows that overlap the given rectangle.</summary>
    public static List<(Vector2 Min, Vector2 Max, string Name)> Overlapping(Vector2 min, Vector2 max, bool includeTooltips = true)
    {
        var result = new List<(Vector2, Vector2, string)>();
        var stage = AtkStage.Instance();
        if (stage == null || stage->RaptureAtkUnitManager == null)
            return result;

        var origin = ImGui.GetMainViewport().Pos;

        // The game's item tooltip (opened from an item link in our chat) must show over the chat too.
        foreach (var name in includeTooltips ? new[] { "ItemDetail", "ActionDetail" } : [])
        {
            var tip = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
            if (tip == null || !tip->IsVisible || tip->RootNode == null) continue;
            var ta = origin + new Vector2(tip->X, tip->Y);
            var tb = ta + new Vector2(tip->GetScaledWidth(true), tip->GetScaledHeight(true));
            if (ta.X < max.X && tb.X > min.X && ta.Y < max.Y && tb.Y > min.Y)
                result.Add((ta, tb, name));
        }
        ref var list = ref stage->RaptureAtkUnitManager->AtkUnitManager.FocusedUnitsList;
        var count = Math.Min((int)list.Count, list.Entries.Length);
        for (var i = 0; i < count; i++)
        {
            AtkUnitBase* unit = list.Entries[i].Value;
            if (unit == null || !unit->IsVisible || unit->RootNode == null)
                continue;

            var name = unit->NameString;
            if (string.IsNullOrEmpty(name) || Ignored(name))
                continue;

            var w = unit->GetScaledWidth(true);
            var h = unit->GetScaledHeight(true);
            if (w < 40 || h < 40)
                continue;

            var a = origin + new Vector2(unit->X, unit->Y);
            var b = a + new Vector2(w, h);
            if (a.X < max.X && b.X > min.X && a.Y < max.Y && b.Y > min.Y)
                result.Add((a, b, name));
        }
        return result;
    }

    private static bool Ignored(string name)
    {
        foreach (var p in IgnoredPrefixes)
            if (name.StartsWith(p, StringComparison.Ordinal))
                return true;
        return false;
    }
}
