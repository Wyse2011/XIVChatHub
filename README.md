# XIVChatHub

A Discord-style chat window for Final Fantasy XIV (Dalamud plugin).

## Install

In game, open `/xlsettings` → **Experimental** → **Custom Plugin Repositories**, add this URL, tick **Enabled**, and save:

```
https://github.com/Wyse2011/XIVChatHub/releases/latest/download/repo.json
```

Then open `/xlplugins`, search for **XIVChatHub** and click **Install**. Updates arrive automatically.

---

## What it does

- **Discord-style layout:** channels down the left (ALL, Say, Party, FC, linkshells…). Below them are your **whispers**, which pulse and shake when someone messages you, and **pads**, which follow a group of people across every channel.
- **Your look:** every colour is editable, with presets, custom colours and outlines for specific people, outlined text, a text size setting, and a bold channel header.
- **Chat alerts:** your name or any words you choose get highlighted, with a sound.
- **Write long posts:** the message box grows as you type (Shift+Enter for a new paragraph). Long posts split into numbered parts, and each Enter sends the next one.
- **Works in GPose:** chats that can't be sent in GPose (tells by default) are greyed out; the rest work as normal.
- **Smarter typing:** spell check, `/` command suggestions (game, emotes you've unlocked, plugins), a Command Guide, and auto-translate (Tab).
- **Control what you see:** filter the ALL feed by chat type, mute channels or people, and your own messages never notify you.

**Commands:** `/xivchathub` (or `/chathub`) toggles the window. Add `help`, `config`, `guide`, `plugins`, `lock` / `unlock`, or `reload` for those options. New here? Click **Help** (?) at the bottom left.

## Building

Requires the .NET 10 SDK and XIVLauncher (for Dalamud's files).

```
cd XIVChatHub
dotnet build -c Release
```

Pushing to `main` builds and publishes a release automatically (see `.github/workflows/release.yml`).

## Credits

Inspired by Discord, Chat 2, Chat Alerts, Snooper and Inkwell. The spell-check dictionary is from [SymSpell](https://github.com/wolfgarbe/SymSpell) (MIT); see `THIRD_PARTY_NOTICES.md`.
