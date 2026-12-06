using Sts2McpBridge.State;
using Xunit;

namespace Sts2McpBridge.Tests;

public sealed class PhaseClassifierTests
{
    private static PhaseSignals ReadyMainMenu() => new(
        GameReady: true,
        DeferredStartupComplete: true,
        HasGameInstance: true,
        InTransition: false,
        IsChangingRooms: false,
        HasOpenModal: false,
        ModalScreenName: null,
        HasActiveCapstone: false,
        CapstoneScreenName: null,
        HasChooseACardScreen: false,
        HandInCardSelection: false,
        HandSelectionMode: null,
        HasCombatPileSelectScreen: false,
        HasSimpleCardSelectScreen: false,
        HasActiveOverlay: false,
        OverlayScreenName: null,
        InRun: false,
        CombatInProgress: false,
        CombatStarting: false,
        CombatEnding: false,
        CombatOverOrEnding: false,
        CombatPaused: false,
        PlayerActionsDisabled: false,
        EnemyTurnStarted: false,
        EndingPlayerTurnPhaseOne: false,
        EndingPlayerTurnPhaseTwo: false,
        IsPlayerSide: true,
        ActionExecutorRunning: false,
        MapOpen: false,
        RoomTypeName: null,
        EventLayoutKind: null,
        HasSubmenu: false,
        SubmenuName: null);

    [Fact]
    public void ClassifiesBootingBeforeDeferredStartup()
    {
        PhaseSignals signals = ReadyMainMenu() with { DeferredStartupComplete = false };
        PhaseClassification result = PhaseClassifier.Classify(signals);
        Assert.Equal(BridgePhase.Booting, result.Phase);
        Assert.False(result.IsQuiescent);
    }

    [Fact]
    public void ClassifiesMainMenuAndSubmenu()
    {
        Assert.Equal(BridgePhase.MainMenu, PhaseClassifier.Classify(ReadyMainMenu()).Phase);

        PhaseClassification sub = PhaseClassifier.Classify(ReadyMainMenu() with
        {
            HasSubmenu = true,
            SubmenuName = "NCharacterSelectScreen",
        });
        Assert.Equal(BridgePhase.Submenu, sub.Phase);
        Assert.Equal("NCharacterSelectScreen", sub.Subphase);
        Assert.True(sub.IsQuiescent);
    }

    [Fact]
    public void ModalAndCapstonePreemptOverlaysAndRooms()
    {
        PhaseSignals baseCombat = ReadyMainMenu() with
        {
            InRun = true,
            CombatInProgress = true,
            HasActiveOverlay = true,
            OverlayScreenName = "NRewardsScreen",
            HasActiveCapstone = true,
            CapstoneScreenName = "NPauseMenu",
            HasOpenModal = true,
            ModalScreenName = "NAbandonRunConfirmPopup",
        };

        PhaseClassification modal = PhaseClassifier.Classify(baseCombat);
        Assert.Equal(BridgePhase.Modal, modal.Phase);
        Assert.True(modal.RequiresImmediateDecision);

        PhaseClassification capstone = PhaseClassifier.Classify(baseCombat with { HasOpenModal = false });
        Assert.Equal(BridgePhase.Capstone, capstone.Phase);
        Assert.Equal("NPauseMenu", capstone.Subphase);
    }

    [Theory]
    [InlineData(true, false, null, false, false, "choose_card_option")]
    [InlineData(false, true, "SimpleSelect", false, false, "hand_selection")]
    [InlineData(false, false, null, true, false, "combat_pile_selection")]
    [InlineData(false, false, null, false, true, "simple_grid_selection")]
    public void ClassifiesAllCombatChoiceSubphases(
        bool chooseCard,
        bool handSelect,
        string? handMode,
        bool pileSelect,
        bool gridSelect,
        string expectedSubphase)
    {
        PhaseSignals signals = ReadyMainMenu() with
        {
            InRun = true,
            CombatInProgress = true,
            ActionExecutorRunning = true,
            HasActiveOverlay = true,
            OverlayScreenName = "IgnoredBecauseChoiceTakesPrecedence",
            HasChooseACardScreen = chooseCard,
            HandInCardSelection = handSelect,
            HandSelectionMode = handMode,
            HasCombatPileSelectScreen = pileSelect,
            HasSimpleCardSelectScreen = gridSelect,
        };

        PhaseClassification result = PhaseClassifier.Classify(signals);
        Assert.Equal(BridgePhase.CombatChoice, result.Phase);
        Assert.Equal(expectedSubphase, result.Subphase);
        Assert.True(result.RequiresImmediateDecision);
    }

