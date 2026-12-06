using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;
using Sts2McpBridge.Config;
using Sts2McpBridge.Runtime;
using Sts2McpBridge.State;

namespace Sts2McpBridge.Actions;

public static class CombatActions
{
    private static readonly FieldInfo? ChooseCardTicksField =
        typeof(NChooseACardSelectionScreen).GetField("_openedTicks", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? ChooseCardHoldersRowField =
        typeof(NChooseACardSelectionScreen).GetField("_cardRow", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? ChooseCardSkipBtnField =
        typeof(NChooseACardSelectionScreen).GetField("_skipButton", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? HandSelectConfirmField =
        typeof(NPlayerHand).GetField("_selectModeConfirmButton", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? CombatPileGridField =
        typeof(NCombatPileCardSelectScreen).GetField("_grid", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);

    private static readonly FieldInfo? CombatPileConfirmField =
        typeof(NCombatPileCardSelectScreen).GetField("_confirmButton", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);

    private static readonly FieldInfo? SimpleSelectGridField =
        typeof(NSimpleCardSelectScreen).GetField("_grid", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);

    private static readonly FieldInfo? SimpleSelectConfirmField =
        typeof(NSimpleCardSelectScreen).GetField("_confirmButton", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);

    public static Task<ActionOutcome> PlayCardAsync(
        MainThreadPump pump,
        BridgeMode mode,
        int? cardInstanceId,
        int? handIndex,
        uint? targetCombatId,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "play_card", waitForIdle, timeoutMs, includeState, () =>
        {
            PhaseClassification phase = PhaseClassifier.ClassifyLive();
            if (phase.Phase != BridgePhase.CombatPlayerTurn)
            {
                throw new InvalidActionException($"Cannot play cards during phase '{phase.Phase}/{phase.Subphase}'.");
            }

            CombatState combatState = CombatManager.Instance.DebugOnlyGetState()
                ?? throw new InvalidActionException("CombatState is unavailable.");
            Player me = LocalContext.GetMe(combatState)
                ?? throw new InvalidActionException("Local player not found in combat.");
            IReadOnlyList<CardModel> hand = me.PlayerCombatState?.Hand.Cards
                ?? throw new InvalidActionException("Player hand is unavailable.");

            CardModel? card = ResolveCardFromList(hand, cardInstanceId, handIndex);
            if (card == null)
            {
                throw new InvalidActionException("Target card was not found in hand.");
            }

            Creature? target = targetCombatId.HasValue ? combatState.GetCreature(targetCombatId.Value) : null;
            if (targetCombatId.HasValue && target == null)
            {
                throw new InvalidActionException($"Creature with combat_id {targetCombatId.Value} was not found.");
            }

            if (!card.IsValidTarget(target))
            {
                throw new InvalidActionException($"Invalid target for card '{card.Id.Entry}' (TargetType={card.TargetType}).");
            }
            if (!card.CanPlay(out UnplayableReason reason, out _))
            {
                throw new InvalidActionException($"Card '{card.Id.Entry}' is unplayable ({reason}).");
            }

            if (!card.TryManualPlay(target))
            {
                throw new InvalidActionException($"Failed to enqueue PlayCardAction for '{card.Id.Entry}'.");
            }

            return $"Enqueued PlayCardAction for {card.Id.Entry}.";
        }, ct);
    }

    public static Task<ActionOutcome> UsePotionAsync(
        MainThreadPump pump,
        BridgeMode mode,
        int slotIndex,
        uint? targetCombatId,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "use_potion", waitForIdle, timeoutMs, includeState, () =>
        {
            RunState runState = RunManager.Instance.DebugOnlyGetState()
                ?? throw new InvalidActionException("No active run.");
            Player me = LocalContext.GetMe(runState)
                ?? throw new InvalidActionException("Local player unavailable.");

            if (!me.CanUseOrRemovePotions || RunManager.Instance.IsPotionUseLocked)
            {
                throw new InvalidActionException("Potion usage is currently locked.");
            }
            if (slotIndex < 0 || slotIndex >= me.PotionSlots.Count)
            {
                throw new ArgumentException($"slot_index {slotIndex} out of range (0..{me.PotionSlots.Count - 1}).");
            }

            PotionModel potion = me.PotionSlots[slotIndex]
                ?? throw new InvalidActionException($"Potion slot {slotIndex} is empty.");

            bool inCombat = CombatManager.Instance.IsInProgress;
            if (potion.Usage == PotionUsage.CombatOnly && !inCombat)
            {
                throw new InvalidActionException($"Potion '{potion.Id.Entry}' can only be used in combat.");
            }

            CombatState? combatState = CombatManager.Instance.DebugOnlyGetState();
            Creature? target = null;
            if (targetCombatId.HasValue)
            {
                target = combatState?.GetCreature(targetCombatId.Value);
                if (target == null && me.Creature.CombatId == targetCombatId.Value)
                {
                    target = me.Creature;
                }
                if (target == null)
                {
                    throw new InvalidActionException($"Target creature {targetCombatId.Value} not found.");
                }
            }
            else if (potion.TargetType == TargetType.Self)
            {
                target = me.Creature;
            }

            if (!potion.IsValidTarget(target))
            {
                throw new InvalidActionException($"Invalid target for potion '{potion.Id.Entry}' (TargetType={potion.TargetType}).");
            }

            potion.EnqueueManualUse(target);
            return $"Enqueued UsePotionAction for {potion.Id.Entry} at slot {slotIndex}.";
        }, ct);
    }

    public static Task<ActionOutcome> DiscardPotionAsync(
        MainThreadPump pump,
        BridgeMode mode,
        int slotIndex,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "discard_potion", waitForIdle, timeoutMs, includeState, () =>
        {
            RunState runState = RunManager.Instance.DebugOnlyGetState()
                ?? throw new InvalidActionException("No active run.");
            Player me = LocalContext.GetMe(runState)
                ?? throw new InvalidActionException("Local player unavailable.");

            if (!me.CanUseOrRemovePotions)
            {
                throw new InvalidActionException("Removing potions is currently disallowed.");
            }
            if (slotIndex < 0 || slotIndex >= me.PotionSlots.Count || me.PotionSlots[slotIndex] == null)
            {
                throw new InvalidActionException($"No potion in slot {slotIndex} to discard.");
            }

            PotionModel potion = me.PotionSlots[slotIndex]!;
            RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(
                new DiscardPotionGameAction(me, (uint)slotIndex, CombatManager.Instance.IsInProgress));
            return $"Enqueued DiscardPotionGameAction for {potion.Id.Entry} at slot {slotIndex}.";
        }, ct);
    }

    public static Task<ActionOutcome> EndTurnAsync(
        MainThreadPump pump,
        BridgeMode mode,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "end_turn", waitForIdle, timeoutMs, includeState, () =>
        {
            PhaseClassification phase = PhaseClassifier.ClassifyLive();
            if (phase.Phase != BridgePhase.CombatPlayerTurn)
            {
                throw new InvalidActionException($"Cannot end turn during phase '{phase.Phase}/{phase.Subphase}'.");
            }

            CombatState combatState = CombatManager.Instance.DebugOnlyGetState()
                ?? throw new InvalidActionException("CombatState is unavailable.");
            Player me = LocalContext.GetMe(combatState)
                ?? throw new InvalidActionException("Local player not found in combat.");

            PlayerCmd.EndTurn(me, canBackOut: false);
            return "Ended player turn.";
        }, ct);
    }

