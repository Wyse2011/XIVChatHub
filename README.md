# XIVChatHub: Discord-style chat for FFXIV (Dalamud plugin)

XIVChatHub is a chat window laid out like Discord:

```
┌──────┬──────────────────────────────────────────────┐
│ ALL  │ # general   everything, in one place         │
│  S   ├──────────────────────────────────────────────┤
│  PT  │ [FC] Alys Rhen  19:04                        │
│  FC  │      anyone up for maps?                     │
│ LS1  │ [Tell] Kai Moon  19:05                       │
│ ──── │      hey!                                    │
│ (KM)◀ shakes + pulses orange/red, red badge "1"     │
│ ──── │                                              │
│  +   │ ┌──────────────────────────────────────────┐ │
│  ⚙   │ │ Message your active game channel…        │ │
└──────┴─┴──────────────────────────────────────────┴─┘
```

- **Channel rail on the left.** General (everything, selected by default), Say, Party and
  Free Company are always there. Shout, Yell, Alliance, Linkshells 1–8, Cross-world Linkshells 1–8,
  Novice Network, PvP Team and System show up once something is said in them. You can
  change that in settings.
- **Buttons work like Discord servers.** They're circles when idle and turn into rounded squares
  on hover or selection. A white pill on the left edge shows which one is selected, a small pill
  means unread, and red badges show unread counts.
- **Whispers stack up under the channels.** Each person who sends you a tell gets their own
  button with their initials. When a new tell comes in, the button **pulses orange/red and
  shakes**. It shakes again every 5 seconds until you open it. You also get a red badge, the
  `<se>` sound of your choice, and the window opens if it was closed.
- **Pads** (the third section, under whispers; inspired by Inkwell and Snooper): a pad follows a
  group of people and shows **everything they say in every channel** (say, emotes, yells, party,
  FC, linkshells, tells), including lines from before you added them, with channel tags. Your own
  lines and tells you send them are included too ("My lines").
  - **New pad** (bottom of the bar) creates one, adding your current target if you have one. Or
    right-click anyone in chat → *Add to a pad* → pick a pad or *New pad with them*.
  - In a pad: **+ Target**, **+ Me** (add yourself), **+ By name**, **Follow target** (also shows whoever you're targeting,
    like Snooper), and **My lines**. People appear as tags in their colour; click one to remove
    them.
  - **Send:** each pad has its own send-to (Say, Party, FC, Emote, linkshells…, or a tell to
    anyone in the pad), so typing in a pad goes where you want.
  - **Alerts per pad:** the pad's button blinks with an unread count, and/or plays a `<se.#>`
    sound, when someone in it posts. By default this only happens when you're not looking at it.
  - Right-click a pad to rename it, change its colour, move it, mark it read or delete it. Pads and
    their people are saved; the chat they show is from this session.
- **Reorder whispers:** drag a whisper button onto another to take its place, or right-click →
  Move (up, down, to the top, to the bottom). New conversations always appear at the bottom.
  Pinned conversations remember their order after a restart.
- **Typing goes to the selected channel.** In #party, "hi" sends `/p hi`. In a whisper tab it
  sends `/tell Name@World hi`. In General it goes to whatever channel the game currently has
  active. Anything starting with `/` is sent exactly as typed, so emotes, `/gs`, macros and so on
  all work.
- Click a name to open a whisper with that person. Right-click a message to copy it or whisper
  the sender. Right-click a whisper button to **Pin** it (it stays after restart) or **Close** it.
  Use the **+** button to start a whisper with someone new.
- **Picks up your existing chat.** When XIVChatHub loads (including after an update or a reload),
  it reads everything the game's chat log is already holding and sorts it into channels and
  whisper tabs. These lines don't count as unread and don't trigger alerts. Use
  `/xivchathub reload`, or the button in settings, to re-read the history at any time.
