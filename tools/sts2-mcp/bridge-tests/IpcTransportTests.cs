using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Sts2McpBridge.Config;
using Sts2McpBridge.Ipc;
using Xunit;

namespace Sts2McpBridge.Tests;

public sealed class IpcTransportTests
{
    [Fact]
    public async Task UdsServerEnforcesPermissionsAuthAndCleanup()
    {
        string runtimeDir = Path.Combine(Path.GetTempPath(), $"sts2-mcp-test-{Guid.NewGuid():N}");
        string token = BridgeConfig.GenerateAuthToken();
        var config = new BridgeConfig(
            BridgeMode.Play,
            runtimeDir,
            tcpPort: 0,
            enableUds: !OperatingSystem.IsWindows(),
            authToken: token,
            pid: 424242);

        var router = new BridgeRouter(
            config.Mode,
            config.AuthToken,
            config.Pid,
            statusHandler: _ => Task.FromResult(new StatusResult
            {
                Connected = true,
                Mode = config.Mode.ToWireString(),
                Pid = config.Pid,
                ModManagerState = "Initialized"
            }),
            shutdownHandler: (save, _) => Task.FromResult(new VerifyShutdownResult
            {
                Ok = true,
                Quitting = true,
                ProfileId = 3,
                SaveBeforeQuit = save
            }),
            profileProvider: () => new ProfileSnapshot(true, 1));

        try
        {
            using (var server = new BridgeIpcServer(config, router))
            {
                server.Start();

                Assert.True(File.Exists(config.TokenPath));
                Assert.Equal(token, File.ReadAllText(config.CurrentTokenPath).Trim());

                if (!OperatingSystem.IsWindows())
                {
                    UnixFileMode tokenMode = File.GetUnixFileMode(config.TokenPath);
                    Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, tokenMode);

                    Assert.True(File.Exists(config.CurrentSocketPath));
                    UnixFileMode sockMode = File.GetUnixFileMode(config.SocketPath);
                    Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, sockMode);

                    byte[] rawTokenBytes = File.ReadAllBytes(config.TokenPath);
                    Assert.Equal(Encoding.ASCII.GetBytes(token + "\n"), rawTokenBytes);

                    using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                    await client.ConnectAsync(new UnixDomainSocketEndPoint(config.CurrentSocketPath));
                    await using var stream = new NetworkStream(client, ownsSocket: false);
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    await using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };

                    // Unauthenticated status must fail.
                    await writer.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"system/status","params":{}}""");
                    string? unauthLine = await reader.ReadLineAsync();
                    RpcResponse? unauthResp = JsonSerializer.Deserialize<RpcResponse>(unauthLine!, ProtocolJson.Options);
                    Assert.Equal(RpcErrorCodes.Unauthorized, unauthResp?.Error?.Code);

                    // Authenticate via system/auth.
                    string authLineReq = JsonSerializer.Serialize(new
                    {
                        jsonrpc = "2.0",
                        id = 2,
                        method = "system/auth",
                        @params = new { token }
                    });
                    await writer.WriteLineAsync(authLineReq);
                    string? authLineResp = await reader.ReadLineAsync();
                    RpcResponse? authResp = JsonSerializer.Deserialize<RpcResponse>(authLineResp!, ProtocolJson.Options);
                    Assert.Null(authResp?.Error);

                    // Status now succeeds.
                    await writer.WriteLineAsync("""{"jsonrpc":"2.0","id":3,"method":"system/status","params":{}}""");
                    string? statusLine = await reader.ReadLineAsync();
                    RpcResponse? statusResp = JsonSerializer.Deserialize<RpcResponse>(statusLine!, ProtocolJson.Options);
                    Assert.Null(statusResp?.Error);
                    var statusJson = Assert.IsType<JsonElement>(statusResp!.Result);
                    Assert.Equal("play", statusJson.GetProperty("mode").GetString());

                    // verify/shutdown is forbidden in play mode.
                    await writer.WriteLineAsync("""{"jsonrpc":"2.0","id":4,"method":"verify/shutdown","params":{}}""");
                    string? verifyLine = await reader.ReadLineAsync();
                    RpcResponse? verifyResp = JsonSerializer.Deserialize<RpcResponse>(verifyLine!, ProtocolJson.Options);
                    Assert.Equal(RpcErrorCodes.ModeForbidden, verifyResp?.Error?.Code);
                }
            }

            Assert.False(File.Exists(config.SocketPath));
            Assert.False(File.Exists(config.TokenPath));
            Assert.False(File.Exists(config.CurrentSocketPath));
            Assert.False(File.Exists(config.CurrentTokenPath));
        }
        finally
        {
            if (Directory.Exists(runtimeDir))
            {
                Directory.Delete(runtimeDir, recursive: true);
            }
        }
    }
}
