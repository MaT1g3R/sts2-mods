# Fast Startup (`FastStartup`) — Startup Time Savings & Architecture

Startup optimisation mod for **Slay the Spire 2** (`v0.114.0`) focused on minimising **time from game launch to a visually visible, clickable main menu** (both mouse and keyboard/controller input).

---

## Executive Summary (Before vs After)

Measured on a real modded Steam installation with **1,431 Steam Cloud save files** (`1,418` run history files across 3 profiles + `13` critical save files) and active dev/companion mods.

| Milestone (Godot Ticks, `t = 0` at Engine Start) | Before (Unoptimised)¹ | After (`FastStartup` + Settings) | Improvement |
|---|---:|---:|---:|
| **Default launch → Main Menu loaded** *(with Intro Logo)* | ~9,437 ms *(9,675 ms w/ profiler)* | **3,091 ms** | **3.05× faster** (−6.35 s / −67%) |
| **Default launch → Interactive** *(after `ExecuteDeferred` freeze)* | ~9,934 ms *(10,172 ms w/ profiler)* | **3,099 ms** | **3.21× faster** (−6.84 s / −69%) |
| **Default launch → Visually & Fully Clickable** *(after 2.0 s `FadeIn`)* | **~11,434–11,934 ms**² | **3,099 ms** | **3.69–3.85× faster** (**−8.3 to −8.8 s**) |
| **Skip-Logo baseline → Interactive** *(excl. 3.98 s Intro Logo)* | ~5,954 ms *(6,192 ms w/ profiler)* | **3,099 ms** | **1.92× faster** (−2.86 s / −48%) |
| **Skip-Logo baseline → Visually & Fully Clickable** *(after 2.0 s `FadeIn`)* | **~7,454–7,954 ms**² | **3,099 ms** | **2.41–2.57× faster** (**−4.35 to −4.85 s**) |
| **Total wall time from Steam launch → Clickable** *(incl. ~0.80 s Steam Runtime + OS)* | **~12.2–12.7 s** *(~8.2–8.7 s skip-logo)* | **~3.90 s** | **~3.2× faster** *(~2.2× skip-logo)* |

1. The initial profiled run measured `9,675 ms` to `LoadMainMenu` and `10,172 ms` to interactive (`5,695 ms` / `6,192 ms` excluding the `3,980 ms` intro logo), which included `~238 ms` of temporary 59-hook startup profiler overhead. Unprofiled baseline figures above subtract that `~238 ms` for an apples-to-apples comparison against the final profiler-free `FastStartup` run (`3,091 ms` / `3,099 ms` in `godot.log`).
2. `NMainMenu._Ready()` starts a `2,000 ms` cubic ease-in fade from black (`NTransition.FadeIn(2f)`). While `MouseFilter` is set to `Ignore` immediately, the cubic ease-in leaves the screen dark (`threshold >= 0.58`) for `~1.2–1.6 s` and keeps `Transition.InTransition = true` (blocking all keyboard hotkeys and controller input in `NInputManager`) for `1,500 ms` (`75%` of `2.0 s`). The range shows `1,500 ms` (input unlocked / buttons clearly visible) through `2,000 ms` (fade complete).

---

## Per-Optimisation Breakdown

### Implemented in `FastStartup` (~4.5–5.0 s saved directly)

