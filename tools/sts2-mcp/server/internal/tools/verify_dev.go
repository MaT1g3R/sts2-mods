package tools

import (
	"context"
	"strings"

	"github.com/modelcontextprotocol/go-sdk/mcp"
	"github.com/vmservice/sts2-mcp/internal/launcher"
)

type DevConsoleExecInput struct {
	Command   string `json:"command" jsonschema:"STS2 DevConsole command line to execute (Profile 3 only)."`
	AwaitTask *bool  `json:"await_task,omitempty" jsonschema:"Await any async Task returned by the console command (default true)."`
	TimeoutMs int    `json:"timeout_ms,omitempty" jsonschema:"Timeout in milliseconds when awaiting the command task (default 10000)."`
}

type DevConsoleCompleteInput struct {
	PartialInput string `json:"partial_input,omitempty" jsonschema:"Partial DevConsole input buffer to autocomplete."`
}

type DevSetupScenarioInput struct {
	Character        string   `json:"character" jsonschema:"Character ID or entry (e.g. IRONCLAD, SILENT, REGENT, NECROBINDER, DEFECT)."`
	Mode             string   `json:"mode,omitempty" jsonschema:"Run mode: standard, daily, blitz, dread, or custom (default standard)."`
	Ascension        *int     `json:"ascension,omitempty" jsonschema:"Ascension level (defaults to 10 for dread, 0 otherwise)."`
	Seed             string   `json:"seed,omitempty" jsonschema:"Optional deterministic seed string (random if omitted)."`
	Modifiers        []string `json:"modifiers,omitempty" jsonschema:"Optional modifier IDs or entries."`
	FastMode         string   `json:"fast_mode,omitempty" jsonschema:"Optional speed setting: normal, fast, or instant."`
	UnlockAll        bool     `json:"unlock_all,omitempty" jsonschema:"Unlock all content/epochs/ascensions on Profile 3 before starting."`
	Relics           []string `json:"relics,omitempty" jsonschema:"Relic IDs/entries to grant at scenario start."`
	DeckAdd          []string `json:"deck_add,omitempty" jsonschema:"Card IDs/entries to add to the starting deck."`
	Potions          []string `json:"potions,omitempty" jsonschema:"Potion IDs/entries to procure at scenario start."`
	Gold             *int     `json:"gold,omitempty" jsonschema:"Starting gold override."`
	Hp               *int     `json:"hp,omitempty" jsonschema:"Starting HP override (raises max HP if higher)."`
	EncounterOrEvent string   `json:"encounter_or_event,omitempty" jsonschema:"Optional encounter, event, ancient, or RoomType to jump into immediately."`
	WaitForIdle      *bool    `json:"wait_for_idle,omitempty" jsonschema:"Wait for quiescence after scenario setup (default true)."`
	TimeoutMs        int      `json:"timeout_ms,omitempty" jsonschema:"Wait timeout in milliseconds (default 20000)."`
	IncludeState     *bool    `json:"include_state,omitempty" jsonschema:"Include projected game state (default true)."`
}

type DevModifyPlayerInput struct {
	GoldDelta *int  `json:"gold_delta,omitempty" jsonschema:"Signed gold delta to add or remove."`
	SetGold   *int  `json:"set_gold,omitempty" jsonschema:"Absolute gold amount to set."`
	Hp        *int  `json:"hp,omitempty" jsonschema:"Absolute current HP to set."`
	MaxHp     *int  `json:"max_hp,omitempty" jsonschema:"Absolute max HP to set."`
	Heal      *int  `json:"heal,omitempty" jsonschema:"Amount to heal."`
	Damage    *int  `json:"damage,omitempty" jsonschema:"Unpowered damage to deal to player."`
	Block     *int  `json:"block,omitempty" jsonschema:"Unpowered block to grant in combat."`
	Energy    *int  `json:"energy,omitempty" jsonschema:"Energy to add in combat."`
	Stars     *int  `json:"stars,omitempty" jsonschema:"Stars to add in combat."`
	GodMode   *bool `json:"god_mode,omitempty" jsonschema:"Enable or disable godmode (999999999 Strength/Buffer/Regen)."`
	ActionWaitInput
}

