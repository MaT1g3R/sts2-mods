using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace FastStartup;

/// <summary>
/// Mod entry point that applies STS2 startup optimisations.
/// </summary>
[ModInitializer("Initialize")]
public static class FastStartupEntry
{
    private const string HarmonyId = "com.vmservice.faststartup";
    private static Harmony? _harmony;

    public static void Initialize()
    {
        _harmony?.UnpatchAll(HarmonyId);
        _harmony = new Harmony(HarmonyId);
        _harmony.PatchAll(typeof(FastStartupEntry).Assembly);

        Log.Info("[FastStartup] Startup optimisations active");
    }

    public static void Shutdown()
    {
        CloudSyncOptimizationPatches.Reset();
        ModelCacheOptimizationPatches.Reset();
        MainMenuPreloadOptimizationPatches.Reset();
        MainMenuFadeOptimizationPatches.Reset();
        SentryOverrideConfigWriter.Reset();
        _harmony?.UnpatchAll(HarmonyId);
        _harmony = null;
        Log.Info("[FastStartup] Shut down cleanly");
    }
}
