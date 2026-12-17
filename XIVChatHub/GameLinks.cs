using System;
using System.Linq;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Enums;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace XIVChatHub;

/// <summary>
/// Does what the game does when you use a link in its chat log: the game's own item tooltip
/// (with every plugin's extra rows), map flags, Party Finder listings, plugin links, and the
/// usual item and player actions.
/// </summary>
public static unsafe class GameLinks
{
    private static uint tooltipItem;
    private static long tooltipShownTick;

    /// <summary>Why the game's tooltip didn't open last time (for the fallback box).</summary>
    public static string? LastTooltipProblem { get; private set; }

    /// <summary>Milliseconds since we last asked the game to show its tooltip.</summary>
    public static long MsSinceTooltipRequest => Environment.TickCount64 - tooltipShownTick;

    // ------------------------------------------------------------------ item tooltip

    /// <summary>Shows the game's own item tooltip for this item. False if the game wouldn't.</summary>
    public static bool ShowItemTooltip(uint rawItemId)
    {
        try
        {
            var agent = AgentItemDetail.Instance();
            if (agent == null)
            {
                LastTooltipProblem = "the game's item details aren't available";
                return false;
            }
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName("ItemDetail").Address;
            hideRequestTick = 0; // hovering again: cancel a pending close
            if (tooltipItem == rawItemId)
            {
                agent->Flag3 = 0; // keep it open while the mouse is over our link
                if (addon != null && addon->IsVisible)
                    PlaceNearMouse(addon);
                return true;
            }

            // What the game's own chat log sets when you hover an item link in it
            // (the same approach Chat 2 uses).
            agent->DetailKind = DetailKind.Item;
            agent->TypeOrId = rawItemId;
            agent->Index = 0;
            agent->Flag1 &= 0xEF;  // skip the "is it in your inventory" check
            agent->Flag2 |= 1;     // show it
            agent->Flag3 = 0;      // don't close when the mouse is over something else
            agent->IsDirty = true; // refresh it if it's already open for another item
            // Only open it if it isn't open already (opening is what makes the game's click).
            if (!agent->IsAgentActive() || addon == null || !addon->IsVisible)
                agent->Show();
            tooltipItem = rawItemId;
            tooltipShownTick = Environment.TickCount64;
            LastTooltipProblem = addon == null ? "the game hasn't loaded its item tooltip yet (hover any item in your inventory once)" : null;
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't show the game's item tooltip");
            return false;
        }
    }

    private static long hideRequestTick;

    /// <summary>
    /// Asks for the tooltip to close. It closes a moment later unless another item link is hovered
    /// first, so sliding along a sentence doesn't close and reopen it (each open clicks).
    /// </summary>
    public static void HideItemTooltip()
    {
        if (tooltipItem == 0)
            return;
        if (hideRequestTick == 0)
            hideRequestTick = Environment.TickCount64;
    }

    /// <summary>Call every frame: closes the tooltip once a requested close is due.</summary>
    public static void Tick()
    {
        if (hideRequestTick == 0 || Environment.TickCount64 - hideRequestTick < 250)
            return;
        hideRequestTick = 0;
        tooltipItem = 0;
        try
        {
            var agent = AgentItemDetail.Instance();
            if (agent != null)
            {
                agent->Flag2 &= 0xFE;
                agent->Hide();
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't hide the game's item tooltip");
        }
    }

    /// <summary>Keeps the game's tooltip next to the mouse (it would otherwise open wherever it was last).</summary>
    private static void PlaceNearMouse(AtkUnitBase* addon)
    {
        var mouse = Dalamud.Bindings.ImGui.ImGui.GetMousePos() - Dalamud.Bindings.ImGui.ImGui.GetMainViewport().Pos;
        var screen = Dalamud.Bindings.ImGui.ImGui.GetMainViewport().Size;
        var w = addon->GetScaledWidth(true);
        var h = addon->GetScaledHeight(true);
        var x = mouse.X + 24f;
        var y = mouse.Y - h / 2f;
        if (x + w > screen.X) x = mouse.X - w - 24f;
        y = Math.Clamp(y, 0f, Math.Max(0f, screen.Y - h));
        addon->SetPosition((short)x, (short)y);
    }

    public static bool ItemTooltipShowing
    {
        get
        {
            if (tooltipItem == 0) return false;
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName("ItemDetail").Address;
            return addon != null && addon->IsVisible;
        }
    }

    // ------------------------------------------------------------------ item actions

    public static void TryOn(uint itemId)
    {
        try { AgentTryon.TryOn(0, itemId, 0, 0, 0, false); }
        catch (Exception ex) { Plugin.Log.Warning(ex, "Try On failed"); }
    }

    /// <summary>The recipe that makes this item, if there is one.</summary>
    public static uint? RecipeFor(uint itemId)
    {
        var sheet = Plugin.DataManager.GetExcelSheet<Recipe>();
        foreach (var r in sheet)
            if (r.ItemResult.RowId == itemId)
                return r.RowId;
        return null;
    }

    public static void OpenRecipe(uint recipeId)
    {
        try { AgentRecipeNote.Instance()->OpenRecipeByRecipeId(recipeId); }
        catch (Exception ex) { Plugin.Log.Warning(ex, "Opening the recipe failed"); }
    }

    public static void RecipesUsing(uint itemId)
    {
        try { AgentRecipeProductList.Instance()->SearchForRecipesUsingItem(itemId); }
        catch (Exception ex) { Plugin.Log.Warning(ex, "Recipe search failed"); }
    }

    // ------------------------------------------------------------------ other links

    public static void OpenMap(GameLink link)
    {
        if (link.Map == null) return;
        try { Plugin.GameGui.OpenMapWithMapLink(link.Map); }
        catch (Exception ex) { Plugin.Log.Warning(ex, "Opening the map failed"); }
    }

    public static void OpenPartyFinder(GameLink link)
    {
        try { AgentLookingForGroup.Instance()->OpenListing(link.Id); }
        catch (Exception ex) { Plugin.Log.Warning(ex, "Opening the Party Finder listing failed"); }
    }

    /// <summary>Runs a plugin's chat link, exactly as clicking it in the game's log would.</summary>
    public static bool RunPluginLink(GameLink link)
    {
        if (link.Plugin == null || link.Message == null) return false;
        if (!Plugin.ChatGui.RegisteredLinkHandlers.TryGetValue((link.Plugin, link.CommandId), out var handler))
            return false;
        try
        {
            handler(link.CommandId, link.Message);
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, $"{link.Plugin}'s chat link failed");
            return true;
        }
    }

