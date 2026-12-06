package protocol_test

import (
	"encoding/json"
	"os"
	"path/filepath"
	"slices"
	"testing"

	"github.com/vmservice/sts2-mcp/internal/protocol"
)

func TestPhase1ProtocolSpecMethodsAndResources(t *testing.T) {
	raw, err := os.ReadFile(filepath.Join(protocolDir(t), "protocol.json"))
	if err != nil {
		t.Fatalf("read protocol.json: %v", err)
	}

	var spec struct {
		ErrorCodes   map[string]int `json:"error_codes"`
		MCPResources []string       `json:"mcp_resources"`
		Methods      map[string]struct {
			Modes            []string `json:"modes"`
			RequiresAuth     bool     `json:"requires_auth"`
			RequiresProfile3 bool     `json:"requires_profile_3"`
		} `json:"methods"`
	}
	if err := json.Unmarshal(raw, &spec); err != nil {
		t.Fatalf("unmarshal protocol.json: %v", err)
	}

	if spec.ErrorCodes["ERR_INVALID_ACTION"] != protocol.CodeInvalidAction {
		t.Fatalf("ERR_INVALID_ACTION=%d, want %d", spec.ErrorCodes["ERR_INVALID_ACTION"], protocol.CodeInvalidAction)
	}

	wantMethods := []string{
		"state/get", "state/wait", "state/deck", "state/combat_piles",
		"state/map", "state/relics_potions", "state/hover_tips", "state/screenshot",
		"knowledge/catalogue", "knowledge/acts", "knowledge/monster_moveset",
		"knowledge/formulas", "knowledge/preview_combat",
		"action/respond_modal", "action/start_run", "action/continue_run",
		"action/abandon_run", "action/navigate_menu", "action/close_capstone",
		"action/play_card", "action/use_potion", "action/discard_potion", "action/end_turn",
		"action/choose_combat_option", "action/select_hand_cards",
		"action/select_combat_pile_cards", "action/select_combat_grid_cards",
		"action/choose_map_node", "action/choose_event_option", "action/crystal_sphere",
		"action/shop", "action/rest_site", "action/treasure",
		"action/claim_reward", "action/proceed_rewards", "action/select_overlay_choice",
	}

	for _, method := range wantMethods {
		m, ok := spec.Methods[method]
		if !ok {
			t.Fatalf("missing Phase 1 method %q in protocol.json", method)
		}
		if !slices.Equal(m.Modes, []string{"play", "verify"}) {
			t.Fatalf("method %q modes=%v, want [play verify]", method, m.Modes)
		}
		if !m.RequiresAuth {
			t.Fatalf("method %q requires_auth must be true", method)
		}
		if m.RequiresProfile3 {
			t.Fatalf("method %q requires_profile_3 must be false", method)
		}
	}

	wantResources := []string{
		"sts2://state/current",
		"sts2://state/combat",
		"sts2://state/map",
		"sts2://state/deck",
		"sts2://knowledge/formulas",
		"sts2://knowledge/acts",
	}
	for _, uri := range wantResources {
		if !slices.Contains(spec.MCPResources, uri) {
			t.Fatalf("missing mcp_resource %q in protocol.json", uri)
		}
	}
}
