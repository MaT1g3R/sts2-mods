using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;
using RunHistoryPlus.UI;

namespace RunHistoryPlus.Patches;

[HarmonyPatch(typeof(NModInfoContainer), nameof(NModInfoContainer.Fill))]
internal static class ModInfoContainerFillPatch
{
    public static void Postfix(NModInfoContainer __instance, Mod mod)
    {
        try
        {
            ModSettingsPanelHelper.OnModInfoFilled(__instance, mod);
        }
        catch (Exception ex)
        {
            Log.Error($"[RunHistoryPlus] Error showing settings panel in Mod Settings: {ex}");
        }
    }
}

[HarmonyPatch(typeof(NModInfoContainer), nameof(NModInfoContainer.Clear))]
internal static class ModInfoContainerClearPatch
{
    public static void Postfix(NModInfoContainer __instance)
    {
        try
        {
            ModSettingsPanelHelper.OnModInfoCleared(__instance);
        }
        catch (Exception ex)
        {
            Log.Error($"[RunHistoryPlus] Error clearing settings panel in Mod Settings: {ex}");
        }
    }
}
