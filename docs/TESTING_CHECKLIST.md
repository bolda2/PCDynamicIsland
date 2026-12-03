# Windows 11 testing checklist

**Nothing in this project has been run on Windows yet.** Tick these off on a real PC and record failures in PROJECT_HANDOFF.md section G.

## Build
- [ ] GitHub Actions run (or `Run-CI.ps1`): `build.log` has 0 errors, `test.log` all tests pass, installer + MSIX steps green
- [ ] `Build.bat` finishes and creates `artifacts\PCDynamicIsland-win-x64-*.zip`
- [ ] App ZIP unpacks and `PCDynamicIsland.exe` runs with no .NET installed

## Island basics
- [ ] Compact pill appears top-centre of the primary monitor, black, always on top
- [ ] Pill shows the idle dot when Spotify is closed (never fake track data)
- [ ] Click toggles expanded media view; hover expands (if enabled); auto-collapses after inactivity
- [ ] Island never steals keyboard focus (type in Notepad, hover/click island, keep typing)
- [ ] Island is absent from Alt+Tab and the taskbar
- [ ] Animations smooth; change *Animation speed* and *Island size* in Settings

## Spotify (desktop app and Microsoft Store version)
- [ ] Start playback -> island expands with artwork, title, artist, progress, then returns to compact
- [ ] Pause/resume updates icon, status text and visualizer state
- [ ] Next/Previous/Play-Pause buttons work; hotkeys Ctrl+Alt+Space/Left/Right work
- [ ] Click on progress bar seeks (note result if Spotify ignores seeking)
- [ ] Skip tracks quickly: artwork/colours always match the current song
- [ ] Close Spotify -> idle state; reopen -> reconnects without restarting the island
- [ ] Spotify ad: no crash, sensible text

## Theme / visualizer
- [ ] Border + progress bar + visualizer take the album colour; transition animates
- [ ] Dynamic Themes OFF -> chosen manual accent is used
- [ ] Visualizer reacts to real audio (play loud/quiet music); stays near-idle when paused
- [ ] CPU while playing + compact: record Task Manager value (target < 2%); RAM (target < 150 MB)

## Volume / devices
- [ ] Change volume with keyboard keys and the Windows slider -> island shows the *actual* percentage
- [ ] Mute/unmute shows muted icon
- [ ] Switch default output device -> notice with device name
- [ ] Plug/unplug headphones (jack or Bluetooth) -> connected/disconnected notice

## Notifications / events
- [ ] `PCDynamicIsland.exe --notify "Hello" "World"` shows a notice
- [ ] Rapid duplicate events don't re-expand repeatedly; volume notice does not get interrupted by a track change
- [ ] (Experimental) Enable Windows toast notifications; check `%AppData%\PCDynamicIsland\app.log` for the access result

## System integration
- [ ] "Start with Windows": value `PCDynamicIsland` appears under HKCU\Software\Microsoft\Windows\CurrentVersion\Run; reboot -> island is back in compact mode
- [ ] Tray icon: Settings, Hide island, Start with Windows, Hide during fullscreen, Exit all work
- [ ] Launching the exe a 2nd time opens Settings (no second island)
- [ ] Settings persist after restart (`%AppData%\PCDynamicIsland\settings.json`)
- [ ] Exit leaves no process in Task Manager

## Gaming mode
- [ ] Exclusive-fullscreen game -> island hides; alt-tab/minimise -> island returns
- [ ] Borderless-windowed game -> island hides
- [ ] Fullscreen YouTube (F11) hides it (expected); disable *Hide during fullscreen* to verify it stays

## Displays / DPI
- [ ] 100%, 125%, 150%, 200% scaling: island is centred and crisp
- [ ] Second monitor selected in Settings -> island moves there
- [ ] Mixed-DPI monitors: pill is centred on the chosen monitor
- [ ] Drag-to-reposition (enable in Settings) persists after restart; Reset position works
- [ ] Unplug/replug a monitor, lock/unlock, sleep/resume -> island repositions

