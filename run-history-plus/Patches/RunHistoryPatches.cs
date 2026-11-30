using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;
using RunHistoryPlus.UI;

namespace RunHistoryPlus.Patches;

internal static class RunHistoryFilterBarRegistry
{
    private static readonly ConditionalWeakTable<NRunHistory, RunHistoryFilterBar> Bars = new();
    private static readonly List<WeakReference<NRunHistory>> TrackedScreens = new();

    public static RunHistoryFilterBar GetOrCreate(NRunHistory screen)
    {
        PruneDeadScreens();

        if (!Bars.TryGetValue(screen, out RunHistoryFilterBar? bar))
        {
            bar = new RunHistoryFilterBar(screen);
            Bars.Add(screen, bar);
            TrackedScreens.Add(new WeakReference<NRunHistory>(screen));
        }

        return bar;
    }

    public static bool TryGet(NRunHistory screen, out RunHistoryFilterBar? bar)
    {
        return Bars.TryGetValue(screen, out bar);
    }

    public static void DisposeAll()
    {
        for (int i = TrackedScreens.Count - 1; i >= 0; i--)
        {
            if (TrackedScreens[i].TryGetTarget(out NRunHistory? screen) &&
                GodotObject.IsInstanceValid(screen) &&
                Bars.TryGetValue(screen, out RunHistoryFilterBar? bar))
            {
                bar.Dispose();
                Bars.Remove(screen);
            }
        }

        TrackedScreens.Clear();
    }

    private static void PruneDeadScreens()
    {
        for (int i = TrackedScreens.Count - 1; i >= 0; i--)
        {
            if (!TrackedScreens[i].TryGetTarget(out NRunHistory? screen) ||
                !GodotObject.IsInstanceValid(screen))
            {
                TrackedScreens.RemoveAt(i);
            }
        }
    }
}

[HarmonyPatch(typeof(NRunHistory), nameof(NRunHistory._Ready))]
internal static class RunHistoryReadyPatch
{
    public static void Postfix(NRunHistory __instance)
    {
        try
        {
            RunHistoryFilterBarRegistry.GetOrCreate(__instance);
        }
        catch (Exception ex)
        {
            Log.Error($"[RunHistoryPlus] Error attaching filter bar in NRunHistory._Ready: {ex}");
        }
    }
}

