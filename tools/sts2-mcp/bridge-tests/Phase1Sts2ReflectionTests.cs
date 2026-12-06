using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Events.Custom;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Nodes.Screens.Dread;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Runs;
using Xunit;

namespace Sts2McpBridge.Tests;

public sealed class Phase1Sts2ReflectionTests
{
    private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void Phase1PrivateFieldsAndPropertiesExistOnSts2Types()
    {
        Assert.NotNull(typeof(NAncientEventLayout).GetField("_dialogueHitbox", NonPublicInstance));
        Assert.NotNull(typeof(NAncientEventLayout).GetProperty("IsDialogueOnLastLine", NonPublicInstance));

        Assert.NotNull(typeof(NChooseACardSelectionScreen).GetField("_cards", NonPublicInstance));
        Assert.NotNull(typeof(NChooseACardSelectionScreen).GetField("_canSkip", NonPublicInstance));
        Assert.NotNull(typeof(NChooseACardSelectionScreen).GetField("_openedTicks", NonPublicInstance));
        Assert.NotNull(typeof(NChooseACardSelectionScreen).GetField("_cardRow", NonPublicInstance));
        Assert.NotNull(typeof(NChooseACardSelectionScreen).GetField("_skipButton", NonPublicInstance));

        Assert.NotNull(typeof(NCombatPileCardSelectScreen).GetField("_prefs", NonPublicInstance));
        Assert.NotNull(typeof(NCombatPileCardSelectScreen).GetField("_selectedCards", NonPublicInstance));
        Assert.NotNull(typeof(NCombatPileCardSelectScreen).GetField("_grid", NonPublicInstance | BindingFlags.FlattenHierarchy));
        Assert.NotNull(typeof(NCombatPileCardSelectScreen).GetField("_confirmButton", NonPublicInstance | BindingFlags.FlattenHierarchy));

        Assert.NotNull(typeof(NSimpleCardSelectScreen).GetField("_prefs", NonPublicInstance));
        Assert.NotNull(typeof(NSimpleCardSelectScreen).GetField("_selectedCards", NonPublicInstance));
        Assert.NotNull(typeof(NSimpleCardSelectScreen).GetField("_grid", NonPublicInstance | BindingFlags.FlattenHierarchy));
        Assert.NotNull(typeof(NSimpleCardSelectScreen).GetField("_confirmButton", NonPublicInstance | BindingFlags.FlattenHierarchy));

        Assert.NotNull(typeof(NPlayerHand).GetField("_prefs", NonPublicInstance));
        Assert.NotNull(typeof(NPlayerHand).GetField("_selectedCards", NonPublicInstance));
        Assert.NotNull(typeof(NPlayerHand).GetField("_selectModeConfirmButton", NonPublicInstance));

        Assert.NotNull(typeof(NCardRewardSelectionScreen).GetField("_options", NonPublicInstance));
        Assert.NotNull(typeof(NCardRewardSelectionScreen).GetField("_extraOptions", NonPublicInstance));

        Assert.NotNull(typeof(NRewardsScreen).GetField("_rewardButtons", NonPublicInstance));
        Assert.NotNull(typeof(NRewardsScreen).GetField("_proceedButton", NonPublicInstance));

        Assert.NotNull(typeof(NChooseABundleSelectionScreen).GetField("_bundles", NonPublicInstance));
        Assert.NotNull(typeof(NChooseABundleSelectionScreen).GetField("_canSkip", NonPublicInstance));

        Assert.NotNull(typeof(NChooseARelicSelection).GetField("_relics", NonPublicInstance));

        Assert.NotNull(typeof(NCrystalSphereScreen).GetField("_entity", NonPublicInstance));
        Assert.NotNull(typeof(NCrystalSphereScreen).GetField("_proceedButton", NonPublicInstance));
        Assert.NotNull(typeof(CrystalSphereMinigame).GetField("_revealed", NonPublicInstance));
        Assert.NotNull(typeof(CrystalSphereMinigame).GetProperty("HoveredCell", NonPublicInstance | BindingFlags.Public));

        Assert.NotNull(typeof(NTreasureRoom).GetField("_chestButton", NonPublicInstance));
        Assert.NotNull(typeof(NTreasureRoom).GetField("_relicCollection", NonPublicInstance));

        Assert.NotNull(typeof(NMapScreen).GetField("_mapPointDictionary", NonPublicInstance));

        Assert.NotNull(typeof(NByrdEvolutionVfx).GetMethod("SkipToFinale", NonPublicInstance));
        Assert.NotNull(typeof(NByrdEvolutionVfx).GetMethod("CompleteAnimation", NonPublicInstance));

        Assert.NotNull(typeof(NMainMenu).GetField("_continueButton", NonPublicInstance));
        Assert.NotNull(typeof(NMainMenu).GetField("_abandonRunButton", NonPublicInstance));
        Assert.NotNull(typeof(NMainMenu).GetField("_timelineButton", NonPublicInstance));
        Assert.NotNull(typeof(NMainMenu).GetField("_settingsButton", NonPublicInstance));
        Assert.NotNull(typeof(NMainMenu).GetField("_openProfileScreenButton", NonPublicInstance));

        Assert.NotNull(typeof(NSingleplayerSubmenu).GetField("_standardButton", NonPublicInstance));
        Assert.NotNull(typeof(NSingleplayerSubmenu).GetField("_dailyButton", NonPublicInstance));
        Assert.NotNull(typeof(NSingleplayerSubmenu).GetField("_blitzButton", NonPublicInstance));
        Assert.NotNull(typeof(NSingleplayerSubmenu).GetField("_dreadButton", NonPublicInstance));
        Assert.NotNull(typeof(NSingleplayerSubmenu).GetField("_customButton", NonPublicInstance));

        Assert.NotNull(typeof(NCustomRunScreen).GetField("_gameModeDropdown", NonPublicInstance));
        Assert.NotNull(typeof(NCustomRunScreen).GetField("_modifiersList", NonPublicInstance));
        Assert.NotNull(typeof(NDreadScreen).GetField("_rotatingCharacterButton", NonPublicInstance));
        Assert.NotNull(typeof(NAscensionPanel).GetField("_maxAscension", NonPublicInstance));
        Assert.NotNull(typeof(NAscensionPanel).GetMethod(nameof(NAscensionPanel.SetAscensionLevel), BindingFlags.Instance | BindingFlags.Public));

        Assert.NotNull(typeof(NGenericPopup).GetField("_verticalPopup", NonPublicInstance));
        Assert.NotNull(typeof(NAbandonRunConfirmPopup).GetField("_verticalPopup", NonPublicInstance));
        Assert.NotNull(typeof(NEventRoom).GetField("_event", NonPublicInstance));
        Assert.NotNull(typeof(NFakeMerchant).GetProperty(nameof(NFakeMerchant.MerchantButton), BindingFlags.Instance | BindingFlags.Public));
        Assert.NotNull(typeof(NFakeMerchant).GetProperty(nameof(NFakeMerchant.Inventory), BindingFlags.Instance | BindingFlags.Public));
        Assert.NotNull(typeof(NFakeMerchant).GetField("_proceedButton", NonPublicInstance));
        Assert.NotNull(typeof(NCombatUi).GetProperty(nameof(NCombatUi.DrawPile), BindingFlags.Instance | BindingFlags.Public));
        Assert.NotNull(typeof(NCombatUi).GetProperty(nameof(NCombatUi.DiscardPile), BindingFlags.Instance | BindingFlags.Public));
        Assert.NotNull(typeof(NCombatUi).GetProperty(nameof(NCombatUi.ExhaustPile), BindingFlags.Instance | BindingFlags.Public));
        Assert.NotNull(typeof(NCardHolder).GetField("_isClickable", NonPublicInstance));
    }

