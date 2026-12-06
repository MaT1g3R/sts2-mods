using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sts2McpBridge.Config;

public sealed class BridgeConfig
{
    public const string ProtocolVersion = "0.1.0";
    public const string BridgeVersion = "0.1.0";
    public const int VerifyProfileId = 3;
    public const int DefaultTcpPort = 49100;
    public const int ForbiddenRelicsPort = 49000;
    public const int ForbiddenMultiplayerPort = 33771;

    public BridgeMode Mode { get; }
    public string RuntimeDir { get; }
    public string SocketPath { get; }
    public string CurrentSocketPath { get; }
    public string TokenPath { get; }
    public string CurrentTokenPath { get; }
    public int TcpPort { get; }
    public bool EnableUds { get; }
    public string AuthToken { get; }
    public int Pid { get; }

    public BridgeConfig(
        BridgeMode mode,
        string runtimeDir,
        int tcpPort,
        bool enableUds,
        string authToken,
        int pid)
    {
        ValidateTcpPort(tcpPort);

        Mode = mode;
        RuntimeDir = runtimeDir;
        TcpPort = tcpPort;
        EnableUds = enableUds;
        AuthToken = authToken;
        Pid = pid;
        SocketPath = Path.Combine(runtimeDir, $"bridge-{pid}.sock");
        CurrentSocketPath = Path.Combine(runtimeDir, "current.sock");
        TokenPath = Path.Combine(runtimeDir, $"token-{pid}");
        CurrentTokenPath = Path.Combine(runtimeDir, "current.token");
    }

    public static void ValidateTcpPort(int port)
    {
        if (port == 0)
        {
            return;
        }

        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), $"Invalid TCP port {port}.");
        }

        if (port == ForbiddenRelicsPort || port == ForbiddenMultiplayerPort)
        {
            throw new ArgumentException(
                $"TCP port {port} is reserved (49000=SlayTheRelicsExporter, 33771=STS2 multiplayer).",
                nameof(port));
        }
    }

    public static string GenerateAuthToken()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToHexStringLower(bytes);
    }

    public static BridgeConfig LoadFromEnvironment(
        string[]? commandLineArgs = null,
        Func<string, string?>? getEnv = null,
        string? configFilePath = null,
        int? pidOverride = null)
    {
        getEnv ??= Environment.GetEnvironmentVariable;
        commandLineArgs ??= Environment.GetCommandLineArgs();
        int pid = pidOverride ?? Environment.ProcessId;

        FileConfig? fileConfig = ReadFileConfig(configFilePath ?? ResolveDefaultConfigPath(getEnv));
        BridgeMode mode = ResolveMode(commandLineArgs, getEnv, fileConfig);
        string runtimeDir = ResolveRuntimeDir(getEnv);
        int tcpPort = ResolveTcpPort(getEnv, fileConfig);
        bool enableUds = !OperatingSystem.IsWindows();

        return new BridgeConfig(
            mode: mode,
            runtimeDir: runtimeDir,
            tcpPort: tcpPort,
            enableUds: enableUds,
            authToken: GenerateAuthToken(),
            pid: pid);
    }

    internal static BridgeMode ResolveMode(
        string[] commandLineArgs,
        Func<string, string?> getEnv,
        FileConfig? fileConfig)
    {
        if (TryExtractCliMode(commandLineArgs, out string? cliMode) &&
            BridgeModeExtensions.TryParse(cliMode, out BridgeMode parsedCli))
        {
            return parsedCli;
        }

        string? envMode = getEnv("STS2_MCP_MODE");
        if (BridgeModeExtensions.TryParse(envMode, out BridgeMode parsedEnv))
        {
            return parsedEnv;
        }

        if (BridgeModeExtensions.TryParse(fileConfig?.Mode, out BridgeMode parsedFile))
        {
            return parsedFile;
        }

        return BridgeMode.Play;
    }

    internal static bool TryExtractCliMode(string[] args, out string? value)
    {
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            const string eqPrefix = "--sts2-mcp-mode=";
            if (arg.StartsWith(eqPrefix, StringComparison.OrdinalIgnoreCase))
            {
                value = arg.Substring(eqPrefix.Length);
                return true;
            }

            if (string.Equals(arg, "--sts2-mcp-mode", StringComparison.OrdinalIgnoreCase) &&
                i + 1 < args.Length)
            {
                value = args[i + 1];
                return true;
            }
        }

        value = null;
        return false;
    }

    internal static int ResolveTcpPort(Func<string, string?> getEnv, FileConfig? fileConfig)
    {
        string? envPort = getEnv("STS2_MCP_IPC_PORT");
        if (!string.IsNullOrWhiteSpace(envPort) && int.TryParse(envPort.Trim(), out int parsedEnv))
        {
            ValidateTcpPort(parsedEnv);
            return parsedEnv;
        }

        if (fileConfig?.IpcPort is int filePort)
        {
            ValidateTcpPort(filePort);
            return filePort;
        }

        return DefaultTcpPort;
    }

    internal static string ResolveRuntimeDir(Func<string, string?> getEnv)
    {
        string? overrideDir = getEnv("STS2_MCP_RUNTIME_DIR");
        if (!string.IsNullOrWhiteSpace(overrideDir))
        {
            return overrideDir.Trim();
        }

        string? xdgRuntime = getEnv("XDG_RUNTIME_DIR");
        if (!string.IsNullOrWhiteSpace(xdgRuntime))
        {
            return Path.Combine(xdgRuntime.Trim(), "sts2-mcp");
        }

        if (OperatingSystem.IsLinux())
        {
            uint uid = GetEffectiveUid();
            string runUserDir = $"/run/user/{uid}";
            if (Directory.Exists(runUserDir))
            {
                return Path.Combine(runUserDir, "sts2-mcp");
            }
        }

        return Path.Combine(Path.GetTempPath(), "sts2-mcp");
    }

    internal static string ResolveDefaultConfigPath(Func<string, string?> getEnv)
    {
        string? xdgConfig = getEnv("XDG_CONFIG_HOME");
        if (!string.IsNullOrWhiteSpace(xdgConfig))
        {
            return Path.Combine(xdgConfig.Trim(), "Sts2Mcp", "config.json");
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".config", "Sts2Mcp", "config.json");
    }

    private static FileConfig? ReadFileConfig(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<FileConfig>(json);
        }
        catch
        {
            return null;
        }
    }

    private static uint GetEffectiveUid()
    {
        try
        {
            return NativeMethods.geteuid();
        }
        catch
        {
            return 1000;
        }
    }

    private static class NativeMethods
    {
        [DllImport("libc")]
        internal static extern uint geteuid();
    }

    internal sealed class FileConfig
    {
        [JsonPropertyName("mode")]
        public string? Mode { get; set; }

        [JsonPropertyName("ipc_port")]
        public int? IpcPort { get; set; }
    }
}
