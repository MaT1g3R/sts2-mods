using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Sts2McpBridge.Actions;
using Sts2McpBridge.Runtime;
using Sts2McpBridge.Verify;

namespace Sts2McpBridge.Ipc;

internal static class Phase2RouterHandlers
{
    public static async Task<RpcResponse?> TryHandleAsync(
        string method,
        RpcRequest request,
        MainThreadPump pump,
        CancellationToken ct)
    {
        return method switch
        {
            "verify/console_exec" => await HandleConsoleExecAsync(request, pump, ct).ConfigureAwait(false),
            "verify/console_list_commands" => RpcResponse.Ok(
                request.Id,
                new { commands = await pump.InvokeAsync(DevConsoleBridge.ListCommands, ct).ConfigureAwait(false) }),
            "verify/console_complete" => await HandleConsoleCompleteAsync(request, pump, ct).ConfigureAwait(false),
            "verify/setup_scenario" => await HandleSetupScenarioAsync(request, pump, ct).ConfigureAwait(false),
            "verify/modify_player" => await HandleModifyPlayerAsync(request, pump, ct).ConfigureAwait(false),
            "verify/modify_cards" => await HandleModifyCardsAsync(request, pump, ct).ConfigureAwait(false),
            "verify/modify_relics_potions" => await HandleModifyRelicsPotionsAsync(request, pump, ct).ConfigureAwait(false),
            "verify/modify_powers" => await HandleModifyPowersAsync(request, pump, ct).ConfigureAwait(false),
            "verify/jump" => await HandleJumpAsync(request, pump, ct).ConfigureAwait(false),
            "verify/combat_control" => await HandleCombatControlAsync(request, pump, ct).ConfigureAwait(false),
            "verify/set_speed" => await HandleSetSpeedAsync(request, pump, ct).ConfigureAwait(false),
            "verify/unlock_progress" => await HandleUnlockProgressAsync(request, pump, ct).ConfigureAwait(false),
            "verify/inspect_rng" => RpcResponse.Ok(
                request.Id,
                await pump.InvokeAsync(VerifyStateInspector.InspectRng, ct).ConfigureAwait(false)),
            "verify/save_snapshot" => await HandleSaveSnapshotAsync(request, pump, ct).ConfigureAwait(false),
            "verify/load_snapshot" => await HandleLoadSnapshotAsync(request, pump, ct).ConfigureAwait(false),
            "verify/inspect_state_full" => RpcResponse.Ok(
                request.Id,
                await pump.InvokeAsync(VerifyStateInspector.InspectStateFull, ct).ConfigureAwait(false)),
            "verify/inspect_scene_tree" => await HandleInspectSceneTreeAsync(request, pump, ct).ConfigureAwait(false),
            "verify/read_node_property" => await HandleReadNodePropertyAsync(request, pump, ct).ConfigureAwait(false),
            "verify/ui_interact" => await HandleUiInteractAsync(request, pump, ct).ConfigureAwait(false),
            "verify/inspect_mods" => RpcResponse.Ok(
                request.Id,
                await pump.InvokeAsync(VerifyDiagnosticsService.InspectMods, ct).ConfigureAwait(false)),
            "verify/inspect_harmony_patches" => await HandleInspectHarmonyPatchesAsync(request, pump, ct).ConfigureAwait(false),
            "verify/hot_reload" => await HandleHotReloadAsync(request, pump, ct).ConfigureAwait(false),
            "verify/event_trace" => await HandleEventTraceAsync(request, pump, ct).ConfigureAwait(false),
            "verify/assert_invariants" => await HandleAssertInvariantsAsync(request, pump, ct).ConfigureAwait(false),
            "verify/read_bridge_errors" => await HandleReadBridgeErrorsAsync(request).ConfigureAwait(false),
            _ => null,
        };
    }

