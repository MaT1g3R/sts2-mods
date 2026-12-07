package protocol_test

import (
	"encoding/json"
	"os"
	"path/filepath"
	"slices"
	"testing"
)

func TestPhase2ProtocolSpecMethodsAndResources(t *testing.T) {
	raw, err := os.ReadFile(filepath.Join(protocolDir(t), "protocol.json"))
	if err != nil {
		t.Fatalf("read protocol.json: %v", err)
	}

	var spec struct {
		VerifyMCPResources []string `json:"verify_mcp_resources"`
		MCPResources       []string `json:"mcp_resources"`
		Methods            map[string]struct {
			Modes            []string `json:"modes"`
			RequiresAuth     bool     `json:"requires_auth"`
			RequiresProfile3 bool     `json:"requires_profile_3"`
		} `json:"methods"`
	}
	if err := json.Unmarshal(raw, &spec); err != nil {
		t.Fatalf("unmarshal protocol.json: %v", err)
	}

	wantVerifyMethods := []string{
		"verify/console_exec", "verify/console_list_commands", "verify/console_complete",
		"verify/setup_scenario", "verify/modify_player", "verify/modify_cards",
		"verify/modify_relics_potions", "verify/modify_powers", "verify/jump",
		"verify/combat_control", "verify/set_speed", "verify/unlock_progress",
		"verify/inspect_rng", "verify/save_snapshot", "verify/load_snapshot",
		"verify/inspect_state_full", "verify/inspect_scene_tree", "verify/read_node_property",
		"verify/ui_interact",
		"verify/inspect_mods", "verify/inspect_harmony_patches", "verify/hot_reload",
		"verify/event_trace", "verify/assert_invariants", "verify/read_bridge_errors",
	}

	for _, method := range wantVerifyMethods {
		m, ok := spec.Methods[method]
		if !ok {
			t.Fatalf("missing Phase 2 verify method %q in protocol.json", method)
		}
		if !slices.Equal(m.Modes, []string{"verify"}) {
			t.Fatalf("method %q modes=%v, want [verify]", method, m.Modes)
		}
		if !m.RequiresAuth {
			t.Fatalf("method %q requires_auth must be true", method)
		}
		if !m.RequiresProfile3 {
			t.Fatalf("method %q requires_profile_3 must be true", method)
		}
	}

	wantVerifyResources := []string{
		"sts2://dev/state/full",
		"sts2://dev/mods",
		"sts2://dev/logs/tail",
	}
	for _, uri := range wantVerifyResources {
		if !slices.Contains(spec.VerifyMCPResources, uri) {
			t.Fatalf("missing verify_mcp_resource %q in protocol.json", uri)
		}
		if slices.Contains(spec.MCPResources, uri) {
			t.Fatalf("verify resource %q must NOT appear in play mcp_resources", uri)
		}
	}
}
