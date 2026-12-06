using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using Sts2McpBridge.Runtime;

namespace Sts2McpBridge.State;

public enum BridgePhase
{
    Booting,
    Modal,
    MainMenu,
    Submenu,
    Capstone,
    CombatChoice,
    Overlay,
    CombatPlayerTurn,
    RoomMap,
    RoomEvent,
    RoomShop,
    RoomRestSite,
    RoomTreasure,
    Transitioning,
}

public sealed record PhaseSignals(
    bool GameReady,
    bool DeferredStartupComplete,
    bool HasGameInstance,
    bool InTransition,
    bool IsChangingRooms,
    bool HasOpenModal,
    string? ModalScreenName,
    bool HasActiveCapstone,
    string? CapstoneScreenName,
    bool HasChooseACardScreen,
    bool HandInCardSelection,
    string? HandSelectionMode,
    bool HasCombatPileSelectScreen,
    bool HasSimpleCardSelectScreen,
    bool HasActiveOverlay,
    string? OverlayScreenName,
    bool InRun,
    bool CombatInProgress,
    bool CombatStarting,
    bool CombatEnding,
    bool CombatOverOrEnding,
    bool CombatPaused,
    bool PlayerActionsDisabled,
    bool EnemyTurnStarted,
    bool EndingPlayerTurnPhaseOne,
    bool EndingPlayerTurnPhaseTwo,
    bool IsPlayerSide,
    bool ActionExecutorRunning,
    bool MapOpen,
    string? RoomTypeName,
    string? EventLayoutKind,
    bool HasSubmenu,
    string? SubmenuName,
    bool CombatInPlayPhase = true,
    int EventOptionCount = 1);

public sealed record PhaseClassification(
    BridgePhase Phase,
    string Subphase,
    string? ScreenName,
    bool IsQuiescent,
    bool RequiresImmediateDecision);