- **Every colour is yours to change** (Settings → Appearance): backgrounds, text, timestamps,
  the message box, rail buttons, badges, the whisper alert pulse, and each channel's colour. Lower
  the alpha for a see-through window. Presets: Discord Dark, Discord Light, Midnight, and Eorzea
  (see-through, closer to the game's style). You can also right-click any channel → Colour.
- **Outlined text** (Settings → Appearance → Text style): give all chat text (names, messages,
  timestamps, tags, the channel bar, controls and command list) an outline in any colour and
  thickness, and optionally use **one colour for all text** (people you've given a colour keep theirs). One click sets **white text with a
  black outline**, which is readable on any background. "Outline only" keeps your channel and
  people colours. The box you're typing in isn't outlined.
- **People colours:** give friends (or yourself) their own colour. Each person can also have their
  **own outline colour** (even with outlines off globally). The colour menu shows a live
  preview of how they'll look in chat, with the outline and your chat background. It shows on their name in
  *every* channel (Say, Party, FC…) and in tells (`You >> Them` uses your colour and theirs).
  Tell text stays your tell colour unless you tick "Colour the text of their tells too". Their
  message text in other channels and their whisper button can use it too. Right-click
  a name → **Colour for…**, or manage the list in Settings → People.
- **Typing colour follows the channel** (on by default; Settings → Appearance): what you type is
  white in Say, blue in Party, and so on, using your theme's channel colours. In a whisper it's the
  tell colour (or that person's colour). In ALL it matches the channel the game's chat is set to,
  and a command at the start (`/p `, `/fc `, `/l3 `, `/t `…) switches it to where the message
  will actually go.
- **Bold channel header:** the name of the chat you're in is shown large and bold at the top,
  in the game's own UI font and in that channel's colour (Party blue, FC teal, a pad's colour, a
  person's colour for whispers), with a note of where typing goes. Its size is automatic or
  set in Appearance → Text size.
- **Text size:** a slider from 10 to 40 px (plus Smaller/Larger buttons) for messages, the header
  and the message box. The font is rebuilt at that size, so it stays sharp instead of being scaled.
- **Spell check:** misspelled words get a red squiggle as you type. Right-click one for
  suggestions, **Add to dictionary**, or **Ignore**. It uses an 83k-word English dictionary plus
  chat slang, FFXIV terms, and names from the game's own data (places, jobs, worlds, duties,
  items, NPCs, mounts, minions), and it learns the names of people it sees in chat.
  Slash commands, `<t>` placeholders, links and ALL-CAPS abbreviations are skipped.
- **Your own messages never notify.** Lines you send in Say, Party, FC and so on (including
  `/fc …` typed from any tab) don't count as unread, and sending a message in a channel (or
  replying to a whisper) marks it as read. Your lines are recognised even when the game shows your
  name abbreviated, and they're shown with your full name (so your own colour applies).
- **Chat alerts** (Settings → **Alerts**), like the Chat Alerts plugin:
  - **Your name:** first, last and/or full name plus any nicknames. On by default.
  - **Your own alerts:** words or phrases (comma-separated), or a regex. Options for whole words
    only, match case, which channels to watch (including tells), and ignoring your own messages.
  - **Highlight:** matching messages get a Discord-mention style tint with a coloured bar, and the
    matched words light up in the alert's colour. You can choose message, words, or both.
  - **Sound:** any of the game's 16 `<se.#>` chat sounds (it previews as you choose), or your
    own **.wav / .mp3** file (Browse…, with volume), or none. There's also an optional pop-up
    notification.
  - The channel button shows an **@ badge**, even when the channel is muted.
  - A **Try it** box shows which alert a test message would trigger.
- **Enter and `/` type in XIVChatHub.** Whenever XIVChatHub is open (or the game's chat is
  hidden), pressing Enter, `/` or your reply key puts your cursor in XIVChatHub's message box
  instead of the game's. It opens the window if it's closed, and anything already typed (like
  the `/`) carries over.
- **Command autocomplete:** type `/` and a list pops up above the message box. It includes the
  chat-channel commands (`/s`, `/p`, `/fc`, `/t`, `/l1`, `/cwl1`…), **the emotes your character has
  unlocked** (`/sit`, `/laugh`… while locked ones like `/balldance` stay hidden until you get
  them, and the list updates as soon as you unlock one), every command registered by every
  installed plugin (with the plugin's real name, read from Dalamud, and its help text), and the
  game's other commands. `/` alone
  lists everything; `/pe` narrows it to `/penumbra` from Penumbra. **Tab / Shift+Tab** (or
  **Up/Down**) move through the list, **Enter** or a click uses the highlighted one, the mouse
  wheel scrolls, and **Esc** hides it. Plugin commands without help text show
  the plugin's own description. Typing part of a plugin's *name* also finds its commands
  (`/simple` → Simple Tweaks).
- **Auto-translate**, like the game's Tab menu: press **Tab** in the message box (when no command
  list is showing) or click the translate button at its right end. Pick a category (Greetings,
  Questions, Answers, Trade, Tactics, Roles, Jobs, Places…; the same ones as the game) and a phrase,
  or search all phrases at once. Phrases go into your message between the game's green/red arrows
  and are sent as **real auto-translate**, so every player sees them in their own language. Phrases
  in messages you receive are shown in the auto-translate colour (green by default; change it in
  the theme). Spell check ignores them.
- **Command Guide** (the book button pinned above Move/Lock/Settings/Close, or
  `/xivchathub guide`): one place for everything you can type, in tabs. **Chat** (`/s`, `/p`,
  `/tell`…), **Emotes** (the ones you've unlocked), **Plugins** (by plugin), **Game** (every
  other game command), and **Text tags** (`<t>` your target, `<me>`, `<flag>`, `<pos>`, `<1>`–`<8>`,
  `<se.1>`–`<se.16>`…). Hover any item for how to use it (e.g. `/emote` needs text after it).
  Click to put it in the message box: a command goes at the front ("hello" becomes "/p hello"),
  and a tag is added at the end. The search box looks through every tab at once.
- **Plugins & commands** (Settings tab, or `/xivchathub plugins`): every installed plugin
  (Dalamud included, e.g. `/xlsettings`, `/xlplugins`), what it does, author and version, all
  its commands with descriptions, and **Open** / **Settings** buttons for plugins that have
  windows. Plugins that are installed but not running are listed too. There's a filter box to
  search by plugin, command or description.
- **Mute notifications** for any channel or person: right-click → **Mute notifications**, or use
  Settings → General → Notifications. Muted channels don't show unread badges. Muted people don't
  badge, shake, play a sound, or pop the window open. Muted buttons are dimmed and marked.
- **Choose what's in ALL** (Settings → **ALL feed**): a switch for every kind of line the game
  makes. That covers each chat channel, emotes, battle (damage, healing, buffs…), loot and
  crafting, Party Finder recruitment notices, FC logins, retainer sales, dice, system and error
  messages, GM messages, and more. Each one shows a made-up **example line** and the **latest
  real line** of that type from this session, so you know what you're switching. Battle lines are
  hidden by default. **Hide lines that contain…** handles one-off messages inside a broad type
  (e.g. "You change to" for job changes, which the game sends as ordinary System messages).
  You can also right-click any line in ALL → **Hide this type from ALL**.
- **Resizable channel bar:** drag its right edge, or use Settings → Appearance → Channel bar
  (double-click the edge to flip between narrow and wide). Narrow shows the Discord-server-style
  icons; at 110 px and wider it shows named rows: ALL, Say, Party, Free Company, Linkshell 1…
  **Whisper buttons** can show initials, first name, full name, or a **nickname** you set
  (right-click a whisper button → Nickname). Names that don't fit are shortened with "…".
- **No title bar.** The window controls live in a strip pinned to the **bottom-left** corner,
  under the channel bar: **Move** (drag it to reposition the window), **Lock** (no moving or
  resizing; also in Settings → General or `/xivchathub lock` / `unlock`), **Settings**, and
  **Close** (reopen with `/xivchathub`). Resize from the window's edges. The channels and whispers
  above the strip scroll if there are too many to fit.
- You can optionally hide the game's own chat log while XIVChatHub is open (Settings).

Commands: `/xivchathub` toggles the window, `/xivchathub config` opens settings and
`/xivchathub tell First Last@World` opens a whisper tab, `/xivchathub reload` re-reads the game's
chat history, `/xivchathub commands` lists the slash commands found for autocomplete, and `/xivchathub lock` /
`unlock` locks the window in place. `/chathub` works as a short alias.

## Building

Requirements: the .NET 10 SDK, plus XIVLauncher run at least once so Dalamud's DLLs are on disk.

```
cd XIVChatHub
dotnet build -c Release
```

The project finds Dalamud automatically in `%AppData%\XIVLauncher\addon\Hooks\dev\` (Windows) or
`~/.xlcore/dalamud/Hooks/dev/` (Linux/XLCore). If yours is somewhere else, add
`-p:DalamudLibPath=C:\path\to\Hooks\dev\` to the build command.

The build output in `XIVChatHub/bin/Release/` contains `XIVChatHub.dll` and `XIVChatHub.json`.

## Loading it in game (dev plugin)

1. In game, type `/xlsettings`, go to **Experimental** and add the full path to
   `XIVChatHub\bin\Release\XIVChatHub.dll` under **Dev Plugin Locations**. Then save.
2. Type `/xlplugins`, go to **Dev Tools → Installed Dev Plugins** and enable **XIVChatHub**.
3. After you rebuild, toggle the plugin off and on (or turn on auto-reload) to pick up changes.

## Updating the repo from a downloaded zip

`update.ps1` takes the newest `XIVChatHub-source*.zip` from your Downloads folder (any `(1)`, `(2)`…
copy), extracts it over the repo, deletes all the downloaded copies, then commits and pushes:

```powershell
powershell -ExecutionPolicy Bypass -File D:\Dev\XIVChatHub\update.ps1 "What changed"
```

## Releases and installing in game

Every push to `main` runs `.github/workflows/release.yml` on GitHub Actions. It:

1. builds the plugin against the current live Dalamud
2. gives it version `0.1.<build number>.0` (change `VERSION_PREFIX` in the workflow for 0.2, 1.0, …)
3. publishes a GitHub Release with `latest.zip` (the plugin) and `repo.json` (a Dalamud repo feed)

Pushes that only change `.md` files don't make a release. You can also start one manually from the
repo's **Actions** tab (**Build & Release** → **Run workflow**).

**One-time setup in game:**

1. `/xlsettings` → **Experimental** → **Custom Plugin Repositories**, add
   `https://github.com/Wyse2011/XIVChatHub/releases/latest/download/repo.json`,
   tick **Enabled**, and save.
2. `/xlplugins` → **All Plugins** → search **XIVChatHub** → **Install**.

From then on, Dalamud checks for updates on game launch. You can also click
**Update** in `/xlplugins` to pick up a new release right away.

If you also have the dev-plugin version loaded, disable it, because both use the same internal name.

## Notes and known limits (v0.1)

- Targets **Dalamud API 15**, the live version as of December 2026. It was compiled against
  Dalamud 15.0.4.2.
- History comes from the game's own in-memory chat log: everything since you logged in, up to the
  game's own limit. XIVChatHub doesn't save chat to disk yet, so earlier sessions aren't
  included. Each channel keeps the newest 1,000 lines by default (General keeps 2,000). You can
  change this in settings.
- Messages are shown as plain text. Item links, map flags and party-finder links appear as their
  text but you can't click them yet.
- The plugin that owns each command comes from Dalamud's internal command list (the same one its
  plugin installer uses). If a future Dalamud changes that, XIVChatHub falls back to matching
  command and plugin names.
- Sending goes through the game's own chat-box handler (`UIModule.ProcessChatBoxEntry`), so it
  works the same way as typing into the vanilla box: same channels, same commands, same limits.

## Code map

| File | What it does |
|---|---|
| `Plugin.cs` | Entry point: services, `/xivchathub`, chat capture, hiding/restoring vanilla chat |
| `Alerts.cs` | Alert rules, the name alert, and the matching engine (whole-word, regex, channels) |
| `AlertSound.cs` | Plays game sounds or .wav/.mp3 files (Windows MCI) |
| `AutoTranslate.cs` | The game's auto-translate dictionary (Completion sheet) and sending it as real payloads |
| `CommandGuideWindow.cs` | The Command Guide window |
| `Pads.cs` | Pads: who's in them, follow-target, which lines they show, and their alerts |
| `CommandCatalog.cs` | Game + plugin slash commands for autocomplete |
| `ChatKinds.cs` | Every game chat type, grouped, with example lines (drives the ALL-feed filter) |
| `Channels.cs` | Rail channel definitions: names, short labels, colours, send prefixes, chat types |
| `ChatStore.cs` | Thread-safe message store, per-channel unread counts, whisper threads and alerts |
| `ChatWindow.cs` | The Discord-style UI: rail buttons (morph, pill, badge, shake), message list, input |
| `SettingsWindow.cs` | Settings UI (General, Appearance, People, Spelling tabs) |
| `Theme.cs` | All colours, the presets, and the per-person colour record |
| `TextFont.cs` | Builds the chat font at the chosen size |
| `SpellChecker.cs` | Dictionary loading, word splitting, checking and suggestions (no Dalamud dependencies) |
| `Resources/` | `en_words.txt` (SymSpell frequency list, MIT; see THIRD_PARTY_NOTICES.md), `extra_words.txt` (chat/FFXIV words, edit freely) |
| `ChatSender.cs` | Validates text and sends it through the game's chat box |
| `Configuration.cs` | Saved settings |
