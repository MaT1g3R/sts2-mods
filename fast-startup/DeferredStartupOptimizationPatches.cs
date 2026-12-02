using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Nodes;

namespace FastStartup;

/// <summary>
/// Eliminates the ~500 ms synchronous main-thread freeze right after the main menu loads:
/// 1. Yields a process frame at the start of <see cref="NGame"/>.<c>LoadDeferredStartupAssetsAsync</c>
///    so <c>LaunchMainMenu</c> returns immediately and Godot renders the live main menu first.
/// 2. Spreads remaining <see cref="AtlasManager"/> loads across main-thread frames before
///    <see cref="OneTimeInitialization.ExecuteDeferred"/> runs.
/// 3. Moves <see cref="OneTimeInitialization"/>.<c>PrewarmJit</c> (~340 ms of pure CLR JIT work)
///    onto a background thread pool worker.
/// </summary>
[HarmonyPatch]
internal static class DeferredStartupOptimizationPatches
{
    private const double AtlasFrameBudgetMs = 12.0;

    private static readonly FieldInfo? KnownAtlasesField =
        AccessTools.Field(typeof(AtlasManager), "_knownAtlases");

    [HarmonyPrefix]
    [HarmonyPriority(Priority.Low)]
    [HarmonyPatch(typeof(NGame), "LoadDeferredStartupAssetsAsync", new Type[0])]
    private static bool FastLoadDeferredStartupAssetsAsync(NGame __instance, ref Task __result)
    {
        __result = LoadDeferredStartupAssetsOptimizedAsync(__instance);
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPriority(Priority.Low)]
    [HarmonyPatch(typeof(OneTimeInitialization), "PrewarmJit", new Type[0])]
    private static bool OffloadPrewarmJitToBackground()
    {
        _ = Task.Run(RunPrewarmJitBackground);
        return false;
    }

    private static async Task LoadDeferredStartupAssetsOptimizedAsync(NGame game)
    {
        // Let LaunchMainMenu return and render the first interactive main menu frame first.
        await YieldProcessFrameAsync(game);

        if (!GodotObject.IsInstanceValid(game))
        {
            return;
        }

        // Load remaining atlases on the main thread in frame-budgeted slices before ExecuteDeferred
        // and threaded PreloadManager sessions begin (required to avoid AtlasResourceLoader deadlocks).
        if (KnownAtlasesField?.GetValue(null) is string[] knownAtlases)
        {
            long sliceStartTs = Stopwatch.GetTimestamp();
            for (int i = 0; i < knownAtlases.Length; i++)
            {
                if (!GodotObject.IsInstanceValid(game))
                {
                    return;
                }

                string atlasName = knownAtlases[i];
                if (AtlasManager.IsAtlasLoaded(atlasName))
                {
                    continue;
                }

                AtlasManager.LoadAtlas(atlasName);

                if (i + 1 < knownAtlases.Length
                    && ElapsedMs(sliceStartTs, Stopwatch.GetTimestamp()) >= AtlasFrameBudgetMs)
                {
                    await YieldProcessFrameAsync(game);
                    sliceStartTs = Stopwatch.GetTimestamp();
                }
            }

            await YieldProcessFrameAsync(game);
            if (!GodotObject.IsInstanceValid(game))
            {
                return;
            }
        }

        // LoadAllAtlases inside ExecuteDeferred is now a 0ms no-op and PrewarmJit runs on a worker thread.
        OneTimeInitialization.ExecuteDeferred();
        await PreloadManager.LoadCommonAndMainMenuAssets();
        NGame.LogResourceStats("main menu loaded (complete)");
        SentryOverrideConfigWriter.ScheduleIfNeeded();
    }

    private static void RunPrewarmJitBackground()
    {
        try
        {
            Type writerType = typeof(PacketWriter);
            Type readerType = typeof(PacketReader);
            MethodInfo? writeListMethod = writerType.GetMethod("WriteList");
            MethodInfo? writeMethod = writerType.GetMethod("Write");
            MethodInfo? readListMethod = readerType.GetMethod("ReadList");
            MethodInfo? readMethod = readerType.GetMethod("Read");

            foreach (Type subtype in ReflectionHelper.GetSubtypes<IPacketSerializable>())
            {
                try
                {
                    MethodInfo? serialize = subtype.GetMethod("Serialize");
                    if (serialize != null)
                    {
                        RuntimeHelpers.PrepareMethod(serialize.MethodHandle);
                    }

                    MethodInfo? deserialize = subtype.GetMethod("Deserialize");
                    if (deserialize != null)
                    {
                        RuntimeHelpers.PrepareMethod(deserialize.MethodHandle);
                    }

                    RuntimeTypeHandle[] typeArgs = { subtype.TypeHandle };
                    if (writeListMethod != null)
                    {
                        RuntimeHelpers.PrepareMethod(writeListMethod.MethodHandle, typeArgs);
                    }
                    if (writeMethod != null)
                    {
                        RuntimeHelpers.PrepareMethod(writeMethod.MethodHandle, typeArgs);
                    }
                    if (readListMethod != null)
                    {
                        RuntimeHelpers.PrepareMethod(readListMethod.MethodHandle, typeArgs);
                    }
                    if (readMethod != null)
                    {
                        RuntimeHelpers.PrepareMethod(readMethod.MethodHandle, typeArgs);
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn($"[FastStartup] Background PrewarmJit failed for {subtype.Name}: {ex.Message}");
                }
            }

            foreach (Type subtype in ReflectionHelper.GetSubtypes<INetMessage>())
            {
                try
                {
                    PrepareSimpleMethod(subtype, "get_ShouldBuffer");
                    PrepareSimpleMethod(subtype, "get_LogLevel");
                    PrepareSimpleMethod(subtype, "get_Mode");
                    PrepareSimpleMethod(subtype, "get_ShouldBroadcast");
                }
                catch (Exception ex)
                {
                    Log.Warn($"[FastStartup] Background PrewarmJit failed for {subtype.Name}: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[FastStartup] Background PrewarmJit error: {ex.Message}");
        }
    }

    private static void PrepareSimpleMethod(Type type, string methodName)
    {
        MethodInfo? method = type.GetMethod(methodName);
        if (method != null)
        {
            RuntimeHelpers.PrepareMethod(method.MethodHandle);
        }
    }

    private static double ElapsedMs(long startTimestamp, long endTimestamp) =>
        (endTimestamp - startTimestamp) * 1000.0 / Stopwatch.Frequency;

    private static async Task YieldProcessFrameAsync(NGame game)
    {
        if (GodotObject.IsInstanceValid(game) && game.GetTree() is SceneTree tree)
        {
            await game.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        else
        {
            await Task.Yield();
        }
    }
}
