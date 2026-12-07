package tools

import (
	"github.com/google/jsonschema-go/jsonschema"
	"github.com/modelcontextprotocol/go-sdk/mcp"
)

func boolPtr(v bool) *bool {
	return &v
}

func readOnlyAnnotations(title string) *mcp.ToolAnnotations {
	return &mcp.ToolAnnotations{
		Title:         title,
		ReadOnlyHint:  true,
		OpenWorldHint: boolPtr(false),
	}
}

func actionAnnotations(title string) *mcp.ToolAnnotations {
	return &mcp.ToolAnnotations{
		Title:           title,
		ReadOnlyHint:    false,
		DestructiveHint: boolPtr(false),
		OpenWorldHint:   boolPtr(false),
	}
}

func destructiveAnnotations(title string) *mcp.ToolAnnotations {
	return &mcp.ToolAnnotations{
		Title:           title,
		ReadOnlyHint:    false,
		DestructiveHint: boolPtr(true),
		OpenWorldHint:   boolPtr(false),
	}
}

// outputSchemaFor derives a JSON Schema for T and clears additionalProperties restrictions so
// live mod-added fields and minimal mock payloads remain compatible at runtime.
func outputSchemaFor[T any]() *jsonschema.Schema {
	schema, err := jsonschema.For[T](nil)
	if err != nil {
		return nil
	}
	relaxAdditionalProperties(schema)
	return schema
}

func relaxAdditionalProperties(s *jsonschema.Schema) {
	if s == nil {
		return
	}
	if s.Type == "object" {
		s.AdditionalProperties = nil
	}
	for _, prop := range s.Properties {
		relaxAdditionalProperties(prop)
	}
	for _, def := range s.Defs {
		relaxAdditionalProperties(def)
	}
	relaxAdditionalProperties(s.Items)
	for _, sub := range s.AnyOf {
		relaxAdditionalProperties(sub)
	}
	for _, sub := range s.OneOf {
		relaxAdditionalProperties(sub)
	}
	for _, sub := range s.AllOf {
		relaxAdditionalProperties(sub)
	}
}

type HoverTipOutput struct {
	ID               string  `json:"id,omitempty" jsonschema:"Hover tip identifier."`
	Title            *string `json:"title,omitempty" jsonschema:"Tip title."`
	Description      string  `json:"description,omitempty" jsonschema:"Formatted tip text."`
	IsDebuff         *bool   `json:"is_debuff,omitempty" jsonschema:"Whether the tip represents a debuff."`
	CanonicalModelID *string `json:"canonical_model_id,omitempty" jsonschema:"Canonical ModelId if linked."`
}

type CardSnapshotOutput struct {
	InstanceID       *int     `json:"instance_id,omitempty" jsonschema:"Runtime card instance identifier."`
	Index            *int     `json:"index,omitempty" jsonschema:"0-based card index within the pile."`
	ID               string   `json:"id,omitempty" jsonschema:"Canonical ModelId (e.g. CARD.STRIKE_IRONCLAD)."`
	Entry            string   `json:"entry,omitempty" jsonschema:"Card entry name (e.g. STRIKE_IRONCLAD)."`
	Title            string   `json:"title,omitempty" jsonschema:"Localized card title."`
	Type             string   `json:"type,omitempty" jsonschema:"Card type (Attack, Skill, Power, Status, Curse, Quest)."`
	Rarity           string   `json:"rarity,omitempty" jsonschema:"Card rarity."`
	TargetType       string   `json:"target_type,omitempty" jsonschema:"Targeting rule (Self, AnyEnemy, AllEnemies, etc.)."`
	EnergyCost       *int     `json:"energy_cost,omitempty" jsonschema:"Current combat/card energy cost."`
	CostsX           *bool    `json:"costs_x,omitempty" jsonschema:"Whether the card costs X energy."`
	StarCost         *int     `json:"star_cost,omitempty" jsonschema:"Regent star cost (-1 when unused)."`
	UpgradeLevel     *int     `json:"upgrade_level,omitempty" jsonschema:"Card upgrade count."`
	CanPlay          *bool    `json:"can_play,omitempty" jsonschema:"Whether the card is currently playable."`
	UnplayableReason *string  `json:"unplayable_reason,omitempty" jsonschema:"Reason the card cannot be played."`
	Keywords         []string `json:"keywords,omitempty" jsonschema:"Keyword names on this card."`
	EnchantmentID    *string  `json:"enchantment_id,omitempty" jsonschema:"Applied enchantment ModelId if any."`
	AfflictionID     *string  `json:"affliction_id,omitempty" jsonschema:"Applied affliction ModelId if any."`
	Description      string   `json:"description,omitempty" jsonschema:"Rendered card description text."`
	IsSelected       *bool    `json:"is_selected,omitempty" jsonschema:"Whether currently selected in a hand/pile choice UI."`
}

