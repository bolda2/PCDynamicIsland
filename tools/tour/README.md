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

## Video 2: every feature in under three minutes (plan4, compose4, explain4, music4)

The second cut is on a 120 bpm grid: every clip is a multiple of half a second, so every cut lands on a beat and the music follows it.

1. **Record twice.** `tour.ps1` (the whole tour, recording A) and `tour.ps1 -Cmd tour-extra` (recording B, about a minute: the goals from a
   dead ball and the live network card; frames go to `%TEMP%\PCDynamicIsland-tour2`). `python peek.py FRAMES out.png T1 T2 ...` shows the
   island at scene-clock moments of a recording.
2. **Plan** - `plan4.py` is the whole film: the clips (which stretch of which recording, at what speed, or which explainer), their Arabic
   titles, the callouts and the small texts of the explainers. `python plan4.py` writes `captions4.tsv` and `labels4.tsv`; draw them with
   `captions3.ps1 -List captions4.tsv -Out caps` and `tags3.ps1 -List labels4.tsv -Out lbl`.
3. **Explainers** - `explain4.py` draws, for the features that live outside the island (RGB keyboard, game wheel, match room, quick note,
   memory search, ...), a short animation each, with made-up data.
4. **Music** - `python music4.py soundtrack.wav` (numpy only): one harmony (C - G - Am - F), a different palette for each chapter, a motif of
   its own at the start of every clip and sounds made for the moments (the penalty whistle, the wheel's ticks, the keyboard's lights).
   `python music5.py soundtrack.wav` is the second version: an original trap-style instrumental (808s, hats, bells in a delay, a vowel choir)
   on the same grid and clips, made when the calm one was not liked. `python audit4.py soundtrack.wav` checks levels, how much sits on the scale, chapter loudness and the opening of every clip: nothing
   here is heard by the script, so listen once before sending it anywhere.
5. **Video** - `python compose4.py FRAMES_A FRAMES_B caps lbl AppIcon.png soundtrack.wav promo2.mp4` (8 processes with `PARTS=8`;
   `STILL_CLIPS=rgb@0.5,track COLS=4 ... out.png` writes a contact sheet; `TIMELINE=1` lists the clips).

## A film on a song you have (songscan, fit_song)

For a song you are allowed to use (the repo never holds one): `ffmpeg -i song.mp3 -ac 2 -ar 44100 song.wav`, then
`python songscan.py song.wav scan.npz` (loudness and tempo per ten seconds, and every hit) and
`python fit_song.py song.wav scan.npz durs.json song_cut.wav [start_min start_max]`: it picks where in the song to start and moves every cut of
the film onto a hit (a clip may grow or shrink by about a tenth; the goal, the lights and the end get the biggest hits), then cuts the song to the
film with a fade in and out. Render with `DURS_JSON=durs.json python compose4.py ... song_cut.wav out.mp4`. A song that is not yours to publish
will be claimed on GitHub or YouTube: keep such a cut for yourself.
