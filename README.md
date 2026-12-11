# PoE Chat Notifier

A tray-resident Windows utility that tails the Path of Exile chat log and plays a sound when
a line matches one of your rules. Never miss guild chat while playing fullscreen.

A from-scratch .NET port of a Rust desktop app of the same name. Lightweight by design: a single sub-200 KB executable, no installer, no runtime to download.

---

## Why this stack

The original app was written in **Rust**. This port is
**C# / .NET Framework 4.8 / WinForms**, chosen against the two hard requirements —
*super-low overhead* and *a real tray app*:

| Requirement | How it is met here | Verified |
|---|---|---|
| Super-low install | **One 105 KB `.exe`**. No .NET SDK, no NuGet, no runtime install — .NET Framework 4.8 ships with Windows 10/11. | exe size measured |
| Tray-resident | Settings window hidden with Win32 `ShowWindow(SW_HIDE)`; the tray host window is never shown at all, so nothing appears in alt-tab. | verified 0 alt-tab windows |
| Low memory | **~29 MB private working set** idle, **0.36 s CPU over 13 s** uptime. | measured live |
| No runtime deps | WAV via `winmm.waveOut`; MP3 via `wmvcore` (both inbox Windows DLLs). | `winmm.dll` + `wmvcore.dll` loaded |
| Never lock the game's log | Opened read-only with **full sharing** (`ReadWrite \| Delete`). | game can write while tailing |

## Build

```powershell
powershell -ExecutionPolicy Bypass -File build\build.ps1          # -> bin\poe-chat-notifier.exe
powershell -ExecutionPolicy Bypass -File build\build.ps1 -Release # optimised
powershell -ExecutionPolicy Bypass -File build\build.ps1 -Test    # build + run the test suite
```

Requires Windows with the .NET Framework (present on every Windows 10/11 machine).
No downloads, no restore step.

`bin\` ends up with exactly what ships:

```
poe-chat-notifier.exe    105 KB   the app
default_sound.wav        ~74 KB   copied from assets\default_sound.wav
poe-chat-notifier.toml           created beside the exe on first run
```

## Run

Double-click `poe-chat-notifier.exe`. On first run it detects your PoE log (standalone, Steam
and extra Steam libraries), creates a single default rule called **"Guild chat"** that matches
**every** guild message (no keyword needed), and opens the settings window. Close the window and it
stays in the tray. Edit or add rules when you want to narrow it down to particular words or
channels.

Tray menu: **Settings**, **Start/Stop watching**, **Unmute now** (while muted), **Mute for** (a
submenu: 5, 15, 30 minutes, 1, 2, 4, 6 hours), **Test sound**, **Exit**. The same durations are on
the settings window's status bar. Left-click the tray icon for settings.

![tray icon](src/app.ico)

> **Do not run it from a OneDrive/Dropbox folder.** `Shell_NotifyIcon` silently refuses to add
> the icon there. The app detects this and warns you. The original Rust build lived at
> `OneDrive\Desktop\Ahk chat notifier\...`, which is almost certainly why its tray icon was
> unreliable. Copy the `.exe` to something like `C:\Tools\PoeChatNotifier\`.

## Rules

Each rule is `keywords` + `channel` + optional `from_player`:

- **Keywords**: comma-separated, **whole-word**, **case-insensitive**, **OR**, **literal**
  (`a.b` is text, not a regex). A bare `*` matches everything.
- **From player**: blank = anyone; comma-separated; `*` wildcard (`Ben*`). Blank never matches a
  line where the client omitted the name for privacy — only an explicit `*` does.
- **Only the first matching rule in list order plays**; all matches are still logged.
- Two cooldowns apply: per-rule and global (default 1000 ms).
- **Mute mutes the sound only** — matching, the log and the channel counts keep working, and
  cooldowns are not advanced, so the first unmuted match is not swallowed.

## Muting and your own characters

**Mute for** is available in the tray menu (a nested submenu) and on the settings window status bar:
5, 15, 30 minutes, and 1, 2, 4 or 6 hours. Muting only silences sound: matching, the match log and
the channel counts keep working, and cooldowns are not advanced, so the first match after unmuting
is never swallowed. The deadline is stored in the config, so it survives a restart. While muted the
tray shows **Unmute now** and the submenu caption shows the time remaining.

**My character(s)** (Advanced options) is a comma-separated, case-insensitive list of your own
character names. Lines spoken by those characters are ignored completely: no rule fires, no sound
plays, and nothing is added to the match log. This is what stops a "match all" party rule from
pinging you every time you speak. A trailing `*` matches a prefix (`KarateKing*`). Your own lines
are still included in the channel census so the counts stay honest.
## The log contract

Implemented exactly as specified, including the traps:

- A payload starting with `": "` is **system**, never local (so `: NeverAloneItIn has joined the
  area.` is not chat from "NeverAloneItIn").
- Whisper direction is **localized and may be two words** (`@От кого Name:`), and a guild tag may
  follow it (`@Кому кого <$$HU$$> RF_L_kaland:`).
- `&` is guild, `#` global, `$` trade, `%` party, `@` whisper, bare `name:` local.
- The two opaque envelope tokens are never width-constrained.

