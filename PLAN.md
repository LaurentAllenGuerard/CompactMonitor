# Compact Performance UI — implementation plan

A tiny always-on-top widget for the top-right corner of a 4K monitor that shows what the
Windows 11 Task Manager **Performance** tab shows (CPU, Memory, Disk, Wi-Fi/Ethernet, GPU), with the
same numbers on Windows and the closest native equivalents on macOS and Linux, in about one eighth
of the screen area.

Companion file: [mockup/compact-perf-mockup.html](mockup/compact-perf-mockup.html) — the design mockup
of the first layout (thumbnail + numbers per tile, two densities); open it in a browser at 100% zoom to
see it at real size (1 CSS px = 1 DIP), drag the frame's corner or use the presets to watch the grid
reflow, and simulate a heavy-load state. The app has since moved to the card layout of §4.1 and a
continuous scale, so the app's own `--screenshot` output is the current reference.

## Status (2026-10-25)

P0 and P1 are built and verified on this machine (`src/CompactPerf`, Avalonia 11.3.22 on .NET SDK 10.0.402; the final win-x64 publish was made with 10.0.403 after an SDK update ran on the machine):

- The window sits in the top-right corner, borderless, dark, rounded by DWM, tool-window and no-activate
  styles set, topmost re-asserted every 5 s, draggable (snaps to the nearest corner) and resizable from
  its corner, with the context menu (update speed, open Task Manager, exit). Size and position persist.
- The Windows provider reads CPU, memory, disk, network and GPU with the sources in §3. Cross-checked:
  memory used/total exact, Wi-Fi SSID / 802.11ac / signal % / IPv4 / DNS suffix identical to `netsh`,
  GPU name and temperature identical to `nvidia-smi`, disk "SSD (RAID)" identical to `Get-PhysicalDisk`.
- Sampling cost per tick after warm-up: 1–4 ms, 9 ms on the ticks that query the WLAN service (every 3 s).
  The GPU Engine counters cost under 1 ms, so the D3DKMTQueryStatistics path is not needed; if it ever
  is, the SDK header on this machine is `C:\Program Files (x86)\Windows Kits\10\Include\10.0.26100.0\shared\d3dkmthk.h`
  (it asserts `sizeof(D3DKMT_QUERYSTATISTICS) == 0x328`).
- Whole-process cost, Release build, measured over 30 s windows with `Get-Process` (noisy to ±0.5 points
  between runs): UI idle floor 0.6 % of one core, + 0.2 % for sampling, + 0.4–1.0 % for updating the five
  text blocks once a second → about 1.2 % of one core, 0.04 % of this 32-thread CPU, 79 MB working set,
  18 threads. Two levers got it there and stay in the code: software rendering through a redirection
  surface (no D3D swap chain, no driver threads, 127 → 80 MB, and the widget never appears in its own GPU
  graph) and a 10 Hz render timer instead of Avalonia's 60 Hz one (idle 1.2 % → 0.6 %). The timer's
  constructor is hidden from Avalonia's reference assembly, so it is created by reflection with the default
  timer as fallback. The §7 target of 0.3 % was optimistic for a managed UI toolkit; the honest target is
  "under 1.5 % of one core, i.e. less than Task Manager's own 1–3 %", and P2 must draw each tile in one
  `Render` override rather than through many text controls to stay there.
- Lessons folded into the code: `GetAllNetworkInterfaces()` also returns the Wi-Fi filter-driver
  pseudo interfaces ("…-QoS Packet Scheduler-0000"), so an adapter must have an IP address to count;
  `dotnet run` swallows the probe output of a GUI-subsystem exe, so run the built exe directly.
- P2 is built too: each tile is one custom-drawn control (sparkline or meter, label, big and small number,
  reserved number widths, threshold colors, hover and pinned states), `ReflowPanel` picks the most columns
  that fit and lets a lone last tile span the row, density switches to compact when the height is tight,
  a click pins a tile's Task Manager detail fields under the grid, and the context menu has the window
  presets. The app's own screenshots at 1, 2 and 3 rows and 1 column match the mockup; the natural sizes
  it computes are 839 × 50, 549 × 92, 377 × 134 and 207 × 218 DIP against the mockup's 842 × 51,
  548 × 92, 374 × 133 and 210 × 214. Whole-process cost is unchanged at about 1.2 % of one core
  (87 MB, 14 threads) because the tiles redraw as a handful of geometries and cached text layouts.
- Two Avalonia facts that shaped the code: `Panel.Render` is sealed, so the hairlines are drawn by the tiles
  from flags the panel sets during Arrange; and the brush/pen types are `IImmutableBrush`/`ImmutablePen`
  (the palette class is `Palette`, because every control already has a `Theme` property).
- P3 is built: opacity (60–100 %) and click-through through the layered-window flags (the window is only
  layered while one of them is active), Ctrl+Alt+Shift+P as a global hotkey that toggles click-through
  (the only way back, since a click-through window has no context menu), start at login (HKCU Run key on
  Windows, LaunchAgent on macOS, autostart .desktop on Linux; `--autostart on|off|status` from the command
  line), hiding and pausing while a full-screen window is in front on the widget's own monitor (rect covers
  the monitor, not a maximized captioned window, not the desktop), and pause/resume on session lock and
  sleep with a provider re-sync so no rate spans the gap. Session, power, display and hotkey messages
  arrive through `Win32Properties.AddWndProcHookCallback`, so no extra package was needed. Verified from
  outside the app: layered alpha 204 for 80 %, `WindowFromPoint` passing through and returning after the
  injected hotkey, a borderless test form on the 4K monitor hiding and restoring the widget, posted
  lock/unlock and suspend/resume messages pausing and resuming sampling, and the Run key written and removed.
- P4 is built: every sampler is constructed and read on its own, so one that fails shows "–" for its
  devices (the tiles stay; only a successful read can remove a device) and logs once a minute thanks to the
  log's repeat filter (the log also rotates at 1 MB); GPUs are grouped per LUID with software, compute-only
  and non-render adapters ignored, hybrid adapters labelled Integrated/Discrete, and the adapter list
  re-enumerated on an unknown LUID, on a device-change message and every two minutes; network tiles follow
  Task Manager's list (virtual adapters included; a menu toggle keeps only physical ones), sorted by name,
  with the adapter list re-read on change notifications; disk facts are re-read when a disk appears or a
  device-change arrives; a tile that comes or goes re-fits the window; `--selftest` runs 30 checks of the
  pure logic (two-adapter busiest-engine aggregation, instance parsing, formats, reflow, ring buffer,
  settings) so the multi-GPU path is exercised without a second GPU; `scripts\publish.ps1` produces a
  framework-dependent single-file ReadyToRun build (21 MB exe plus the Skia, HarfBuzz and ANGLE natives);
  `scripts\soak.ps1` watches memory, handles and threads. Verified: injected GPU fault → dash and one log
  line, device-change message → re-read, virtual-adapter toggle → tile set reconciled, self-test 30/30.
  Soak of the published build: 10 min at 0.5 s updates (1,200 ticks, Wi-Fi details pinned): private bytes 40.7 → 47.8 MB with a plateau after two minutes and a ±3 MB GC swing, working set 99 → 108 MB, handles 560 → 563, threads 18 → 15, CPU 1.19 % of one core; no growth trend. The single-file build maps about 20 MB more than the plain Release build. A day-long run is left to scripts/soak.ps1 -Minutes 1440.
- P5 is built: `Sampling/Linux` reads CPU from `/proc/stat` deltas and the cores' `scaling_cur_freq`
  (base clock from `base_frequency`), memory from `/proc/meminfo` (used = MemTotal − MemAvailable, committed
  from Committed_AS / CommitLimit), whole disks from `/sys/block` with active time from the `io_ticks` delta in
  `/proc/diskstats`, rotational/bus/model/size from sysfs and the partitions' mount points in place of drive
  letters, interfaces from `/sys/class/net` (virtual = no physical device, following the same toggle), Wi-Fi
  signal from `/proc/net/wireless` and SSID/PHY/bit rates from `iw dev … link` every 10 s, GPUs through NVML
  (NVIDIA) and sysfs (AMD busy %, hwmon temperature, VRAM; Intel without utilization). Start at login writes
  `~/.config/autostart/compactperf.desktop`; X11 needs nothing beyond Avalonia's own always-on-top and
  skip-taskbar hints. Deviation from §3.7: `iw` instead of NetworkManager over D-Bus, because a D-Bus client
  could not be tested here and `iw` works with or without NetworkManager; the D-Bus client remains a follow-up.
