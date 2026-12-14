# Culprit

[![GitHub Downloads (all assets, all releases)](https://img.shields.io/github/downloads/Valiice/Culprit/total?style=flat-square&color=blue)](https://github.com/Valiice/Culprit/releases)
[![GitHub Release](https://img.shields.io/github/v/release/Valiice/Culprit?include_prereleases&style=flat-square&color=green)](https://github.com/Valiice/Culprit/releases/latest)
[![GitHub License](https://img.shields.io/github/license/Valiice/Culprit?style=flat-square&color=orange)](LICENSE.md)
[![GitHub Issues](https://img.shields.io/github/issues/Valiice/Culprit?style=flat-square)](https://github.com/Valiice/Culprit/issues)
[![Download Latest Zip](https://img.shields.io/badge/Download-Latest%20Zip-blue?style=flat-square)](https://github.com/Valiice/Culprit/releases/latest/download/Culprit.zip)
[![Discord](https://img.shields.io/badge/Discord-Join-5865F2?style=flat-square&logo=discord&logoColor=white)](https://discord.gg/ZAsNMsjfpV)

Finds the plugin behind your stutter.

Culprit watches every other Dalamud plugin's draw time, update time and error output. When one of them stalls a frame, eats frame time steadily, or throws repeatedly, Culprit shows a Dalamud notification naming that plugin.

## Installation

1. Add my custom plugin repository: [https://raw.githubusercontent.com/Valiice/DalamudPluginRepo/master/repo.json](https://github.com/Valiice/DalamudPluginRepo)
2. Search for **Culprit** in the Plugin Installer.
3. Install and Enable.

Not on the official repo. Alternatively, build with `dotnet build Culprit/Culprit.csproj -c Release` and load `Culprit/bin/Release/Culprit` as a dev plugin.

## Usage

- `/culprit` opens the window.
- `/culprit pause` and `/culprit resume` stop and restart detection.
- `/culprit reset` clears counters and the incident log.
- `/culprit report` saves a text report you can share.

The window is one card. The Live view shows each plugin's latest and longest draw and update times, its 5 second average with a bar against the sustained limit, and how many errors and incidents it has caused. It hides quiet plugins by default; tick "Show all plugins" to see every loaded plugin instead of just the offenders. The "Copy report" and "Save report" buttons give you the same plain text report as `/culprit report`, saved to `%AppData%\XIVLauncher\pluginConfigs\Culprit\culprit-report.txt`. The Incidents view lists everything Culprit caught, with a Copy button for bug reports. The cog in the header opens the settings: thresholds, the cooldown, the ignore list and the "Debug trace" box. The trace writes every long frame, incident, toast decision and Dalamud hitch warning to `trace.log` in the same folder as the report, for debugging Culprit itself.

## What counts as a hiccup

- Stall: a plugin's draw or update took longer than the stall limit in one frame (default 40 ms).
- Sustained: a plugin averaged more than the sustained limit per frame over a window (default 3 ms over 5 s).
- Errors: a plugin logged at least the error count within the error window (default 5 in 60 s).
- Unattributed: the whole frame was long but no plugin crossed the stall limit. Logged, not shown, unless you enable it. The entry lists what the measured plugins cost in that frame and the top three, so a total far below the frame time means the time went somewhere Culprit cannot see.

A plugin that keeps misbehaving is reported less and less often, doubling the gap each time up to an hour, so a permanently broken plugin does not spam you.

By default a plugin must stall or drain again within 10 minutes, and at least 10 seconds after it started, before Culprit shows a toast, so a one-off cost like a plugin opening a window for the first time stays quiet; the Incidents view still records every occurrence.

Culprit stays quiet while zoning, in cutscenes, and for 5 seconds after any plugin loads or unloads, and for 5 seconds after a zone change finishes.

## How it works

Dalamud already times every plugin's draw and update callbacks for its own Plugin Statistics window (`/xlstats`), but that tracking is off by default and has no alerts or history. Culprit turns it on, reads those numbers each frame, and applies the rules above. It also listens to Dalamud's log stream to count errors per plugin.

Those counters are Dalamud internals, not public API. If a Dalamud update changes them, the window shows a red pill for the signal that became unavailable and Culprit keeps running with what is left.

Update handlers are matched to plugins through Dalamud's own subscription lists, which also covers static handlers and shared libraries, and Dalamud's internal handlers appear as "Dalamud (internal)". That row sums Dalamud's own per-frame work, which includes callbacks plugins register through Dalamud events, so a toast on it can mean a plugin callback that Dalamud invoked directly.

Turning on Dalamud's update-time tracking has one side effect on other plugins: while it is on, Dalamud logs their update-handler exceptions as a generic framework error without the plugin name, and the dev-plugin error toast does not appear. Culprit still attributes those errors through the exception's stack trace. Unloading Culprit restores the previous setting.

## Limitations

- Time spent inside a plugin's game hooks is not measured by Dalamud and so not by Culprit. It can only show up as an unattributed stall.
- Memory use cannot be attributed to a plugin and is not tracked.
- Incidents are kept in memory only and are gone after a restart.
- Because it reads Dalamud internals, Culprit is not eligible for the official plugin repository.
- If you untick the tracking boxes in /xlstats, Culprit stops receiving draw or update times and says so with a pill in the window.

## Privacy

Nothing leaves your machine. Culprit reads other plugins' timing numbers and error messages, never their data.

## Help and support

Questions, bug reports and ideas are welcome on Discord: [join Vali's Plugins](https://discord.gg/ZAsNMsjfpV).

The plugin is free and stays free. If you want to say thanks, you can [buy me a coffee on Ko-fi](https://ko-fi.com/valiice). A donation is only a thank-you and buys nothing extra.

## License & Copyright

Copyright © 2026 Valiice

Culprit is licensed under the GNU Affero General Public License v3.0; see [LICENSE](LICENSE.md) for details. You are free to use, modify, and redistribute the source code, provided derivative works keep the same license, credit this project with a link back to [https://github.com/Valiice/Culprit](https://github.com/Valiice/Culprit), and retain this copyright notice.