### One addition, backed by a real log

This machine has a real `Client.txt` (56,513 lines). It showed that a bare `name: message`
payload is **usually engine output**, not local chat:

```
Tile hash: 1139181677
Doodad hash: 2393431363
[Art/Models/.../rig.ast] Bone: phys_skinned_L_wings_jntBnd_5 has no vertex influences
ALTERNATE TREE JEWEL: Applying mod ...
```

A naive parser counts those as play from a player called "Tile hash" — over 18,000 lines in one
session. Critically, **NPC dialogue parses identically and is real local chat**:

```
Piety: Ignorance brought you here, sister.
Merveil: I am so cold and lonely. Embrace me.
```

So the filter keys on the **speaker shape** (a name starts with a capital, a short lowercase NPC
alias like `ty`/`veil`, or a non-ASCII glyph; multi-word names have a capitalised final token) —
not on capitalisation alone. Result on the real log: ~4,783 genuine local/NPC lines and ~46,096
engine lines correctly excluded.

The census in the status bar (`guild=227 party=26 whisper=651 ...`) is the fastest way to confirm
your own log is being read at all.

## Tests

```powershell
powershell -ExecutionPolicy Bypass -File build\build.ps1 -Test
```

**179 assertions, 0 failures**, covering the parser table, the
keyword table, speaker globbing, tailer (partial lines, CRLF, truncation, replacement, non-ASCII,
non-blocking concurrent writes), priority order, both cooldowns, mute semantics, config
round-trip and legacy-config compatibility, and the bundled sound being real audio.

The real-log suite parses your actual `Client.txt` and asserts that guild (`&`) chat is present —
which settles an open question of the original specification: guild chat *does* appear in a live log (227 lines),
and tagged `%`/`#` lines occur both with and without a `<tag>`.

## Layout

```
src\
  LineParser.cs   log envelope + payload parsing (the correctness-critical file)
  Matching.cs     whole-word keyword matching, speaker globbing
  LogTailer.cs    byte-offset tailing, NTFS file-index replacement detection
  Notifier.cs     rules, priority, cooldowns, mute semantics, events + census
  Config.cs       TOML load/save (own minimal reader; no TOML lib in the Framework)
  Audio.cs        sound path resolution, WAV decode, winmm playback with per-sound volume
  Mp3Decoder.cs   MP3 -> PCM via wmvcore IWMSyncReader (inbox, no dependency)
  AppCore.cs      three threads: UI, watcher, audio
  MainWindow.cs   rule list, editor, match log, status bar
  TrayAndPicker.cs tray host, native Explorer file/folder pickers, generated icon
  Platform.cs     Win32 helpers, file logging (never stderr), log discovery, OneDrive warning
  Program.cs      entry point, single instance, first-run setup
tests\Tests.cs    the suite
assets\           default_sound.wav and its notes
tools\            rebuildable icon generator, fallback chime generator
```

## Known limitations

- **Rule row click** uses `FullRowSelect`, so anywhere on a row selects it — but the checkbox
  column still needs its own click to toggle enabled.
- No global (`#`) channel-number filtering; a `global` rule covers all channels.
- File and folder picking uses the real Windows Explorer dialogs. The original specification recorded that the
  native dialog aborted the *Rust* process; that failure does not reproduce in this build (verified:
  `OpenFileDialog`, `FolderBrowserDialog` and raw `IFileOpenDialog` all open, return and leave the
  process alive). Calls are still wrapped so a failure is a logged message, never a crash.
- The folder picker is a normal file dialog with an explicit `*.*` filter, not `FOS_PICKFOLDERS`.
  With `FOS_PICKFOLDERS` the shell rejects `SetFileTypes` and then shows "No items match your
  search" for folders that clearly contain files, so picking a folder means picking a file in it.
- PoE2 support uses the same parser; only PoE1 has been exercised against a real log.
