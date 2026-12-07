package tools

import (
	"context"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"strings"

	"github.com/modelcontextprotocol/go-sdk/mcp"
	"github.com/vmservice/sts2-mcp/internal/launcher"
	"github.com/vmservice/sts2-mcp/internal/protocol"
)

type ActionWaitInput struct {
	WaitForIdle  *bool `json:"wait_for_idle,omitempty" jsonschema:"Wait for action executor quiescence or immediate choice/overlay/modal (default true)."`
	TimeoutMs    int   `json:"timeout_ms,omitempty" jsonschema:"Quiescence wait timeout in milliseconds (default 15000)."`
	IncludeState *bool `json:"include_state,omitempty" jsonschema:"Include projected fair-play game state in the result (default true)."`
}

func addForwardedTool[In, Out any](
	server *mcp.Server,
	name string,
	title string,
	description string,
	method string,
	annotations *mcp.ToolAnnotations,
	client launcher.BridgeClient,
) {
	mcp.AddTool(server, &mcp.Tool{
		Name:         name,
		Title:        title,
		Description:  description,
		Annotations:  annotations,
		OutputSchema: outputSchemaFor[Out](),
	}, func(ctx context.Context, _ *mcp.CallToolRequest, in In) (*mcp.CallToolResult, map[string]any, error) {
		var out map[string]any
		if err := client.Call(ctx, method, in, &out); err != nil {
			return nil, nil, err
		}
		return nil, out, nil
	})
}

type EmptyInput struct{}

type WaitForStateInput struct {
	Until     string   `json:"until,omitempty" jsonschema:"Target condition: idle, player_turn, choice, overlay, modal, map, main_menu, room, or non_transitioning."`
	Phases    []string `json:"phases,omitempty" jsonschema:"Optional list of BridgePhase names to match."`
	TimeoutMs int      `json:"timeout_ms,omitempty" jsonschema:"Wait timeout in milliseconds (default 15000)."`
}

type CombatPilesInput struct {
	Pile string `json:"pile,omitempty" jsonschema:"Optional pile filter: all, hand, draw, discard, exhaust, or play."`
}

type HoverTipsInput struct {
	CardIDs   []string `json:"card_ids,omitempty" jsonschema:"Card IDs or entries to fetch hover tips for."`
	RelicIDs  []string `json:"relic_ids,omitempty" jsonschema:"Relic IDs or entries to fetch hover tips for."`
	PotionIDs []string `json:"potion_ids,omitempty" jsonschema:"Potion IDs or entries to fetch hover tips for."`
	PowerIDs  []string `json:"power_ids,omitempty" jsonschema:"Power IDs or entries to fetch hover tips for."`
	Keywords  []string `json:"keywords,omitempty" jsonschema:"Card keyword names (e.g. Exhaust, Ethereal, Retain)."`
}

type CaptureScreenshotInput struct {
	NodePath     string `json:"node_path,omitempty" jsonschema:"Verify-mode only Godot scene tree node path to crop. Forbidden in play mode."`
	OutputPath   string `json:"output_path,omitempty" jsonschema:"Optional file path to write the captured PNG image to."`
	ReturnBase64 *bool  `json:"return_base64,omitempty" jsonschema:"Include inline base64 ImageContent in the MCP response (default true, or false when output_path is set)."`
}

type screenshotBridgeParams struct {
	NodePath string `json:"node_path,omitempty"`
}

type screenshotBridgeResult struct {
	Width      int    `json:"width"`
	Height     int    `json:"height"`
	MimeType   string `json:"mime_type"`
	DataBase64 string `json:"data_base64"`
}

