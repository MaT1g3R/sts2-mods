package launcher_test

import (
	"context"
	"os"
	"path/filepath"
	"runtime"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/vmservice/sts2-mcp/internal/launcher"
	"github.com/vmservice/sts2-mcp/internal/protocol"
)

type fakeProc struct {
	pid        int
	done       chan error
	terminated bool
	killed     bool
	exitOnTerm bool
	mu         sync.Mutex
}

func newFakeProc(pid int, exitOnTerm bool) *fakeProc {
	return &fakeProc{pid: pid, done: make(chan error, 1), exitOnTerm: exitOnTerm}
}

func (p *fakeProc) PID() int             { return p.pid }
func (p *fakeProc) Done() <-chan error   { return p.done }
func (p *fakeProc) Terminate() error {
	p.mu.Lock()
	p.terminated = true
	exit := p.exitOnTerm
	p.mu.Unlock()
	if exit {
		p.finish(nil)
	}
	return nil
}
func (p *fakeProc) Kill() error {
	p.mu.Lock()
	p.killed = true
	p.mu.Unlock()
	p.finish(nil)
	return nil
}
func (p *fakeProc) finish(err error) {
	select {
	case p.done <- err:
		close(p.done)
	default:
	}
}

type fakeRunner struct {
	mu       sync.Mutex
	started  []string
	args     []string
	env      []string
	procs    []*fakeProc
	nextTerm bool
}

func (r *fakeRunner) Start(exePath string, args []string, extraEnv []string, workDir string) (launcher.ManagedProcess, error) {
	r.mu.Lock()
	defer r.mu.Unlock()
	r.started = append(r.started, exePath)
	r.args = append([]string(nil), args...)
	r.env = append([]string(nil), extraEnv...)
	p := newFakeProc(7000+len(r.procs), r.nextTerm)
	r.procs = append(r.procs, p)
	return p, nil
}

type fakeBridgeClient struct {
	mu          sync.Mutex
	mode        protocol.Mode
	connected   bool
	mainMenu    bool
	profileID   int
	statusCalls int
	onShutdown  func()
}

func (c *fakeBridgeClient) ExpectedMode() protocol.Mode { return c.mode }
func (c *fakeBridgeClient) Close() error                { return nil }
func (c *fakeBridgeClient) Call(_ context.Context, _ string, _ any, _ any) error { return nil }
func (c *fakeBridgeClient) Status(_ context.Context) (*protocol.StatusResult, error) {
	c.mu.Lock()
	defer c.mu.Unlock()
	c.statusCalls++
	if !c.connected {
		return nil, os.ErrNotExist
	}
	p := c.profileID
	return &protocol.StatusResult{
		Connected:          true,
		Mode:               string(c.mode),
		Pid:                7000,
		MainMenuReady:      c.mainMenu,
		ProfileInitialized: true,
		ProfileID:          &p,
	}, nil
}
func (c *fakeBridgeClient) VerifyShutdown(_ context.Context, saveBeforeQuit bool) (*protocol.VerifyShutdownResult, error) {
	c.mu.Lock()
	cb := c.onShutdown
	p := c.profileID
	c.mu.Unlock()
	if cb != nil {
		cb()
	}
	return &protocol.VerifyShutdownResult{
		Ok:             true,
		Quitting:       true,
		ProfileID:      p,
		SaveBeforeQuit: saveBeforeQuit,
	}, nil
}

func makeFakeGameDir(t *testing.T) string {
	t.Helper()
	dir := t.TempDir()
	exe := "SlayTheSpire2"
	if runtime.GOOS == "windows" {
		exe = "SlayTheSpire2.exe"
	}
	if err := os.WriteFile(filepath.Join(dir, exe), []byte("stub"), 0o755); err != nil {
		t.Fatalf("write stub exe: %v", err)
	}
	return dir
}

func TestManagerLaunchShutdownAndRestart(t *testing.T) {
	gameDir := makeFakeGameDir(t)
	runner := &fakeRunner{}
	client := &fakeBridgeClient{mode: protocol.ModeVerify, profileID: 3}

	mgr := launcher.NewManager(client, gameDir, runner)

	// Simulate bridge coming up on 2nd status poll after launch.
	go func() {
		time.Sleep(80 * time.Millisecond)
		client.mu.Lock()
		client.connected = true
		client.mainMenu = true
		client.mu.Unlock()
	}()

	res, err := mgr.Launch(context.Background(), []string{"--fastmp"}, 3000)
	if err != nil {
		t.Fatalf("Launch failed: %v", err)
	}
	if !res.Launched || !res.MainMenuReady {
		t.Fatalf("unexpected Launch result: %+v", res)
	}
	if len(runner.env) < 3 || runner.env[0] != "STS2_MCP_MODE=verify" || runner.env[1] != "SteamAppId=2868840" || runner.env[2] != "SteamGameId=2868840" {
		t.Fatalf("expected STS2_MCP_MODE=verify and SteamAppId/SteamGameId env, got %v", runner.env)
	}
	if len(runner.args) < 2 || runner.args[0] != "--sts2-mcp-mode=verify" || runner.args[1] != "--fastmp" {
		t.Fatalf("unexpected launch args: %v", runner.args)
	}

	// Clean shutdown triggers process exit via VerifyShutdown.
	client.mu.Lock()
	client.onShutdown = func() {
		runner.procs[0].finish(nil)
		client.mu.Lock()
		client.connected = false
		client.mu.Unlock()
	}
	client.mu.Unlock()

	sd, err := mgr.Shutdown(context.Background(), false, 1500)
	if err != nil {
		t.Fatalf("Shutdown failed: %v", err)
	}
	if !sd.WasRunning || !sd.CleanExit || sd.ForcedKill || sd.SaveBeforeQuit {
		t.Fatalf("unexpected Shutdown result: %+v", sd)
	}
}

