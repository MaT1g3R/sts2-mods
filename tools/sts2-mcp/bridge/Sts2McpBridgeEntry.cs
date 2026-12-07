using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Saves;
using Sts2McpBridge.Config;
using Sts2McpBridge.Ipc;
using Sts2McpBridge.Runtime;
using Sts2McpBridge.Verify;

namespace Sts2McpBridge;

[ModInitializer("Initialize")]
public static class Sts2McpBridgeEntry
{
    public const string ModId = "Sts2McpBridge";
    public const string HarmonyId = "com.vmservice.sts2mcpbridge";

    private static readonly object LifecycleLock = new();

    private static BridgeConfig? _config;
    private static Harmony? _harmony;
    private static MainThreadPump? _pump;
    private static BridgeIpcServer? _ipcServer;

    internal static BridgeMode CurrentMode => _config?.Mode ?? BridgeMode.Play;

    public static void Initialize()
    {
        lock (LifecycleLock)
        {
            if (_config != null)
            {
                return;
            }

            try
            {
                string[] args = CollectStartupArgs();
                BridgeConfig config = BridgeConfig.LoadFromEnvironment(args);
                _config = config;

                var pump = new MainThreadPump(
                    config.Mode,
                    warnLogger: msg => Log.Warn(msg),
                    errorLogger: msg => Log.Error(msg));
                _pump = pump;

                var router = new BridgeRouter(
                    mode: config.Mode,
                    expectedToken: config.AuthToken,
                    pid: config.Pid,
                    statusHandler: ct => HandleStatusAsync(config, pump, ct),
                    shutdownHandler: (saveBeforeQuit, ct) => HandleVerifyShutdownAsync(pump, saveBeforeQuit, ct),
                    profileProvider: ReadProfileSnapshot,
                    pump: pump);

                var ipcServer = new BridgeIpcServer(
                    config,
                    router,
                    warnLogger: msg => Log.Warn(msg),
                    errorLogger: msg => Log.Error(msg));
                ipcServer.Start();
                _ipcServer = ipcServer;

                var harmony = new Harmony(HarmonyId);
                harmony.PatchAll(typeof(Sts2McpBridgeEntry).Assembly);
                if (config.Mode == BridgeMode.Verify)
                {
                    VerifyErrorBuffer.Start();
                    VerifyProfileGuard.Apply(harmony);
                    VerifyDailyUploadGuard.Apply(harmony);
                    VerifySaveRunTracePatch.Apply(harmony);
                }
                _harmony = harmony;

                // Support live hot-reload when STS2 is already initialized.
                if (ModManager.State == ModManagerState.Initialized && NGame.Instance != null)
                {
                    pump.EnsureAttachedToGame(NGame.Instance);
                }

                string tcpSummary = ipcServer.BoundTcpPort is int port ? $"127.0.0.1:{port}" : "disabled";
                string udsSummary = ipcServer.BoundSocketPath ?? "disabled";
                Log.Info($"[{ModId}] Initialized (mode={config.Mode.ToWireString()}, uds={udsSummary}, tcp={tcpSummary}).");
            }
            catch (Exception ex)
            {
                Log.Error($"[{ModId}] Failed to initialize: {ex}");
                ShutdownInternal(quiet: true);
            }
        }
    }

    public static void Shutdown()
    {
        lock (LifecycleLock)
        {
            ShutdownInternal(quiet: false);
        }
    }

    internal static void OnLifecycleReady(NGame? game)
    {
        MainThreadPump? pump;
        lock (LifecycleLock)
        {
            pump = _pump;
        }

        pump?.EnsureAttachedToGame(game);
    }