    public static Task<ActionOutcome> ChooseCombatOptionAsync(
        MainThreadPump pump,
        BridgeMode mode,
        int? optionIndex,
        string? cardId,
        bool skip,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteAsync(pump, mode, "choose_combat_option", waitForIdle, timeoutMs, includeState, async () =>
        {
            if (NOverlayStack.Instance?.Peek() is not NChooseACardSelectionScreen screen)
            {
                throw new InvalidActionException("NChooseACardSelectionScreen is not currently active.");
            }

            if (skip)
            {
                NChoiceSelectionSkipButton? skipBtn = ChooseCardSkipBtnField?.GetValue(screen) as NChoiceSelectionSkipButton;
                if (skipBtn == null || !skipBtn.IsEnabled)
                {
                    throw new InvalidActionException("Skip is not allowed for this choice screen.");
                }
                skipBtn.ForceClick();
                return "Skipped card option choice.";
            }

            // Respect STS2's 350ms anti-accidental-click guard cleanly.
            await WaitForChooseCardGuardAsync(pump, screen, ct).ConfigureAwait(false);

            return await pump.InvokeAsync(() =>
            {
                if (NOverlayStack.Instance?.Peek() != screen)
                {
                    throw new InvalidActionException("Choice screen closed before selection.");
                }

                Control? cardRow = ChooseCardHoldersRowField?.GetValue(screen) as Control;
                List<NGridCardHolder> holders = cardRow?.GetChildren().OfType<NGridCardHolder>().ToList() ?? new List<NGridCardHolder>();
                if (holders.Count == 0)
                {
                    throw new InvalidActionException("No card holders found on NChooseACardSelectionScreen.");
                }

                NGridCardHolder? chosen = null;
                if (optionIndex.HasValue)
                {
                    if (optionIndex.Value < 0 || optionIndex.Value >= holders.Count)
                    {
                        throw new ArgumentException($"option_index {optionIndex.Value} out of range (0..{holders.Count - 1}).");
                    }
                    chosen = holders[optionIndex.Value];
                }
                else if (!string.IsNullOrWhiteSpace(cardId))
                {
                    chosen = holders.FirstOrDefault(h =>
                        string.Equals(h.CardModel.Id.ToString(), cardId.Trim(), StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(h.CardModel.Id.Entry, cardId.Trim(), StringComparison.OrdinalIgnoreCase));
                }

                if (chosen == null)
                {
                    throw new InvalidActionException("Matching card option was not found on choice screen.");
                }

                chosen.EmitSignal(NCardHolder.SignalName.Pressed, chosen);
                return $"Selected option card {chosen.CardModel.Id.Entry}.";
            }, ct).ConfigureAwait(false);
        }, ct);
    }

    public static Task<ActionOutcome> SelectHandCardsAsync(
        MainThreadPump pump,
        BridgeMode mode,
        IReadOnlyList<int>? cardIndices,
        IReadOnlyList<int>? cardInstanceIds,
        bool confirm,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "select_hand_cards", waitForIdle, timeoutMs, includeState, () =>
        {
            NPlayerHand hand = NCombatRoom.Instance?.Ui?.Hand
                ?? throw new InvalidActionException("NPlayerHand is unavailable.");
            if (!hand.IsInCardSelection)
            {
                throw new InvalidActionException($"Hand is not in selection mode (CurrentMode={hand.CurrentMode}).");
            }

            List<NHandCardHolder> activeHolders = hand.ActiveHolders.ToList();
            List<CardModel> cards = activeHolders
                .Where(static h => h.CardNode?.Model != null)
                .Select(static h => h.CardNode!.Model!)
                .ToList();

            IEnumerable<CardModel> targets = ResolveMultiCardTargets(cards, cardIndices, cardInstanceIds);
            foreach (CardModel card in targets)
            {
                NCardHolder? holder = hand.GetCardHolder(card);
                holder?.EmitSignal(NCardHolder.SignalName.Pressed, holder);
            }

            if (confirm && hand.IsInCardSelection)
            {
                NConfirmButton? confirmBtn = HandSelectConfirmField?.GetValue(hand) as NConfirmButton;
                if (confirmBtn != null && confirmBtn.IsEnabled)
                {
                    confirmBtn.ForceClick();
                }
            }

            return "Processed hand card selection.";
        }, ct);
    }

