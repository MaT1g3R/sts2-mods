using System.Text.Json;
using Sts2McpBridge.Config;
using Sts2McpBridge.Ipc;
using Xunit;

namespace Sts2McpBridge.Tests;

public sealed class ProtocolGoldenTests
{
    private static string ProtocolDir => TestPaths.ProtocolDir;

    [Fact]
    public void ProtocolSpecMatchesBridgeConstants()
    {
        string specPath = Path.Combine(ProtocolDir, "protocol.json");
        Assert.True(File.Exists(specPath), $"Missing protocol spec at {specPath}");

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(specPath));
        JsonElement root = doc.RootElement;

        Assert.Equal(BridgeConfig.ProtocolVersion, root.GetProperty("protocol_version").GetString());
        Assert.Equal("ndjson", root.GetProperty("framing").GetString());
        Assert.Equal("play", root.GetProperty("default_mode").GetString());
        Assert.Equal(BridgeConfig.VerifyProfileId, root.GetProperty("verify_profile_id").GetInt32());

        JsonElement ports = root.GetProperty("ports");
        Assert.Equal(BridgeConfig.DefaultTcpPort, ports.GetProperty("tcp_default").GetInt32());
        int[] avoided = ports.GetProperty("avoid").EnumerateArray().Select(e => e.GetInt32()).ToArray();
        Assert.Contains(BridgeConfig.ForbiddenRelicsPort, avoided);
        Assert.Contains(BridgeConfig.ForbiddenMultiplayerPort, avoided);

        JsonElement codes = root.GetProperty("error_codes");
        Assert.Equal(RpcErrorCodes.ParseError, codes.GetProperty("PARSE_ERROR").GetInt32());
        Assert.Equal(RpcErrorCodes.InvalidRequest, codes.GetProperty("INVALID_REQUEST").GetInt32());
        Assert.Equal(RpcErrorCodes.MethodNotFound, codes.GetProperty("METHOD_NOT_FOUND").GetInt32());
        Assert.Equal(RpcErrorCodes.InvalidParams, codes.GetProperty("INVALID_PARAMS").GetInt32());
        Assert.Equal(RpcErrorCodes.InternalError, codes.GetProperty("INTERNAL_ERROR").GetInt32());
        Assert.Equal(RpcErrorCodes.Unauthorized, codes.GetProperty("ERR_UNAUTHORIZED").GetInt32());
        Assert.Equal(RpcErrorCodes.ModeForbidden, codes.GetProperty("ERR_MODE_FORBIDDEN").GetInt32());
        Assert.Equal(RpcErrorCodes.WrongProfile, codes.GetProperty("ERR_WRONG_PROFILE").GetInt32());
        Assert.Equal(RpcErrorCodes.NotReady, codes.GetProperty("ERR_NOT_READY").GetInt32());
        Assert.Equal(RpcErrorCodes.Timeout, codes.GetProperty("ERR_TIMEOUT").GetInt32());
        Assert.Equal(RpcErrorCodes.Shutdown, codes.GetProperty("ERR_SHUTDOWN").GetInt32());
    }

    [Fact]
    public void GoldenAuthRequestAndResponseRoundTrip()
    {
        RpcRequest? req = ReadFixture<RpcRequest>("auth_request.json");
        Assert.NotNull(req);
        Assert.Equal("2.0", req!.JsonRpc);
        Assert.Equal("system/auth", req.Method);
        AuthParams? authParams = req.Params!.Value.Deserialize<AuthParams>(ProtocolJson.Options);
        Assert.Equal("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", authParams?.Token);

        RpcResponse? resp = ReadFixture<RpcResponse>("auth_response.json");
        Assert.NotNull(resp);
        Assert.Null(resp!.Error);
        var resultElem = Assert.IsType<JsonElement>(resp.Result);
        AuthResult? authResult = resultElem.Deserialize<AuthResult>(ProtocolJson.Options);
        Assert.NotNull(authResult);
        Assert.True(authResult!.Authenticated);
        Assert.Equal("verify", authResult.Mode);
        Assert.Equal(4242, authResult.Pid);
        Assert.Equal(BridgeConfig.ProtocolVersion, authResult.ProtocolVersion);
    }

    [Fact]
    public void GoldenStatusResponseMatchesSchema()
    {
        RpcRequest? req = ReadFixture<RpcRequest>("status_request.json");
        Assert.Equal("system/status", req?.Method);

        RpcResponse? resp = ReadFixture<RpcResponse>("status_response.json");
        Assert.NotNull(resp);
        var resultElem = Assert.IsType<JsonElement>(resp!.Result);
        StatusResult? status = resultElem.Deserialize<StatusResult>(ProtocolJson.Options);
        Assert.NotNull(status);
        Assert.True(status!.Connected);
        Assert.Equal("verify", status.Mode);
        Assert.Equal(3, status.ProfileId);
        Assert.True(status.MainMenuReady);
        Assert.True(status.DeferredStartupComplete);
        Assert.True(status.HudBadgeAttached);
        Assert.Single(status.Mods);
        Assert.Equal("Sts2McpBridge", status.Mods[0].Id);
        Assert.False(status.Mods[0].AffectsGameplay);
    }

    [Fact]
    public void GoldenVerifyShutdownFixturesRoundTrip()
    {
        RpcRequest? req = ReadFixture<RpcRequest>("verify_shutdown_request.json");
        Assert.Equal("verify/shutdown", req?.Method);
        VerifyShutdownParams? args = req!.Params!.Value.Deserialize<VerifyShutdownParams>(ProtocolJson.Options);
        Assert.True(args?.SaveBeforeQuit);

        RpcResponse? resp = ReadFixture<RpcResponse>("verify_shutdown_response.json");
        var resultElem = Assert.IsType<JsonElement>(resp!.Result);
        VerifyShutdownResult? result = resultElem.Deserialize<VerifyShutdownResult>(ProtocolJson.Options);
        Assert.NotNull(result);
        Assert.True(result!.Ok);
        Assert.True(result.Quitting);
        Assert.Equal(3, result.ProfileId);
        Assert.True(result.SaveBeforeQuit);
    }

    [Theory]
    [InlineData("auth_unauthorized_error.json", RpcErrorCodes.Unauthorized)]
    [InlineData("mode_forbidden_error.json", RpcErrorCodes.ModeForbidden)]
    [InlineData("wrong_profile_error.json", RpcErrorCodes.WrongProfile)]
    [InlineData("method_not_found_error.json", RpcErrorCodes.MethodNotFound)]
    public void GoldenErrorFixturesMatchExpectedCodes(string fileName, int expectedCode)
    {
        RpcResponse? resp = ReadFixture<RpcResponse>(fileName);
        Assert.NotNull(resp);
        Assert.Null(resp!.Result);
        Assert.NotNull(resp.Error);
        Assert.Equal(expectedCode, resp.Error!.Code);
        Assert.False(string.IsNullOrWhiteSpace(resp.Error.Message));
    }

    private static T? ReadFixture<T>(string fileName)
    {
        string path = Path.Combine(ProtocolDir, "fixtures", fileName);
        Assert.True(File.Exists(path), $"Missing fixture {path}");
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), ProtocolJson.Options);
    }
}
