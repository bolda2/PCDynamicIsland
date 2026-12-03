# Troubleshooting

Logs: `%AppData%\PCDynamicIsland\app.log` (tray menu -> *Open log folder*). Settings: `%AppData%\PCDynamicIsland\settings.json` (delete it to reset everything).

| Symptom | Likely cause / fix |
|---|---|
| `Build.bat` says .NET SDK missing | `winget install Microsoft.DotNet.SDK.8`, then reopen the window. |
| Restore fails | NuGet needs internet (nuget.org). Check proxy/firewall; read `artifacts\logs\restore.log`. |
| Island not visible | Tray -> uncheck *Hide island*; a fullscreen app may be hiding it (disable *Hide during fullscreen*); check the selected monitor in Settings. |
| Island visible but no Spotify info | Spotify must be running and publish media info to Windows (Windows volume flyout should show the track). Check `app.log` for `GSMTC`. Try turning *Spotify only* off. |
| Artwork appears a second late | Expected: Spotify publishes the thumbnail after the title; the island retries up to 3 times. |
| Progress bar is slightly off | Spotify updates its timeline sparsely; the island extrapolates between updates. |
| Visualizer moves when Spotify is paused | It shows the *system master output* peak (all apps), not Spotify alone. |
| Visualizer looks random | Peak meter unavailable -> fallback simulation (see log). |
| No toast mirroring | Windows only grants the notification-listener API reliably to apps with package identity (MSIX). Log line `Toast listener access = ...` shows the result. Use `--notify` for custom messages. |
| Hotkeys do nothing | Another program owns Ctrl+Alt+Space/Left/Right (see log), or disable them in Settings. |
| Island hides during a video | Fullscreen video counts as fullscreen; turn off *Hide during fullscreen*. |
| SmartScreen warning on first run | The exe is unsigned. *More info -> Run anyway*, or code-sign your build. |
| Won't start at login | Check Task Manager -> Startup apps; Windows may disable entries. Registry: HKCU\...\Run\PCDynamicIsland. If you move the folder, toggle *Start with Windows* off/on. |


## VLC does not show up (v0.2)
VLC 3.x publishes no Windows media controls. Enable its web interface: VLC > Tools > Preferences > Show settings: **All** > Interface > Main interfaces: tick **Web**; then Main interfaces > **Lua** > Lua HTTP > set a **password**; restart VLC. Enter the same password (and port, default 8080) in Settings > Media. Check `%AppData%\PCDynamicIsland\app.log` for "web interface rejected the password" / "not reachable".

## Weather shows "unavailable"
Type a city in Settings > Widgets, or allow location access (Windows Settings > Privacy & security > Location > "Let desktop apps access your location"). The widget needs internet access to open-meteo.com.

## Clipboard preview shows nothing
It is off by default (Settings > Widgets). Text that looks like a password/token/card number, and content marked by password managers as "exclude from history", is intentionally never shown.
