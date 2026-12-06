package tools_test

import (
	"context"
	"encoding/base64"
	"encoding/json"
	"os"
	"path/filepath"
	"slices"
	"strings"
	"sync"
	"testing"

	"github.com/modelcontextprotocol/go-sdk/mcp"
	"github.com/vmservice/sts2-mcp/internal/launcher"
	"github.com/vmservice/sts2-mcp/internal/protocol"
	"github.com/vmservice/sts2-mcp/internal/tools"
)

type recordedRPCCall struct {
	Method string
	Params any
}

type phase1MockClient struct {
	mode  protocol.Mode
	mu    sync.Mutex
	calls []recordedRPCCall
}

func (c *phase1MockClient) ExpectedMode() protocol.Mode { return c.mode }
func (c *phase1MockClient) Close() error                { return nil }

func (c *phase1MockClient) Status(_ context.Context) (*protocol.StatusResult, error) {
	return &protocol.StatusResult{
		Connected:               true,
		ProtocolVersion:         protocol.ProtocolVersion,
		BridgeVersion:           "0.1.0",
		Mode:                    string(c.mode),
		Pid:                     777,
		GameReady:               true,
		MainMenuReady:           true,
		DeferredStartupComplete: true,
	}, nil
}

func (c *phase1MockClient) VerifyShutdown(_ context.Context, saveBeforeQuit bool) (*protocol.VerifyShutdownResult, error) {
	return &protocol.VerifyShutdownResult{Ok: true, Quitting: true, ProfileID: 3, SaveBeforeQuit: saveBeforeQuit}, nil
}

func (c *phase1MockClient) Call(_ context.Context, method string, params any, resultOut any) error {
	c.mu.Lock()
	c.calls = append(c.calls, recordedRPCCall{Method: method, Params: params})
	c.mu.Unlock()

	var payload any
	switch method {
	case "state/screenshot":
		// Minimal valid 1x1 PNG bytes encoded as base64.
		pngBytes := []byte{0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A}
		payload = map[string]any{
			"width":       1280,
			"height":      720,
			"mime_type":   "image/png",
			"data_base64": base64.StdEncoding.EncodeToString(pngBytes),
		}
	case "knowledge/formulas":
		payload = map[string]any{
			"damage": map[string]any{"source_hook": "Hook.ModifyDamage"},
		}
	default:
		payload = map[string]any{
			"ok":     true,
			"method": method,
		}
	}

	raw, err := json.Marshal(payload)
	if err != nil {
		return err
	}
	if resultOut != nil {
		return json.Unmarshal(raw, resultOut)
	}
	return nil
}

func connectMockSession(t *testing.T, mode protocol.Mode, client launcher.BridgeClient) *mcp.ClientSession {
	t.Helper()
	var mgr *launcher.Manager
	var logs *launcher.LogReader
	if mode == protocol.ModeVerify {
		mgr = launcher.NewManager(client, "/tmp/nonexistent-sts2-dir", nil)
		logs = launcher.NewLogReader(t.TempDir())
	}
	srv, err := tools.BuildServer(mode, client, mgr, logs)
	if err != nil {
		t.Fatalf("BuildServer: %v", err)
	}
	return connectInMemory(t, srv)
}

func phase1FairPlayToolsSorted() []string {
	list := []string{
		"abandon_run", "capture_screenshot", "choose_combat_option", "choose_event_option",
		"choose_map_node", "claim_reward", "close_capstone", "continue_run", "crystal_sphere_action",
		"discard_potion", "end_turn", "get_combat_piles", "get_connection_status", "get_deck",
		"get_game_formulas", "get_game_state", "get_hover_tips", "get_map", "get_relics_and_potions",
		"lookup_acts_and_encounters", "lookup_catalogue", "lookup_monster_moveset", "navigate_menu",
		"play_card", "preview_combat_calculation", "proceed_rewards", "respond_modal",
		"rest_site_action", "select_combat_grid_cards", "select_combat_pile_cards",
		"select_hand_cards", "select_overlay_choice", "shop_action", "start_run",
		"treasure_action", "use_potion", "wait_for_state",
	}
	slices.Sort(list)
	return list
}