type RelicSnapshotOutput struct {
	ID          string           `json:"id,omitempty" jsonschema:"Canonical relic ModelId."`
	Entry       string           `json:"entry,omitempty" jsonschema:"Relic entry name."`
	Title       string           `json:"title,omitempty" jsonschema:"Localized relic title."`
	Rarity      string           `json:"rarity,omitempty" jsonschema:"Relic rarity."`
	Status      string           `json:"status,omitempty" jsonschema:"Relic display status."`
	Counter     *int             `json:"counter,omitempty" jsonschema:"Relic counter value if applicable."`
	Description string           `json:"description,omitempty" jsonschema:"Relic description text."`
	HoverTips   []HoverTipOutput `json:"hover_tips,omitempty" jsonschema:"Relic hover tips (including mod stat tooltips)."`
}

type PotionSnapshotOutput struct {
	SlotIndex   int    `json:"slot_index,omitempty" jsonschema:"0-based potion slot index."`
	ID          string `json:"id,omitempty" jsonschema:"Canonical potion ModelId."`
	Entry       string `json:"entry,omitempty" jsonschema:"Potion entry name."`
	Title       string `json:"title,omitempty" jsonschema:"Localized potion title."`
	Rarity      string `json:"rarity,omitempty" jsonschema:"Potion rarity."`
	TargetType  string `json:"target_type,omitempty" jsonschema:"Potion target type."`
	Usage       string `json:"usage,omitempty" jsonschema:"Potion usage constraint."`
	CanUse      bool   `json:"can_use,omitempty" jsonschema:"Whether the potion can currently be used."`
	Description string `json:"description,omitempty" jsonschema:"Potion description text."`
}

type PowerSnapshotOutput struct {
	ID          string `json:"id,omitempty" jsonschema:"Canonical power ModelId."`
	Entry       string `json:"entry,omitempty" jsonschema:"Power entry name."`
	Title       string `json:"title,omitempty" jsonschema:"Localized power title."`
	Type        string `json:"type,omitempty" jsonschema:"Power type (Buff or Debuff)."`
	Amount      int    `json:"amount,omitempty" jsonschema:"Power stack amount."`
	Description string `json:"description,omitempty" jsonschema:"Power description text."`
}

type EnemyIntentOutput struct {
	IntentType   string  `json:"intent_type,omitempty" jsonschema:"Intent category (Attack, Defend, Buff, Debuff, etc.)."`
	IsHidden     bool    `json:"is_hidden,omitempty" jsonschema:"Whether intent details are hidden."`
	DamagePerHit *int    `json:"damage_per_hit,omitempty" jsonschema:"Damage per hit if Attack."`
	Repeats      *int    `json:"repeats,omitempty" jsonschema:"Hit count if multi-attack."`
	TotalDamage  *int    `json:"total_damage,omitempty" jsonschema:"Total incoming intent damage."`
	Label        *string `json:"label,omitempty" jsonschema:"Displayed intent label."`
	Title        *string `json:"title,omitempty" jsonschema:"Intent tooltip title."`
	Description  *string `json:"description,omitempty" jsonschema:"Intent tooltip description."`
}

