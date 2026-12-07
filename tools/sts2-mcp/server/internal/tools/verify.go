package tools

import (
	"context"

	"github.com/modelcontextprotocol/go-sdk/mcp"
	"github.com/vmservice/sts2-mcp/internal/launcher"
)

type ReadLogsInput struct {
	SinceCursor         string `json:"since_cursor,omitempty" jsonschema:"Byte-offset cursor returned by a previous dev_read_logs call."`
	LevelFilter         string `json:"level_filter,omitempty" jsonschema:"Filter log lines by level: INFO, WARN, or ERROR."`
	Regex               string `json:"regex,omitempty" jsonschema:"Optional Go regular expression to match against log lines."`
	MaxLines            int    `json:"max_lines,omitempty" jsonschema:"Maximum number of lines to return (default 200, max 2000)."`
	IncludeBridgeErrors bool   `json:"include_bridge_errors,omitempty" jsonschema:"Also opportunistically query in-memory bridge WARN/ERROR entries when STS2 is connected."`
}

type ReadLogsOutput struct {
	*launcher.LogResult
	BridgeErrors any `json:"bridge_errors,omitempty"`
}

type LaunchGameInput struct {
	ExtraArgs         []string `json:"extra_args,omitempty" jsonschema:"Optional extra CLI arguments forwarded to SlayTheSpire2."`
	WaitForMainMenuMs int      `json:"wait_for_main_menu_ms,omitempty" jsonschema:"Milliseconds to wait for bridge readiness and main menu (default 30000)."`
}

type ShutdownGameInput struct {
	SaveBeforeQuit *bool `json:"save_before_quit,omitempty" jsonschema:"Whether to save Profile 3 state before quitting (default true)."`
	TimeoutMs      int   `json:"timeout_ms,omitempty" jsonschema:"Milliseconds to wait for clean exit before falling back to SIGTERM/SIGKILL (default 10000)."`
}

type RestartGameInput struct {
	ExtraArgs         []string `json:"extra_args,omitempty" jsonschema:"Optional extra CLI arguments forwarded to SlayTheSpire2 on relaunch."`
	WaitForMainMenuMs int      `json:"wait_for_main_menu_ms,omitempty" jsonschema:"Milliseconds to wait for main menu after relaunch (default 30000)."`
}

func registerVerifyTools(server *mcp.Server, client launcher.BridgeClient, mgr *launcher.Manager, logReader *launcher.LogReader) {
	mcp.AddTool(server, &mcp.Tool{
		Name:        "dev_read_logs",
		Title:       "Read STS2 Logs",
		Description: "[verify] Tail and filter Slay the Spire 2's godot.log out-of-process (works even when STS2 is stopped or crashed).",
		Annotations: readOnlyAnnotations("Read STS2 Logs"),
	}, func(ctx context.Context, _ *mcp.CallToolRequest, in ReadLogsInput) (*mcp.CallToolResult, *ReadLogsOutput, error) {
		res, err := logReader.Read(launcher.LogQuery{
			SinceCursor: in.SinceCursor,
			LevelFilter: in.LevelFilter,
			Regex:       in.Regex,
			MaxLines:    in.MaxLines,
		})
		if err != nil {
			return nil, nil, err
		}
		out := &ReadLogsOutput{LogResult: res}
		if in.IncludeBridgeErrors && client != nil {
			var bridgeErrs map[string]any
			if callErr := client.Call(ctx, "verify/read_bridge_errors", map[string]any{
				"min_level":   in.LevelFilter,
				"max_entries": in.MaxLines,
			}, &bridgeErrs); callErr == nil {
				out.BridgeErrors = bridgeErrs
			}
		}
		return nil, out, nil
	})

	mcp.AddTool(server, &mcp.Tool{
		Name:        "dev_launch_game",
		Title:       "Launch STS2 Verify Instance",
		Description: "[verify] Launch Slay the Spire 2 in verify mode (Profile 3 locked, DailyRunUtility.UploadScore suppressed) and wait for main menu readiness.",
		Annotations: actionAnnotations("Launch STS2 Verify Instance"),
	}, func(ctx context.Context, _ *mcp.CallToolRequest, in LaunchGameInput) (*mcp.CallToolResult, *launcher.LaunchResult, error) {
		res, err := mgr.Launch(ctx, in.ExtraArgs, in.WaitForMainMenuMs)
		if err != nil {
			return nil, nil, err
		}
		return nil, res, nil
	})

	mcp.AddTool(server, &mcp.Tool{
		Name:        "dev_shutdown_game",
		Title:       "Shut Down STS2 Instance",
		Description: "[verify] Safely shut down the running STS2 instance on Godot's main thread via NGame.Instance.Quit(), falling back to SIGTERM/SIGKILL if hung.",
		Annotations: destructiveAnnotations("Shut Down STS2 Instance"),
	}, func(ctx context.Context, _ *mcp.CallToolRequest, in ShutdownGameInput) (*mcp.CallToolResult, *launcher.ShutdownResult, error) {
		save := true
		if in.SaveBeforeQuit != nil {
			save = *in.SaveBeforeQuit
		}
		res, err := mgr.Shutdown(ctx, save, in.TimeoutMs)
		if err != nil {
			return nil, nil, err
		}
		return nil, res, nil
	})

	mcp.AddTool(server, &mcp.Tool{
		Name:        "dev_restart_game",
		Title:       "Restart STS2 Verify Instance",
		Description: "[verify] Cleanly shut down and relaunch Slay the Spire 2 in verify mode while keeping this MCP server connected.",
		Annotations: destructiveAnnotations("Restart STS2 Verify Instance"),
	}, func(ctx context.Context, _ *mcp.CallToolRequest, in RestartGameInput) (*mcp.CallToolResult, *launcher.RestartResult, error) {
		res, err := mgr.Restart(ctx, in.ExtraArgs, in.WaitForMainMenuMs)
		if err != nil {
			return nil, nil, err
		}
		return nil, res, nil
	})

	registerVerifyDevTools(server, client, logReader)
}