## Added in conversation 2 (all untested)
- [ ] Settings > Appearance > "Hide the island while nothing is playing": with Spotify closed the pill fades out and is click-through; changing volume shows the popup, then the pill fades out again; starting Spotify brings it back.
- [ ] Theme = Custom + hex `#FF7A00` + Enter: accent (progress bar, border, visualizer) changes; invalid text (e.g. `zzz`) reverts; value persists after restart; dynamic themes ON still overrides while artwork exists.
- [ ] Auto-hide taskbar ON: a normally maximized window (e.g. Notepad/Explorer) must NOT hide the island; a borderless/F11/fullscreen game or video MUST.
- [ ] `Build.bat` / workflow: restore + publish succeed without NETSDK1112.

## Added in conversation 3 (ALL untested - tick only after running on Windows 11)
**Unit tests:** [ ] `dotnet test tests/PCDynamicIsland.Tests` compiles and passes (record failures here).
**Media sources**
- [ ] Spotify playing -> island shows title/artist/art, status "Playing - Spotify".
- [ ] Chrome tab with media (e.g. YouTube): island switches to it when it starts; thumbnail, title, Play/Pause work; Next/Previous only if the page supports them.
- [ ] Same for Brave. [ ] YouTube Music desktop app / installed PWA labelled "YouTube Music".
- [ ] VLC 3.x: web interface enabled + password in Settings > Media: title/artist/art/progress, Play/Pause/Next/Previous/seek work; with VLC closed no polling (check CPU); wrong password -> island simply ignores VLC (see app.log).
- [ ] Spotify + Chrome both playing: island stays on the one that started last; pausing it falls back to the other; buttons always control the displayed source.
- [ ] Closing the active source -> falls back to another playing source or idle. Source toggles in Settings > Media take effect immediately.
**Widgets** (tray > Widgets, or mouse wheel over the island)
- [ ] Battery: percentage/charging/time left; plug/unplug popup; low-battery popup once per discharge; desktop PC shows "No battery".
- [ ] Network: live down/up speed while shown (stops sampling when hidden); Wi-Fi off/on shows Disconnected/Connected popups.
- [ ] Weather (enable in settings): city typed -> temperature/condition/place; empty city -> Windows location or clear message; refresh interval honoured; offline -> "Weather unavailable".
- [ ] Clipboard (enable in settings): copy text -> preview; Expand/Collapse; Copy again; passwords/tokens/cards are NOT shown; password manager copy is ignored; nothing written to disk (check settings.json/app.log).
- [ ] Focus timer: Start/Pause/Resume/Reset from card and tray; countdown badge in compact pill; completion popup + optional sound; long break after N sessions; auto-start option.
- [ ] Notifications never overlap: trigger volume + battery + test notification together; queued ones appear after.
**Colour picker**: drag SV square/hue slider, RGB/HEX entry, presets, save/remove favourite, live preview, accent animates smoothly, dynamic themes still override while artwork shows.
**Packaging**: icon on exe/installer; installer upgrade keeps settings; uninstall removes autostart + asks about settings; MSIX installs after signing; autostart works packaged; version info shows 0.2.0.
**Glyph check (do this first on Windows, ~2 min)**: open Character Map, font "Segoe Fluent Icons" (Win 11) and "Segoe MDL2 Assets", and confirm each code point shows the expected icon:
- [ ] U+EBA0..U+EBAA = battery empty -> full (11 steps); U+EBAB..U+EBB5 = battery charging (11 steps) - used by the battery card via `WidgetCards.BatteryGlyph`
- [ ] U+E7E8 power button (no-battery card), U+E701 Wi-Fi, U+E839 Ethernet, U+E7BA warning, U+E753 cloud, U+E8C8 copy, U+E121 clock, U+E713 settings
- [ ] U+E7F5 / U+E7F6 (audio device connected / disconnected card, set in `App.WireEvents`) - these two were never verified; replace if wrong
- [ ] U+E767 volume, U+E74F muted, U+E992..U+E995 volume levels, U+E768 play, U+E769 pause, U+E892 previous, U+E893 next, U+E8D6 artwork fallback, U+E8BD notification
**Visual quality**: widget card heights correct (no clipping) incl. clipboard expanded; glyphs render (see FIXME list in PROJECT_HANDOFF F4); no flicker on source switches; CPU/RAM idle.


## Automated (conv 4, Linux shim runner - not Windows)
- [x] Logic classes compile and 77 unit tests pass via `tools/logic-check`.
- [ ] Real `dotnet build` / `dotnet test` on Windows: NOT done.