    private static async Task<RpcResponse> HandleConsoleExecAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        ConsoleExecParams p = DeserializeRequired<ConsoleExecParams>(req.Params);
        ConsoleExecResult res = await DevConsoleBridge.ExecAsync(pump, p.Command, p.AwaitTask, p.TimeoutMs, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleConsoleCompleteAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        ConsoleCompleteParams p = DeserializeOptional<ConsoleCompleteParams>(req.Params);
        ConsoleCompleteResult res = await pump.InvokeAsync(() => DevConsoleBridge.Complete(p.PartialInput), ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleSetupScenarioAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        SetupScenarioParams p = DeserializeRequired<SetupScenarioParams>(req.Params);
        object res = await VerifyCheatActions.SetupScenarioAsync(
            pump,
            new SetupScenarioRequest(
                p.Character,
                p.Mode,
                p.Ascension,
                p.Seed,
                p.Modifiers,
                p.FastMode,
                p.UnlockAll,
                p.Relics,
                p.DeckAdd,
                p.Potions,
                p.Gold,
                p.Hp,
                p.EncounterOrEvent,
                p.WaitForIdle,
                p.TimeoutMs,
                p.IncludeState),
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleModifyPlayerAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        ModifyPlayerParams p = DeserializeRequired<ModifyPlayerParams>(req.Params);
        ActionOutcome res = await VerifyCheatActions.ModifyPlayerAsync(
            pump,
            new ModifyPlayerRequest(
                p.GoldDelta,
                p.SetGold,
                p.Hp,
                p.MaxHp,
                p.Heal,
                p.Damage,
                p.Block,
                p.Energy,
                p.Stars,
                p.GodMode,
                p.WaitForIdle,
                p.TimeoutMs,
                p.IncludeState),
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleModifyCardsAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        ModifyCardsParams p = DeserializeRequired<ModifyCardsParams>(req.Params);
        ActionOutcome res = await VerifyCheatActions.ModifyCardsAsync(
            pump,
            new ModifyCardsRequest(
                p.Action,
                p.CardId,
                p.Pile,
                p.CardIndex,
                p.Upgraded,
                p.TargetCardId,
                p.Enchantment,
                p.EnchantmentAmount,
                p.Affliction,
                p.AfflictionAmount,
                p.Count,
                p.WaitForIdle,
                p.TimeoutMs,
                p.IncludeState),
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleModifyRelicsPotionsAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        ModifyRelicsPotionsParams p = DeserializeRequired<ModifyRelicsPotionsParams>(req.Params);
        ActionOutcome res = await VerifyCheatActions.ModifyRelicsPotionsAsync(
            pump,
            p.Action,
            p.ModelId,
            p.Slot,
            p.WaitForIdle,
            p.TimeoutMs,
            p.IncludeState,
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleModifyPowersAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        ModifyPowersParams p = DeserializeRequired<ModifyPowersParams>(req.Params);
        ActionOutcome res = await VerifyCheatActions.ModifyPowersAsync(
            pump,
            p.TargetCreatureId,
            p.PowerId,
            p.Amount,
            p.Action,
            p.WaitForIdle,
            p.TimeoutMs,
            p.IncludeState,
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleJumpAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        JumpParams p = DeserializeRequired<JumpParams>(req.Params);
        ActionOutcome res = await VerifyCheatActions.JumpAsync(
            pump,
            p.TargetType,
            p.TargetId,
            p.X,
            p.Y,
            p.AncientChoice,
            p.RngSeed,
            p.WaitForIdle,
            p.TimeoutMs,
            p.IncludeState,
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleCombatControlAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        CombatControlParams p = DeserializeRequired<CombatControlParams>(req.Params);
        ActionOutcome res = await VerifyCheatActions.CombatControlAsync(
            pump,
            p.Action,
            p.CreatureId,
            p.WaitForIdle,
            p.TimeoutMs,
            p.IncludeState,
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleSetSpeedAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        SetSpeedParams p = DeserializeRequired<SetSpeedParams>(req.Params);
        object res = await pump.InvokeAsync(() => VerifyCheatActions.SetSpeed(p.FastMode), ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleUnlockProgressAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        UnlockProgressParams p = DeserializeOptional<UnlockProgressParams>(req.Params);
        object res = await pump.InvokeAsync(() => VerifyCheatActions.UnlockProgress(p.Scope), ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleSaveSnapshotAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        SnapshotNameParams p = DeserializeRequired<SnapshotNameParams>(req.Params);
        SnapshotSummary res = await pump.InvokeAsync(() => VerifySnapshotService.SaveSnapshot(p.Name), ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleLoadSnapshotAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        SnapshotNameParams p = DeserializeRequired<SnapshotNameParams>(req.Params);
        object res = await VerifySnapshotService.LoadSnapshotAsync(pump, p.Name, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleInspectSceneTreeAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        InspectSceneTreeParams p = DeserializeOptional<InspectSceneTreeParams>(req.Params);
        object res = await pump.InvokeAsync(
            () => VerifySceneAndUiService.InspectSceneTree(p.RootPath, p.TypeFilter, p.NameFilter, p.MaxDepth, p.IncludeRects, p.IncludeText, p.MaxNodes, p.Detail),
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleReadNodePropertyAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        ReadNodePropertyParams p = DeserializeRequired<ReadNodePropertyParams>(req.Params);
        object res = await pump.InvokeAsync(() => VerifySceneAndUiService.ReadNodeProperty(p.NodePath, p.MemberNames), ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleUiInteractAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        UiInteractParams p = DeserializeRequired<UiInteractParams>(req.Params);
        UiPositionDto? pos = p.Position != null ? new UiPositionDto(p.Position.X, p.Position.Y) : null;
        ActionOutcome res = await VerifySceneAndUiService.UiInteractAsync(
            pump,
            new UiInteractRequest(
                p.Action,
                p.NodePath,
                pos,
                p.Text,
                p.Submit,
                p.Key,
                p.Modifiers,
                p.DeltaY,
                p.FilePaths,
                p.WaitForIdle,
                p.TimeoutMs,
                p.IncludeState),
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleInspectHarmonyPatchesAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        InspectHarmonyPatchesParams p = DeserializeOptional<InspectHarmonyPatchesParams>(req.Params);
        object res = await pump.InvokeAsync(() => VerifyDiagnosticsService.InspectHarmonyPatches(p.TypeFilter, p.OwnerFilter), ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleHotReloadAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        HotReloadParams p = DeserializeOptional<HotReloadParams>(req.Params);
        object res = await VerifyDiagnosticsService.HotReloadAsync(pump, p.ModId, p.WaitForGeneration, p.TimeoutMs, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleEventTraceAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        EventTraceParams p = DeserializeOptional<EventTraceParams>(req.Params);
        object res = await pump.InvokeAsync(() => VerifyDiagnosticsService.EventTrace(p.Action, p.Filters), ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleAssertInvariantsAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        AssertInvariantsParams p = DeserializeOptional<AssertInvariantsParams>(req.Params);
        object res = await pump.InvokeAsync(() => VerifyDiagnosticsService.AssertInvariants(p.CheckScreenInvariants, p.SinceBridgeErrorSeq), ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static Task<RpcResponse> HandleReadBridgeErrorsAsync(RpcRequest req)
    {
        ReadBridgeErrorsParams p = DeserializeOptional<ReadBridgeErrorsParams>(req.Params);
        VerifyErrorReadResult res = VerifyErrorBuffer.Read(p.SinceSeq, p.MinLevel, p.MaxEntries);
        return Task.FromResult(RpcResponse.Ok(req.Id, new
        {
            latest_seq = res.LatestSeq,
            entries = res.Entries,
        }));
    }

    private static T DeserializeOptional<T>(JsonElement? elem) where T : new()
    {
        if (elem is null || elem.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return new T();
        }
        try
        {
            return elem.Value.Deserialize<T>(ProtocolJson.Options) ?? new T();
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"Invalid JSON parameters: {ex.Message}", ex);
        }
    }

    private static T DeserializeRequired<T>(JsonElement? elem)
    {
        if (elem is null || elem.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            throw new ArgumentException("Missing params object.");
        }
        try
        {
            T? parsed = elem.Value.Deserialize<T>(ProtocolJson.Options);
            if (parsed is null)
            {
                throw new ArgumentException("Params object deserialized to null.");
            }
            return parsed;
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"Invalid JSON parameters: {ex.Message}", ex);
        }
    }
}
