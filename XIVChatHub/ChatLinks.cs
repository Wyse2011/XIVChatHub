using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;

namespace XIVChatHub;

/// <summary>
/// Real game links (items, map flags, quests…) inside what you type. In the message box a link
/// shows as «Item Name»; when sent, that is swapped for the game's actual link, so everyone sees
/// a proper, hoverable link.
/// </summary>
public static class ChatLinks
{
    public const char Open = '«', Close = '»';

    private static readonly Dictionary<string, byte[]> byLabel = new(StringComparer.Ordinal);

    /// <summary>Remembers a link and returns the text to put in the box.</summary>
    public static string Register(string label, byte[] encoded)
    {
        label = Clean(label).Trim();
        if (label.Length == 0) label = "link";
        lock (byLabel)
            byLabel[label] = encoded;
        return $"{Open}{label}{Close}";
    }

    /// <summary>An item link, built the same way the game builds one.</summary>
    public static string Item(uint rawItemId)
    {
        var kind = rawItemId >= 1_000_000 ? Dalamud.Utility.ItemKind.Hq
                 : rawItemId >= 500_000 ? Dalamud.Utility.ItemKind.Collectible
                 : Dalamud.Utility.ItemKind.Normal;
        var baseId = rawItemId % 500_000;
        var name = ItemLocations.Name(baseId);
        var se = SeString.CreateItemLink(baseId, kind);
        return Register(name, se.Encode());
    }

    /// <summary>
    /// The game's chat box text (raw, with its link codes) → text for our box, with each link
    /// turned into «label» and remembered.
    /// </summary>
    public static string FromGame(byte[] raw)
    {
        SeString se;
        try { se = SeString.Parse(raw); }
        catch { return Clean(Encoding.UTF8.GetString(raw)); }

        var sb = new StringBuilder();
        var payloads = se.Payloads;
        for (var i = 0; i < payloads.Count; i++)
        {
            var p = payloads[i];
            if (p is ItemPayload or MapLinkPayload or QuestPayload or StatusPayload or PartyFinderPayload)
            {
                // Everything up to the link's end marker is the link.
                var end = i + 1;
                while (end < payloads.Count && !(payloads[end] is RawPayload r && r.Equals(RawPayload.LinkTerminator)))
                    end++;
                var part = payloads.Skip(i).Take(Math.Min(end + 1, payloads.Count) - i).ToList();
                var label = string.Concat(part.OfType<ITextProvider>().Select(t => t.Text));

                byte[] bytes = p is ItemPayload item
                    ? SeString.CreateItemLink(item.ItemId, item.Kind).Encode()
                    : new SeString(part).Encode();
                sb.Append(Register(label, bytes));
                i = end;
                continue;
            }
            if (p is ITextProvider tp)
                sb.Append(Clean(tp.Text));
        }
        return sb.ToString();
    }

    /// <summary>«label» → "&lt;lnk:N&gt;" placeholders (plain text, so it can be checked); returns the link bytes.</summary>
    public static (string Text, List<byte[]> Links) ToPlaceholders(string text)
    {
        var links = new List<byte[]>();
        if (text.IndexOf(Open) < 0)
            return (text, links);

        var sb = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            var open = text.IndexOf(Open, i);
            if (open < 0) { sb.Append(text, i, text.Length - i); break; }
            var close = text.IndexOf(Close, open + 1);
            if (close < 0) { sb.Append(text, i, text.Length - i); break; }

            sb.Append(text, i, open - i);
            var label = text[(open + 1)..close];
            byte[]? bytes;
            lock (byLabel)
                byLabel.TryGetValue(label, out bytes);
            if (bytes != null)
            {
                sb.Append($"<lnk:{links.Count}>");
                links.Add(bytes);
            }
            else
            {
                sb.Append(label); // not a link we know: send the words
            }
            i = close + 1;
        }
        return (sb.ToString(), links);
    }

    public static byte[] ReplacePlaceholders(byte[] bytes, List<byte[]> links)
    {
        if (links.Count == 0)
            return bytes;
        var search = "<lnk:"u8.ToArray();
        var output = new List<byte>(bytes.Length + 64);
        var i = 0;
        while (i < bytes.Length)
        {
            if (i + search.Length < bytes.Length && bytes.AsSpan(i, search.Length).SequenceEqual(search))
            {
                var end = Array.IndexOf(bytes, (byte)'>', i);
                if (end > i && int.TryParse(Encoding.UTF8.GetString(bytes, i + 5, end - i - 5), out var n) &&
                    n >= 0 && n < links.Count)
                {
                    output.AddRange(links[n]);
                    i = end + 1;
                    continue;
                }
            }
            output.Add(bytes[i]);
            i++;
        }
        return output.ToArray();
    }

    /// <summary>Drops control codes and the game's private icon characters.</summary>
    public static string Clean(string s) =>
        new string(s.Where(c => !char.IsControl(c) && (c < '' || c > '')).ToArray());
}