    private static void ShutdownInternal(bool quiet)
    {
        bool hadState = _config != null || _harmony != null || _pump != null || _ipcServer != null;

        try { VerifyDiagnosticsService.Shutdown(); } catch (Exception ex) { Log.Error($"[{ModId}] Diagnostics shutdown error: {ex.Message}"); }
        try { VerifyCheatActions.Shutdown(); } catch (Exception ex) { Log.Error($"[{ModId}] Cheat actions shutdown error: {ex.Message}"); }
        try { DevConsoleBridge.Shutdown(); } catch (Exception ex) { Log.Error($"[{ModId}] DevConsole shutdown error: {ex.Message}"); }
        try { VerifySnapshotService.Clear(); } catch (Exception ex) { Log.Error($"[{ModId}] Snapshot cleanup error: {ex.Message}"); }
        try { VerifyErrorBuffer.Stop(); } catch (Exception ex) { Log.Error($"[{ModId}] Error buffer shutdown error: {ex.Message}"); }

        try { _ipcServer?.Dispose(); } catch (Exception ex) { Log.Error($"[{ModId}] IPC shutdown error: {ex.Message}"); }
        _ipcServer = null;

        try { _pump?.Detach(); } catch (Exception ex) { Log.Error($"[{ModId}] Pump detach error: {ex.Message}"); }
        _pump = null;

        try { _harmony?.UnpatchAll(HarmonyId); } catch (Exception ex) { Log.Error($"[{ModId}] Harmony unpatch error: {ex.Message}"); }
        _harmony = null;

        _config = null;

        if (!quiet && hadState)
        {
            Log.Info($"[{ModId}] Shut down cleanly.");
        }
    }

    private static Task<StatusResult> HandleStatusAsync(
        BridgeConfig config,
        MainThreadPump pump,
        CancellationToken ct)
    {
        if (pump.IsAttached)
        {
            return pump.InvokeAsync(() => BridgeGameStatus.Capture(config, pump.IsAttached), ct);
        }

        // During very early boot before ExecuteEssential/NGame._Ready attaches the pump,
        // return booting status directly rather than blocking callers.
        return Task.FromResult(BridgeGameStatus.Capture(config, pumpAttached: false));
    }

    private static Task<VerifyShutdownResult> HandleVerifyShutdownAsync(
        MainThreadPump pump,
        bool saveBeforeQuit,
        CancellationToken ct)
    {
        return pump.InvokeAsync(() =>
        {
            NGame? game = NGame.Instance;
            if (game == null || !GodotObject.IsInstanceValid(game))
            {
                throw new InvalidOperationException("NGame.Instance is not available.");
            }

            SaveManager saveManager = SaveManager.Instance;
            if (!saveManager.IsProfileInitialized || saveManager.CurrentProfileId != BridgeConfig.VerifyProfileId)
            {
                throw new InvalidOperationException("Profile 3 is not active.");
            }

            ScheduleCleanQuit(game, saveBeforeQuit);

            return new VerifyShutdownResult
            {
                Ok = true,
                Quitting = true,
                ProfileId = saveManager.CurrentProfileId,
                SaveBeforeQuit = saveBeforeQuit
            };
        }, ct);
    }

    private static void ScheduleCleanQuit(NGame game, bool saveBeforeQuit)
    {
        void ExecuteQuit()
        {
            if (!GodotObject.IsInstanceValid(game))
            {
                return;
            }

            if (saveBeforeQuit)
            {
                game.Quit();
                return;
            }

            MegaLabel.DisposeCachedParagraph();
            MegaRichTextLabel.DisposeCachedParagraph();
            FontManager.ClearCache();
            game.GetTree()?.Quit();
        }

        SceneTree? tree = game.GetTree();
        if (tree != null && GodotObject.IsInstanceValid(tree))
        {
            // Yield 50ms so the IPC server flushes the verify/shutdown JSON-RPC response
            // before GetTree().Quit() terminates the Godot process.
            SceneTreeTimer timer = tree.CreateTimer(0.05, processAlways: true);
            timer.Timeout += ExecuteQuit;
            return;
        }

        Callable.From(ExecuteQuit).CallDeferred();
    }

    private static ProfileSnapshot ReadProfileSnapshot()
    {
        try
        {
            SaveManager saveManager = SaveManager.Instance;
            return saveManager.IsProfileInitialized
                ? new ProfileSnapshot(true, saveManager.CurrentProfileId)
                : new ProfileSnapshot(false, null);
        }
        catch
        {
            return new ProfileSnapshot(false, null);
        }
    }

    private static string[] CollectStartupArgs()
    {
        var args = new List<string>(System.Environment.GetCommandLineArgs());
        try
        {
            if (CommandLineHelper.TryGetValue("sts2-mcp-mode", out string? val) && !string.IsNullOrWhiteSpace(val))
            {
                args.Add($"--sts2-mcp-mode={val}");
            }
        }
        catch
        {
            // OS.GetCmdlineArgs() may be unavailable outside Godot.
        }

        return args.ToArray();
    }
}
