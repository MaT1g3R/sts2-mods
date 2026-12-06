package launcher

import (
	"context"
	"errors"
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strings"
	"sync"
	"syscall"
	"time"

	"github.com/vmservice/sts2-mcp/internal/protocol"
)

type BridgeClient interface {
	ExpectedMode() protocol.Mode
	Status(ctx context.Context) (*protocol.StatusResult, error)
	VerifyShutdown(ctx context.Context, saveBeforeQuit bool) (*protocol.VerifyShutdownResult, error)
	Call(ctx context.Context, method string, params any, resultOut any) error
	Close() error
}

type ManagedProcess interface {
	PID() int
	Done() <-chan error
	Terminate() error
	Kill() error
}

type ProcessRunner interface {
	Start(exePath string, args []string, extraEnv []string, workDir string) (ManagedProcess, error)
}

type osManagedProcess struct {
	cmd  *exec.Cmd
	done chan error
}

func (p *osManagedProcess) PID() int {
	if p.cmd.Process == nil {
		return 0
	}
	return p.cmd.Process.Pid
}

func (p *osManagedProcess) Done() <-chan error {
	return p.done
}

func (p *osManagedProcess) Terminate() error {
	if p.cmd.Process == nil {
		return nil
	}
	if runtime.GOOS == "windows" {
		return p.cmd.Process.Kill()
	}
	return p.cmd.Process.Signal(syscall.SIGTERM)
}

func (p *osManagedProcess) Kill() error {
	if p.cmd.Process == nil {
		return nil
	}
	return p.cmd.Process.Kill()
}

type osProcessRunner struct{}

func (osProcessRunner) Start(exePath string, args []string, extraEnv []string, workDir string) (ManagedProcess, error) {
	cmd := exec.Command(exePath, args...)
	cmd.Dir = workDir
	cmd.Env = MergeEnv(os.Environ(), extraEnv)
	if err := cmd.Start(); err != nil {
		return nil, err
	}
	done := make(chan error, 1)
	go func() {
		done <- cmd.Wait()
		close(done)
	}()
	return &osManagedProcess{cmd: cmd, done: done}, nil
}

// MergeEnv appends overrides onto base while removing any prior entries for the same key
// so inherited env vars (e.g. STS2_MCP_MODE=play) cannot shadow overrides (STS2_MCP_MODE=verify).
func MergeEnv(base []string, overrides []string) []string {
	overrideKeys := make(map[string]struct{}, len(overrides))
	for _, entry := range overrides {
		if key, _, ok := strings.Cut(entry, "="); ok {
			overrideKeys[envKeyNorm(key)] = struct{}{}
		}
	}

	merged := make([]string, 0, len(base)+len(overrides))
	for _, entry := range base {
		if key, _, ok := strings.Cut(entry, "="); ok {
			if _, shadowed := overrideKeys[envKeyNorm(key)]; shadowed {
				continue
			}
		}
		merged = append(merged, entry)
	}
	merged = append(merged, overrides...)
	return merged
}

func envKeyNorm(key string) string {
	if runtime.GOOS == "windows" {
		return strings.ToUpper(key)
	}
	return key
}

type LaunchResult struct {
	Launched        bool                   `json:"launched"`
	AlreadyRunning  bool                   `json:"already_running"`
	PID             int                    `json:"pid"`
	GameDir         string                 `json:"game_dir"`
	Executable      string                 `json:"executable"`
	MainMenuReady   bool                   `json:"main_menu_ready"`
	Status          *protocol.StatusResult `json:"status,omitempty"`
}

type ShutdownResult struct {
	WasRunning     bool   `json:"was_running"`
	CleanExit      bool   `json:"clean_exit"`
	ForcedKill     bool   `json:"forced_kill"`
	SaveBeforeQuit bool   `json:"save_before_quit"`
	Message        string `json:"message"`
}

type RestartResult struct {
	Shutdown *ShutdownResult `json:"shutdown"`
	Launch   *LaunchResult   `json:"launch"`
}

type Manager struct {
	client     BridgeClient
	runner     ProcessRunner
	gameDir    string
	pollEvery  time.Duration

	mu   sync.Mutex
	proc ManagedProcess
}

func NewManager(client BridgeClient, explicitGameDir string, runner ProcessRunner) *Manager {
	if runner == nil {
		runner = osProcessRunner{}
	}
	return &Manager{
		client:    client,
		runner:    runner,
		gameDir:   strings.TrimSpace(explicitGameDir),
		pollEvery: 200 * time.Millisecond,
	}
}

