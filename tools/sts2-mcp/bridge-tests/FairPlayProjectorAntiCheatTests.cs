using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using Sts2McpBridge.Config;
using Sts2McpBridge.Ipc;
using Sts2McpBridge.Runtime;
using Sts2McpBridge.State;
using Xunit;

namespace Sts2McpBridge.Tests;

public sealed class FairPlayProjectorAntiCheatTests
{
    private sealed record DummyCard(int RarityOrder, string Entry, int UpgradeLevel, int LiveDrawSlot);

    [Fact]
    public void DrawPileSortDestroysLiveShuffleOrderAndMatchesCanonicalOrder()
    {
        DummyCard[] liveShuffleOrder =
        {
            new(2, "BASH", 1, 0),
            new(0, "STRIKE_IRONCLAD", 0, 1),
            new(1, "ARMAMENTS", 0, 2),
            new(0, "DEFEND_IRONCLAD", 0, 3),
            new(0, "STRIKE_IRONCLAD", 1, 4),
            new(2, "ANGER", 0, 5),
        };

        IReadOnlyList<DummyCard> sortedA = FairPlayRedaction.SortDrawPileFair(
            liveShuffleOrder,
            static c => c.RarityOrder,
            static c => c.Entry,
            static c => c.UpgradeLevel);

        IReadOnlyList<DummyCard> sortedB = FairPlayRedaction.SortDrawPileFair(
            liveShuffleOrder.Reverse(),
            static c => c.RarityOrder,
            static c => c.Entry,
            static c => c.UpgradeLevel);

        Assert.Equal(sortedA.Select(static c => (c.Entry, c.UpgradeLevel)), sortedB.Select(static c => (c.Entry, c.UpgradeLevel)));
        Assert.Equal(new[]
        {
            ("DEFEND_IRONCLAD", 0),
            ("STRIKE_IRONCLAD", 0),
            ("STRIKE_IRONCLAD", 1),
            ("ARMAMENTS", 0),
            ("ANGER", 0),
            ("BASH", 1),
        }, sortedA.Select(static c => (c.Entry, c.UpgradeLevel)));
    }

    [Fact]
    public void CrystalSphereRedactsHiddenCellContents()
    {
        CrystalSphereCellSnapshot hidden = FairPlayRedaction.ProjectCrystalSphereCell(
            3, 4, isHidden: true, isHovered: true, itemType: "CrystalSphereRelic", itemTitle: "RareRelic");
        Assert.True(hidden.IsHidden);
        Assert.Null(hidden.RevealedItemType);
        Assert.Null(hidden.RevealedItemTitle);

        CrystalSphereCellSnapshot revealed = FairPlayRedaction.ProjectCrystalSphereCell(
            3, 4, isHidden: false, isHovered: false, itemType: "CrystalSphereRelic", itemTitle: "Relic");
        Assert.False(revealed.IsHidden);
        Assert.Equal("CrystalSphereRelic", revealed.RevealedItemType);
        Assert.Equal("Relic", revealed.RevealedItemTitle);
    }

    [Theory]
    [InlineData(IntentType.Hidden)]
    [InlineData(IntentType.Unknown)]
    public void EnemyHiddenAndUnknownIntentsStripAllMoveDetails(IntentType hiddenType)
    {
        EnemyIntentSnapshot projected = FairPlayRedaction.ProjectEnemyIntent(
            hiddenType,
            damagePerHit: 42,
            repeats: 3,
            totalDamage: 126,
            label: "42x3",
            title: "Secret Move",
            description: "Deals 126 damage.");

        Assert.True(projected.IsHidden);
        Assert.Equal(hiddenType.ToString(), projected.IntentType);
        Assert.Null(projected.DamagePerHit);
        Assert.Null(projected.Repeats);
        Assert.Null(projected.TotalDamage);
        Assert.Null(projected.Label);
        Assert.Null(projected.Title);
        Assert.Null(projected.Description);
    }

    [Fact]
    public void VisibleEnemyAttackIntentPreservesPublicIntentValues()
    {
        EnemyIntentSnapshot attack = FairPlayRedaction.ProjectEnemyIntent(
            IntentType.Attack,
            damagePerHit: 12,
            repeats: 2,
            totalDamage: 24,
            label: "12x2",
            title: "Aggressive",
            description: "Intends to attack.");

        Assert.False(attack.IsHidden);
        Assert.Equal(12, attack.DamagePerHit);
        Assert.Equal(2, attack.Repeats);
        Assert.Equal(24, attack.TotalDamage);
        Assert.Equal("12x2", attack.Label);
    }

    [Fact]
    public void MapNodeRedactionPreservesUnknownRoomWithoutOutcomeLeak()
    {
        MapNodeSnapshot node = FairPlayRedaction.ProjectMapNode(
            row: 2,
            col: 1,
            MapPointType.Unknown,
            "Travelable",
            new[] { new MapCoord(col: 2, row: 3), new MapCoord(col: 0, row: 3) },
            isCurrent: false);

        Assert.Equal("Unknown", node.PointType);
        Assert.Equal(new[] { new MapCoordDto(3, 0), new MapCoordDto(3, 2) }, node.Children);
    }