public static class PhaseClassifier
{
    private static readonly FieldInfo? DialogueHitboxField =
        typeof(NAncientEventLayout).GetField("_dialogueHitbox", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly PropertyInfo? IsDialogueOnLastLineProp =
        typeof(NAncientEventLayout).GetProperty("IsDialogueOnLastLine", BindingFlags.Instance | BindingFlags.NonPublic);

    public static PhaseClassification ClassifyLive()
    {
        return Classify(CollectLiveSignals());
    }

    public static PhaseClassification Classify(PhaseSignals s)
    {
        if (!s.GameReady || !s.DeferredStartupComplete || !s.HasGameInstance)
        {
            return new PhaseClassification(BridgePhase.Booting, "startup", null, false, false);
        }

        if (s.HasOpenModal)
        {
            return new PhaseClassification(
                BridgePhase.Modal,
                s.ModalScreenName ?? "modal",
                s.ModalScreenName,
                !s.InTransition,
                RequiresImmediateDecision: true);
        }

        if (s.HasActiveCapstone)
        {
            return new PhaseClassification(
                BridgePhase.Capstone,
                s.CapstoneScreenName ?? "capstone",
                s.CapstoneScreenName,
                !s.InTransition,
                RequiresImmediateDecision: false);
        }

        if (s.HasChooseACardScreen)
        {
            return new PhaseClassification(
                BridgePhase.CombatChoice,
                "choose_card_option",
                nameof(NChooseACardSelectionScreen),
                !s.InTransition,
                RequiresImmediateDecision: true);
        }

        if (s.HandInCardSelection)
        {
            return new PhaseClassification(
                BridgePhase.CombatChoice,
                "hand_selection",
                s.HandSelectionMode ?? nameof(NPlayerHand),
                !s.InTransition,
                RequiresImmediateDecision: true);
        }

        if (s.HasCombatPileSelectScreen)
        {
            return new PhaseClassification(
                BridgePhase.CombatChoice,
                "combat_pile_selection",
                nameof(NCombatPileCardSelectScreen),
                !s.InTransition,
                RequiresImmediateDecision: true);
        }

        if (s.HasSimpleCardSelectScreen)
        {
            // NSimpleCardSelectScreen is also opened out of combat (e.g. Neow's Blitz draft); only call it a
            // combat choice while combat is actually running.
            return new PhaseClassification(
                s.CombatInProgress ? BridgePhase.CombatChoice : BridgePhase.Overlay,
                "simple_grid_selection",
                nameof(NSimpleCardSelectScreen),
                !s.InTransition,
                RequiresImmediateDecision: true);
        }

        // In STS2, clicking Proceed on NRewardsScreen opens NMapScreen above it without popping NRewardsScreen.
        bool isRewardsBehindMapOrTransition =
            string.Equals(s.OverlayScreenName, nameof(NRewardsScreen), StringComparison.Ordinal) &&
            (s.MapOpen || s.InTransition || s.IsChangingRooms);

        if (s.HasActiveOverlay && !isRewardsBehindMapOrTransition)
        {
            return new PhaseClassification(
                BridgePhase.Overlay,
                s.OverlayScreenName ?? "overlay",
                s.OverlayScreenName,
                !s.InTransition,
                RequiresImmediateDecision: true);
        }

        if (s.InTransition || s.IsChangingRooms)
        {
            return new PhaseClassification(
                BridgePhase.Transitioning,
                s.IsChangingRooms ? "changing_rooms" : "scene_transition",
                null,
                false,
                false);
        }

        if (!s.InRun)
        {
            if (s.HasSubmenu)
            {
                return new PhaseClassification(
                    BridgePhase.Submenu,
                    s.SubmenuName ?? "submenu",
                    s.SubmenuName,
                    true,
                    false);
            }

            return new PhaseClassification(
                BridgePhase.MainMenu,
                "main_menu",
                nameof(NMainMenu),
                true,
                false);
        }

        if (s.CombatInProgress || s.CombatStarting || s.CombatEnding)
        {
            if (s.CombatStarting)
            {
                return new PhaseClassification(BridgePhase.Transitioning, "combat_starting", null, false, false);
            }
            if (s.CombatEnding || s.CombatOverOrEnding)
            {
                return new PhaseClassification(BridgePhase.Transitioning, "combat_ending", null, false, false);
            }
            if (s.EnemyTurnStarted || s.EndingPlayerTurnPhaseOne || s.EndingPlayerTurnPhaseTwo || !s.IsPlayerSide)
            {
                return new PhaseClassification(BridgePhase.Transitioning, "enemy_turn", null, false, false);
            }
            if (s.CombatPaused || s.PlayerActionsDisabled)
            {
                return new PhaseClassification(BridgePhase.Transitioning, "combat_busy", null, false, false);
            }
            if (!s.CombatInPlayPhase)
            {
                return new PhaseClassification(BridgePhase.Transitioning, "combat_turn_setup", null, false, false);
            }
            if (s.ActionExecutorRunning)
            {
                return new PhaseClassification(BridgePhase.Transitioning, "action_running", null, false, false);
            }
            if (s.MapOpen)
            {
                return new PhaseClassification(BridgePhase.RoomMap, "map_overlay", nameof(NMapScreen), true, false);
            }

            return new PhaseClassification(
                BridgePhase.CombatPlayerTurn,
                "player_play",
                nameof(NCombatRoom),
                true,
                false);
        }

        if (s.ActionExecutorRunning)
        {
            return new PhaseClassification(BridgePhase.Transitioning, "action_running", null, false, false);
        }

        if (s.MapOpen)
        {
            return new PhaseClassification(BridgePhase.RoomMap, "map", nameof(NMapScreen), true, false);
        }

        return s.RoomTypeName switch
        {
            "Event" => (s.EventLayoutKind ?? "StandardOptions") == "StandardOptions" && s.EventOptionCount == 0
                ? new PhaseClassification(
                    BridgePhase.Transitioning,
                    "event_animating",
                    nameof(NEventRoom),
                    false,
                    false)
                : new PhaseClassification(
                    BridgePhase.RoomEvent,
                    s.EventLayoutKind ?? "StandardOptions",
                    nameof(NEventRoom),
                    true,
                    false),
            "Shop" => new PhaseClassification(
                BridgePhase.RoomShop,
                "shop",
                nameof(NMerchantRoom),
                true,
                false),
            "RestSite" => new PhaseClassification(
                BridgePhase.RoomRestSite,
                "rest_site",
                nameof(NRestSiteRoom),
                true,
                false),
            "Treasure" => new PhaseClassification(
                BridgePhase.RoomTreasure,
                "treasure",
                nameof(NTreasureRoom),
                true,
                false),
            _ => new PhaseClassification(
                BridgePhase.Transitioning,
                s.RoomTypeName ?? "unknown_room",
                null,
                false,
                false),
        };
    }

    public static PhaseSignals CollectLiveSignals()
    {
        NGame? game = NGame.Instance;
        RunManager? runManager = RunManager.Instance;
        CombatManager? combatManager = CombatManager.Instance;
        RunState? runState = runManager?.DebugOnlyGetState();
        CombatState? combatState = combatManager?.DebugOnlyGetState();

        bool gameReady = game != null && GodotObject.IsInstanceValid(game) && BridgeGameStatus.IsDeferredStartupComplete();
        bool deferredDone = BridgeGameStatus.IsDeferredStartupComplete();
        bool inTransition = game?.Transition?.InTransition ?? false;
        bool changingRooms = runManager?.IsChangingRooms ?? false;

        Node? modalNode = FindActiveModalNode(game, out string? modalName);
        bool hasModal = modalNode != null;

        NCapstoneContainer? capstone = NCapstoneContainer.Instance;
        bool hasCapstone = capstone != null && capstone.InUse && capstone.CurrentCapstoneScreen != null;
        string? capstoneName = hasCapstone ? capstone!.CurrentCapstoneScreen!.GetType().Name : null;

        IOverlayScreen? topOverlay = NOverlayStack.Instance?.Peek();
        bool hasChooseCard = topOverlay is NChooseACardSelectionScreen;
        bool hasCombatPileSelect = topOverlay is NCombatPileCardSelectScreen;
        bool hasSimpleSelect = topOverlay is NSimpleCardSelectScreen;
        bool hasGenericOverlay = topOverlay != null && !hasChooseCard && !hasCombatPileSelect && !hasSimpleSelect;

        NPlayerHand? hand = NCombatRoom.Instance?.Ui?.Hand;
        bool handSelecting = hand != null && hand.IsInCardSelection;
        string? handMode = handSelecting ? hand!.CurrentMode.ToString() : null;

        NMainMenu? mainMenu = game?.MainMenu;
        NSubmenu? topSubmenu = game?.CurrentRunNode == null ? mainMenu?.SubmenuStack?.Peek() : null;

        bool inRun = game?.CurrentRunNode != null && runManager != null && runManager.IsInProgress && runState != null;
        bool actionRunning = runManager?.ActionExecutor?.IsRunning ?? false;
        bool combatInPlayPhase = runManager?.ActionQueueSynchronizer?.CombatState == ActionSynchronizerCombatState.PlayPhase;

        string? roomTypeName = null;
        string? eventLayoutKind = null;
        int eventOptionCount = 0;
        if (inRun && runState != null)
        {
            AbstractRoom? room = runState.CurrentRoom ?? runState.BaseRoom;
            if (room != null)
            {
                roomTypeName = room.RoomType.ToString();
            }
            if (NEventRoom.Instance != null)
            {
                roomTypeName ??= nameof(RoomType.Event);
                eventLayoutKind = ClassifyEventLayout(NEventRoom.Instance);
                eventOptionCount = NEventRoom.Instance.Layout?.OptionButtons.Count() ?? 0;
            }
            else if (NMerchantRoom.Instance != null && NMerchantRoom.Instance.IsVisibleInTree())
            {
                roomTypeName ??= nameof(RoomType.Shop);
            }
            else if (NRestSiteRoom.Instance != null && NRestSiteRoom.Instance.IsVisibleInTree())
            {
                roomTypeName ??= nameof(RoomType.RestSite);
            }
            else if (NRun.Instance?.TreasureRoom != null && NRun.Instance.TreasureRoom.IsVisibleInTree())
            {
                roomTypeName ??= nameof(RoomType.Treasure);
            }
        }

        return new PhaseSignals(
            GameReady: gameReady,
            DeferredStartupComplete: deferredDone,
            HasGameInstance: game != null,
            InTransition: inTransition,
            IsChangingRooms: changingRooms,
            HasOpenModal: hasModal,
            ModalScreenName: modalName,
            HasActiveCapstone: hasCapstone,
            CapstoneScreenName: capstoneName,
            HasChooseACardScreen: hasChooseCard,
            HandInCardSelection: handSelecting,
            HandSelectionMode: handMode,
            HasCombatPileSelectScreen: hasCombatPileSelect,
            HasSimpleCardSelectScreen: hasSimpleSelect,
            HasActiveOverlay: hasGenericOverlay,
            OverlayScreenName: topOverlay?.GetType().Name,
            InRun: inRun,
            CombatInProgress: combatManager?.IsInProgress ?? false,
            CombatStarting: combatManager?.IsStarting ?? false,
            CombatEnding: combatManager?.IsEnding ?? false,
            CombatOverOrEnding: combatManager?.IsOverOrEnding ?? true,
            CombatPaused: combatManager?.IsPaused ?? false,
            PlayerActionsDisabled: combatManager?.PlayerActionsDisabled ?? false,
            EnemyTurnStarted: combatManager?.IsEnemyTurnStarted ?? false,
            EndingPlayerTurnPhaseOne: combatManager?.EndingPlayerTurnPhaseOne ?? false,
            EndingPlayerTurnPhaseTwo: combatManager?.EndingPlayerTurnPhaseTwo ?? false,
            IsPlayerSide: combatState?.CurrentSide == CombatSide.Player,
            ActionExecutorRunning: actionRunning,
            MapOpen: NMapScreen.Instance?.IsOpen ?? false,
            RoomTypeName: roomTypeName,
            EventLayoutKind: eventLayoutKind,
            HasSubmenu: topSubmenu != null,
            SubmenuName: topSubmenu?.GetType().Name,
            CombatInPlayPhase: combatInPlayPhase,
            EventOptionCount: eventOptionCount);
    }

    public static Node? FindActiveModalNode(NGame? game, out string? modalName)
    {
        if (NModalContainer.Instance?.OpenModal is Node openModalNode && GodotObject.IsInstanceValid(openModalNode))
        {
            modalName = openModalNode.GetType().Name;
            return openModalNode;
        }

        // Blitz & Dread mode disclaimers attach directly onto NBlitzScreen / NDreadScreen rather than NModalContainer.
        NSubmenu? topSubmenu = game?.CurrentRunNode == null ? game?.MainMenu?.SubmenuStack?.Peek() : null;
        if (topSubmenu != null && GodotObject.IsInstanceValid(topSubmenu))
        {
            foreach (Node child in topSubmenu.GetChildren())
            {
                if (!GodotObject.IsInstanceValid(child) || child is not Control control || !control.IsVisibleInTree())
                {
                    continue;
                }

                string typeName = child.GetType().Name;
                if (typeName is "NBlitzInfoDisclaimer" or "NDreadInfoDisclaimer")
                {
                    modalName = typeName;
                    return child;
                }
            }
        }

        modalName = null;
        return null;
    }

    public static string ClassifyEventLayout(NEventRoom? room)
    {
        if (room?.Layout is NAncientEventLayout ancient)
        {
            bool onLastLine = IsDialogueOnLastLineProp?.GetValue(ancient) is bool b && b;
            bool hitboxVisible = DialogueHitboxField?.GetValue(ancient) is NClickableControl hitbox && hitbox.Visible;
            if (!onLastLine || hitboxVisible)
            {
                return "AncientDialogue";
            }
            return "StandardOptions";
        }

        if (room != null)
        {
            List<MegaCrit.Sts2.Core.Nodes.Events.Custom.NFakeMerchant> fakeMerchants = new();
            AsyncMainThread.FindAll(room, fakeMerchants);
            if (fakeMerchants.Count > 0)
            {
                return "FakeMerchant";
            }
        }

        return "StandardOptions";
    }
}
