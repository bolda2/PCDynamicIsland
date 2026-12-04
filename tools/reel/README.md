# Promo reel

Makes the vertical promo video (1080x1920, 60 fps) from the island's own frames.

1. **Record**: `PCDynamicIsland.exe --widget reel` - the island plays a scripted 39.5 s tour (music, a goal, yellow and red cards,
   a penalty, full time, a message, who's eating the internet, the control center) and records itself - never the screen behind
   it - to `%TEMP%\PCDynamicIsland-reel`: one frame each time the island draws (raw premultiplied BGRA, zlib), stamped with the
   exact time WPF drew it, where the pill was, and the RGB colours of that moment. Your real music, notifications and badges are
   held back while it records, and your position / size settings come back afterwards.
2. **Captions and callouts** (Arabic, shaped by WPF): `powershell -File captions.ps1 -Out text` and
   `powershell -File labels.ps1 -List labels.txt -Out labels` (`labels.txt` is written from `labels.py`).
3. **Soundtrack** (original, made with numpy): `python music.py reel.wav`
4. **Video**: `python compose2.py "%TEMP%\PCDynamicIsland-reel" text labels ..\..\src\PCDynamicIsland\Assets\AppIcon.png reel.wav reel.mp4`
   - every video frame is built for its exact moment (two captures are blended when the change between them is small, the nearer
     one is used when something moves fast);
   - the island sits in the middle and the camera fits each card to the width;
   - callouts point at the details, pinned to the pill as it moves; the keyboard shows the light show's real colours.
   - `STILLS=1.5,9,20` instead of a video writes a contact sheet of those moments.

Needs Python with `numpy`, `opencv-python-headless` and `imageio-ffmpeg` (it brings its own ffmpeg).
