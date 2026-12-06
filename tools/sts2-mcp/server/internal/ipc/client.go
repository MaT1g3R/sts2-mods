package ipc

import (
	"bufio"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"net"
	"os"
	"path/filepath"
	"runtime"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"github.com/vmservice/sts2-mcp/internal/protocol"
)

var ErrBridgeDisconnected = errors.New("sts2 bridge is not connected")

type Config struct {
	Mode       protocol.Mode
	SocketPath string
	TCPAddr    string
	TokenPath  string
	DialTimeout time.Duration
	RPCTimeout  time.Duration
}

func DefaultConfig(mode protocol.Mode) Config {
	runtimeDir := ResolveRuntimeDir()
	return Config{
		Mode:        mode,
		SocketPath:  filepath.Join(runtimeDir, "current.sock"),
		TCPAddr:     fmt.Sprintf("127.0.0.1:%d", protocol.DefaultTCPPort),
		TokenPath:   filepath.Join(runtimeDir, "current.token"),
		DialTimeout: 2 * time.Second,
		RPCTimeout:  10 * time.Second,
	}
}

func ResolveRuntimeDir() string {
	if override := strings.TrimSpace(os.Getenv("STS2_MCP_RUNTIME_DIR")); override != "" {
		return override
	}
	if xdg := strings.TrimSpace(os.Getenv("XDG_RUNTIME_DIR")); xdg != "" {
		return filepath.Join(xdg, "sts2-mcp")
	}
	if runtime.GOOS == "linux" {
		runUser := fmt.Sprintf("/run/user/%d", os.Geteuid())
		if info, err := os.Stat(runUser); err == nil && info.IsDir() {
			return filepath.Join(runUser, "sts2-mcp")
		}
	}
	return filepath.Join(os.TempDir(), "sts2-mcp")
}

type Client struct {
	cfg Config

	mu         sync.Mutex
	conn       net.Conn
	reader     *bufio.Reader
	bridgeMode string
	bridgePID  int
	nextID     atomic.Int64
}

func NewClient(cfg Config) *Client {
	if cfg.DialTimeout <= 0 {
		cfg.DialTimeout = 2 * time.Second
	}
	if cfg.RPCTimeout <= 0 {
		cfg.RPCTimeout = 10 * time.Second
	}
	return &Client{cfg: cfg}
}

func (c *Client) ExpectedMode() protocol.Mode {
	return c.cfg.Mode
}

func (c *Client) Close() error {
	c.mu.Lock()
	defer c.mu.Unlock()
	return c.closeLocked()
}

func (c *Client) closeLocked() error {
	if c.conn == nil {
		return nil
	}
	err := c.conn.Close()
	c.conn = nil
	c.reader = nil
	c.bridgeMode = ""
	c.bridgePID = 0
	return err
}

func (c *Client) Status(ctx context.Context) (*protocol.StatusResult, error) {
	var out protocol.StatusResult
	if err := c.Call(ctx, "system/status", struct{}{}, &out); err != nil {
		return nil, err
	}
	return &out, nil
}

func (c *Client) VerifyShutdown(ctx context.Context, saveBeforeQuit bool) (*protocol.VerifyShutdownResult, error) {
	var out protocol.VerifyShutdownResult
	params := protocol.VerifyShutdownParams{SaveBeforeQuit: &saveBeforeQuit}
	if err := c.Call(ctx, "verify/shutdown", params, &out); err != nil {
		return nil, err
	}
	// Expect the bridge to terminate shortly; drop cached socket cleanly.
	_ = c.Close()
	return &out, nil
}

func (c *Client) Call(ctx context.Context, method string, params any, resultOut any) error {
	if strings.HasPrefix(method, "verify/") && c.cfg.Mode != protocol.ModeVerify {
		return fmt.Errorf("ERR_MODE_FORBIDDEN: go mcp server is in '%s' mode and forbids '%s'", c.cfg.Mode, method)
	}

	c.mu.Lock()
	defer c.mu.Unlock()

	var lastErr error
	for attempt := 0; attempt < 2; attempt++ {
		if c.conn == nil {
			if err := c.connectAndAuthLocked(ctx); err != nil {
				return err
			}
		}

		if strings.HasPrefix(method, "verify/") && c.bridgeMode != string(protocol.ModeVerify) {
			return fmt.Errorf(
				"mode mismatch: mcp server is in 'verify' mode, but connected STS2 bridge is running in '%s' mode (launch STS2 with STS2_MCP_MODE=verify)",
				c.bridgeMode,
			)
		}

		err := c.roundTripLocked(ctx, method, params, resultOut)
		if err == nil {
			return nil
		}

		var rpcErr *protocol.RPCError
		if errors.As(err, &rpcErr) {
			return err
		}

		// Transport failure (game restarted or hot-reloaded): reset and retry once.
		_ = c.closeLocked()
		lastErr = err
		if ctx.Err() != nil {
			return ctx.Err()
		}
	}

	return lastErr
}

