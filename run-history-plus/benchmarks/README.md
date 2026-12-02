# Run History Plus — Performance Benchmark Report

Individual and combined in-game benchmarks of every performance optimisation in **Run History Plus** (`v1.2.0`, commit `cdd538e`) against pure vanilla **Slay the Spire 2** (`v0.114.0`).

- **Raw benchmark dataset**: [`raw/2026-12-02-sts2-v0.114.0-results.json`](raw/2026-12-02-sts2-v0.114.0-results.json) (27 scenarios, every trial and per-flip sample, sub-phase timings, and per-optimisation invocation counters)
- **Editable Excalidraw diagram sources**: [`diagrams/`](diagrams/) (`.excalidraw` + rendered `.svg`)

---

## Executive Summary

Measured on a real **887-run history** (`profile2`, ~1,667 files including `.backup`s, schema v12):

| Metric | Vanilla STS2 (Baseline) | Full Run History Plus (`Chunk=16`) | Improvement |
|---|---:|---:|---:|
| **Open Run History → Run 0 Rendered** (median) | **197.28 ms** | **21.31 ms** | **9.26× faster** (−176.0 ms / −89.2%) |
| **Click-Frame Main-Thread Stall** (warm median) | **187.36 ms** | **1.52 ms** | **123× less blocking** (zero click freeze) |
| **Next / Prev Run Switch Rendered** (median) | **181.62 ms** | **3.88 ms** | **46.8× faster** (−177.7 ms / −97.9%) |
| **Next / Prev Run Switch Rendered** (mean / p95) | 217.24 ms / 287.14 ms | 5.18 ms / 8.54 ms | **41.9×** mean / **33.6×** p95 |

![Vanilla vs Run History Plus Pipeline](diagrams/04-pipeline-architecture.svg)

*(Editable source: [`diagrams/04-pipeline-architecture.excalidraw`](diagrams/04-pipeline-architecture.excalidraw))*

---

## Environment & Methodology

| Parameter | Details |
|---|---|
| **Game / Mod** | Slay the Spire 2 `v0.114.0` · Run History Plus `v1.2.0` (`cdd538e`) |
| **Hardware & OS** | AMD Ryzen 7 5800X3D (8C/16T) · NVIDIA GeForce RTX 4070 Ti · Linux `7.3.6-arch1-2` |
| **Renderer** | Godot Vulkan 1.4 Forward+ · 1920×1080 windowed · VSync off · 500 fps cap |
| **Primary Dataset (`profile2`)** | **887 `.run` files** (~1,667 files with `.backup`s), newest runs schema v12. Run 0: 31 floors, 11 relics, 25 cards (17 unique), 48 KB. Switch sequence: `0 → 1 → 2 → 3 → 4 → 3 → 2 → 1` (7 flips/trial; runs span 12–49 floors, 3–22 relics, 13–22 unique cards, 20–85 KB). |
| **Migration Dataset (`profile1`)** | **501 `.run` files**, newest runs schema **v10/v11** requiring sequential migration to v12 on load. |
| **Isolation** | `RunHistoryPlus` and `RunResumer` shut down before baseline; zero foreign patches on `RunHistoryScreen` verified via `Harmony.GetAllPatchedMethods()`. Cold-process JIT warmup run before Scenario `00`; `GC.Collect()` and 4 settle frames between trials. |

### Metric Definitions

1. **Open → Run 0 Rendered (`RenderedMs`)**: Wall-clock `Stopwatch` time from invoking `NMainMenuSubmenuStack.PushSubmenuType<NRunHistory>()` (the Compendium **Run History** button handler) until `NRunHistory.DisplayRun` finishes for Run 0 **and** Godot emits `RenderingServer.FramePostDraw` for the rendered frame.
   - **Click-Frame Stall (`SyncClickMs`)**: Time blocked synchronously inside the click handler before returning to Godot's frame loop.
2. **Next / Prev Run Switch Rendered (`RenderedMs`)**: Wall-clock time from invoking `OnLeftButtonButtonReleased` / `OnRightButtonButtonReleased` until `DisplayRun` completes for the target run **and** `FramePostDraw` fires (after a 600 ms settle on Run 0 to reflect realistic browsing with background prefetch).

---

## 1. Metric 1: Click Run History → Run 0 Rendered

![Metric 1: Open to Run 0 Rendered](diagrams/01-open-run0-latency.svg)

*(Editable source: [`diagrams/01-open-run0-latency.excalidraw`](diagrams/01-open-run0-latency.excalidraw))*

---