type EnemySnapshotOutput struct {
	CombatID  uint32                `json:"combat_id,omitempty" jsonschema:"Combat entity ID used for targeting."`
	Index     int                   `json:"index,omitempty" jsonschema:"Enemy slot index."`
	MonsterID string                `json:"monster_id,omitempty" jsonschema:"Canonical MonsterModel ID."`
	Name      string                `json:"name,omitempty" jsonschema:"Localized enemy name."`
	HP        int                   `json:"hp,omitempty" jsonschema:"Current HP."`
	MaxHP     int                   `json:"max_hp,omitempty" jsonschema:"Maximum HP."`
	Block     int                   `json:"block,omitempty" jsonschema:"Current block."`
	IsAlive   bool                  `json:"is_alive,omitempty" jsonschema:"Whether the enemy is alive."`
	IsStunned bool                  `json:"is_stunned,omitempty" jsonschema:"Whether the enemy is stunned."`
	Powers    []PowerSnapshotOutput `json:"powers,omitempty" jsonschema:"Active powers on the enemy."`
	Intents   []EnemyIntentOutput   `json:"intents,omitempty" jsonschema:"Declared intents for this turn."`
}

type PlayerSnapshotOutput struct {
	CharacterID    string                  `json:"character_id,omitempty" jsonschema:"Player character ModelId."`
	CharacterTitle string                  `json:"character_title,omitempty" jsonschema:"Localized character name."`
	HP             int                     `json:"hp,omitempty" jsonschema:"Current HP."`
	MaxHP          int                     `json:"max_hp,omitempty" jsonschema:"Maximum HP."`
	Block          int                     `json:"block,omitempty" jsonschema:"Current combat block."`
	Gold           int                     `json:"gold,omitempty" jsonschema:"Current gold."`
	Energy         *int                    `json:"energy,omitempty" jsonschema:"Current energy."`
	MaxEnergy      *int                    `json:"max_energy,omitempty" jsonschema:"Maximum energy per turn."`
	Stars          *int                    `json:"stars,omitempty" jsonschema:"Current Regent stars."`
	MaxPotionSlots int                     `json:"max_potion_slots,omitempty" jsonschema:"Total potion belt slots."`
	DeckCount      int                     `json:"deck_count,omitempty" jsonschema:"Cards in master deck."`
	Relics         []RelicSnapshotOutput   `json:"relics,omitempty" jsonschema:"Player relics."`
	Potions        []*PotionSnapshotOutput `json:"potions,omitempty" jsonschema:"Potion belt slots (null when empty)."`
	Powers         []PowerSnapshotOutput   `json:"powers,omitempty" jsonschema:"Active combat powers."`
	Orbs           []map[string]any        `json:"orbs,omitempty" jsonschema:"Active Defect orbs."`
	OrbCapacity    *int                    `json:"orb_capacity,omitempty" jsonschema:"Orb slot capacity."`
}

type CombatSnapshotOutput struct {
	RoundNumber      int                   `json:"round_number,omitempty" jsonschema:"Current combat round number."`
	TurnNumber       int                   `json:"turn_number,omitempty" jsonschema:"Current combat turn number."`
	CurrentSide      string                `json:"current_side,omitempty" jsonschema:"Active combat side."`
	EncounterID      *string               `json:"encounter_id,omitempty" jsonschema:"EncounterModel ID."`
	Hand             []CardSnapshotOutput  `json:"hand,omitempty" jsonschema:"Cards currently in hand."`
	DrawPileCount    int                   `json:"draw_pile_count,omitempty" jsonschema:"Draw pile card count."`
	DrawPile         []CardSnapshotOutput  `json:"draw_pile,omitempty" jsonschema:"Draw pile (fair-play sorted in play mode)."`
	DiscardPileCount int                   `json:"discard_pile_count,omitempty" jsonschema:"Discard pile card count."`
	DiscardPile      []CardSnapshotOutput  `json:"discard_pile,omitempty" jsonschema:"Discard pile cards."`
	ExhaustPileCount int                   `json:"exhaust_pile_count,omitempty" jsonschema:"Exhaust pile card count."`
	ExhaustPile      []CardSnapshotOutput  `json:"exhaust_pile,omitempty" jsonschema:"Exhaust pile cards."`
	Enemies          []EnemySnapshotOutput `json:"enemies,omitempty" jsonschema:"Enemies in combat."`
}

