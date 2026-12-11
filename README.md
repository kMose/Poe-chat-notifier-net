# PoE Chat Notifier

Plays a sound when Path of Exile chat matches a rule, so you don't miss guild chat while
playing fullscreen. Lives in the system tray.

## Install

1. Download `poe-chat-notifier-v1.0.0.zip` from [Releases](../../releases/latest).
2. Extract it anywhere. You can run it straight from a OneDrive or Dropbox folder.
3. Run `poe-chat-notifier.exe`.

Nothing to install. It needs .NET Framework 4.8, which is already on Windows 10 and 11.

## Use

On first run it finds your PoE log and creates one rule, **Guild chat**, that beeps on every
guild message. Close the window and it stays in the tray.

- **Add rule** — pick keywords, a channel, and optionally who sent it.
- **My character(s)** in Advanced options — your own messages never beep.
- **Mute for** — 5, 15 or 30 minutes, 1, 2, 4 or 6 hours. Available in the tray menu and
  on the status bar.
- **Theme** in Advanced options — Sand, Slate, Night or Ember.

Right-click the tray icon for settings, mute, and exit.

## Build

Needs Windows only.

```powershell
powershell -ExecutionPolicy Bypass -File build\build.ps1          # -> bin\poe-chat-notifier.exe
powershell -ExecutionPolicy Bypass -File build\build.ps1 -Test    # run the tests
```

## Notes

- It reads `Client.txt` without locking it, so the game is never blocked.
- Rules are stored in `poe-chat-notifier.toml` next to the exe, and you can edit it by hand.
- MIT licensed.
