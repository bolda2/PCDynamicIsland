# Promo tour

Makes the long landscape promo video (1920x1080, 30 fps, Arabic captions, calm soundtrack) from the island's own frames.
Everything is local; the island is recorded off-screen (never the screen behind it) and nothing real is read: the tour uses made-up
messages, matches, files and calendar, and the copy that records it runs with its own data folder and with every widget that reads
the real PC switched off.

1. **Record** - `powershell -File tour.ps1` starts a copy of the island with its own `PCDI_DATA_DIR` (so it has its own lock and pipe and
   never talks to the installed one), runs `--widget tour` (App.Tour.cs: about 60 scenes on the soundtrack's bars) and stops the copy.
   The island is invisible on the screen while it records. Output: `%TEMP%\PCDynamicIsland-tour` (frames, `frames.csv`, `scenes.csv`).
   The scene clock starts before the recorder's first frame (it clears the old frames first): everything here subtracts `scenes.csv`'s
   `rest` time.
2. **Words** - `python plan3.py` writes the caption and callout tables; `powershell -File captions3.ps1 -List captions3.tsv -Out caps` and
   `powershell -File tags3.ps1 -List tags3.tsv -Out caps` (chapter tags) and `... -List labels3.tsv -Out labels` (callouts) draw the
   Arabic with WPF. Callout anchors are in the pill's own units: `python anchors.py FRAMES scenes.csv out.png scene:seconds ...` shows
   the island with a grid to pick them; `python review.py ...` makes contact sheets.
3. **Music** - `python calm.py soundtrack.wav SECONDS scenes.csv OFFSET` (numpy only; OFFSET = the `rest` time minus 0.05).
4. **Video** - `python compose3.py FRAMES scenes.csv caps labels ../../src/PCDynamicIsland/Assets/AppIcon.png soundtrack.wav promo.mp4`
   (6 processes; `PARTS=n` changes that; `STILLS=10,20,30` writes a contact sheet instead).

Needs Python with `numpy`, `opencv-python-headless` and `imageio-ffmpeg`. The older vertical reel lives in `tools/reel`.
