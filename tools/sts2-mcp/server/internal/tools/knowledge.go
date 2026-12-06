package tools

import (
	"github.com/modelcontextprotocol/go-sdk/mcp"
	"github.com/vmservice/sts2-mcp/internal/launcher"
)

type LookupCatalogueInput struct {
	Category        string `json:"category" jsonschema:"Catalogue category: cards, powers, relics, potions, enchantments, afflictions, orbs, characters, modifiers, events, or ancients."`
	ID              string `json:"id,omitempty" jsonschema:"Optional exact ModelId or entry name filter."`
	Query           string `json:"query,omitempty" jsonschema:"Optional case-insensitive substring search across ID and localized title."`
	IncludeUpgraded bool   `json:"include_upgraded,omitempty" jsonschema:"For cards, include upgraded title, energy cost, keywords, and description."`
	Limit           int    `json:"limit,omitempty" jsonschema:"Maximum entries to return (default 100, max 500)."`
}

type LookupActsInput struct {
	ActID       string `json:"act_id,omitempty" jsonschema:"Optional Act ID or entry filter."`
	EncounterID string `json:"encounter_id,omitempty" jsonschema:"Optional Encounter ID or entry filter."`
}

type LookupMonsterMovesetInput struct {
	MonsterID string `json:"monster_id" jsonschema:"Monster ID or entry name (reads canonical GenerateMoveStateMachine without live RNG)."`
}

type PreviewCombatCalculationInput struct {
	CardInstanceID *int     `json:"card_instance_id,omitempty" jsonschema:"Optional live hand/pile card instance_id."`
	CardID         string   `json:"card_id,omitempty" jsonschema:"Optional canonical card ID or entry to simulate."`
	Upgraded       bool     `json:"upgraded,omitempty" jsonschema:"Simulate upgraded form when resolving card_id."`
	TargetCombatID *uint32  `json:"target_combat_id,omitempty" jsonschema:"Target creature combat_id (defaults to first hittable enemy)."`
	DealerCombatID *uint32  `json:"dealer_combat_id,omitempty" jsonschema:"Dealer creature combat_id (defaults to local player)."`
	BaseDamage     *float64 `json:"base_damage,omitempty" jsonschema:"Optional base damage override."`
	BaseBlock      *float64 `json:"base_block,omitempty" jsonschema:"Optional base block override."`
	BaseHpLoss     *float64 `json:"base_hp_loss,omitempty" jsonschema:"Optional base HP loss amount to evaluate through Hook.ModifyHpLost."`
	ValueProp      string   `json:"value_prop,omitempty" jsonschema:"ValueProp flags (default Move; e.g. Move, Unpowered, Unblockable)."`
}

func registerKnowledgeTools(server *mcp.Server, client launcher.BridgeClient) {
	addForwardedTool[LookupCatalogueInput](server, "lookup_catalogue", "Query all STS2 ModelDb entries (cards incl. upgraded, powers, relics, potions, enchantments, afflictions, orbs, characters, modifiers, events, ancients) including loaded mods.", "knowledge/catalogue", client)
	addForwardedTool[LookupActsInput](server, "lookup_acts_and_encounters", "Inspect static ActModel weak/regular/elite/boss encounter pools, events, and ancients.", "knowledge/acts", client)
	addForwardedTool[LookupMonsterMovesetInput](server, "lookup_monster_moveset", "Inspect canonical monster state machine states, intents, cooldowns, and branch weights without touching live RNG.", "knowledge/monster_moveset", client)
	addForwardedTool[EmptyInput](server, "get_game_formulas", "Get the exact STS2 Hook pipelines for damage, block, HP loss, and combat energy cost.", "knowledge/formulas", client)
	addForwardedTool[PreviewCombatCalculationInput](server, "preview_combat_calculation", "Run a read-only live combat calculation preview through STS2 Hook pipelines with per-modifier step breakdown.", "knowledge/preview_combat", client)
}