    [Fact]
    public void Phase1ActionHookAndSignalApisExistWithExpectedSignatures()
    {
        Assert.NotNull(typeof(NClickableControl).GetMethod(nameof(NClickableControl.ForceClick), Type.EmptyTypes));
        Assert.NotNull(typeof(NCardHolder.SignalName).GetField("Pressed", BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(typeof(NCardGrid.SignalName).GetField("HolderPressed", BindingFlags.Public | BindingFlags.Static));

        Assert.NotNull(typeof(CardModel).GetMethod(nameof(CardModel.TryManualPlay)));
        Assert.NotNull(typeof(PotionModel).GetMethod(nameof(PotionModel.EnqueueManualUse)));
        Assert.NotNull(typeof(DiscardPotionGameAction).GetConstructors()[0]);
        Assert.NotNull(typeof(PlayCardAction).GetConstructors()[0]);
        Assert.NotNull(typeof(PlayerCmd).GetMethod(nameof(PlayerCmd.EndTurn)));

        Assert.NotNull(typeof(Hook).GetMethod(nameof(Hook.ModifyDamage)));
        Assert.NotNull(typeof(Hook).GetMethod(nameof(Hook.ModifyBlock)));
        Assert.NotNull(typeof(Hook).GetMethod(nameof(Hook.ModifyHpLost)));
        Assert.NotNull(typeof(Hook).GetMethod(nameof(Hook.ModifyEnergyCostInCombat)));

        Assert.NotNull(typeof(MonsterModel).GetMethod("GenerateMoveStateMachine", NonPublicInstance | BindingFlags.Public));
        Assert.NotNull(typeof(RunManager).GetMethod(nameof(RunManager.Abandon), Type.EmptyTypes));
        Assert.NotNull(typeof(MerchantInventory).GetProperty(nameof(MerchantInventory.BlitzEntries)));
        Assert.NotNull(typeof(ActionExecutor).GetProperty(nameof(ActionExecutor.IsRunning)));
    }
}
