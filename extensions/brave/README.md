# PC Dynamic Island - Brave bridge (MV3)
1. In PC Dynamic Island: Settings > Media > enable "Brave extension bridge". Note the port and copy the token.
2. Brave: `brave://extensions` > enable Developer mode > Load unpacked > select this folder.
3. Open the extension's Options, paste port + token, Save, Test connection.
The extension only talks to `http://127.0.0.1:<port>` (your own PC). It reads the page's MediaSession (title, artist, artwork, position) and executes
play/pause/next/previous/seek on request. It sends nothing anywhere else.
