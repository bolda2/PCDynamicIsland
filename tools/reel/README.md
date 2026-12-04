# Promo reel

Makes the vertical (1080x1920) promo video from the island's own frames.

1. Record: `PCDynamicIsland.exe --widget reel` - the island plays a scripted 39.5 s tour and writes transparent PNG frames
   (plus the RGB colours of every frame) to `%APPDATA%\PCDynamicIsland\reel`. Nothing behind the island is captured, and your real
   music, notifications and badges are held back while it records.
2. Captions (Arabic, shaped by WPF): `powershell -File captions.ps1 -Out text`
3. Soundtrack (original, made with numpy): `python music.py reel.wav`
4. Video: `python compose.py "%APPDATA%\PCDynamicIsland\reel" text ..\..\src\PCDynamicIsland\Assets\AppIcon.png reel.wav reel.mp4`

Needs Python with `numpy`, `opencv-python-headless` and `imageio-ffmpeg` (it brings its own ffmpeg).