func TestPhase1ToolsAndResourcesParityAndBoundaries(t *testing.T) {
	expectedPlayTools := phase1FairPlayToolsSorted()

	expectedVerifyOnly := []string{
		"dev_read_logs", "dev_launch_game", "dev_shutdown_game", "dev_restart_game",
	}

	expectedResources := []string{
		"sts2://state/current",
		"sts2://state/combat",
		"sts2://state/map",
		"sts2://state/deck",
		"sts2://knowledge/formulas",
		"sts2://knowledge/acts",
	}

	for _, mode := range []protocol.Mode{protocol.ModePlay, protocol.ModeVerify} {
		client := &phase1MockClient{mode: mode}
		session := connectMockSession(t, mode, client)
		ctx := context.Background()

		toolsRes, err := session.ListTools(ctx, nil)
		if err != nil {
			t.Fatalf("%s ListTools: %v", mode, err)
		}
		var names []string
		for _, tool := range toolsRes.Tools {
			names = append(names, tool.Name)
		}

		for _, want := range expectedPlayTools {
			if !slices.Contains(names, want) {
				t.Fatalf("%s mode missing tool %q", mode, want)
			}
		}

		for _, verifyTool := range expectedVerifyOnly {
			has := slices.Contains(names, verifyTool)
			if mode == protocol.ModePlay && has {
				t.Fatalf("play mode must NOT register verify-only tool %q", verifyTool)
			}
			if mode == protocol.ModeVerify && !has {
				t.Fatalf("verify mode missing tool %q", verifyTool)
			}
		}

		resList, err := session.ListResources(ctx, nil)
		if err != nil {
			t.Fatalf("%s ListResources: %v", mode, err)
		}
		var uris []string
		for _, r := range resList.Resources {
			uris = append(uris, r.URI)
		}
		for _, wantURI := range expectedResources {
			if !slices.Contains(uris, wantURI) {
				t.Fatalf("%s mode missing MCP resource %q (got %v)", mode, wantURI, uris)
			}
			readRes, err := session.ReadResource(ctx, &mcp.ReadResourceParams{URI: wantURI})
			if err != nil {
				t.Fatalf("%s ReadResource(%q): %v", mode, wantURI, err)
			}
			if len(readRes.Contents) != 1 || readRes.Contents[0].MIMEType != "application/json" {
				t.Fatalf("%s ReadResource(%q) unexpected contents: %+v", mode, wantURI, readRes.Contents)
			}
		}
	}
}

func TestScreenshotNodePathBoundaryAndToolForwarding(t *testing.T) {
	playClient := &phase1MockClient{mode: protocol.ModePlay}
	playSession := connectMockSession(t, protocol.ModePlay, playClient)
	ctx := context.Background()

	// node_path must be rejected in play mode.
	badShot, err := playSession.CallTool(ctx, &mcp.CallToolParams{
		Name:      "capture_screenshot",
		Arguments: map[string]any{"node_path": "/root/Game"},
	})
	if err == nil && (badShot == nil || !badShot.IsError) {
		t.Fatalf("expected capture_screenshot(node_path) in play mode to fail cleanly")
	}

	// Full viewport screenshot succeeds in play mode and returns ImageContent.
	goodShot, err := playSession.CallTool(ctx, &mcp.CallToolParams{
		Name:      "capture_screenshot",
		Arguments: map[string]any{},
	})
	if err != nil || goodShot.IsError {
		t.Fatalf("capture_screenshot in play mode failed: err=%v, res=%+v", err, goodShot)
	}
	var sawImage bool
	for _, content := range goodShot.Content {
		if img, ok := content.(*mcp.ImageContent); ok {
			sawImage = img.MIMEType == "image/png" && len(img.Data) > 0
		}
	}
	if !sawImage {
		t.Fatalf("expected PNG ImageContent from capture_screenshot")
	}

	// Full viewport screenshot with output_path + return_base64=false writes PNG to disk and omits ImageContent.
	outFile := filepath.Join(t.TempDir(), "nested", "shot.png")
	fileShot, err := playSession.CallTool(ctx, &mcp.CallToolParams{
		Name: "capture_screenshot",
		Arguments: map[string]any{
			"output_path":   outFile,
			"return_base64": false,
		},
	})
	if err != nil || fileShot.IsError {
		t.Fatalf("capture_screenshot with output_path failed: err=%v, res=%+v", err, fileShot)
	}
	diskBytes, err := os.ReadFile(outFile)
	if err != nil || len(diskBytes) == 0 {
		t.Fatalf("expected PNG written to %s, err=%v", outFile, err)
	}
	var sawFileMeta bool
	for _, content := range fileShot.Content {
		if _, isImg := content.(*mcp.ImageContent); isImg {
			t.Fatalf("expected ImageContent to be omitted when return_base64=false")
		}
		if txt, isTxt := content.(*mcp.TextContent); isTxt && strings.Contains(txt.Text, outFile) {
			sawFileMeta = true
		}
	}
	if !sawFileMeta {
		t.Fatalf("expected metadata text to contain output_path %q, got %+v", outFile, fileShot.Content)
	}

	// Verify mode allows node_path.
	verifyClient := &phase1MockClient{mode: protocol.ModeVerify}
	verifySession := connectMockSession(t, protocol.ModeVerify, verifyClient)
	verifyShot, err := verifySession.CallTool(ctx, &mcp.CallToolParams{
		Name:      "capture_screenshot",
		Arguments: map[string]any{"node_path": "/root/Game/UI"},
	})
	if err != nil || verifyShot.IsError {
		t.Fatalf("capture_screenshot with node_path in verify mode failed: err=%v, res=%+v", err, verifyShot)
	}

	// Action forwarding smoke check.
	playCardRes, err := playSession.CallTool(ctx, &mcp.CallToolParams{
		Name: "play_card",
		Arguments: map[string]any{
			"hand_index":       0,
			"target_combat_id": 2,
			"wait_for_idle":    true,
			"timeout_ms":       5000,
			"include_state":    true,
		},
	})
	if err != nil || playCardRes.IsError {
		t.Fatalf("play_card failed: err=%v, res=%+v", err, playCardRes)
	}

	playClient.mu.Lock()
	defer playClient.mu.Unlock()
	if !slices.ContainsFunc(playClient.calls, func(c recordedRPCCall) bool {
		return strings.EqualFold(c.Method, "action/play_card")
	}) {
		t.Fatalf("expected action/play_card RPC call, got %+v", playClient.calls)
	}
}