type GameStateOutput struct {
	Phase           string                `json:"phase,omitempty" jsonschema:"Current coarse game phase."`
	Subphase        string                `json:"subphase,omitempty" jsonschema:"Detailed screen or subphase identifier."`
	ScreenName      *string               `json:"screen_name,omitempty" jsonschema:"Active UI screen node/type name."`
	Mode            string                `json:"mode,omitempty" jsonschema:"Active bridge mode (play or verify)."`
	IsQuiescent     *bool                 `json:"is_quiescent,omitempty" jsonschema:"Whether ActionExecutor and screen transitions are idle."`
	IsReplaySession *bool                 `json:"is_replay_session,omitempty" jsonschema:"Whether running a RunResumer replay session."`
	InRun           *bool                 `json:"in_run,omitempty" jsonschema:"Whether a run is active."`
	GameMode        *string               `json:"game_mode,omitempty" jsonschema:"Run game mode (standard, daily, blitz, dread, custom)."`
	Ascension       *int                  `json:"ascension,omitempty" jsonschema:"Run ascension level."`
	ActIndex        *int                  `json:"act_index,omitempty" jsonschema:"0-based act index."`
	ActID           *string               `json:"act_id,omitempty" jsonschema:"Current ActModel ID."`
	ActTitle        *string               `json:"act_title,omitempty" jsonschema:"Localized act title."`
	ActBossID       *string               `json:"act_boss_id,omitempty" jsonschema:"Known act boss ID."`
	ActFloor        *int                  `json:"act_floor,omitempty" jsonschema:"Current act floor number."`
	TotalFloor      *int                  `json:"total_floor,omitempty" jsonschema:"Total run floor number."`
	Modifiers       []string              `json:"modifiers,omitempty" jsonschema:"Active custom run modifier IDs."`
	Player          *PlayerSnapshotOutput `json:"player,omitempty" jsonschema:"Player stats, relics, potions, and powers."`
	Combat          *CombatSnapshotOutput `json:"combat,omitempty" jsonschema:"Combat state when in combat."`
	CombatChoice    map[string]any        `json:"combat_choice,omitempty" jsonschema:"Pending in-combat card selection prompt."`
	Overlay         map[string]any        `json:"overlay,omitempty" jsonschema:"Active overlay screen (rewards, card select, game over, etc.)."`
	Modal           map[string]any        `json:"modal,omitempty" jsonschema:"Active blocking modal dialog."`
	Map             *MapOutput            `json:"map,omitempty" jsonschema:"Act map state when available."`
	Event           map[string]any        `json:"event,omitempty" jsonschema:"Active event state."`
	Shop            map[string]any        `json:"shop,omitempty" jsonschema:"Active merchant shop state."`
	RestSite        map[string]any        `json:"rest_site,omitempty" jsonschema:"Active rest site options."`
	Treasure        map[string]any        `json:"treasure,omitempty" jsonschema:"Active treasure room state."`
	Submenu         map[string]any        `json:"submenu,omitempty" jsonschema:"Active main-menu submenu state."`
	Capstone        map[string]any        `json:"capstone,omitempty" jsonschema:"Active capstone screen state."`
}

type ActionOutcomeOutput struct {
	Ok               *bool            `json:"ok,omitempty" jsonschema:"Whether the action succeeded."`
	Action           string           `json:"action,omitempty" jsonschema:"Executed action identifier."`
	Phase            string           `json:"phase,omitempty" jsonschema:"Resulting BridgePhase after action."`
	Subphase         string           `json:"subphase,omitempty" jsonschema:"Resulting detailed subphase."`
	QuiescenceReason string           `json:"quiescence_reason,omitempty" jsonschema:"Reason waiting completed."`
	Settled          *bool            `json:"settled,omitempty" jsonschema:"Whether game reached quiescence within timeout."`
	Message          string           `json:"message,omitempty" jsonschema:"Human-readable action outcome message."`
	State            *GameStateOutput `json:"state,omitempty" jsonschema:"Projected game state when include_state is true."`
}

type DeckOutput struct {
	InRun *bool                `json:"in_run,omitempty" jsonschema:"Whether a run is active."`
	Count *int                 `json:"count,omitempty" jsonschema:"Master deck card count."`
	Cards []CardSnapshotOutput `json:"cards,omitempty" jsonschema:"Master deck cards."`
}

