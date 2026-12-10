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
            // Only the parts you can see (its panel and the hint line under it), not the window's
            // invisible margin, so no box of game scenery shows around it.
            foreach (var (ta0, tb0) in VisibleParts(tip))
            {
                var ta = origin + ta0;
                var tb = origin + tb0;
                if (ta.X < max.X && tb.X > min.X && ta.Y < max.Y && tb.Y > min.Y)
                    result.Add((ta, tb, name));
            }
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

    private static bool Shown(AtkResNode* n)
    {
        for (; n != null; n = n->ParentNode)
            if (!n->IsVisible()) return false;
        return true;
    }

    private static (Vector2 Min, Vector2 Max) BoundsOf(AtkResNode* n)
    {
        var b = new FFXIVClientStructs.FFXIV.Common.Math.Bounds();
        n->GetBounds(&b);
        return (new Vector2(b.Pos1.X, b.Pos1.Y), new Vector2(b.Pos2.X, b.Pos2.Y));
    }

    /// <summary>The visible panel of a game window (its largest background frame) plus any text outside it.</summary>
    private static List<(Vector2 Min, Vector2 Max)> VisibleParts(AtkUnitBase* addon)
    {
        var parts = new List<(Vector2, Vector2)>();
        (Vector2 Min, Vector2 Max)? panel = null;
        var best = 0f;
        var uld = addon->UldManager;
        for (var i = 0; i < uld.NodeListCount; i++)
        {
            var n = uld.NodeList[i];
            if (n == null || n->Type != NodeType.NineGrid || !Shown(n)) continue;
            var r = BoundsOf(n);
            var area = (r.Max.X - r.Min.X) * (r.Max.Y - r.Min.Y);
            if (area > best) { best = area; panel = r; }
        }

        if (panel is not { } p)
        {
            var a = new Vector2(addon->X, addon->Y);
            parts.Add((a, a + new Vector2(addon->GetScaledWidth(true), addon->GetScaledHeight(true))));
            return parts;
        }
        parts.Add(p);

        // Text sitting outside the panel (e.g. "Alt Key: Hide item details" under the tooltip).
        for (var i = 0; i < uld.NodeListCount; i++)
        {
            var n = uld.NodeList[i];
            if (n == null || n->Type != NodeType.Text || !Shown(n)) continue;
            var r = BoundsOf(n);
            if (r.Max.X <= r.Min.X || r.Max.Y <= r.Min.Y) continue;
            var inside = r.Min.X >= p.Min.X - 1 && r.Max.X <= p.Max.X + 1 && r.Min.Y >= p.Min.Y - 1 && r.Max.Y <= p.Max.Y + 1;
            if (!inside)
            {
                // Just the words, not the whole width of the text box.
                var tn = (AtkTextNode*)n;
                ushort tw = 0, th = 0;
                tn->GetTextDrawSize(&tw, &th);
                var cx = (r.Min.X + r.Max.X) / 2f;
                var w = tw > 0 ? Math.Min(tw * addon->Scale, r.Max.X - r.Min.X) : r.Max.X - r.Min.X;
                parts.Add((new Vector2(cx - w / 2f - 4f, r.Min.Y), new Vector2(cx + w / 2f + 4f, r.Max.Y)));
            }
        }
        return parts;
    }

    private static bool Ignored(string name)
    {
        foreach (var p in IgnoredPrefixes)
            if (name.StartsWith(p, StringComparison.Ordinal))
                return true;
        return false;
    }
}
