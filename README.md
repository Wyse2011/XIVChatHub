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
- **People colours:** give friends their own colour. It shows on their name in *every* channel
  (Say, Party, FC…), and optionally on their message text and whisper button. Right-click
  a name → **Colour for…**, or manage the list in Settings → People.
- **Text size:** a slider from 10 to 40 px (plus Smaller/Larger buttons) for messages, the header
  and the message box. The font is rebuilt at that size, so it stays sharp instead of being scaled.
- **Spell check:** misspelled words get a red squiggle as you type. Right-click one for
  suggestions, **Add to dictionary**, or **Ignore**. It uses an 83k-word English dictionary plus
  chat slang, FFXIV terms, and names from the game's own data (places, jobs, worlds, duties,
  items, NPCs, mounts, minions), and it learns the names of people it sees in chat.
  Slash commands, `<t>` placeholders, links and ALL-CAPS abbreviations are skipped.
- You can optionally hide the game's own chat log while XIVChatHub is open (Settings).

Commands: `/xivchathub` toggles the window, `/xivchathub config` opens settings and
`/xivchathub tell First Last@World` opens a whisper tab and `/xivchathub reload` re-reads the game's
chat history. `/chathub` works as a short alias.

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
- When the vanilla chat is hidden, the game still owns the Enter key, so click XIVChatHub's input to
  type. A keybind that focuses XIVChatHub's input would be a good next feature.
- Sending goes through the game's own chat-box handler (`UIModule.ProcessChatBoxEntry`), so it
  works the same way as typing into the vanilla box: same channels, same commands, same limits.

## Code map

| File | What it does |
|---|---|
| `Plugin.cs` | Entry point: services, `/xivchathub`, chat capture, hiding/restoring vanilla chat |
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
