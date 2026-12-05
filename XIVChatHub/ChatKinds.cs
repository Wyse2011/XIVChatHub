namespace XIVChatHub;

/// <summary>One kind of chat line the game can produce, as shown in the ALL-feed filter.</summary>
public sealed record ChatKind(string Key, string Name, string Category, int[] Ids, string Example, bool HiddenByDefault = false);

/// <summary>
/// Every chat/log type the game uses (the game's LogKind ids), grouped like the game's own log
/// filter. Example lines use made-up names so you can tell what each toggle controls.
/// </summary>
public static class ChatKinds
{
    public const string CatChat = "Chat";
    public const string CatEmotes = "Emotes";
    public const string CatBattle = "Battle";
    public const string CatLoot = "Loot, crafting & gathering";
    public const string CatAnnouncements = "Announcements & notices";
    public const string CatSystem = "System";
    public const string CatGm = "Game Masters";

    public static readonly string[] Categories = [CatChat, CatEmotes, CatBattle, CatLoot, CatAnnouncements, CatSystem, CatGm];

    public static readonly ChatKind[] All =
    [
        // ---- Chat
        new("say", "Say", CatChat, [10], "Alys Rhen: anyone know where the Gold Saucer aetheryte is?"),
        new("shout", "Shout", CatChat, [11], "Alys Rhen: LF1M healer for Extreme, PST!"),
        new("yell", "Yell", CatChat, [30], "Alys Rhen: free fireworks at the Limsa aetheryte!"),
        new("tell", "Tells (whispers)", CatChat, [12, 13], "Kai Moon >> hey, still up for maps tonight?"),
        new("party", "Party", CatChat, [14, 32], "(Alys Rhen) ready check in 30s"),
        new("alliance", "Alliance", CatChat, [15], "((Alys Rhen)) A, take the left tower please"),
        new("fc", "Free Company", CatChat, [24], "[FC]<Alys Rhen> anyone want to run Leveling Roulette?"),
        new("ls1", "Linkshell 1", CatChat, [16], "[1]<Alys Rhen> raid starts at 8!"),
        new("ls2", "Linkshell 2", CatChat, [17], "[2]<Alys Rhen> gm everyone"),
        new("ls3", "Linkshell 3", CatChat, [18], "[3]<Alys Rhen> selling mats cheap"),
        new("ls4", "Linkshell 4", CatChat, [19], "[4]<Alys Rhen> who's on?"),
        new("ls5", "Linkshell 5", CatChat, [20], "[5]<Alys Rhen> o/"),
        new("ls6", "Linkshell 6", CatChat, [21], "[6]<Alys Rhen> o/"),
        new("ls7", "Linkshell 7", CatChat, [22], "[7]<Alys Rhen> o/"),
        new("ls8", "Linkshell 8", CatChat, [23], "[8]<Alys Rhen> o/"),
        new("cwls1", "Cross-world Linkshell 1", CatChat, [37], "[CWLS1]<Alys Rhen> venue opens at 9 ST!"),
        new("cwls2", "Cross-world Linkshell 2", CatChat, [101], "[CWLS2]<Alys Rhen> o/"),
        new("cwls3", "Cross-world Linkshell 3", CatChat, [102], "[CWLS3]<Alys Rhen> o/"),
        new("cwls4", "Cross-world Linkshell 4", CatChat, [103], "[CWLS4]<Alys Rhen> o/"),
        new("cwls5", "Cross-world Linkshell 5", CatChat, [104], "[CWLS5]<Alys Rhen> o/"),
        new("cwls6", "Cross-world Linkshell 6", CatChat, [105], "[CWLS6]<Alys Rhen> o/"),
        new("cwls7", "Cross-world Linkshell 7", CatChat, [106], "[CWLS7]<Alys Rhen> o/"),
        new("cwls8", "Cross-world Linkshell 8", CatChat, [107], "[CWLS8]<Alys Rhen> o/"),
        new("novice", "Novice Network", CatChat, [27], "[NOVICE]<Alys Rhen> how do I unlock flying in Thanalan?"),
        new("pvpteam", "PvP Team", CatChat, [36], "[PvP]<Alys Rhen> CC queue in 5"),

        // ---- Emotes
        new("emote_std", "Standard emotes", CatEmotes, [29], "You wave to Kai Moon."),
        new("emote_custom", "Custom emotes (/em)", CatEmotes, [28], "Alys Rhen dramatically trips over a moogle."),

        // ---- Battle (hidden from ALL by default: they flood it during fights)
        new("damage", "Damage", CatBattle, [41], "You hit the striking dummy for 1,234 damage.", true),
        new("miss", "Misses", CatBattle, [42], "The attack misses the striking dummy.", true),
        new("action", "Actions used", CatBattle, [43], "You use Fast Blade.", true),
        new("item", "Items used", CatBattle, [44], "You use a Grade 8 Tincture of Strength.", true),
        new("healing", "Healing", CatBattle, [45], "Kai Moon recovers 2,500 HP.", true),
        new("gainbuff", "Gaining buffs", CatBattle, [46], "You gain the effect of Fight or Flight.", true),
        new("gaindebuff", "Gaining debuffs", CatBattle, [47], "The striking dummy suffers the effect of Circle of Scorn.", true),
        new("losebuff", "Losing buffs", CatBattle, [48], "You lose the effect of Fight or Flight.", true),
        new("losedebuff", "Losing debuffs", CatBattle, [49], "The striking dummy recovers from the effect of Circle of Scorn.", true),
        new("battlesystem", "Battle system messages", CatBattle, [58], "You are defeated by the striking dummy.", true),

        // ---- Loot, crafting, gathering
        new("lootnotice", "Loot notices", CatLoot, [62], "A treasure coffer has been obtained. Cast your lot."),
        new("lootroll", "Loot rolls", CatLoot, [65], "Kai Moon rolls Need on the Ironworks Hammer. 87!"),
        new("progress", "Progress (EXP, levels)", CatLoot, [64], "You gain 12,500 experience points. / You attain level 91!"),
        new("crafting", "Crafting", CatLoot, [66], "You synthesize a Grade 8 Tincture of Strength."),
        new("gathering", "Gathering", CatLoot, [67], "You obtain 3 iron ore."),
        new("gatheringsystem", "Gathering system messages", CatLoot, [59], "You sense a mineral deposit nearby."),
        new("glamour", "Glamour notices", CatLoot, [54], "Glamours projected onto 2 items."),

        // ---- Announcements
        new("recruitment", "Party Finder recruitment notices", CatAnnouncements, [72], "[Recruitment] 3 parties are currently recruiting for duties you can join."),
        new("noviceinfo", "Novice Network joins/leaves", CatAnnouncements, [75], "Alys Rhen has joined the Novice Network."),
        new("fcannounce", "Free Company announcements", CatAnnouncements, [69], "Your free company has earned 500 company credits."),
        new("fclogin", "Free Company logins/logouts", CatAnnouncements, [70], "Alys Rhen has logged in."),
        new("pvpannounce", "PvP Team announcements", CatAnnouncements, [77], "Your PvP team has been registered for the match."),
        new("pvplogin", "PvP Team logins/logouts", CatAnnouncements, [78], "Alys Rhen has logged out."),
        new("retainer", "Retainer sales", CatAnnouncements, [71], "The Hi-Potion you put up for sale in the Limsa Lominsa markets has sold for 1,200 gil."),
        new("npcdialogue", "NPC dialogue", CatAnnouncements, [61], "Momodi: Welcome to the Quicksand, adventurer!"),
        new("npcannounce", "NPC announcements", CatAnnouncements, [68], "Lyna: Hold the line! Reinforcements are coming!"),
        new("sign", "Target markers", CatAnnouncements, [73], "Kai Moon marks the striking dummy with Attack 1."),
        new("dice", "Dice rolls (/random)", CatAnnouncements, [74], "Random! Alys Rhen rolls a 42."),
        new("orchestrion", "Orchestrion", CatAnnouncements, [76], "Now playing: Answers."),
        new("alarm", "Alarms", CatAnnouncements, [55], "The alarm \"Fashion Report\" is going off!"),
        new("messagebook", "Message Book", CatAnnouncements, [79], "You have new messages in your message book."),

        // ---- System
        new("system", "System messages", CatSystem, [57], "You change to paladin. / Welcome to Gilgamesh."),
        new("error", "Error messages", CatSystem, [60], "Unable to execute command while occupied."),
        new("echo", "Echo (/echo, plugin messages)", CatSystem, [56], "[XIVChatHub] Loaded 412 lines of chat history from the game."),
        new("notice", "Notices", CatSystem, [3], "The server will undergo maintenance in 30 minutes."),
        new("urgent", "Urgent messages", CatSystem, [2], "An important announcement from the server."),
        new("debug", "Debug", CatSystem, [1], "(developer output)"),

        // ---- GM
        new("gm", "Game Master messages", CatGm, [80, 81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94],
            "[GM] Hello, this is a Game Master. Do you have a moment?"),
    ];

    private static readonly Dictionary<int, ChatKind> ById = BuildIndex();

    private static Dictionary<int, ChatKind> BuildIndex()
    {
        var d = new Dictionary<int, ChatKind>();
        foreach (var k in All)
            foreach (var id in k.Ids)
                d[id] = k;
        return d;
    }

    /// <summary>The kind for a LogKind id, or null for types not in the catalogue.</summary>
    public static ChatKind? ForType(int logKind) => ById.GetValueOrDefault(logKind);

    public static IEnumerable<string> DefaultHiddenKeys => All.Where(k => k.HiddenByDefault).Select(k => k.Key);
}
