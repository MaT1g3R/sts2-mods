using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;
using MegaCrit.Sts2.Core.TestSupport;

namespace FastStartup;

/// <summary>
/// Eliminates the ~400 ms <see cref="PreloadManager.LoadMainMenuEssentials"/> stall:
/// 1. Starts <see cref="ResourceLoader.LoadThreadedRequest"/> for the 7 main-menu essential
///    assets right after <see cref="AtlasManager.LoadEssentialAtlases"/> completes (so Godot's
///    background loader threads load them in parallel with LocManager, ModelDb.Init,
///    ModelIdSerializationCache.Init, NGame._Ready, and InitProgressData).
/// 2. Harvests the already-loaded resources directly into <see cref="PreloadManager.Cache"/>
///    in <see cref="PreloadManager.LoadMainMenuEssentials"/> without triggering
///    <c>static AssetSets()</c> (which eagerly builds CommonAssets + MainMenuSet) or stalling
///    on an extra <c>Task.Yield()</c> across the fullscreen switch.
/// </summary>
[HarmonyPatch]
internal static class MainMenuPreloadOptimizationPatches
{
    private static readonly object StateLock = new();
    private static bool _earlyPreloadStarted;
    private static string[]? _essentialPaths;
    private static HashSet<string>? _essentialPathSet;

    internal static void Reset()
    {
        lock (StateLock)
        {
            _earlyPreloadStarted = false;
            _essentialPaths = null;
            _essentialPathSet = null;
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(AtlasManager), nameof(AtlasManager.LoadEssentialAtlases), new Type[0])]
    private static void StartEarlyMainMenuPreload()
    {
        if (TestMode.IsOn || !PreloadManager.Enabled)
        {
            return;
        }

        NGame? game = NGame.Instance;
        if (game != null && !game.StartOnMainMenu)
        {
            return;
        }

        lock (StateLock)
        {
            if (_earlyPreloadStarted)
            {
                return;
            }
            _earlyPreloadStarted = true;
        }

        try
        {
            // Match vanilla's atlas set before MainMenuEssentials (ui_atlas, compressed_atlas,
            // plus controller_atlas which vanilla loaded incidentally via static AssetSets()).
            AtlasManager.LoadAtlas("controller_atlas");

            string[] paths = BuildMainMenuEssentialPaths();
            var pathSet = new HashSet<string>(paths, StringComparer.Ordinal);

            for (int i = 0; i < paths.Length; i++)
            {
                string path = paths[i];
                if (PreloadManager.Cache.ContainsKey(path))
                {
                    continue;
                }

                Error err = ResourceLoader.LoadThreadedRequest(path, "", useSubThreads: false, ResourceLoader.CacheMode.Reuse);
                if (err != Error.Ok)
                {
                    Log.Warn($"[FastStartup][Preload] Early LoadThreadedRequest failed for {path}: {err}");
                }
            }

            lock (StateLock)
            {
                _essentialPaths = paths;
                _essentialPathSet = pathSet;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[FastStartup][Preload] Early MainMenuEssentials preload setup failed, will fall back to vanilla: {ex.Message}");
            Reset();
        }
    }

    [HarmonyPrefix]
    [HarmonyPriority(Priority.Low)]
    [HarmonyPatch(typeof(PreloadManager), nameof(PreloadManager.LoadMainMenuEssentials), new Type[0])]
    private static bool FastLoadMainMenuEssentials(ref Task __result)
    {
        if (TestMode.IsOn)
        {
            __result = Task.CompletedTask;
            return false;
        }

        string[]? paths;
        HashSet<string>? pathSet;
        lock (StateLock)
        {
            if (!_earlyPreloadStarted || _essentialPaths == null || _essentialPathSet == null)
            {
                return true;
            }

            paths = _essentialPaths;
            pathSet = _essentialPathSet;
        }

        try
        {
            IReadOnlySet<string> loaded = PreloadManager.Cache.GetLoadedCacheAssets();
            PreloadManager.Cache.UnloadAssets(loaded.Except(pathSet));

            if (!PreloadManager.Enabled)
            {
                __result = Task.CompletedTask;
                return false;
            }

            List<string>? pending = null;

            for (int i = 0; i < paths.Length; i++)
            {
                string path = paths[i];
                if (PreloadManager.Cache.ContainsKey(path))
                {
                    continue;
                }

                ResourceLoader.ThreadLoadStatus status = ResourceLoader.LoadThreadedGetStatus(path);
                switch (status)
                {
                    case ResourceLoader.ThreadLoadStatus.Loaded:
                        StoreLoadedResource(path, ResourceLoader.LoadThreadedGet(path));
                        break;

                    case ResourceLoader.ThreadLoadStatus.InProgress:
                        pending ??= new List<string>(paths.Length - i);
                        pending.Add(path);
                        break;

                    default:
                        FallbackSyncLoad(path);
                        break;
                }
            }

            if (pending == null || pending.Count == 0)
            {
                __result = Task.CompletedTask;
                return false;
            }

            __result = WaitForPendingEssentialsAsync(pending);
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn($"[FastStartup][Preload] FastLoadMainMenuEssentials failed, falling back to vanilla: {ex.Message}");
            return true;
        }
    }

    private static async Task WaitForPendingEssentialsAsync(List<string> pending)
    {
        while (pending.Count > 0)
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                string path = pending[i];
                ResourceLoader.ThreadLoadStatus status = ResourceLoader.LoadThreadedGetStatus(path);
                switch (status)
                {
                    case ResourceLoader.ThreadLoadStatus.Loaded:
                        StoreLoadedResource(path, ResourceLoader.LoadThreadedGet(path));
                        pending.RemoveAt(i);
                        break;

                    case ResourceLoader.ThreadLoadStatus.InProgress:
                        break;

                    default:
                        FallbackSyncLoad(path);
                        pending.RemoveAt(i);
                        break;
                }
            }

            if (pending.Count > 0)
            {
                NGame? game = NGame.Instance;
                if (game != null && GodotObject.IsInstanceValid(game) && game.GetTree() is SceneTree tree)
                {
                    await game.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                }
                else
                {
                    await Task.Yield();
                }
            }
        }
    }

    private static void StoreLoadedResource(string path, Resource? resource)
    {
        if (resource == null)
        {
            Log.Error("[FastStartup][Preload] Resource loaded as null for path: " + path);
            return;
        }

        PreloadManager.Cache.SetAsset(path, resource);
    }

    private static void FallbackSyncLoad(string path)
    {
        Resource? resource = ResourceLoader.Load<Resource>(path, null, ResourceLoader.CacheMode.Reuse);
        if (resource != null)
        {
            PreloadManager.Cache.SetAsset(path, resource);
        }
        else
        {
            Log.Error("[FastStartup][Preload] Failed to load resource synchronously: " + path);
            PreloadManager.Cache.MarkAssetFailed(path);
        }
    }

    private static string[] BuildMainMenuEssentialPaths()
    {
        var list = new List<string>(8);
        list.AddRange(NMainMenu.AssetPaths);
        list.AddRange(NTransition.AssetPaths);
        list.AddRange(NSettingsScreen.AssetPaths);
        list.Add("res://shaders/hsv.gdshader");
        list.Add("res://shaders/dark_blur.gdshader");
        return list.Distinct(StringComparer.Ordinal).ToArray();
    }
}