| # | Optimisation | Implementation | Before | After | Time Saved |
|---|---|---|---:|---:|---:|
| 1 | **Two-phase cloud save sync** | [`CloudSyncOptimizationPatches.cs`](CloudSyncOptimizationPatches.cs) | `~1,176 ms` critical path (`203 ms` sync + `973 ms` barrier wait; `2,072 ms` wall over `1,431` files) | **`44–48 ms`** critical path (`13` critical files; `1,418` `history/` files deferred post-menu in `4 ms` slices) | **−1,130 ms** |
| 2 | **Auto-create `override.cfg` to disable Sentry** *(takes effect from 2nd launch)* | [`SentryOverrideConfigWriter.cs`](SentryOverrideConfigWriter.cs) | `566 ms` (`506.3 ms` `SentryService.Initialize` spawning 5 subprocesses + `59.7 ms` shutdown; `611.8 ms` measured Godot-tick delta) | **`0.0 ms`** (`[Sentry.NET] Disabled: no DSN configured`; writer runs off-thread after deferred startup) | **−566 to −612 ms** |
| 3 | **Deferred atlas loading & background `PrewarmJit`** | [`DeferredStartupOptimizationPatches.cs`](DeferredStartupOptimizationPatches.cs) | `497–577 ms` synchronous main-thread freeze after `LoadMainMenu` (`PrewarmJit` `341 ms` + 10 atlases `132 ms` + `ModelDb.Preload` `69 ms`) | **`0 ms` frame-1 stall** (yields a frame first; 10 atlases in `12 ms` slices; 980-method `PrewarmJit` on `Task.Run`) | **−500 ms** *(post-menu freeze)* |
| 4 | **Metadata-based `ModelIdSerializationCache.Init`** | [`ModelCacheOptimizationPatches.cs`](ModelCacheOptimizationPatches.cs) | `546–554 ms` (`Type.GetProperties` + `GetCustomAttribute` across `1,864` types) | **`64.5 ms`** (`MetadataReader` scan `30.2 ms`, reflection on only `52` matching types `2.4 ms`; identical `Hash: 3397020519`) | **−485 ms** |
| 5 | **Early threaded `MainMenuEssentials` preload** | [`MainMenuPreloadOptimizationPatches.cs`](MainMenuPreloadOptimizationPatches.cs) | `436.5 ms` (`LoadMainMenuEssentials` + `static AssetSets()` + fullscreen wait) | **`83.7 ms`** (`7` assets requested right after `LoadEssentialAtlases`; `6/7` harvested immediately) | **−353 ms** |
| 6 | **Remove 2.0 s main-menu fade-in** | [`MainMenuFadeOptimizationPatches.cs`](MainMenuFadeOptimizationPatches.cs) | `2,000 ms` cubic ease-in fade (`~1,200–1,600 ms` obscured; `1,500 ms` keyboard/controller lock) | **`0.0 ms`** (instant reveal, `InTransition = false`, `MouseFilter = Ignore` on frame 1) | **−1,500 to −2,000 ms** *(time-to-clickable)* |
| — | *Overhead of loading `FastStartup` itself* | [`FastStartupEntry.cs`](FastStartupEntry.cs) | `0 ms` | **`+67 ms`** (`Harmony.PatchAll` via `Sts2HotReloader`) | *+67 ms* |

### Complementary Non-Mod Changes (Also Measured)

| Change | How | Before | After | Time Saved |
|---|---|---:|---:|---:|
| **Skip Intro Logo** | Built-in STS2 setting (`SettingsSave.SkipIntroLogo`) | `3,980 ms` (`LoadLogoAnimation` + `FadeIn` + `PlayAnimation` + `FadeOut`) | **`0.0 ms`** | **−3,980 ms** |
| **Zero Steam Workshop subscriptions** | Move Workshop mods to local `<game>/mods/` to avoid `ModManager.CheckSteamBranchSupport()` uncached Steam UGC network round-trip | `~364 ms` net interactive delta (`~281 ms` excess UGC wait + `140 ms` mod load + `54 ms` loc probes) | **`0.0 ms`** | **−364 ms** |

---

## How Each Optimisation Works

1. **Two-Phase Cloud Save Sync (`CloudSyncOptimizationPatches`)**
   - Vanilla `SaveManager.SyncCloudToLocal` syncs every profile's `history/*.run` file (`1,431` files here) before `InitProfileId`, and `CloudSaveStore.SyncCloudToLocalInternal` asynchronously reads and UTF-8 decodes each file's full contents even when size and timestamp already match, hopping across Godot's main-thread `SynchronizationContext` ~180 times.
   - `FastStartup` replaces single-file verification with a single native `FileInfo` stat + 64-byte header corruption check, extracts `unique_id` via zero-DOM `Utf8JsonReader`, syncs only the `13` critical files before boot (`44–48 ms`), and defers the `1,418` run history files into `4 ms` frame-budgeted slices after the main menu renders.

2. **Metadata-Based `ModelIdSerializationCache.Init` (`ModelCacheOptimizationPatches`)**
   - Vanilla `CachePropertiesForType` reflects every property on all `1,864` model types (`~404 ms` in `Type.GetProperties` alone).
   - `FastStartup` reads raw ECMA-335 metadata in memory via `Assembly.TryGetRawMetadata` + `System.Reflection.Metadata.MetadataReader` to find the ~52 types that actually declare `[SavedPropertyAttribute]`, reflecting only those types while producing the exact same cached property lists, net IDs, and `XxHash32` (`3397020519`).

3. **Deferred Atlas Loading & Background `PrewarmJit` (`DeferredStartupOptimizationPatches`)**
   - Vanilla `NGame.LoadDeferredStartupAssetsAsync` runs `OneTimeInitialization.ExecuteDeferred()` synchronously right after `LoadMainMenu()`, freezing the main thread for `~500–577 ms` before the main menu even paints its first frame.
   - `FastStartup` yields a Godot process frame first so the menu paints immediately, loads the remaining `10` atlases on the main thread in `12 ms` slices (avoiding `AtlasResourceLoader` deadlocks), and offloads `OneTimeInitialization.PrewarmJit` (`980` pure CLR `RuntimeHelpers.PrepareMethod` calls) onto `Task.Run`.

4. **Early Threaded `MainMenuEssentials` Preload (`MainMenuPreloadOptimizationPatches`)**
   - Fires `ResourceLoader.LoadThreadedRequest` for the `7` main-menu essential assets right after `AtlasManager.LoadEssentialAtlases()` (plus `controller_atlas`) so Godot's loader threads run in parallel with `LocManager`, `ModelDb.Init`, `ModelIdSerializationCache.Init`, `NGame._Ready`, and `InitProgressData`.
   - Harvests the completed assets directly into `PreloadManager.Cache` without triggering `static AssetSets()` until post-main-menu deferred loading.

