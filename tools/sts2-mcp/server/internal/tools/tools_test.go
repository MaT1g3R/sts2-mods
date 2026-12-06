package tools_test

import (
	"context"
	"encoding/json"
	"os"
	"path/filepath"
	"slices"
	"testing"

	"github.com/modelcontextprotocol/go-sdk/mcp"
	"github.com/vmservice/sts2-mcp/internal/launcher"
	"github.com/vmservice/sts2-mcp/internal/protocol"
	"github.com/vmservice/sts2-mcp/internal/tools"
)

type stubClient struct {
	mode      protocol.Mode
	connected bool
	profileID int
}

func (c *stubClient) ExpectedMode() protocol.Mode { return c.mode }
func (c *stubClient) Close() error                { return nil }
func (c *stubClient) Call(_ context.Context, _ string, _ any, _ any) error { return nil }
func (c *stubClient) Status(_ context.Context) (*protocol.StatusResult, error) {
	if !c.connected {
		return nil, os.ErrNotExist
	}
	p := c.profileID
	return &protocol.StatusResult{
		Connected:               true,
		ProtocolVersion:         protocol.ProtocolVersion,
		BridgeVersion:           "0.1.0",
		Mode:                    string(c.mode),
		Pid:                     5555,
		ModManagerState:         "Initialized",
		GameReady:               true,
		MainMenuReady:           true,
		DeferredStartupComplete: true,
		ProfileInitialized:      true,
		ProfileID:               &p,
	}, nil
}
func (c *stubClient) VerifyShutdown(_ context.Context, saveBeforeQuit bool) (*protocol.VerifyShutdownResult, error) {
	c.connected = false
	return &protocol.VerifyShutdownResult{
		Ok:             true,
		Quitting:       true,
		ProfileID:      c.profileID,
		SaveBeforeQuit: saveBeforeQuit,
	}, nil
}

func connectInMemory(t *testing.T, server *mcp.Server) *mcp.ClientSession {
	t.Helper()
	ct, st := mcp.NewInMemoryTransports()
	ctx := context.Background()

	go func() {
		_ = server.Run(ctx, st)
	}()

	client := mcp.NewClient(&mcp.Implementation{Name: "test-client", Version: "0.1.0"}, nil)
	session, err := client.Connect(ctx, ct, nil)
	if err != nil {
		t.Fatalf("client.Connect: %v", err)
	}
	t.Cleanup(func() { _ = session.Close() })
	return session
}

func TestPlayModeExposesOnlyFairPlayTools(t *testing.T) {
	client := &stubClient{mode: protocol.ModePlay, connected: true, profileID: 1}
	mgr := launcher.NewManager(client, "", nil)
	logReader := launcher.NewLogReader(filepath.Join(t.TempDir(), "godot.log"))

	server, err := tools.BuildServer(protocol.ModePlay, client, mgr, logReader)
	if err != nil {
		t.Fatalf("BuildServer: %v", err)
	}

	session := connectInMemory(t, server)
	listRes, err := session.ListTools(context.Background(), nil)
	if err != nil {
		t.Fatalf("ListTools: %v", err)
	}

	names := make([]string, 0, len(listRes.Tools))
	for _, tool := range listRes.Tools {
		names = append(names, tool.Name)
	}

	slices.Sort(names)

	want := phase1FairPlayToolsSorted()
	if !slices.Equal(names, want) {
		t.Fatalf("play mode tools=%v, want %v", names, want)
	}

	callRes, err := session.CallTool(context.Background(), &mcp.CallToolParams{
		Name:      "get_connection_status",
		Arguments: map[string]any{},
	})
	if err != nil {
		t.Fatalf("CallTool(get_connection_status): %v", err)
	}
	if callRes.IsError {
		t.Fatalf("unexpected tool error: %+v", callRes)
	}

	tc, ok := callRes.Content[0].(*mcp.TextContent)
	if !ok {
		t.Fatalf("expected TextContent, got %T", callRes.Content[0])
	}
	var out tools.ConnectionStatusOutput
	if err := json.Unmarshal([]byte(tc.Text), &out); err != nil {
		t.Fatalf("unmarshal status output: %v", err)
	}
	if !out.Connected || !out.ModeMatch || out.ServerMode != "play" || out.Bridge == nil || out.Bridge.Pid != 5555 {
		t.Fatalf("unexpected ConnectionStatusOutput: %+v", out)
	}
}

func TestVerifyModeExposesLifecycleAndLogTools(t *testing.T) {
	logPath := filepath.Join(t.TempDir(), "godot.log")
	if err := os.WriteFile(logPath, []byte("[INFO] Ready\n[ERROR] Sample\n"), 0o644); err != nil {
		t.Fatalf("write log: %v", err)
	}

	client := &stubClient{mode: protocol.ModeVerify, connected: true, profileID: 3}
	mgr := launcher.NewManager(client, "", nil)
	logReader := launcher.NewLogReader(logPath)

	server, err := tools.BuildServer(protocol.ModeVerify, client, mgr, logReader)
	if err != nil {
		t.Fatalf("BuildServer: %v", err)
	}

	session := connectInMemory(t, server)
	listRes, err := session.ListTools(context.Background(), nil)
	if err != nil {
		t.Fatalf("ListTools: %v", err)
	}

	names := make([]string, 0, len(listRes.Tools))
	for _, tool := range listRes.Tools {
		names = append(names, tool.Name)
	}
	slices.Sort(names)

	want := append(phase1FairPlayToolsSorted(),
		"dev_launch_game",
		"dev_read_logs",
		"dev_restart_game",
		"dev_shutdown_game",
	)
	slices.Sort(want)
	if !slices.Equal(names, want) {
		t.Fatalf("verify mode tools=%v, want %v", names, want)
	}

	callRes, err := session.CallTool(context.Background(), &mcp.CallToolParams{
		Name: "dev_read_logs",
		Arguments: map[string]any{
			"level_filter": "ERROR",
		},
	})
	if err != nil || callRes.IsError {
		t.Fatalf("CallTool(dev_read_logs) failed: err=%v res=%+v", err, callRes)
	}
	tc := callRes.Content[0].(*mcp.TextContent)
	var logOut launcher.LogResult
	if err := json.Unmarshal([]byte(tc.Text), &logOut); err != nil {
		t.Fatalf("unmarshal log output: %v", err)
	}
	if len(logOut.Lines) != 1 || logOut.Lines[0] != "[ERROR] Sample" {
		t.Fatalf("unexpected dev_read_logs output: %+v", logOut)
	}
}