type DevModifyCardsInput struct {
	Action            string `json:"action" jsonschema:"Action: add, remove, upgrade, transform, enchant, afflict, or draw."`
	CardID            string `json:"card_id,omitempty" jsonschema:"Card ID or entry."`
	Pile              string `json:"pile,omitempty" jsonschema:"Target pile: deck, hand, draw, discard, or exhaust."`
	CardIndex         *int   `json:"card_index,omitempty" jsonschema:"Optional 0-based card index in the target pile."`
	Upgraded          *bool  `json:"upgraded,omitempty" jsonschema:"Upgrade added card(s) when action=add."`
	TargetCardID      string `json:"target_card_id,omitempty" jsonschema:"Replacement card ID for deterministic transform."`
	Enchantment       string `json:"enchantment,omitempty" jsonschema:"Enchantment ID/entry for action=enchant."`
	EnchantmentAmount *int   `json:"enchantment_amount,omitempty" jsonschema:"Enchantment amount (default 1)."`
	Affliction        string `json:"affliction,omitempty" jsonschema:"Affliction ID/entry for action=afflict."`
	AfflictionAmount  *int   `json:"affliction_amount,omitempty" jsonschema:"Affliction amount (default 1)."`
	Count             *int   `json:"count,omitempty" jsonschema:"Card count for add/draw (default 1)."`
	ActionWaitInput
}

type DevModifyRelicsPotionsInput struct {
	Action  string `json:"action" jsonschema:"Action: add_relic, remove_relic, add_potion, or remove_potion."`
	ModelID string `json:"model_id,omitempty" jsonschema:"Relic or potion ID/entry."`
	Slot    *int   `json:"slot,omitempty" jsonschema:"Optional 0-based potion slot index."`
	ActionWaitInput
}

type DevModifyPowersInput struct {
	TargetCreatureID *uint32 `json:"target_creature_id,omitempty" jsonschema:"Target creature combat_id (defaults to local player)."`
	PowerID          string  `json:"power_id" jsonschema:"Power ID or entry."`
	Amount           int     `json:"amount" jsonschema:"Power amount to apply or set."`
	Action           string  `json:"action,omitempty" jsonschema:"Action: apply, set, or remove (default apply)."`
	ActionWaitInput
}

type DevJumpInput struct {
	TargetType    string  `json:"target_type" jsonschema:"Target type: fight, event, ancient, room, act, travel, or submenu."`
	TargetID      string  `json:"target_id,omitempty" jsonschema:"Target ID, act index/entry, RoomType, or submenu name."`
	X             *int    `json:"x,omitempty" jsonschema:"Map column coordinate when target_type=travel."`
	Y             *int    `json:"y,omitempty" jsonschema:"Map row coordinate when target_type=travel."`
	AncientChoice string  `json:"ancient_choice,omitempty" jsonschema:"Optional ancient choice option substring when target_type=ancient."`
	RngSeed       *uint64 `json:"rng_seed,omitempty" jsonschema:"Optional encounter RNG seed when target_type=fight."`
	ActionWaitInput
}

type DevCombatControlInput struct {
	Action     string  `json:"action" jsonschema:"Action: kill_all_enemies, kill_enemy, win_combat, win_run, or die."`
	CreatureID *uint32 `json:"creature_id,omitempty" jsonschema:"Enemy combat_id for kill_enemy."`
	ActionWaitInput
}

type DevSetSpeedInput struct {
	FastMode string `json:"fast_mode" jsonschema:"Speed mode: normal, fast, or instant."`
}

type DevUnlockProgressInput struct {
	Scope string `json:"scope,omitempty" jsonschema:"Unlock scope on Profile 3: all, epochs, characters, or ascensions (default all)."`
}

type DevSnapshotInput struct {
	Name string `json:"name" jsonschema:"Snapshot identifier name."`
	ActionWaitInput
}

type DevSaveSnapshotInput struct {
	Name string `json:"name" jsonschema:"Snapshot identifier name."`
}

type DevInspectSceneTreeInput struct {
	RootPath     string `json:"root_path,omitempty" jsonschema:"Optional starting Godot node path (defaults to SceneTree root)."`
	TypeFilter   string `json:"type_filter,omitempty" jsonschema:"Optional C# type name substring filter (returns flat match list)."`
	NameFilter   string `json:"name_filter,omitempty" jsonschema:"Optional node name substring filter (returns flat match list)."`
	MaxDepth     *int   `json:"max_depth,omitempty" jsonschema:"Maximum traversal depth (default 12, max 64)."`
	IncludeRects *bool  `json:"include_rects,omitempty" jsonschema:"Include Control.GetGlobalRect() bounds (default true)."`
	IncludeText  *bool  `json:"include_text,omitempty" jsonschema:"Include label/input text (default true)."`
	MaxNodes     *int   `json:"max_nodes,omitempty" jsonschema:"Maximum nodes visited (default 500 unfiltered or 5000 filtered, max 15000)."`
	Detail       string `json:"detail,omitempty" jsonschema:"Node detail level: paths (path/name/type/visible_in_tree only), summary (omits full_type and global_rect unless include_rects=true), or full (default full)."`
}

