using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using Sts2DevTools.HotReload;

namespace Sts2DevTools;

[ModInitializer("Initialize")]
public static class Sts2DevToolsEntry
{
    public const string ModId = "Sts2DevTools";
    private const string HarmonyId = "com.vmservice.sts2devtools";

    public static void Initialize()
    {
        try
        {
            new Harmony(HarmonyId).PatchAll(typeof(Sts2DevToolsEntry).Assembly);
            HotReloadHost.Initialize();
            Log.Info($"[{ModId}] Initialized successfully.");
        }
        catch (Exception ex)
        {
            Log.Error($"[{ModId}] Failed to initialize: {ex}");
        }
    }
}