5. **Instant Main-Menu Reveal (`MainMenuFadeOptimizationPatches`)**
   - Intercepts only `NTransition.FadeIn` calls originating inside `NMainMenu._Ready()`, killing any active transition tween, zeroing `_simpleTransition` / `_gradientTransition` alpha and the transition shader `threshold`, clearing `InTransition = false`, and setting `MouseFilter = Ignore` immediately. All run, room, and logo transitions remain unchanged.

6. **Automatic `override.cfg` Creation (`SentryOverrideConfigWriter`)**
   - `SentryService.Initialize()` runs as an autoload before any C# mod loads, spending `~506 ms` spawning 5 subprocesses (`crashpad_handler` / OS probes) even though STS2 `v0.114.0` disables Sentry for modded sessions anyway (`+60 ms` shutdown).
   - After deferred main-menu startup finishes (zero boot cost), `FastStartup` checks on a background thread whether `<game_dir>/override.cfg` exists; if absent, it creates it via `FileMode.CreateNew` with `sentry/config/dsn=""` and `sentry/options/auto_init=false` so all subsequent launches skip Sentry initialisation in `0.0 ms` without ever overwriting an existing `override.cfg`.

---

## Where the Remaining `3.10 s` Goes

Breakdown of the final **`3,099 ms`** Godot-tick boot (`~3.90 s` total wall time from Steam launch) from `/tmp/sts2-boot.log` and `godot.log`:

| Segment | Duration | Notes |
|---|---:|---|
| **Steam Linux Runtime 3 (`pressure-vessel`) + OS launch** *(pre-Godot)* | `~800 ms` | Runs before Godot `t = 0` (`bwrap` bind-mounts, dynamic linker, Steam Overlay / Fossilize layers) |
| **Vulkan Forward+ & Fossilize shader cache init** | `~543 ms` | NVIDIA RTX 4070 Ti device, swapchain, core Forward+ shaders |
| **`.NET 9 CoreCLR` + `sts2.dll` (`10.7 MB`) load** | `~304 ms` | Embedded CLR startup + C# script bridge |
| **Other installed mods** | `~436 ms` | `SlayTheRelicsExporter` (`~230 ms`), `Sts2HotReloader` host (`~37 ms`), `RunHistoryPlus` (`62 ms`), `RunResumer` (`85 ms`), `Sts2Calculator` (`22 ms`) |
| **Godot `game.tscn` + `NMainMenu` child `_Ready` trees** | `~508 ms` | `game.tscn` (`~251 ms`) + `NMainMenu` (`~257 ms`) |
| **GDExtensions + FMOD + Godot `.pck` mount** | `~361 ms` | `libsentry.so` / `libspine_godot.so` / `libGodotFmod.so` (`154 ms`), FMOD init (`112 ms`), `SlayTheSpire2.pck` (`95 ms`) |
| **Remaining C# game init** | `~770 ms` | `ModelDb.Init` (`156 ms`), `SaveManager` + `ModManager` scan (`141 ms`), `InitProgressData`/`Profile`/`Prefs` (`107 ms`), `LoadMainMenuEssentials` (`84 ms`), `InitPools` (`65 ms`), `ModelIdSerializationCache` (`65 ms`), `LocManager` (`52 ms`), `DoCloudSync` (`44 ms`), `SteamInitializer` (`35 ms`), `NDevConsole`/audio/atlases (`~55 ms`) |
| **`FastStartup` mod init** | `~67 ms` | `Harmony.PatchAll` (5 Harmony patch classes) |

*(The Godot-tick rows above total `~3.0–3.1 s` depending on frame alignment and window fullscreen timing; adding the `~800 ms` pre-Godot Steam Runtime / OS startup gives `~3.90 s` total wall time from Steam launch.)*

---

## Test Environment

| Parameter | Value |
|---|---|
| **Game** | Slay the Spire 2 `v0.114.0` (MegaDot / Godot `v4.5.1.m.14.mono`, Vulkan `1.4.357` Forward+) |
| **Hardware & OS** | AMD Ryzen 7 5800X3D (8C/16T) · NVIDIA GeForce RTX 4070 Ti · Linux (Steam Runtime 3 `sniper`) |
| **Display** | 2560×1440 Fullscreen · VSync off |
| **Save Dataset** | 3 profiles, `1,431` Steam Cloud files (`1,418` `history/*.run` + `13` critical files), `294 KB` `progress.save` |
| **Measurement Sources** | STS2 `[Startup] Time to main menu` logs in `godot.log`, temporary Harmony phase profiler (removed from shipped build), and wall-clock stdout timestamps via `/tmp/sts2-boot.log` |
