# PC Dynamic Island (Windows 10 / 11)

<p align="center">
  <a href="https://bolda2.github.io/PCDynamicIsland/"><img src="docs/media/reel-preview.webp" width="360" alt="PC Dynamic Island - the promo reel"></a>
  <br>
  <b><a href="https://bolda2.github.io/PCDynamicIsland/">▶ Watch the reel with sound</a></b> (39 s, 60 fps) or
  <a href="https://github.com/bolda2/PCDynamicIsland/raw/main/docs/media/PCDynamicIsland-reel.mp4">download the MP4</a>
</p>

<p align="center">
  <a href="https://bolda2.github.io/PCDynamicIsland/promo.html"><img src="docs/media/promo-poster.jpg" width="560" alt="PC Dynamic Island - every feature in 2:48"></a>
  <br>
  <b><a href="https://bolda2.github.io/PCDynamicIsland/promo.html">▶ Watch the full tour</a></b> (2:48, Arabic captions) or
  <a href="https://github.com/bolda2/PCDynamicIsland/raw/main/docs/media/PCDynamicIsland-promo.mp4">download the MP4</a>
</p>

A floating "Dynamic Island" for Windows: your music with a live wave, live football (goals, yellow and red cards, penalties, full
time), notifications that drop in, a control center you pull down, a gaming center that tells you who's eating the internet, and
your keyboard, mouse and PC lighting up with every moment (OpenRGB / Logitech G HUB). Free and open source.

**Download:** the latest release is on the [Releases page](https://github.com/bolda2/PCDynamicIsland/releases/latest) - it updates
itself after that.

## Install / build (no coding needed)
1. Install the .NET 8 SDK: `winget install Microsoft.DotNet.SDK.8`
2. Double-click **`Build.bat`**. It restores packages, publishes a self-contained win-x64 build and creates `artifacts\PCDynamicIsland-win-x64-v0.1.0.zip` (+ source zip + logs).
3. Unzip the app ZIP somewhere permanent (e.g. `C:\Apps\PCDynamicIsland`) and run `PCDynamicIsland.exe`. The island registers itself to start with Windows (toggle in Settings or tray).

**No Windows PC handy?** Push this folder to GitHub: the workflow `.github/workflows/build-windows.yml` builds on a Windows runner and uploads the ZIP as an artifact (Actions tab -> run -> Artifacts).

## Using it
* Click the pill to pin the expanded player; hover expands temporarily (optional). Click again to collapse.
* Tray icon: Settings, hide island, start with Windows, fullscreen hiding, logs, exit. Launching the exe again opens Settings.
* Hotkeys (toggle in Settings): **Ctrl+Alt+Space** play/pause, **Ctrl+Alt+Right** next, **Ctrl+Alt+Left** previous.
* Custom notification from any script: `PCDynamicIsland.exe --notify "Title" "Message"`.
* Optional drag-to-move: enable *Allow drag* in Settings.

## How it works
| Feature | API |
|---|---|
| Spotify info/controls | Windows GSMTC (`Windows.Media.Control`) - no Spotify login or API keys |
| Volume, mute, device changes, visualizer levels | Core Audio via NAudio (`AudioEndpointVolume`, `IMMNotificationClient`, master peak meter). Audio is never recorded or sent anywhere |
| Fullscreen detection | `SHQueryUserNotificationState` + borderless-window check, triggered by WinEvent hooks (no tight polling) |
| Startup | `HKCU\...\Run` (no admin needed) |
| Windows toast mirroring | **Experimental** `UserNotificationListener`; requires package identity on most systems - see Limitations |

## Limitations (honest list)
* Visualizer shows the **system master output peak**, not Spotify-only audio. If the meter cannot be read it falls back to a simulated animation.
* Mirroring other apps' Windows toasts is unreliable for unpackaged apps; it is off by default and logs why when denied. `--notify` works everywhere.
* Fullscreen *video* (e.g. F11 in a browser) is treated as fullscreen and hides the island while the option is on.
* The exe is unsigned (SmartScreen warning). Multi-monitor/mixed-DPI placement needs real-hardware testing.

## Extending
Implement `IIslandModule` (`Core/IIslandModule.cs`), publish events on the `EventBus`, subscribe in `App.WireEvents`. The media sources (Spotify, YouTube Music, Chrome, Brave, VLC) and the widgets (battery, network speed, weather, clipboard, focus timer) are all written as code, but **the WPF/WinRT/NAudio parts have never been compiled or run** (see PROJECT_HANDOFF.md for the honest status).

## Layout
`src/PCDynamicIsland/{Core,Modules,Views}` source - `Build.bat`, `Build-And-Package.ps1` - `.github/workflows` - `docs/`.


## What's new in v0.2 (all code written, **not yet compiled or run** - see PROJECT_HANDOFF.md)
* **Media sources** (Settings > Media): Spotify, YouTube Music (app/PWA), Chrome, Brave, VLC, other apps. The island follows the source that starts playing and sends controls only to it. VLC 3.x needs its web interface enabled (see docs/TROUBLESHOOTING.md).
* **Widgets** (tray > Widgets or mouse wheel over the island): battery, network speed, weather (opt-in, Open-Meteo), clipboard preview (opt-in, memory only), focus timer (Pomodoro, countdown in the compact pill).
* **Colour picker** with RGB/HEX, presets, favourites; **hide when idle**; notification queue.
* **Packaging:** app icon + metadata, Inno Setup installer (`Build-Installer.ps1`), MSIX (`Build-Msix.ps1`), signing guide in `docs/PACKAGING_AND_SIGNING.md` (no certificate is bundled or faked).
* **Tests:** `dotnet test tests/PCDynamicIsland.Tests` (xunit; written, never run).


## Continuous integration
`.github/workflows/build-windows.yml` builds, tests and packages on `windows-latest` (plus a Linux logic-check job). `Run-CI.ps1 -Repo owner/name` pushes the repo with GitHub CLI, runs the workflow and downloads the logs. These have never been executed yet.

## Newer widgets and shortcuts (written, not yet run on Windows)
* **System (CPU / RAM)** card, **notification history** card and a **microphone / camera in-use** alert - toggle them in Settings > Widgets; open the cards from the tray menu > Widgets or by scrolling the mouse wheel over the island.
* **Ctrl+Alt+F** starts / pauses the focus timer (Settings > Focus timer).

## Reminders, adaptive effects, per-app visualizer (written, not yet run on Windows)
* **Reminders:** Settings > Reminders, or `PCDynamicIsland.exe --remind 10m "stretch"` / `--remind 14:30 stand-up`. Pending reminders survive restarts.
* **Low-battery mode:** on battery at or below the chosen percentage the visualizer is hidden and animations are shortened (Settings > Smart features).
* **Visualizer** follows the playing app's own volume level (Settings > Media).
* The VLC web-interface password is now stored encrypted for your Windows account.

## Wireless device batteries (written in conversation 8, not yet run on Windows)
Tray > Widgets > Mouse battery / Headphones battery (also reachable by mouse-wheel paging). Mouse: Logitech G HUB, direct HID++ to a LIGHTSPEED receiver (e.g. G305) and Windows Bluetooth. Headphones: the single battery value Windows exposes for paired Bluetooth devices. Low-battery and connect/disconnect notifications are configurable in Settings > Wireless devices. A level a source does not report is shown as "not reported" - never estimated. See docs/TESTING_CHECKLIST.md for the hardware checks.

## GPU and brightness (conversation 9, not yet run on Windows)
Tray > Widgets > GPU shows load and video memory from Windows performance counters (sampled only while the card is visible). Tray > Widgets > Brightness changes external-monitor brightness through DDC/CI (monitors without DDC/CI are reported as unsupported). Performance diagnostics and the remaining backlog are listed in PROJECT_HANDOFF.md section Q.

## Conversation 10 additions (written, not yet run on Windows)
App launcher (tray / island / `--launch`), profiles with optional automatic switching (`--profile`), opt-in GitHub updater (`--check-update`), Brave MV3 bridge (folder `extension\brave`, setup in its README), coloured weather and tray icons, adaptive engine (Battery Saver, idle, night dim), and performance diagnostics (`--perf`, report in the log folder). CLI summary: `--notify`, `--remind`, `--launch`, `--profile`, `--widget <name>`, `--check-update`, `--perf`.

## Conversation 11: network chip, always-visible battery, adaptive width (not yet run on Windows)
Settings > Widgets: "Show live network speed in the compact island" and "Always show battery percentage". The compact pill now widens to fit the badge / battery / network chips plus media art and visualizer; widget cards size to their content. The network card shows coloured down/up arrows with automatic units.

## v0.3: calm look, rotating looks, calendar, lyrics, file shelf, quick timer (built and run on Windows)
* **Install as a program:** run `Install.ps1` (PowerShell). It builds a self-contained copy into `%LOCALAPPDATA%\Programs\PCDynamicIsland`, adds Start menu + Desktop shortcuts and starts it. Run it again to update; `Install.ps1 -Uninstall` removes it.
* **Calm look** (Settings > Appearance): soft hairline border, the pill dims while idle / paused, hover waits ~0.35 s before expanding, softer album colours.
* **Rotating looks:** 10 looks (visualizer shape, player background, opening animation, edge shimmer, corner shape) that change with every song, every hour or every day, or stay fixed. Tray > "New look" tries the next one.
* **Next meeting:** paste the secret iCal link of Google Calendar / Outlook in Settings > Calendar. Alert before each meeting with a Join button for Teams / Zoom / Meet links; countdown in the compact island in the last 15 minutes.
* **Synced lyrics:** the current line under the song (from lrclib.net; turn off in Settings > Media).
* **File shelf:** drop files on the island, drag them out of the card's icon into any app, or Copy and paste them in a folder.
* **Quick timer:** tray > Timer, mouse-wheel page, or `PCDynamicIsland.exe --timer 10m`.
* Fix: the island no longer hides when Windows reports "busy" while a normal maximized window is in front.

## v0.4 — corner island, live football, temperatures, effects, auto-update

- **Placement**: rests bottom-right above the clock and grows upward (Settings > Island & position: 6 corners/edges).
- **Live football** (ESPN public feed, no key): pick leagues in Settings > Football. Goal cards show the scorer with a league-styled
  animation (confetti / stars / fireworks), kick-off, half-time, full-time and red cards; scroll the island to the scoreboard, "Table" opens standings.
  The Egyptian Premier League is not in the feed; Al Ahly / Zamalek appear through the CAF competitions.
- **Temperatures**: CPU/GPU heat gauge from Argus Monitor. Enable it in Argus: Settings > Stability > *Enable Argus Data API*.
- **Effects**: animated rain / storm / snow / sun / night weather, charging fill, heat pulse. Tray > *Preview all effects*.
- **Auto-update**: every push to `main` publishes release `v0.4.<run>` (`.github/workflows/release.yml`). The app checks every
  2 hours and installs it by itself. The repo is private, so paste a fine-grained token (this repo only, *Contents: Read-only*) in
  Settings > General & updates. It is stored encrypted with Windows DPAPI.

## v0.4.x — broadcast match cards, app-aware look, smoother motion

- **Goal card like TV**: the score bug wipes in, the scoring digit rolls, a GOAL banner sweeps across in the competition colour,
  then the scorer's photo (Wikipedia; else ESPN's shirt with their number) appears in a ring of the team colour. Team crests on the bug.
