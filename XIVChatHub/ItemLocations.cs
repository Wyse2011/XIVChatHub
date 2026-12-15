using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;

namespace XIVChatHub;

/// <summary>
/// Where you keep an item, from the same data the game's /isearch uses: your bags, saddlebag,
/// glamour dresser, and each retainer's inventory.
/// </summary>
public static unsafe class ItemLocations
{
    /// <summary>True once we know at least one retainer's name.</summary>
    public static bool RetainersKnown { get; private set; }

    private static readonly Dictionary<uint, string> NameCache = new();

    private static List<(uint Id, string Name)>? allItems;

    /// <summary>Every item with a name (built once).</summary>
    private static List<(uint Id, string Name)> AllItems()
    {
        if (allItems != null) return allItems;
        var list = new List<(uint, string)>();
        foreach (var row in Plugin.DataManager.GetExcelSheet<Item>())
        {
            var n = row.Name.ExtractText();
            if (!string.IsNullOrWhiteSpace(n))
                list.Add((row.RowId, n));
        }
        list.Sort((a, b) => string.Compare(a.Item2, b.Item2, StringComparison.OrdinalIgnoreCase));
        allItems = list;
        return list;
    }

    /// <summary>Items whose name contains the words (names that start with them first).</summary>
    public static List<(uint Id, string Name)> Search(string query, int max)
    {
        query = query.Trim();
        if (query.Length < 2) return [];
        var starts = new List<(uint, string)>();
        var contains = new List<(uint, string)>();
        foreach (var it in AllItems())
        {
            var i = it.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (i == 0) starts.Add(it);
            else if (i > 0) contains.Add(it);
        }
        starts.AddRange(contains);
        return starts.Count > max ? starts.GetRange(0, max) : starts;
    }

    public static bool IsItemName(string name) =>
        AllItems().Exists(i => string.Equals(i.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>"Inventory ×2 · Retainer: Mimi ×1", or "" if you don't have it.</summary>
    public static string Summary(List<(string Place, int Count)> where) =>
        string.Join(" · ", where.Select(w => w.Count > 0 ? $"{w.Place} ×{w.Count}" : w.Place));

    public static string Name(uint itemId)
    {
        var id = BaseId(itemId);
        if (NameCache.TryGetValue(id, out var n))
            return n;
        n = Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(id)?.Name.ExtractText() ?? $"Item {id}";
        NameCache[id] = n;
        return n;
    }

    private static readonly Dictionary<uint, System.Numerics.Vector4?> RarityCache = new();

    /// <summary>The game's colour for an item's rarity (green, blue, purple, pink); null for plain white items.</summary>
    public static System.Numerics.Vector4? RarityColor(uint itemId)
    {
        var id = BaseId(itemId);
        if (RarityCache.TryGetValue(id, out var c))
            return c;
        var rarity = Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(id)?.Rarity ?? 1;
        c = rarity switch
        {
            2 => Theme.Rgb(0xC0FFC0),
            3 => Theme.Rgb(0x5990FF),
            4 => Theme.Rgb(0xB38CFF),
            7 => Theme.Rgb(0xFA89B6),
            _ => null,
        };
        RarityCache[id] = c;
        return c;
    }

    /// <summary>Item ids may carry HQ (+1,000,000) or collectable (+500,000) markers.</summary>
    private static uint BaseId(uint id)
    {
        if (id >= 1_000_000) id -= 1_000_000;
        else if (id >= 500_000) id -= 500_000;
        return id;
    }

    public static List<(string Place, int Count)> Find(uint itemId, Configuration config)
    {
        var result = new List<(string, int)>();
        var id = BaseId(itemId);

        try
        {
            // Your own bags and armoury.
            var inv = InventoryManager.Instance();
            if (inv != null)
            {
                var bag = inv->GetInventoryItemCount(id, false, false, false) + inv->GetInventoryItemCount(id, true, false, false);
                if (bag > 0) result.Add(("Inventory", bag));
                var all = inv->GetInventoryItemCount(id, false, true, true) + inv->GetInventoryItemCount(id, true, true, true);
                if (all > bag) result.Add(("Armoury chest / equipped", all - bag));
            }

            var finder = ItemFinderModule.Instance();
            if (finder == null)
                return result;

            // Saddlebags.
            var saddle = CountIn(finder->SaddleBagItemIds, finder->SaddleBagItemCount, id);
            if (saddle > 0) result.Add(("Saddlebag", saddle));
            var premium = CountIn(finder->PremiumSaddleBagItemIds, finder->PremiumSaddleBagItemCount, id);
            if (premium > 0) result.Add(("Premium saddlebag", premium));

            // Glamour dresser.
            var dresser = 0;
            foreach (var g in finder->GlamourDresserItemIds)
                if (g != 0 && BaseId(g) == id) dresser++;
            if (dresser > 0) result.Add(("Glamour dresser", dresser));

            // Retainers.
            LearnRetainerNames(config);
            foreach (var kv in finder->RetainerInventories)
            {
                var ri = kv.Item2.Value;
                if (ri == null) continue;
                var count = CountIn(ri->ItemIds, ri->ItemCount, id);
                var equipped = 0;
                foreach (var e in ri->EquippedItemIds)
                    if (e != 0 && BaseId(e) == id) equipped++;
                if (count + equipped == 0) continue;

                var name = config.RetainerNames.TryGetValue(kv.Item1, out var rn) ? rn : $"Retainer {kv.Item1 & 0xFFFF:X4}";
                result.Add(($"Retainer: {name}", count + equipped));
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Item location lookup failed");
        }
        return result;
    }

    private static int CountIn(Span<uint> ids, Span<ushort> counts, uint id)
    {
        var total = 0;
        for (var i = 0; i < ids.Length; i++)
            if (ids[i] != 0 && BaseId(ids[i]) == id)
                total += i < counts.Length && counts[i] > 0 ? counts[i] : 1;
        return total;
    }

    /// <summary>The game only knows retainer names after a summoning bell; remember them for later.</summary>
    private static void LearnRetainerNames(Configuration config)
    {
        var rm = RetainerManager.Instance();
        if (rm != null && rm->IsReady)
        {
            var changed = false;
            foreach (ref var r in rm->Retainers)
            {
                if (r.RetainerId == 0) continue;
                var name = r.NameString;
                if (string.IsNullOrEmpty(name)) continue;
                if (!config.RetainerNames.TryGetValue(r.RetainerId, out var old) || old != name)
                {
                    config.RetainerNames[r.RetainerId] = name;
                    changed = true;
                }
            }
            if (changed) config.Save();
        }
        RetainersKnown = config.RetainerNames.Count > 0;
    }
}