func registerStateTools(server *mcp.Server, mode protocol.Mode, client launcher.BridgeClient) {
	addForwardedTool[EmptyInput, GameStateOutput](server, "get_game_state", "Get Game State", "Get the current fair-play redacted game state, active phase, player stats, combat/room/overlay/modal info.", "state/get", readOnlyAnnotations("Get Game State"), client)
	addForwardedTool[WaitForStateInput, GameStateOutput](server, "wait_for_state", "Wait for Game State", "Wait until the game reaches quiescence or matches a target phase or condition.", "state/wait", readOnlyAnnotations("Wait for Game State"), client)
	addForwardedTool[EmptyInput, DeckOutput](server, "get_deck", "Get Master Deck", "Get all cards in the player's master deck for the current run.", "state/deck", readOnlyAnnotations("Get Master Deck"), client)
	addForwardedTool[CombatPilesInput, CombatPilesOutput](server, "get_combat_piles", "Get Combat Piles", "Get combat piles; DrawPile is always fairly sorted matching STS2's deck/pile viewer.", "state/combat_piles", readOnlyAnnotations("Get Combat Piles"), client)
	addForwardedTool[EmptyInput, MapOutput](server, "get_map", "Get Act Map", "Get the current act map, visible node types, travelable coordinates, and edges without peeking unrevealed outcomes.", "state/map", readOnlyAnnotations("Get Act Map"), client)
	addForwardedTool[EmptyInput, RelicsAndPotionsOutput](server, "get_relics_and_potions", "Get Relics and Potions", "Get current relics (including hover_tips), potion belt slots, counters, and usage availability.", "state/relics_potions", readOnlyAnnotations("Get Relics and Potions"), client)
	addForwardedTool[HoverTipsInput, HoverTipsOutput](server, "get_hover_tips", "Get Hover Tips", "Resolve STS2 keyword and model hover tips for cards, relics, potions, powers, or keywords.", "state/hover_tips", readOnlyAnnotations("Get Hover Tips"), client)

	mcp.AddTool(server, &mcp.Tool{
		Name:        "capture_screenshot",
		Title:       "Capture Game Screenshot",
		Description: "Capture the current game viewport as a PNG image. Supports output_path and return_base64 (defaults to false when output_path is set); node_path is strictly forbidden in play mode.",
		Annotations: actionAnnotations("Capture Game Screenshot"),
	}, func(ctx context.Context, _ *mcp.CallToolRequest, in CaptureScreenshotInput) (*mcp.CallToolResult, any, error) {
		if mode == protocol.ModePlay && strings.TrimSpace(in.NodePath) != "" {
			return nil, nil, fmt.Errorf("ERR_MODE_FORBIDDEN: parameter 'node_path' for capture_screenshot is forbidden in 'play' mode")
		}
		var res screenshotBridgeResult
		if err := client.Call(ctx, "state/screenshot", screenshotBridgeParams{NodePath: in.NodePath}, &res); err != nil {
			return nil, nil, err
		}
		rawPng, err := base64.StdEncoding.DecodeString(res.DataBase64)
		if err != nil {
			return nil, nil, fmt.Errorf("decode screenshot base64: %w", err)
		}

		meta := map[string]any{
			"width":     res.Width,
			"height":    res.Height,
			"mime_type": res.MimeType,
		}
		if outPath := strings.TrimSpace(in.OutputPath); outPath != "" {
			if err := os.MkdirAll(filepath.Dir(outPath), 0o755); err != nil {
				return nil, nil, fmt.Errorf("create screenshot directory: %w", err)
			}
			if err := os.WriteFile(outPath, rawPng, 0o644); err != nil {
				return nil, nil, fmt.Errorf("write screenshot to %q: %w", outPath, err)
			}
			meta["output_path"] = outPath
		}

		metaJSON, _ := json.Marshal(meta)
		contents := []mcp.Content{
			&mcp.TextContent{Text: string(metaJSON)},
		}

		returnBase64 := strings.TrimSpace(in.OutputPath) == ""
		if in.ReturnBase64 != nil {
			returnBase64 = *in.ReturnBase64
		}
		if returnBase64 {
			contents = append(contents, &mcp.ImageContent{Data: rawPng, MIMEType: res.MimeType})
		}

		return &mcp.CallToolResult{
			Content: contents,
		}, nil, nil
	})
}