func ResolveGameDir(explicit string) (string, error) {
	candidates := make([]string, 0, 5)
	if strings.TrimSpace(explicit) != "" {
		candidates = append(candidates, strings.TrimSpace(explicit))
	}
	if env := strings.TrimSpace(os.Getenv("STS2_GAME_DIR")); env != "" {
		candidates = append(candidates, env)
	}

	home, err := os.UserHomeDir()
	if err == nil {
		candidates = append(candidates,
			filepath.Join(home, ".steam", "steam", "steamapps", "common", "Slay the Spire 2"),
			filepath.Join(home, ".local", "share", "Steam", "steamapps", "common", "Slay the Spire 2"),
			filepath.Join(home, "Library", "Application Support", "Steam", "steamapps", "common", "Slay the Spire 2"),
		)
	}
	if runtime.GOOS == "windows" {
		candidates = append(candidates, `C:\Program Files (x86)\Steam\steamapps\common\Slay the Spire 2`)
	}

	for _, c := range candidates {
		if info, statErr := os.Stat(c); statErr == nil && info.IsDir() {
			return c, nil
		}
	}
	return "", fmt.Errorf("could not locate Slay the Spire 2 directory; set STS2_GAME_DIR or --game-dir")
}

func ResolveExecutable(gameDir string) (string, error) {
	var names []string
	switch runtime.GOOS {
	case "windows":
		names = []string{"SlayTheSpire2.exe"}
	case "darwin":
		names = []string{filepath.Join("SlayTheSpire2.app", "Contents", "MacOS", "SlayTheSpire2"), "SlayTheSpire2"}
	default:
		names = []string{"SlayTheSpire2"}
	}

	for _, rel := range names {
		p := filepath.Join(gameDir, rel)
		if info, err := os.Stat(p); err == nil && !info.IsDir() {
			return p, nil
		}
	}
	return "", fmt.Errorf("STS2 executable not found under %q", gameDir)
}

func (m *Manager) Launch(ctx context.Context, extraArgs []string, waitForMainMenuMs int) (*LaunchResult, error) {
	if m.client.ExpectedMode() != protocol.ModeVerify {
		return nil, fmt.Errorf("ERR_MODE_FORBIDDEN: dev_launch_game requires verify mode")
	}

	if waitForMainMenuMs <= 0 {
		waitForMainMenuMs = 30000
	}

	// Check if a bridge is already alive before spawning another instance.
	probeCtx, probeCancel := context.WithTimeout(ctx, 500*time.Millisecond)
	status, probeErr := m.client.Status(probeCtx)
	probeCancel()
	if probeErr == nil && status != nil {
		if status.Mode != string(protocol.ModeVerify) {
			return nil, fmt.Errorf(
				"mode mismatch: existing STS2 bridge (pid %d) is running in %q mode; shut it down before launching in 'verify' mode",
				status.Pid,
				status.Mode,
			)
		}
		if status.ProfileInitialized && (status.ProfileID == nil || *status.ProfileID != protocol.VerifyProfileID) {
			return nil, fmt.Errorf(
				"existing STS2 bridge (pid %d) is in verify mode but not on Profile 3 (profile=%v)",
				status.Pid,
				status.ProfileID,
			)
		}
		return &LaunchResult{
			Launched:       false,
			AlreadyRunning: true,
			PID:            status.Pid,
			MainMenuReady:  status.MainMenuReady,
			Status:         status,
		}, nil
	}

	gameDir, err := ResolveGameDir(m.gameDir)
	if err != nil {
		return nil, err
	}
	exePath, err := ResolveExecutable(gameDir)
	if err != nil {
		return nil, err
	}

	args := make([]string, 0, len(extraArgs)+1)
	args = append(args, "--sts2-mcp-mode=verify")
	args = append(args, extraArgs...)

	extraEnv := []string{
		"STS2_MCP_MODE=verify",
		"SteamAppId=2868840",
		"SteamGameId=2868840",
	}
	proc, err := m.runner.Start(exePath, args, extraEnv, gameDir)
	if err != nil {
		return nil, fmt.Errorf("failed to launch STS2 (%s): %w", exePath, err)
	}

	m.mu.Lock()
	m.proc = proc
	m.mu.Unlock()

	deadline := time.Now().Add(time.Duration(waitForMainMenuMs) * time.Millisecond)
	var lastStatus *protocol.StatusResult

	for {
		select {
		case waitErr := <-proc.Done():
			m.clearProc(proc)
			return nil, fmt.Errorf("STS2 process (pid %d) exited during startup: %v", proc.PID(), waitErr)
		default:
		}

		pollCtx, pollCancel := context.WithTimeout(ctx, 1*time.Second)
		st, stErr := m.client.Status(pollCtx)
		pollCancel()
		if stErr == nil && st != nil {
			lastStatus = st
			if st.Mode != string(protocol.ModeVerify) {
				return nil, fmt.Errorf("launched STS2 bridge reported mode %q instead of 'verify'", st.Mode)
			}
			if st.MainMenuReady {
				if !st.ProfileInitialized || st.ProfileID == nil || *st.ProfileID != protocol.VerifyProfileID {
					return nil, fmt.Errorf("STS2 main menu reached, but Profile 3 lock is not active (profile=%v)", st.ProfileID)
				}
				return &LaunchResult{
					Launched:      true,
					PID:           proc.PID(),
					GameDir:       gameDir,
					Executable:    exePath,
					MainMenuReady: true,
					Status:        st,
				}, nil
			}
		}

		if time.Now().After(deadline) {
			return &LaunchResult{
				Launched:      true,
				PID:           proc.PID(),
				GameDir:       gameDir,
				Executable:    exePath,
				MainMenuReady: false,
				Status:        lastStatus,
			}, fmt.Errorf("timed out after %dms waiting for STS2 main menu", waitForMainMenuMs)
		}

		select {
		case <-ctx.Done():
			return nil, ctx.Err()
		case <-time.After(m.pollEvery):
		}
	}
}

