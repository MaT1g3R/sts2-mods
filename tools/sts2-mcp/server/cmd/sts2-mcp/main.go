package main

import (
	"context"
	"errors"
	"flag"
	"fmt"
	"log"
	"net"
	"net/http"
	"os"
	"os/signal"
	"strconv"
	"strings"
	"syscall"
	"time"

	"github.com/modelcontextprotocol/go-sdk/mcp"
	"github.com/vmservice/sts2-mcp/internal/ipc"
	"github.com/vmservice/sts2-mcp/internal/launcher"
	"github.com/vmservice/sts2-mcp/internal/protocol"
	"github.com/vmservice/sts2-mcp/internal/tools"
)

func main() {
	modeFlag := flag.String("mode", string(protocol.ModePlay), "MCP server mode: play (fair-play, default) or verify (Profile 3 dev/test)")
	httpAddr := flag.String("http", "", "Optional Streamable HTTP listen address (e.g. 127.0.0.1:49101). Uses stdio when omitted.")
	socketFlag := flag.String("socket", "", "Override Unix domain socket path for Sts2McpBridge")
	tcpFlag := flag.String("tcp", "", "Override loopback TCP address for Sts2McpBridge (avoid 49000 and 33771)")
	tokenFlag := flag.String("token", "", "Override per-launch bridge auth token file path")
	gameDirFlag := flag.String("game-dir", "", "Override Slay the Spire 2 installation directory")
	logPathFlag := flag.String("log-path", "", "Override Slay the Spire 2 godot.log path")
	flag.Parse()

	mode, err := protocol.ParseMode(*modeFlag)
	if err != nil {
		log.Fatalf("sts2-mcp: %v", err)
	}

	ipcCfg := ipc.DefaultConfig(mode)
	if strings.TrimSpace(*socketFlag) != "" {
		ipcCfg.SocketPath = strings.TrimSpace(*socketFlag)
	}
	if strings.TrimSpace(*tcpFlag) != "" {
		addr := strings.TrimSpace(*tcpFlag)
		if _, portStr, splitErr := net.SplitHostPort(addr); splitErr == nil {
			if port, convErr := strconv.Atoi(portStr); convErr == nil {
				if vErr := protocol.ValidateTCPPort(port); vErr != nil {
					log.Fatalf("sts2-mcp: invalid --tcp %q: %v", addr, vErr)
				}
			}
		}
		ipcCfg.TCPAddr = addr
	}
	if strings.TrimSpace(*tokenFlag) != "" {
		ipcCfg.TokenPath = strings.TrimSpace(*tokenFlag)
	}

	client := ipc.NewClient(ipcCfg)
	defer client.Close()

	mgr := launcher.NewManager(client, *gameDirFlag, nil)
	logReader := launcher.NewLogReader(*logPathFlag)

	server, err := tools.BuildServer(mode, client, mgr, logReader)
	if err != nil {
		log.Fatalf("sts2-mcp: failed to build MCP server: %v", err)
	}

	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()

	listenAddr := strings.TrimSpace(*httpAddr)
	if listenAddr == "" {
		if err := server.Run(ctx, &mcp.StdioTransport{}); err != nil && !errors.Is(err, context.Canceled) {
			log.Fatalf("sts2-mcp: stdio server failed: %v", err)
		}
		return
	}

	if err := runHTTP(ctx, server, listenAddr); err != nil {
		log.Fatalf("sts2-mcp: http server failed: %v", err)
	}
}

func runHTTP(ctx context.Context, server *mcp.Server, addr string) error {
	if _, portStr, err := net.SplitHostPort(addr); err == nil {
		if port, convErr := strconv.Atoi(portStr); convErr == nil {
			if vErr := protocol.ValidateTCPPort(port); vErr != nil {
				return fmt.Errorf("invalid --http address %q: %w", addr, vErr)
			}
		}
	}

	handler := mcp.NewStreamableHTTPHandler(func(*http.Request) *mcp.Server {
		return server
	}, nil)

	httpSrv := &http.Server{
		Addr:              addr,
		Handler:           handler,
		ReadHeaderTimeout: 10 * time.Second,
	}

	errCh := make(chan error, 1)
	go func() {
		log.Printf("sts2-mcp listening on http://%s", addr)
		err := httpSrv.ListenAndServe()
		if err != nil && !errors.Is(err, http.ErrServerClosed) {
			errCh <- err
		}
		close(errCh)
	}()

	select {
	case err := <-errCh:
		return err
	case <-ctx.Done():
		shutCtx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		return httpSrv.Shutdown(shutCtx)
	}
}
