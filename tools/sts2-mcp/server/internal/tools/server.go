package tools

import (
	"fmt"

	"github.com/modelcontextprotocol/go-sdk/mcp"
	"github.com/vmservice/sts2-mcp/internal/launcher"
	"github.com/vmservice/sts2-mcp/internal/protocol"
)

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
	}, nil)

	registerPlayTools(server, mode, client)
	registerFairPlayResources(server, client)
	if mode == protocol.ModeVerify {
		registerVerifyTools(server, client, mgr, logReader)
		registerVerifyResources(server, client, logReader)
	}

	return server, nil
}