func (m *Manager) Shutdown(ctx context.Context, saveBeforeQuit bool, timeoutMs int) (*ShutdownResult, error) {
	if m.client.ExpectedMode() != protocol.ModeVerify {
		return nil, fmt.Errorf("ERR_MODE_FORBIDDEN: dev_shutdown_game requires verify mode")
	}

	if timeoutMs <= 0 {
		timeoutMs = 10000
	}

	m.mu.Lock()
	proc := m.proc
	m.mu.Unlock()

	rpcCtx, rpcCancel := context.WithTimeout(ctx, 3*time.Second)
	_, rpcErr := m.client.VerifyShutdown(rpcCtx, saveBeforeQuit)
	rpcCancel()

	if rpcErr != nil && proc == nil {
		if isDisconnectedErr(rpcErr) {
			return &ShutdownResult{
				WasRunning:     false,
				CleanExit:      true,
				SaveBeforeQuit: saveBeforeQuit,
				Message:        "STS2 bridge is not running.",
			}, nil
		}
		return nil, rpcErr
	}

	deadline := time.Now().Add(time.Duration(timeoutMs) * time.Millisecond)

	if proc != nil {
		select {
		case <-proc.Done():
			m.clearProc(proc)
			_ = m.client.Close()
			return &ShutdownResult{
				WasRunning:     true,
				CleanExit:      true,
				SaveBeforeQuit: saveBeforeQuit,
				Message:        "STS2 exited cleanly via NGame.Instance.Quit().",
			}, nil
		case <-time.After(time.Until(deadline)):
		case <-ctx.Done():
			return nil, ctx.Err()
		}

		// Graceful RPC quit hung past timeoutMs: fall back to SIGTERM then SIGKILL.
		_ = proc.Terminate()
		select {
		case <-proc.Done():
			m.clearProc(proc)
			_ = m.client.Close()
			return &ShutdownResult{
				WasRunning:     true,
				CleanExit:      false,
				ForcedKill:     true,
				SaveBeforeQuit: saveBeforeQuit,
				Message:        fmt.Sprintf("STS2 did not exit within %dms; terminated with SIGTERM.", timeoutMs),
			}, nil
		case <-time.After(2 * time.Second):
			_ = proc.Kill()
			select {
			case <-proc.Done():
			case <-time.After(1 * time.Second):
			}
			m.clearProc(proc)
			_ = m.client.Close()
			return &ShutdownResult{
				WasRunning:     true,
				CleanExit:      false,
				ForcedKill:     true,
				SaveBeforeQuit: saveBeforeQuit,
				Message:        fmt.Sprintf("STS2 did not respond to SIGTERM; killed with SIGKILL."),
			}, nil
		}
	}

	// External STS2 process: poll bridge disconnect until deadline.
	for time.Now().Before(deadline) {
		probeCtx, probeCancel := context.WithTimeout(ctx, 400*time.Millisecond)
		_, err := m.client.Status(probeCtx)
		probeCancel()
		if err != nil {
			_ = m.client.Close()
			return &ShutdownResult{
				WasRunning:     true,
				CleanExit:      true,
				SaveBeforeQuit: saveBeforeQuit,
				Message:        "External STS2 process disconnected cleanly after verify/shutdown.",
			}, nil
		}
		select {
		case <-ctx.Done():
			return nil, ctx.Err()
		case <-time.After(m.pollEvery):
		}
	}

	return &ShutdownResult{
		WasRunning:     true,
		CleanExit:      false,
		SaveBeforeQuit: saveBeforeQuit,
		Message:        fmt.Sprintf("External STS2 bridge still responding after %dms.", timeoutMs),
	}, nil
}

func (m *Manager) Restart(ctx context.Context, extraArgs []string, waitForMainMenuMs int) (*RestartResult, error) {
	if m.client.ExpectedMode() != protocol.ModeVerify {
		return nil, fmt.Errorf("ERR_MODE_FORBIDDEN: dev_restart_game requires verify mode")
	}

	sd, err := m.Shutdown(ctx, true, 10000)
	if err != nil {
		return nil, fmt.Errorf("shutdown step failed: %w", err)
	}

	launch, err := m.Launch(ctx, extraArgs, waitForMainMenuMs)
	if err != nil {
		return &RestartResult{Shutdown: sd, Launch: launch}, err
	}

	return &RestartResult{
		Shutdown: sd,
		Launch:   launch,
	}, nil
}

func (m *Manager) clearProc(proc ManagedProcess) {
	m.mu.Lock()
	if m.proc == proc {
		m.proc = nil
	}
	m.mu.Unlock()
}

func isDisconnectedErr(err error) bool {
	if err == nil {
		return false
	}
	return strings.Contains(err.Error(), "not connected") || errors.Is(err, os.ErrNotExist)
}