- **Pre-match countdown** (15 min before kick-off, adjustable): live countdown, crests, formations, and "Line-ups" opens both starting XIs.
  Compact pill shows `⚽ LIV–EVE 12m` meanwhile. My teams always; with no team set, matches kicking off together share one card.
- **Scoreboard** = mini score bugs sliding in one by one, live minute with a pulsing dot; half-time / full-time cards list the scorers.
- **App-aware look**: the resting pill takes the colour and style of the app in front (brand colours for known apps, the icon colour
  for any other) with one light sweep in that colour. Otherwise it rotates through six styles every 20 minutes
  (Classic, Glass, Neon ring, Capsules, Aurora, Minimal). Settings > Appearance.
- **Smoother**: the window keeps a fixed transparent canvas (no more one-frame jump between shapes), panels and cards cross-fade,
  every animation runs on the render clock capped at 60 fps (also on 144-260 Hz monitors).

## v0.5 — Live Activities, Discord voice, your day

- **Live Activities**: when two things are going on (timer + match, focus + call…), the second one splits off as a bubble beside the island.
- **Discord voice**: who is in your channel, a green ring breathing around whoever talks, muted badges, Mute / Deafen buttons.
  Needs your own Discord application (Settings > Discord explains the 2-minute setup; the secret stays encrypted on this PC).