## 2. Metric 2: Switch to Next / Prev Run

![Metric 2: Next / Prev Run Switch Latency](diagrams/02-switch-run-latency.svg)

*(Editable source: [`diagrams/02-switch-run-latency.excalidraw`](diagrams/02-switch-run-latency.excalidraw))*

---

## 3. Standalone Optimisations on Top of Vanilla Baseline (`profile2`, 887 runs)

Each row enables **only that single optimisation** on top of pure vanilla STS2, followed by the combined configurations.

| Scenario | Implementation | Open → Run 0 Rendered (med) | Click-Frame Stall (warm med) | vs Vanilla (Open) | Switch Rendered (med / mean / p95) | vs Vanilla (Switch med) |
|---|---|---:|---:|---:|---:|---:|
| **00. Baseline (Vanilla STS2)** | Unpatched game | **197.28 ms** | 187.36 ms | 1.00× | **181.62 ms** / 217.24 / 287.14 | 1.00× |
| **01. + Fast `CanBeShown()`** | [`RunHistoryPatches.cs`](../Patches/RunHistoryPatches.cs) | 190.21 ms | 184.06 ms | 1.04× (−7.1 ms) | 179.84 ms / 215.06 / 284.78 | 1.01× |
| **02. + Single-pass `NDeckHistoryEntry.Reload()`** | [`FastRunHistoryRenderer.cs`](../UI/FastRunHistoryRenderer.cs) | 226.97 ms¹ | 218.18 ms | 0.87× (+29.7 ms)¹ | 179.48 ms / 213.92 / 282.58 | 1.01× |
| **03. + Deck Label Ellipsis & Pre-size Fix** | [`FastRunHistoryRenderer.cs`](../UI/FastRunHistoryRenderer.cs) | **24.14 ms** | 17.08 ms | **8.17× (−173.1 ms)** | **16.16 ms** / 17.62 / 23.21 | **11.24× (−165.5 ms)** |
| **04. + Session Dummy `Player` & `UnlockState` Cache** | [`FastRunHistoryRenderer.cs`](../UI/FastRunHistoryRenderer.cs) | 193.74 ms | 185.72 ms | 1.02× (−3.5 ms) | 180.11 ms / 213.75 / 282.19 | 1.01× |
| **05. + Direct UTF-8 JSON Loader** | [`RunHistoryFilterBar.cs`](../UI/RunHistoryFilterBar.cs) | 195.40 ms | 186.82 ms | 1.01× (−1.9 ms) | 180.71 ms / 214.14 / 284.72 | 1.01× |
| **06. + UI Node Pooling only** | [`FastRunHistoryRenderer.cs`](../UI/FastRunHistoryRenderer.cs) | 191.45 ms | 184.59 ms | 1.03× (−5.8 ms) | **4.72 ms** / 14.71 / 45.37 | **38.48× (−176.9 ms)** |
| **07. + Async Open + Filename Index + Skeleton** | [`RunHistoryFilterBar.cs`](../UI/RunHistoryFilterBar.cs) | 228.04 ms² | **0.83 ms** | **226× less stall** | 180.53 ms / 214.13 / 284.67 | 1.01× |
| **08. + Sliding-Window Chunk Cache (`16`)** | [`RunChunkCache.cs`](../Core/RunChunkCache.cs) | 192.98 ms | 184.07 ms | 1.02× (−4.3 ms) | 177.48 ms / 211.09 / 278.62 | 1.02× (−4.1 ms) |
| **09. All Perf Fixes Combined (no RHP UI)** | All of 01–08 | **23.68 ms** | **0.76 ms** | **8.33×** (247× less stall) | **3.36 ms** / 4.65 / 8.38 | **54.05× (−178.3 ms)** |
| **10. Full `RunHistoryPlus` (`Chunk=16`, shipped)** | Full mod | **21.31 ms**³ | **1.52 ms** | **9.26×** (123× less stall) | **3.88 ms** / 5.18 / 8.54 | **46.81× (−177.7 ms)** |
| **11. Full `RunHistoryPlus` (`Chunk=0` / Off)** | Full mod, preload off | **19.21 ms**³ | **1.16 ms** | **10.27×** (162× less stall) | **6.18 ms** / 7.47 / 11.21 | **29.39× (−175.4 ms)** |

