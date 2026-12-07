package tools_test

import (
	"context"
	"path/filepath"
	"strings"
	"testing"

	"github.com/modelcontextprotocol/go-sdk/mcp"
	"github.com/vmservice/sts2-mcp/internal/protocol"
)

func TestBestPracticesToolMetadataSchemasAndAnnotations(t *testing.T) {
	ctx := context.Background()

	expectedReadOnly := map[string]bool{
		"get_connection_status":       true,
		"get_game_state":              true,
		"wait_for_state":              true,
		"get_deck":                    true,
		"get_combat_piles":            true,
		"get_map":                     true,
		"get_relics_and_potions":      true,
		"get_hover_tips":              true,
		"lookup_catalogue":            true,
		"lookup_acts_and_encounters":  true,
		"lookup_monster_moveset":      true,
		"get_game_formulas":           true,
		"preview_combat_calculation":  true,
		"dev_read_logs":               true,
		"dev_console_list_commands":   true,
		"dev_console_complete":        true,
		"dev_inspect_rng":             true,
		"dev_inspect_state_full":      true,
		"dev_inspect_scene_tree":      true,
		"dev_read_node_property":      true,
		"dev_inspect_mods":            true,
		"dev_inspect_harmony_patches": true,
		"dev_assert_invariants":       true,
	}

	expectedDestructive := map[string]bool{
		"abandon_run":       true,
		"discard_potion":    true,
		"dev_shutdown_game": true,
		"dev_restart_game":  true,
		"dev_combat_control": true,
		"dev_console_exec":  true,
		"dev_hot_reload":    true,
	}

	for _, mode := range []protocol.Mode{protocol.ModePlay, protocol.ModeVerify} {
		client := &phase2MockClient{mode: mode, invariantsPassed: true}
		session := connectMockSession(t, mode, client)

		initRes := session.InitializeResult()
		if initRes == nil {
			t.Fatalf("%s: expected non-nil InitializeResult", mode)
		}
		if strings.TrimSpace(initRes.Instructions) == "" {
			t.Fatalf("%s: expected non-empty server instructions", mode)
		}
		if initRes.Capabilities == nil || initRes.Capabilities.Tools == nil || initRes.Capabilities.Tools.ListChanged {
			t.Fatalf("%s: expected tools capability with ListChanged=false, got %+v", mode, initRes.Capabilities)
		}
		if initRes.Capabilities.Resources == nil || initRes.Capabilities.Resources.ListChanged {
			t.Fatalf("%s: expected resources capability with ListChanged=false, got %+v", mode, initRes.Capabilities)
		}

		listRes, err := session.ListTools(ctx, nil)
		if err != nil {
			t.Fatalf("%s ListTools: %v", mode, err)
		}
		if listRes.TTLMs <= 0 || listRes.CacheScope != "private" {
			t.Fatalf("%s: expected positive TTLMs and private cacheScope on ListTools, got ttlMs=%d cacheScope=%q", mode, listRes.TTLMs, listRes.CacheScope)
		}

		for _, tool := range listRes.Tools {
			if strings.TrimSpace(tool.Title) == "" {
				t.Errorf("%s tool %q missing Title", mode, tool.Name)
			}
			if tool.Annotations == nil {
				t.Errorf("%s tool %q missing Annotations", mode, tool.Name)
				continue
			}
			if tool.Annotations.OpenWorldHint == nil || *tool.Annotations.OpenWorldHint {
				t.Errorf("%s tool %q should set OpenWorldHint=false", mode, tool.Name)
			}

			wantReadOnly := expectedReadOnly[tool.Name]
			if tool.Annotations.ReadOnlyHint != wantReadOnly {
				t.Errorf("%s tool %q ReadOnlyHint=%v, want %v", mode, tool.Name, tool.Annotations.ReadOnlyHint, wantReadOnly)
			}
			if !wantReadOnly {
				wantDestructive := expectedDestructive[tool.Name]
				if tool.Annotations.DestructiveHint == nil || *tool.Annotations.DestructiveHint != wantDestructive {
					t.Errorf("%s tool %q DestructiveHint=%v, want %v", mode, tool.Name, tool.Annotations.DestructiveHint, wantDestructive)
				}
			}

			if tool.Name != "capture_screenshot" && tool.OutputSchema == nil {
				t.Errorf("%s tool %q missing OutputSchema", mode, tool.Name)
			}
		}
	}
}

func TestBestPracticesResourceCachingAndScreenshotDefault(t *testing.T) {
	ctx := context.Background()
	mockClient := &phase1MockClient{mode: protocol.ModePlay}
	session := connectMockSession(t, protocol.ModePlay, mockClient)

	knowledgeRes, err := session.ReadResource(ctx, &mcp.ReadResourceParams{URI: "sts2://knowledge/formulas"})
	if err != nil {
		t.Fatalf("read static knowledge resource: %v", err)
	}
	if knowledgeRes.TTLMs <= 0 || knowledgeRes.CacheScope != "private" {
		t.Fatalf("expected positive TTLMs and private scope on static knowledge resource, got ttlMs=%d cacheScope=%q", knowledgeRes.TTLMs, knowledgeRes.CacheScope)
	}

	dynamicRes, err := session.ReadResource(ctx, &mcp.ReadResourceParams{URI: "sts2://state/current"})
	if err != nil {
		t.Fatalf("read dynamic state resource: %v", err)
	}
	if dynamicRes.TTLMs != 0 || dynamicRes.CacheScope != "private" {
		t.Fatalf("expected TTLMs=0 and private scope on dynamic state resource, got ttlMs=%d cacheScope=%q", dynamicRes.TTLMs, dynamicRes.CacheScope)
	}

	outFile := filepath.Join(t.TempDir(), "omits-base64.png")
	shotRes, err := session.CallTool(ctx, &mcp.CallToolParams{
		Name:      "capture_screenshot",
		Arguments: map[string]any{"output_path": outFile},
	})
	if err != nil || shotRes.IsError {
		t.Fatalf("capture_screenshot(output_path) failed: err=%v, res=%+v", err, shotRes)
	}
	for _, c := range shotRes.Content {
		if _, isImg := c.(*mcp.ImageContent); isImg {
			t.Fatalf("expected ImageContent to be omitted by default when output_path is set")
		}
	}
}
