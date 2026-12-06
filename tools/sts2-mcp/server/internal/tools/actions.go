package tools

import (
	"github.com/modelcontextprotocol/go-sdk/mcp"
	"github.com/vmservice/sts2-mcp/internal/launcher"
)

type RespondModalInput struct {
	Action string `json:"action,omitempty" jsonschema:"Modal response: confirm, accept, yes, ok, cancel, no, back, or dismiss (default confirm)."`
	ActionWaitInput
}

type StartRunInput struct {
	Mode              string   `json:"mode" jsonschema:"Run mode: standard, daily, blitz, dread, or custom."`
	Character         string   `json:"character,omitempty" jsonschema:"Character ID or entry (e.g. IRONCLAD, SILENT, REGENT, NECROBINDER, DEFECT)."`
	RotatingCharacter *bool    `json:"rotating_character,omitempty" jsonschema:"Enable rotating character mode on Dread screen."`
	Ascension         *int     `json:"ascension,omitempty" jsonschema:"Ascension level to set if unlocked."`
	Seed              string   `json:"seed,omitempty" jsonschema:"Optional seed string (for seeded/custom runs)."`
	Modifiers         []string `json:"modifiers,omitempty" jsonschema:"Modifier IDs or entries for custom runs."`
	CustomBaseMode    string   `json:"custom_base_mode,omitempty" jsonschema:"Base game mode for custom runs: standard, blitz, or dread."`
	ActionWaitInput
}

type NavigateMenuInput struct {
	Target string `json:"target" jsonschema:"Destination: back, main_menu, singleplayer, standard, daily, blitz, dread, custom, compendium, timeline, settings, profile, pause, resume, deck_view, map_toggle, draw_pile, discard_pile, or exhaust_pile."`
	ActionWaitInput
}

type PlayCardInput struct {
	CardInstanceID *int    `json:"card_instance_id,omitempty" jsonschema:"Card instance_id from hand."`
	HandIndex      *int    `json:"hand_index,omitempty" jsonschema:"0-based card index in hand."`
	TargetCombatID *uint32 `json:"target_combat_id,omitempty" jsonschema:"Target creature combat_id for single-target cards."`
	ActionWaitInput
}

type UsePotionInput struct {
	SlotIndex      int     `json:"slot_index" jsonschema:"0-based potion slot index."`
	TargetCombatID *uint32 `json:"target_combat_id,omitempty" jsonschema:"Target creature combat_id for targeted potions."`
	ActionWaitInput
}

type DiscardPotionInput struct {
	SlotIndex int `json:"slot_index" jsonschema:"0-based potion slot index."`
	ActionWaitInput
}

type ChooseCombatOptionInput struct {
	OptionIndex *int   `json:"option_index,omitempty" jsonschema:"0-based card option index on NChooseACardSelectionScreen (e.g. Discovery)."`
	CardID      string `json:"card_id,omitempty" jsonschema:"Optional card ID/entry match if option_index omitted."`
	Skip        bool   `json:"skip,omitempty" jsonschema:"Skip selection if permitted by the choice screen."`
	ActionWaitInput
}

type MultiCardSelectInput struct {
	CardIndices     []int `json:"card_indices,omitempty" jsonschema:"0-based card indices to toggle/select."`
	CardInstanceIds []int `json:"card_instance_ids,omitempty" jsonschema:"Card instance_ids to toggle/select."`
	Confirm         *bool `json:"confirm,omitempty" jsonschema:"Click Confirm if manual confirmation is enabled/required (default true)."`
	ActionWaitInput
}

type ChooseMapNodeInput struct {
	Row int `json:"row" jsonschema:"Target map node row."`
	Col int `json:"col" jsonschema:"Target map node column."`
	ActionWaitInput
}

type ChooseEventOptionInput struct {
	Action      string `json:"action,omitempty" jsonschema:"Action: advance_dialogue, select_option, open_merchant, or proceed."`
	OptionIndex *int   `json:"option_index,omitempty" jsonschema:"0-based event option index."`
	ActionWaitInput
}

type CrystalSphereActionInput struct {
	Action string `json:"action" jsonschema:"Action: set_tool, click_cell, or proceed."`
	Tool   string `json:"tool,omitempty" jsonschema:"Tool when action=set_tool: big or small."`
	X      *int   `json:"x,omitempty" jsonschema:"Cell X coordinate when action=click_cell."`
	Y      *int   `json:"y,omitempty" jsonschema:"Cell Y coordinate when action=click_cell."`
	ActionWaitInput
}

type ShopActionInput struct {
	Action    string `json:"action" jsonschema:"Action: open, close, buy, remove_card, or proceed."`
	SlotIndex *int   `json:"slot_index,omitempty" jsonschema:"Shop slot index when action=buy or remove_card."`
	ActionWaitInput
}

type RestSiteActionInput struct {
	Action      string `json:"action" jsonschema:"Action: choose or proceed."`
	OptionID    string `json:"option_id,omitempty" jsonschema:"Rest site option ID (e.g. HEAL, SMITH) when action=choose."`
	OptionIndex *int   `json:"option_index,omitempty" jsonschema:"0-based rest site option index when action=choose."`
	ActionWaitInput
}

type TreasureActionInput struct {
	Action     string `json:"action" jsonschema:"Action: open_chest, pick_relic, or proceed."`
	RelicIndex *int   `json:"relic_index,omitempty" jsonschema:"0-based visible relic index when action=pick_relic."`
	ActionWaitInput
}

