using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace XIVChatHub;

/// <summary>
/// "How do I…?" help: short, task-focused topics with buttons that jump to the right setting.
/// Opens by itself the first time the plugin loads.
/// </summary>
public sealed class HelpWindow : Window
{
    private readonly Plugin plugin;
    private int topic;

    private readonly (string Title, Action Draw)[] topics;

    public HelpWindow(Plugin plugin) : base("XIVChatHub · Help###XIVChatHubHelp")
    {
        this.plugin = plugin;
        Size = new Vector2(720, 520);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(520, 360), MaximumSize = new Vector2(2000, 2000) };

        topics =
        [
            ("Getting started", GettingStarted),
            ("Name colours", NameColours),
            ("Text & theme", TextAndTheme),
            ("Whispers", Whispers),
            ("Pads", Pads),
            ("Long posts", LongPosts),
            ("Chat alerts", Alerts),
            ("Commands & auto-translate", Commands),
            ("The ALL feed & muting", AllFeed),
            ("GPose", Gpose),
            ("Links & items", LinksAndItems),
            ("Battle log & feeds", BattleAndFeeds),
            ("Keys & controller", KeysAndController),
            ("Notebook", Notebook),
            ("Writing & scenes", WritingAndScenes),
            ("Staying on top of chat", StayingOnTop),
        ];
    }

    private Configuration C => plugin.Config;
    private Theme T => plugin.Config.Theme;

    public void OpenTopic(int index)
    {
        topic = Math.Clamp(index, 0, topics.Length - 1);
        IsOpen = true;
    }

    public override void Draw()
    {
        var listW = 200f;
        if (ImGui.BeginChild("##helptopics", new Vector2(listW, 0), true))
        {
            for (var i = 0; i < topics.Length; i++)
                if (ImGui.Selectable(topics[i].Title, i == topic))
                    topic = i;
        }
        ImGui.EndChild();

        ImGui.SameLine();
        if (ImGui.BeginChild("##helpbody", Vector2.Zero, true))
        {
            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(T.ActionButton, topics[topic].Title);
            ImGui.Separator();
            ImGui.Spacing();
            topics[topic].Draw();
            ImGui.PopTextWrapPos();
        }
        ImGui.EndChild();
    }

    // ------------------------------------------------------------------ small helpers

    private static void P(string text)
    {
        ImGui.TextWrapped(text);
        ImGui.Spacing();
    }

    private void Head(string text)
    {
        ImGui.Spacing();
        ImGui.TextColored(T.HeaderText, text);
    }

    private static void Steps(params string[] steps)
    {
        for (var i = 0; i < steps.Length; i++)
        {
            ImGui.TextDisabled($"{i + 1}.");
            ImGui.SameLine();
            ImGui.TextWrapped(steps[i]);
        }
        ImGui.Spacing();
    }

    private static void Bullets(params string[] items)
    {
        foreach (var item in items)
        {
            ImGui.Bullet();
            ImGui.TextWrapped(item);
        }
        ImGui.Spacing();
    }

    private bool Button(string label)
    {
        var clicked = ImGui.Button(label);
        ImGui.SameLine();
        return clicked;
    }

    private void EndButtons() => ImGui.NewLine();

    private void OpenSettings(SettingsWindow.Tab tab) => plugin.SettingsWindow.OpenTab(tab);

    // ------------------------------------------------------------------ topics

    private void LinksAndItems()
    {
        P("Links in chat work like the game's: items, names, map flags, Party Finder listings, quests and plugin links.");
        Head("Using links");
        Bullets(
            "Hover an item: the game's own item tooltip (with other plugins' extra rows). Holding Alt makes the chat see-through behind it.",
            "Click an item: Link in chat, Search for item, Try On, its recipe, recipes that use it, Universalis / Garland Tools / Teamcraft.",
            "Click a name: Send Tell, Tell from ALL, Target / Examine / Adventurer Plate (when they're nearby), Lodestone.",
            "Click a map flag to open the map there; a Party Finder link opens the listing; a quest opens your Journal; plugin links run.",
            "Web links open in your browser (Shift+click copies).");
        Head("Linking items into your messages");
        Bullets(
            "Right-click an item in your inventory → Link (like normal), or click an item in chat → Link in chat.",
            "It shows as «Item Name» in your box and goes out as a real item link.",
            "Change the words inside « » and it's sent as plain text instead.");
    }

    private void BattleAndFeeds()
    {
        Head("Battle log");
        Bullets(
            "The Battle button on the rail is the game's battle log (appears once there's a fight).",
            "Pick Who (You, Party, Pets, Alliance, Others, Enemies, NPCs) and What (Damage, Healing, Buffs…) at the top.",
            "A line shows if someone you ticked did it, or had it done to them.");
        Head("Feeds");
        Bullets(
            "Right-click ALL → New feed: your own ALL with its own filters (like the game's extra log tabs).",
            "Right-click a feed to choose what it shows, rename it, recolour it or delete it.",
            "Typing in a feed sends to your game channel, just like ALL.");
    }

    private void KeysAndController()
    {
        Head("Keys");
        Bullets(
            "Enter: start typing. Enter again sends and leaves the box (Enter on an empty box just leaves).",
            "Up / Down in an empty box: your last 10 sent lines.",
            "Page Up / Page Down: scroll the chat. Ctrl+Home / Ctrl+End: top / newest.",
            "Ctrl+Tab / Ctrl+Shift+Tab (while typing): next / previous chat on the rail.",
            "Alt+Up / Alt+Down (typing in ALL): change the game channel ALL sends to. The button left of the box does the same.",
            "The game's chat keys work while typing in ALL: Alt+S Say, Alt+P Party, Alt+F FC, Alt+C Alliance, Alt+Y Yell, Alt+H Shout, Alt+L / Alt+Shift+L Linkshells: for just your next message.",
            "Alt+R: reply to your last tell; press again to go through the people you've talked to.",
            "Map open while typing: Ctrl+Right-click a spot to put a flag link in your message.",
            "/chatlog name, time, fontsize and call also change XIVChatHub's matching settings.",
            "Tab: auto-translate. /s, /p, /fc… on their own: switch channel. /cl: clear the chat.");
        Head("Controller");
        Bullets(
            "Put these on a hotbar as macros: /xivchathub next, /xivchathub prev (switch chats), /xivchathub type (start typing).",
            "With Dalamud's gamepad navigation on (Dalamud Settings), you can move between buttons with the d-pad.");
    }

    private void WritingAndScenes()
    {
        Bullets(
            "\"Speech\", *actions* and ((OOC)) get their own colours (Settings → Appearance).",
            "Right-click a message → Reply (quote it): quotes it in your box and answers in the same channel.",
            "Right-click a name → Note about…: only you see it, when you hover their name.",
            "Save a scene: the save icon at the top right of the messages (or /xivchathub log) writes a text file and a web page of what's on screen.",
            "A word count shows while you write longer posts.",
            "Notebook lines can have blanks: {target}, {targetfirst}, {me}, {mefirst}.",
            "Right-click any chat on the rail → Pop out, to keep it in its own window.",
            "Saved drafts (page icon, top right of the messages): keep unfinished posts for later, several per chat.",
            "Ctrl+1…9 while typing: the lines of your pinned Notebook notes.");
    }

    private void StayingOnTop()
    {
        Bullets(
            "A red \"New\" line shows where you left off in each chat; \"Jump to new messages\" takes you there.",
            "Search (Ctrl+F or the magnifier): this chat, or tick All chats.",
            "Pin a message (right-click → Pin message); the pin icon lists them.",
            "Drag over messages to highlight text, across as many messages as you like (drag past the edge to scroll); Ctrl+C (or right-click → Copy selected text) copies it, with names and times when it covers several.",
            "Back after 2+ minutes away from the game? A line sums up the tells and alerts you missed; click one to go there.",
            "Lines between days; hover any time for the full date. Linkshells show their real names.",
            "Easier reading: Settings → Appearance has Atkinson Hyperlegible and OpenDyslexic fonts and a High contrast theme.",
            "Tabbed out? The game's taskbar button flashes for tells and alert words.",
            "Do Not Disturb (moon button, or /xivchathub dnd): no sounds, pop-ups or flashing. Right-click it to let tells or alerts through, or to answer tells automatically.",
            "Gil-seller spam is hidden; block words or people in Settings → General. Repeated lines show once with ×N.",
            "Type /t and part of a name: people you know pop up, spelled right with their world.");
    }

    private void Notebook()
    {
        P("The Notebook (button under Command Guide) keeps your own notes: triggers, partner notes, commands you reuse.");
        Bullets(
            "File notes under a heading, like a partner's name. Pin the ones you use most.",
            "Click Edit to write; one thing per line; \"# Heading\" makes a heading.",
            "Click any line to put it in your message box; lines starting with / get a play button that sends them.",
            "Pinned notes' lines become Ctrl+1…9 while you type (first nine; headings skipped).");
    }

    private void GettingStarted()
    {
        P("XIVChatHub is a Discord-style chat window. Channels are on the left, the chat is in the middle, " +
          "and you type at the bottom.");
        Head("The basics");
        Bullets(
            "Click a channel on the left (ALL, Say, Party, FC…) to read it. ALL shows everything.",
            "Type at the bottom and press Enter. Each channel sends to itself: in Party, \"hi\" goes to party chat.",
            "Pressing Enter or / in game puts your cursor here, so you can type straight away.",
            "The strip at the bottom left has Move (drag it to move the window), Lock, Settings, Help and Close.",
            "Drag the channel bar's right edge to make it wider (it then shows names) or narrower.",
            "Reopen the window any time with /xivchathub.");
        Head("Replace the game's chat");
        P("You can hide the game's own chat window while XIVChatHub is open.");
        if (Button(C.HideVanillaChat ? "Show the game's chat again" : "Hide the game's chat"))
        {
            C.HideVanillaChat = !C.HideVanillaChat;
            C.Save();
        }
        if (Button("Open settings"))
            OpenSettings(SettingsWindow.Tab.General);
        EndButtons();
    }

    private void NameColours()
    {
        P("Give people you talk to a lot their own colour. It shows on their name in every channel and in tells.");
        Head("Colour someone");
        Steps(
            "Right-click their name in chat (or their whisper button).",
            "Choose \"Colour for [name]\" and pick a colour. The preview shows how it'll look.",
            "Optional: tick Outline and pick an outline colour, such as black, so it's readable on any background.");
        Head("Options for each person");
        Bullets(
            "Colour their messages too: their text in Say, Party and so on uses their colour.",
            "Colour the text of their tells too: off by default, so tells keep the tell colour.",
            "Colour their whisper button: their button on the left uses their colour.",
            "Match this name on any world: for people who visit other worlds.");
        Head("Yourself");
        P("You can colour your own name the same way: right-click your name on one of your messages.");
        if (Button("Open People settings"))
            OpenSettings(SettingsWindow.Tab.People);
        EndButtons();
    }

    private void TextAndTheme()
    {
        P("Everything is in Settings → Appearance.");
        Bullets(
            "Theme presets: Discord Dark, Discord Light, Midnight, and Eorzea (see-through).",
            "Every colour can be changed: backgrounds, text, timestamps, buttons, badges. Lower the alpha for a see-through window.",
            "Channel colours: right-click a channel on the left → Colour.",
            "Text size, and the size of the bold channel header at the top.",
            "Text style: one click for white text with a black outline, readable on any background.",
            "Typing colour follows the channel you're sending to (Party is blue, and so on).");
        if (Button("Open Appearance"))
            OpenSettings(SettingsWindow.Tab.Appearance);
        if (Button("White text, black outline"))
        {
            T.UseSingleTextColor = true;
            T.SingleTextColor = new Vector4(1, 1, 1, 1);
            T.OutlineText = true;
            T.OutlineColor = new Vector4(0, 0, 0, 1);
            C.Save();
        }
        EndButtons();
    }

    private void Whispers()
    {
        P("Everyone who whispers you gets a button under the channels. New tells make it pulse and shake, with a sound.");
        Bullets(
            "Click a button to open the conversation and reply.",
            "+ New whisper (at the bottom of the list) starts one with anyone.",
            "Right-click a whisper button to Pin it (kept after restart), Move it, Mute it, set a Nickname, give it a Colour, or Close it.",
            "Drag whisper buttons to reorder them. New conversations always appear at the bottom.",
            "Choose what the buttons show (initials, first name, full name or nickname) in Appearance → Channel bar.");
        if (Button("Open Appearance"))
            OpenSettings(SettingsWindow.Tab.Appearance);
        EndButtons();
    }

    private void Pads()
    {
        P("A pad follows a group of people and shows everything they say in every channel: say, emotes, party, FC, linkshells and tells. " +
          "It's great for RP scenes or keeping an eye on friends.");
        Head("Make a pad");
        Steps(
            "Target someone, then click New pad at the bottom of the channel bar. They're added, and the pad is named after them.",
            "Or right-click anyone's name in chat → \"Add [name] to a pad\" → New pad with them.");
        Head("In a pad");
        Bullets(
            "+ Target adds who you're targeting. + Me adds you. + By name adds someone who isn't nearby.",
            "Follow target also shows whoever you have targeted right now.",
            "My lines includes what you say, and tells you send them.",
            "People show as tags. Click a tag to remove that person.",
            "Send: choose where typing in this pad goes (Say, Party, FC, Emote, or a tell to someone in it).",
            "Alerts: the pad blinks and/or plays a sound when someone in it posts.",
            "Right-click a pad on the left to rename it, change its colour, move it or delete it.");
        if (Button("Create a pad now"))
        {
            var pad = plugin.Pads.Create();
            plugin.Store.Select(ViewKey.OfPad(pad.Id));
            plugin.ChatWindow.IsOpen = true;
        }
        EndButtons();
    }

    private void LongPosts()
    {
        P("Write as much as you like. The message box grows as you type.");
        Bullets(
            "Shift+Enter (or Ctrl+Enter) starts a new paragraph. Enter sends.",
            "If your post is longer than one chat message, a bar above the box says how many parts it'll be sent in. Hover the bar to preview them.",
            "Press Enter to send part 1. What's left stays in the box. Press Enter again for each next part.",
            "Each paragraph is its own part. Long paragraphs are split at sentence ends.",
            "Parts are numbered (1/3), (2/3)… You can turn that off in settings.",
            "Discard the rest cancels the remaining parts.");
        if (Button("Open settings"))
            OpenSettings(SettingsWindow.Tab.General);
        EndButtons();
    }

    private void Alerts()
    {
        P("Get a highlight and a sound when someone says your name or any word you care about.");
        Bullets(
            "Your name is watched by default (first name and full name). You can add nicknames.",
            "Add your own alerts: words or phrases, which channels to watch, a colour, and a sound (a game sound or your own .wav/.mp3).",
            "Matching messages are highlighted, and the channel shows an @ badge, even if it's muted.",
            "The Try it box shows what would trigger an alert.");
        if (Button("Open Alerts"))
            OpenSettings(SettingsWindow.Tab.Alerts);
        EndButtons();
    }

    private void Commands()
    {
        Head("Slash commands");
        Bullets(
            "Type / and a list of commands appears: chat channels, emotes you've unlocked, plugin commands and game commands.",
            "Tab / Shift+Tab move through the list. Enter or a click uses it. Esc hides it.",
            "The Command Guide (button at the bottom left) lists everything by category, with how to use each one. Click one to put it in your message.");
        if (Button("Open Command Guide"))
            plugin.GuideWindow.IsOpen = true;
        EndButtons();
        Head("Auto-translate");
        Bullets(
            "Press Tab in the message box (or click the translate button at its end) to open the game's auto-translate phrases.",
            "Pick a phrase. Other players see it in their own language.");
    }

    private void AllFeed()
    {
        Bullets(
            "ALL shows everything. Choose which kinds of lines appear there in Settings → ALL feed (each one has an example).",
            "Quick way: right-click any line in ALL → Hide this type from ALL.",
            "Hide lines that contain… removes specific messages, like \"You change to\" for job changes.",
            "Mute a channel or person (right-click it → Mute notifications) to stop its unread badge.",
            "Your own messages never notify you.");
        if (Button("Open ALL feed settings"))
            OpenSettings(SettingsWindow.Tab.AllFeed);
        EndButtons();
    }

    private void Gpose()
    {
        P("XIVChatHub stays on screen in GPose. Chats that can't be sent there (tells by default) are greyed out " +
          "and their message box is locked. You can still read them.");
        Bullets(
            "Change which chats work in GPose in Settings → General → GPose.",
            "You can also hide XIVChatHub in GPose, for clean screenshots.");
        if (Button("Open GPose settings"))
            OpenSettings(SettingsWindow.Tab.General);
        EndButtons();
    }
}
