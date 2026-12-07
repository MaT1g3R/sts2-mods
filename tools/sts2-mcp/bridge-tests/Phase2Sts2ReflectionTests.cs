using System.Reflection;
using MegaCrit.Sts2.Core.AutoSlay;
using MegaCrit.Sts2.Core.AutoSlay.Helpers;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.DevConsole;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;
using Sts2McpBridge.Runtime;
using Xunit;

namespace Sts2McpBridge.Tests;

public sealed class Phase2Sts2ReflectionTests
{
    private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void Phase2DevConsoleAndRunManagerApisExist()
    {
        Assert.NotNull(typeof(DevConsole).GetField("_commands", NonPublicInstance));
        Assert.NotNull(typeof(DevConsole).GetMethod(nameof(DevConsole.ProcessCommand), BindingFlags.Instance | BindingFlags.Public));
        Assert.NotNull(typeof(DevConsole).GetMethod(nameof(DevConsole.GetCompletionResults), BindingFlags.Instance | BindingFlags.Public));

        Assert.NotNull(typeof(NGame).GetMethod(nameof(NGame.StartNewSingleplayerRun), BindingFlags.Instance | BindingFlags.Public));
        Assert.NotNull(typeof(NGame).GetMethod(nameof(NGame.LoadRun), BindingFlags.Instance | BindingFlags.Public));

        Assert.NotNull(typeof(RunManager).GetMethod(nameof(RunManager.SetUpSavedSingleplayer), BindingFlags.Instance | BindingFlags.Public));
        PropertyInfo? shouldSave = typeof(RunManager).GetProperty(nameof(RunManager.ShouldSave), BindingFlags.Instance | BindingFlags.Public);
        Assert.NotNull(shouldSave);
        Assert.NotNull(shouldSave!.GetSetMethod(nonPublic: true));
        Assert.NotNull(typeof(RunManager).GetMethod(nameof(RunManager.ToSave), BindingFlags.Instance | BindingFlags.Public));
        Assert.NotNull(typeof(RunManager).GetMethod(nameof(RunManager.EnterRoomDebug), BindingFlags.Instance | BindingFlags.Public));
        Assert.NotNull(typeof(RunManager).GetMethod(nameof(RunManager.EnterRoom), BindingFlags.Instance | BindingFlags.Public));
        Assert.NotNull(typeof(RunManager).GetMethod(nameof(RunManager.EnterAct), BindingFlags.Instance | BindingFlags.Public));
        Assert.NotNull(typeof(RunManager).GetMethod(nameof(RunManager.EnterMapCoord), BindingFlags.Instance | BindingFlags.Public));
        Assert.NotNull(typeof(RunManager).GetMethod(nameof(RunManager.WinRun), BindingFlags.Instance | BindingFlags.Public));

        Assert.NotNull(typeof(CardCmd).GetMethod(nameof(CardCmd.Enchant), new[] { typeof(MegaCrit.Sts2.Core.Models.EnchantmentModel), typeof(MegaCrit.Sts2.Core.Models.CardModel), typeof(decimal) }));
        Assert.NotNull(typeof(CardCmd).GetMethod(nameof(CardCmd.Afflict), new[] { typeof(MegaCrit.Sts2.Core.Models.AfflictionModel), typeof(MegaCrit.Sts2.Core.Models.CardModel), typeof(decimal) }));
    }

    [Fact]
    public void Phase2DiagnosticsInspectionAndPatchTargetsExist()
    {
        Assert.NotNull(typeof(ActionQueueSet).GetField("_actionQueues", NonPublicInstance));
        Assert.NotNull(typeof(ActionExecutor).GetEvent(nameof(ActionExecutor.BeforeActionExecuted)));
        Assert.NotNull(typeof(ActionExecutor).GetEvent(nameof(ActionExecutor.AfterActionExecuted)));

        Assert.NotNull(typeof(CombatManager).GetEvent(nameof(CombatManager.CombatSetUp)));
        Assert.NotNull(typeof(CombatManager).GetEvent(nameof(CombatManager.CombatWon)));

        Assert.NotNull(typeof(MonsterMoveStateMachine).GetField("_currentState", NonPublicInstance));
        Assert.NotNull(typeof(MonsterMoveStateMachine).GetField("_performedFirstMove", NonPublicInstance));

        Assert.NotNull(typeof(CrystalSphereMinigame).GetField("_revealed", NonPublicInstance));

        Assert.NotNull(typeof(ScreenInvariants).GetMethod(nameof(ScreenInvariants.FindViolations), BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes));
        Assert.NotNull(typeof(ScreenInvariantMonitor).GetProperty(nameof(ScreenInvariantMonitor.Current), BindingFlags.Public | BindingFlags.Static));

        Assert.NotNull(typeof(FileDropHandler).GetMethod(nameof(FileDropHandler.OnFilesDropped), new[] { typeof(string[]) }));
        Assert.NotNull(typeof(Log).GetEvent(nameof(Log.LogCallback), BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(typeof(AutoSlayUnlocks).GetMethod(nameof(AutoSlayUnlocks.EpochIdsFor), BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(typeof(NOverlayStack).GetMethod(nameof(NOverlayStack.Clear), BindingFlags.Public | BindingFlags.Instance));

        MethodInfo? saveRunTarget = VerifySaveRunTracePatch.ResolveTargetMethod();
        Assert.NotNull(saveRunTarget);
        ParameterInfo[] ps = saveRunTarget!.GetParameters();
        Assert.Equal(2, ps.Length);
        Assert.Equal(typeof(MegaCrit.Sts2.Core.Saves.SerializableRun), ps[0].ParameterType);
        Assert.Equal(typeof(bool), ps[1].ParameterType);
    }
}