type ClaimRewardInput struct {
	RewardIndex       *int `json:"reward_index,omitempty" jsonschema:"0-based reward button index on NRewardsScreen."`
	LinkedOptionIndex *int `json:"linked_option_index,omitempty" jsonschema:"0-based child index inside a linked reward set."`
	ActionWaitInput
}

type SelectOverlayChoiceInput struct {
	Action           string `json:"action,omitempty" jsonschema:"Action: select, select_card, alternative, select_bundle, select_relic, skip, cancel, confirm, close, or dismiss."`
	Index            *int   `json:"index,omitempty" jsonschema:"0-based option index."`
	Indices          []int  `json:"indices,omitempty" jsonschema:"Multiple 0-based card indices for deck and simple card selection screens."`
	CardInstanceIds  []int  `json:"card_instance_ids,omitempty" jsonschema:"Card instance_ids for deck and simple card selection screens."`
	BundleIndex      *int   `json:"bundle_index,omitempty" jsonschema:"Bundle index for NChooseABundleSelectionScreen."`
	RelicIndex       *int   `json:"relic_index,omitempty" jsonschema:"Relic index for NChooseARelicSelection."`
	AlternativeIndex *int   `json:"alternative_index,omitempty" jsonschema:"Alternative button index on NCardRewardSelectionScreen."`
	ActionWaitInput
}

func registerActionTools(server *mcp.Server, client launcher.BridgeClient) {
	addForwardedTool[RespondModalInput](server, "respond_modal", "Respond to an open modal popup or Blitz/Dread mode disclaimer using real UI button clicks.", "action/respond_modal", client)
	addForwardedTool[StartRunInput](server, "start_run", "Start a singleplayer run (standard, daily, blitz, dread incl. rotating_character, or custom with seed & modifiers).", "action/start_run", client)
	addForwardedTool[ActionWaitInput](server, "continue_run", "Continue an existing saved singleplayer run from the main menu.", "action/continue_run", client)
	addForwardedTool[ActionWaitInput](server, "abandon_run", "Abandon the current active run or saved run from the main menu.", "action/abandon_run", client)
	addForwardedTool[NavigateMenuInput](server, "navigate_menu", "Navigate main menu submenus, pause menu, deck view, map overlay, or combat pile viewers.", "action/navigate_menu", client)
	addForwardedTool[ActionWaitInput](server, "close_capstone", "Close the active capstone screen (pause menu, deck view, pile viewer, etc.).", "action/close_capstone", client)
	addForwardedTool[PlayCardInput](server, "play_card", "Play a card from hand through authentic STS2 PlayCardAction queueing.", "action/play_card", client)
	addForwardedTool[UsePotionInput](server, "use_potion", "Use a potion from the belt through authentic PotionModel.EnqueueManualUse.", "action/use_potion", client)
	addForwardedTool[DiscardPotionInput](server, "discard_potion", "Discard a potion from the belt through authentic DiscardPotionGameAction.", "action/discard_potion", client)
	addForwardedTool[ActionWaitInput](server, "end_turn", "End the player's combat turn via PlayerCmd.EndTurn.", "action/end_turn", client)
	addForwardedTool[ChooseCombatOptionInput](server, "choose_combat_option", "Choose or skip a card option on NChooseACardSelectionScreen (e.g. Discovery).", "action/choose_combat_option", client)
	addForwardedTool[MultiCardSelectInput](server, "select_hand_cards", "Select cards and optionally confirm on NPlayerHand in SimpleSelect/UpgradeSelect mode.", "action/select_hand_cards", client)
	addForwardedTool[MultiCardSelectInput](server, "select_combat_pile_cards", "Select cards and confirm on NCombatPileCardSelectScreen.", "action/select_combat_pile_cards", client)
	addForwardedTool[MultiCardSelectInput](server, "select_combat_grid_cards", "Select cards and confirm on NSimpleCardSelectScreen (in or out of combat).", "action/select_combat_grid_cards", client)
	addForwardedTool[ChooseMapNodeInput](server, "choose_map_node", "Click a travelable map node at (row, col) to enter the next room.", "action/choose_map_node", client)
	addForwardedTool[ChooseEventOptionInput](server, "choose_event_option", "Advance Ancient dialogue, open Fake Merchant, select an event option, or proceed.", "action/choose_event_option", client)
	addForwardedTool[CrystalSphereActionInput](server, "crystal_sphere_action", "Interact with the Crystal Sphere minigame: set tool, click a hidden cell, or proceed.", "action/crystal_sphere", client)
	addForwardedTool[ShopActionInput](server, "shop_action", "Interact with the shop: open/close inventory, buy an item, remove a card, or proceed.", "action/shop", client)
	addForwardedTool[RestSiteActionInput](server, "rest_site_action", "Choose a rest site option or click Proceed.", "action/rest_site", client)
	addForwardedTool[TreasureActionInput](server, "treasure_action", "Open the treasure chest, pick visible relics, or click Proceed.", "action/treasure", client)
	addForwardedTool[ClaimRewardInput](server, "claim_reward", "Click a reward or linked reward option on NRewardsScreen.", "action/claim_reward", client)
	addForwardedTool[ActionWaitInput](server, "proceed_rewards", "Click Proceed/Skip on NRewardsScreen.", "action/proceed_rewards", client)
	addForwardedTool[SelectOverlayChoiceInput](server, "select_overlay_choice", "Handle card rewards (incl. alternatives), deck card/upgrade/transform/enchant screens, simple card select screens (incl. out-of-combat drafts), bundles, relics, and NByrdEvolutionVfx.", "action/select_overlay_choice", client)
}