## New in conversation 6 (never run)
- [ ] Character Map: U+E7F4 (system card), U+E720 (microphone), U+E714 (camera) show sensible icons in Segoe Fluent Icons / MDL2
- [ ] Tray menu > Widgets > System (CPU / RAM): card shows CPU and RAM, updates every second, stops sampling when the island collapses (Task Manager CPU of the app stays ~0 %)
- [ ] Tray menu > Widgets > Notification history: after `PCDynamicIsland.exe --notify "Hi" "there"` the entry appears; Expand shows more lines; Clear empties it
- [ ] Start a voice recorder / video call: "Microphone in use" (and "Camera in use") card appears once; it does not repeat while the app keeps recording
- [ ] Ctrl+Alt+F starts / pauses the focus timer; unticking "Focus hotkey" in Settings releases the shortcut
- [ ] Tray icon shows the app icon (not only a black pill)
- [ ] Mouse-wheel paging visits Media, Battery, Network, [Weather], Focus, [Clipboard], System, History in order

## Added later in conversation 6 (never run)
- [ ] Upgrade test: put `"VlcPassword": "x"` in an old settings.json, start the app: file now has `VlcPasswordProtected` ("dpapi:...") and no plain password; VLC still connects
- [ ] `PCDynamicIsland.exe --remind 1m "test"` -> "Reminder set" card, then "Reminder" card after about 1 minute; restart the app before it is due: it still fires
- [ ] Settings > Reminders: a bad entry ("foo") shows "Couldn't set reminder"
- [ ] Play Spotify while a video plays in Chrome: bars follow Spotify only (per-app visualizer); with the option off they follow the master level
- [ ] Unplug a laptop below the adaptive threshold: visualizer disappears; plug in: it returns

