# Subtitle Overlay (Windows 10/11)

Floating subtitles that follow the real playback position of your movie player.
SRT, ASS/SSA, VTT; UTF-8, UTF-16 and old ANSI files.

## Get the .exe (pick one)
**A. Easiest, no install:** create a free GitHub account, make a new repository, upload this whole folder
(drag and drop), open the *Actions* tab, run "Build Windows exe", and download `SubtitleOverlay-win-x64`
(a single `SubtitleOverlay.exe`, runs without installing anything; just double-click).
**B. On your PC:** install the free ".NET 8 SDK", double-click `build.bat`; the exe appears in `out\`.

## Players that really are synchronized
| Player | How | One-time setup |
|---|---|---|
| VLC | its web interface (status.json) | Preferences > All > Interfaces > Main interfaces: tick Web; Lua > set HTTP password; enter it in the app |
| MPC-HC / MPC-BE | its web interface | Options > Player > Web Interface: Listen on port 13579 |
| mpv | IPC pipe | add `input-ipc-server=\\.\pipe\mpv-subs` to mpv.conf |
| Media Player, Movies & TV, Chrome/Edge | Windows media session | none; only works if the player/site publishes a timeline (YouTube does; many others don't) |
| Anything else | Manual mode (type the time, press Run) | keeps time itself; doesn't notice pause/seek |

Pause, seek, rewind and speed changes are followed within ~0.25 s.
Hotkeys: Ctrl+Alt+H hide/show, Ctrl+Alt+Left/Right delay -/+ 0.5 s.

## Limits
No universal playback API exists, so players not listed cannot be followed automatically.
Exclusive-fullscreen mode can hide any overlay; use borderless/windowed fullscreen.
Overlay appears on the primary monitor. Fonts: outline is drawn, ASS styles/positions are ignored (only bold/italic/underline/color).