- **Mic / camera dots**: orange / green dots stay in the island while an app uses the microphone / camera.
- **Time-of-day light**: a soft glow on the island drifts from gold mornings to violet dusk and blue nights.
- **Opening effects per event**: music leaves a sound-wave ring, notifications a heartbeat pulse, goals a double burst in the league colour.
- **Your day**: at 22:00 (adjustable) a recap of screen time per app (bars in each app's colour) and focus sessions. Counted only on this PC.
- **Weather** finds Egyptian spellings by itself ("fayoum" -> "El Fayoum").
- Profiles never export any encrypted setting (tokens, links, secrets).

## v0.6 — calmer size, bigger crests, things that happen by themselves

- **Smaller and calmer**: the island is ~12% smaller by default (an untouched old size moves once; a size you chose stays), narrower cards.
- **Team crests up front**: big crests in the score bug and the pre-match card, the scorer's club badge on their photo, a crest on every scoreboard row.
- **Full-time timeline**: goals (with the scorer) and red cards placed along 0'–90' in the team colours.
- **By itself**:
  - *Quiet during calls*: while the microphone is in use, only meetings, timers, reminders and warnings pop up ("On call" shows in the island).
  - *Break coach*: after 50 minutes without a pause, a suggestion with a one-click 5-minute timer (never during calls or focus sessions).
  - *Morning brief*: first use each morning – weather, today's meetings and matches, reminders.
  - *Finished downloads*: open, show in folder, or drag the file straight out of the island.
  - *Focus guard*: one gentle nudge when a chat / game app opens during a focus session.
- **Ctrl+Alt+N**: a small box above the island – "10m stretch" / "18:30 call mum" becomes a reminder, anything else a note (tray > My notes).

## v0.7 — smart by itself, smaller pill, crests everywhere

- **Smaller resting pill** (26-28 px tall); the network chip only appears while the connection is busy, showing only the busy direction.
- **Crests everywhere**: drawn league table (crest, P, GD, Pts, Champions League places / relegation marked), the live-match badge and bubble.
- **Smart clipboard** (on this PC): one-time codes (big, "Copy code"), meeting links ("Join"), parcel tracking numbers ("Track"),
  prices in other currencies converted to EGP. Optional: translate copied English sentences to Arabic (sends the sentence to MyMemory; off by default).
- **Calls**: meeting timer in the island (with the calendar title), music / video ducked and restored, and a "while you were on the call" recap.
- **Learns your habits** (kept on this PC): "Gaming night?" / your usual apps at this time (open all), your focus hour, late nights,
  "hotter than usual for this app" (needs Argus Monitor's data).
- **Care**: drive almost full (with how much sits in old downloads), internet doctor (router or provider?) and "back online".
- **Football**: your teams' line-ups as soon as they're published (~1 hour before), a quiet match-day countdown with the crest.

## v0.8 — away mode, animations everywhere, the island's own sounds

- **Away mode**: lock the screen or step away (5 min, adjustable) and nothing pops up to an empty room; when you're back one card tells
  what happened - messages per app with the latest one, goals and results, downloads, reminders - and how long you were gone.
- **Animations**: every card's content arrives in sequence (icon pop, title, details, buttons), the next song glides in, the compact
  badge pops on a new score, and the island shakes as the GOAL banner lands.
- **Sounds** (synthesized, no files): goal, kick-off whistle, reminder bells, timer, download pop, welcome back, break.
  Smart: during calls / focus / at night only timers and reminders speak (softly); nothing while you're away.
- **Crests that always show**: every crest sits on a light disc (dark crests like Spurs' were invisible on black); tray > League table.

## v0.9 — springs, rolling digits, real music bars, goal celebration

- **Spring morph**: the island's size follows a real spring - it stretches a little past the new size and settles, keeps its momentum
  when a new card arrives mid-motion, and gives under the mouse button. Playful looks spring more, calm ones less.
- **Rolling digits**: scores, timers, battery and network speeds roll like an odometer (up when they grow, down on a countdown).
- **Real music bars**: the bars follow the song's bass, mids and treble (Windows loopback, analysed in memory only, never recorded or
  sent), and a glow in the album's colour breathes with the bass in the resting pill.
- **Goal celebration**: the scoring team's crest flies out of the score bug, lands with a shock wave and confetti in the team's colours,
  then flies on to become the badge on the scorer's photo.
- **Full-time stats**: after the timeline the full-time card turns over to possession, shots, on target, corners and fouls.
- **Headphones**: when Bluetooth headphones connect, a connect ring and a soft chime, then the ring fills to the battery level
  (when Windows reports it).
- **Drop-in notifications**: the app's icon drops into the resting island, which catches it, then opens; during a call it only drops in
  (nothing opens) so you still see something arrived.

## v1.0 — Island IQ, Smart Awareness, morphing, Smart Glow, depth

- **Island IQ** (kept on this PC): learns, per app and card type, whether you open / hover / use what it shows or let it time out.
  From that it decides what opens, what only shows as a small glance, what just drops in silently, how long it stays, and which
  button comes first. Timers, reminders, meetings and warnings always open. Settings shows what it learned, with a reset button.
- **Smart Awareness**: knows if you're gaming (only what matters; the rest waits for a "while you were playing" card), watching
  (small glances), in deep work (cards wait for a pause in your typing) or in a call - and the resting pill's style and light follow.
- **Appointments in messages**: "tomorrow at 8pm", "Friday 18:30", "نتقابل بكرة الساعة 8 بالليل" offer *Add to calendar* (opens
  the event in your calendar app to save) or *Remind me* (15 minutes before).
- **Morphing UI**: volume becomes a circle with a level ring and rolling number, short glances a small card; the album art flies from
  the pill into the player and back; icons cross-fade into each other; old content sinks back softly.
- **Per-type entrances**: messages drop in, mail slides in, reminders ring like a bell, warnings shake with a red edge, done pops.
- **Smart Glow**: a soft light per activity, a flash for notifications, a calm breath while charging, a sweep when a download is done;
  softer on a dim screen and warmer at night.
- **Depth**: soft shadow, glass sheen and an edge light that drift with the cursor (parallax).
- **Motion personality**: music flows, charging breathes calmly, notifications pop, downloads move as progress.
- **Screen adaptation**: frame rate follows the monitor (up to 120 fps plugged in, 60 on battery); drag or select across the island
  (or hold Ctrl over it) and it fades out of the way and lets clicks through.
- **Secret animations**: try clicking the island three times, flicking the mouse wheel on it, resting the cursor on it when idle,
  or being up at midnight.
- **Scoreboard fix**: each team's own crest, no stray colour bars, start time for later matches, "+N more" inside the card.
- **Live scores ticker**: the resting island shows the live score with the crest; your match and the other live matches of the same
  league take turns every 6 seconds (yours twice as long), the minute ticks every second between polls (every 20 s while live).

## v1.1 — Settings themes, themed tray menu, island skins

- **Settings & tray themes**: *Sand* (light, sage), *Ember* (warm dark, copper), *Aurora Glass* (Windows 11 acrylic with a violet-cyan
  accent), *Midnight* (the original black), or *Follow Windows* (Sand in light mode, Ember in dark). Live preview tiles, a seamless
  title bar with back / forward, every setting in its own card, and the tray menu drawn in the same theme (rounded, icons, check boxes).
- **Island skins** for the resting bar while music plays - artwork, a live wave and a progress ring you can click to play / pause:
  *Neo-Glass Dark* (neon strands), *Cyber-Minimalist* (cyan edge, spectral line on a progress track), *Nord Frost Calm* (frosted, soft mint
  swell), *Mocha Dusk* (warm lens with the song's progress). "Match the settings theme" pairs them: Sand → Nord Frost, Ember → Mocha,
  Aurora → Neo-Glass, Midnight → Cyber. Tray > Widgets > Preview island skins.

## v1.3 — Control center

- **Control center**: pull the resting island toward the screen (down for the top, up for bottom corners) - it stretches like rubber
  while you pull and opens when you let go - or tray > Control center. Four round tiles: *Wi-Fi* and *Bluetooth* (Windows' own radio
  switches; the network's name under Wi-Fi), *Focus* (start / pause, with the time left) and *Quiet* (only urgent things open, the rest
  just drops in). Two thick sliders: *volume* (click the speaker to mute) and *screen brightness* (monitors with DDC/CI); drag, click or
  scroll them.
- The desktop widget from v1.2 was removed.

## v1.4 — smoother and safer

- A save in the background (update check, profile memory) no longer re-applies the whole island: only what changed is applied,
  so the island never jolts for nothing.
- A steady 60 fps by default (matching a 120+ Hz screen stays an option in Settings).
- Windows restarts the island by itself if it ever crashes or hangs, and the log notes every normal exit.
- The tests no longer write into your real log.

## v1.5 — Gaming center and my team's centre

- **Gaming center**: notices your game (VALORANT, CS2, EA FC, Apex, ...): *Boost* switches Windows to the High performance power plan
  while it runs and puts your own plan back when you quit (also if the island closes); a "free memory" card lists heavy apps
  (browsers, editors...) you can close with one click; while you play the island shows time, temperature and ping; a heat warning
  (CPU 90° / GPU 85°, needs Argus Monitor's data); after the game a report: ping average / worst, hottest CPU and GPU, GPU load, and
  what you missed. FPS isn't measured (it needs administrator rights).
- **My team's centre** (tray > Widgets > My team): position and gap ("2nd in LaLiga · 36 pts · 6 behind Barcelona"), form (last five),
  the next matches of every followed competition, headlines; *Season → calendar* puts every coming match (with a reminder) into your
  calendar app; *Live stats* during a match; a match-day card two hours before kick-off; when your team scores, the GOAL banner and
  the confetti are in your team's colours (gold for an all-white kit).

## v1.6 — Who's eating the internet, Tech Minimalist skin

- **Who's eating the internet**: during a game, when your ping jumps (twice the usual and 40 ms more) or something downloads hard,
  the island says why - "Steam is downloading · 8 MB/s", "Windows Update is downloading", "not from this PC: your router answers
  slowly - another device at home", or "from the internet or the game server". Steam, Epic, EA app, Battle.net, Ubisoft, torrents,
  OneDrive, Dropbox, IDM... can be paused until you quit the game (*Pause till I quit* or **Ctrl+Alt+P** from inside the game); they
  carry on by themselves afterwards (also if the island closes). The launcher your game needs is never paused. The card shows for a
  few seconds even over a fullscreen game, without taking the focus. Per-app usage comes from Windows' own data-usage monitor (no
  administrator rights). Tray > Widgets > Who's using the internet looks at any time.
- **Tech Minimalist** island skin: graphite with a silver edge, an oscilloscope line with fine hatching, champagne numbers and a dial
  around the play / pause ring. Midnight now pairs with it.

## v1.33 — the battery, network and message cards redrawn

Taken from a design mock-up and drawn again in the island's own marble-and-gold look:

- **Battery**: a glowing cap on the end of the bar. When the charge is critical (10% or less and not charging) a warning mark sits right after the
  bar, a stronger red wash lies behind the card, and the line along its top turns red too; "Plug in your charger" now starts with a capital.
- **Network**: a small line of the last 40 download speeds at the bottom right of the card (kept in memory only, nothing is saved); the card is
  a little wider to hold it.
- **A message from an app** (a mirrored Windows notice): the app's name as a small tag under the text and the time on the title line.
- The line along the top of a card now follows the card's colour when a card of the same size takes the place of another.
- `tools/shots` draws one picture for every card, chip and window (`--widget tour-shots`) and lays them out on labelled sheets
  (`--widget tour-shots-cards` draws only the four cards above); see its README.

## v1.32 — the weather as it feels, the PC's mood in a word, stepping aside, a corner of light and an edge ticker

- **The weather as it feels, and what to wear.** The weather card now carries Open-Meteo's own *felt* temperature (humidity, wind and sun counted
  in), the humidity, a bar coloured and filled by the heat, and one line on what to wear, with a small picture of it (sunglasses, a coat, an umbrella, a mask), in Egyptian Arabic (or English): seven bands from a
  coat and a scarf to "light, pale cotton, water with you, and out of the sun from 12 to 4", then at most two things worth knowing: rain on the way
  (with the minutes), dust, a strong wind, a cold night after a warm day, a heavy humid heat. The line reads right to left even though the
  card doesn't. Once each morning (07:00 to 12:00, with the first reading of the day, not while a game runs) a card says how hot the day will feel
  and what to wear for it. Settings > Widgets: the line, its language, the morning card.
- **The PC's mood in one word** in the resting island: مرتاح (comfortable), مشغول (busy), سخن (hot), مخنوق (choked) or تعبان (tired), as a small
  orb with a ring inside a faint capsule of its colour (the ring swells once when the mood changes). It reads numbers that cost nothing every 5 seconds: processor and memory load, the temperatures Argus already gives, the free space of the
  system drive; the worst of them decides, two at once (or one far gone) make it tired, and the word changes only after the new mood has held for
  20 seconds (30 to calm down), so it never flickers. While music plays it is only the dot (the word shows for 3 seconds when the mood changes). A click
  on it opens the island's check-up card: a ring with the mood, then a row for each vital (processor, memory, temperature, free space) with its
  figure and a bar, the worst first, and the advice in the row that needs it ("Chrome is using 4.3 GB: closing it gives memory back"), with a button
  that closes that app the friendly way. It stops reading while a game is played.
- **Stepping aside** (needs click-through on, which is how the island already works): a click that goes through the resting island onto the app under
  it means you are working there, so the island tucks onto the nearest edge (a slim tab stays) and comes back 4 seconds after your last click or key.
  It remembers the place: a second click under it in the same window within two minutes keeps it away until the window changes or you leave the
  PC alone for 90 seconds. Resting the mouse on the tab brings it out for a moment. The keyboard is read as "keys are being pressed and the mouse
  isn't moving", not as the text caret, because most modern apps don't tell where their caret is. Settings > Island & position.
- **A corner of light** (option, corner positions, not with the right-edge dock): the island rests as a thin L of light hugging the screen's corner,
  fading along both edges with a soft bloom and a bright knob at the joint, in gold, in the song's colour while music plays (swelling with the bass), or in the PC's mood colour when it isn't
  comfortable. A card, a goal or a volume change unfolds out of the corner and folds back into it; resting the mouse on either arm brings the island
  out. The window sits flush in the corner and nothing of the island is drawn while it is away.
- **An edge ticker** (option): a slim strip on the bottom (or top) edge of the work area, half the width on the side the island is not on (or the
  whole edge), with one live match at a time (the minute, both crests, and the score in a small gold-edged capsule), turning to the next every few seconds (2 to 12, your choice). Pages,
  not a scroll: it moves for a moment and rests, so it costs nothing in between. Your team's match comes first; a goal lights the strip gold for six
  seconds; with "always" it also lists today's kick-offs and what just finished. The mouse goes through it; rest it there and a click opens the match.
  It is up only while a match is on (or always), and down in a fullscreen app, while a game is played and while the island is hidden. It covers the last
  26 pixels of whatever is under it. A scrolling version is not built.
- Previews without waiting for the real thing: `--widget weather-hot | weather-cold | weather-rain | weather-mild`, `mood-ok | mood-busy | mood-hot |
  mood-ram | mood-tired`, `tuck` and `ticker-edge`.

## v1.31 — lighter on your PC, a dock on the right edge, even corners and more motion

- **Lighter.** I measured the island on a copy with your effects on, a song playing, 25 seconds at a time: the music visuals took about
  **12 % of one processor core, now about 8 %** (well under 1 % of the whole PC). The bars, the veins and the glow run at 30 frames a
  second, not 60 (a glow doesn't need more, and every frame of the island's window is a copy of it to the desktop); the bars only redraw
  when a bar really moved; the beat veins are a picture that is faded, not drawn again on every beat; a change too small to see is not drawn.
  Idle, the island costs about 1 % of one core. The picture of the veins is made only as sharp as your screen needs and kept for three
  colours at a time, so it costs about 10 MB of memory while music plays.
- **Game mode follows the game.** It used to come on only while the in-game bar was showing. Now it is on whenever a game is being played:
  the bar is up, a known game is in front, or a fullscreen game is. The island drops its moving effects, runs in Windows' efficiency mode
  (the same switch as Task Manager's) at below-normal priority, gives back the memory it isn't using and asks for scores less often (the
  followed teams' matches every 5 s, the others every 20 s). It all comes back when the game is closed or you leave it for another window.
  In this mode the island costs about 2 % of one core. A game that only sits in the background changes nothing.
- **Less network.** A league whose live matches are all other teams' is read every 8 s instead of 3, and the play-by-play reads a page of 25
  plays instead of 100 (it was the biggest download, repeated every 2 to 5 seconds per match). The weather and sky watch ask less and less
  often when the service can't be reached (3, 6, 12 ... 60 minutes) and write one line, not a stack trace. Every half hour the log gets a
  *Health* line with the island's own processor, memory and network use (counted from .NET's socket counters; nothing is sent anywhere),
  and the memory it isn't using is given back when you are away, 90 seconds after start and while a game runs.
- **A dock on the right edge** (Settings > Island & position > *Stick to the right screen edge*). The island becomes a slim, soft tab
  on the edge of the screen. A goal, a notification, a volume change or the mouse resting on the tab for a moment slides the island out
  (a small overshoot, then it settles); about a second after it is done it slides back. The tab takes the colour of what is going on
  behind it (music playing, a match on). While it is away nothing of it is drawn. The window ends exactly at the screen's edge, so
  nothing shows on a monitor next to it (pick the monitor whose right edge you want, and drag the island up or down to place it). Cards
  open from its middle, the small windows that open beside the island (the quick note, the prediction picker) sit on its open side.
- **Even corners.** Layers inside the island with square corners (the glass sheen, the time-of-day light) showed as a square past the
  curve at a corner, and the gold rim faded to nothing at two of them. Everything inside the island is now cut to its own rounded shape,
  and the rim is the same all the way round.
- **More motion, softly** (Settings > Appearance > *Motion*: Off, Comfortable (default), Expressive). A library of 83 designs: 37 arrivals, 12
  departures, 10 flourishes for an icon and 24 choreographies that bring a card's icon, texts and buttons in as one piece; each plays from the
  side the island opens from. A card is given a choreography that suits what it is (a battery card arrives calmly, a score lively, a
  network card snappily) and never the same one twice running; each app's notifications always arrive their own way, so you can tell who
  is calling by how it comes in; the old content leaves in one of twelve ways; a bar fills from empty. Beyond the library: the island lifts a
  hair when the mouse is on it, gives a little when the wheel turns, stretches when you pick it up and settles like jelly, the play symbol
  turns into pause, the song's title, artist and cover come in from the side the song came from (previous or next), the volume ring pulses
  with every step, and when nothing has happened for a minute or so it breathes, nods or glints once. All one-shots made of transforms and
  opacity: nothing runs while the island is at rest. Comfortable keeps turns, skews and overshoot small; everything is off while a game runs,
  on low battery, or when Windows is set to show no animations. These are 83 designs plus about 16 touches, which combine with the feel, the
  side and the level into hundreds of different sequences: not 500 separate hand-made animations.

## v1.30 — every kind of goal gets its own replay, and a network meter that tells the truth

- **Goals from a dead ball open with the ball being set up.** ESPN files every goal with the situation it came from; the replay now
  reads it and plays a lead-in before the move: a **penalty** (the area lit, the spot ringed, the taker steps back, waits while the keeper
  shifts on his line, runs up; the referee's whistle), a **free kick** (the wall forms nine metres from the ball on the line to goal, the
  taker runs up, the ball goes over the wall; the whistle), a **corner** (the flag waves, the taker swings it in), a **throw-in** (the ball
  over his head). A **counter-attack**, a goal from another **set piece** and an **own goal** carry their tag and caption. Every replay has
  a tag next to REPLAY (PENALTY, FREE KICK, CORNER...), and the stats line after it says how the goal came about ("Free kick · 25 m").
  What is placed is only what the feed knows: the ball, the taker (the player of the move's first action) and the keeper's line; the wall
  is an illustration of the rule, not a record of who stood there, and the keeper's dive stays an estimate.
- **The network meter** reads the interface's 64-bit counters (the old 32-bit ones wrapped every 4 GB and showed a dip to zero in the middle
  of a big download) of the real adapters that reach the internet, not of virtual switches, VPNs and Bluetooth, whose bytes cross the real
  adapter too and were counted twice. The speed is the average of the last second over the real time between readings, read four times a
  second while the card is open (twice for the live chip) instead of once a second through a smoothing that lagged two seconds. It is
  shown to three digits (12.3 MB/s, 3.45 KB/s) with the line speed your provider quotes next to it (98 Mbps).
- **Right in every corner**: I checked the island in all six places (bottom and top, left, middle and right) and on the second monitor: it
  grows away from its edge everywhere. What still assumed the bottom right was the small windows that open next to it: the quick note
  box lined itself up with the island's right edge and the prediction picker could spill off the screen. They now sit on the island's
  open side (above a bottom island, below a top one), lined up with its edge or its middle, and are kept inside the screen.
- **Removed: dimming the second screen.** The veil that fell over a second screen nobody used (it was on by default) is gone, with its two
  settings. Your screens are left exactly as they are; *Keep the mouse on the game's screen* stays.

## v1.29 — goals while they happen, and the keeper in the replay

- **Faster goals**: a goal used to wait for ESPN's scoreboard. ESPN's play-by-play has it several seconds sooner (8 to 24 s on live
  Champions League matches), so the live matches of your competitions are now also read from there (every 2 s for your team, 5 s for
  the rest): the goal card comes first, already with the scorer, and the scoreboard never announces the same goal a second time.
  A goal the feed takes back before the scoreboard has it is withdrawn like a VAR decision. Settings > Football > *Fast goals* turns it off.
  The feed itself runs behind the real match (the play-by-play shows a goal some 20 to 40 s after it happened): the island can't beat that.
- **Quicker reads**: answers from ESPN are now compressed (a scoreboard from 100 KB to 9 KB, a page of plays from 325 KB to 16 KB), kept on
  open connections, and each competition is read, compared and announced on its own, every 3 s while one of its matches is live, so one slow
  league no longer holds up a goal in another.
- **The goal replay shows the net and the keeper**: the view from behind the shooter now draws the keeper diving, a ring that stays where
  the ball hit the net, and two notes under the goal: *Keeper dived left/right/stayed up* and *Top right corner*. Where the ball went is
  ESPN's own number (its goal-mouth position and height, in its words); which way the keeper went is **an estimate** (the free feed doesn't
  record it): he goes toward the side the ball went and is beaten, a ball down the middle finds him on his feet, and from the spot he picks
  a side. On the 3D pitch he is the lime disc on the goal line. The view from behind the shooter now lasts 3 seconds.
- **Danger alerts** (a corner, a free kick in range, a penalty) reuse the plays that are already being read for the goals: they pulse the
  island within about 3 s instead of 12.
- **Promo tour** (for making videos): `--widget tour` plays about 60 scenes with made-up data on a copy of the island and records the
  island itself; `tools/tour` turns the frames into a landscape video with Arabic captions and a calm soundtrack (see its README).
  An instance started with its own `PCDI_DATA_DIR` now has its own lock and pipe, so tests and recordings run beside the installed island.
- Previews from a terminal: `--widget goal-draw`, `goal-draw-top`, `goal-draw-mid`, `tour-test`.

## v1.28 — your games, safe links, two screens and a palm

- **My games in the island**: the installed games (Steam, Epic, Riot, EA, Ubisoft...) in a row in the open island; one click starts one.
  With click-through on, rest the mouse on the island for a moment: it opens, takes your clicks, and goes back when you move away.
- **Game wheel** (Ctrl+Alt+G): a full-screen shelf of your games, each cover washing the screen in its colours.
- **Safe or not?** (Ctrl+Alt+U, right-click the island, or the tray): paste a link and get the answer, with the real address taken
  apart (swapped letters boxed, decoy names crossed out), the site it imitates, and where it redirects. Copy a link and the island
  answers by itself; drag one onto the island. Cloudflare's free security DNS is asked about the site: only its name is sent.
- **Match room**: every match of the moment on the second screen; a goal lights its tile.
- **Your PC's memory** (Ctrl+Alt+M): "فين اللينك اللي وصلني امبارح؟" searches the messages the island showed, links you copied,
  downloads and notes, for 30 days, encrypted on this PC. Codes and passwords never go in.
- **Mouse on the game's screen**: with two screens, a fullscreen game holds the mouse (Ctrl+Alt+L lets go).
- **Claude Code watcher**: Settings > Smart features > Claude Code > *Connect*, and the island says when it finishes or waits for you.
- **Iftar cannon** (Ramadan): countdown to maghrib, the cannon, a suhoor reminder. Times are worked out on this PC for your city.
- **Focus garden**: a palm that grows with every finished focus session, an oasis of your week.
- **Downloads of this app** (tray > Widgets): the GitHub release counts, and a note when they grow if you ask for it.
- Fixed: EA SPORTS FC 27 wasn't recognised as a game.
- Previews from a terminal: `--widget wheel`, `room-demo`, `link-demo`, `linkcheck`, `memory-demo`, `claude-demo`, `iftar-demo`,
  `garden-demo`.

## v1.27 — calm warm islands

- The resting islands in a warm marble: quieter veins, cream text and soft gold, no night stars or shine; the team colours softened.
- Music: the wave itself shows how far the song is (gold behind, faint ahead), with a bare play / pause mark instead of the ring.
  Settings > Appearance > *Calm warm islands* to go back.
- Fixed: the match's own island was see-through on one side, and the music island grew wider after the score changed.

## v1.26 — the music island as it was

- The resting music island is the artwork, wave and play ring again (still the smaller size). The cover look stays as a choice in
  Settings > Media & lyrics, with Arabic titles no longer cut off.

## v1.25 — the match clock rides on top

- **Match clock**: a small gold-rimmed tab sitting on the score (hanging under it when the island is at the top), with a blinking red dot;
  added time in amber ("90+4′"). The score bug itself is narrower.
- Fixed: after the island stepped aside for the mouse, the music island could stay faded.

## v1.24 — the cover look, smaller islands, the assist and a broadcast clock

- **Cover look**: while music plays the song's artwork fills the resting island, with its title, a white play button and a gold progress
  line. Settings > Media & lyrics > *Cover look*.
- **Smaller**: both resting islands are lower and narrower.
- **Assist**: the goal card names who set it up, and the 3D replay marks them and their pass in blue.
- **Match clock**: the minute on a white broadcast block with a progress line, added time on a red board beside it.

## v1.23 — the match like on television

- **Match clock**: a dial beside the score whose ring fills with the minutes (a notch at half-time), added time in amber, and a red dot
  that blinks while the match is on.
- **A bigger, brighter bug**: slanted team-colour panels, crests on white discs, the score in two gold tiles, red cards beside the team.
- **Goals**: the scorer's name sweeps across in their colour.
- A match in play is no longer faded by the calm look or the night dim.

## v1.22 — two islands, a calmer second screen and a living tray icon

- **Two islands**: while music plays, a match gets its own island beside the resting one, drawn like a TV score bug (each side's colour,
  crests, the score in a gold box, the minute or HT); a goal floods it with the scorer's colour. With no music the bug sits inside the
  island. Settings > Football > *TV score look*.
- **Game dashboard**: the frame rate big in the middle (never the clock), the processor and graphics temperatures on both sides in colours
  that say cool, warm or hot, everything else in one quiet strip.
- **Tray icon**: a new little island with a gold rim (or a marble gem, or a gold ring) that moves: a spark round the rim now and then, bars
  with the music, a spinning ball in the scorer's colour for a goal, a dot for a notification, a breathing red rim on a critical battery.
  Still during games. Tray > *Tray icon* to change it or stop it.

## v1.21 — your PC's doctor, summaries and the second screen

- **Weekly doctor** (Arabic): once a week, a card that reads at a glance: how many things need you in a ring, then one row each (a disk
  filling up, programs that crashed, too many start-up programs, heat, dust, memory, a pending restart) with the number that matters and a
  button that opens the fix; what's fine in a quiet line, and the full report in a window. Tray > Widgets > *Weekly doctor now*.
- **Dust check**: the island keeps a small daily record of temperatures (from Argus Monitor) and says when the same load runs hotter than
  a month before, allowing for the weather.
- **Why did the game crash?** After a game closes by a crash, a freeze or a graphics driver reset, a card says why (from Windows' own
  event log) and what to try.
- **Ask your PC** (Ctrl+Alt+Q): type a question in Arabic or English (slow? what's using the RAM? heat? disk? internet? start-up?) and it
  answers from a fresh reading of this PC. With Ollama installed, other questions are answered by the model on this PC.
- **Sum up the article** (Ctrl+Alt+S, or the button when you copy an article link): the page in the browser in front, or the copied link or
  text. The telling sentences at once; with Ollama installed, a summary written by the model on this PC replaces them. Nothing is sent
  anywhere but the request for the page itself.
- **Game dashboard** on the second screen while you play: a black marble and gold instrument panel with the frame rate on a big dial, the
  processor and graphics card heat and load, memory, ping, Discord, live scores and the song. The × closes it for that game; Settings >
  Games turns it off.
- Previews from a terminal: `--widget doctor`, `crash-demo`, `ask`, `summary-demo`, `dashboard-demo`.

## v1.20 — derby day, danger alerts and the league lab

- **Derby day** (Settings > Football): on El Clásico, the Cairo derby and the other great rivalries, a card in the morning and again two
  hours before kick-off: the two crests face to face, the countdown, and the last five meetings with who won how many.
- **Danger alerts** for your team's live matches: a corner, a free kick within 30 m or a penalty pulses the island in the attacking
  side's colour before it's taken (ESPN's play-by-play, checked every 12 seconds; a delayed TV stream may well be behind it).
- **What if** (tray > Widgets): pick how the coming matches go (1 / X / 2) and the table moves as you click.
- **Season race** (tray > Widgets): every team a bar, climbing and falling round by round since the season began, with play, pause,
  speed and a slider.
- Previews from a terminal: `--widget clasico`, `danger`, `league-sim`, `league-race`.

## v1.19 — the goal replay, and veins that come alive

- **Goal replay** (Settings > Football): the goal drawing is now a cinematic replay. A pitch in 3D with a camera that follows the ball,
  the players who touched it with their initials, a caption of who passes to whom, lofted crosses with their shadow, the finish in slow
  motion into a net that bulges, a second view from the shooter's side, then the whole move with how long it took, how far the ball went
  and how big a chance the shot was (our own estimate from its position). A **Replay** button plays it again, and its own sounds (a knock
  per pass, the shot, the net) go with it when island sounds are on. It plays in full even when the PC hasn't been touched for a while.
- **Veins across the screen** when your team scores: they break out of the island and run over the screen for two seconds (clicks go
  through; never over a game or a fullscreen app).
- **Shape shifting**: the resting island becomes a spinning ball for a goal and a ringing bell for a reminder, then opens.
- **Dancing veins**: while music plays, the marble's veins flare with the bass in the album's colour.
- **Gold dust** bursts out of the island when a download, a timer or a focus session finishes.
- **Night sky**: from midnight to dawn the black marble turns into a galaxy and its veins into trails of stars.
- Each has its own switch in Settings > Appearance. Previews from a terminal: `--widget goal-draw`, `morph-ball`, `morph-bell`,
  `screen-veins`, `dust`, `galaxy`.

## v1.18 — the goal drawn in front of you, and a shot map

- **Goal drawing** (Settings > Football, on by default): a few seconds after a goal, a pitch opens under the goal card and the move is drawn
  pass by pass from where it really began: passes as lines, runs dashed, crosses curved, the shot in gold, the players' names beside them,
  and the ball into the part of the net it hit (a small goal shows how high). Under it, how it came about ("9 passes · assist Muniz",
  "From a corner", "Penalty"), and the veins light up once more in the scorer's colour as the drawn ball goes in. If the play-by-play only
  arrives after the card has gone, the goal comes back as a short silent replay. The positions are ESPN's play-by-play; leagues it covers
  without them just show the goal card.
- **Shot map**: every shot of both sides where it was taken (goals, saves, blocks, misses, the woodwork). It is the second button on the
  full-time card, and *Shot map* on the live stats card.
- Preview from a terminal: `PCDynamicIsland.exe --widget goal-draw` and `--widget shot-map`.

## v1.17 — gold numbers, veins that light up

- **Gold numbers** (Settings > Appearance, on by default, on black marble): the highlighted numbers (clocks, minutes, percentages, speeds,
  durations) are polished gold instead of white, a foil lighter at the top and deeper at the bottom, with their units in a quiet gold-grey.
  It covers the resting pill, the cards, the football board, *Your day* and the network card's big speeds. A coloured number keeps its colour
  (a green battery level, a red live minute), and the scores inside a match row stay white on their team-coloured washes.
- **Glowing veins** (Settings > Appearance, on by default, on black marble): the gold veins of the stone light up in the colour of the moment
  and die down. A goal lights them in the scoring team's colour for about four seconds (gold for an all-white kit; a near-black kit is
  lifted so it shows), a notification in the app's colour, charging as three slow green breaths, and a finished download as a light that
  runs along the veins. The lit veins are a picture laid over the stone and only its opacity moves, only while the pulse lasts; nothing
  happens while a game is in front. Preview from a terminal: `PCDynamicIsland.exe --widget veins-goal` (also `veins-gold`, `veins-note`,
  `veins-sweep`, `veins-charge`).

## v1.16 — numbers that stand out

- **Highlight text and numbers** (Settings > Appearance, on by default): scores, clocks, percentages and speeds are drawn bold, a size
  bigger and brighter, with their unit (PM, %, MB/s, °C) small and quiet and the words left as they are. "ATH–RMA 5:15 PM" reads
  as **5:15** first. It covers the resting pill (kick-off times, the live score and minute, battery and network chips) and the
  cards made of figures (CPU / RAM, weather, battery, temperatures). The drawn boards get it too: kick-off times and countdowns, the
  live minute and the "in 14m" lines on the football board, the league table's header, and the durations on *Your day*
  (**1**h **58**m, **36**m). Names with digits ("WH-1000XM4", "Ethernet 2"), messages and clipboard text are left alone.
- **The stone darkens behind the text**: on black marble a soft dark cloud sits under the letters so the gold veins fade behind them and
  stay bright around them, and the pill's letters get a thin dark outline. The details under the headline are a little brighter too.

- **Temperatures from an older Argus Monitor**: Argus 5.x has no Data API, so the temperatures card (and the in-game bar) now read its
  CSV measurement log when the API isn't there: CPU and GPU temperature and load, refreshed every 10 s (Argus > Settings > Logging >
  *Log measurements to CSV file*, interval 10). Only the tail of the file is read, never written, and a newer Argus with the Data API
  is still read first. The log grows about 1.4 MB a day at 10 s.

## v1.15 — black marble, and an island that's never see-through

- **Black marble** (Settings > Appearance, on by default): the island and its cards are black marble with thin gold veins that wander
  and branch, a gold rim that catches the light, and a soft polish from above. It's one fixed slab: the resting island shows a strip of
  it and a big card shows more, and nothing moves while it opens. The stone is drawn once and kept as a picture, so it costs nothing
  while the island animates. Music skins keep their wave and ring on it.
- **Solid, not see-through**: the calm look and the night dim now make the island darker instead of fading it, so the desktop never
  shows through it, and liquid glass is nearly solid (it shows in its light and edges). It only fades away for *Hide while nothing is
  playing* and *Make way* (holding Ctrl over it, or dragging across it).

## v1.14 — how the goal came about, penalties kick by kick, the rain map, a colour line on every card

- **How the goal came about**: a few seconds after a goal card opens, the last moments before the goal (the corner, the blocked shot,
  the cross...) slide in under it with their minutes, ending with the goal and its assist, from ESPN's commentary.
- **Penalty shootout live**: when a match goes to penalties, a card follows it kick by kick: a row of circles for each side, a tick for a
  goal and a cross for a miss or a save, the newest one popping in, and the shootout score on the right. Shootout kicks no longer
  set off goal celebrations, and the full-time card says who won on penalties.
- **Rain map**: the weather card has a *Rain map* button, and rain warnings open with the map: the next two hours of rain around you
  playing as a loop in radar colours over NASA's Earth at Night map (the forecast is Open-Meteo's, which covers Egypt where weather
  radar doesn't), with a line saying whether the rain is coming your way, passing by or easing off. The map pictures are kept on
  disk, so they are only downloaded once.
- **Colour line on top** (Settings > Appearance, on by default): every open card has a thin line along its top in its kind's colour:
  blue for weather, green for batteries, the scoring team's colour for a goal, the competition's for other match cards.

## v1.13 — liquid glass, real app icons, codes, the keyboard language, big matches, Epic, heat and cold

- **Liquid glass** (Settings > Appearance, on by default): the island is see-through with light catching its edges - bright at the
  top-left, a glint at the bottom-right, a second rim inside and a faint wash of its colour.
- **Real app icons**: notifications show the app's own icon (WhatsApp, Discord, Teams...): packaged apps give Windows' logo, other
  programs the icon of their running .exe.
- **Verification codes**: a notification with a one-time code ("Your code is 482913", "G-123456", "رمز التحقق ٤٨٢٩١٣") becomes a card with
  the code big and a Copy button; the copied code stays out of Windows' clipboard history.
- **Wrong keyboard language** (Ctrl+Alt+K): select text typed on the wrong layout and it comes back right - "hgsghl ugd;l" becomes
  "السلام عليكم" and the other way round; Arabic digits become 0-9. Your clipboard is put back and the keyboard switches to that language.
- **Big matches**: clasicos, derbies (Manchester, Milan, Cairo...), Egypt, two giants meeting or two of the top four get a reminder
  before kick-off even when your team isn't playing, and an evening card lists tonight's big games.
- **Free games on Epic**: a card when the week's free games change, with a button to the store page.
- **Heat and cold**: a heat wave today or tomorrow (40° and up) and a cold night (7° and down) get a card once a day.

## v1.12 — rain and dust on the island, downloads in progress, Spotify up next

- **Rain and dust storms**: the island watches the next two hours of rain (in quarter hours) and the dust in the air, from
  Open-Meteo: "Rain in about 30 minutes", "Thunderstorm", "Dust storm · close the windows", and when it's over. While it rains,
  storms or the dust is up, the island itself shows it - thin rain across it, lightning now and then, a drifting amber haze -
  live until it stops (24 fps, asleep while a game is in front). Settings > Widgets > Rain and dust storm alerts.
- **Downloads in progress**: a download in any browser (Brave, Opera, Chrome, Edge, Firefox) shows on the island with its name,
  size so far and speed; click it for the Downloads folder. The finished card (Open / Show) is as before.
- **Spotify up next**: hover the music card and the line under the artist says what's next in your queue; click it to skip there.
  Needs your own free Spotify app's Client ID (Settings > Spotify explains the 2-minute setup); no password or secret is stored.

## v1.11 — the score at once, colours from your wallpaper, occasions, smaller cards

- **A goal changes the score at once**: the old number flies off and the new one slams in with a ring in the scoring team's
  colour, under a second after the card opens; "G⚽AL" with the team's crest now takes over only the scoring side, so the score stays
  in view. The live score on the resting island jumps straight to the match that just scored.
- **Colours from your wallpaper** (Settings > Appearance, on by default): the island takes a soft, readable colour from your desktop
  picture and changes with it (slideshows too); the album's colour still wins while music plays.
- **Occasions** (on by default): once a day the first card that opens carries a short moment - snow in winter, lanterns and a
  crescent in Ramadan, gold and green sparkles for Eid, fireworks at New Year, stars on Champions League nights; Ramadan, Eid and
  New Year also get a greeting card. Try them from a terminal: `PCDynamicIsland.exe --widget occasion-ramadan`.
- **Smaller cards** by default (Settings > Appearance > Card size: small, normal, large); the resting island keeps its size.
- **In-game bar**: only over the game in front (a game left running no longer puts it over Claude, launchers or other apps).
  Games in exclusive *Fullscreen* (VALORANT's default) let Windows draw nothing on top: the island now says so once after the
  game, with the fix - set the game's display mode to *Windowed Fullscreen* / *Borderless*.

## v1.10 — in-game bar, match centre, player of the match, lighter and more colourful

- **In-game bar**: over a fullscreen game a slim, see-through capsule shows FPS, CPU and GPU load and heat (with Argus Monitor's data
  API on), ping, who's talking on Discord and the time. Numbers stay soft white and only turn amber or red when something needs a
  look. A goal, a VAR decision or a red card of your matches, a part running hot or the mouse running low slide into it for a few
  seconds. It is click-through, never takes the focus, redraws about once a second and sits in the corner you pick
  (Settings > Smart features). FPS is counted from DirectX's own frame events (DirectX 9-12; not Vulkan or OpenGL): it needs
  administrator rights or the *Performance Log Users* group, otherwise the bar shows everything else.
- **Light while you play**: the island drops its moving effects, runs below normal priority and gives back unused memory while a
  fullscreen game is in front.
- **Lighter everywhere**: endless animations (neon ring, aurora, breathing dots, the live-match pulse) run at 20-30 fps and stop
  when they're not on screen; rolling digits and music bars are capped at 60 fps on high-refresh screens; a match card sleeps
  between its live-dot frames. On a 240 Hz screen the resting island went from about 10 % of one CPU core to about 4 %.
- **Match centre**: click the live score on the island for the score bug, a bar showing who has been pushing over the last ten
  minutes, and the latest moments (shots, corners, cards, subs, goals) from the live commentary; *More* shows eight, *Stats* the
  live stats. It follows the match while it's open.
- **Full time**: the card names the player of the match (goals, assists and shots on target from the commentary) and has a
  *Highlights* button (a YouTube search for the match).
- **Live score ticker** now takes turns through every live match of your leagues, not only the first league with a live match.
- **12-hour clock** (Settings > Appearance, on by default): kick-off times, meetings, reminders and the in-game bar read 8:30 PM.
- **Colour**: every kind of card has its own colour - a tinted icon tile, a soft glow behind it and a matching progress bar - and
  open cards sit on dark glass lit from above instead of flat black.
- **GOAL in the score bug**: when a goal goes in, the score bug turns into the scoring team's colour and reads "G⚽AL" with that
  team's crest and tag (the broadcast look), then wipes away and the new score rolls in.
- **Updates that arrive on slow lines**: each release also carries a small package with only the app's own files (about 1 MB
  instead of 70 MB); the island uses it whenever its bundled .NET runtime is the same, else the full ZIP. Downloads resume where
  they stopped (across failures and restarts) instead of starting over, have no 5-minute cut-off, and a check that can't reach
  GitHub is retried after two minutes instead of an hour.
- **Fixed**: during live matches the scoreboard replaced whatever football card was on show (a goal celebration included) every
  few seconds.

## v1.9 — VAR, the table as it stands, line-ups on a pitch, score predictions

- **VAR**: when a goal is taken away, a purple *Goal disallowed* card says whose goal was ruled out, the score bug winds the goal
  back, and (your team) the keys show the referee's TV screen, then the goal light flickers and goes out.
- **The table as it stands**: while matches are live the league table counts them at their current score, re-sorts, and shows
  green / red arrows for who moved and a red mark for who is playing now. It updates with every goal while it's open, and a goal
  card says where the scoring team now sits ("now 1st ▲1").
- **Line-ups on a pitch**: *Line-ups* on the pre-match card draws both starting XIs in their formation on a pitch (shirt colour,
  number, name), the lines running out from the goalkeepers.
- **Guess the score**: *Predict* on the pre-match card opens a small capsule over the island (arrows, scroll or type "21").
  3 points for the exact score, 2 for the winner and margin, 1 for the winner; the full-time card shows how your guess did and
  your points this week. Tray > *My score predictions* lists them.
- **Form**: the pre-match card shows both teams' last five results as green / grey / red dots.

## v1.8 — a new scoreboard, crests and faces, a celebration for every league

- **New score bug**: a glass capsule, each side washed in its team's colour, big crests, the score large in the middle with the
  live minute under it and a hairline in the competition's colour. The league scoreboard rows match it: the winner reads bold after
  full time, live rows get a red edge, kick-off times sit in a small pill.
- **Crests**: decoded sharp (they were 64 px), their empty margins trimmed so every crest fills its badge the same way; bright
  crests stand on their own, dark ones (Juventus, Man City) sit on a light badge so they still show on the black island.
- **Player faces**: the scorer's Wikipedia photo is cropped around the face with Windows' own face detector (on your PC, nothing
  uploaded), on a lit backdrop in the team's colour. The photo lookup is kept for 30 days, so Wikipedia isn't asked again.
- **Every competition celebrates its own way**: Premier League neon streamers, LaLiga fire and embers, Serie A silk ribbons,
  Bundesliga pyro, Ligue 1 lightning, a spinning ring of stars on European nights, drum rings and falling gold for the African club
  competitions, gold coins in the Saudi Pro League and the Club World Cup, fireworks at the World Cup and AFCON, ticker tape in the
  FA Cup. The banner says it in the competition's language: GOAL! / ¡GOL! / TOR! / BUT! / GOLO! / جووول!
- **Goals arrive faster**: a league with a live match is now checked every 6 seconds (was 20), only the leagues that are due are
  asked, all at once (a slow or quiet league no longer holds up a live one), and the goal card goes out before anything else.
  When the score moves before the scorer is known, the goal shows at once and the name and photo fill in on the same card later
  (it used to celebrate the same goal twice, and could look up the team's name as if it were a player).
- **Fixed**: the Logitech G HUB mouse battery never showed (the connection to G HUB timed out every time); a volume level that
  wasn't known yet broke every later slider animation; a repeated Bluetooth line no longer fills the log.

## v1.7 — the island on your RGB lights, yellow cards and penalties, a promo reel

- **RGB lighting**: the island's moments light up your keyboard, mouse and PC, then your own lighting comes back. It talks to
  **OpenRGB** (free; almost every brand: motherboard, RAM, graphics card, keyboards, mice, strips - open it and turn on *SDK Server*,
  port 6742) and to **Logitech G HUB** (its own lighting SDK, nothing bundled). Keyboards report their key grid, so the moments have
  shapes:
  - a **goal** of your team sweeps its colours diagonally across the keys (a white kit gets gold);
  - a **yellow or red card** rises into the middle of the keyboard like the referee holding it up, and flashes twice;
  - a **penalty**: the spot beats like a heart, the shot flies into the top corner, then the keys flood with your team's colours
    (a miss just puffs at the corner);
  - **full time**: a win waves your team's colours, a draw breathes white, a loss lets the light down like a curtain;
  - **volume / brightness** changes fill the keys like a slider; a notification flashes its app's colour once (never at quiet
    hours); a ping spike blinks red twice; heat breathes orange; a finished download sweeps green;
  - **music** breathes with the bass in the album's colour (not during games or calls).
  Settings > Devices > RGB lighting has the switches and *Test the lights*. Windows' own Dynamic Lighting isn't used: it only lets
  an app drive the lights from the background when the app is installed as a signed package.
- **Yellow cards and missed penalties** are now read from the live scoreboard (yellow cards only from your team's matches).
- **Fixed**: some symbols showed as garbled text (`Â·`, `Â°`, `âš½`) in a few cards and the live match bubble.
- **Promo reel recorder** (tray command `reel`): plays a scripted tour on the island and records the island itself - never the
  screen behind it - as transparent frames, with the RGB colours of every frame; your real music, notifications and badges are
  held back while it records.