1. **Why `02` regresses when isolated on vanilla**: `ReloadDeckEntrySinglePass` explicitly applies `DefaultDeckLabelColor` via `AddThemeColorOverride` in its `else` branch (required when reusing pooled slots across upgraded/enchanted cards, omitted by vanilla `Reload()`). Without the ellipsis fix, that theme override invalidates the label and triggers an extra Linux Fontconfig `U+22EF` fallback scan on un-upgraded cards (+29.7 ms on Open). Once paired with the ellipsis fix (Section 4), it is a clean win.
2. **Why `07` alone is 228.0 ms wall-clock**: Async Open returns in **0.83 ms** and defers `DisplayRun` by 2 frames so the layout skeleton actually paints before cold instantiation runs; unpatched vanilla `DisplayRun` still executes its full ~177 ms Fontconfig scan once visible.
3. **Cold first-open of a session**: Instantiating `RunHistoryFilterBar`'s dropdowns and panels adds a one-time ~72 ms setup on the very first open of a session (93.15 ms cold vs 200.06 ms vanilla — still **2.15× faster**). Every subsequent open in the session takes **~20.9 ms** (`Chunk=16`) or **~19.1 ms** (`Chunk=0`).

---

## 4. High-Precision Breakdown Above the Fontconfig Noise Floor

Because vanilla's ~175 ms Linux Fontconfig `U+22EF` scan overwhelms 0.2–12 ms optimisations, the second pass measures every remaining optimisation **on top of the Deck Label Ellipsis & Pre-size Fix** (`24.14 ms` open / `16.16 ms` switch), plus the cumulative waterfall.

![High-Precision Waterfall and Micro-Optimisations](diagrams/03-optimisation-waterfall.svg)

*(Editable source: [`diagrams/03-optimisation-waterfall.excalidraw`](diagrams/03-optimisation-waterfall.excalidraw))*

| Scenario (`profile2`, 887 runs) | Open → Run 0 (med) | Δ vs `03` | Switch (med / mean / p95) | Δ vs `03` (med) | `LoadHistory` (med) | `DisplayRun` (med) |
|---|---:|---:|---:|---:|---:|---:|
| **03. Ellipsis & Pre-size Fix (fast base)** | 24.14 ms | — | 16.16 ms / 17.62 / 23.21 | — | 1.29 ms | 8.57 ms |
| **21. + Single-pass `Reload()`** | 23.41 ms | −0.73 ms | 15.58 ms / 17.44 / 23.06 | −0.58 ms (−3.6%) | 1.26 ms | 8.52 ms |
| **22. + Fast `CanBeShown()`** | **21.85 ms** | **−2.29 ms** | 15.49 ms / 17.26 / 22.66 | −0.67 ms | 1.26 ms | 8.29 ms |
| **23. + Session Dummy `Player` Cache** | 24.04 ms | −0.10 ms | 15.88 ms / 17.65 / 23.23 | −0.28 ms | 1.29 ms | 8.58 ms |
| **24. + Direct UTF-8 JSON Loader** | **22.45 ms** | **−1.69 ms** | 14.66 ms / 16.48 / 21.59 | **−1.50 ms (−9.3%)** | **0.41 ms** (3.1×) | 8.69 ms |
| **25. + UI Node Pooling** | 23.92 ms | −0.22 ms | **4.60 ms** / 5.99 / 9.95 | **−11.56 ms (−71.5%)** | 1.26 ms | **1.65 ms** (5.2×) |
| **26. + Sliding-Window Chunk Cache (`16`)** | 23.67 ms | −0.47 ms | 14.36 ms / 15.94 / 20.75 | **−1.80 ms (−11.1%)** | **0.00 ms** | 8.72 ms |
| **27. + Async Open & Skeleton** | **22.80 ms** (`Sync: 0.75 ms`) | **−1.34 ms** | 15.62 ms / 17.57 / 23.82 | −0.54 ms | 1.27 ms | 8.46 ms |
| **28. Ellipsis + Pooling + Dummy Player Cache** | 23.82 ms | −0.32 ms | **4.43 ms** / 5.87 / 9.83 | −0.17 ms vs `25` | 1.23 ms | **1.53 ms** |
| **29. Ellipsis + Pooling + Player + Chunk (`16`)** | 24.26 ms | +0.12 ms | **3.25 ms** / 4.40 / 7.67 | **−1.18 ms (−26.6%) vs `28`** | **0.00 ms** | 1.55 ms |

### Direct `NRunHistory.CanBeShown()` Micro-Benchmark (20 iterations, `profile2`)

