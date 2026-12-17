using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Dalamud.Game.Text;

namespace XIVChatHub;

/// <summary>Hides gil-seller spam, words you blocked, and people you blocked.</summary>
public static class Spam
{
    private static readonly XivChatType[] Public =
        [XivChatType.Shout, XivChatType.Yell, XivChatType.Say, XivChatType.TellIncoming, XivChatType.NoviceNetwork];

    /// <summary>Lines hidden recently (newest last), so you can check nothing real was lost.</summary>
    public static List<string> RecentlyHidden { get; } = new();

    /// <summary>Why this line should be hidden, or null to show it.</summary>
    public static string? Reason(XivChatType type, string sender, string world, string text, bool fromSelf, Configuration config)
    {
        if (fromSelf)
            return null;
        var person = string.IsNullOrEmpty(world) ? sender : $"{sender}@{world}";
        if (sender.Length > 0 && config.BlockedPeople.Any(b => string.Equals(b, person, StringComparison.OrdinalIgnoreCase) ||
                                                              string.Equals(b, sender, StringComparison.OrdinalIgnoreCase)))
            return "blocked person";
        foreach (var w in config.BlockedWords)
            if (w.Trim().Length > 0 && text.Contains(w.Trim(), StringComparison.OrdinalIgnoreCase))
                return $"blocked word \"{w.Trim()}\"";
        if (config.SpamFilter && Public.Contains(type) && LooksLikeGilSpam(text))
            return "looks like gil-seller spam";
        return null;
    }

    /// <summary>A few signs added up: a website, gil, prices, discounts, "fast delivery"…</summary>
    public static bool LooksLikeGilSpam(string text)
    {
        // Letters and digits only, lower case (spammers break words up with dots and spaces).
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant())
            if (char.IsLetterOrDigit(c) || c is '$' or '%' or '€' or '£') sb.Append(c);
        var t = sb.ToString();

        var score = 0;
        if (t.Contains("com") && (text.Contains('.') || text.Contains('•') || text.Contains('[') || t.Contains("c0m"))) score += 2;
        if (t.Contains("www")) score += 2;
        if (t.Contains("gil")) score += 1;
        if (t.Contains('$') || t.Contains("usd") || t.Contains('€') || t.Contains('£')) score += 1;
        if (t.Contains("discount") || t.Contains("%off") || t.Contains("cheap") || t.Contains("coupon") || t.Contains("code")) score += 1;
        if (t.Contains("delivery") || t.Contains("fast") || t.Contains("safe") || t.Contains("instant")) score += 1;
        if (t.Contains("powerlevel") || t.Contains("leveling") || t.Contains("mmogah") || t.Contains("gamegold")) score += 2;
        return score >= 4;
    }

    public static void Remember(string line)
    {
        lock (RecentlyHidden)
        {
            RecentlyHidden.Add(line);
            if (RecentlyHidden.Count > 50)
                RecentlyHidden.RemoveAt(0);
        }
    }
}
