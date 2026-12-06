using System;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Sts2McpBridge.Config;
using Sts2McpBridge.Runtime;
using Sts2McpBridge.State;

namespace Sts2McpBridge.Actions;

public sealed record ActionOutcome
{
    [JsonPropertyName("ok")]
    public bool Ok { get; init; } = true;

    [JsonPropertyName("action")]
    public string Action { get; init; } = string.Empty;

    [JsonPropertyName("phase")]
    public string Phase { get; init; } = string.Empty;

    [JsonPropertyName("subphase")]
    public string Subphase { get; init; } = string.Empty;

    [JsonPropertyName("quiescence_reason")]
    public string QuiescenceReason { get; init; } = string.Empty;

    [JsonPropertyName("settled")]
    public bool Settled { get; init; }

    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;

    [JsonPropertyName("state")]
    public FairPlayGameState? State { get; init; }
}

public static class ActionExecutionHelper
{
    public static async Task<ActionOutcome> ExecuteAsync(
        MainThreadPump pump,
        BridgeMode mode,
        string actionName,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        Func<Task<string>> work,
        CancellationToken ct)
    {
        string message = await AsyncMainThread.RunAsync(pump, work, ct).ConfigureAwait(false);
        return await FinalizeOutcomeAsync(pump, mode, actionName, waitForIdle, timeoutMs, includeState, message, ct).ConfigureAwait(false);
    }

    public static async Task<ActionOutcome> ExecuteSyncAsync(
        MainThreadPump pump,
        BridgeMode mode,
        string actionName,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        Func<string> work,
        CancellationToken ct)
    {
        string message = await pump.InvokeAsync(work, ct).ConfigureAwait(false);
        return await FinalizeOutcomeAsync(pump, mode, actionName, waitForIdle, timeoutMs, includeState, message, ct).ConfigureAwait(false);
    }

    private static async Task<ActionOutcome> FinalizeOutcomeAsync(
        MainThreadPump pump,
        BridgeMode mode,
        string actionName,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        string message,
        CancellationToken ct)
    {
        QuiescenceResult quiescence = waitForIdle
            ? await QuiescenceWaiter.WaitForQuiescenceAsync(pump, timeoutMs, ct).ConfigureAwait(false)
            : new QuiescenceResult(false, "wait_skipped", await pump.InvokeAsync(PhaseClassifier.ClassifyLive, ct).ConfigureAwait(false));

        FairPlayGameState? state = includeState
            ? await pump.InvokeAsync(() => FairPlayProjector.ProjectGameState(mode), ct).ConfigureAwait(false)
            : null;

        return new ActionOutcome
        {
            Ok = true,
            Action = actionName,
            Phase = quiescence.Phase.Phase.ToString(),
            Subphase = quiescence.Phase.Subphase,
            QuiescenceReason = quiescence.Reason,
            Settled = quiescence.Settled,
            Message = message,
            State = state,
        };
    }
}