## Wireless device batteries - conversation 8 (never run on Windows / real hardware)
- [ ] Character Map: U+E962 (mouse) and U+E7F6 (headphone) look right in Segoe Fluent Icons / MDL2 (glyphs are from memory)
- [ ] Logitech G305 on the LIGHTSPEED receiver, G HUB CLOSED: tray > Widgets > Mouse battery shows the G305 with a percent and source "HID++". Compare with G HUB's own number
- [ ] Same with G HUB RUNNING: source is "G HUB" (or HID++ if G HUB gives no level). If the percent is missing in both, send `%AppData%\PCDynamicIsland\logs` (G HUB endpoint/JSON shape are unverified)
- [ ] Verify G HUB is NOT disturbed while the app polls (DPI/lighting still respond; no flicker in G HUB's device list)
- [ ] Let the mouse sleep (leave it still ~1 min): card keeps the last real value labelled "no answer ... last read N min ago", never a made-up value
- [ ] Unplug the receiver: card says Disconnected, a "disconnected" notification appears once; replug: "connected" notification once
- [ ] Mouse low threshold: set Settings > Wireless devices > Mouse low battery to a value above the current level: ONE "Mouse battery low" card; no repeat on later polls
- [ ] Bluetooth headphones: connect -> card shows name and ONE percent (source Windows); if the headset reports none, the card says "battery level not available"/"not reported" (no number)
- [ ] Disconnect/reconnect the headphones: one notification each; low-battery warning fires once per discharge
- [ ] Task Manager: app CPU ~0 % while no battery card is visible (scan every 60 s only); card visible = scan every 10 s
- [ ] Turning a widget toggle off stops its scans; mouse-wheel paging includes Mouse and Headphones pages only when enabled

## GPU + Brightness - conversation 9 (never run on Windows)
- [ ] Tray > Widgets > GPU: shows "Measuring..." then GPU % and VRAM within ~2 s; compare with Task Manager (RX 5600 XT). If it says "GPU counters unavailable", send the log (PDH struct layout / counter names are unverified)
- [ ] Run a game: GPU % rises; close the card: Task Manager shows the app back near 0 % CPU (sampling stops when the card is hidden)
- [ ] Tray > Widgets > Brightness on the 165 Hz external monitor: shows the percent; Dimmer/Brighter change the real monitor in 10 % steps; quick double-click sends ONE combined change
- [ ] Monitor without DDC/CI (or DDC/CI off in its OSD): card says "Brightness not supported" (no fake slider)
- [ ] Character Map: U+E706 (brightness) glyph looks right

## Conversation 10 features (NONE run on Windows yet) - do `dotnet build` + `dotnet test` first
**Launcher / Profiles**
- [ ] Settings > App launcher: add an app (Name + full path); tray > Launcher lists it and starts it; island page "Next / Open" works; `PCDynamicIsland.exe --launch "Name"` starts it; a name not in the list only shows a notice
- [ ] Settings > Profiles: save, switch, delete (built-ins cannot be deleted); tray > Profiles shows a check on the active one; `--profile "Gaming"` switches
- [ ] Automatic switching ON: start a fullscreen game -> "Gaming (automatic)"; leave it -> your previous settings come back (restore point "Auto-restore point"); unplug the laptop below the adaptive low threshold -> "Battery saver"; plugging in restores
**Updates** (needs your own GitHub repo with a release ZIP + `.sha256` file)
- [ ] Settings > Updates: repo `owner/repo`, "Check for updates now" -> up-to-date notice / update card; with an older version installed: "Install" downloads, verifies SHA-256, app exits, script unpacks over the install folder and restarts (see `update.log` in the log folder). Release without checksum or MSIX install -> release page opens instead. Wrong checksum -> "Checksum mismatch"
**Brave bridge**
- [ ] Settings > Media: enable bridge, copy token; brave://extensions > Load unpacked `extension\brave` (next to the .exe); Options: paste port + token, "Test connection" = connected
- [ ] Play YouTube Music / YouTube in Brave: island shows it with the site name; play/pause/next/prev/seek from the island control the tab; close the tab -> island goes idle within ~6 s; wrong token -> "Wrong token"; port in use -> Settings shows nothing, log says so
- [ ] A normal web page cannot read http://127.0.0.1:47831/v1/ping (no token = 401)
**Weather / tray icons / adaptive**
- [ ] Weather card shows a coloured vector icon (sun, moon, partly, cloud, fog, rain, snow, storm); toggle "Coloured weather icons" off -> emoji glyph again
- [ ] Tray icon colour: cyan normal, green while playing, orange low battery / low mouse or headset, red critical, grey when hidden/fullscreen; tooltip text changes
- [ ] Adaptive: Battery Saver on -> visualizer off; stop touching keyboard/mouse for N min -> reduced effects, input restores; night window -> island dimmed
**Performance** (this is where the real answers come from)
- [ ] Tray > Widgets > Run performance diagnostics (or `--perf`): wait ~20 s; read `perf-*.txt` in the log folder. Record: render tier, avg FPS, p95/p99 frame time, slow-frame %, dispatcher latency, idle CPU, idle frames. ONLY these numbers may be quoted as performance results
- [ ] Idle: Task Manager shows ~0 % CPU with no media playing and no card open
- [ ] Try Settings > Performance > frame-rate cap 165 (restart) and re-run diagnostics; keep it only if it measurably helps

## Conv 11: network usage card/chip, always-visible battery, adaptive island (NOT run on Windows)
- [ ] Settings > Widgets: "Show live network speed in the compact island" ON -> compact pill widens smoothly and shows `down-arrow 1.2M  up-arrow 340K` (cyan / green arrows); numbers glide (smoothed), no jitter in pill width while values change; OFF -> chip and the 1 s sampling disappear (Task Manager: ~0 % CPU idle)
- [ ] Tray > Widgets > Network speed: card with coloured down/up arrows, value + unit (B/s, KB/s, MB/s, GB/s) automatically; offline -> "Offline"
- [ ] Settings "Always show battery percentage": battery icon + % in the compact pill on a laptop; unplug/plug -> icon variant + green (charging), orange <= low threshold, red <= half of it; % updates within ~30 s of a change; on a desktop PC (no battery) nothing appears and nothing breaks
- [ ] Several things at once: play music + focus timer + battery chip + network chip -> pill widens to fit, art on the left / visualizer on the right never overlap the chips; stop each one -> pill shrinks back smoothly; "Hide when idle" does not hide the pill while a chip is on
- [ ] Widget cards now size to content (min 320, max 460 px): GPU / brightness cards narrower, update card with buttons wider; text is not cut off (estimate-based: report any ellipsis that looks too early)
- [ ] Run `--perf` with all chips on and compare to the report without chips (idle CPU, idle frames)
