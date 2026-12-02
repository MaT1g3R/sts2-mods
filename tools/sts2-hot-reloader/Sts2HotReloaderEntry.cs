using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Debug;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;

namespace Sts2HotReloader;

[ModInitializer("Initialize")]
public static class Sts2HotReloaderEntry
{
    public const string ModId = "Sts2HotReloader";
    private const string HarmonyId = "com.vmservice.sts2hotreloader";

    public static void Initialize()
    {
        try
        {
            new Harmony(HarmonyId).PatchAll(typeof(Sts2HotReloaderEntry).Assembly);
            HotReloadHost.Initialize();
            Log.Info($"[{ModId}] Initialized successfully.");
        }
        catch (Exception ex)
        {
            Log.Error($"[{ModId}] Failed to initialize: {ex}");
        }
    }
}

internal static class HotReloadGameLifecycle
{
    private const string TimerNodeName = "Sts2HotReloaderPollTimer";

    public static void EnsureAttachedToGame(NGame? game)
    {
        try
        {
            if (ModManager.State != ModManagerState.Initialized)
            {
                return;
            }

            HotReloadHost.OnGameReady();

            NGame? target = game ?? NGame.Instance;
            if (target == null || !GodotObject.IsInstanceValid(target))
            {
                return;
            }

            if (target.GetNodeOrNull<Godot.Timer>(TimerNodeName) != null)
            {
                return;
            }

            Godot.Timer pollTimer = new Godot.Timer
            {
                Name = TimerNodeName,
                WaitTime = 0.25,
                OneShot = false,
                Autostart = true
            };
            pollTimer.Timeout += HotReloadHost.PollAndDrainOnMainThread;
            target.AddChild(pollTimer);
            Log.Info("[HotReload] Attached main-thread poll timer to NGame.");
        }
        catch (Exception ex)
        {
            Log.Error($"[HotReload] Failed to attach hot-reload lifecycle to NGame: {ex}");
        }
    }
}

// NGame._Ready normally runs before async ModManager.Initialize completes; hook ExecuteEssential
// (which runs right after ModManager.Initialize finishes) plus NGame._Ready and NModdingScreen._Ready
// so dev-mod ModManager registration and the main-thread poll timer always attach reliably.
[HarmonyPatch(typeof(OneTimeInitialization), nameof(OneTimeInitialization.ExecuteEssential))]
internal static class HotReloadEssentialInitPatch
{
    public static void Postfix()
    {
        HotReloadGameLifecycle.EnsureAttachedToGame(NGame.Instance);
    }
}

[HarmonyPatch(typeof(NGame), nameof(NGame._Ready))]
internal static class HotReloadGameReadyPatch
{
    public static void Postfix(NGame __instance)
    {
        HotReloadGameLifecycle.EnsureAttachedToGame(__instance);
    }
}

[HarmonyPatch(typeof(NModdingScreen), nameof(NModdingScreen._Ready))]
internal static class HotReloadModdingScreenReadyPatch
{
    public static void Prefix()
    {
        HotReloadGameLifecycle.EnsureAttachedToGame(NGame.Instance);
    }
}

[HarmonyPatch(typeof(NModdingScreen), nameof(NModdingScreen.OnModEnabledOrDisabled))]
internal static class HotReloadModdingScreenTogglePatch
{
    public static void Postfix(NModdingScreen __instance)
    {
        try
        {
            HotReloadHost.HandleModSettingsToggled(__instance);
        }
        catch (Exception ex)
        {
            Log.Error($"[HotReload] Failed to handle mod toggle in ModdingScreen: {ex}");
        }
    }
}

[HarmonyPatch(typeof(NGame), nameof(NGame._Input))]
internal static class HotReloadInputPatch
{
    public static void Postfix(NGame __instance, InputEvent inputEvent)
    {
        if (inputEvent is not InputEventKey { Pressed: true, Echo: false } key)
        {
            return;
        }

        if (NDevConsole.IsConsoleVisible)
        {
            return;
        }

        bool isF9 = key.Keycode == Key.F9 && !key.CtrlPressed && !key.AltPressed && !key.ShiftPressed && !key.MetaPressed;
        bool isCtrlShiftR = key.Keycode == Key.R && key.CtrlPressed && key.ShiftPressed && !key.AltPressed && !key.MetaPressed;
        if (!isF9 && !isCtrlShiftR)
        {
            return;
        }

        if (isCtrlShiftR)
        {
            Control? focus = __instance.GetViewport()?.GuiGetFocusOwner();
            if (focus is LineEdit or TextEdit)
            {
                return;
            }
        }

        __instance.GetViewport()?.SetInputAsHandled();
        HotReloadHost.ReloadAllModsNow();
    }
}
