# A catalogue of the island's looks (one picture per state)

Draws every card, chip and window of the island into its own PNG, from the island's own visuals (never from the screen), then lays them
out on labelled sheets. Used to hand a designer (or another AI) the whole UI at once, and to compare the UI before and after a redesign.
Nothing real is read: the copy that draws them has its own data folder and every widget that reads the real PC is switched off; only the
island's *look* settings are copied from the real `settings.json` (an allow-list in `shots.ps1`), and that file is never written.

1. **Draw** - `powershell -File shots.ps1 -Out C:\some\folder` starts a copy of the island with its own `PCDI_DATA_DIR`, runs
   `--widget tour-shots` (App.Tour.cs: the film's made-up scenes, but a picture per scene instead of a recording, plus the PC mood, the weather
   cards, the ten looks, the windows beside the island, the corner / edge-dock / tucked states) and stops the copy. About 9 minutes; the
   island is invisible while it works (its windows that open apart are moved off the screen at once). One fixed look (Aurora) and no night
   sky so the pictures match; `-Night` keeps the night sky (the user's own look settings) for the night samples. Needs a Release build:
   `dotnet build src\PCDynamicIsland\PCDynamicIsland.csproj -c Release`.
2. **Sheets** - `powershell -File sheets.ps1 -In C:\some\folder -Out C:\some\sheets` (`-Set night` for the night samples). Ten sheets, so they
   fit in one Gemini message (the cap is ten pictures). The groups and captions are the lists at the top of the script; add a scene there
   when you add one to the tour.

Pictures are 2x (`IslandWindow.SaveStill`), the windows 1.25-1.5x (`Views/Stills.cs`).
