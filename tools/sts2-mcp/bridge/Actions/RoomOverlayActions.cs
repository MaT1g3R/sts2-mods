using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Events.Custom;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Runs;
using Sts2McpBridge.Config;
using Sts2McpBridge.Runtime;

namespace Sts2McpBridge.Actions;

public sealed record OverlayChoiceParams(
    string Action = "select",
    int? Index = null,
    IReadOnlyList<int>? Indices = null,
    IReadOnlyList<int>? CardInstanceIds = null,
    int? BundleIndex = null,
    int? RelicIndex = null,
    int? AlternativeIndex = null,
    bool WaitForIdle = true,
    int TimeoutMs = 15000,
    bool IncludeState = true);

public static class RoomOverlayActions
{
    private static readonly FieldInfo? DialogueHitboxField =
        typeof(NAncientEventLayout).GetField("_dialogueHitbox", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? MapPointDictField =
        typeof(NMapScreen).GetField("_mapPointDictionary", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? RewardsButtonsField =
        typeof(NRewardsScreen).GetField("_rewardButtons", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? RewardsProceedField =
        typeof(NRewardsScreen).GetField("_proceedButton", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? CardHolderClickableField =
        typeof(NCardHolder).GetField("_isClickable", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly MethodInfo? ByrdSkipMethod =
        typeof(NByrdEvolutionVfx).GetMethod("SkipToFinale", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? FakeMerchantProceedField =
        typeof(NFakeMerchant).GetField("_proceedButton", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? TreasureChestButtonField =
        typeof(NTreasureRoom).GetField("_chestButton", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly MethodInfo? ByrdCompleteMethod =
        typeof(NByrdEvolutionVfx).GetMethod("CompleteAnimation", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? SimpleSelectGridField =
        typeof(NSimpleCardSelectScreen).GetField("_grid", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);

    private static readonly FieldInfo? SimpleSelectConfirmField =
        typeof(NSimpleCardSelectScreen).GetField("_confirmButton", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);

    public static Task<ActionOutcome> ChooseMapNodeAsync(
        MainThreadPump pump,
        BridgeMode mode,
        int row,
        int col,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "choose_map_node", waitForIdle, timeoutMs, includeState, () =>
        {
            NMapScreen mapScreen = NMapScreen.Instance ?? throw new InvalidActionException("NMapScreen is unavailable.");
            if (!mapScreen.IsOpen)
            {
                mapScreen.Open();
            }

            Dictionary<MapCoord, NMapPoint>? dict = MapPointDictField?.GetValue(mapScreen) as Dictionary<MapCoord, NMapPoint>;
            if (dict == null || !dict.TryGetValue(new MapCoord(col, row), out NMapPoint? point))
            {
                // Also match using (row, col) ordering safely against Point.coord properties.
                point = dict?.Values.FirstOrDefault(p => p.Point.coord.row == row && p.Point.coord.col == col);
            }

            if (point == null)
            {
                throw new InvalidActionException($"Map point at row={row}, col={col} was not found.");
            }
            if (!mapScreen.IsTravelEnabled || !point.IsEnabled)
            {
                throw new InvalidActionException($"Map point at ({row}, {col}) is not currently travelable (state={point.State}, travelEnabled={mapScreen.IsTravelEnabled}).");
            }

            point.ForceClick();
            return $"Clicked map node ({row}, {col}).";
        }, ct);
    }

    public static Task<ActionOutcome> ChooseEventOptionAsync(
        MainThreadPump pump,
        BridgeMode mode,
        string? action,
        int? optionIndex,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "choose_event_option", waitForIdle, timeoutMs, includeState, () =>
        {
            NEventRoom room = NEventRoom.Instance ?? throw new InvalidActionException("Not currently in an event room.");
            string verb = (action ?? (optionIndex.HasValue ? "select_option" : "advance_dialogue")).Trim().ToLowerInvariant();

            if (room.Layout is NAncientEventLayout ancient)
            {
                NClickableControl? hitbox = DialogueHitboxField?.GetValue(ancient) as NClickableControl;
                if (verb == "advance_dialogue" || (hitbox != null && hitbox.Visible && hitbox.IsEnabled && !optionIndex.HasValue))
                {
                    if (hitbox == null || !hitbox.Visible || !hitbox.IsEnabled)
                    {
                        throw new InvalidActionException("Ancient dialogue hitbox is not active.");
                    }
                    hitbox.ForceClick();
                    return "Advanced Ancient dialogue.";
                }
            }

            List<NFakeMerchant> fakeMerchants = new List<NFakeMerchant>();
            AsyncMainThread.FindAll(room, fakeMerchants);
            if (fakeMerchants.FirstOrDefault() is { } fakeMerchant)
            {
                if (verb == "open_merchant")
                {
                    NMerchantButton? merchBtn = fakeMerchant.MerchantButton;
                    if (merchBtn != null && merchBtn.IsEnabled)
                    {
                        merchBtn.ForceClick();
                        return "Opened Fake Merchant inventory.";
                    }
                    throw new InvalidActionException("Fake Merchant button unavailable.");
                }
                if (verb == "proceed")
                {
                    NProceedButton? proc = typeof(NFakeMerchant).GetField("_proceedButton", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(fakeMerchant) as NProceedButton;
                    if (proc == null || !proc.IsEnabled)
                    {
                        throw new InvalidActionException("Fake Merchant proceed button is disabled.");
                    }
                    proc.ForceClick();
                    return "Proceeded from Fake Merchant.";
                }
            }

            List<NEventOptionButton> buttons = room.Layout?.OptionButtons.ToList() ?? new List<NEventOptionButton>();
            if (verb == "proceed")
            {
                NEventOptionButton? procOpt = buttons.FirstOrDefault(static b => !b.Option.IsLocked && b.Option.IsProceed && b.IsEnabled);
                if (procOpt == null)
                {
                    throw new InvalidActionException("No unlocked proceed option available in event.");
                }
                procOpt.ForceClick();
                return $"Clicked event proceed option '{procOpt.Option.TextKey}'.";
            }

            int idx = optionIndex ?? throw new ArgumentException("Parameter 'option_index' is required for selecting an event option.");
            if (idx < 0 || idx >= buttons.Count)
            {
                throw new ArgumentException($"option_index {idx} out of range (0..{buttons.Count - 1}).");
            }
            NEventOptionButton chosen = buttons[idx];
            if (chosen.Option.IsLocked || !chosen.IsEnabled)
            {
                throw new InvalidActionException($"Event option {idx} ('{chosen.Option.TextKey}') is locked or disabled.");
            }
            chosen.ForceClick();
            return $"Selected event option {idx} ('{chosen.Option.TextKey}').";
        }, ct);
    }

    public static Task<ActionOutcome> CrystalSphereActionAsync(
        MainThreadPump pump,
        BridgeMode mode,
        string action,
        string? tool,
        int? x,
        int? y,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "crystal_sphere_action", waitForIdle, timeoutMs, includeState, () =>
        {
            if (NOverlayStack.Instance?.Peek() is not NCrystalSphereScreen screen)
            {
                throw new InvalidActionException("NCrystalSphereScreen is not currently active.");
            }

            switch (action.Trim().ToLowerInvariant())
            {
                case "set_tool":
                {
                    string btnName = string.Equals(tool, "small", StringComparison.OrdinalIgnoreCase)
                        ? "%SmallDivinationButton"
                        : "%BigDivinationButton";
                    NClickableControl btn = screen.GetNodeOrNull<NClickableControl>(btnName)
                        ?? throw new InvalidActionException($"Crystal sphere tool button '{btnName}' not found.");
                    btn.ForceClick();
                    return $"Selected Crystal Sphere tool '{tool ?? "big"}'.";
                }
                case "click_cell":
                {
                    if (!x.HasValue || !y.HasValue)
                    {
                        throw new ArgumentException("Parameters 'x' and 'y' are required for 'click_cell'.");
                    }
                    Control cellContainer = screen.GetNodeOrNull<Control>("%Cells")
                        ?? throw new InvalidActionException("Crystal Sphere cell container not found.");
                    List<NCrystalSphereCell> cells = new List<NCrystalSphereCell>();
                    AsyncMainThread.FindAll(cellContainer, cells);
                    NCrystalSphereCell? cell = cells.FirstOrDefault(c => c.Entity.X == x.Value && c.Entity.Y == y.Value);
                    if (cell == null)
                    {
                        throw new ArgumentException($"Crystal Sphere cell ({x.Value}, {y.Value}) not found.");
                    }
                    if (!cell.Entity.IsHidden)
                    {
                        throw new InvalidActionException($"Crystal Sphere cell ({x.Value}, {y.Value}) is already revealed.");
                    }
                    cell.EmitSignal(NClickableControl.SignalName.Released, cell);
                    return $"Clicked Crystal Sphere cell ({x.Value}, {y.Value}).";
                }
                case "proceed":
                {
                    NProceedButton? proceed = screen.GetNodeOrNull<NProceedButton>("%ProceedButton");
                    if (proceed == null || !proceed.IsEnabled)
                    {
                        throw new InvalidActionException("Crystal Sphere Proceed button is not yet enabled.");
                    }
                    proceed.ForceClick();
                    return "Proceeded from Crystal Sphere.";
                }
                default:
                    throw new ArgumentException($"Unsupported crystal_sphere_action '{action}'. Expected set_tool, click_cell, or proceed.");
            }
        }, ct);
    }

    public static Task<ActionOutcome> ShopActionAsync(
        MainThreadPump pump,
        BridgeMode mode,
        string action,
        int? slotIndex,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "shop_action", waitForIdle, timeoutMs, includeState, () =>
        {
            NMerchantRoom? merchantRoom = NMerchantRoom.Instance;
            NFakeMerchant? fakeMerchant = merchantRoom == null ? FindActiveFakeMerchant() : null;
            if (merchantRoom == null && fakeMerchant == null)
            {
                throw new InvalidActionException("Not currently in a merchant shop room or Fake Merchant event.");
            }

            NMerchantInventory uiInventory = merchantRoom?.Inventory ?? fakeMerchant!.Inventory;
            string verb = action.Trim().ToLowerInvariant();

            switch (verb)
            {
                case "open":
                    if (merchantRoom != null)
                    {
                        merchantRoom.OpenInventory();
                    }
                    else if (!uiInventory.IsOpen)
                    {
                        if (!fakeMerchant!.MerchantButton.IsEnabled)
                        {
                            throw new InvalidActionException("Fake Merchant button is not currently enabled.");
                        }
                        fakeMerchant.MerchantButton.ForceClick();
                    }
                    return "Opened shop inventory.";
                case "close":
                {
                    Node searchRoot = (Node?)merchantRoom ?? fakeMerchant!;
                    List<NBackButton> backs = new List<NBackButton>();
                    AsyncMainThread.FindAll(searchRoot, backs);
                    NBackButton? back = backs.FirstOrDefault(static b => b.IsVisibleInTree() && b.IsEnabled);
                    if (back == null)
                    {
                        uiInventory.Close();
                    }
                    else
                    {
                        back.ForceClick();
                    }
                    return "Closed shop inventory.";
                }
                case "proceed":
                {
                    if (uiInventory.IsOpen)
                    {
                        Node searchRoot = (Node?)merchantRoom ?? fakeMerchant!;
                        List<NBackButton> backs = new List<NBackButton>();
                        AsyncMainThread.FindAll(searchRoot, backs);
                        NBackButton? back = backs.FirstOrDefault(static b => b.IsVisibleInTree() && b.IsEnabled);
                        if (back != null)
                        {
                            back.ForceClick();
                        }
                        else
                        {
                            uiInventory.Close();
                        }
                    }

                    NProceedButton? proceedBtn = merchantRoom != null
                        ? merchantRoom.ProceedButton
                        : FakeMerchantProceedField?.GetValue(fakeMerchant) as NProceedButton;

                    if (proceedBtn == null || !proceedBtn.IsEnabled)
                    {
                        throw new InvalidActionException("Shop proceed button is not enabled.");
                    }
                    proceedBtn.ForceClick();
                    return "Proceeded from shop room.";
                }
                case "buy":
                case "remove_card":
                {
                    if (!uiInventory.IsOpen)
                    {
                        if (merchantRoom != null)
                        {
                            merchantRoom.OpenInventory();
                        }
                        else
                        {
                            fakeMerchant!.MerchantButton.ForceClick();
                        }
                    }

                    MerchantInventory inv = uiInventory.Inventory
                        ?? throw new InvalidActionException("Shop inventory is unavailable.");
                    List<MerchantEntry> ordered = new List<MerchantEntry>();
                    ordered.AddRange(inv.CharacterCardEntries);
                    ordered.AddRange(inv.ColorlessCardEntries);
                    ordered.AddRange(inv.RelicEntries);
                    ordered.AddRange(inv.PotionEntries);
                    if (inv.CardRemovalEntry != null)
                    {
                        ordered.Add(inv.CardRemovalEntry);
                    }
                    ordered.AddRange(inv.BlitzEntries);

                    MerchantEntry? targetEntry;
                    if (verb == "remove_card" && !slotIndex.HasValue)
                    {
                        targetEntry = inv.CardRemovalEntry;
                    }
                    else
                    {
                        int idx = slotIndex ?? throw new ArgumentException("Parameter 'slot_index' is required for 'buy'.");
                        if (idx < 0 || idx >= ordered.Count)
                        {
                            throw new ArgumentException($"slot_index {idx} out of range (0..{ordered.Count - 1}).");
                        }
                        targetEntry = ordered[idx];
                    }

                    if (targetEntry == null || !targetEntry.IsStocked)
                    {
                        throw new InvalidActionException("Shop slot is empty or sold out.");
                    }
                    if (!targetEntry.EnoughGold)
                    {
                        throw new InvalidActionException($"Insufficient gold for shop item (cost={targetEntry.Cost}).");
                    }

                    // Run non-blocking so purchases that open an immediate overlay (Cauldron/Orrery/CardRemoval) return to QuiescenceWaiter cleanly.
                    TaskHelper.RunSafely(RunManager.Instance.MerchantSynchronizer.PurchaseLocalEntry(targetEntry));
                    return $"Initiated purchase for {targetEntry.GetType().Name} (cost={targetEntry.Cost}).";
                }
                default:
                    throw new ArgumentException($"Unsupported shop_action '{action}'.");
            }
        }, ct);
    }

    private static NFakeMerchant? FindActiveFakeMerchant()
    {
        if (NEventRoom.Instance == null)
        {
            return null;
        }
        List<NFakeMerchant> found = new List<NFakeMerchant>();
        AsyncMainThread.FindAll(NEventRoom.Instance, found);
        return found.FirstOrDefault();
    }

    public static Task<ActionOutcome> RestSiteActionAsync(
        MainThreadPump pump,
        BridgeMode mode,
        string action,
        string? optionId,
        int? optionIndex,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "rest_site_action", waitForIdle, timeoutMs, includeState, () =>
        {
            NRestSiteRoom room = NRestSiteRoom.Instance ?? throw new InvalidActionException("Not currently in a rest site room.");
            string verb = action.Trim().ToLowerInvariant();

            if (verb == "proceed")
            {
                if (!room.ProceedButton.IsEnabled)
                {
                    throw new InvalidActionException("Rest site proceed button is not enabled.");
                }
                room.ProceedButton.ForceClick();
                return "Proceeded from rest site.";
            }

            if (verb != "choose")
            {
                throw new ArgumentException($"Unsupported rest_site_action '{action}'. Expected choose or proceed.");
            }

            List<NRestSiteButton> buttons = new List<NRestSiteButton>();
            AsyncMainThread.FindAll(room, buttons);

            NRestSiteButton? chosen = null;
            if (!string.IsNullOrWhiteSpace(optionId))
            {
                chosen = buttons.FirstOrDefault(b => string.Equals(b.Option.OptionId, optionId.Trim(), StringComparison.OrdinalIgnoreCase));
            }
            else if (optionIndex.HasValue)
            {
                if (optionIndex.Value < 0 || optionIndex.Value >= buttons.Count)
                {
                    throw new ArgumentException($"option_index {optionIndex.Value} out of range.");
                }
                chosen = buttons[optionIndex.Value];
            }

            if (chosen == null || !chosen.Option.IsEnabled)
            {
                throw new InvalidActionException("Requested rest site option was not found or is disabled.");
            }

            chosen.ForceClick();
            return $"Selected rest site option '{chosen.Option.OptionId}'.";
        }, ct);
    }

    public static Task<ActionOutcome> TreasureActionAsync(
        MainThreadPump pump,
        BridgeMode mode,
        string action,
        int? relicIndex,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "treasure_action", waitForIdle, timeoutMs, includeState, () =>
        {
            NTreasureRoom room = NRun.Instance?.TreasureRoom ?? throw new InvalidActionException("Not currently in a treasure room.");
            string verb = action.Trim().ToLowerInvariant();

            switch (verb)
            {
                case "open_chest":
                {
                    NClickableControl? chest = TreasureChestButtonField?.GetValue(room) as NClickableControl
                        ?? room.GetNodeOrNull<NClickableControl>("%Chest");
                    if (chest == null || !chest.Visible || !chest.IsEnabled)
                    {
                        throw new InvalidActionException("Treasure chest is already open or unavailable.");
                    }
                    chest.ForceClick();
                    return "Opened treasure chest.";
                }
                case "pick_relic":
                {
                    List<NTreasureRoomRelicHolder> holders = new List<NTreasureRoomRelicHolder>();
                    AsyncMainThread.FindAll(room, holders);
                    List<NTreasureRoomRelicHolder> visible = holders.Where(static h => h.IsVisibleInTree() && h.IsEnabled).ToList();
                    int idx = relicIndex ?? 0;
                    if (idx < 0 || idx >= visible.Count)
                    {
                        throw new InvalidActionException($"Relic index {idx} unavailable ({visible.Count} selectable relics visible).");
                    }
                    visible[idx].ForceClick();
                    return $"Picked treasure relic at index {idx}.";
                }
                case "proceed":
                {
                    if (!room.ProceedButton.IsEnabled)
                    {
                        throw new InvalidActionException("Treasure room proceed button is not yet enabled.");
                    }
                    room.ProceedButton.ForceClick();
                    return "Proceeded from treasure room.";
                }
                default:
                    throw new ArgumentException($"Unsupported treasure_action '{action}'. Expected open_chest, pick_relic, or proceed.");
            }
        }, ct);
    }

    public static Task<ActionOutcome> ClaimRewardAsync(
        MainThreadPump pump,
        BridgeMode mode,
        int? rewardIndex,
        int? linkedOptionIndex,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "claim_reward", waitForIdle, timeoutMs, includeState, () =>
        {
            if (NOverlayStack.Instance?.Peek() is not NRewardsScreen rewardsScreen)
            {
                throw new InvalidActionException("NRewardsScreen is not currently active.");
            }

            List<Control> buttons = RewardsButtonsField?.GetValue(rewardsScreen) as List<Control>
                ?? throw new InvalidActionException("Reward buttons unavailable.");
            int idx = rewardIndex ?? 0;
            if (idx < 0 || idx >= buttons.Count)
            {
                throw new ArgumentException($"reward_index {idx} out of range (0..{buttons.Count - 1}).");
            }

            Control targetControl = buttons[idx];
            if (targetControl is NRewardButton rb)
            {
                if (!rb.IsEnabled)
                {
                    throw new InvalidActionException($"Reward at index {idx} is disabled.");
                }
                rb.ForceClick();
                return $"Clicked reward {idx} ({rb.Reward?.GetType().Name}).";
            }

            if (targetControl is NLinkedRewardSet linked)
            {
                List<NRewardButton> children = new List<NRewardButton>();
                AsyncMainThread.FindAll(linked, children);
                int subIdx = linkedOptionIndex ?? 0;
                if (subIdx < 0 || subIdx >= children.Count || !children[subIdx].IsEnabled)
                {
                    throw new InvalidActionException($"Linked reward option {subIdx} at reward_index {idx} is unavailable.");
                }
                children[subIdx].ForceClick();
                return $"Clicked linked reward ({idx}, {subIdx}).";
            }

            throw new InvalidActionException($"Unsupported reward control type '{targetControl.GetType().Name}'.");
        }, ct);
    }

    public static Task<ActionOutcome> ProceedRewardsAsync(
        MainThreadPump pump,
        BridgeMode mode,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteSyncAsync(pump, mode, "proceed_rewards", waitForIdle, timeoutMs, includeState, () =>
        {
            if (NOverlayStack.Instance?.Peek() is not NRewardsScreen rewardsScreen)
            {
                throw new InvalidActionException("NRewardsScreen is not currently active.");
            }

            NProceedButton? proceed = RewardsProceedField?.GetValue(rewardsScreen) as NProceedButton;
            if (proceed == null || !proceed.IsEnabled)
            {
                throw new InvalidActionException("Rewards proceed/skip button is not enabled.");
            }
            proceed.ForceClick();
            return "Clicked Rewards proceed button.";
        }, ct);
    }

    public static Task<ActionOutcome> SelectOverlayChoiceAsync(
        MainThreadPump pump,
        BridgeMode mode,
        OverlayChoiceParams p,
        CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteAsync(pump, mode, "select_overlay_choice", p.WaitForIdle, p.TimeoutMs, p.IncludeState, async () =>
        {
            IOverlayScreen top = NOverlayStack.Instance?.Peek()
                ?? throw new InvalidActionException("No overlay screen is currently active.");

            string verb = (p.Action ?? "select").Trim().ToLowerInvariant();

            if (top is NCardRewardSelectionScreen cardRewardScreen)
            {
                return await HandleCardRewardScreenAsync(pump, cardRewardScreen, verb, p, ct).ConfigureAwait(false);
            }

            if (top is NChooseABundleSelectionScreen bundleScreen)
            {
                return await HandleBundleScreenAsync(pump, bundleScreen, verb, p, ct).ConfigureAwait(false);
            }

            if (top is NChooseARelicSelection relicScreen)
            {
                return await pump.InvokeAsync(() => HandleRelicSelectionScreen(relicScreen, verb, p), ct).ConfigureAwait(false);
            }

            if (top is NByrdEvolutionVfx byrdVfx)
            {
                return await pump.InvokeAsync(() =>
                {
                    ByrdSkipMethod?.Invoke(byrdVfx, null);
                    ByrdCompleteMethod?.Invoke(byrdVfx, null);
                    return "Skipped/completed NByrdEvolutionVfx overlay.";
                }, ct).ConfigureAwait(false);
            }

            if (top is NGameOverScreen gameOverScreen)
            {
                long deadlineMs = System.Environment.TickCount64 + Math.Clamp(p.TimeoutMs, 1000, 10000);
                while (true)
                {
                    string? clicked = await pump.InvokeAsync<string?>(() =>
                    {
                        if (!GodotObject.IsInstanceValid(gameOverScreen) || NOverlayStack.Instance?.Peek() != gameOverScreen)
                        {
                            return "NGameOverScreen closed before button click.";
                        }
                        NClickableControl? mainMenuBtn = gameOverScreen.GetNodeOrNull<NClickableControl>("%MainMenuButton");
                        if (mainMenuBtn != null && mainMenuBtn.Visible && mainMenuBtn.IsEnabled)
                        {
                            mainMenuBtn.ForceClick();
                            return "Clicked Main Menu on NGameOverScreen.";
                        }
                        NClickableControl? continueBtn = gameOverScreen.GetNodeOrNull<NClickableControl>("%ContinueButton");
                        if (continueBtn != null && continueBtn.Visible && continueBtn.IsEnabled)
                        {
                            continueBtn.ForceClick();
                            return "Clicked Continue on NGameOverScreen.";
                        }
                        return null;
                    }, ct).ConfigureAwait(false);

                    if (clicked != null)
                    {
                        return clicked;
                    }
                    if (System.Environment.TickCount64 >= deadlineMs)
                    {
                        throw new InvalidActionException("No enabled Continue or Main Menu button on NGameOverScreen.");
                    }
                    await Task.Delay(100, ct).ConfigureAwait(false);
                }
            }

            if (top is NSimpleCardSelectScreen simpleScreen)
            {
                return await HandleSimpleCardSelectScreenAsync(pump, simpleScreen, verb, p, ct).ConfigureAwait(false);
            }

            if (top is NDeckCardSelectScreen or NDeckUpgradeSelectScreen or NDeckTransformSelectScreen or NDeckEnchantSelectScreen)
            {
                return await HandleDeckSelectionScreenAsync(pump, (Node)top, verb, p, ct).ConfigureAwait(false);
            }

            throw new InvalidActionException($"Overlay screen '{top.GetType().Name}' is not supported by select_overlay_choice.");
        }, ct);
    }

    private static async Task<string> HandleCardRewardScreenAsync(
        MainThreadPump pump,
        NCardRewardSelectionScreen screen,
        string verb,
        OverlayChoiceParams p,
        CancellationToken ct)
    {
        if (verb == "alternative" || p.AlternativeIndex.HasValue)
        {
            return await pump.InvokeAsync(() =>
            {
                List<NCardRewardAlternativeButton> altBtns = new List<NCardRewardAlternativeButton>();
                AsyncMainThread.FindAll(screen, altBtns);
                int idx = p.AlternativeIndex ?? p.Index ?? 0;
                if (idx < 0 || idx >= altBtns.Count || !altBtns[idx].IsEnabled)
                {
                    throw new InvalidActionException($"Card reward alternative index {idx} unavailable.");
                }
                altBtns[idx].ForceClick();
                return $"Selected card reward alternative {idx}.";
            }, ct).ConfigureAwait(false);
        }

        // Wait until card holders finish the 0.35s anti-misclick window.
        while (!ct.IsCancellationRequested)
        {
            bool clickable = await pump.InvokeAsync(() =>
            {
                if (NOverlayStack.Instance?.Peek() != screen || !GodotObject.IsInstanceValid(screen))
                {
                    return true;
                }
                List<NGridCardHolder> holders = new List<NGridCardHolder>();
                AsyncMainThread.FindAll(screen, holders);
                return holders.Count > 0 && holders.All(static h => CardHolderClickableField?.GetValue(h) is not false);
            }, ct).ConfigureAwait(false);

            if (clickable)
            {
                break;
            }
            await AsyncMainThread.AwaitFramesAsync(pump, 2, ct).ConfigureAwait(false);
        }

        return await pump.InvokeAsync(() =>
        {
            if (verb == "skip")
            {
                List<NCardRewardAlternativeButton> altBtns = new List<NCardRewardAlternativeButton>();
                AsyncMainThread.FindAll(screen, altBtns);
                NCardRewardAlternativeButton? skipBtn = altBtns.LastOrDefault(static b => b.IsEnabled);
                if (skipBtn == null)
                {
                    throw new InvalidActionException("No skip alternative available on NCardRewardSelectionScreen.");
                }
                skipBtn.ForceClick();
                return "Skipped card reward selection.";
            }

            List<NGridCardHolder> holders = new List<NGridCardHolder>();
            AsyncMainThread.FindAll(screen, holders);
            int idx = p.Index ?? 0;
            if (idx < 0 || idx >= holders.Count)
            {
                throw new InvalidActionException($"Card reward index {idx} out of range (0..{holders.Count - 1}).");
            }
            holders[idx].EmitSignal(NCardHolder.SignalName.Pressed, holders[idx]);
            return $"Selected card reward option {idx} ({holders[idx].CardModel.Id.Entry}).";
        }, ct).ConfigureAwait(false);
    }

    private static async Task<string> HandleBundleScreenAsync(
        MainThreadPump pump,
        NChooseABundleSelectionScreen screen,
        string verb,
        OverlayChoiceParams p,
        CancellationToken ct)
    {
        if (verb == "skip")
        {
            return await pump.InvokeAsync(() =>
            {
                NChoiceSelectionSkipButton? skip = screen.GetNodeOrNull<NChoiceSelectionSkipButton>("%SkipButton");
                if (skip == null || !skip.IsEnabled)
                {
                    throw new InvalidActionException("Skip is disabled on bundle screen.");
                }
                skip.ForceClick();
                return "Skipped bundle selection.";
            }, ct).ConfigureAwait(false);
        }

        await pump.InvokeAsync(() =>
        {
            if (verb != "confirm")
            {
                Control? row = screen.GetNodeOrNull<Control>("%BundleRow");
                List<NCardBundle> bundles = new List<NCardBundle>();
                if (row != null)
                {
                    AsyncMainThread.FindAll(row, bundles);
                }
                int bIdx = p.BundleIndex ?? p.Index ?? 0;
                if (bIdx < 0 || bIdx >= bundles.Count)
                {
                    throw new InvalidActionException($"Bundle index {bIdx} out of range.");
                }
                bundles[bIdx].Hitbox.ForceClick();
            }
            return true;
        }, ct).ConfigureAwait(false);

        await AsyncMainThread.AwaitFramesAsync(pump, 2, ct).ConfigureAwait(false);

        return await pump.InvokeAsync(() =>
        {
            NConfirmButton? confirmBtn = screen.GetNodeOrNull<NConfirmButton>("%Confirm");
            if (confirmBtn != null && confirmBtn.IsEnabled)
            {
                confirmBtn.ForceClick();
                return "Selected and confirmed card bundle.";
            }
            return "Selected card bundle preview.";
        }, ct).ConfigureAwait(false);
    }

    private static string HandleRelicSelectionScreen(NChooseARelicSelection screen, string verb, OverlayChoiceParams p)
    {
        if (verb == "skip")
        {
            NChoiceSelectionSkipButton? skip = screen.GetNodeOrNull<NChoiceSelectionSkipButton>("SkipButton");
            if (skip == null || !skip.IsEnabled)
            {
                throw new InvalidActionException("Skip is disabled on relic selection screen.");
            }
            skip.ForceClick();
            return "Skipped relic selection.";
        }

        List<NRelicBasicHolder> holders = new List<NRelicBasicHolder>();
        AsyncMainThread.FindAll(screen, holders);
        int idx = p.RelicIndex ?? p.Index ?? 0;
        if (idx < 0 || idx >= holders.Count)
        {
            throw new InvalidActionException($"Relic index {idx} out of range (0..{holders.Count - 1}).");
        }
        holders[idx].ForceClick();
        return $"Selected relic at index {idx}.";
    }

    private static async Task<string> HandleSimpleCardSelectScreenAsync(
        MainThreadPump pump,
        NSimpleCardSelectScreen screen,
        string verb,
        OverlayChoiceParams p,
        CancellationToken ct)
    {
        if (verb is "skip" or "cancel")
        {
            return await pump.InvokeAsync(() =>
            {
                List<NBackButton> backs = new List<NBackButton>();
                AsyncMainThread.FindAll(screen, backs);
                NBackButton? back = backs.FirstOrDefault(static b => b.IsVisibleInTree() && b.IsEnabled);
                if (back == null)
                {
                    throw new InvalidActionException("Skip/Cancel is unavailable on NSimpleCardSelectScreen.");
                }
                back.ForceClick();
                return "Skipped simple card selection.";
            }, ct).ConfigureAwait(false);
        }

        bool hasTargets = p.Index.HasValue || p.Indices is { Count: > 0 } || p.CardInstanceIds is { Count: > 0 };
        if (hasTargets)
        {
            await pump.InvokeAsync(() =>
            {
                NCardGrid grid = SimpleSelectGridField?.GetValue(screen) as NCardGrid
                    ?? throw new InvalidActionException("Card grid unavailable on simple card select screen.");
                IReadOnlyList<int>? indices = p.Indices;
                if (indices == null && p.Index.HasValue)
                {
                    indices = new[] { p.Index.Value };
                }
                CombatActions.SelectCardsInGrid(grid, indices, p.CardInstanceIds);
                return true;
            }, ct).ConfigureAwait(false);

            await AsyncMainThread.AwaitFramesAsync(pump, 2, ct).ConfigureAwait(false);
        }
        else if (verb == "select")
        {
            throw new ArgumentException("select_overlay_choice on NSimpleCardSelectScreen requires index, indices, or card_instance_ids.");
        }

        return await pump.InvokeAsync(() =>
        {
            if (NOverlayStack.Instance?.Peek() != screen || !GodotObject.IsInstanceValid(screen))
            {
                return "Simple card selection completed.";
            }

            NConfirmButton? confirmBtn = SimpleSelectConfirmField?.GetValue(screen) as NConfirmButton;
            if (confirmBtn != null && confirmBtn.IsEnabled)
            {
                confirmBtn.ForceClick();
                return "Selected and confirmed simple card selection.";
            }
            return hasTargets ? "Selected card(s) on NSimpleCardSelectScreen." : "Confirm is not enabled on NSimpleCardSelectScreen.";
        }, ct).ConfigureAwait(false);
    }

    private static async Task<string> HandleDeckSelectionScreenAsync(
        MainThreadPump pump,
        Node screen,
        string verb,
        OverlayChoiceParams p,
        CancellationToken ct)
    {
        if (verb is "close" or "cancel")
        {
            return await pump.InvokeAsync(() =>
            {
                NBackButton? closeBtn = screen.GetNodeOrNull<NBackButton>("%Close");
                if (closeBtn != null && closeBtn.IsEnabled)
                {
                    closeBtn.ForceClick();
                    return "Closed deck selection screen.";
                }
                List<NBackButton> backs = new List<NBackButton>();
                AsyncMainThread.FindAll(screen, backs);
                NBackButton? cancel = backs.FirstOrDefault(static b => b.IsVisibleInTree() && b.IsEnabled);
                if (cancel == null)
                {
                    throw new InvalidActionException("Close/Cancel button unavailable.");
                }
                cancel.ForceClick();
                return "Cancelled deck selection preview.";
            }, ct).ConfigureAwait(false);
        }

        await pump.InvokeAsync(() =>
        {
            NCardGrid? grid = null;
            List<NCardGrid> grids = new List<NCardGrid>();
            AsyncMainThread.FindAll(screen, grids);
            grid = grids.FirstOrDefault();

            List<NGridCardHolder> holders = new List<NGridCardHolder>();
            AsyncMainThread.FindAll(screen, holders);

            List<int> selectedIndices = new List<int>();
            if (p.CardInstanceIds != null)
            {
                foreach (int instId in p.CardInstanceIds)
                {
                    int found = holders.FindIndex(h => h.CardModel != null && h.CardModel.GetHashCode() == instId);
                    if (found < 0)
                    {
                        throw new InvalidActionException($"Deck card instance_id {instId} not found.");
                    }
                    selectedIndices.Add(found);
                }
            }
            if (p.Indices != null)
            {
                selectedIndices.AddRange(p.Indices);
            }
            else if (p.Index.HasValue)
            {
                selectedIndices.Add(p.Index.Value);
            }

            foreach (int idx in selectedIndices.Distinct())
            {
                if (idx < 0 || idx >= holders.Count)
                {
                    throw new ArgumentException($"Deck card index {idx} out of range (0..{holders.Count - 1}).");
                }
                NGridCardHolder holder = holders[idx];
                if (screen is NDeckTransformSelectScreen && grid != null)
                {
                    grid.EmitSignal(NCardGrid.SignalName.HolderPressed, holder);
                }
                else
                {
                    holder.EmitSignal(NCardHolder.SignalName.Pressed, holder);
                }
            }

            return true;
        }, ct).ConfigureAwait(false);

        await AsyncMainThread.AwaitFramesAsync(pump, 2, ct).ConfigureAwait(false);

        // Handle two-stage confirm (optional main Confirm -> preview container Confirm).
        return await pump.InvokeAsync(() =>
        {
            if (NOverlayStack.Instance?.Peek() != screen || !GodotObject.IsInstanceValid(screen))
            {
                return "Deck card selection completed.";
            }

            Control? preview = FindVisiblePreviewContainer(screen);
            if (preview == null)
            {
                NConfirmButton? mainConfirm = screen.GetNodeOrNull<NConfirmButton>("%Confirm")
                    ?? screen.GetNodeOrNull<NConfirmButton>("Confirm");
                if (mainConfirm != null && mainConfirm.IsEnabled)
                {
                    mainConfirm.ForceClick();
                }
                preview = FindVisiblePreviewContainer(screen);
            }

            if (preview != null)
            {
                NConfirmButton? previewConfirm = preview.GetNodeOrNull<NConfirmButton>("%PreviewConfirm")
                    ?? preview.GetNodeOrNull<NConfirmButton>("Confirm");
                if (previewConfirm != null && previewConfirm.IsEnabled)
                {
                    previewConfirm.ForceClick();
                    return "Confirmed deck card selection.";
                }
            }

            return "Processed deck card selection step.";
        }, ct).ConfigureAwait(false);
    }

    private static Control? FindVisiblePreviewContainer(Node screen)
    {
        string[] names =
        {
            "%PreviewContainer",
            "%UpgradeSinglePreviewContainer",
            "%UpgradeMultiPreviewContainer",
            "%EnchantSinglePreviewContainer",
            "%EnchantMultiPreviewContainer",
        };
        foreach (string name in names)
        {
            Control? c = screen.GetNodeOrNull<Control>(name);
            if (c != null && c.Visible)
            {
                return c;
            }
        }
        return null;
    }
}