type DevReadNodePropertyInput struct {
	NodePath    string   `json:"node_path" jsonschema:"Absolute Godot SceneTree node path."`
	MemberNames []string `json:"member_names" jsonschema:"C# property/field or Godot property names to read."`
}

type DevUIPosition struct {
	X float64 `json:"x" jsonschema:"Viewport X coordinate."`
	Y float64 `json:"y" jsonschema:"Viewport Y coordinate."`
}

type DevUIInteractInput struct {
	Action    string         `json:"action" jsonschema:"UI interaction: click, right_click, hover, type_text, press_key, scroll, or drop_files."`
	NodePath  string         `json:"node_path,omitempty" jsonschema:"Optional target Godot node path."`
	Position  *DevUIPosition `json:"position,omitempty" jsonschema:"Optional viewport coordinates."`
	Text      string         `json:"text,omitempty" jsonschema:"Text to enter for action=type_text."`
	Submit    *bool          `json:"submit,omitempty" jsonschema:"Emit TextSubmitted/Enter after type_text."`
	Key       string         `json:"key,omitempty" jsonschema:"Key name for action=press_key (e.g. Enter, Escape, F9, 1, a)."`
	Modifiers []string       `json:"modifiers,omitempty" jsonschema:"Optional key modifiers: ctrl, shift, alt, meta."`
	DeltaY    *int           `json:"delta_y,omitempty" jsonschema:"Scroll wheel delta (>0 up, <0 down) for action=scroll."`
	FilePaths []string       `json:"file_paths,omitempty" jsonschema:"Dropped file paths for action=drop_files."`
	ActionWaitInput
}

type DevInspectHarmonyPatchesInput struct {
	TypeFilter  string `json:"type_filter,omitempty" jsonschema:"Filter patched methods by declaring type or method substring."`
	OwnerFilter string `json:"owner_filter,omitempty" jsonschema:"Filter by Harmony patch owner ID substring."`
}

type DevHotReloadInput struct {
	ModID             string `json:"mod_id,omitempty" jsonschema:"Optional dev-mod ID to reload (reloads all dev-mods when omitted)."`
	WaitForGeneration *bool  `json:"wait_for_generation,omitempty" jsonschema:"Wait for generation bump when using reload.stamp (default true)."`
	TimeoutMs         int    `json:"timeout_ms,omitempty" jsonschema:"Timeout in milliseconds when waiting for reload (default 5000)."`
}

type DevEventTraceInput struct {
	Action  string   `json:"action,omitempty" jsonschema:"Trace action: start, poll, or stop (default poll)."`
	Filters []string `json:"filters,omitempty" jsonschema:"Optional case-insensitive event/detail substring filters when action=start."`
}

type DevAssertInvariantsInput struct {
	CheckScreenInvariants  *bool  `json:"check_screen_invariants,omitempty" jsonschema:"Run STS2 ScreenInvariants and ScreenInvariantMonitor checks (default true)."`
	AssertNoNewErrorsSince string `json:"assert_no_new_errors_since,omitempty" jsonschema:"Optional godot.log cursor from dev_read_logs; fails if new [ERROR] lines appeared."`
	SinceBridgeErrorSeq    *int64 `json:"since_bridge_error_seq,omitempty" jsonschema:"Optional bridge error sequence cursor; fails if new in-memory bridge errors appeared."`
}