    public static Task<ActionOutcome> SelectCombatPileCardsAsync(
        MainThreadPump pump,
        BridgeMode mode,
        IReadOnlyList<int>? cardIndices,
        IReadOnlyList<int>? cardInstanceIds,
        bool confirm,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "select_combat_pile_cards", waitForIdle, timeoutMs, includeState, () =>
        {
            if (NOverlayStack.Instance?.Peek() is not NCombatPileCardSelectScreen screen)
            {
                throw new InvalidActionException("NCombatPileCardSelectScreen is not currently active.");
            }

            NCardGrid grid = CombatPileGridField?.GetValue(screen) as NCardGrid
                ?? throw new InvalidActionException("Card grid unavailable on combat pile select screen.");

            SelectCardsInGrid(grid, cardIndices, cardInstanceIds);

            if (confirm && NOverlayStack.Instance?.Peek() == screen)
            {
                NConfirmButton? confirmBtn = CombatPileConfirmField?.GetValue(screen) as NConfirmButton;
                if (confirmBtn != null && confirmBtn.IsEnabled)
                {
                    confirmBtn.ForceClick();
                }
            }

            return "Processed combat pile card selection.";
        }, ct);
    }

    public static Task<ActionOutcome> SelectCombatGridCardsAsync(
        MainThreadPump pump,
        BridgeMode mode,
        IReadOnlyList<int>? cardIndices,
        IReadOnlyList<int>? cardInstanceIds,
        bool confirm,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "select_combat_grid_cards", waitForIdle, timeoutMs, includeState, () =>
        {
            if (NOverlayStack.Instance?.Peek() is not NSimpleCardSelectScreen screen)
            {
                throw new InvalidActionException("NSimpleCardSelectScreen is not currently active.");
            }

            NCardGrid grid = SimpleSelectGridField?.GetValue(screen) as NCardGrid
                ?? throw new InvalidActionException("Card grid unavailable on simple card select screen.");

            SelectCardsInGrid(grid, cardIndices, cardInstanceIds);

            if (confirm && NOverlayStack.Instance?.Peek() == screen)
            {
                NConfirmButton? confirmBtn = SimpleSelectConfirmField?.GetValue(screen) as NConfirmButton;
                if (confirmBtn != null && confirmBtn.IsEnabled)
                {
                    confirmBtn.ForceClick();
                }
            }

            return "Processed combat grid card selection.";
        }, ct);
    }

    private static async Task WaitForChooseCardGuardAsync(MainThreadPump pump, NChooseACardSelectionScreen screen, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            bool ready = await pump.InvokeAsync(() =>
            {
                if (NOverlayStack.Instance?.Peek() != screen || !GodotObject.IsInstanceValid(screen))
                {
                    return true;
                }
                ulong openedTicks = ChooseCardTicksField?.GetValue(screen) is ulong t ? t : 0;
                return Time.GetTicksMsec() - openedTicks > 360;
            }, ct).ConfigureAwait(false);

            if (ready)
            {
                return;
            }
            await AsyncMainThread.AwaitFramesAsync(pump, 2, ct).ConfigureAwait(false);
        }
    }

    private static CardModel? ResolveCardFromList(IReadOnlyList<CardModel> cards, int? instanceId, int? index)
    {
        if (instanceId.HasValue)
        {
            return cards.FirstOrDefault(c => c.GetHashCode() == instanceId.Value);
        }
        if (index.HasValue && index.Value >= 0 && index.Value < cards.Count)
        {
            return cards[index.Value];
        }
        return null;
    }

    private static List<CardModel> ResolveMultiCardTargets(
        IReadOnlyList<CardModel> cards,
        IReadOnlyList<int>? indices,
        IReadOnlyList<int>? instanceIds)
    {
        List<CardModel> chosen = new List<CardModel>();
        if (instanceIds != null)
        {
            foreach (int id in instanceIds)
            {
                CardModel? match = cards.FirstOrDefault(c => c.GetHashCode() == id);
                if (match == null)
                {
                    throw new InvalidActionException($"Card instance_id {id} was not found.");
                }
                chosen.Add(match);
            }
        }
        if (indices != null)
        {
            foreach (int idx in indices)
            {
                if (idx < 0 || idx >= cards.Count)
                {
                    throw new ArgumentException($"Card index {idx} out of range (0..{cards.Count - 1}).");
                }
                if (!chosen.Contains(cards[idx]))
                {
                    chosen.Add(cards[idx]);
                }
            }
        }
        return chosen;
    }

    internal static void SelectCardsInGrid(
        NCardGrid grid,
        IReadOnlyList<int>? indices,
        IReadOnlyList<int>? instanceIds)
    {
        IReadOnlyList<CardModel> displayed = grid.CurrentlyDisplayedCards.ToArray();
        List<CardModel> targets = ResolveMultiCardTargets(displayed, indices, instanceIds);
        foreach (CardModel card in targets)
        {
            NGridCardHolder? holder = grid.CurrentlyDisplayedCardHolders.FirstOrDefault(h => h.CardModel == card);
            if (holder == null)
            {
                throw new InvalidActionException($"Card holder for '{card.Id.Entry}' not found.");
            }
            holder.EmitSignal(NCardHolder.SignalName.Pressed, holder);
        }
    }
}