func (c *Client) connectAndAuthLocked(ctx context.Context) error {
	conn, err := c.dialEndpoint(ctx)
	if err != nil {
		return fmt.Errorf("%w: %v", ErrBridgeDisconnected, err)
	}

	c.conn = conn
	c.reader = bufio.NewReaderSize(conn, 64*1024)

	token, err := c.readToken()
	if err != nil {
		_ = c.closeLocked()
		return fmt.Errorf("%w: failed to read auth token: %v", ErrBridgeDisconnected, err)
	}

	var authRes protocol.AuthResult
	if err := c.roundTripLocked(ctx, "system/auth", protocol.AuthParams{Token: token}, &authRes); err != nil {
		_ = c.closeLocked()
		return fmt.Errorf("bridge authentication failed: %w", err)
	}
	if !authRes.Authenticated {
		_ = c.closeLocked()
		return errors.New("bridge rejected authentication")
	}

	c.bridgeMode = authRes.Mode
	c.bridgePID = authRes.Pid
	return nil
}

func (c *Client) dialEndpoint(ctx context.Context) (net.Conn, error) {
	dialer := net.Dialer{Timeout: c.cfg.DialTimeout}
	var udsErr error

	if runtime.GOOS != "windows" && strings.TrimSpace(c.cfg.SocketPath) != "" {
		conn, err := dialer.DialContext(ctx, "unix", c.cfg.SocketPath)
		if err == nil {
			return conn, nil
		}
		udsErr = err
	}

	if strings.TrimSpace(c.cfg.TCPAddr) != "" {
		conn, err := dialer.DialContext(ctx, "tcp", c.cfg.TCPAddr)
		if err == nil {
			return conn, nil
		}
		if udsErr != nil {
			return nil, fmt.Errorf("uds (%v) and tcp (%v)", udsErr, err)
		}
		return nil, err
	}

	if udsErr != nil {
		return nil, udsErr
	}
	return nil, errors.New("no IPC endpoint configured")
}

func (c *Client) readToken() (string, error) {
	if c.bridgePID > 0 {
		pidTokenPath := filepath.Join(filepath.Dir(c.cfg.TokenPath), fmt.Sprintf("token-%d", c.bridgePID))
		if data, err := os.ReadFile(pidTokenPath); err == nil {
			if token := strings.TrimSpace(strings.TrimPrefix(string(data), "\ufeff")); token != "" {
				return token, nil
			}
		}
	}

	data, err := os.ReadFile(c.cfg.TokenPath)
	if err != nil {
		return "", err
	}
	token := strings.TrimSpace(strings.TrimPrefix(string(data), "\ufeff"))
	if token == "" {
		return "", errors.New("auth token file is empty")
	}
	return token, nil
}

func (c *Client) roundTripLocked(ctx context.Context, method string, params any, resultOut any) error {
	if c.conn == nil || c.reader == nil {
		return ErrBridgeDisconnected
	}

	deadline := time.Now().Add(c.cfg.RPCTimeout)
	if ctxDeadline, ok := ctx.Deadline(); ok && ctxDeadline.Before(deadline) {
		deadline = ctxDeadline
	}
	_ = c.conn.SetDeadline(deadline)
	defer func() {
		if c.conn != nil {
			_ = c.conn.SetDeadline(time.Time{})
		}
	}()

	req := protocol.Request{
		JSONRPC: "2.0",
		ID:      c.nextID.Add(1),
		Method:  method,
		Params:  params,
	}
	encoded, err := json.Marshal(req)
	if err != nil {
		return err
	}
	encoded = append(encoded, '\n')

	if _, err := c.conn.Write(encoded); err != nil {
		return err
	}

	line, err := c.reader.ReadBytes('\n')
	if err != nil {
		return err
	}

	var resp protocol.Response
	if err := json.Unmarshal(line, &resp); err != nil {
		return fmt.Errorf("invalid bridge JSON-RPC response: %w", err)
	}
	if resp.Error != nil {
		return resp.Error
	}
	if resultOut != nil && len(resp.Result) > 0 {
		if err := json.Unmarshal(resp.Result, resultOut); err != nil {
			return fmt.Errorf("failed to decode %s result: %w", method, err)
		}
	}
	return nil
}