[HarmonyPatch(typeof(NRunHistory), nameof(NRunHistory.CanBeShown))]
internal static class RunHistoryCanBeShownPatch
{
    public static bool Prefix(ref bool __result)
    {
        try
        {
            string? historyDir = RunHistoryFilterBar.TryResolveHistoryDirPath();
            if (!string.IsNullOrEmpty(historyDir))
            {
                __result = Directory.Exists(historyDir) && Directory.EnumerateFiles(historyDir, "*.run").Any();
                return false;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[RunHistoryPlus] Fast CanBeShown check failed, falling back to vanilla: {ex.Message}");
        }

        return true;
    }
}

[HarmonyPatch(typeof(NRunHistory), nameof(NRunHistory.OnSubmenuOpened))]
internal static class RunHistoryOpenedPatch
{
    public static bool Prefix(NRunHistory __instance)
    {
        try
        {
            RunHistoryFilterBar bar = RunHistoryFilterBarRegistry.GetOrCreate(__instance);
            bar.OnSubmenuOpenedAsync();
            return false;
        }
        catch (Exception ex)
        {
            Log.Error($"[RunHistoryPlus] Error opening Run History asynchronously: {ex}");
            return true;
        }
    }
}

[HarmonyPatch(typeof(NRunHistory), "OnSubmenuShown")]
internal static class RunHistoryShownPatch
{
    public static bool Prefix(NRunHistory __instance)
    {
        if (RunHistoryFilterBarRegistry.TryGet(__instance, out RunHistoryFilterBar? bar) && bar != null)
        {
            // Suppress vanilla's synchronous CanBeShown() check, premature alpha fade-in,
            // and arrow-enable while our async loader + skeleton manages screen reveal.
            bar.OnSubmenuShown();
            return false;
        }

        return true;
    }
}

[HarmonyPatch(typeof(NRunHistory), "RefreshAndSelectRun", new[] { typeof(int) })]
internal static class RunHistorySelectRunPatch
{
    public static bool Prefix(NRunHistory __instance, int index, ref Task __result)
    {
        try
        {
            if (RunHistoryFilterBarRegistry.TryGet(__instance, out RunHistoryFilterBar? bar) && bar != null)
            {
                __result = bar.SelectRunAsync(index);
                return false;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"[RunHistoryPlus] Error selecting run at index {index}: {ex}");
        }

        return true;
    }
}

[HarmonyPatch(typeof(NRunHistory), "OnSubmenuHidden")]
internal static class RunHistoryHiddenPatch
{
    public static void Postfix(NRunHistory __instance)
    {
        try
        {
            if (RunHistoryFilterBarRegistry.TryGet(__instance, out RunHistoryFilterBar? bar) && bar != null)
            {
                bar.OnSubmenuHidden();
            }
        }
        catch (Exception ex)
        {
            Log.Error($"[RunHistoryPlus] Error cleaning up Run History on hide: {ex}");
        }
    }
}

[HarmonyPatch(typeof(NRunHistory), nameof(NRunHistory._Input))]
internal static class RunHistoryInputPatch
{
    public static bool Prefix(NRunHistory __instance, InputEvent inputEvent)
    {
        try
        {
            if (RunHistoryFilterBarRegistry.TryGet(__instance, out RunHistoryFilterBar? bar) && bar != null)
            {
                if (bar.HandleKeyInput(inputEvent))
                {
                    return false;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error($"[RunHistoryPlus] Error handling keyboard input in Run History: {ex}");
        }

        return true;
    }
}

[HarmonyPatch(typeof(NRunHistory), "DisplayRun", new[] { typeof(RunHistory) })]
internal static class RunHistoryDisplayRunPatch
{
    public static bool Prefix(NRunHistory __instance, RunHistory history)
    {
        try
        {
            if (RunHistoryFilterBarRegistry.TryGet(__instance, out RunHistoryFilterBar? bar) && bar != null)
            {
                bar.RenderRunFast(history);
                return false;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"[RunHistoryPlus] Fast DisplayRun failed, falling back to vanilla: {ex}");
        }

        return true;
    }
}

[HarmonyPatch(typeof(NRunHistory), "SelectPlayer", new[] { typeof(NRunHistoryPlayerIcon) })]
internal static class RunHistorySelectPlayerPatch
{
    public static bool Prefix(NRunHistory __instance, NRunHistoryPlayerIcon playerIcon)
    {
        try
        {
            if (RunHistoryFilterBarRegistry.TryGet(__instance, out RunHistoryFilterBar? bar) && bar != null)
            {
                bar.SelectPlayerFast(playerIcon);
                return false;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"[RunHistoryPlus] Fast SelectPlayer failed, falling back to vanilla: {ex}");
        }

        return true;
    }
}

[HarmonyPatch(typeof(NRunHistory), "OnLeftButtonButtonReleased", new[] { typeof(NButton) })]
internal static class RunHistoryLeftArrowPatch
{
    public static bool Prefix(NRunHistory __instance)
    {
        try
        {
            if (RunHistoryFilterBarRegistry.TryGet(__instance, out RunHistoryFilterBar? bar) && bar != null)
            {
                bar.StepRun(1);
                return false;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"[RunHistoryPlus] Error handling left arrow release: {ex}");
        }

        return true;
    }
}

[HarmonyPatch(typeof(NRunHistory), "OnRightButtonButtonReleased", new[] { typeof(NButton) })]
internal static class RunHistoryRightArrowPatch
{
    public static bool Prefix(NRunHistory __instance)
    {
        try
        {
            if (RunHistoryFilterBarRegistry.TryGet(__instance, out RunHistoryFilterBar? bar) && bar != null)
            {
                bar.StepRun(-1);
                return false;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"[RunHistoryPlus] Error handling right arrow release: {ex}");
        }

        return true;
    }
}

[HarmonyPatch(typeof(NRelicHistory), "OnRelicClicked", new[] { typeof(NRelic) })]
internal static class RelicHistoryClickedPatch
{
    public static bool Prefix(NRelicHistory __instance, NRelic node)
    {
        try
        {
            FastRunHistoryRenderer.OpenInspectRelicForVisibleHolders(__instance, node);
            return false;
        }
        catch (Exception ex)
        {
            Log.Error($"[RunHistoryPlus] Error opening inspect relic screen for visible holders: {ex}");
            return true;
        }
    }
}

[HarmonyPatch(typeof(NDeckHistoryEntry), "Reload")]
internal static class DeckHistoryEntryReloadPatch
{
    public static bool Prefix(NDeckHistoryEntry __instance)
    {
        try
        {
            FastRunHistoryRenderer.ReloadDeckEntrySinglePass(__instance);
            return false;
        }
        catch (Exception ex)
        {
            Log.Error($"[RunHistoryPlus] Single-pass deck entry reload failed, falling back to vanilla: {ex}");
            return true;
        }
    }
}

[HarmonyPatch(typeof(Log), nameof(Log.Info), new[] { typeof(string), typeof(int) })]
internal static class SuppressMigrationInfoLogPatch
{
    [ThreadStatic]
    private static int _suppressionDepth;

    public static void BeginSuppression() => _suppressionDepth++;

    public static void EndSuppression()
    {
        if (_suppressionDepth > 0)
        {
            _suppressionDepth--;
        }
    }

    public static bool Prefix(string? text)
    {
        if (_suppressionDepth > 0 &&
            text != null &&
            text.StartsWith("RunHistory migration", StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }
}
