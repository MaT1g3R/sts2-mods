package ipc_test

import (
	"bufio"
	"context"
	"encoding/json"
	"net"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/vmservice/sts2-mcp/internal/ipc"
	"github.com/vmservice/sts2-mcp/internal/protocol"
)

type mockBridge struct {
	ln    net.Listener
	mode  string
	token string
	pid   int
	mu    sync.Mutex
	conns map[net.Conn]struct{}
}

func startMockBridge(t *testing.T, sockPath, tcpAddr, tokenPath, token, mode string, pid int) *mockBridge {
	t.Helper()
	if err := os.WriteFile(tokenPath, []byte(token+"\n"), 0o600); err != nil {
		t.Fatalf("write token: %v", err)
	}

	var ln net.Listener
	var err error
	if sockPath != "" {
		_ = os.Remove(sockPath)
		ln, err = net.Listen("unix", sockPath)
	} else {
		ln, err = net.Listen("tcp", tcpAddr)
	}
	if err != nil {
		t.Fatalf("listen: %v", err)
	}

	b := &mockBridge{
		ln:    ln,
		mode:  mode,
		token: token,
		pid:   pid,
		conns: make(map[net.Conn]struct{}),
	}
	go b.serve()
	return b
}

func (b *mockBridge) serve() {
	for {
		conn, err := b.ln.Accept()
		if err != nil {
			return
		}
		b.mu.Lock()
		b.conns[conn] = struct{}{}
		b.mu.Unlock()
		go b.handleConn(conn)
	}
}

func (b *mockBridge) handleConn(conn net.Conn) {
	defer conn.Close()
	reader := bufio.NewReader(conn)
	authed := false

	for {
		line, err := reader.ReadBytes('\n')
		if err != nil {
			return
		}
		var req protocol.Request
		if err := json.Unmarshal(line, &req); err != nil {
			continue
		}

		var resp protocol.Response
		resp.JSONRPC = "2.0"
		idBytes, _ := json.Marshal(req.ID)
		resp.ID = idBytes

		switch req.Method {
		case "system/auth":
			rawParams, _ := json.Marshal(req.Params)
			var p protocol.AuthParams
			_ = json.Unmarshal(rawParams, &p)
			if p.Token != b.token {
				resp.Error = &protocol.RPCError{Code: protocol.CodeUnauthorized, Message: "bad token"}
			} else {
				authed = true
				res, _ := json.Marshal(protocol.AuthResult{
					Authenticated:   true,
					Mode:            b.mode,
					Pid:             b.pid,
					ProtocolVersion: protocol.ProtocolVersion,
				})
				resp.Result = res
			}
		case "system/status":
			if !authed {
				resp.Error = &protocol.RPCError{Code: protocol.CodeUnauthorized, Message: "unauth"}
			} else {
				p3 := 3
				res, _ := json.Marshal(protocol.StatusResult{
					Connected:               true,
					ProtocolVersion:         protocol.ProtocolVersion,
					BridgeVersion:           "0.1.0",
					Mode:                    b.mode,
					Pid:                     b.pid,
					ModManagerState:         "Initialized",
					GameReady:               true,
					MainMenuReady:           true,
					DeferredStartupComplete: true,
					ProfileInitialized:      true,
					ProfileID:               &p3,
					Mods:                    []protocol.ModStatusInfo{},
				})
				resp.Result = res
			}
		case "verify/shutdown":
			if !authed {
				resp.Error = &protocol.RPCError{Code: protocol.CodeUnauthorized, Message: "unauth"}
			} else if b.mode != "verify" {
				resp.Error = &protocol.RPCError{Code: protocol.CodeModeForbidden, Message: "forbidden"}
			} else {
				res, _ := json.Marshal(protocol.VerifyShutdownResult{
					Ok:             true,
					Quitting:       true,
					ProfileID:      3,
					SaveBeforeQuit: true,
				})
				resp.Result = res
			}
		}

		out, _ := json.Marshal(resp)
		_, _ = conn.Write(append(out, '\n'))
	}
}

