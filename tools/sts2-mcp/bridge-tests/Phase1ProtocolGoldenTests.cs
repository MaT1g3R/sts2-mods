using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Sts2McpBridge.Actions;
using Sts2McpBridge.Ipc;
using Sts2McpBridge.Knowledge;
using Sts2McpBridge.State;
using Xunit;

namespace Sts2McpBridge.Tests;

public sealed class Phase1ProtocolGoldenTests
{
    private static readonly string[] ExpectedPhase1Methods =
    {
        "state/get",
        "state/wait",
        "state/deck",
        "state/combat_piles",
        "state/map",
        "state/relics_potions",
        "state/hover_tips",
        "state/screenshot",
        "knowledge/catalogue",
        "knowledge/acts",
        "knowledge/monster_moveset",
        "knowledge/formulas",
        "knowledge/preview_combat",
        "action/respond_modal",
        "action/start_run",
        "action/continue_run",
        "action/abandon_run",
        "action/navigate_menu",
        "action/close_capstone",
        "action/play_card",
        "action/use_potion",
        "action/discard_potion",
        "action/end_turn",
        "action/choose_combat_option",
        "action/select_hand_cards",
        "action/select_combat_pile_cards",
        "action/select_combat_grid_cards",
        "action/choose_map_node",
        "action/choose_event_option",
        "action/crystal_sphere",
        "action/shop",
        "action/rest_site",
        "action/treasure",
        "action/claim_reward",
        "action/proceed_rewards",
        "action/select_overlay_choice",
    };

    private static readonly string[] ExpectedResources =
    {
        "sts2://state/current",
        "sts2://state/combat",
        "sts2://state/map",
        "sts2://state/deck",
        "sts2://knowledge/formulas",
        "sts2://knowledge/acts",
    };

    [Fact]
    public void ProtocolSpecContainsAllPhase1MethodsResourcesAndErrorCodes()
    {
        string specPath = Path.Combine(TestPaths.ProtocolDir, "protocol.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(specPath));
        JsonElement root = doc.RootElement;

        JsonElement codes = root.GetProperty("error_codes");
        Assert.Equal(RpcErrorCodes.InvalidAction, codes.GetProperty("ERR_INVALID_ACTION").GetInt32());

        JsonElement methods = root.GetProperty("methods");
        foreach (string method in ExpectedPhase1Methods)
        {
            Assert.True(methods.TryGetProperty(method, out JsonElement entry), $"Missing method {method} in protocol.json");
            string[] modes = entry.GetProperty("modes").EnumerateArray().Select(static x => x.GetString()!).ToArray();
            Assert.Equal(new[] { "play", "verify" }, modes);
            Assert.False(entry.GetProperty("requires_profile_3").GetBoolean());
        }

        string[] resources = root.GetProperty("mcp_resources").EnumerateArray().Select(static x => x.GetString()!).ToArray();
        foreach (string uri in ExpectedResources)
        {
            Assert.Contains(uri, resources);
        }
    }

    [Fact]
    public void Phase1GoldenFixturesRoundTripCleanly()
    {
        RpcRequest? stateReq = ReadFixture<RpcRequest>("state_get_request.json");
        Assert.NotNull(stateReq);
        Assert.Equal("state/get", stateReq!.Method);

        RpcResponse? stateResp = ReadFixture<RpcResponse>("state_get_response.json");
        FairPlayGameState? gameState = JsonSerializer.SerializeToElement(stateResp!.Result, ProtocolJson.Options).Deserialize<FairPlayGameState>(ProtocolJson.Options);
        Assert.NotNull(gameState);
        Assert.Equal("CombatPlayerTurn", gameState!.Phase);
        Assert.True(gameState.InRun);

        RpcRequest? playReq = ReadFixture<RpcRequest>("play_card_request.json");
        PlayCardParams? playParams = playReq!.Params!.Value.Deserialize<PlayCardParams>(ProtocolJson.Options);
        Assert.Equal(0, playParams!.HandIndex);
        Assert.Equal(2u, playParams.TargetCombatId);

        RpcResponse? playResp = ReadFixture<RpcResponse>("play_card_response.json");
        ActionOutcome? outcome = JsonSerializer.SerializeToElement(playResp!.Result, ProtocolJson.Options).Deserialize<ActionOutcome>(ProtocolJson.Options);
        Assert.True(outcome!.Ok);
        Assert.Equal("play_card", outcome.Action);

        RpcRequest? catReq = ReadFixture<RpcRequest>("knowledge_catalogue_request.json");
        CatalogueRequestParams? catParams = catReq!.Params!.Value.Deserialize<CatalogueRequestParams>(ProtocolJson.Options);
        Assert.Equal("cards", catParams!.Category);
        Assert.True(catParams.IncludeUpgraded);

        RpcResponse? catResp = ReadFixture<RpcResponse>("knowledge_catalogue_response.json");
        CatalogueResult? catResult = JsonSerializer.SerializeToElement(catResp!.Result, ProtocolJson.Options).Deserialize<CatalogueResult>(ProtocolJson.Options);
        Assert.Single(catResult!.Entries);

        RpcResponse? errResp = ReadFixture<RpcResponse>("screenshot_node_path_forbidden_error.json");
        Assert.Equal(RpcErrorCodes.ModeForbidden, errResp!.Error!.Code);
    }

    private static T? ReadFixture<T>(string fileName)
    {
        string path = Path.Combine(TestPaths.ProtocolDir, "fixtures", fileName);
        Assert.True(File.Exists(path), $"Missing fixture {path}");
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), ProtocolJson.Options);
    }
}