- How P5 was verified, and what was not: this machine has no WSL, container or VM, so the samplers read
  `/proc` and `/sys` through `LinuxFs.Root` and `--selftest` runs them against a recorded fixture tree with two
  snapshots (16 checks: 20 % CPU from deltas, 4.00 GHz mean clock, up time, 23.4/62.5 GB memory, two disks
  with `/` and `/data`, SSD (NVMe) / HDD (SATA), 30 % active and 1 MB/s from sector deltas, eth0/wlan0/docker0
  with drivers, 90 % signal, DNS suffix, 1.0 Mbps from byte deltas, the virtual toggle, PHY parsing, an AMD
  card at 37 % / 61 °C / 1.0 GB and an Intel card without utilization). The linux-x64 self-contained
  ReadyToRun publish succeeds from Windows (`scripts\publish.ps1 -Rid linux-x64 -SelfContained`). Not yet
  done: a run on a real Linux desktop. On one, run `./CompactPerf --selftest`, `./CompactPerf --probe 10`
  next to `top`, `free -m`, `lsblk` and `ip -br link`, then `./CompactPerf --screenshot out.png`; NVML and
  `iw` are only reached there.
- UI revision after the first review on this machine (2026-10-25): titles in bold and all text about
  15 % larger (label 12, value 16, network rates 14, small 12 px at 1.00×); every tile is its row of numbers
  over a **graph row** — a per-logical-processor activity grid for the CPU (blue at 0 % → green at 100 %,
  from `\Processor Information(*)\% Processor Utility` on Windows and the `cpuN` lines of `/proc/stat` on
  Linux), 60-second graphs with quarter gridlines for memory %, disk active %, GPU % and network
  send/receive (auto-scaled, axis maximum printed) — and the window opens with every tile on one row
  (1177 × 126 DIP for the six tiles here). The two fixed densities are gone: the tiles are one design drawn
  at a **continuous scale** (0.5–4×) that the window derives from its own size — for each column count
  the scale is the smaller of the width and height ratios, the largest wins, so a wide window is one big
  row, a square one 2–3 rows, a narrow one a column — and spare width and height go to the graphs. The
  window resizes from every edge and corner (with the matching cursor), presets keep the current scale,
  "Reset size (100%)" returns to it, a tile added at run time widens a single row instead of wrapping it,
  the details row adds its own height to the window (the saved height is the tiles' own, so a pinned
  widget reopens at the same size), and the app has an icon (`Assets/app.ico`, drawn by
  `scripts/make_icon.py`). Verified with the app's own screenshots at 0.50×, 1.00×, 1.16× (pinned),
  1.28× (after an external resize, the path a drag takes), 1.44× and 1.76× in 1, 2 and 6 rows; the
  self-test grew to 51 checks (scale metrics, best fit). Not exercised: real mouse drags on the edges.
  Found on the way: Windows 11 now returns error 5 from `WlanQueryInterface` (and fails `netsh wlan show
  interfaces` the same way) unless desktop apps have Location access, so the SSID, PHY type and signal show
  as "–" with a one-line log hint instead of vanishing; the rates and IP facts are unaffected.
  Added on request: a notification-area icon (Avalonia `TrayIcon` + `NativeMenu`, the app icon, behind the
  taskbar's hidden-icons arrow by default) — left click shows or hides the widget (sampling pauses while hidden),
  the menu toggles click-through, opens the system monitor and exits; it is the way out when the widget is
  click-through or hidden. Screenshot runs create no tray icon.
- Second review (2026-10-25, evening; the version before it is tag `v0.1-backup` / branch `backup/v0.1` on
  GitHub): every tile is now one rounded card — name top-left, main number bottom-left, other values
  bottom-right, graph in between — and the CPU card shows one small usage graph per logical processor on a
  cell whose background is its current load (blue → green), 8 × 4 for the 32 threads here, in place of the
  thumbnail + grid. The window widens for the CPU card once the core count is known (a content change is
  measured at 1.00× so the user's own resizes never count as one). The hairline grid and the memory meter
  are gone; cards sit 4 DIP apart on the window surface.
- Also on request: the GPU card draws two curves, usage (solid) and dedicated memory used as a percent of the
  dedicated total (dashed), with "used/total GB" and the temperature bottom right; the total comes from
  `D3DKMTQueryAdapterInfo(KMTQAITYPE_GETSEGMENTSIZE)` on Windows and from NVML `nvmlDeviceGetMemoryInfo` /
  sysfs `mem_info_vram_total` on Linux. And the wired adapters (Ethernet, VPN, TAP) are dropped from the
  snapshot while a Wi-Fi adapter is connected — connected meaning an IPv4 address that is not link-local
  169.254.x.x, or any IPv6 — behind the setting `HideWiredWhenWifi` (menu item, default on); the probe
  still prints every adapter.
- Third review: the bottom line is gone. Each card has one bold line at the number's size — the name, the
  main number and, for the CPU, the clock — and the graph takes the rest; the secondary values (used/total
  GB, media type, send rate with its dashed key, dedicated GPU memory and temperature) sit in the graph's
  top-left corner, straight over the graph with no backing. Cards are 18 DIP shorter (window 117 DIP for one row at 1.00×,
  44 without graphs). Then, on request, the main number moved to the right end of the line and the network
  axis maximum into the graph's top-right corner.
- Fourth review (2026-10-27): a column of small toggles right of the cards (`Ui/IconToggle`, 20 DIP square at
  every scale, top lined up with the cards'), starting with **snap to corner** (also in the menu; setting
  `SnapToCorner`, default on), because the snapped widget hides a maximized window's caption buttons. The icon
  is a screen outline with the widget as a block, tucked into the snap corner while on and hollow in the middle
  while off. Off, a dropped widget stays put and is only moved back inside its screen's work area when it leaves
  it; the position is saved and restored. The toggle draws a transparent fill while off because Avalonia
  hit-tests only what is drawn (without it, clicks inside the hollow icon fell through to the window). The saved
  width is now the tiles' own, like the height, so a settings file from before the column keeps the tiles'
  scale. Placement waits for `WM_EXITSIZEMOVE` (Avalonia 11.3 starts a move drag through a posted `SC_MOVE`, so
  a flag around `BeginMoveDrag` would miss it). Verified with posted clicks and external moves on the 4K
  monitor: off holds a moved window for 3 s, half off the right edge comes back flush, on snaps at once, a move
  between the enter/exit-size-move messages holds for 3 s and snaps at the exit, and a restart reopens at the
  dropped position.
  Then, on request: the column folds into a slim bar (`Ui/ToggleColumn`; 4 DIP drawn, 8 reserved) that unfolds
  to the left over the last card's edge while the pointer is on it and folds 0.4 s after it leaves, so the
  cards keep their place and scale; and the pinned details row grows the window at start-up again (before,
  `ApplyMetrics` showed the row first, so it covered the cards and every save took its height off the saved
  height: 149 → 109 DIP over one restart). Then an **always on top** toggle (pushpin icon: upright and bright
  while on, tilted and dim while off; also in the menu; setting `AlwaysOnTop`, default on). Off, the 2-s keep
  tick stops re-asserting `HWND_TOPMOST`, other windows can cover the widget, and any click on it raises it to
  the top of the normal windows without activating it; a show from the tray raises it too. Verified from
  outside: the topmost style follows the toggle and survives keep ticks and a restart, and a click lifts the
  widget from the bottom of the z-order (index 23 of 25) to the first normal window. Toggles that do not fit
  the cards' height wrap into a second column (checked at 44 DIP with graphs off).
  Then an **internet check** (`Sampling/InternetCheck`, setting `CheckInternet`, default on, menu item): every
  5 s, from the sampler loop so it pauses with it, a TCP connect to 1.1.1.1:443 (2 s timeout; 8.8.8.8 and
  2606:4700:4700::1111 together only when that fails), closed at once with nothing sent. Addresses, not names,
  so a dead DNS server does not read as a dead link; not the OS's NCSI status, which can take minutes to notice
  an outage while the Wi-Fi link stays up. One failed round turns the network cards half red, two in a row dark
  red (the same ramp as the load alerts); the details row and `--probe` show "Internet Yes / Failing / No"; with
  no adapter up the network cards stay ("–") instead of vanishing. Verified: `--probe` reads "Yes" from the
  second sample with sampling still about 2 ms a tick, and `COMPACTPERF_FAULT=internet` turns the Wi-Fi card
  dark red with "Internet No".
  Then the **top apps** in the memory card, first as a column of five cells and, on review, as **layers** of the
  graph (`Ui/MemoryLayers`): under the used-memory curve the five apps with the most private memory are stacked
  from the bottom, biggest first, each as thick as its share of the physical memory, the rest of the used memory
  above them, in shades of the memory purple by rank (`Palette.MemoryShades`: the biggest app lightest, the rest
  darkest; the first versions colored the apps by share, dark red ≥ 10 % … green below 2 %), a dark seam on each
  app's top edge; layers go by rank, so the first is whichever app is biggest at that moment,
  and the tooltip lists every layer of the sample under the pointer, top to bottom as stacked with a swatch of
  each color, the one under the pointer in bold (asked for after a first version named only that one, as thin
  layers are hard to point at). Single apps are a few
  pixels on a 0–100 % scale (chrome at 4 % of 64 GB), so the graph zooms to the next 10 % above the used-memory
  peak and prints that top like the network axis; the memory card reserves room for it. `TopApps` adds up
  same-name processes. Windows reads every process's private working set (Task Manager's
  Memory column) with one `NtQuerySystemInformation(SystemProcessInformation)` call every 5 s — about 3 ms, from
  the undocumented WorkingSetPrivateSize at offset 8, with a plausibility guard that turns the column off if a
  value exceeds the physical memory; Linux reads RssAnon (VmRSS before 4.5) from each `/proc/[pid]/status`.
  `--probe` prints the list. Verified: the list matches the running apps (chrome 2.6 GB, a game 2.0–3.7 GB, …),
  a sweep of posted pointer moves up the newest column builds the six-row legend each time with the bold row
  moving from the biggest app up to "Everything else", and the layers render at 1.26× and 0.51×; the tooltip
  itself was not opened (posted moves are followed by a leave). Also found: the network sampler's
  WLAN query costs 24–26 ms every ~4 s on this machine (it was 9 ms at P1).
  Then the **hover readout** (2026-11-06): pointing at the memory, disk, network or GPU graph marks the sample
  under the pointer (a hairline, a dot on each curve, hollow on the dashed one) and a tooltip (`Ui/GraphTip`)
  reads it out: when it was taken ("Now", "12 s ago", from a timestamp per sample, so a pause or a changed speed
  counts as it happened), then each curve's value after its key — in use GB and percent over memory's layer list
  (which it replaces as the memory tooltip), active time, receive and send, utilization and dedicated memory. The
  slot under the pointer stays put while the curves scroll under it, so each new sample updates the same tooltip
  control's texts in place. Verified headlessly: real pointer input sets and clears the tip, the four readouts
  and the markers render at 1.5×, a new sample under a resting pointer updates the same control; the headless
  platform opens popups over the pointer, so opening the popup itself was left to the desktop path the memory
  legend already used. On the live widget (the real cursor rested on the Wi-Fi graph from a probe script) the
  tooltip opened within 0.6 s, owned by the widget and above it, and stayed through the 2-s topmost re-assert;
  a click closed it (Avalonia's tooltip service clears tooltips on any button press) and pinned the card's details
  row. Asked for next: a click on a graph **pins the readout** — a point on that sample (it moves a slot left at
  every sample, like its data) and its popup for 5 s even when the pointer leaves, in a `Popup` of the card's own
  since the tooltip service closes tooltips on clicks and on leaving; the hover readout steps aside meanwhile, one
  pin at a time across the cards. The details row now pins from a card's title line (the CPU card anywhere).
  Live: the pin popup stayed 5 s with the pointer away. A click 25 s after launch, left of the oldest sample, fell
  through to the details row, so a click anywhere on a graph now belongs to the graph (nothing to pin there: nothing
  happens).
- Lost after a monitor change (2026-11-14): with the widget on the external monitor and that monitor turned off,
  Windows moved the window to the laptop screen, the widget snapped to that screen's corner and **saved it as its
  position**, so it never went back when the monitor returned — and there it hid behind the full-screen game (or
  sat under it with always-on-top off), with no taskbar button to find it by; the log shows the app being
  started again, in vain, before each kill. Now the saved position is the widget's *place*, and only the user
  changes it: a drop (`WM_EXITSIZEMOVE` after a move, not after a resize) or turning snapping on. Every placement
  (the debounce, the 2-s keep tick, also while hidden behind a full-screen app) goes to that place; while its
  screen is off or unplugged (`Screens.ScreenFromPoint(saved)` is null) the widget waits in the same corner of
  the screen Windows moved it to (snapping off: just inside it) without saving, and returns when the screen
  does, raised once on each change of screen. A move that is not a drag is the system's and is undone (snapping
  off, one inside the place's screen is kept, as before). A minimized widget restores itself (Windows can
  minimize the windows of an unplugged monitor; the stub was unreachable). And a second launch without arguments
  posts a registered message to the running widget's windows (a `HWND_BROADCAST` does not reach an owned
  window), which shows itself at its place, in front. Verified on a test instance with a new test hook
  (`WM_APP + 2`: the place's screen counts as unplugged) and moves from outside: away on the laptop screen at
  588,8 with the saved 2508,-2152 untouched, back by the keep tick alone and by a display change, both while
  hidden; snapping off returns to the exact spot; drops are adopted and saved; a minimize is undone within 2 s;
  a second launch lifts the widget from z-order 19 of 21 to the top of the normal windows, a run with arguments
  does not. Not tested: a real monitor going off and on.
- Battery column (2026-11-22): while the computer runs on its battery, a slim card (`Ui/BatteryColumn`) sits right
  of the others, before the toggles' bar: the charge on the cards' text line (16 px bold, centered, the number
  without its % sign, reserving "100") and, in the graph area under it, ten bars that fill from the bottom, one per
  started 10 % — green (`#44ad49`) above 25 %, the warning yellow at 25 % and below, red at 15 % and below (the
  thresholds asked for right after the first request), the number taking their color from 25 % down. Without the
  graph area the bars are a thin row under the number. The card is 38 DIP wide at 1.00×: the cards' margin and
  3 DIP of padding each side of "100" (the first version was 58 DIP, with "100%" and the cards' 6 DIP padding all
  round, and was asked to be slimmer). It spans every row of cards. Like the details row with the height, it adds its
  width to the window when it appears and takes it off when it goes, so the cards keep their scale
  (`ReflowPanel.BestFit` counts it once at every column count), and the saved width leaves it out. A window in the
  right half of its screen, snapped to a right corner or not, keeps its right edge, placed as soon as that resize
  lands rather than after the 0.4 s debounce, so it grows on its left and is back at its place once the card goes
  (with snapping off, growing to the right would have pushed it inside the screen and saved it there). Its tooltip gives the system's estimate of the time left and says when battery saver is
  on. The power state comes with every snapshot (`BatterySample`): on Windows `GetSystemPowerStatus` (flag 128, no
  system battery: none; AC line offline: on battery), at most 0.4 ms a tick; on Linux `/sys/class/power_supply`
  (any Mains or USB supply online: plugged in; the system batteries' energy or charge added up; a mouse's or a
  headset's battery, scope "Device", left out). A failed read leaves the card as it is. Menu item "Show the
  battery while on battery power" (setting `ShowBattery`, default on); test aids `COMPACTPERF_BATTERY=<percent>`,
  the `WM_APP + 3` hook (wParam: percent + 1, 0 for the real state) and `COMPACTPERF_FAULT=battery`; `--probe`
  prints the battery. Verified headlessly with the real window fed snapshots: one row 1000 → 1039 → 1000 DIP at a
  steady 1.04×, two rows 625 → 664 → 625 with the card spanning both, a window in the top-right corner keeping
  its right edge (x 912 → 873 → 912), the colors at 100/87/60/26/25/16/15/5 % and "–", and at 0.6×, 1.5× and
  without graphs. Live, on the published widget (870 × 102 px at 28,36 on the laptop screen, its left half, on AC
  power): the hook showed the card at the next sample, 0.6 s later, 904 px wide (920 with the first, wider card) with the left edge in place, green
  at 60 %, yellow at 20 %, red at 10 %, and clearing it brought back the same rectangle. A real unplug was not
  tried.
- Next: P6 macOS provider (§3.7); NetworkManager D-Bus client for Linux Wi-Fi facts.

---

## 0. Decisions in one screen

| Question | Decision | Why |
|---|---|---|
| Unity for the UI? | **No.** | A game engine keeps a render loop, job threads, audio and input alive even when nothing changes. An empty player idles at 1–5 % CPU, measurable GPU and 150–300 MB RAM, starts in seconds, and has no native always-on-top / tool-window / per-monitor-DPI support without P/Invoke hacks. The widget would be the top entry in its own GPU graph. |
| Stack | **C# / .NET 10 (LTS) / Avalonia 11**, custom-drawn tiles, no chart library | Same language, the same custom-drawing model as WPF, and one code base for Windows, macOS and Linux. ~0 % CPU between 1-second ticks, 80–120 MB working set (about 50 MB with NativeAOT), sub-second start. Tauri (Rust + the HTML mockup as the real UI) is the runner-up, see §2. |
| Platforms | **Windows first, exact.** Linux and macOS with the same UI and the closest native metrics behind one provider interface. | "Exactly what Task Manager shows" only exists on Windows. Elsewhere the fields map to `/proc`, `/sys`, Mach and IOKit, and a few (CPU clock on Apple Silicon, GPU temperature on macOS, Intel GPU load on Linux) have no public source and show "–". |
| Data sources | On Windows the **same counters Task Manager reads** (PDH, `GlobalMemoryStatusEx`, `MIB_IF_ROW2`, WLAN API, GPU Engine counters, D3DKMT temperature); on Linux `/proc`, `/sys`, NVML and NetworkManager; on macOS Mach host statistics, IOKit and CoreWLAN | Numbers match Task Manager on Windows instead of merely resembling it; §3.7 lists the equivalents elsewhere. |
| Layout | **One responsive grid of five stat tiles** (sparkline + big number + small number). The window is resizable; the tiles reflow into the most columns that fit (5 → 1), rows follow, and density drops to compact when the height is tight. Natural sizes: 842 × 51 DIP as one row, 548 × 92 as 3 + 2, 374 × 133 as 2 + 2 + 1; numbers reserve the width of their widest value, so the grid never reflows when a digit comes or goes. A **details row** is pinned by clicking a tile. | Matches the Task Manager tile order and fields, reads left-to-right, and one window serves whatever corner shape you want. |
| One graph with all curves? | **Not as the default.** Offered as layout B. | Four lines plus a network wash in a 44 px plot overlap, and network has no 0–100 % scale, so it needs a log or auto scale that makes its height meaningless at a glance. B measured 728 × 62 DIP — not smaller than the one-row grid (842 × 51) once the numbers stay. |
| Update rate | 1 s (Task Manager "Normal"); 0.5 s and 4 s selectable | Same cadence, same 60-second window. |
| Budget | < 0.3 % CPU average, < 3 ms per tick, < 70 MB RAM, 0 % GPU between ticks, < 1 s start | Measured with Task Manager itself on the widget's process. |
| Effort | ~3–4 days for a polished Windows v1 (a working strip in 1 day); about 1 more day for Linux and 1.5 for macOS | See §8. |

---

## 1. Goal and constraints

- Show, for every device Task Manager lists: the tile line (name, sub-name, the two live numbers) and,
  on demand, the fields of the right-hand detail pane (for Wi-Fi: adapter name, SSID, DNS name,
  connection type, IPv4, IPv6, signal strength). Nothing else — no process list, no resource monitor.
- Live at the top-right corner of the 4K monitor, always on top, never stealing focus, never showing
  in the taskbar or Alt-Tab.
- Cost less than Task Manager does: Task Manager's Performance tab itself burns 1–3 % CPU at normal
  speed because of its XAML rendering. The widget must be invisible in its own numbers.
- Scale correctly at 125/150/175/200 % and when dragged to another monitor (per-monitor DPI v2).
- Run on Windows first with exact numbers; the same UI must also run on Linux and macOS with the
  nearest native metrics, and say "–" where a platform has no public source for a field.

---

## 2. Technology choice

| Option | CPU idle | RAM | Start | Native window control | Verdict |
|---|---|---|---|---|---|
| **Avalonia 11, .NET 10** | ~0.1 % at 1 Hz | 80–120 MB (≈ 50 MB NativeAOT) | 0.5–1 s (ReadyToRun), less with AOT | Good on all three; Windows extras via a few P/Invokes | **Pick this.** Windows + macOS + Linux (X11; Wayland through XWayland) from one code base, same `Render` override model as WPF. |
| WPF, .NET 10 | ~0.1 % at 1 Hz | 50–70 MB | 0.3–0.6 s | Full via `HwndSource` | Windows only. The original pick; a little smaller, but every UI line would need rewriting for other platforms. |
| Tauri 2 (Rust + system webview) | ~0.3 % | 40–80 MB | ~1 s | Good (always-on-top, position and decorations through its window API) | The HTML mockup becomes the real UI unchanged; the `sysinfo` crate covers CPU/memory/disk/network on all three OSes in a few lines. Needs Rust for the data layer, and Task Manager-exact numbers still need the Windows counters through the `windows` crate. Second choice if you would rather not redraw the UI in C#. |
| Win32 + Direct2D (C++) | ~0.0 % | 8–15 MB | instant | Full | Best footprint, Windows only, 2–3× the code. |
| WinForms + GDI+ | ~0.1 % | 30–40 MB | fast | Good | Windows only; DPI/text quality on 4K is worse than WPF. |
| WinUI 3 | ~0.2 % | 90–120 MB | 1–2 s | Good | Windows only; Windows App SDK friction for no gain. |
| Electron | 0.5–2 % | 150–250 MB | 1–3 s | Partial | A Chromium process to draw five sparklines. No. |
| Unity | 1–5 % + GPU | 150–300 MB | 2–5 s | None without hacks | No (see §0). |
| Rainmeter skin | ~0.3 % | 20 MB | — | Built in | Zero-code shortcut if you only want "roughly Task Manager"; GPU temperature needs the HWiNFO plugin, and values do not use Task Manager's definitions. |

Avalonia specifics that matter for the budget:

- Draw the tiles yourself in `Render(DrawingContext)` (`StreamGeometry` + immutable `Pen`/`Brush`).
  No LiveCharts, OxyPlot or ScottPlot — they allocate and animate for a 60-point line.
- Keep the window opaque (`TransparencyLevelHint="None"`): per-pixel transparency costs a compositor
  path on every platform. Rounded corners come from DWM on Windows and from the compositor elsewhere (§6).
- Sample on a background thread, marshal one immutable snapshot per tick to the UI thread with
  `Dispatcher.UIThread.Post`, and invalidate only the tiles whose values changed.
- Target `net10.0` (not `net10.0-windows`). Windows-only calls sit behind `OperatingSystem.IsWindows()`
  and `[SupportedOSPlatform("windows")]`; each OS gets its own publish RID (`win-x64`, `linux-x64`,
  `osx-arm64`, `osx-x64`).

---

## 3. What to show and where it comes from

All "live" values are sampled once per tick; "static" values are read at start and re-read on a
device/network change event, never per tick (WMI calls cost tens of milliseconds). §3.1–3.6 are the
Windows sources, which match Task Manager exactly; §3.7 maps every field to Linux and macOS.

### CPU

| Field | Source | Notes |
|---|---|---|
| Utilization % | PDH `\Processor Information(_Total)\% Processor Utility` | What Task Manager uses since Windows 10 1709; `% Processor Time` gives different numbers. |
| Speed (4.64 GHz) | PDH `\Processor Information(_Total)\% Processor Performance` × base MHz | Base MHz from registry `HKLM\HARDWARE\DESCRIPTION\System\CentralProcessor\0\~MHz`. Task Manager computes the displayed speed exactly this way, which is why it can exceed the rated maximum. |
| Detail pane (optional) | `GetSystemTimes`, `NtQuerySystemInformation` counts, `GetLogicalProcessorInformationEx` for cores/caches, `GetTickCount64` for up time | Only if you want the CPU detail row too. |

### Memory

| Field | Source | Notes |
|---|---|---|
| Used / total GB, % | `GlobalMemoryStatusEx` → `ullTotalPhys`, `ullAvailPhys`, `dwMemoryLoad` | Task Manager "In use" = total − available; "63.8 GB" is `ullTotalPhys / 1024³`. |
| Detail pane (optional) | `GetPerformanceInfo` (committed, cached, pools), WMI `Win32_PhysicalMemory` (speed, slots, form factor) | Static except the first three. |

### Disk

| Field | Source | Notes |
|---|---|---|
| Tile name "Disk 0 (C: D:)" | PDH `PhysicalDisk` instance name `0 C: D:` | Parse index + drive letters from the instance name. |
| Active time % | `100 − \PhysicalDisk(0 C: D:)\% Idle Time`, clamped to 0–100 | Task Manager's definition (not `% Disk Time`). |
| Type "SSD (RAID)" | WMI `root\Microsoft\Windows\Storage` → `MSFT_PhysicalDisk`: `MediaType` (3 HDD, 4 SSD, 5 SCM) + `BusType` (8 RAID, 11 SATA, 17 NVMe, 7 USB, 10 SAS) | Task Manager prints media type and, in parentheses, the bus type. Read once; match `DeviceId` to the counter index. |
| Detail pane (optional) | `Disk Read Bytes/sec`, `Disk Write Bytes/sec`, `Avg. Disk sec/Transfer` (response time), capacity from `GetDiskFreeSpaceEx` | |

### Network (Wi-Fi / Ethernet)

| Field | Source | Notes |
|---|---|---|
| Adapters to list | `NetworkInterface.GetAllNetworkInterfaces()` where `OperationalStatus == Up` and type is `Ethernet` or `Wireless80211`; skip loopback/virtual/VPN descriptions | Task Manager lists each connected physical adapter. |
| Send / Receive Kbps | `GetIfEntry2` (`MIB_IF_ROW2.InOctets/OutOctets`, 64-bit) deltas per tick, × 8 / 1000 | .NET's `GetIPStatistics().BytesReceived/BytesSent` wraps the same table. Units are 1000-based like Task Manager (Kbps → Mbps → Gbps, one decimal). |
| Adapter name "Wi-Fi", description "Killer(TM) Wi-Fi 7 BE1750x …" | `NetworkInterface.Name`, `.Description` | |
| IPv4 / IPv6 / DNS name | `GetIPProperties().UnicastAddresses` (IPv6 only if not link-local, else "–"), `.DnsSuffix` | Task Manager's "DNS name" is the connection-specific suffix (e.g. home.lan). |
| SSID, connection type, signal | `wlanapi.dll`: `WlanQueryInterface(…, wlan_intf_opcode_current_connection)` → `WLAN_CONNECTION_ATTRIBUTES.wlanAssociationAttributes`: `dot11Ssid`, `dot11PhyType`, `wlanSignalQuality` (0–100) | PHY → text: vht = 802.11ac, he = 802.11ax, eht = 802.11be, ht = 802.11n, erp = 802.11g, ofdm = 802.11a, hrdsss = 802.11b. Signal bars: 5 at ≥ 80, then 60/40/20. The NuGet package `ManagedNativeWifi` wraps all of this. |
| When to refresh static fields | `NetworkChange.NetworkAddressChanged` / `NetworkAvailabilityChanged`, `WlanRegisterNotification` (connect/disconnect); signal quality every 5 s | Not every tick. |

### GPU

| Field | Source | Notes |
|---|---|---|
| Name, LUID, which is "GPU 0" | DXGI `IDXGIFactory1::EnumAdapters1` → `DXGI_ADAPTER_DESC1.Description`, `.AdapterLuid`; skip `DXGI_ADAPTER_FLAG_SOFTWARE` | NuGet `Vortice.DXGI`, or ~40 lines of COM interop. Task Manager numbers adapters in this order. |
| Utilization % | PDH `\GPU Engine(*)\Utilization Percentage` (one wildcard counter); instance names look like `pid_1234_luid_0x00000000_0x0000F5B8_phys_0_eng_0_engtype_3D` | Task Manager's definition: per adapter (LUID), sum each engine type across processes, then **take the maximum engine type**. A laptop usually has an iGPU and a dGPU, so group by LUID. |
| Temperature (51 °C) | `D3DKMTOpenAdapterFromLuid` + `D3DKMTQueryAdapterInfo(KMTQAITYPE_ADAPTERPERFDATA)` → `D3DKMT_ADAPTER_PERFDATA.Temperature` (tenths of °C) | Same source as Task Manager, vendor-neutral, needs a WDDM 2.4+ driver; many iGPUs return 0 → show "–". Fallback for NVIDIA only: NVML `nvmlDeviceGetTemperature`. |
| Detail pane (optional) | `\GPU Adapter Memory(luid_*)\Dedicated Usage`, `Shared Usage`; driver version from the registry | |

### Sampling with PDH (one query, all counters, ~1 ms per tick)

```csharp
PdhOpenQuery(IntPtr.Zero, IntPtr.Zero, out _query);
PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\% Processor Utility",     IntPtr.Zero, out _cpuUtil);
PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out _cpuPerf);
PdhAddEnglishCounter(_query, @"\PhysicalDisk(*)\% Idle Time",                           IntPtr.Zero, out _diskIdle);   // array
PdhAddEnglishCounter(_query, @"\GPU Engine(*)\Utilization Percentage",                   IntPtr.Zero, out _gpuEng);    // array
// every tick:
PdhCollectQueryData(_query);
PdhGetFormattedCounterValue(_cpuUtil, PDH_FMT_DOUBLE, out _, out var v);          // v.doubleValue
PdhGetFormattedCounterArray(_diskIdle, PDH_FMT_DOUBLE, ref size, out count, buf);  // instances + values
```

`PdhAddEnglishCounter` keeps it working on non-English Windows. Rate counters need two collections,
so the first second shows "–". `System.Diagnostics.PerformanceCounter` (NuGet) is a usable shortcut
for CPU/disk, but enumerating `GPU Engine` instances through it costs 20–50 ms per call; use raw
PDH with a wildcard for that one.

### 3.7 Linux and macOS equivalents (behind the same `IMetricsProvider`)

| Field | Linux | macOS |
|---|---|---|
| CPU % | `/proc/stat` deltas (busy = total − idle − iowait) | `host_processor_info(PROCESSOR_CPU_LOAD_INFO)` deltas via `libSystem` |
| CPU clock | mean of `/sys/devices/system/cpu/cpu*/cpufreq/scaling_cur_freq` (kHz); `/proc/cpuinfo` as fallback | Intel: `sysctl hw.cpufrequency` (nominal only). Apple Silicon: no public source without root (`powermetrics`) → "–" |
| Memory used / total | `/proc/meminfo`: `MemTotal − MemAvailable` (same definition as Task Manager and `free`) | `host_statistics64(HOST_VM_INFO64)`: active + wired + compressed pages × page size; total from `sysctl hw.memsize` |
| Disk active % | `/proc/diskstats` field 13 (`io_ticks`, ms busy) delta ÷ interval, per `/sys/block/*` device (skip loop/ram) | IOKit `IOBlockStorageDriver` → `Statistics` → `Total Time (Read)` + `(Write)` delta ÷ interval |
| Disk name / type | mount points from `/proc/mounts`; `/sys/block/<dev>/queue/rotational` (0 = SSD); bus from `/sys/block/<dev>/device` or `lsblk -o TRAN` (nvme, sata, usb) | IOKit `IOMedia` + `Device Characteristics` → `Medium Type` (Solid State), `Protocol Characteristics` → interconnect (PCI-Express, USB); APFS containers via `diskutil` |
| Network bytes | `/sys/class/net/<if>/statistics/rx_bytes`, `tx_bytes` (or `/proc/net/dev`) | `getifaddrs` → `AF_LINK` `if_data.ifi_ibytes` / `ifi_obytes` |
| Adapter name, IPs | .NET `NetworkInterface` works on all three (`DnsSuffix` throws on Unix → `/etc/resolv.conf` search domain or "–") | same |
| SSID, signal, PHY | NetworkManager D-Bus (`org.freedesktop.NetworkManager`: `ActiveAccessPoint` → `Ssid`, `Strength`, `MaxBitrate`; `Tmds.DBus` NuGet) or `iw dev <if> link`; `/sys/class/net/<if>/wireless` marks Wi-Fi | CoreWLAN `CWInterface`: `ssid`, `rssiValue`, `activePHYMode` (through `objc_msgSend` interop or a 30-line Swift helper dylib). macOS 14+ returns no SSID without Location permission |
| GPU % | NVIDIA: NVML `nvmlDeviceGetUtilizationRates`; AMD: `/sys/class/drm/card*/device/gpu_busy_percent`; Intel: no unprivileged source → "–" | IOKit `IOAccelerator` → `PerformanceStatistics` → `Device Utilization %` (Apple Silicon, AMD and Intel) |
| GPU temperature | NVIDIA: NVML `nvmlDeviceGetTemperature`; AMD: hwmon `temp1_input` under `/sys/class/drm/card*/device/hwmon/` (milli-°C) | No public API on Apple Silicon (SMC keys are private) → "–" |
| GPU name | `/sys/class/drm/card*/device/{vendor,device}` + PCI ids, or the NVML name | IOKit `IOAccelerator` / `IOPCIDevice` `model` |

Rules for the non-Windows providers: same `Snapshot`, same 1-second cadence, static facts cached and
refreshed on NetworkManager or `SCDynamicStore` change notifications, every unavailable field is "–"
(never 0), and no field pretends to be Task Manager-exact. Task Manager's "busiest engine" GPU
definition has no equivalent elsewhere; vendor utilization is the closest honest number.

---

## 4. Layout specification

### 4.1 Tiles in a responsive grid (the default)

Order and colors follow Task Manager: CPU, Memory, Disk 0, each network adapter, GPU 0. Each tile is one
rounded **card** (4 DIP apart) with a single bold 16 px line — the name (and, for the CPU, the clock) on the
left, the main number on the right — over the graph area (64 DIP, more when the window is taller); the other values (used/total GB,
media type, send rate, dedicated GPU memory and temperature, 14 px regular) sit in the graph's top-left
corner with no backing, and follow the number in the line when the graphs are off. Padding is
6 DIP vertical and 10 DIP horizontal at 1.00×. The window is resizable from every edge and corner, and the
content fits itself to the window:

1. For each column count (6 … 1) the natural size of the grid at 1.00× is scaled by the smaller of the
   width and height ratios of the client area; the column count with the largest scale wins (ties go
   to fewer rows). So a wide window is one big row, a square one 2–3 rows, a narrow one a column.
2. The tiles are drawn at that scale (0.5–4×, in 0.01 steps; font sizes in half pixels, strokes by the
   square root of the scale). Columns are sized to their content; spare width is shared between the
   columns and spare height between the rows, and the graph rows grow into both. A lone tile on the
   last row spans it.
3. Below 0.5× the content clips; it never scrolls. The window opens at its natural one-row size at
   1.00×, and a tile that appears at run time (a plugged adapter) widens a single row instead of
   wrapping it.
4. The pinned details row sits under the grid, wraps inside the window width, and adds its own height
   to the window (the saved height is the tiles' own, so a pinned widget reopens at the same size).
5. Every live number reserves the width of its widest value ("100%", "99.9", "99 °C",
   "63.8/63.8 GB", "Mbps") through a fixed minimum width, so a digit more or less never moves a
   tile or reflows the grid. Rates show three significant digits (72.0, 114, 1.2) like most
   monitors; Task Manager's extra decimal above 100 buys nothing at this size.

Natural sizes at 1.00× on this machine (five cards: the TAP adapter is hidden while Wi-Fi is connected;
32 logical processors; cards only, details row closed):

| Columns | Rows | Size at 1.00× | Share of a 4K width at 100 % |
|---|---|---|---|
| 5 | 1 | 936 × 117 DIP | 24.4 % |
| 4 | 2 | 832 × 220 DIP | 21.7 % |
| 3 | 2 | 585 × 220 DIP | 15.2 % |
| 2 | 3 | 520 × 323 DIP | 13.5 % |
| 1 | 5 | 270 × 529 DIP | 7.0 % |

The CPU card is the tallest (its 8 × 4 core grid, 109 DIP); without the graph area (menu: "Show graphs
row" off) a row is 44 DIP tall and the cards shrink to their texts.

The context menu offers "1 row", "2 rows", "3 rows" and "1 column" as presets that resize the window
to the natural size at the current scale, and "Reset size (100%)"; dragging an edge does the same thing
continuously, and the last size is saved. The scale is applied by re-measuring the tiles, not through a
`Viewbox`, so text stays crisp and the reserved number widths stay exact.

| Tile | Graph | Big number | Small number | Label |
|---|---|---|---|---|
| CPU | one small usage graph per logical processor on a load-colored cell | 8 % | 4.64 GHz | CPU |
| Memory | 60-second graph, 0–100 % fixed | 34 % | 21.4/63.8 GB | Memory |
| Disk 0 | sparkline, 0–100 % fixed (active time) | 2 % | SSD · RAID | Disk 0 · C: D: |
| Wi-Fi | sparkline, auto-scaled to a round maximum (100 Kbps, 200, 500, 1 Mbps…), receive = solid line + wash, send = dashed line | ↓ 72.0 ↑ 24.0 | Kbps | Wi-Fi + signal bars |
| GPU 0 | usage solid + dedicated memory used % dashed, 0–100 % fixed | 4 % | 2.8/16.0 GB · 51 °C | GPU 0 (the adapter name goes in its details row — Task Manager truncates it anyway) |

Sparkline spec: 60 samples (60 s), 1.5 DIP line with round joins, same-hue wash at 16 % alpha,
1 DIP baseline, a 2.2 DIP end dot with a 1.5 DIP surface-colored ring so "now" is visible. The
percent sparklines keep a **fixed 0–100 % scale** so the same bump always means the same thing.

Graph area: CPU = one small 60-second usage graph per logical processor (white line and wash) on a cell
whose background is its current load, from `#1384ca` at 0 % to `#44ad49` at 100 % (linear RGB, 101 cached
brushes), in a grid of at most 8 columns (8 × 4 for 32 cores; cells 28 × 16 DIP at 1.00×, stretched to the
card); Memory, Disk and GPU = the 60-second series with quarter gridlines; network = receive wash + send
dashed on the shared round maximum, which is printed in the card's top-right corner.

Typography: Segoe UI Variable Text. The card line is 16 px bold throughout (name in secondary ink, number
in primary ink with the threshold colors, CPU clock in secondary ink); secondary values, the details row
and the axis maximum are 14 px regular — at 1.00×; everything scales with the window. **Tabular digits** on live values so they do not jitter sideways every second.
Thresholds: value turns amber at ≥ 80 % and red at ≥ 95 % (GPU temperature at 80/95 °C) — the number
itself still carries the information, color only adds speed. Above 80 % the card's own background blends
from the card color `#2a2a2a` to dark red `#5c1f1f`, reaching full red at 100 % (CPU, memory, disk and GPU
usage; the network card has no percent); the blend eases half-way toward its target at every sample.

### 4.2 Colors (validated for the dark surface)

Surface `#202020`, primary ink `#f0efec`, secondary `#c3c2b7`, muted `#898781`, hairlines
`rgba(255,255,255,.08)`, warning `#fab219`, critical `#ec6a5a`.

| Series | Hex | Hue |
|---|---|---|
| CPU | `#1384ca` | blue, as Task Manager |
| Memory | `#a86ffa` | purple, as Task Manager |
| Disk | `#44ad49` | green, as Task Manager |
| Network | `#ec5198` | pink, as the Wi-Fi graph in your screenshot |
| GPU | `#c98212` | **amber** — Task Manager's GPU purple sits 3.7 ΔE from its memory purple, i.e. the two tiles would be the same color |

Checked with the data-viz palette validator (OKLab, Machado CVD simulation) on `#202020`: all five
inside the dark lightness band, chroma above floor, contrast ≥ 4.0:1, adjacent pairs ΔE ≥ 18.4
(normal vision) and ≥ 8.0 (protan/deutan). The only non-adjacent weak pair under color blindness is
green↔amber (4.6); every tile is text-labeled, so identity never depends on color alone.

### 4.3 Details row (the Task Manager right pane)

Hidden by default; clicking a tile pins its row under the strip (click again to hide). One line,
muted labels and bright values, wrapping inside the strip's width:

`Killer(TM) Wi-Fi 7 BE1750x 320MHz Wir… · SSID HomeNet-5G · Type 802.11ac · IPv4 192.168.0.83 · IPv6 – · DNS home.lan · Signal ▂▄▆█`

Hovering a tile shows the same fields in a tooltip, so nothing needs the row to be pinned.

### 4.4 Layout B — one shared graph (your idea, kept as an option)

One 220 × 44 plot with CPU, GPU and Disk as lines on a single 0–100 % axis, network as a wash on a
log scale (1 Kbps = 0 %, 1 Gbps = 100 %), memory shown as a meter in the legend, and the same
numbers in a 2 × 3 legend with line keys. It works, but: lines overlap when two devices spike
together; the network height no longer means anything without reading the number; and because the
numbers must stay, it is not narrower (728 × 62 DIP in the mockup). Never use two y-axes — the
alignment of two scales is arbitrary and invents correlations. Keep B as a switchable layout only
if you like the look.

### 4.5 Alternative placement — a reserved top bar

Windows only: `SHAppBarMessage(ABM_NEW / ABM_SETPOS, ABE_TOP)` reserves a strip across the top of the monitor so
maximized windows stop below it instead of under it. That costs a full-width 28 DIP band (about 2 %
of the height) and turns the widget into a status bar with room for all details permanently. Worth
trying as an option once the corner widget works; the tiles are identical.

---

## 5. Architecture

```
CompactPerf (Avalonia 11, net10.0)
├─ Sampling/                       background thread, no UI types
│  ├─ Snapshot.cs                  immutable struct: Cpu{Pct,GHz} Mem{UsedGB,TotalGB,Pct} Disk[] Net[] Gpu[]
│  ├─ IMetricsProvider.cs          Sample(), static device facts, change events; one implementation chosen at start by OS
│  ├─ SamplerLoop.cs               PeriodicTimer(1 s) → provider.Sample() → Dispatcher.UIThread.Post(apply)
│  ├─ Windows/                     Task Manager-exact (§3.1–3.6)
│  │  ├─ PdhQuery.cs               one query; CPU, disk idle, GPU engine counters
│  │  ├─ MemorySampler.cs          GlobalMemoryStatusEx
│  │  ├─ DiskSampler.cs            PDH instances + MSFT_PhysicalDisk (static)
│  │  ├─ NetworkSampler.cs         MIB_IF_ROW2 deltas + NetworkInterface facts + WlanApi facts
│  │  └─ GpuSampler.cs             DXGI adapters, GPU Engine grouping, D3DKMT temperature
│  ├─ Linux/                       /proc, /sys, NVML, NetworkManager D-Bus (§3.7)
│  └─ Mac/                         Mach host statistics, IOKit, CoreWLAN (§3.7)
├─ Native/                         P/Invoke per OS: Pdh, IpHlpApi, WlanApi, D3dkmt, Dwmapi, User32 | libnvidia-ml, libdbus | libSystem, IOKit, objc
├─ Ui/
│  ├─ Sparkline.cs                 Control, ring buffer of 60 floats, Render() with StreamGeometry
│  ├─ ReflowPanel.cs               Panel: most columns that fit the width, rows follow, lone last tile spans
│  ├─ Tile.axaml(.cs)              graph + label + value + secondary; tooltip with details
│  ├─ DetailsRow.axaml
│  ├─ MainWindow.axaml(.cs)        grid + details row, context menu, drag/resize/snap, per-OS chrome
│  └─ Theme.axaml                  colors, brushes, text styles
├─ Settings.cs                     settings.json in the per-OS app-data folder (size, position, speed, opacity, pinned tile, graphs row, virtual adapters)
├─ App.axaml(.cs)                  single instance, --probe console mode
└─ app.manifest                    PerMonitorV2 DPI awareness (Windows build only)
```

Per tick (1 s): the sampler thread collects (≈ 1–2 ms), builds a `Snapshot`, posts it with
`Dispatcher.UIThread.Post(apply, DispatcherPriority.Render)`; each tile pushes one value into its
ring buffer and calls `InvalidateVisual()`; Avalonia's render loop redraws five small geometries. No
timers on the UI thread other than the dispatcher callback; no allocations beyond one
`StreamGeometry` per tile per tick.

Sparkline core:

```csharp
sealed class Sparkline : Control
{
    readonly float[] _ring = new float[60]; int _head, _count;
    public float Max { get; set; } = 100;           // 100 for %, nice-max for network
    public IPen Line { get; init; }                 // immutable, 1.5 DIP
    public IBrush Fill { get; init; }               // immutable, 16 % alpha
    public void Push(float v) { _ring[_head] = v; _head = (_head + 1) % 60; _count = Math.Min(_count + 1, 60); InvalidateVisual(); }

    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, h = Bounds.Height - 1;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            for (int i = 0; i < _count; i++)
            {
                float v = _ring[(_head - _count + i + 60) % 60];
                var p = new Point((60 - _count + i) * w / 59, h - Math.Clamp(v / Max, 0, 1) * (h - 2) - 1);
                if (i == 0) c.BeginFigure(new Point(p.X, h), isFilled: true); 
                c.LineTo(p);
            }
            c.LineTo(new Point(w, h)); c.EndFigure(isClosed: true);
        }
        dc.DrawGeometry(Fill, null, g);
        // second pass without the closing segment for the stroke, then the end dot with a surface ring
    }
}
```

Snapshot application order: push values → update texts → toggle threshold brushes. Text uses
`TextBlock`s with `FontFeatures="tnum"` (Avalonia 11.1+) plus the reserved minimum widths from §4.1.

Reflow core (the window's size drives it, nothing else):

```csharp
sealed class ReflowPanel : Panel
{
    int _cols = 5;
    protected override Size MeasureOverride(Size avail)
    {
        foreach (UIElement c in InternalChildren) c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        for (int cols = Math.Min(5, InternalChildren.Count); cols >= 1; cols--)
        {
            var (w, h) = NaturalSize(cols);      // column width = widest tile in that column, row height = tallest tile in that row
            if (w <= avail.Width || cols == 1) { _cols = cols; return new Size(Math.Min(w, avail.Width), h); }
        }
        return Size.Empty;
    }
    protected override Size ArrangeOverride(Size final)
    {
        // same column/row math as above; spare width (final.Width - natural) is shared equally between columns;
        // a lone tile on the last row gets the full width
        return final;
    }
}
```

`MainWindow.SizeChanged` runs `ReflowPanel.BestFit` (column count and scale for the client area minus
the details row), sets the panel's `FixedColumns` and every tile's `TileMetrics` (one record: `Scale`
and `Graphs`; every size is derived from them), steps the scale down by 0.01 while the measured width
still overflows (glyph widths are not perfectly linear), and the panel then shares spare width between
the columns and spare height between the rows. Hairlines are drawn by the tiles from flags the panel
sets during Arrange (`Panel.Render` is sealed), so they never disagree with the layout.

---

## 6. Window behaviour

Common (Avalonia):

- `SystemDecorations="None"`, `Topmost="True"`, `CanResize="True"`, opaque `Background="#202020"`,
  `TransparencyLevelHint="None"`, `ShowActivated="False"`.
- Resizing a borderless window: call `BeginResizeDrag(edge, e)` from a pointer press in a 5-DIP band
  along an edge or a 10-DIP square at a corner (the hover cursor shows which) and `BeginMoveDrag(e)`
  elsewhere. `MinWidth`/`MinHeight` = 150 × 32. The size is saved with the position; the context menu's
  presets set it to the natural sizes in §4.1 at the current scale.
- Position: `Screens.ScreenFromPoint(...)` → `WorkingArea` is already in physical pixels, so
  `Position = new PixelPoint(area.Right - (int)(Width * RenderScaling) - 8, area.Y + 8)`. Re-run on
  `ScalingChanged`, on `Screens.Changed`, and after unlock or resume. Dragging snaps to the nearest
  corner on release; the chosen screen and corner are saved. On Windows the placement waits for
  `WM_EXITSIZEMOVE`: the timers keep firing inside the modal move/size loop, and a pause mid-drag must not
  pull the window. A toggle right of the cards (and the menu item, setting `SnapToCorner`) turns snapping
  off: the window then stays where it is dropped and is only moved back inside its screen's work area when
  it leaves it. The saved position is the window's place and only a drop or the snap toggle changes it:
  while that place's screen is off or unplugged the window waits on another screen, unsaved, and goes back
  when the screen returns. The toggles fold into a slim bar (the layout reserves 8 DIP for it) and unfold over the
  cards' edge while the pointer is on it, so the cards never move or rescale.
- Pause sampling while the session is locked or the machine sleeps; recreate OS handles (PDH query,
  NVML, D-Bus connection) on resume.
- Right-click menu: update speed (0.5 / 1 / 4 s), window presets (1 row / 2 rows / 3 rows /
  1 column, at the current scale) and reset to 100 %, opacity, snap to corner, always on top, click-through, hide behind full-screen
  apps, virtual adapters, check the internet connection, graphs row, battery card while on battery, pin details for a tile, start at login, open the OS monitor (Task Manager / Activity Monitor / `gnome-system-monitor`), exit.
- Tray icon (`TrayIcon` + `NativeMenu`, created only for real runs): left click shows/hides the widget,
  menu: click-through, system monitor, exit. Hidden from the tray means hidden until shown from there again
  (the full-screen logic and the corner snap stand down meanwhile).
- Single instance via a named mutex; on Windows a second launch (without arguments) makes the first show
  itself at its place, in front of the other windows.

Per platform:

| | Windows | macOS | Linux X11 | Linux Wayland |
|---|---|---|---|---|
| Always on top | `Topmost` (`HWND_TOPMOST`; re-assert if Explorer restarts). A toggle turns it off; a click then raises the window through `HWND_TOPMOST` → `HWND_NOTOPMOST`, since `HWND_TOP` called from the widget reports success without moving it (seen on Windows 11) | `Topmost` → floating window level | `Topmost` → `_NET_WM_STATE_ABOVE` | The compositor decides; through XWayland it usually works, natively only with a layer-shell compositor |
| Hidden from taskbar / dock / Alt-Tab | `ShowInTaskbar="False"` + `WS_EX_TOOLWINDOW` | `MacOSPlatformOptions.ShowInDock = false` (whole app) | `ShowInTaskbar="False"` (`_NET_WM_STATE_SKIP_TASKBAR`) | n/a |
| Never steals focus | `WS_EX_NOACTIVATE` via `SetWindowLongPtr` on the `TryGetPlatformHandle()` HWND | `ShowActivated="False"`; a click still activates the app (NSPanel semantics are not exposed) | `ShowActivated="False"` | same |
| Rounded corners, dark chrome | `DwmSetWindowAttribute` 33 (`DWMWCP_ROUND`) and 20 | native when transparency is allowed; otherwise square | needs a compositor plus transparency; otherwise square | same |
| Click-through | `WS_EX_TRANSPARENT \| WS_EX_LAYERED` | `ignoresMouseEvents` on the NSWindow (objc call) | X11 input shape (XFixes) | not available |
| Position at the corner | yes | yes | yes | not from the app under native Wayland (apps cannot place themselves); XWayland yes |
| Start at login | shortcut in `shell:startup` | LaunchAgent plist in `~/Library/LaunchAgents` | `~/.config/autostart/*.desktop` | same |
| Full-screen app in front | hide when `SHQueryUserNotificationState` reports D3D full screen | optional: hide when the frontmost app is full screen (`NSWorkspace`) | skip | skip |

Avalonia 11 has no production Wayland backend; on Wayland desktops the app runs through XWayland,
which keeps always-on-top and positioning working on GNOME and KDE in practice but is not guaranteed.

---

## 7. Performance budget and how to prove it

| Item | Target | How to measure |
|---|---|---|
| CPU, 1 s updates | < 1.5 % of one core average for the whole process (measured 1.2 % after P1; Task Manager itself costs 1–3 %); < 3 ms of sampling work per tick (measured 1–4 ms) | `Get-Process` delta of `TotalProcessorTime` over 30–60 s; `--probe` prints per-sampler timings |
| Memory | < 120 MB working set (Avalonia + Skia); < 60 MB with NativeAOT | Task Manager Details / Activity Monitor / `smem` |
| GPU | 0 % between ticks | Task Manager GPU column for the process |
| GC | no gen-0 collections while idle (zero allocations in the tick path besides geometry) | `dotnet-counters monitor --counters System.Runtime` |
| Start | < 1 s to first paint | `PublishReadyToRun=true` or NativeAOT, one publish per RID |
| Accuracy vs Task Manager over 2 min side by side | CPU ± 2 pts, speed ± 0.05 GHz, memory exact, disk ± 2 pts, network ± 5 %, GPU ± 2 pts, temperature exact | `--probe` prints one line per second; compare visually |

Measured levers (P1): Avalonia's default 60 Hz render timer alone costs 0.6 % of a core while idle; a
10 Hz timer halves it. A D3D swap chain adds ~50 MB and driver threads; software rendering through a
redirection surface is right for a window that changes once per second.

Things that silently blow the budget: per-pixel window transparency, WMI per tick, chart libraries,
`PerformanceCounterCategory.GetInstanceNames()` on `GPU Engine` per tick, data binding fan-out that
re-layouts the whole window, animations.

---

## 8. Build phases

| Phase | Work | Done when |
|---|---|---|
| ✅ **P0 Scaffold** (½ day) | `dotnet new avalonia.app -f net10.0`, settings file, borderless dark window placed top-right, draggable and corner-resizable, Windows chrome from §6, context menu with Exit | Window sits in the corner, no taskbar entry, no focus steal, survives a 150 % → 200 % change |
| ✅ **P1 Samplers** (1 day) | `IMetricsProvider`, the Windows provider (`PdhQuery`, CPU/Memory/Disk/Network/GPU samplers), `SamplerLoop`, `--probe` console mode | Every number matches Task Manager within §7 tolerances for 2 minutes, including GPU temperature and Wi-Fi facts |
| ✅ **P2 Tiles** (1 day) | `Sparkline`, `Meter`, `Tile`, `ReflowPanel` (columns by width, density by height), colors, thresholds, tabular digits, tooltips, details row pinning | Screenshot matches the mockup at 1, 2 and 3 rows; CPU < 0.3 %; no allocations per tick beyond geometry |
| ✅ **P3 Behaviour** (½ day) | Window presets (1 row / 2 rows / 3 rows / 1 column), size and position persistence, update speed, density override, opacity, click-through + hotkey, start with Windows, full-screen hide, lock/sleep handling | All context-menu items work and persist in settings.json |
| ✅ **P4 Hardening** (½ day) | Multi-GPU and iGPU grouping, Ethernet + Wi-Fi together, adapter hot-plug, counter failures shown as "–", logging, ReadyToRun publish, footprint measurement | Runs for a day without growth in memory or handle count |
| ✅ **P5 Linux provider** (1 day, fixture-verified; real-machine run pending) | `/proc`, `/sys`, NVML, NetworkManager D-Bus; X11 chrome; autostart entry; tested on an X11 and a Wayland desktop | Every field shows a value or "–"; CPU/memory/network match `top`, `free` and `nvidia-smi` within tolerance |
| ✅ **UI revision** (½ day) | Bold titles and larger text, a graph row under every tile (per-core grid, 60-second graphs), continuous scale from the window size, resize from every edge and corner, app icon | Screenshots at 0.50–1.76× in 1, 2 and 6 rows; 51 self-test checks |
| **P6 macOS provider** (1½ days) | Mach host statistics, IOKit disk and GPU, CoreWLAN interop and the Location permission prompt, dock hiding, LaunchAgent; tested on Apple Silicon | Every field shows a value or "–"; numbers match Activity Monitor within tolerance |

Optional later: layout B; the reserved top app-bar (§4.5, Windows only); NativeAOT builds.

---

## 9. Risks and gotchas

- **First PDH sample is empty** for rate counters → show "–" for one tick, do not show 0.
- **GPU Engine counters list every process**; filter by LUID and sum per engine type, then take the
  max — otherwise you get Task Manager's per-process numbers, not its headline.
- **GPU temperature** needs WDDM 2.4+ (any recent NVIDIA/AMD driver); Intel iGPUs often return 0.
  Show "–", never 0 °C. Verify `KMTQAITYPE_ADAPTERPERFDATA`'s numeric value (62 in current
  `d3dkmthk.h`) against the SDK header you build with.
- **Laptop with iGPU + dGPU**: Task Manager shows GPU 0 and GPU 1; decide whether the strip shows
  both tiles or only the busiest/dedicated one (setting; default: dedicated).
- **Wi-Fi and Ethernet both up** (docked): show both tiles or the adapter with the default route
  (setting; default: all connected physical adapters, like Task Manager).
- **Per-monitor DPI**: `Window.Left/Top` are in DIPs of the window's current DPI; position with
  `SetWindowPos` in physical pixels to avoid off-by-scale jumps when the widget starts on the 4K
  monitor but the primary is 100 %.
- **Top-right corner covers other windows' close buttons** when they are maximized. Mitigations:
  the 8 DIP inset, snapping off (the toggle right of the cards) to park the widget elsewhere, click-through
  mode, or the app-bar placement (§4.5).
- **Counter registry corruption** (rare): `lodctr /R` repairs it; detect `PDH_CSTATUS_NO_OBJECT`
  and show "–" with a hint in the tooltip.
- **Sleep/resume**: PDH rate counters produce one bogus sample after resume; drop it.
- **Non-English Windows**: use `PdhAddEnglishCounter`, never localized names.
- **Antivirus**: a small P/Invoke-heavy exe that reads WLAN and GPU info is normal; sign the build
  if you distribute it.
- **Wayland**: no app-controlled positioning or always-on-top natively; the app relies on XWayland or
  a layer-shell compositor. Say so in the README rather than fighting it.
- **macOS limits**: SSID needs Location permission on macOS 14+; GPU temperature and the live CPU
  clock have no public source on Apple Silicon → "–". Hiding from the Dock applies to the whole app.
- **Linux GPU** depends on the vendor: NVML for NVIDIA, sysfs for AMD, nothing unprivileged for Intel.
- **`NetworkInterface.DnsSuffix`** throws on Unix; read `/etc/resolv.conf` or show "–".
- **Native interop per OS** is the bulk of the non-Windows work. Keep every call behind the provider
  interface, catch per field, and ship "–" when a call fails, so one broken API never blanks a tile.

---

## 10. First commands

```bash
dotnet new install Avalonia.Templates
```

```bash
dotnet new avalonia.app -n CompactPerf -o src/CompactPerf -f net10.0
```

```bash
dotnet add src/CompactPerf package Vortice.DXGI
```

```bash
dotnet add src/CompactPerf package ManagedNativeWifi
```

```bash
dotnet add src/CompactPerf package Tmds.DBus
```

Project settings worth setting from the start: `<TargetFramework>net10.0</TargetFramework>`,
`<Nullable>enable</Nullable>`, `<PublishReadyToRun>true</PublishReadyToRun>` (or `<PublishAot>true</PublishAot>`),
`<ApplicationManifest Condition="$([MSBuild]::IsOSPlatform('Windows'))">app.manifest</ApplicationManifest>`,
and one `dotnet publish -r <rid>` per platform (`win-x64`, `linux-x64`, `osx-arm64`). The Windows-only
packages (`Vortice.DXGI`, `ManagedNativeWifi`) are referenced unconditionally and only called behind
`OperatingSystem.IsWindows()`.

---

## 11. Licensing and distribution costs

| Component | License | Commercial use |
|---|---|---|
| Avalonia 11 (the core framework) | MIT | Free, no royalties, no revenue cap. The paid products from the same company (Avalonia XPF, the Avalonia Accelerate add-ons, support plans) are not needed for this app. |
| .NET 10 runtime and SDK, SkiaSharp, HarfBuzzSharp | MIT | Free |
| Vortice.Windows (DXGI), ManagedNativeWifi, Tmds.DBus | MIT | Free |
| NVML | Ships with the NVIDIA driver; the app only calls the installed library | Free |
| OS APIs: PDH, D3DKMT, WLAN, IOKit, CoreWLAN, `/proc`, `/sys`, D-Bus | Part of the OS | Free |
| Tauri 2 (if chosen instead) | MIT or Apache-2.0 | Free |
| Segoe UI Variable | Microsoft, licensed with Windows | Use it on Windows, never bundle it. On macOS and Linux use the system font, or bundle Inter (SIL Open Font License) for one look everywhere. |

Costs appear only when you distribute, and they are distribution costs, not licenses:

- **Windows**: a code-signing certificate or Microsoft's Trusted Signing service (tens to a few
  hundred USD per year) to avoid SmartScreen warnings, or a Microsoft Store developer account
  (19 USD once) if you publish there. Unsigned builds still run.
- **macOS**: an Apple Developer Program membership (99 USD per year) to sign and notarize, otherwise
  Gatekeeper blocks the app until the user right-clicks → Open.
- **Linux**: nothing.
- Use your own name and icon. Task Manager's colors and layout ideas are free to follow; the name
  "Task Manager" and Microsoft's icons are not.