func registerVerifyDevTools(server *mcp.Server, client launcher.BridgeClient, logReader *launcher.LogReader) {
	addForwardedTool[DevConsoleExecInput, DevConsoleExecOutput](server, "dev_console_exec", "Execute DevConsole Command", "[verify] Execute any STS2 DevConsole command (including mod commands) on Profile 3.", "verify/console_exec", destructiveAnnotations("Execute DevConsole Command"), client)
	addForwardedTool[EmptyInput, DevConsoleCommandsOutput](server, "dev_console_list_commands", "List DevConsole Commands", "[verify] List all registered STS2 and mod DevConsole commands.", "verify/console_list_commands", readOnlyAnnotations("List DevConsole Commands"), client)
	addForwardedTool[DevConsoleCompleteInput, DevConsoleCompleteOutput](server, "dev_console_complete", "Autocomplete DevConsole Command", "[verify] Autocomplete a partial STS2 DevConsole command or argument.", "verify/console_complete", readOnlyAnnotations("Autocomplete DevConsole Command"), client)

	addForwardedTool[DevSetupScenarioInput, ActionOutcomeOutput](server, "dev_setup_scenario", "Setup Test Scenario", "[verify] Start a deterministic Profile 3 test scenario (character, mode, seed, relics, deck, potions, gold, HP, encounter/event).", "verify/setup_scenario", actionAnnotations("Setup Test Scenario"), client)
	addForwardedTool[DevModifyPlayerInput, ActionOutcomeOutput](server, "dev_modify_player", "Modify Player Stats", "[verify] Mutate player gold, HP, max HP, block, energy, stars, or godmode on Profile 3.", "verify/modify_player", actionAnnotations("Modify Player Stats"), client)
	addForwardedTool[DevModifyCardsInput, ActionOutcomeOutput](server, "dev_modify_cards", "Modify Cards in Piles", "[verify] Add, remove, upgrade, transform, enchant, afflict, or draw cards on Profile 3.", "verify/modify_cards", actionAnnotations("Modify Cards in Piles"), client)
	addForwardedTool[DevModifyRelicsPotionsInput, ActionOutcomeOutput](server, "dev_modify_relics_potions", "Modify Relics or Potions", "[verify] Grant or remove relics and potions (including mod models) on Profile 3.", "verify/modify_relics_potions", actionAnnotations("Modify Relics or Potions"), client)
	addForwardedTool[DevModifyPowersInput, ActionOutcomeOutput](server, "dev_modify_powers", "Modify Creature Powers", "[verify] Apply, set, or remove powers on a combat creature on Profile 3.", "verify/modify_powers", actionAnnotations("Modify Creature Powers"), client)
	addForwardedTool[DevJumpInput, ActionOutcomeOutput](server, "dev_jump", "Jump to Encounter, Room, or Menu", "[verify] Jump to an encounter, event, ancient, room type, act, map coord, or main-menu submenu on Profile 3.", "verify/jump", actionAnnotations("Jump to Encounter, Room, or Menu"), client)
	addForwardedTool[DevCombatControlInput, ActionOutcomeOutput](server, "dev_combat_control", "Control Combat Outcome", "[verify] Kill enemies, win combat, win run, or die on Profile 3.", "verify/combat_control", destructiveAnnotations("Control Combat Outcome"), client)
	addForwardedTool[DevSetSpeedInput, DevSimpleOkOutput](server, "dev_set_speed", "Set Animation Speed", "[verify] Set STS2 animation speed (normal, fast, instant).", "verify/set_speed", actionAnnotations("Set Animation Speed"), client)
	addForwardedTool[DevUnlockProgressInput, DevSimpleOkOutput](server, "dev_unlock_progress", "Unlock Profile 3 Progress", "[verify] Unlock content, epochs, characters, or ascensions on Profile 3.", "verify/unlock_progress", actionAnnotations("Unlock Profile 3 Progress"), client)

	addForwardedTool[EmptyInput, DevInspectRngOutput](server, "dev_inspect_rng", "Inspect RNG & Odds", "[verify] Inspect RunState.Rng, PlayerRng, RelicGrabBag, and Odds state.", "verify/inspect_rng", readOnlyAnnotations("Inspect RNG & Odds"), client)
	addForwardedTool[DevSaveSnapshotInput, DevSaveSnapshotOutput](server, "dev_save_snapshot", "Save Run Snapshot", "[verify] Save an in-memory and temp-file SerializableRun snapshot for rapid A/B testing.", "verify/save_snapshot", actionAnnotations("Save Run Snapshot"), client)
	addForwardedTool[DevSnapshotInput, ActionOutcomeOutput](server, "dev_load_snapshot", "Load Run Snapshot", "[verify] Restore a previously saved SerializableRun snapshot non-destructively (ShouldSave=false).", "verify/load_snapshot", actionAnnotations("Load Run Snapshot"), client)

	addForwardedTool[EmptyInput, DevInspectStateFullOutput](server, "dev_inspect_state_full", "Inspect Unredacted Game State", "[verify] Inspect unredacted game state including true draw pile order, monster state machines, Crystal Sphere grid, ActionQueue, and RNG.", "verify/inspect_state_full", readOnlyAnnotations("Inspect Unredacted Game State"), client)
	addForwardedTool[DevInspectSceneTreeInput, DevSceneTreeOutput](server, "dev_inspect_scene_tree", "Inspect Godot SceneTree", "[verify] Walk Godot's SceneTree with type/name filters, detail levels, global rects, visibility, and label text.", "verify/inspect_scene_tree", readOnlyAnnotations("Inspect Godot SceneTree"), client)
	addForwardedTool[DevReadNodePropertyInput, DevReadNodePropertyOutput](server, "dev_read_node_property", "Read SceneTree Node Property", "[verify] Read C# properties/fields or Godot properties on any SceneTree node.", "verify/read_node_property", readOnlyAnnotations("Read SceneTree Node Property"), client)
	addForwardedTool[DevUIInteractInput, ActionOutcomeOutput](server, "dev_ui_interact", "Interact With UI Control", "[verify] Drive arbitrary vanilla or mod UI controls (click, right_click, hover, type_text, press_key, scroll, drop_files).", "verify/ui_interact", actionAnnotations("Interact With UI Control"), client)

	addForwardedTool[EmptyInput, DevInspectModsOutput](server, "dev_inspect_mods", "Inspect Loaded Mods & DevTools", "[verify] List ModManager mods and Sts2DevTools hot-reload generations/GC status.", "verify/inspect_mods", readOnlyAnnotations("Inspect Loaded Mods & DevTools"), client)
	addForwardedTool[DevInspectHarmonyPatchesInput, DevInspectHarmonyPatchesOutput](server, "dev_inspect_harmony_patches", "Inspect Harmony Patches", "[verify] Enumerate Harmony patched methods and prefix/postfix/transpiler owners.", "verify/inspect_harmony_patches", readOnlyAnnotations("Inspect Harmony Patches"), client)
	addForwardedTool[DevHotReloadInput, DevHotReloadOutput](server, "dev_hot_reload", "Trigger Sts2DevTools Hot Reload", "[verify] Trigger Sts2DevTools hot reload for a specific mod or all dev-mods and check for new errors.", "verify/hot_reload", destructiveAnnotations("Trigger Sts2DevTools Hot Reload"), client)
	addForwardedTool[DevEventTraceInput, DevEventTraceOutput](server, "dev_event_trace", "Trace Combat/Run Events", "[verify] Start, poll, or stop tracing CombatManager/RunManager/ActionExecutor/SaveRun events.", "verify/event_trace", actionAnnotations("Trace Combat/Run Events"), client)

	mcp.AddTool(server, &mcp.Tool{
		Name:         "dev_assert_invariants",
		Title:        "Assert Screen Invariants & Clean Logs",
		Description:  "[verify] Assert ScreenInvariants, ScreenInvariantMonitor, in-memory bridge errors, and optional godot.log error absence.",
		Annotations:  readOnlyAnnotations("Assert Screen Invariants & Clean Logs"),
		OutputSchema: outputSchemaFor[DevAssertInvariantsOutput](),
	}, func(ctx context.Context, _ *mcp.CallToolRequest, in DevAssertInvariantsInput) (*mcp.CallToolResult, map[string]any, error) {
		checkScreen := true
		if in.CheckScreenInvariants != nil {
			checkScreen = *in.CheckScreenInvariants
		}
		bridgeReq := map[string]any{
			"check_screen_invariants": checkScreen,
		}
		if in.SinceBridgeErrorSeq != nil {
			bridgeReq["since_bridge_error_seq"] = *in.SinceBridgeErrorSeq
		}

		var out map[string]any
		if err := client.Call(ctx, "verify/assert_invariants", bridgeReq, &out); err != nil {
			return nil, nil, err
		}

		if cursor := strings.TrimSpace(in.AssertNoNewErrorsSince); cursor != "" && logReader != nil {
			logRes, err := logReader.Read(launcher.LogQuery{
				SinceCursor: cursor,
				LevelFilter: "ERROR",
				MaxLines:    200,
			})
			if err != nil {
				return nil, nil, err
			}
			out["log_errors"] = logRes.Lines
			out["next_log_cursor"] = logRes.NextCursor
			if len(logRes.Lines) > 0 {
				out["passed"] = false
			}
		}

		return nil, out, nil
	})
}
