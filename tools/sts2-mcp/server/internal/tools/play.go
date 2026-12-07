package tools

import (
	"context"

	"github.com/modelcontextprotocol/go-sdk/mcp"
	"github.com/vmservice/sts2-mcp/internal/launcher"
	"github.com/vmservice/sts2-mcp/internal/protocol"
)

type ConnectionStatusInput struct{}

type ConnectionStatusOutput struct {
	ServerMode string                 `json:"server_mode"`
	Connected  bool                   `json:"connected"`
	ModeMatch  bool                   `json:"mode_match"`
	Error      string                 `json:"error,omitempty"`
	Bridge     *protocol.StatusResult `json:"bridge,omitempty"`
}

func registerPlayTools(server *mcp.Server, mode protocol.Mode, client launcher.BridgeClient) {
	mcp.AddTool(server, &mcp.Tool{
		Name:        "get_connection_status",
		Title:       "Get Bridge Connection Status",
		Description: "Check STS2 bridge connectivity, running mode (play|verify), active profile ID, game version, deferred startup readiness, and loaded mod summary.",
		Annotations: readOnlyAnnotations("Get Bridge Connection Status"),
	}, func(ctx context.Context, _ *mcp.CallToolRequest, _ ConnectionStatusInput) (*mcp.CallToolResult, ConnectionStatusOutput, error) {
		status, err := client.Status(ctx)
		if err != nil {
			return nil, ConnectionStatusOutput{
				ServerMode: string(mode),
				Connected:  false,
				ModeMatch:  false,
				Error:      err.Error(),
			}, nil
		}

		return nil, ConnectionStatusOutput{
			ServerMode: string(mode),
			Connected:  status.Connected,
			ModeMatch:  status.Mode == string(mode),
			Bridge:     status,
		}, nil
	})

	registerStateTools(server, mode, client)
	registerKnowledgeTools(server, client)
	registerActionTools(server, client)
}