type CombatPilesOutput struct {
	InCombat    *bool                `json:"in_combat,omitempty" jsonschema:"Whether combat is in progress."`
	Hand        []CardSnapshotOutput `json:"hand,omitempty" jsonschema:"Hand cards."`
	DrawPile    []CardSnapshotOutput `json:"draw_pile,omitempty" jsonschema:"Draw pile cards (sorted in fair-play mode)."`
	DiscardPile []CardSnapshotOutput `json:"discard_pile,omitempty" jsonschema:"Discard pile cards."`
	ExhaustPile []CardSnapshotOutput `json:"exhaust_pile,omitempty" jsonschema:"Exhaust pile cards."`
	PlayPile    []CardSnapshotOutput `json:"play_pile,omitempty" jsonschema:"Play pile cards."`
}

type MapCoordOutput struct {
	Row int `json:"row,omitempty" jsonschema:"Map node row."`
	Col int `json:"col,omitempty" jsonschema:"Map node column."`
}

type MapOutput struct {
	IsOpen           *bool            `json:"is_open,omitempty" jsonschema:"Whether the map overlay is open."`
	IsTravelEnabled  *bool            `json:"is_travel_enabled,omitempty" jsonschema:"Whether travel to next nodes is enabled."`
	ActIndex         *int             `json:"act_index,omitempty" jsonschema:"Current act index."`
	ActID            string           `json:"act_id,omitempty" jsonschema:"Current ActModel ID."`
	BossID           *string          `json:"boss_id,omitempty" jsonschema:"Act boss ID."`
	CurrentCoord     *MapCoordOutput  `json:"current_coord,omitempty" jsonschema:"Player's current map coordinate."`
	TravelableCoords []MapCoordOutput `json:"travelable_coords,omitempty" jsonschema:"Directly reachable map coordinates."`
	Nodes            []map[string]any `json:"nodes,omitempty" jsonschema:"Map node graph entries."`
}

type RelicsAndPotionsOutput struct {
	InRun                  *bool                   `json:"in_run,omitempty" jsonschema:"Whether a run is active."`
	MaxPotionSlots         *int                    `json:"max_potion_slots,omitempty" jsonschema:"Maximum potion slots."`
	CanUseOrRemovePotions  *bool                   `json:"can_use_or_remove_potions,omitempty" jsonschema:"Whether potions may currently be used or discarded."`
	Relics                 []RelicSnapshotOutput   `json:"relics,omitempty" jsonschema:"Current relics with counters and hover_tips."`
	Potions                []*PotionSnapshotOutput `json:"potions,omitempty" jsonschema:"Current potion slots."`
}

type HoverTipsOutput struct {
	Tips []HoverTipOutput `json:"tips,omitempty" jsonschema:"Resolved hover tips."`
}

type CatalogueOutput struct {
	Category      string           `json:"category,omitempty" jsonschema:"Queried catalogue category."`
	TotalMatching *int             `json:"total_matching,omitempty" jsonschema:"Total matching entries before limit."`
	Entries       []map[string]any `json:"entries,omitempty" jsonschema:"Matching model entries shaped according to detail."`
}

type ActsAndEncountersOutput struct {
	Acts []map[string]any `json:"acts,omitempty" jsonschema:"Static ActModel encounter, boss, event, and ancient definitions."`
}

type MonsterMovesetOutput struct {
	MonsterID string           `json:"monster_id,omitempty" jsonschema:"Canonical MonsterModel ID."`
	Name      string           `json:"name,omitempty" jsonschema:"Localized monster name."`
	Initial   string           `json:"initial_state_id,omitempty" jsonschema:"Initial state machine state."`
	States    []map[string]any `json:"states,omitempty" jsonschema:"State machine move/branch states."`
}

type FormulasOutput struct {
	Damage     map[string]any `json:"damage,omitempty" jsonschema:"Hook.ModifyDamage pipeline."`
	Block      map[string]any `json:"block,omitempty" jsonschema:"Hook.ModifyBlock pipeline."`
	HpLost     map[string]any `json:"hp_lost,omitempty" jsonschema:"Hook.ModifyHpLost pipeline."`
	EnergyCost map[string]any `json:"energy_cost,omitempty" jsonschema:"Hook.ModifyEnergyCostInCombat pipeline."`
}

