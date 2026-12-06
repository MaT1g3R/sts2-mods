using System.Runtime.CompilerServices;
using System.Text.Json;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using Sts2McpBridge.Config;
using Sts2McpBridge.Ipc;
using Sts2McpBridge.Runtime;
using Xunit;

namespace Sts2McpBridge.Tests;

public sealed class ModeAndProfileGuardTests
{
    [Fact]
    public void ModeDefaultsToPlayWhenNothingConfigured()
    {
        string missingConfig = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.json");
        BridgeConfig config = BridgeConfig.LoadFromEnvironment(
            commandLineArgs: ["Sts2.exe"],
            getEnv: _ => null,
            configFilePath: missingConfig,
            pidOverride: 100);

        Assert.Equal(BridgeMode.Play, config.Mode);
        Assert.Equal(BridgeConfig.DefaultTcpPort, config.TcpPort);
        Assert.True(config.AuthToken.Length >= 64);
    }

    [Fact]
    public void ModePrecedenceCliOverridesEnvAndFile()
    {
        string tmpConfig = Path.Combine(Path.GetTempPath(), $"cfg-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tmpConfig, """{"mode":"verify"}""");

            BridgeMode cliPlayWins = BridgeConfig.LoadFromEnvironment(
                commandLineArgs: ["--sts2-mcp-mode=play"],
                getEnv: k => k == "STS2_MCP_MODE" ? "verify" : null,
                configFilePath: tmpConfig,
                pidOverride: 101).Mode;
            Assert.Equal(BridgeMode.Play, cliPlayWins);

            BridgeMode cliSpaceArgVerify = BridgeConfig.LoadFromEnvironment(
                commandLineArgs: ["--sts2-mcp-mode", "verify"],
                getEnv: k => k == "STS2_MCP_MODE" ? "play" : null,
                configFilePath: tmpConfig,
                pidOverride: 102).Mode;
            Assert.Equal(BridgeMode.Verify, cliSpaceArgVerify);

            BridgeMode envOverridesFile = BridgeConfig.LoadFromEnvironment(
                commandLineArgs: [],
                getEnv: k => k == "STS2_MCP_MODE" ? "play" : null,
                configFilePath: tmpConfig,
                pidOverride: 103).Mode;
            Assert.Equal(BridgeMode.Play, envOverridesFile);

            BridgeMode fileUsedWhenNoCliOrEnv = BridgeConfig.LoadFromEnvironment(
                commandLineArgs: [],
                getEnv: _ => null,
                configFilePath: tmpConfig,
                pidOverride: 104).Mode;
            Assert.Equal(BridgeMode.Verify, fileUsedWhenNoCliOrEnv);
        }
        finally
        {
            if (File.Exists(tmpConfig)) File.Delete(tmpConfig);
        }
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("VERIFY_ADMIN")]
    [InlineData("")]
    public void InvalidModeStringsNeverEscalateToVerify(string rawMode)
    {
        BridgeMode mode = BridgeConfig.LoadFromEnvironment(
            commandLineArgs: [$"--sts2-mcp-mode={rawMode}"],
            getEnv: _ => rawMode,
            configFilePath: Path.Combine(Path.GetTempPath(), $"none-{Guid.NewGuid():N}.json"),
            pidOverride: 105).Mode;

        Assert.Equal(BridgeMode.Play, mode);
    }

    [Theory]
    [InlineData(BridgeConfig.ForbiddenRelicsPort)]
    [InlineData(BridgeConfig.ForbiddenMultiplayerPort)]
    public void ForbiddenPortsAreRejected(int port)
    {
        Assert.Throws<ArgumentException>(() => BridgeConfig.ValidateTcpPort(port));
    }

    [Fact]
    public async Task RouterRejectsUnauthenticatedAndBadTokens()
    {
        BridgeRouter router = CreateRouter(BridgeMode.Verify, "secret-token", new ProfileSnapshot(true, 3));
        var session = new ConnectionSession();

        RpcResponse unauthStatus = await router.HandleLineAsync(
            """{"jsonrpc":"2.0","id":1,"method":"system/status","params":{}}""",
            session,
            CancellationToken.None);
        Assert.Equal(RpcErrorCodes.Unauthorized, unauthStatus.Error?.Code);

        RpcResponse badAuth = await router.HandleLineAsync(
            """{"jsonrpc":"2.0","id":2,"method":"system/auth","params":{"token":"wrong"}}""",
            session,
            CancellationToken.None);
        Assert.Equal(RpcErrorCodes.Unauthorized, badAuth.Error?.Code);
        Assert.False(session.IsAuthenticated);

        RpcResponse goodAuth = await router.HandleLineAsync(
            """{"jsonrpc":"2.0","id":3,"method":"system/auth","params":{"token":"secret-token"}}""",
            session,
            CancellationToken.None);
        Assert.Null(goodAuth.Error);
        Assert.True(session.IsAuthenticated);
    }

    [Fact]
    public async Task PlayModeForbidsVerifyRoutesEvenOnProfile3()
    {
        bool shutdownInvoked = false;
        BridgeRouter router = CreateRouter(
            BridgeMode.Play,
            "secret-token",
            new ProfileSnapshot(true, 3),
            onShutdown: _ => shutdownInvoked = true);

        ConnectionSession session = await AuthenticateAsync(router, "secret-token");

        RpcResponse shutdownResp = await router.HandleLineAsync(
            """{"jsonrpc":"2.0","id":10,"method":"verify/shutdown","params":{}}""",
            session,
            CancellationToken.None);

        Assert.False(shutdownInvoked);
        Assert.Equal(RpcErrorCodes.ModeForbidden, shutdownResp.Error?.Code);

        RpcResponse anyVerifyResp = await router.HandleLineAsync(
            """{"jsonrpc":"2.0","id":11,"method":"verify/anything_future","params":{}}""",
            session,
            CancellationToken.None);
        Assert.Equal(RpcErrorCodes.ModeForbidden, anyVerifyResp.Error?.Code);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public async Task VerifyModeRejectsVerifyRoutesWhenNotOnProfile3(bool initialized, int? profileId)
    {
        bool shutdownInvoked = false;
        BridgeRouter router = CreateRouter(
            BridgeMode.Verify,
            "secret-token",
            new ProfileSnapshot(initialized, profileId),
            onShutdown: _ => shutdownInvoked = true);

        ConnectionSession session = await AuthenticateAsync(router, "secret-token");

        RpcResponse resp = await router.HandleLineAsync(
            """{"jsonrpc":"2.0","id":20,"method":"verify/shutdown","params":{}}""",
            session,
            CancellationToken.None);

        Assert.False(shutdownInvoked);
        Assert.Equal(RpcErrorCodes.WrongProfile, resp.Error?.Code);
    }

    [Fact]
    public async Task VerifyModeAllowsVerifyShutdownOnProfile3()
    {
        bool? observedSave = null;
        BridgeRouter router = CreateRouter(
            BridgeMode.Verify,
            "secret-token",
            new ProfileSnapshot(true, 3),
            onShutdown: save => observedSave = save);

        ConnectionSession session = await AuthenticateAsync(router, "secret-token");

        RpcResponse resp = await router.HandleLineAsync(
            """{"jsonrpc":"2.0","id":21,"method":"verify/shutdown","params":{"save_before_quit":false}}""",
            session,
            CancellationToken.None);

        Assert.Null(resp.Error);
        Assert.False(observedSave);
        VerifyShutdownResult result = Assert.IsType<VerifyShutdownResult>(resp.Result);
        Assert.True(result.Ok);
        Assert.True(result.Quitting);
        Assert.Equal(3, result.ProfileId);
        Assert.False(result.SaveBeforeQuit);
    }

    [Fact]
    public async Task RouterReturnsStandardJsonRpcErrors()
    {
        BridgeRouter router = CreateRouter(BridgeMode.Play, "secret-token", new ProfileSnapshot(true, 1));
        ConnectionSession session = await AuthenticateAsync(router, "secret-token");

        RpcResponse parseErr = await router.HandleLineAsync("{not-json", session, CancellationToken.None);
        Assert.Equal(RpcErrorCodes.ParseError, parseErr.Error?.Code);

        RpcResponse invalidReq = await router.HandleLineAsync("""{"jsonrpc":"1.0","id":1,"method":"system/status"}""", session, CancellationToken.None);
        Assert.Equal(RpcErrorCodes.InvalidRequest, invalidReq.Error?.Code);

        RpcResponse notFound = await router.HandleLineAsync("""{"jsonrpc":"2.0","id":2,"method":"system/unknown"}""", session, CancellationToken.None);
        Assert.Equal(RpcErrorCodes.MethodNotFound, notFound.Error?.Code);
    }

    [Fact]
    public void VerifyGuardsEnforceProfile3AndSuppressDailyUploadOnlyInVerifyMode()
    {
        var store = new InMemorySaveStore();
        var saveManager = (SaveManager)RuntimeHelpers.GetUninitializedObject(typeof(SaveManager));
        var historyManager = new RunHistorySaveManager(store, null!, saveManager);
        VerifyProfileGuard.CurrentProfileIdField!.SetValue(saveManager, 1);
        VerifyProfileGuard.RunHistorySaveManagerField!.SetValue(saveManager, historyManager);
        Assert.Equal(1, saveManager.CurrentProfileId);

        // Play mode leaves profile untouched.
        Assert.False(VerifyProfileGuard.ApplyVerifyProfileOverride(BridgeMode.Play, saveManager));
        Assert.Equal(1, saveManager.CurrentProfileId);

        // Verify Postfix overrides _currentProfileId = 3 and initializes Profile 3's history directory.
        Assert.True(VerifyProfileGuard.ApplyVerifyProfileOverride(BridgeMode.Verify, saveManager));
        Assert.Equal(3, saveManager.CurrentProfileId);
        Assert.Contains(store.CreatedDirectories, d => d.Contains("profile3", StringComparison.OrdinalIgnoreCase));

        Assert.True(VerifyDailyUploadGuard.ShouldAllowUpload(BridgeMode.Play, out Task? playTask));
        Assert.Null(playTask);

        Assert.False(VerifyDailyUploadGuard.ShouldAllowUpload(BridgeMode.Verify, out Task? verifyTask));
        Assert.NotNull(verifyTask);
        Assert.True(verifyTask!.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task PumpDetachCancelsPendingWorkInsteadOfExecutingIt()
    {
        var pump = new MainThreadPump(BridgeMode.Verify);
        bool executed = false;

        Task<int> pendingTask = pump.EnqueueForTest(() =>
        {
            executed = true;
            return 42;
        });

        pump.Detach();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await pendingTask);
        Assert.False(executed);
    }

    private sealed class InMemorySaveStore : ISaveStore
    {
        private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
        public HashSet<string> CreatedDirectories { get; } = new(StringComparer.Ordinal);

        public string? ReadFile(string path) => _files.TryGetValue(path, out string? content) ? content : null;
        public Task<string?> ReadFileAsync(string path) => Task.FromResult(ReadFile(path));
        public void WriteFile(string path, string content) => _files[path] = content;
        public void WriteFile(string path, byte[] content) => _files[path] = Convert.ToBase64String(content);
        public Task WriteFileAsync(string path, string content) { WriteFile(path, content); return Task.CompletedTask; }
        public Task WriteFileAsync(string path, byte[] content) { WriteFile(path, content); return Task.CompletedTask; }
        public bool FileExists(string path) => _files.ContainsKey(path);
        public bool DirectoryExists(string path) => CreatedDirectories.Contains(path);
        public void DeleteFile(string path) => _files.Remove(path);
        public void RenameFile(string sourcePath, string destinationPath)
        {
            if (_files.Remove(sourcePath, out string? value)) _files[destinationPath] = value;
        }
        public string[] GetFilesInDirectory(string directoryPath) => [];
        public string[] GetDirectoriesInDirectory(string directoryPath) => [];
        public void CreateDirectory(string directoryPath) => CreatedDirectories.Add(directoryPath);
        public void DeleteDirectory(string directoryPath) => CreatedDirectories.Remove(directoryPath);
        public void DeleteTemporaryFiles(string directoryPath) { }
        public DateTimeOffset GetLastModifiedTime(string path) => DateTimeOffset.UtcNow;
        public int GetFileSize(string path) => _files.TryGetValue(path, out string? content) ? content.Length : 0;
        public void SetLastModifiedTime(string path, DateTimeOffset time) { }
        public string GetFullPath(string filename) => $"/mem/{filename}";
    }

    private static async Task<ConnectionSession> AuthenticateAsync(BridgeRouter router, string token)
    {
        var session = new ConnectionSession();
        RpcResponse auth = await router.HandleLineAsync(
            JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 0, method = "system/auth", @params = new { token } }),
            session,
            CancellationToken.None);
        Assert.Null(auth.Error);
        Assert.True(session.IsAuthenticated);
        return session;
    }

    private static BridgeRouter CreateRouter(
        BridgeMode mode,
        string token,
        ProfileSnapshot profile,
        Action<bool>? onShutdown = null)
    {
        return new BridgeRouter(
            mode,
            token,
            pid: 999,
            statusHandler: _ => Task.FromResult(new StatusResult
            {
                Connected = true,
                Mode = mode.ToWireString(),
                Pid = 999,
                ProfileInitialized = profile.IsInitialized,
                ProfileId = profile.ProfileId
            }),
            shutdownHandler: (save, _) =>
            {
                onShutdown?.Invoke(save);
                return Task.FromResult(new VerifyShutdownResult
                {
                    Ok = true,
                    Quitting = true,
                    ProfileId = profile.ProfileId ?? 0,
                    SaveBeforeQuit = save
                });
            },
            profileProvider: () => profile);
    }
}
