# PC Dynamic Island — design system

## Product context
A floating "Dynamic Island" for Windows 11 desktops (WPF app, always on top). It shows now-playing media, notifications and small live widgets,
and expands into cards on events, hover or mouse-wheel. JTBD: glanceable info without distraction. The owner wants it **visible but never
distracting**: it must not sit in the top-centre of the screen. It now rests in a quiet corner (default: bottom-right, just above the
Windows 11 taskbar clock, expanding upward) with a calm, dimmed resting state.

Key surfaces:
- Compact pill (34 px tall, 104–340 px wide): album art thumbnail left, mini visualizer right, small chips (timer badge, battery, network speed).
- Expanded media player (420 × 148): 72 px rounded artwork, title / artist / synced lyric line, progress bar, prev / play / next.
- Widget card (320–460 × 68–250): 44 px rounded icon tile, title, subtitle, optional body text, optional 4 px progress bar, up to two pill buttons.
- New widgets: animated weather (rain / snow / sun / clouds / thunder drawn as live motion inside the card), live football score
  (team crests as coloured circles with initials, score, minute, league), CPU / GPU temperature "pulse" (ring that glows warmer as
  temperature rises), charging animation (battery outline filling with a green liquid + bolt).

## Colour
- Island surface: pure black `#000000`; hairline border `rgba(255,255,255,0.11)` (calm look).
- Text: primary `#FFFFFF`, secondary `rgba(255,255,255,0.70)`, tertiary `rgba(255,255,255,0.60)`.
- Neutral fills: tile `rgba(255,255,255,0.13)`, track `rgba(255,255,255,0.20)`, button `rgba(255,255,255,0.15)` → hover `0.25`.
- Accent (default "Aurora"): `#5AC8FA`. Accent follows album art (softened: saturation 35–72 %, value 78–92 %).
- Status: green `#30D158`, orange `#FF9F0A`, red `#FF375F`, download blue `#64D2FF`.
- Desktop backdrop for mockups: Windows 11 "Bloom" wallpaper (deep blue), Windows 11 taskbar (dark acrylic, 48 px, centred icons, clock bottom-right).

## Typography
- Segoe UI Variable Display for titles (15–17 px SemiBold), Segoe UI Variable Text for body (11–13 px), Segoe Fluent Icons for glyphs.
- Use "Segoe UI Variable", "Segoe UI", system-ui as the CSS font stack. No serif or decorative fonts.

## Shape, spacing, depth
- Fully rounded pill (radius = height / 2); expanded cards radius 18–30 px depending on the current look.
- Padding 16–18 px inside cards, 8 px gaps, 44 px icon tiles with 12 px radius, buttons 30 px tall with 15 px radius.
- No drop shadows on the pill itself; a very soft ambient glow of the accent colour is allowed behind expanded cards.

## Motion
- Expand: spring (back-ease, ~460 ms) or one of the rotating looks (zoom, rise, bloom, elastic); content fades in after 130 ms.
- Collapse: smooth ease-in-out 400 ms. Resting pill dims to 45 % opacity when idle, 70 % when paused; full on hover.
- Rotating "looks" change the visualizer (bars / wave / dots / pulse) and player backdrop (aurora gradient, spotlight, glass, midnight, album wash).
