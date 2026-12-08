# CompactPerf

A tiny always-on-top widget that shows what the Windows 11 Task Manager **Performance** tab shows
(CPU, memory, disk, network, GPU) in a strip for the corner of a monitor. C# / .NET 10 / Avalonia 11.

**Download for Windows 11 (64-bit), version 1.0.0:**
[Installer (37.5 MB)](https://fxms.net/compactperf/CompactPerf-1.0.0-win-x64-setup.exe) ·
[Portable zip (49.3 MB)](https://fxms.net/compactperf/CompactPerf-1.0.0-win-x64.zip) ·
[SHA-256 checksums](https://fxms.net/compactperf/SHA256SUMS.txt) ·
[fxms.net/tools](https://fxms.net/tools/)

See [PLAN.md](PLAN.md) for the design and phases, and
[mockup/compact-perf-mockup.html](mockup/compact-perf-mockup.html) for the target look.

## Support

CompactPerf is free and open source (MIT). If it has earned a place on your screen, you can support its
development and the next projects (games and other apps are on the way):

[![Ko-fi](https://img.shields.io/badge/Ko--fi-tip-ff5e5b?logo=ko-fi&logoColor=white)](https://ko-fi.com/visioneeg)
[![Patreon](https://img.shields.io/badge/Patreon-become_a_patron-f96854?logo=patreon&logoColor=white)](https://www.patreon.com/cw/VisionEEG)

The same links sit in the widget's menu under "About CompactPerf" and under the Sponsor button on this page
(`.github/FUNDING.yml`).

## Run

```bash
dotnet run --project src/CompactPerf
```

The window appears at the top-right corner of the largest monitor: one row of cards (CPU, Memory, Disk,
each network adapter, GPU). Each card has one bold line — its name (plus the clock for the CPU) on the
left and its main number on the right — over its graph, with the other values (used/total GB, media type, send rate, dedicated GPU
memory and temperature) in the graph's top-left corner: one small usage graph per logical processor
for the CPU, each on a cell colored from blue at 0 % to green at 100 %, and a card whose number passes
80 % blends its background toward dark red (fully red at 100 %), and
60-second graphs for the others (the network one auto-scales and prints its axis maximum top right; the GPU
one draws usage solid and dedicated-memory use dashed, with used/total GB and the temperature bottom
right). The memory graph is layered: under its curve, the five apps with the most private memory (Task
Manager's Memory column; processes of the same name added up, refreshed every 5 s) are stacked from the bottom,
biggest first, each as thick as its share of the physical memory, with the rest of the used memory above them,
all in shades of the memory purple: the biggest app lightest, each smaller one a step darker, the rest darkest.
The graph zooms to the used memory (its top, e.g. 40 %, is printed top right), since single apps are thin on a
0–100 % scale. Pointing at a graph (memory, disk, network, GPU) marks the sample under the pointer and reads it
out in a tooltip: when it was taken ("Now", "12 s ago"), then each curve's value after its key — the used memory,
the active time, receive and send, utilization and dedicated memory — and on the memory graph every layer
("Everything else" and the five apps, top to bottom as stacked, each with a swatch of its color and its amount),
the one under the pointer in bold. The readout follows each new sample while the pointer rests. A click on a graph
pins the readout of that sample: a point stays on it and its popup stays open for 5 s, even when the pointer moves
away (a click on another sample moves the pin). While a Wi-Fi adapter is connected the wired adapters (Ethernet, VPN, TAP) are not shown; the menu
item "Hide wired adapters while Wi-Fi is connected" turns that off. The network card also turns dark red when
the internet stops answering: every 5 s the widget opens a TCP connection to 1.1.1.1 on port 443 and closes it
at once without sending anything (8.8.8.8 and Cloudflare's IPv6 address are tried only when that fails); one
failed round turns the card half red, two in a row fully red, and the details row shows "Internet Yes / Failing /
No". With no adapter up at all the card stays, showing "–", so a lost link reads as red rather than as a missing
card. The menu item "Check the internet connection" turns the check off. While the computer runs on its battery,
a slim battery card sits right of the others: the charge, a number without its % sign, on the cards' line and,
under it, ten bars that fill from the bottom (one per started 10 %), green, yellow at 25 % and below, red at 15 %
and below, the number turning yellow and red with them; its tooltip gives the system's estimate of the time left.
The window widens by the card's width when it appears and narrows again when the power is plugged back in, so the
other cards keep their size (a widget in the right half of its screen, like one in a right corner, keeps its right
edge); the menu item "Show the battery while on battery power" turns it off. Right of the cards, a slim bar holds the
toggles folded away: point at it and it unfolds over the cards' edge, and it folds again when the pointer
leaves. Drag the widget anywhere: it snaps to the nearest corner while the snap toggle (also "Snap to corner"
in the menu) is on — its icon shows the widget tucked into that corner — and stays where you drop it while
the toggle is off (it is only moved back inside the screen if it leaves it), so it can be parked off a
maximized window's close button. When the monitor it sits on is turned off or unplugged, it waits in the same
corner of another screen and goes back as soon as that monitor returns. Starting the app again while it is
running brings the widget to its place, in front of the other windows. The pin toggle (also "Always on top" in the menu) keeps the widget above other
windows; off, other windows can cover it, and a click on it brings it forward without taking the focus.
Resize it from any edge or corner: the content scales to the window, so a
wider window means bigger text and graphs, a taller one means taller graphs, and a square or narrow one
reflows into 2–3 rows or a column (the arrangement that lets the tiles be biggest is picked). Click a
tile's title line (the CPU tile anywhere) to pin its Task Manager detail fields under the grid, right-click for the menu (update speed, window
size presets for 1 / 2 / 3 rows or 1 column at the current scale, reset to 100 %, opacity, snap to corner, always on top, click-through,
hide behind full-screen apps, show virtual network adapters, hide wired adapters while Wi-Fi is connected,
check the internet connection, show graphs row, show the battery while on battery power, start with Windows, unpin,
open Task Manager, about, exit). **Ctrl+Alt+Shift+P** toggles click-through from anywhere; while it is on, clicks go to
the window beneath and the menu cannot be opened, so the hotkey is the way back. The widget hides itself
while a full-screen app is in front on its monitor and pauses sampling while the session is locked or the
machine sleeps.

The app icon also sits in the notification area (behind the taskbar's "show hidden icons" arrow until you drag
it out): a left click hides the widget or brings it back, and its menu toggles click-through, opens Task
Manager or the About dialog and exits — the way out when the widget is click-through or hidden.

Windows 11 (24H2 and later) only reveals the Wi-Fi SSID, type and signal to desktop apps that have Location
access (Settings > Privacy & security > Location > *Let desktop apps access your location*); without it the
widget shows those three fields as "–" and notes it once a minute in the log. The rates and IP facts do not
need it.

## Probe mode

Prints every sampled value once per second, for side-by-side comparison with Task Manager, plus the
time each sampler took. Run the built exe directly (the GUI subsystem exe only prints when started from
a console; `dotnet run` swallows the output):

```bash
dotnet build src/CompactPerf && src/CompactPerf/bin/Debug/net10.0/CompactPerf.exe --probe 10
```

The same lines are appended to the log file, so the output is never lost.

## Debug switches

- `--screenshot <file.png> [--delay s] [--size WxH] [--pin cpu|mem|disk:0|net|gpu:0]`: render the window
  content to a PNG after the delay and exit; `--size` and `--pin` set the window size and the pinned tile for
  that run without touching the saved settings.
- `--no-sampling`: run the window without the sampler (measures the UI's idle cost).
- `--no-ui-update`: sample but never touch the UI (measures the sampler's cost inside the app).
- `--autostart on|off|status`: manage the start-at-login entry without the window.
- `--selftest`: 76 checks of the pure logic (GPU counter grouping for several adapters, disk instance names,
  number formats, reflow and the best-fit scale, sparkline ring, settings round trip, the internet check's
  failure count, the top-apps grouping, the memory layers' hit test and scale, the graphs' hover readout, the
  battery's power status and its card's bars and colors, the Linux fixture tree); exit
  code 0 when all pass.
- `COMPACTPERF_FAULT=gpu` (or cpu, memory, disk, network, battery, pdh) in the environment makes that sampler fail
  every tick, to see the dash and the once-a-minute log line; `COMPACTPERF_FAULT=internet` makes every internet check
  round fail, to see the network card turn red. `--probe` prints the check's answer and the battery too.
- `COMPACTPERF_BATTERY=20` runs the widget as if on battery at 20 %, to see the battery card on a plugged-in
  machine. At run time the window message `WM_APP + 3` does the same (wParam: the percent + 1; 0 goes back to the
  real power state).

## Publish and soak

```bash
powershell -ExecutionPolicy Bypass -File scripts/publish.ps1
```

produces `publish\win-x64\CompactPerf.exe`, a framework-dependent single-file ReadyToRun build (the target
machine needs the .NET 10 desktop runtime). `-Rid linux-x64 -SelfContained` produces a Linux build that needs
no runtime on the target (about 110 MB); `-Rid osx-arm64` once the macOS provider exists.

```bash
powershell -ExecutionPolicy Bypass -File scripts/release.ps1
```

builds the Windows x64 release in `publish\release\<version>` (the version comes from `CompactPerf.csproj`): the
self-contained app, signed, as `CompactPerf-<version>-win-x64.zip` and as a per-user installer,
`CompactPerf-<version>-win-x64-setup.exe` (Inno Setup 6; no admin rights, a Start menu entry, start at sign-in
on by default; it asks you to exit a running widget first), plus `SHA256SUMS.txt`. Signing goes through Azure
Artifact Signing: `scripts/sign.ps1` lists the one-time setup (the signing client, the Azure CLI, `az login` and
`scripts\signing.json`, copied from `signing.sample.json`). `-NoSign` builds the same files unsigned.

## Linux

The Linux provider reads `/proc`, `/sys`, `iw` and NVML (PLAN.md §3.7). It was developed on Windows against a
recorded fixture tree (`--selftest` runs those checks on any OS), so on a real Linux desktop please run

```bash
./CompactPerf --selftest
```

```bash
./CompactPerf --probe 10
```

next to `top`, `free -m`, `lsblk` and `ip -br link`, then start it normally; `--screenshot out.png` renders the
window to a file. Start at login writes `~/.config/autostart/compactperf.desktop`. Wayland desktops run it
through XWayland (always-on-top and corner placement are the compositor's call there).

```bash
powershell -ExecutionPolicy Bypass -File scripts/soak.ps1 -Minutes 60
```

watches the running widget's private bytes, working set, handles and threads and prints the trend.

Measured after P1 (Release, software rendering, 10 Hz render timer): about 1.2 % of one core and 79 MB.

## Icon

`src/CompactPerf/Assets/app.ico` (the exe and window icon) and `app.png` (for the Linux desktop entry) are
drawn by

```bash
python scripts/make_icon.py
```

(needs Pillow): a dark rounded tile with five bars in the series colors, laid out per size so the 16 px
one stays crisp.

## Files it writes

- `%LocalAppData%\CompactPerf\settings.json` — window size and position, update speed.
- `%LocalAppData%\CompactPerf\log.txt` — startup facts (adapters, disks, GPUs, window styles) and errors.

## Status

- P0 scaffold, P1 Windows metrics provider, P2 tiles with the responsive grid, P3 behaviour, P4 hardening: done.
- UI revision (2026-10-25): bold titles, larger text, a graph row under every tile, content that scales with
  the window, resize from every edge, app icon.
- P5 Linux provider: built and fixture-verified; a run on a real Linux machine is still to do.
- P6 macOS: see PLAN.md §8.

## License

[MIT](LICENSE) — © 2026 Laurent Allen Guerard. The components bundled into a published build (Avalonia, SkiaSharp,
HarfBuzzSharp, ANGLE and what they carry) are MIT or BSD licensed; see
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), which `scripts/publish.ps1` copies next to the binary.