| Implementation | Median | Speedup | Notes |
|---|---:|---:|---|
| Vanilla (`SaveManager.GetRunHistoryCount()` via `DirAccess.GetFilesAt`) | **1.664 ms** | 1.00× | Enumerates all ~1,667 directory entries into a Godot array and counts `.run` files |
| Run History Plus (`Directory.EnumerateFiles(dir, "*.run").Any()`) | **0.257 ms** | **6.47×** | Short-circuits on the first matching `.run` file; called on Compendium open & vanilla `OnSubmenuShown()` |

---

## 5. Legacy Schema Migration Dataset (`profile1`, 501 runs, schema v10/v11 → v12)

Runs 0–4 in `profile1` are older schema versions (`v10` / `v11`) requiring sequential JSON migrations on every load. Run 0 is a tiny 1-floor / 4-unique-card run (4 KB), while Runs 1–4 are typical full runs (9–26 unique cards, 19–80 KB).

| Scenario (`profile1` v10/v11) | Open → Run 0 (med) | Switch Rendered (med / mean / p95) | `LoadHistory` (med) |
|---|---:|---:|---:|
| **30. Baseline (Vanilla STS2)** | 48.02 ms | **200.09 ms** / 209.95 / 335.61 | 2.00 ms |
| **31. + Ellipsis & Pre-size Fix only** | 11.60 ms | 16.61 ms / 17.99 / 25.20 | 1.76 ms |
| **32. + Ellipsis + Direct UTF-8 & Migration** | 11.87 ms | 15.84 ms / 17.10 / 24.05 | **1.05 ms** (1.7×) |
| **33. + Ellipsis + Chunk Cache (`16`)** | 12.81 ms | 15.62 ms / 16.75 / 22.80 | **0.00 ms** |
| **34. Full `RunHistoryPlus` (`Chunk=16`)** | **12.36 ms** (`Sync: 1.59 ms`) | **4.29 ms** / 6.68 / 14.62 | **0.00 ms** |
| **35. Full `RunHistoryPlus` (`Chunk=0` / Off)** | **10.93 ms** (`Sync: 1.16 ms`) | **6.72 ms** / 9.18 / 16.74 | — |

---

## 6. Key Findings & Takeaways

1. **Deck Label Ellipsis & Pre-size Fix is the single largest win on Linux** (`U+22EF → U+2026`, clear placeholder text, pre-size to `196×50` before `AddChild`). Alone it accounts for **−173.1 ms (8.2×)** on Open and **−165.5 ms (11.2×)** on Switch. Applying it **before `AddChild`** (as [`FastRunHistoryRenderer.cs`](../UI/FastRunHistoryRenderer.cs) does) is critical: applying the exact same 3 lines inside `MegaLabel._Ready()` left ~105 ms of Fontconfig fallback scan on the table because Godot's C++ `ENTER_TREE` shapes the placeholder text before C# `_Ready()` executes.
2. **UI Node Pooling is the dominant Next/Prev switch optimisation once the ellipsis bug is fixed**: it drops switches a further **3.5×** (**16.16 ms → 4.60 ms**; `DisplayRun` **8.57 ms → 1.65 ms**). Even without the ellipsis fix, pooling alone brings steady-state reuse flips down to **4.43 ms**, while pool-growth flips (`0→1`, `3→4`) spike to **39.0 ms** — combining pooling with the ellipsis fix drops growth flips to **9.3 ms** (and **7.0 ms** with chunk caching).
3. **Sliding-Window Chunk Cache (`Chunk=16` vs `Chunk=0`) cuts ~36–37% off final switch latency**: once rendering takes ~1.6 ms, disk read + JSON deserialisation + async dispatch is over a third of flip time (`6.18 ms → 3.88 ms` on v12; `6.72 ms → 4.29 ms` on migrated v10/v11).
4. **Async Open + Filename Index + Skeleton removes the click hitch completely**: main-thread blocking on click falls from **187.4 ms → 0.76–1.52 ms (>120×)** while shaving **1.34 ms** off total Open-to-Rendered wall-clock time on top of the ellipsis fix.
5. **Direct UTF-8 JSON Loader, Fast `CanBeShown()`, Single-pass `Reload()`, and Dummy `Player` Cache** provide clean, compounding savings (`LoadHistory` **3.1×** faster on v12 and **1.7×** faster on migrated v10/v11 runs; `CanBeShown()` **6.5×** faster on 887 runs).
6. **Run History Plus UI overhead is negligible**: comparing `09` (all perf fixes without RHP's filter bar: **3.36 ms** switch) against `10` (full shipped mod: **3.88 ms** switch) shows the entire filter bar and virtualised Run Selector dropdown add only **~0.52 ms** per flip.
