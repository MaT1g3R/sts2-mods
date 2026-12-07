using System.IO;
using System.Linq;
using System.Text.Json;
using Sts2McpBridge.Actions;
using Sts2McpBridge.Ipc;
using Sts2McpBridge.Verify;
using Xunit;

namespace Sts2McpBridge.Tests;

public sealed class Phase2ProtocolGoldenTests
{
    public static readonly string[] ExpectedPhase2Methods =
    {
        "verify/console_exec",
        "verify/console_list_commands",
        "verify/console_complete",
        "verify/setup_scenario",
        "verify/modify_player",
        "verify/modify_cards",
        "verify/modify_relics_potions",
        "verify/modify_powers",
        "verify/jump",
        "verify/combat_control",
        "verify/set_speed",
        "verify/unlock_progress",
        "verify/inspect_rng",
        "verify/save_snapshot",
        "verify/load_snapshot",
        "verify/inspect_state_full",
        "verify/inspect_scene_tree",
        "verify/read_node_property",
        "verify/ui_interact",
        "verify/inspect_mods",
        "verify/inspect_harmony_patches",
        "verify/hot_reload",
        "verify/event_trace",
        "verify/assert_invariants",
        "verify/read_bridge_errors",
    };

    private static readonly string[] ExpectedVerifyResources =
    {
        "sts2://dev/state/full",
        "sts2://dev/mods",
        "sts2://dev/logs/tail",
    };

    [Fact]
    public void ProtocolSpecContainsAllPhase2VerifyMethodsAndResources()
    {
        string specPath = Path.Combine(TestPaths.ProtocolDir, "protocol.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(specPath));
        JsonElement root = doc.RootElement;

        JsonElement methods = root.GetProperty("methods");
        foreach (string method in ExpectedPhase2Methods)
        {
            Assert.True(methods.TryGetProperty(method, out JsonElement entry), $"Missing method {method} in protocol.json");
            string[] modes = entry.GetProperty("modes").EnumerateArray().Select(static x => x.GetString()!).ToArray();
            Assert.Equal(new[] { "verify" }, modes);
            Assert.True(entry.GetProperty("requires_auth").GetBoolean());
            Assert.True(entry.GetProperty("requires_profile_3").GetBoolean());
        }

        string[] verifyResources = root.GetProperty("verify_mcp_resources").EnumerateArray().Select(static x => x.GetString()!).ToArray();
        foreach (string uri in ExpectedVerifyResources)
        {
            Assert.Contains(uri, verifyResources);
        }

        string[] playResources = root.GetProperty("mcp_resources").EnumerateArray().Select(static x => x.GetString()!).ToArray();
        foreach (string uri in ExpectedVerifyResources)
        {
            Assert.DoesNotContain(uri, playResources);
        }
    }

    [Fact]
    public void Phase2GoldenFixturesRoundTripCleanly()
    {
        RpcRequest? consoleReq = ReadFixture<RpcRequest>("verify_console_exec_request.json");
        ConsoleExecParams? consoleParams = consoleReq!.Params!.Value.Deserialize<ConsoleExecParams>(ProtocolJson.Options);
        Assert.Equal("gold 100", consoleParams!.Command);
        Assert.True(consoleParams.AwaitTask);

        RpcResponse? consoleResp = ReadFixture<RpcResponse>("verify_console_exec_response.json");
        ConsoleExecResult? consoleRes = JsonSerializer.SerializeToElement(consoleResp!.Result, ProtocolJson.Options).Deserialize<ConsoleExecResult>(ProtocolJson.Options);
        Assert.True(consoleRes!.Success);
        Assert.True(consoleRes.TaskCompleted);

        RpcRequest? scenarioReq = ReadFixture<RpcRequest>("verify_setup_scenario_request.json");
        SetupScenarioParams? scenarioParams = scenarioReq!.Params!.Value.Deserialize<SetupScenarioParams>(ProtocolJson.Options);
        Assert.Equal("IRONCLAD", scenarioParams!.Character);
        Assert.True(scenarioParams.UnlockAll);
        Assert.Equal(["PEN_NIB"], scenarioParams.Relics);

        RpcRequest? treeReq = ReadFixture<RpcRequest>("verify_inspect_scene_tree_request.json");
        InspectSceneTreeParams? treeParams = treeReq!.Params!.Value.Deserialize<InspectSceneTreeParams>(ProtocolJson.Options);
        Assert.Equal("NRunHistory", treeParams!.TypeFilter);

        RpcRequest? uiReq = ReadFixture<RpcRequest>("verify_ui_interact_request.json");
        UiInteractParams? uiParams = uiReq!.Params!.Value.Deserialize<UiInteractParams>(ProtocolJson.Options);
        Assert.Equal("right_click", uiParams!.Action);

        RpcResponse? uiResp = ReadFixture<RpcResponse>("verify_ui_interact_response.json");
        ActionOutcome? outcome = JsonSerializer.SerializeToElement(uiResp!.Result, ProtocolJson.Options).Deserialize<ActionOutcome>(ProtocolJson.Options);
        Assert.True(outcome!.Ok);
        Assert.Equal("ui_interact:right_click", outcome.Action);

        RpcRequest? invReq = ReadFixture<RpcRequest>("verify_assert_invariants_request.json");
        AssertInvariantsParams? invParams = invReq!.Params!.Value.Deserialize<AssertInvariantsParams>(ProtocolJson.Options);
        Assert.True(invParams!.CheckScreenInvariants);
        Assert.Equal(0L, invParams.SinceBridgeErrorSeq);
    }

    private static T? ReadFixture<T>(string fileName)
    {
        string path = Path.Combine(TestPaths.ProtocolDir, "fixtures", fileName);
        Assert.True(File.Exists(path), $"Missing fixture {path}");
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), ProtocolJson.Options);
    }
}