func TestManagerShutdownFallsBackToTermOnHang(t *testing.T) {
	gameDir := makeFakeGameDir(t)
	runner := &fakeRunner{nextTerm: true}
	client := &fakeBridgeClient{mode: protocol.ModeVerify, profileID: 3}
	mgr := launcher.NewManager(client, gameDir, runner)

	go func() {
		time.Sleep(50 * time.Millisecond)
		client.mu.Lock()
		client.connected = true
		client.mainMenu = true
		client.mu.Unlock()
	}()

	if _, err := mgr.Launch(context.Background(), nil, 2000); err != nil {
		t.Fatalf("Launch: %v", err)
	}

	// Do NOT exit on VerifyShutdown -> forces SIGTERM fallback after timeout.
	sd, err := mgr.Shutdown(context.Background(), true, 120)
	if err != nil {
		t.Fatalf("Shutdown: %v", err)
	}
	if !sd.ForcedKill || sd.CleanExit || !runner.procs[0].terminated {
		t.Fatalf("expected SIGTERM fallback, got %+v (terminated=%v)", sd, runner.procs[0].terminated)
	}
}

func TestManagerRejectsPlayMode(t *testing.T) {
	client := &fakeBridgeClient{mode: protocol.ModePlay}
	mgr := launcher.NewManager(client, "", &fakeRunner{})

	if _, err := mgr.Launch(context.Background(), nil, 100); err == nil || !strings.Contains(err.Error(), "ERR_MODE_FORBIDDEN") {
		t.Fatalf("expected ERR_MODE_FORBIDDEN on Launch, got %v", err)
	}
	if _, err := mgr.Shutdown(context.Background(), true, 100); err == nil || !strings.Contains(err.Error(), "ERR_MODE_FORBIDDEN") {
		t.Fatalf("expected ERR_MODE_FORBIDDEN on Shutdown, got %v", err)
	}
}

func TestMergeEnvReplacesShadowedKeys(t *testing.T) {
	base := []string{"PATH=/usr/bin", "STS2_MCP_MODE=play", "HOME=/home/user"}
	merged := launcher.MergeEnv(base, []string{"STS2_MCP_MODE=verify"})

	var modeValues []string
	for _, entry := range merged {
		if k, v, ok := strings.Cut(entry, "="); ok && k == "STS2_MCP_MODE" {
			modeValues = append(modeValues, v)
		}
	}
	if len(modeValues) != 1 || modeValues[0] != "verify" {
		t.Fatalf("expected single STS2_MCP_MODE=verify, got %v (merged=%v)", modeValues, merged)
	}
}

type probeBridgeClient struct {
	expectedMode protocol.Mode
	status       *protocol.StatusResult
}

func (c *probeBridgeClient) ExpectedMode() protocol.Mode { return c.expectedMode }
func (c *probeBridgeClient) Close() error                { return nil }
func (c *probeBridgeClient) Call(_ context.Context, _ string, _ any, _ any) error { return nil }
func (c *probeBridgeClient) Status(_ context.Context) (*protocol.StatusResult, error) {
	return c.status, nil
}
func (c *probeBridgeClient) VerifyShutdown(_ context.Context, _ bool) (*protocol.VerifyShutdownResult, error) {
	return nil, nil
}

func TestManagerLaunchRejectsExistingPlayModeBridge(t *testing.T) {
	p1 := 1
	playBridge := &probeBridgeClient{
		expectedMode: protocol.ModeVerify,
		status: &protocol.StatusResult{
			Connected:          true,
			Mode:               "play",
			Pid:                8888,
			MainMenuReady:      true,
			ProfileInitialized: true,
			ProfileID:          &p1,
		},
	}
	mgr := launcher.NewManager(playBridge, makeFakeGameDir(t), &fakeRunner{})

	_, err := mgr.Launch(context.Background(), nil, 100)
	if err == nil || !strings.Contains(err.Error(), "mode mismatch") {
		t.Fatalf("expected mode mismatch error when play-mode bridge is already running, got %v", err)
	}

	p3 := 3
	verifyBridge := &probeBridgeClient{
		expectedMode: protocol.ModeVerify,
		status: &protocol.StatusResult{
			Connected:          true,
			Mode:               "verify",
			Pid:                9999,
			MainMenuReady:      true,
			ProfileInitialized: true,
			ProfileID:          &p3,
		},
	}
	mgr2 := launcher.NewManager(verifyBridge, makeFakeGameDir(t), &fakeRunner{})
	res, err := mgr2.Launch(context.Background(), nil, 100)
	if err != nil {
		t.Fatalf("expected already-running verify bridge to succeed, got %v", err)
	}
	if !res.AlreadyRunning || res.Launched || res.PID != 9999 {
		t.Fatalf("unexpected LaunchResult for already-running verify bridge: %+v", res)
	}
}
