package tools

import (
	"context"
	"encoding/json"

	"github.com/modelcontextprotocol/go-sdk/mcp"
	"github.com/vmservice/sts2-mcp/internal/launcher"
)

func registerFairPlayResources(server *mcp.Server, client launcher.BridgeClient) {
	addJSONResource(server, "sts2://state/current", "Current Game State", "Fair-play projected STS2 state snapshot.", "state/get", nil, client)
	addJSONResource(server, "sts2://state/combat", "Current Combat Piles", "Combat hand and fair-play sorted draw, discard, exhaust, and play piles.", "state/combat_piles", nil, client)
	addJSONResource(server, "sts2://state/map", "Current Act Map", "Current act map layout, visible node types, and travelable coordinates.", "state/map", nil, client)
	addJSONResource(server, "sts2://state/deck", "Current Master Deck", "Master deck cards for the active run.", "state/deck", nil, client)
	addJSONResource(server, "sts2://knowledge/formulas", "STS2 Hook Formulas", "Authoritative Hook.ModifyDamage, ModifyBlock, ModifyHpLost, and ModifyEnergyCostInCombat pipelines.", "knowledge/formulas", nil, client)
	addJSONResource(server, "sts2://knowledge/acts", "STS2 Acts and Encounters", "Static ActModel encounter pools, bosses, events, and ancients.", "knowledge/acts", nil, client)
}

func addJSONResource(
	server *mcp.Server,
	uri string,
	name string,
	description string,
	method string,
	params any,
	client launcher.BridgeClient,
) {
	server.AddResource(&mcp.Resource{
		URI:         uri,
		Name:        name,
		Description: description,
		MIMEType:    "application/json",
	}, func(ctx context.Context, _ *mcp.ReadResourceRequest) (*mcp.ReadResourceResult, error) {
		var raw json.RawMessage
		if err := client.Call(ctx, method, params, &raw); err != nil {
			return nil, err
		}
		return &mcp.ReadResourceResult{
			Contents: []*mcp.ResourceContents{
				{
					URI:      uri,
					MIMEType: "application/json",
					Text:     string(raw),
				},
			},
		}, nil
	})
}
