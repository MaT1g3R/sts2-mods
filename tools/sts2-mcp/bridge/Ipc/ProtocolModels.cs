using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sts2McpBridge.Ipc;

public static class RpcErrorCodes
{
    public const int ParseError = -32700;
    public const int InvalidRequest = -32600;
    public const int MethodNotFound = -32601;
    public const int InvalidParams = -32602;
    public const int InternalError = -32603;

    public const int Unauthorized = -32001;
    public const int ModeForbidden = -32002;
    public const int WrongProfile = -32003;
    public const int NotReady = -32004;
    public const int Timeout = -32005;
    public const int Shutdown = -32006;
    public const int InvalidAction = -32007;
}

public static class ProtocolJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };
}

public sealed class RpcRequest
{
    [JsonPropertyName("jsonrpc")]
    public string? JsonRpc { get; set; }

    [JsonPropertyName("id")]
    public JsonElement? Id { get; set; }

    [JsonPropertyName("method")]
    public string? Method { get; set; }

    [JsonPropertyName("params")]
    public JsonElement? Params { get; set; }
}

public sealed class RpcResponse
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; set; } = "2.0";

    [JsonPropertyName("id")]
    public JsonElement? Id { get; set; }

    [JsonPropertyName("result")]
    public object? Result { get; set; }

    [JsonPropertyName("error")]
    public RpcError? Error { get; set; }

    public static RpcResponse Ok(JsonElement? id, object result) => new()
    {
        JsonRpc = "2.0",
        Id = id,
        Result = result
    };

    public static RpcResponse Fail(JsonElement? id, int code, string message, object? data = null) => new()
    {
        JsonRpc = "2.0",
        Id = id,
        Error = new RpcError
        {
            Code = code,
            Message = message,
            Data = data
        }
    };
}

public sealed class RpcError
{
    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("data")]
    public object? Data { get; set; }
}

public sealed class AuthParams
{
    [JsonPropertyName("token")]
    public string? Token { get; set; }
}

public sealed class AuthResult
{
    [JsonPropertyName("authenticated")]
    public bool Authenticated { get; set; }

    [JsonPropertyName("mode")]
    public string Mode { get; set; } = "play";

    [JsonPropertyName("pid")]
    public int Pid { get; set; }

    [JsonPropertyName("protocol_version")]
    public string ProtocolVersion { get; set; } = Config.BridgeConfig.ProtocolVersion;
}

public sealed class ModStatusInfo
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("version")]
    public string? Version { get; set; }

    [JsonPropertyName("state")]
    public string State { get; set; } = string.Empty;

    [JsonPropertyName("affects_gameplay")]
    public bool AffectsGameplay { get; set; }

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;
}

public sealed class StatusResult
{
    [JsonPropertyName("connected")]
    public bool Connected { get; set; }

    [JsonPropertyName("protocol_version")]
    public string ProtocolVersion { get; set; } = Config.BridgeConfig.ProtocolVersion;

    [JsonPropertyName("bridge_version")]
    public string BridgeVersion { get; set; } = Config.BridgeConfig.BridgeVersion;

    [JsonPropertyName("mode")]
    public string Mode { get; set; } = "play";

    [JsonPropertyName("pid")]
    public int Pid { get; set; }

    [JsonPropertyName("game_version")]
    public string? GameVersion { get; set; }

    [JsonPropertyName("mod_manager_state")]
    public string ModManagerState { get; set; } = string.Empty;

    [JsonPropertyName("game_ready")]
    public bool GameReady { get; set; }

    [JsonPropertyName("main_menu_ready")]
    public bool MainMenuReady { get; set; }

    [JsonPropertyName("deferred_startup_complete")]
    public bool DeferredStartupComplete { get; set; }

    [JsonPropertyName("profile_initialized")]
    public bool ProfileInitialized { get; set; }

    [JsonPropertyName("profile_id")]
    public int? ProfileId { get; set; }

    [JsonPropertyName("hud_badge_attached")]
    public bool HudBadgeAttached { get; set; }

    [JsonPropertyName("mods")]
    public List<ModStatusInfo> Mods { get; set; } = [];
}

public sealed class VerifyShutdownParams
{
    [JsonPropertyName("save_before_quit")]
    public bool? SaveBeforeQuit { get; set; }
}

public sealed class VerifyShutdownResult
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("quitting")]
    public bool Quitting { get; set; }

    [JsonPropertyName("profile_id")]
    public int ProfileId { get; set; }

    [JsonPropertyName("save_before_quit")]
    public bool SaveBeforeQuit { get; set; }
}