func (b *mockBridge) Close() {
	_ = b.ln.Close()
	b.mu.Lock()
	for c := range b.conns {
		_ = c.Close()
	}
	b.conns = make(map[net.Conn]struct{})
	b.mu.Unlock()
}

func TestClientAuthAndReconnectAcrossRestart(t *testing.T) {
	dir := t.TempDir()
	sock := filepath.Join(dir, "current.sock")
	tok := filepath.Join(dir, "current.token")

	b1 := startMockBridge(t, sock, "", tok, "token-launch-1", "verify", 1001)
	defer b1.Close()

	client := ipc.NewClient(ipc.Config{
		Mode:        protocol.ModeVerify,
		SocketPath:  sock,
		TokenPath:   tok,
		DialTimeout: time.Second,
		RPCTimeout:  time.Second,
	})
	defer client.Close()

	st1, err := client.Status(context.Background())
	if err != nil {
		t.Fatalf("first Status: %v", err)
	}
	if st1.Pid != 1001 || st1.Mode != "verify" {
		t.Fatalf("unexpected first status: %+v", st1)
	}

	// Simulate game restart with a new socket and rotated token.
	b1.Close()
	b2 := startMockBridge(t, sock, "", tok, "token-launch-2", "verify", 2002)
	defer b2.Close()

	st2, err := client.Status(context.Background())
	if err != nil {
		t.Fatalf("reconnect Status after restart: %v", err)
	}
	if st2.Pid != 2002 {
		t.Fatalf("expected pid 2002 after reconnect, got %d", st2.Pid)
	}
}

func TestClientEnforcesModeBoundaryAndMismatch(t *testing.T) {
	dir := t.TempDir()
	sock := filepath.Join(dir, "current.sock")
	tok := filepath.Join(dir, "current.token")

	// Bridge running in play mode.
	b := startMockBridge(t, sock, "", tok, "play-tok", "play", 3003)
	defer b.Close()

	// Verify-mode client must refuse verify/* against a play-mode bridge.
	verifyClient := ipc.NewClient(ipc.Config{
		Mode:        protocol.ModeVerify,
		SocketPath:  sock,
		TokenPath:   tok,
		DialTimeout: time.Second,
		RPCTimeout:  time.Second,
	})
	defer verifyClient.Close()

	_, err := verifyClient.VerifyShutdown(context.Background(), true)
	if err == nil || !strings.Contains(err.Error(), "mode mismatch") {
		t.Fatalf("expected mode mismatch error, got %v", err)
	}

	// Play-mode client must refuse verify/* locally before hitting wire.
	playClient := ipc.NewClient(ipc.Config{
		Mode:        protocol.ModePlay,
		SocketPath:  sock,
		TokenPath:   tok,
		DialTimeout: time.Second,
		RPCTimeout:  time.Second,
	})
	defer playClient.Close()

	_, err = playClient.VerifyShutdown(context.Background(), true)
	if err == nil || !strings.Contains(err.Error(), "ERR_MODE_FORBIDDEN") {
		t.Fatalf("expected ERR_MODE_FORBIDDEN, got %v", err)
	}
}

func TestClientFallsBackToLoopbackTCPWhenUdsAbsent(t *testing.T) {
	dir := t.TempDir()
	missingSock := filepath.Join(dir, "missing.sock")
	tok := filepath.Join(dir, "current.token")

	b := startMockBridge(t, "", "127.0.0.1:0", tok, "tcp-tok", "play", 4004)
	defer b.Close()

	client := ipc.NewClient(ipc.Config{
		Mode:        protocol.ModePlay,
		SocketPath:  missingSock,
		TCPAddr:     b.ln.Addr().String(),
		TokenPath:   tok,
		DialTimeout: time.Second,
		RPCTimeout:  time.Second,
	})
	defer client.Close()

	st, err := client.Status(context.Background())
	if err != nil {
		t.Fatalf("TCP fallback Status: %v", err)
	}
	if st.Pid != 4004 || st.Mode != "play" {
		t.Fatalf("unexpected TCP fallback status: %+v", st)
	}
}