    [Fact]
    public void ClassifiesOutOfCombatSimpleGridSelectionAsOverlay()
    {
        PhaseSignals signals = ReadyMainMenu() with
        {
            InRun = true,
            HasSimpleCardSelectScreen = true,
        };

        PhaseClassification result = PhaseClassifier.Classify(signals);
        Assert.Equal(BridgePhase.Overlay, result.Phase);
        Assert.Equal("simple_grid_selection", result.Subphase);
        Assert.Equal("NSimpleCardSelectScreen", result.ScreenName);
        Assert.True(result.RequiresImmediateDecision);
    }

    [Fact]
    public void ClassifiesCombatPlayerTurnVsEnemyAndBusyTransitions()
    {
        PhaseSignals combatIdle = ReadyMainMenu() with { InRun = true, CombatInProgress = true };
        Assert.Equal(BridgePhase.CombatPlayerTurn, PhaseClassifier.Classify(combatIdle).Phase);

        Assert.Equal(BridgePhase.Transitioning, PhaseClassifier.Classify(combatIdle with { EnemyTurnStarted = true }).Phase);
        Assert.Equal(BridgePhase.Transitioning, PhaseClassifier.Classify(combatIdle with { EndingPlayerTurnPhaseOne = true }).Phase);
        Assert.Equal(BridgePhase.Transitioning, PhaseClassifier.Classify(combatIdle with { PlayerActionsDisabled = true }).Phase);
        Assert.Equal(BridgePhase.Transitioning, PhaseClassifier.Classify(combatIdle with { ActionExecutorRunning = true }).Phase);
    }

    [Theory]
    [InlineData("Event", "AncientDialogue", BridgePhase.RoomEvent, "AncientDialogue")]
    [InlineData("Event", "FakeMerchant", BridgePhase.RoomEvent, "FakeMerchant")]
    [InlineData("Event", "StandardOptions", BridgePhase.RoomEvent, "StandardOptions")]
    [InlineData("Shop", null, BridgePhase.RoomShop, "shop")]
    [InlineData("RestSite", null, BridgePhase.RoomRestSite, "rest_site")]
    [InlineData("Treasure", null, BridgePhase.RoomTreasure, "treasure")]
    public void ClassifiesAllNonCombatRooms(string roomType, string? eventLayout, BridgePhase expectedPhase, string expectedSubphase)
    {
        PhaseClassification result = PhaseClassifier.Classify(ReadyMainMenu() with
        {
            InRun = true,
            RoomTypeName = roomType,
            EventLayoutKind = eventLayout,
        });

        Assert.Equal(expectedPhase, result.Phase);
        Assert.Equal(expectedSubphase, result.Subphase);
    }

    [Fact]
    public void ClassifiesMapAndOverlay()
    {
        PhaseClassification map = PhaseClassifier.Classify(ReadyMainMenu() with { InRun = true, MapOpen = true, RoomTypeName = "Shop" });
        Assert.Equal(BridgePhase.RoomMap, map.Phase);

        PhaseClassification overlay = PhaseClassifier.Classify(ReadyMainMenu() with
        {
            InRun = true,
            HasActiveOverlay = true,
            OverlayScreenName = "NRewardsScreen",
        });
        Assert.Equal(BridgePhase.Overlay, overlay.Phase);
        Assert.True(overlay.RequiresImmediateDecision);

        // Proceeding from NRewardsScreen opens NMapScreen while NRewardsScreen stays on NOverlayStack.
        PhaseClassification mapOverRewards = PhaseClassifier.Classify(ReadyMainMenu() with
        {
            InRun = true,
            HasActiveOverlay = true,
            OverlayScreenName = "NRewardsScreen",
            MapOpen = true,
        });
        Assert.Equal(BridgePhase.RoomMap, mapOverRewards.Phase);

        PhaseClassification transitioningFromRewards = PhaseClassifier.Classify(ReadyMainMenu() with
        {
            InRun = true,
            HasActiveOverlay = true,
            OverlayScreenName = "NRewardsScreen",
            IsChangingRooms = true,
        });
        Assert.Equal(BridgePhase.Transitioning, transitioningFromRewards.Phase);
    }

    [Fact]
    public void ClassifiesCombatTurnSetupAndAnimatingEventsAsTransitioning()
    {
        PhaseClassification turnSetup = PhaseClassifier.Classify(ReadyMainMenu() with
        {
            InRun = true,
            CombatInProgress = true,
            CombatInPlayPhase = false,
        });
        Assert.Equal(BridgePhase.Transitioning, turnSetup.Phase);
        Assert.Equal("combat_turn_setup", turnSetup.Subphase);

        PhaseClassification animatingEvent = PhaseClassifier.Classify(ReadyMainMenu() with
        {
            InRun = true,
            RoomTypeName = "Event",
            EventLayoutKind = "StandardOptions",
            EventOptionCount = 0,
        });
        Assert.Equal(BridgePhase.Transitioning, animatingEvent.Phase);
        Assert.Equal("event_animating", animatingEvent.Subphase);
    }
}
