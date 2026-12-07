using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Daily;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Runs;
using Sts2McpBridge.Config;

namespace Sts2McpBridge.Runtime;

// Play-safe lifecycle patches discovered by Harmony.PatchAll().
// Verify-only guards below do NOT carry [HarmonyPatch] on the class so play mode never patches them.

[HarmonyPatch(typeof(OneTimeInitialization), nameof(OneTimeInitialization.ExecuteEssential))]
internal static class BridgeEssentialInitPatch
{
    public static void Postfix()
    {
        Sts2McpBridgeEntry.OnLifecycleReady(NGame.Instance);
    }
}

[HarmonyPatch(typeof(NGame), nameof(NGame._Ready))]
internal static class BridgeGameReadyPatch
{
    public static void Postfix(NGame __instance)
    {
        Sts2McpBridgeEntry.OnLifecycleReady(__instance);
    }
}

internal static class VerifyProfileGuard
{
    internal static readonly FieldInfo? CurrentProfileIdField =
        AccessTools.Field(typeof(SaveManager), "_currentProfileId");

    internal static readonly FieldInfo? RunHistorySaveManagerField =
        AccessTools.Field(typeof(SaveManager), "_runHistorySaveManager");

    internal static readonly MethodInfo? CreateRunHistoryDirectoryMethod =
        AccessTools.Method(typeof(RunHistorySaveManager), nameof(RunHistorySaveManager.CreateRunHistoryDirectory), Type.EmptyTypes);

    private static readonly AccessTools.FieldRef<SaveManager, int?>? CurrentProfileIdRef =
        CurrentProfileIdField != null
            ? AccessTools.FieldRefAccess<SaveManager, int?>(CurrentProfileIdField)
            : null;

    private static readonly AccessTools.FieldRef<SaveManager, RunHistorySaveManager>? RunHistorySaveManagerRef =
        RunHistorySaveManagerField != null
            ? AccessTools.FieldRefAccess<SaveManager, RunHistorySaveManager>(RunHistorySaveManagerField)
            : null;

    public static MethodInfo? ResolveTargetMethod() =>
        AccessTools.Method(typeof(SaveManager), nameof(SaveManager.InitProfileId), new[] { typeof(int?) });

    public static void Apply(Harmony harmony)
    {
        MethodInfo target = ResolveTargetMethod()
            ?? throw new MissingMethodException(typeof(SaveManager).FullName, nameof(SaveManager.InitProfileId));
        MethodInfo postfix = AccessTools.Method(typeof(VerifyProfileGuard), nameof(InitProfilePostfix))
            ?? throw new MissingMethodException(typeof(VerifyProfileGuard).FullName, nameof(InitProfilePostfix));
        harmony.Patch(target, postfix: new HarmonyMethod(postfix));
    }

    // Run as Postfix so _profileSaveManager.LoadProfile() completes normally and preserves
    // LastProfileId, then override _currentProfileId = 3 and initialize Profile 3's run_history dir.
    public static void InitProfilePostfix(SaveManager __instance)
    {
        ApplyVerifyProfileOverride(Sts2McpBridgeEntry.CurrentMode, __instance);
    }

    internal static bool ApplyVerifyProfileOverride(BridgeMode mode, SaveManager? saveManager)
    {
        if (mode != BridgeMode.Verify || saveManager == null)
        {
            return false;
        }

        if (CurrentProfileIdRef == null || RunHistorySaveManagerRef == null)
        {
            throw new MissingFieldException(typeof(SaveManager).FullName, "_currentProfileId / _runHistorySaveManager");
        }

        CurrentProfileIdRef(saveManager) = BridgeConfig.VerifyProfileId;
        RunHistorySaveManager historyManager = RunHistorySaveManagerRef(saveManager);
        historyManager.CreateRunHistoryDirectory();
        return true;
    }
}

internal static class VerifyDailyUploadGuard
{
    public static MethodInfo? ResolveTargetMethod() =>
        AccessTools.Method(
            typeof(DailyRunUtility),
            nameof(DailyRunUtility.UploadScore),
            new[] { typeof(DateTimeOffset), typeof(int), typeof(List<SerializablePlayer>) });

    public static void Apply(Harmony harmony)
    {
        MethodInfo target = ResolveTargetMethod()
            ?? throw new MissingMethodException(typeof(DailyRunUtility).FullName, nameof(DailyRunUtility.UploadScore));
        MethodInfo prefix = AccessTools.Method(typeof(VerifyDailyUploadGuard), nameof(UploadScorePrefix))
            ?? throw new MissingMethodException(typeof(VerifyDailyUploadGuard).FullName, nameof(UploadScorePrefix));
        harmony.Patch(target, prefix: new HarmonyMethod(prefix));
    }

    public static bool UploadScorePrefix(ref Task __result)
    {
        if (ShouldAllowUpload(Sts2McpBridgeEntry.CurrentMode, out Task? suppressed))
        {
            return true;
        }

        __result = suppressed ?? Task.CompletedTask;
        return false;
    }

    internal static bool ShouldAllowUpload(BridgeMode mode, out Task? suppressedResult)
    {
        if (mode == BridgeMode.Verify)
        {
            suppressedResult = Task.CompletedTask;
            return false;
        }

        suppressedResult = null;
        return true;
    }
}

internal static class VerifySaveRunTracePatch
{
    public static MethodInfo? ResolveTargetMethod() =>
        AccessTools.Method(
            typeof(RunSaveManager),
            nameof(RunSaveManager.SaveRun),
            new[] { typeof(SerializableRun), typeof(bool) });

    public static void Apply(Harmony harmony)
    {
        MethodInfo target = ResolveTargetMethod()
            ?? throw new MissingMethodException(typeof(RunSaveManager).FullName, nameof(RunSaveManager.SaveRun));
        MethodInfo postfix = AccessTools.Method(typeof(VerifySaveRunTracePatch), nameof(SaveRunPostfix))
            ?? throw new MissingMethodException(typeof(VerifySaveRunTracePatch).FullName, nameof(SaveRunPostfix));
        harmony.Patch(target, postfix: new HarmonyMethod(postfix));
    }

    public static void SaveRunPostfix(SerializableRun save, bool isMultiplayer)
    {
        Verify.VerifyDiagnosticsService.OnSaveRunObserved(save, isMultiplayer);
    }
}
