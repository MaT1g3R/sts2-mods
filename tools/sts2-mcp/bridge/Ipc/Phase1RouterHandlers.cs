using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Sts2McpBridge.Actions;
using Sts2McpBridge.Config;
using Sts2McpBridge.Knowledge;
using Sts2McpBridge.Runtime;
using Sts2McpBridge.State;

namespace Sts2McpBridge.Ipc;

internal static class Phase1RouterHandlers
{
    public static async Task<RpcResponse?> TryHandleAsync(
        string method,
        RpcRequest request,
        MainThreadPump pump,
        BridgeMode mode,
        CancellationToken ct)
    {
        return method switch
        {
            "state/get" => RpcResponse.Ok(
                request.Id,
                await pump.InvokeAsync(() => FairPlayProjector.ProjectGameState(mode), ct).ConfigureAwait(false)),

            "state/wait" => await HandleWaitForStateAsync(request, pump, mode, ct).ConfigureAwait(false),

            "state/deck" => RpcResponse.Ok(
                request.Id,
                await pump.InvokeAsync(FairPlayProjector.ProjectDeck, ct).ConfigureAwait(false)),

            "state/combat_piles" => RpcResponse.Ok(
                request.Id,
                await pump.InvokeAsync(() => FairPlayProjector.ProjectCombatPiles(DeserializeOptional<CombatPilesParams>(request.Params).Pile), ct).ConfigureAwait(false)),

            "state/map" => RpcResponse.Ok(
                request.Id,
                await pump.InvokeAsync(() => FairPlayProjector.ProjectMap(), ct).ConfigureAwait(false)),

            "state/relics_potions" => RpcResponse.Ok(
                request.Id,
                await pump.InvokeAsync(FairPlayProjector.ProjectRelicsAndPotions, ct).ConfigureAwait(false)),

            "state/hover_tips" => await HandleHoverTipsAsync(request, pump, ct).ConfigureAwait(false),

            "state/screenshot" => await HandleScreenshotAsync(request, pump, mode, ct).ConfigureAwait(false),

            "knowledge/catalogue" => await HandleCatalogueAsync(request, pump, ct).ConfigureAwait(false),

            "knowledge/acts" => await HandleActsAsync(request, pump, ct).ConfigureAwait(false),

            "knowledge/monster_moveset" => await HandleMonsterMovesetAsync(request, pump, ct).ConfigureAwait(false),

            "knowledge/formulas" => RpcResponse.Ok(request.Id, FormulaAndPreviewService.GetFormulas()),

            "knowledge/preview_combat" => await HandlePreviewCombatAsync(request, pump, ct).ConfigureAwait(false),

            "action/respond_modal" => await HandleRespondModalAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/start_run" => await HandleStartRunAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/continue_run" => await HandleContinueRunAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/abandon_run" => await HandleAbandonRunAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/navigate_menu" => await HandleNavigateMenuAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/close_capstone" => await HandleCloseCapstoneAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/play_card" => await HandlePlayCardAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/use_potion" => await HandleUsePotionAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/discard_potion" => await HandleDiscardPotionAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/end_turn" => await HandleEndTurnAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/choose_combat_option" => await HandleChooseCombatOptionAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/select_hand_cards" => await HandleSelectHandCardsAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/select_combat_pile_cards" => await HandleSelectCombatPileCardsAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/select_combat_grid_cards" => await HandleSelectCombatGridCardsAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/choose_map_node" => await HandleChooseMapNodeAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/choose_event_option" => await HandleChooseEventOptionAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/crystal_sphere" => await HandleCrystalSphereAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/shop" => await HandleShopAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/rest_site" => await HandleRestSiteAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/treasure" => await HandleTreasureAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/claim_reward" => await HandleClaimRewardAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/proceed_rewards" => await HandleProceedRewardsAsync(request, pump, mode, ct).ConfigureAwait(false),

            "action/select_overlay_choice" => await HandleSelectOverlayChoiceAsync(request, pump, mode, ct).ConfigureAwait(false),

            _ => null,
        };
    }

    private static async Task<RpcResponse> HandleWaitForStateAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        WaitForStateParams p = DeserializeOptional<WaitForStateParams>(req.Params);
        List<BridgePhase>? phases = null;
        if (p.Phases is { Count: > 0 })
        {
            phases = new List<BridgePhase>(p.Phases.Count);
            foreach (string raw in p.Phases)
            {
                if (!Enum.TryParse(raw, ignoreCase: true, out BridgePhase parsed))
                {
                    throw new ArgumentException($"Unknown phase '{raw}'.");
                }
                phases.Add(parsed);
            }
        }

