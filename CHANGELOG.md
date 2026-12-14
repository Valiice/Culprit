# Changelog

## 1.2.0 (2026-12-14)
- New: A "What's new" window shows the changes once after each update.
- New: Vali's Plugins now has a Discord for help, ideas and release news. Join from the Discord button in the header.
- New: A setting to hide the Support and Discord buttons.

## 1.1.0 (2026-12-13)
- Improved: Names a plugin when its window drawing and background work together slow a frame past the limit.
- Improved: Keeps the biggest freeze when a plugin stalls several frames in a row, instead of only the first.
- Improved: Fewer pop-ups. A single burst, like a plugin opening its window, no longer counts as a repeat.
- Improved: Incidents are explained in plain sentences; hover a row to read the full text.
- New: Tooltips on every column, button, rule and setting.
- New: The incident list now survives reloads and crashes.
- New: Right-click any slider to reset it to its default.
- Improved: The window header stays in place while you scroll.
- Fixed: Slow frames while the game is in the background are no longer reported.
- Fixed: Culprit now names its own stalls instead of hiding them as "no plugin".
- Improved: Lower overhead. Plugin loads no longer cause a long Culprit tick, and the debug trace is written in the background and stays under 5 MB.

## 1.0.0 (2026-10-01)
First release.
- New: Names the plugin behind a stall, a steady frame time drain or repeated errors, in a notification.
- New: Live and Incidents views, and a shareable report with /culprit report.