type CombatPreviewOutput struct {
	Ok          *bool            `json:"ok,omitempty" jsonschema:"Whether preview succeeded."`
	BaseDamage  *float64         `json:"base_damage,omitempty" jsonschema:"Initial damage."`
	FinalDamage *float64         `json:"final_damage,omitempty" jsonschema:"Computed final damage."`
	BaseBlock   *float64         `json:"base_block,omitempty" jsonschema:"Initial block."`
	FinalBlock  *float64         `json:"final_block,omitempty" jsonschema:"Computed final block."`
	BaseHpLoss  *float64         `json:"base_hp_loss,omitempty" jsonschema:"Initial HP loss."`
	FinalHpLoss *float64         `json:"final_hp_loss,omitempty" jsonschema:"Computed final HP loss."`
	Modifiers   []map[string]any `json:"modifiers,omitempty" jsonschema:"Hook modifier steps."`
}

type DevConsoleExecOutput struct {
	Ok       *bool  `json:"ok,omitempty" jsonschema:"Whether command execution succeeded."`
	Success  *bool  `json:"success,omitempty" jsonschema:"Whether the DevConsole command reported success."`
	Command  string `json:"command,omitempty" jsonschema:"Executed command line."`
	Message  string `json:"message,omitempty" jsonschema:"Console output message."`
	HasTask  *bool  `json:"has_task,omitempty" jsonschema:"Whether command returned an async Task."`
}

type DevConsoleCommandsOutput struct {
	Count    *int             `json:"count,omitempty" jsonschema:"Registered DevConsole command count."`
	Commands []map[string]any `json:"commands,omitempty" jsonschema:"Registered command definitions."`
}

type DevConsoleCompleteOutput struct {
	PartialInput string   `json:"partial_input,omitempty" jsonschema:"Input prefix completed."`
	Suggestions  []string `json:"suggestions,omitempty" jsonschema:"Completion candidates."`
}

type DevInspectRngOutput struct {
	Seed            string         `json:"seed,omitempty" jsonschema:"Active run seed string."`
	SeedNumeric     *int64         `json:"seed_numeric,omitempty" jsonschema:"Numeric RNG seed."`
	RunRng          map[string]any `json:"run_rng,omitempty" jsonschema:"Run-level RNG counters."`
	PlayerRng       map[string]any `json:"player_rng,omitempty" jsonschema:"Player RNG counters."`
	RelicGrabBag    map[string]any `json:"relic_grab_bag,omitempty" jsonschema:"Relic grab bag contents."`
	CardRarityOdds  map[string]any `json:"card_rarity_odds,omitempty" jsonschema:"Current card/potion rarity odds."`
}

type DevSaveSnapshotOutput struct {
	Ok        *bool  `json:"ok,omitempty" jsonschema:"Whether snapshot save succeeded."`
	Name      string `json:"name,omitempty" jsonschema:"Snapshot identifier name."`
	FilePath  string `json:"file_path,omitempty" jsonschema:"Saved temp snapshot file path."`
	ActIndex  *int   `json:"act_index,omitempty" jsonschema:"Snapshot act index."`
	Floor     *int   `json:"floor,omitempty" jsonschema:"Snapshot floor count."`
}

type DevInspectStateFullOutput struct {
	FairPlay    *GameStateOutput `json:"fair_play,omitempty" jsonschema:"Standard projected game state."`
	SaveManager map[string]any   `json:"save_manager,omitempty" jsonschema:"SaveManager state (should_save, profile_id, etc.)."`
	RNG         map[string]any   `json:"rng,omitempty" jsonschema:"Live RNG stream counters."`
	ActionQueue map[string]any   `json:"action_queue,omitempty" jsonschema:"Live ActionQueue/ActionExecutor state."`
	CombatFull  map[string]any   `json:"combat_full,omitempty" jsonschema:"Unredacted combat internals (true draw pile order, enemy state machines)."`
}

type DevSceneTreeOutput struct {
	RootPath     string           `json:"root_path,omitempty" jsonschema:"Traversed root SceneTree path."`
	VisitedCount *int             `json:"visited_count,omitempty" jsonschema:"Number of visited nodes."`
	Truncated    *bool            `json:"truncated,omitempty" jsonschema:"Whether traversal stopped at max_nodes."`
	Matches      []map[string]any `json:"matches,omitempty" jsonschema:"Matching nodes when type_filter or name_filter is set."`
	Tree         map[string]any   `json:"tree,omitempty" jsonschema:"Hierarchical tree snapshot when unfiltered."`
}

