using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sts2McpBridge.Config;
using Sts2McpBridge.Runtime;

namespace Sts2McpBridge.Ipc;

public sealed class ConnectionSession
{
    public bool IsAuthenticated { get; internal set; }
}

public readonly record struct ProfileSnapshot(bool IsInitialized, int? ProfileId);

public sealed class BridgeRouter
{
    private readonly BridgeMode _mode;
    private readonly byte[] _expectedTokenBytes;
    private readonly int _pid;
    private readonly Func<CancellationToken, Task<StatusResult>> _statusHandler;
    private readonly Func<bool, CancellationToken, Task<VerifyShutdownResult>> _shutdownHandler;
    private readonly Func<ProfileSnapshot> _profileProvider;
    private readonly MainThreadPump? _pump;

    public BridgeRouter(
        BridgeMode mode,
        string expectedToken,
        int pid,
        Func<CancellationToken, Task<StatusResult>> statusHandler,
        Func<bool, CancellationToken, Task<VerifyShutdownResult>> shutdownHandler,
        Func<ProfileSnapshot> profileProvider,
        MainThreadPump? pump = null)
    {
        if (string.IsNullOrEmpty(expectedToken))
        {
            throw new ArgumentException("Auth token must be non-empty.", nameof(expectedToken));
        }

        _mode = mode;
        _expectedTokenBytes = Encoding.UTF8.GetBytes(expectedToken);
        _pid = pid;
        _statusHandler = statusHandler;
        _shutdownHandler = shutdownHandler;
        _profileProvider = profileProvider;
        _pump = pump;
    }

    public BridgeMode Mode => _mode;

    public async Task<RpcResponse> HandleLineAsync(
        string jsonLine,
        ConnectionSession session,
        CancellationToken ct)
    {
        RpcRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<RpcRequest>(jsonLine, ProtocolJson.Options);
        }
        catch (JsonException ex)
        {
            return RpcResponse.Fail(null, RpcErrorCodes.ParseError, $"PARSE_ERROR: {ex.Message}");
        }

        if (request == null ||
            !string.Equals(request.JsonRpc, "2.0", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(request.Method))
        {
            return RpcResponse.Fail(
                request?.Id,
                RpcErrorCodes.InvalidRequest,
                "INVALID_REQUEST: Expected JSON-RPC 2.0 request with non-empty method.");
        }

        string method = request.Method.Trim();

        if (string.Equals(method, "system/auth", StringComparison.Ordinal))
        {
            return HandleAuth(request, session);
        }

        if (!session.IsAuthenticated)
        {
            return RpcResponse.Fail(
                request.Id,
                RpcErrorCodes.Unauthorized,
                "ERR_UNAUTHORIZED: Client must authenticate with a valid per-launch token via system/auth.");
        }

        // Enforce startup-immutable mode boundary BEFORE checking profile or touching game state.
        if (method.StartsWith("verify/", StringComparison.Ordinal))
        {
            if (_mode != BridgeMode.Verify)
            {
                return RpcResponse.Fail(
                    request.Id,
                    RpcErrorCodes.ModeForbidden,
                    $"ERR_MODE_FORBIDDEN: Method '{method}' is forbidden while bridge is running in '{_mode.ToWireString()}' mode.");
            }

            ProfileSnapshot profile = _profileProvider();
            if (!profile.IsInitialized || profile.ProfileId != BridgeConfig.VerifyProfileId)
            {
                string active = profile.IsInitialized && profile.ProfileId.HasValue
                    ? profile.ProfileId.Value.ToString()
                    : "uninitialized";
                return RpcResponse.Fail(
                    request.Id,
                    RpcErrorCodes.WrongProfile,
                    $"ERR_WRONG_PROFILE: Verify mode requires Profile {BridgeConfig.VerifyProfileId} (active profile is {active}).");
            }
        }

        try
        {
            return method switch
            {
                "system/status" => RpcResponse.Ok(request.Id, await _statusHandler(ct).ConfigureAwait(false)),
                "verify/shutdown" => await HandleVerifyShutdownAsync(request, ct).ConfigureAwait(false),
                _ => (_pump != null && method.StartsWith("verify/", StringComparison.Ordinal)
                        ? await Phase2RouterHandlers.TryHandleAsync(method, request, _pump, ct).ConfigureAwait(false)
                        : null)
                    ?? (_pump != null
                        ? await Phase1RouterHandlers.TryHandleAsync(method, request, _pump, _mode, ct).ConfigureAwait(false)
                        : null)
                    ?? RpcResponse.Fail(
                        request.Id,
                        RpcErrorCodes.MethodNotFound,
                        $"METHOD_NOT_FOUND: Unknown RPC method '{method}'."),
            };
        }
        catch (ModeForbiddenException ex)
        {
            return RpcResponse.Fail(request.Id, RpcErrorCodes.ModeForbidden, ex.Message);
        }
        catch (InvalidActionException ex)
        {
            return RpcResponse.Fail(request.Id, RpcErrorCodes.InvalidAction, $"ERR_INVALID_ACTION: {ex.Message}");
        }
        catch (ArgumentException ex)
        {
            return RpcResponse.Fail(request.Id, RpcErrorCodes.InvalidParams, $"INVALID_PARAMS: {ex.Message}");
        }
        catch (OperationCanceledException)
        {
            return RpcResponse.Fail(request.Id, RpcErrorCodes.Timeout, "ERR_TIMEOUT: Request cancelled or timed out.");
        }
        catch (InvalidOperationException ex)
        {
            return RpcResponse.Fail(request.Id, RpcErrorCodes.NotReady, $"ERR_NOT_READY: {ex.Message}");
        }
        catch (Exception ex)
        {
            return RpcResponse.Fail(request.Id, RpcErrorCodes.InternalError, $"INTERNAL_ERROR: {ex.Message}");
        }
    }