    public static void OpenQuest(uint questId)
    {
        try { AgentQuestJournal.Instance()->OpenForQuest(questId & 0xFFFF, 1, 0, false); }
        catch (Exception ex) { Plugin.Log.Warning(ex, "Opening the quest journal failed"); }
    }

    /// <summary>The game's chat log window: where the HUD Layout puts it, and its scale.</summary>
    public static (System.Numerics.Vector2 Pos, System.Numerics.Vector2 Size, float Scale)? ChatLogRect()
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName("ChatLog").Address;
        if (addon == null || addon->RootNode == null)
            return null;
        var w = addon->GetScaledWidth(true);
        var h = addon->GetScaledHeight(true);
        if (w < 50 || h < 50)
            return null;
        return (new System.Numerics.Vector2(addon->X, addon->Y), new System.Numerics.Vector2(w, h), addon->Scale);
    }

    // ------------------------------------------------------------------ map flag

    /// <summary>The flag on your map right now: where, and a label like "Mist (10.2, 11.5)".</summary>
    public static (uint Territory, uint Map, float X, float Y, string Label)? CurrentFlag()
    {
        try
        {
            var agent = AgentMap.Instance();
            if (agent == null || agent->FlagMarkerCount == 0)
                return null;
            var f = agent->FlagMapMarkers[0];
            var link = new Dalamud.Game.Text.SeStringHandling.Payloads.MapLinkPayload(f.TerritoryId, f.MapId, (int)(f.XFloat * 1000), (int)(f.YFloat * 1000));
            var label = $"{link.PlaceName} ({link.XCoord:0.0}, {link.YCoord:0.0})";
            return (f.TerritoryId, f.MapId, f.XFloat, f.YFloat, label);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't read the map flag");
            return null;
        }
    }

    /// <summary>Is the game's big map open?</summary>
    public static bool MapOpen()
    {
        var a = (AtkUnitBase*)Plugin.GameGui.GetAddonByName("AreaMap").Address;
        return a != null && a->IsVisible;
    }

    /// <summary>Is the mouse over the game's map window?</summary>
    public static bool MouseOverMap()
    {
        foreach (var name in new[] { "AreaMap", "_NaviMap" })
        {
            var a = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
            if (a == null || !a->IsVisible) continue;
            var origin = Dalamud.Bindings.ImGui.ImGui.GetMainViewport().Pos;
            var min = origin + new System.Numerics.Vector2(a->X, a->Y);
            var max = min + new System.Numerics.Vector2(a->GetScaledWidth(true), a->GetScaledHeight(true));
            var m = Dalamud.Bindings.ImGui.ImGui.GetMousePos();
            if (m.X >= min.X && m.X < max.X && m.Y >= min.Y && m.Y < max.Y)
                return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ players

    /// <summary>The player if they're near you (needed to target, examine or see their plate).</summary>
    public static IPlayerCharacter? FindNearby(string name, string? world)
    {
        foreach (var o in Plugin.ObjectTable)
        {
            if (o is not IPlayerCharacter pc) continue;
            if (!string.Equals(pc.Name.TextValue, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrEmpty(world) &&
                !string.Equals(pc.HomeWorld.ValueNullable?.Name.ExtractText(), world, StringComparison.OrdinalIgnoreCase))
                continue;
            return pc;
        }
        return null;
    }

    public static void Target(IPlayerCharacter pc) => Plugin.TargetManager.Target = pc;

    public static void Examine(IPlayerCharacter pc)
    {
        try { AgentInspect.Instance()->ExamineCharacter(pc.EntityId, false); }
        catch (Exception ex) { Plugin.Log.Warning(ex, "Examine failed"); }
    }

    public static void AdventurerPlate(IPlayerCharacter pc)
    {
        try { AgentCharaCard.Instance()->OpenCharaCard((GameObject*)pc.Address); }
        catch (Exception ex) { Plugin.Log.Warning(ex, "Opening the Adventurer Plate failed"); }
    }

    // ------------------------------------------------------------------ names

    public static string QuestName(uint id) =>
        Plugin.DataManager.GetExcelSheet<Quest>().GetRowOrDefault(id)?.Name.ExtractText() ?? $"Quest {id}";

    public static (string Name, string Description) StatusInfo(uint id)
    {
        var row = Plugin.DataManager.GetExcelSheet<Status>().GetRowOrDefault(id);
        return row is { } r ? (r.Name.ExtractText(), r.Description.ExtractText()) : ($"Status {id}", "");
    }

    public static string Url(string s) => Uri.EscapeDataString(s);
}