type DevReadNodePropertyOutput struct {
	NodePath string         `json:"node_path,omitempty" jsonschema:"Target SceneTree node path."`
	Type     string         `json:"type,omitempty" jsonschema:"Target C#/.NET full type name."`
	Values   map[string]any `json:"values,omitempty" jsonschema:"Resolved member values."`
	Errors   map[string]any `json:"errors,omitempty" jsonschema:"Per-member lookup/read errors."`
}

type DevInspectModsOutput struct {
	ModManagerState string           `json:"mod_manager_state,omitempty" jsonschema:"ModManager state."`
	Mods            []map[string]any `json:"mods,omitempty" jsonschema:"Loaded vanilla mods."`
	DevToolsLoaded  *bool            `json:"dev_tools_loaded,omitempty" jsonschema:"Whether Sts2DevTools is active."`
	DevModsRoot     *string          `json:"dev_mods_root,omitempty" jsonschema:"Path to dev-mods directory."`
	DevMods         []map[string]any `json:"dev_mods,omitempty" jsonschema:"Loaded hot-reloadable dev mods."`
	PendingGcChecks []map[string]any `json:"pending_gc_checks,omitempty" jsonschema:"Pending collectible AssemblyLoadContext GC checks."`
}

type DevInspectHarmonyPatchesOutput struct {
	Count   *int             `json:"count,omitempty" jsonschema:"Matching patched method count."`
	Methods []map[string]any `json:"methods,omitempty" jsonschema:"Patched methods and prefix/postfix/transpiler owners."`
}

type DevHotReloadOutput struct {
	Ok                 *bool            `json:"ok,omitempty" jsonschema:"Whether reload succeeded."`
	ModID              string           `json:"mod_id,omitempty" jsonschema:"Target mod ID (if single mod)."`
	PreviousGeneration *int             `json:"previous_generation,omitempty" jsonschema:"Previous dev-mod generation."`
	CurrentGeneration  *int             `json:"current_generation,omitempty" jsonschema:"Current dev-mod generation."`
	NewErrors          []map[string]any `json:"new_errors,omitempty" jsonschema:"Bridge ERROR entries logged during reload."`
}

type DevEventTraceOutput struct {
	Ok      *bool            `json:"ok,omitempty" jsonschema:"Whether trace command succeeded."`
	Active  *bool            `json:"active,omitempty" jsonschema:"Whether event tracing is active."`
	Filters []string         `json:"filters,omitempty" jsonschema:"Active trace substring filters."`
	Count   *int             `json:"count,omitempty" jsonschema:"Number of traced events returned."`
	Events  []map[string]any `json:"events,omitempty" jsonschema:"Captured Combat/Run/Action/SaveRun trace entries."`
}

type DevAssertInvariantsOutput struct {
	Passed               *bool            `json:"passed,omitempty" jsonschema:"True when all invariant and error assertions passed."`
	ScreenViolations     []string         `json:"screen_violations,omitempty" jsonschema:"STS2 ScreenInvariants violations."`
	MonitorViolation     *string          `json:"monitor_violation,omitempty" jsonschema:"Active ScreenInvariantMonitor violation."`
	LatestBridgeErrorSeq *int64           `json:"latest_bridge_error_seq,omitempty" jsonschema:"Current in-memory bridge error sequence cursor."`
	BridgeErrors         []map[string]any `json:"bridge_errors,omitempty" jsonschema:"In-memory bridge errors since cursor."`
	LogErrors            []string         `json:"log_errors,omitempty" jsonschema:"New godot.log ERROR lines since cursor."`
	NextLogCursor        string           `json:"next_log_cursor,omitempty" jsonschema:"Updated godot.log cursor."`
}

type DevSimpleOkOutput struct {
	Ok       *bool  `json:"ok,omitempty" jsonschema:"Whether operation succeeded."`
	FastMode string `json:"fast_mode,omitempty" jsonschema:"Applied FastMode setting."`
	Scope    string `json:"scope,omitempty" jsonschema:"Applied unlock scope."`
}
