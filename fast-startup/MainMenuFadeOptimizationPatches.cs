using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace FastStartup;

/// <summary>
/// Removes the 2-second cubic ease-in black screen fade triggered by <see cref="NMainMenu._Ready"/>
/// so the main menu is immediately visible and accepts keyboard/controller input on frame 1.
/// </summary>
[HarmonyPatch]
internal static class MainMenuFadeOptimizationPatches
{
    private static readonly StringName ThresholdParam = new("threshold");

    private static readonly FieldInfo? TweenField =
        AccessTools.Field(typeof(NTransition), "_tween");

    private static readonly FieldInfo? SimpleTransitionField =
        AccessTools.Field(typeof(NTransition), "_simpleTransition");

    private static readonly FieldInfo? GradientTransitionField =
        AccessTools.Field(typeof(NTransition), "_gradientTransition");

    private static readonly MethodInfo? SetInTransitionMethod =
        AccessTools.PropertySetter(typeof(NTransition), nameof(NTransition.InTransition));

    private static int _inMainMenuReadyDepth;

    internal static void Reset()
    {
        _inMainMenuReadyDepth = 0;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready), new Type[0])]
    private static void EnterMainMenuReady()
    {
        _inMainMenuReadyDepth++;
    }

    [HarmonyFinalizer]
    [HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready), new Type[0])]
    private static void ExitMainMenuReady()
    {
        if (_inMainMenuReadyDepth > 0)
        {
            _inMainMenuReadyDepth--;
        }
    }

    [HarmonyPrefix]
    [HarmonyPriority(Priority.Low)]
    [HarmonyPatch(
        typeof(NTransition),
        nameof(NTransition.FadeIn),
        new[] { typeof(float), typeof(string), typeof(CancellationToken?) })]
    private static bool SkipMainMenuFadeIn(NTransition __instance, ref Task __result)
    {
        if (_inMainMenuReadyDepth <= 0)
        {
            return true;
        }

        if (TweenField?.GetValue(__instance) is Tween activeTween)
        {
            activeTween.Kill();
            TweenField.SetValue(__instance, null);
        }

        ClearAlpha(SimpleTransitionField?.GetValue(__instance) as Control);
        ClearAlpha(GradientTransitionField?.GetValue(__instance) as Control);

        if (__instance.Material is ShaderMaterial shaderMaterial)
        {
            shaderMaterial.SetShaderParameter(ThresholdParam, 0f);
        }

        SetInTransitionMethod?.Invoke(__instance, new object[] { false });
        __instance.MouseFilter = Control.MouseFilterEnum.Ignore;
        __result = Task.CompletedTask;
        return false;
    }

    private static void ClearAlpha(Control? control)
    {
        if (control == null)
        {
            return;
        }

        Color modulate = control.Modulate;
        modulate.A = 0f;
        control.Modulate = modulate;
    }
}
