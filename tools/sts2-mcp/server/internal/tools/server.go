package tools

import (
	"context"
	"fmt"
	"strings"

	"github.com/modelcontextprotocol/go-sdk/mcp"
	"github.com/vmservice/sts2-mcp/internal/launcher"
	"github.com/vmservice/sts2-mcp/internal/protocol"
)

const staticCacheTTLMs = 3600000

func serverInstructions(mode protocol.Mode) string {
	if mode == protocol.ModeVerify {
		return "Slay the Spire 2 MCP server running in verify mode (restricted to STS2 Profile 3). " +
			"Includes all fair-play gameplay/state/knowledge tools plus dev_* process, cheat, jump, SceneTree, UI interaction, log, and invariant tools. " +
			"In multi-step action loops where intermediate state is unneeded, pass include_state=false to reduce response size; use detail='names'/'summary' on lookup_catalogue and detail='paths'/'summary' on dev_inspect_scene_tree when scanning large collections."
	}
	return "Slay the Spire 2 MCP server running in fair-play mode. " +
		"Only exposes authentic gameplay actions, redacted fair-play state, and static STS2 rules/catalogue lookups (no cheats, RNG inspection, or Profile 3 dev tools). " +
		"Do not enable both sts2-play and sts2-verify simultaneously in the same host configuration; pass include_state=false in multi-action sequences and detail='names'/'summary' on lookup_catalogue to keep context compact."
}

func BuildServer(
	mode protocol.Mode,
	client launcher.BridgeClient,
	mgr *launcher.Manager,
	logReader *launcher.LogReader,
) (*mcp.Server, error) {
	if client == nil {
		return nil, fmt.Errorf("bridge client is required")
	}
	if mode != protocol.ModePlay && mode != protocol.ModeVerify {
		return nil, fmt.Errorf("invalid mode %q", mode)
	}

	server := mcp.NewServer(&mcp.Implementation{
		Name:    "sts2-mcp",
		Version: protocol.ProtocolVersion,
	}, &mcp.ServerOptions{
		Instructions: serverInstructions(mode),
		Capabilities: &mcp.ServerCapabilities{
			Tools:     &mcp.ToolCapabilities{ListChanged: false},
			Resources: &mcp.ResourceCapabilities{ListChanged: false},
		},
		SetCacheable: func(_ context.Context, req mcp.Request, c *mcp.Cacheable) {
			switch r := req.(type) {
			case *mcp.ReadResourceRequest:
				if r != nil && r.Params != nil && strings.HasPrefix(r.Params.URI, "sts2://knowledge/") {
					c.TTLMs = staticCacheTTLMs
				} else {
					c.TTLMs = 0
				}
				c.CacheScope = "private"
			default:
				// Tools/resources lists and static discovery are constant for the lifetime of a server process.
				c.TTLMs = staticCacheTTLMs
				c.CacheScope = "private"
			}
		},
	})

	registerPlayTools(server, mode, client)
	registerFairPlayResources(server, client)
	if mode == protocol.ModeVerify {
		registerVerifyTools(server, client, mgr, logReader)
		registerVerifyResources(server, client, logReader)
	}

	return server, nil
}