        QuiescenceResult qr = await QuiescenceWaiter.WaitForTargetPhaseAsync(pump, phases, p.Until, p.TimeoutMs, ct).ConfigureAwait(false);
        FairPlayGameState state = await pump.InvokeAsync(() => FairPlayProjector.ProjectGameState(mode), ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, new
        {
            settled = qr.Settled,
            quiescence_reason = qr.Reason,
            phase = qr.Phase.Phase.ToString(),
            subphase = qr.Phase.Subphase,
            state,
        });
    }

    private static async Task<RpcResponse> HandleHoverTipsAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        HoverTipsParams p = DeserializeOptional<HoverTipsParams>(req.Params);
        HoverTipsResponse result = await pump.InvokeAsync(
            () => FairPlayProjector.ProjectHoverTips(p.CardIds, p.RelicIds, p.PotionIds, p.PowerIds, p.Keywords),
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, result);
    }

    private static async Task<RpcResponse> HandleScreenshotAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        ScreenshotParams p = DeserializeOptional<ScreenshotParams>(req.Params);
        ScreenshotResult result = await ViewportCapture.CaptureAsync(mode, pump, p.NodePath, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, new
        {
            width = result.Width,
            height = result.Height,
            mime_type = result.MimeType,
            data_base64 = result.DataBase64,
        });
    }

    private static async Task<RpcResponse> HandleCatalogueAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        CatalogueRequestParams p = DeserializeRequired<CatalogueRequestParams>(req.Params);
        CatalogueResult res = await pump.InvokeAsync(
            () => CatalogueService.Lookup(new CatalogueQueryParams(p.Category, p.Id, p.Query, p.IncludeUpgraded, p.Limit, p.Detail)),
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleActsAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        ActsRequestParams p = DeserializeOptional<ActsRequestParams>(req.Params);
        ActsAndEncountersResult res = await pump.InvokeAsync(
            () => ActsAndMonstersService.LookupActsAndEncounters(p.ActId, p.EncounterId),
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleMonsterMovesetAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        MonsterMovesetRequestParams p = DeserializeRequired<MonsterMovesetRequestParams>(req.Params);
        MonsterMovesetResult res = await pump.InvokeAsync(
            () => ActsAndMonstersService.LookupMonsterMoveset(p.MonsterId),
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandlePreviewCombatAsync(RpcRequest req, MainThreadPump pump, CancellationToken ct)
    {
        PreviewCombatRequestParams p = DeserializeOptional<PreviewCombatRequestParams>(req.Params);
        CombatCalculationPreviewResult res = await pump.InvokeAsync(
            () => FormulaAndPreviewService.PreviewCombatCalculation(new PreviewCalculationParams(
                p.CardInstanceId,
                p.CardId,
                p.Upgraded,
                p.TargetCombatId,
                p.DealerCombatId,
                p.BaseDamage,
                p.BaseBlock,
                p.BaseHpLoss,
                p.ValueProp)),
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleRespondModalAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        RespondModalParams p = DeserializeOptional<RespondModalParams>(req.Params);
        ActionOutcome res = await MenuModalActions.RespondModalAsync(pump, mode, p.Action, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleStartRunAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        StartRunRequestParams p = DeserializeOptional<StartRunRequestParams>(req.Params);
        ActionOutcome res = await MenuModalActions.StartRunAsync(
            pump,
            mode,
            new StartRunParams(p.Mode, p.Character, p.RotatingCharacter, p.Ascension, p.Seed, p.Modifiers, p.CustomBaseMode, p.WaitForIdle, p.TimeoutMs, p.IncludeState),
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleContinueRunAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        ActionWaitParams p = DeserializeOptional<ActionWaitParams>(req.Params);
        ActionOutcome res = await MenuModalActions.ContinueRunAsync(pump, mode, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleAbandonRunAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        ActionWaitParams p = DeserializeOptional<ActionWaitParams>(req.Params);
        ActionOutcome res = await MenuModalActions.AbandonRunAsync(pump, mode, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleNavigateMenuAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        NavigateMenuParams p = DeserializeRequired<NavigateMenuParams>(req.Params);
        ActionOutcome res = await MenuModalActions.NavigateMenuAsync(pump, mode, p.Target, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleCloseCapstoneAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        ActionWaitParams p = DeserializeOptional<ActionWaitParams>(req.Params);
        ActionOutcome res = await MenuModalActions.CloseCapstoneAsync(pump, mode, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandlePlayCardAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        PlayCardParams p = DeserializeRequired<PlayCardParams>(req.Params);
        ActionOutcome res = await CombatActions.PlayCardAsync(pump, mode, p.CardInstanceId, p.HandIndex, p.TargetCombatId, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleUsePotionAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        UsePotionParams p = DeserializeRequired<UsePotionParams>(req.Params);
        ActionOutcome res = await CombatActions.UsePotionAsync(pump, mode, p.SlotIndex, p.TargetCombatId, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleDiscardPotionAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        DiscardPotionParams p = DeserializeRequired<DiscardPotionParams>(req.Params);
        ActionOutcome res = await CombatActions.DiscardPotionAsync(pump, mode, p.SlotIndex, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleEndTurnAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        ActionWaitParams p = DeserializeOptional<ActionWaitParams>(req.Params);
        ActionOutcome res = await CombatActions.EndTurnAsync(pump, mode, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleChooseCombatOptionAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        ChooseCombatOptionParams p = DeserializeOptional<ChooseCombatOptionParams>(req.Params);
        ActionOutcome res = await CombatActions.ChooseCombatOptionAsync(pump, mode, p.OptionIndex, p.CardId, p.Skip, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleSelectHandCardsAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        MultiCardSelectParams p = DeserializeOptional<MultiCardSelectParams>(req.Params);
        ActionOutcome res = await CombatActions.SelectHandCardsAsync(pump, mode, p.CardIndices, p.CardInstanceIds, p.Confirm, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleSelectCombatPileCardsAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        MultiCardSelectParams p = DeserializeOptional<MultiCardSelectParams>(req.Params);
        ActionOutcome res = await CombatActions.SelectCombatPileCardsAsync(pump, mode, p.CardIndices, p.CardInstanceIds, p.Confirm, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleSelectCombatGridCardsAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        MultiCardSelectParams p = DeserializeOptional<MultiCardSelectParams>(req.Params);
        ActionOutcome res = await CombatActions.SelectCombatGridCardsAsync(pump, mode, p.CardIndices, p.CardInstanceIds, p.Confirm, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleChooseMapNodeAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        ChooseMapNodeParams p = DeserializeRequired<ChooseMapNodeParams>(req.Params);
        ActionOutcome res = await RoomOverlayActions.ChooseMapNodeAsync(pump, mode, p.Row, p.Col, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleChooseEventOptionAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        ChooseEventOptionParams p = DeserializeOptional<ChooseEventOptionParams>(req.Params);
        ActionOutcome res = await RoomOverlayActions.ChooseEventOptionAsync(pump, mode, p.Action, p.OptionIndex, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleCrystalSphereAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        CrystalSphereActionParams p = DeserializeRequired<CrystalSphereActionParams>(req.Params);
        ActionOutcome res = await RoomOverlayActions.CrystalSphereActionAsync(pump, mode, p.Action, p.Tool, p.X, p.Y, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleShopAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        ShopActionParams p = DeserializeRequired<ShopActionParams>(req.Params);
        ActionOutcome res = await RoomOverlayActions.ShopActionAsync(pump, mode, p.Action, p.SlotIndex, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleRestSiteAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        RestSiteActionParams p = DeserializeRequired<RestSiteActionParams>(req.Params);
        ActionOutcome res = await RoomOverlayActions.RestSiteActionAsync(pump, mode, p.Action, p.OptionId, p.OptionIndex, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleTreasureAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        TreasureActionParams p = DeserializeRequired<TreasureActionParams>(req.Params);
        ActionOutcome res = await RoomOverlayActions.TreasureActionAsync(pump, mode, p.Action, p.RelicIndex, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleClaimRewardAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        ClaimRewardParams p = DeserializeOptional<ClaimRewardParams>(req.Params);
        ActionOutcome res = await RoomOverlayActions.ClaimRewardAsync(pump, mode, p.RewardIndex, p.LinkedOptionIndex, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleProceedRewardsAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        ActionWaitParams p = DeserializeOptional<ActionWaitParams>(req.Params);
        ActionOutcome res = await RoomOverlayActions.ProceedRewardsAsync(pump, mode, p.WaitForIdle, p.TimeoutMs, p.IncludeState, ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
    }

    private static async Task<RpcResponse> HandleSelectOverlayChoiceAsync(RpcRequest req, MainThreadPump pump, BridgeMode mode, CancellationToken ct)
    {
        SelectOverlayChoiceParams p = DeserializeOptional<SelectOverlayChoiceParams>(req.Params);
        ActionOutcome res = await RoomOverlayActions.SelectOverlayChoiceAsync(
            pump,
            mode,
            new OverlayChoiceParams(p.Action, p.Index, p.Indices, p.CardInstanceIds, p.BundleIndex, p.RelicIndex, p.AlternativeIndex, p.WaitForIdle, p.TimeoutMs, p.IncludeState),
            ct).ConfigureAwait(false);
        return RpcResponse.Ok(req.Id, res);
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