    private RpcResponse HandleAuth(RpcRequest request, ConnectionSession session)
    {
        AuthParams? authParams = null;
        if (request.Params.HasValue && request.Params.Value.ValueKind != JsonValueKind.Null)
        {
            try
            {
                authParams = request.Params.Value.Deserialize<AuthParams>(ProtocolJson.Options);
            }
            catch (JsonException ex)
            {
                return RpcResponse.Fail(request.Id, RpcErrorCodes.InvalidParams, $"INVALID_PARAMS: {ex.Message}");
            }
        }

        if (string.IsNullOrEmpty(authParams?.Token))
        {
            return RpcResponse.Fail(
                request.Id,
                RpcErrorCodes.Unauthorized,
                "ERR_UNAUTHORIZED: Missing auth token.");
        }

        byte[] candidateBytes = Encoding.UTF8.GetBytes(authParams.Token);
        if (!CryptographicOperations.FixedTimeEquals(candidateBytes, _expectedTokenBytes))
        {
            return RpcResponse.Fail(
                request.Id,
                RpcErrorCodes.Unauthorized,
                "ERR_UNAUTHORIZED: Invalid per-launch auth token.");
        }

        session.IsAuthenticated = true;
        return RpcResponse.Ok(request.Id, new AuthResult
        {
            Authenticated = true,
            Mode = _mode.ToWireString(),
            Pid = _pid,
            ProtocolVersion = BridgeConfig.ProtocolVersion
        });
    }

    private async Task<RpcResponse> HandleVerifyShutdownAsync(RpcRequest request, CancellationToken ct)
    {
        bool saveBeforeQuit = true;
        if (request.Params.HasValue &&
            request.Params.Value.ValueKind != JsonValueKind.Null &&
            request.Params.Value.ValueKind != JsonValueKind.Undefined)
        {
            try
            {
                VerifyShutdownParams? parsed = request.Params.Value.Deserialize<VerifyShutdownParams>(ProtocolJson.Options);
                if (parsed?.SaveBeforeQuit is bool explicitSave)
                {
                    saveBeforeQuit = explicitSave;
                }
            }
            catch (JsonException ex)
            {
                return RpcResponse.Fail(request.Id, RpcErrorCodes.InvalidParams, $"INVALID_PARAMS: {ex.Message}");
            }
        }

        VerifyShutdownResult result = await _shutdownHandler(saveBeforeQuit, ct).ConfigureAwait(false);
        return RpcResponse.Ok(request.Id, result);
    }
}