    [Theory]
    [InlineData("RunResumer")]
    [InlineData("RunResumer.Core")]
    public void DetectsRunResumerReplaySessionViaReflection(string assemblyName)
    {
        AssemblyBuilder asm = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assemblyName), AssemblyBuilderAccess.Run);
        ModuleBuilder mod = asm.DefineDynamicModule($"{assemblyName}.dll");
        TypeBuilder type = mod.DefineType("RunResumer.Replay.ReplaySession", TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed);
        PropertyBuilder prop = type.DefineProperty("IsActive", PropertyAttributes.None, typeof(bool), null);
        MethodBuilder getter = type.DefineMethod(
            "get_IsActive",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.SpecialName | MethodAttributes.HideBySig,
            typeof(bool),
            Type.EmptyTypes);
        ILGenerator il = getter.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);
        prop.SetGetMethod(getter);
        type.CreateType();

        Assert.True(FairPlayRedaction.DetectReplaySessionActive(new[] { asm }));
        Assert.False(FairPlayRedaction.DetectReplaySessionActive(new[] { typeof(FairPlayProjectorAntiCheatTests).Assembly }));
    }

    [Fact]
    public async Task CaptureScreenshotRejectsNodePathInPlayMode()
    {
        MainThreadPump pump = new MainThreadPump(BridgeMode.Play);
        ModeForbiddenException ex = await Assert.ThrowsAsync<ModeForbiddenException>(
            () => ViewportCapture.CaptureAsync(BridgeMode.Play, pump, "/root/Game", CancellationToken.None));
        Assert.Contains("ERR_MODE_FORBIDDEN", ex.Message);
    }

    [Fact]
    public void BridgeSourceNeverCallsMarkDebugToolUsedOrDebugCheats()
    {
        string bridgeDir = Path.Combine(TestPaths.RepoRoot, "tools", "sts2-mcp", "bridge");
        string verifyDir = Path.Combine(bridgeDir, "Verify") + Path.DirectorySeparatorChar;
        string objDir = Path.Combine(bridgeDir, "obj") + Path.DirectorySeparatorChar;
        string binDir = Path.Combine(bridgeDir, "bin") + Path.DirectorySeparatorChar;
        string[] csFiles = Directory.GetFiles(bridgeDir, "*.cs", SearchOption.AllDirectories);
        Assert.NotEmpty(csFiles);

        foreach (string file in csFiles)
        {
            if (file.StartsWith(objDir, StringComparison.OrdinalIgnoreCase) ||
                file.StartsWith(binDir, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string source = File.ReadAllText(file);
            if (!file.StartsWith(verifyDir, StringComparison.OrdinalIgnoreCase))
            {
                Assert.DoesNotContain("MarkDebugToolUsed", source, StringComparison.Ordinal);
            }
            Assert.DoesNotContain("CardCmd.AutoPlay", source, StringComparison.Ordinal);
            Assert.DoesNotContain("CardSelectorStack", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task RouterRejectsVerifyMethodsInPlayModeWhilePermittingPhase1Methods()
    {
        BridgeRouter playRouter = new(
            BridgeMode.Play,
            "secret-token",
            1234,
            _ => Task.FromResult(new StatusResult { Connected = true, Mode = "play", Pid = 1234 }),
            (_, _) => Task.FromResult(new VerifyShutdownResult { Ok = true }),
            () => new ProfileSnapshot(true, 1),
            new MainThreadPump(BridgeMode.Play));

        ConnectionSession session = new() { IsAuthenticated = true };

        string forbiddenJson = """{"jsonrpc":"2.0","id":1,"method":"verify/shutdown","params":{}}""";
        RpcResponse forbiddenResp = await playRouter.HandleLineAsync(forbiddenJson, session, CancellationToken.None);
        Assert.NotNull(forbiddenResp.Error);
        Assert.Equal(RpcErrorCodes.ModeForbidden, forbiddenResp.Error!.Code);

        // Unauthenticated requests must be rejected before dispatching any Phase 1 method.
        ConnectionSession unauth = new() { IsAuthenticated = false };
        string unauthJson = """{"jsonrpc":"2.0","id":2,"method":"state/get","params":{}}""";
        RpcResponse unauthResp = await playRouter.HandleLineAsync(unauthJson, unauth, CancellationToken.None);
        Assert.Equal(RpcErrorCodes.Unauthorized, unauthResp.Error!.Code);

        // Non-Godot synchronous knowledge/formulas must succeed in both play and verify modes.
        string formulasJson = """{"jsonrpc":"2.0","id":3,"method":"knowledge/formulas","params":{}}""";
        RpcResponse formulasResp = await playRouter.HandleLineAsync(formulasJson, session, CancellationToken.None);
        Assert.Null(formulasResp.Error);
        JsonElement formulasPayload = JsonSerializer.SerializeToElement(formulasResp.Result, ProtocolJson.Options);
        Assert.Equal("Hook.ModifyDamage", formulasPayload.GetProperty("damage").GetProperty("source_hook").GetString());
    }
}
