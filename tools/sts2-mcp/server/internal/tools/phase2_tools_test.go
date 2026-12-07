package tools_test

import (
	"context"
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

func phase2VerifyToolsSorted() []string {
	list := []string{
		"dev_assert_invariants", "dev_combat_control", "dev_console_complete",
		"dev_console_exec", "dev_console_list_commands", "dev_event_trace",
		"dev_hot_reload", "dev_inspect_harmony_patches", "dev_inspect_mods",
		"dev_inspect_rng", "dev_inspect_scene_tree", "dev_inspect_state_full",
		"dev_jump", "dev_launch_game", "dev_load_snapshot", "dev_modify_cards",
		"dev_modify_player", "dev_modify_powers", "dev_modify_relics_potions",
		"dev_read_logs", "dev_read_node_property", "dev_restart_game",
		"dev_save_snapshot", "dev_set_speed", "dev_setup_scenario",
		"dev_shutdown_game", "dev_ui_interact", "dev_unlock_progress",
	}
	slices.Sort(list)
	return list
}

type phase2MockClient struct {
	mode               protocol.Mode
	mu                 sync.Mutex
	calls              []recordedRPCCall
	invariantsPassed   bool
	screenViolations   []string
}

func (c *phase2MockClient) ExpectedMode() protocol.Mode { return c.mode }
func (c *phase2MockClient) Close() error                { return nil }

func (c *phase2MockClient) Status(_ context.Context) (*protocol.StatusResult, error) {
	return &protocol.StatusResult{
		Connected:       true,
		ProtocolVersion: protocol.ProtocolVersion,
		BridgeVersion:   "0.1.0",
		Mode:            string(c.mode),
		Pid:             888,
		GameReady:       true,
		MainMenuReady:   true,
	}, nil
}

func (c *phase2MockClient) VerifyShutdown(_ context.Context, saveBeforeQuit bool) (*protocol.VerifyShutdownResult, error) {
	return &protocol.VerifyShutdownResult{Ok: true, Quitting: true, ProfileID: 3, SaveBeforeQuit: saveBeforeQuit}, nil
}

func (c *phase2MockClient) Call(_ context.Context, method string, params any, resultOut any) error {
	c.mu.Lock()
	c.calls = append(c.calls, recordedRPCCall{Method: method, Params: params})
	passed := c.invariantsPassed
	violations := c.screenViolations
	c.mu.Unlock()

	var payload any
	switch method {
	case "verify/assert_invariants":
		if violations == nil {
			violations = []string{}
		}
		payload = map[string]any{
			"passed":                  passed,
			"screen_violations":       violations,
			"latest_bridge_error_seq": 0,
			"bridge_errors":           []any{},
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

func TestPhase2VerifyBoundariesToolsAndResources(t *testing.T) {
	ctx := context.Background()
	verifyTools := phase2VerifyToolsSorted()
	verifyResources := []string{
		"sts2://dev/state/full",
		"sts2://dev/mods",
		"sts2://dev/logs/tail",
	}

	// Play mode must expose ZERO dev_* tools and ZERO sts2://dev/* resources.
	playClient := &phase2MockClient{mode: protocol.ModePlay}
	playSession := connectMockSession(t, protocol.ModePlay, playClient)

	playList, err := playSession.ListTools(ctx, nil)
	if err != nil {
		t.Fatalf("play ListTools: %v", err)
	}
	for _, tool := range playList.Tools {
		if strings.HasPrefix(tool.Name, "dev_") {
			t.Fatalf("play mode must NOT register %q", tool.Name)
		}
	}

	playResList, err := playSession.ListResources(ctx, nil)
	if err != nil {
		t.Fatalf("play ListResources: %v", err)
	}
	for _, r := range playResList.Resources {
		if strings.HasPrefix(r.URI, "sts2://dev/") {
			t.Fatalf("play mode must NOT expose verify resource %q", r.URI)
		}
	}

	// Verify mode must expose ALL 28 dev_* tools and ALL 3 sts2://dev/* resources.
	logPath := filepath.Join(t.TempDir(), "godot.log")
	if err := os.WriteFile(logPath, []byte("[INFO] Booted\n"), 0o644); err != nil {
		t.Fatalf("write godot.log: %v", err)
	}
	verifyClient := &phase2MockClient{mode: protocol.ModeVerify, invariantsPassed: true}
	mgr := launcher.NewManager(verifyClient, "/tmp/nonexistent-sts2", nil)
	logReader := launcher.NewLogReader(logPath)
	srv, err := tools.BuildServer(protocol.ModeVerify, verifyClient, mgr, logReader)
	if err != nil {
		t.Fatalf("BuildServer verify: %v", err)
	}
	verifySession := connectInMemory(t, srv)

	verifyList, err := verifySession.ListTools(ctx, nil)
	if err != nil {
		t.Fatalf("verify ListTools: %v", err)
	}
	var names []string
	for _, tool := range verifyList.Tools {
		names = append(names, tool.Name)
	}
	for _, want := range verifyTools {
		if !slices.Contains(names, want) {
			t.Fatalf("verify mode missing tool %q", want)
		}
	}

	verifyResList, err := verifySession.ListResources(ctx, nil)
	if err != nil {
		t.Fatalf("verify ListResources: %v", err)
	}
	var uris []string
	for _, r := range verifyResList.Resources {
		uris = append(uris, r.URI)
	}
	for _, wantURI := range verifyResources {
		if !slices.Contains(uris, wantURI) {
			t.Fatalf("verify mode missing resource %q", wantURI)
		}
		readRes, err := verifySession.ReadResource(ctx, &mcp.ReadResourceParams{URI: wantURI})
		if err != nil {
			t.Fatalf("ReadResource(%q): %v", wantURI, err)
		}
		if len(readRes.Contents) != 1 || readRes.Contents[0].MIMEType != "application/json" {
			t.Fatalf("ReadResource(%q) unexpected contents: %+v", wantURI, readRes.Contents)
		}
	}
}

func TestPhase2ToolForwardingAndHybridAssertInvariants(t *testing.T) {
	ctx := context.Background()
	logPath := filepath.Join(t.TempDir(), "godot.log")
	initialLog := "[INFO] Ready\n"
	if err := os.WriteFile(logPath, []byte(initialLog), 0o644); err != nil {
		t.Fatalf("write initial log: %v", err)
	}

	client := &phase2MockClient{mode: protocol.ModeVerify, invariantsPassed: true}
	mgr := launcher.NewManager(client, "/tmp/nonexistent-sts2", nil)
	logReader := launcher.NewLogReader(logPath)
	srv, err := tools.BuildServer(protocol.ModeVerify, client, mgr, logReader)
	if err != nil {
		t.Fatalf("BuildServer: %v", err)
	}
	session := connectInMemory(t, srv)

	forwardedCases := []struct {
		toolName   string
		args       map[string]any
		wantMethod string
	}{
		{"dev_console_exec", map[string]any{"command": "gold 50"}, "verify/console_exec"},
		{"dev_setup_scenario", map[string]any{"character": "IRONCLAD", "unlock_all": true}, "verify/setup_scenario"},
		{"dev_modify_cards", map[string]any{"action": "add", "card_id": "INFLAME"}, "verify/modify_cards"},
		{"dev_ui_interact", map[string]any{"action": "right_click", "node_path": "/root/Row"}, "verify/ui_interact"},
		{"dev_inspect_scene_tree", map[string]any{"type_filter": "NRunHistory"}, "verify/inspect_scene_tree"},
		{"dev_hot_reload", map[string]any{"mod_id": "RunResumer"}, "verify/hot_reload"},
		{"dev_event_trace", map[string]any{"action": "start"}, "verify/event_trace"},
	}

	for _, tc := range forwardedCases {
		res, err := session.CallTool(ctx, &mcp.CallToolParams{Name: tc.toolName, Arguments: tc.args})
		if err != nil || res.IsError {
			t.Fatalf("%s failed: err=%v res=%+v", tc.toolName, err, res)
		}
	}

	client.mu.Lock()
	for _, tc := range forwardedCases {
		if !slices.ContainsFunc(client.calls, func(c recordedRPCCall) bool { return c.Method == tc.wantMethod }) {
			t.Fatalf("expected RPC call %q for tool %q", tc.wantMethod, tc.toolName)
		}
	}
	client.mu.Unlock()

	// Capture cursor before error, verify hybrid dev_assert_invariants passes cleanly.
	logRes, err := session.CallTool(ctx, &mcp.CallToolParams{Name: "dev_read_logs", Arguments: map[string]any{}})
	if err != nil || logRes.IsError {
		t.Fatalf("dev_read_logs failed: %v", err)
	}
	var logOut launcher.LogResult
	if err := json.Unmarshal([]byte(logRes.Content[0].(*mcp.TextContent).Text), &logOut); err != nil {
		t.Fatalf("unmarshal logOut: %v", err)
	}

	cleanInv, err := session.CallTool(ctx, &mcp.CallToolParams{
		Name:      "dev_assert_invariants",
		Arguments: map[string]any{"assert_no_new_errors_since": logOut.NextCursor},
	})
	if err != nil || cleanInv.IsError {
		t.Fatalf("clean dev_assert_invariants failed: %v", err)
	}
	var invMap map[string]any
	if err := json.Unmarshal([]byte(cleanInv.Content[0].(*mcp.TextContent).Text), &invMap); err != nil {
		t.Fatalf("unmarshal cleanInv: %v", err)
	}
	if passed, _ := invMap["passed"].(bool); !passed {
		t.Fatalf("expected passed=true, got %+v", invMap)
	}

	// Append an [ERROR] line to godot.log and verify dev_assert_invariants fails!
	f, err := os.OpenFile(logPath, os.O_APPEND|os.O_WRONLY, 0o644)
	if err != nil {
		t.Fatalf("open log: %v", err)
	}
	_, _ = f.WriteString("[ERROR] Unhandled test exception\n")
	_ = f.Close()

	dirtyInv, err := session.CallTool(ctx, &mcp.CallToolParams{
		Name:      "dev_assert_invariants",
		Arguments: map[string]any{"assert_no_new_errors_since": logOut.NextCursor},
	})
	if err != nil || dirtyInv.IsError {
		t.Fatalf("dirty dev_assert_invariants call failed: %v", err)
	}
	var dirtyMap map[string]any
	if err := json.Unmarshal([]byte(dirtyInv.Content[0].(*mcp.TextContent).Text), &dirtyMap); err != nil {
		t.Fatalf("unmarshal dirtyInv: %v", err)
	}
	if passed, _ := dirtyMap["passed"].(bool); passed {
		t.Fatalf("expected passed=false after [ERROR] appeared in godot.log, got %+v", dirtyMap)
	}
}
