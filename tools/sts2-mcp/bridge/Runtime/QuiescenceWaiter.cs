using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Sts2McpBridge.State;

namespace Sts2McpBridge.Runtime;

public sealed record QuiescenceResult(
    bool Settled,
    string Reason,
    PhaseClassification Phase);

public static class QuiescenceWaiter
{
    public const int DefaultTimeoutMs = 15000;
    private const int DefaultSettleFrames = 2;

    public static async Task<QuiescenceResult> WaitForQuiescenceAsync(
        MainThreadPump pump,
        int timeoutMs = DefaultTimeoutMs,
        CancellationToken ct = default)
    {
        int clampedTimeout = Math.Clamp(timeoutMs <= 0 ? DefaultTimeoutMs : timeoutMs, 100, 120000);
        using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(clampedTimeout);
        CancellationToken token = linkedCts.Token;

        int consecutiveSettleFrames = 0;
        Stopwatch sw = Stopwatch.StartNew();

        try
        {
            while (!token.IsCancellationRequested)
            {
                PhaseClassification classification = await pump.InvokeAsync(PhaseClassifier.ClassifyLive, token).ConfigureAwait(false);

                if (classification.RequiresImmediateDecision)
                {
                    // Settle 2 process frames so newly pushed selection/overlay screens finish _Ready & layout.
                    await AsyncMainThread.AwaitFramesAsync(pump, DefaultSettleFrames, token).ConfigureAwait(false);
                    PhaseClassification settledChoice = await pump.InvokeAsync(PhaseClassifier.ClassifyLive, token).ConfigureAwait(false);
                    return new QuiescenceResult(true, $"immediate_decision:{settledChoice.Subphase}", settledChoice);
                }

                if (classification.IsQuiescent)
                {
                    consecutiveSettleFrames++;
                    if (consecutiveSettleFrames >= DefaultSettleFrames)
                    {
                        return new QuiescenceResult(true, "idle", classification);
                    }
                }
                else
                {
                    consecutiveSettleFrames = 0;
                }

                // Wait next frame via InvokeAsync + tiny backoff if spinning fast in tests.
                await AsyncMainThread.AwaitFramesAsync(pump, 1, token).ConfigureAwait(false);
                if (sw.ElapsedMilliseconds > clampedTimeout)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Internal timeout reached cleanly; inspect latest state without throwing.
        }

        PhaseClassification fallback = await pump.InvokeAsync(PhaseClassifier.ClassifyLive, ct).ConfigureAwait(false);
        return new QuiescenceResult(false, "timeout", fallback);
    }

    public static async Task<QuiescenceResult> WaitForTargetPhaseAsync(
        MainThreadPump pump,
        IReadOnlyCollection<BridgePhase>? targetPhases,
        string? untilMode,
        int timeoutMs,
        CancellationToken ct)
    {
        if (string.Equals(untilMode, "idle", StringComparison.OrdinalIgnoreCase) && (targetPhases == null || targetPhases.Count == 0))
        {
            return await WaitForQuiescenceAsync(pump, timeoutMs, ct).ConfigureAwait(false);
        }

        int clampedTimeout = Math.Clamp(timeoutMs <= 0 ? DefaultTimeoutMs : timeoutMs, 100, 120000);
        using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(clampedTimeout);
        CancellationToken token = linkedCts.Token;

        HashSet<BridgePhase>? phaseSet = targetPhases is { Count: > 0 } ? new HashSet<BridgePhase>(targetPhases) : null;
        int settleFrames = 0;

        try
        {
            while (!token.IsCancellationRequested)
            {
                PhaseClassification current = await pump.InvokeAsync(PhaseClassifier.ClassifyLive, token).ConfigureAwait(false);
                bool matches = MatchesTarget(current, phaseSet, untilMode);
                if (matches)
                {
                    settleFrames++;
                    if (settleFrames >= DefaultSettleFrames)
                    {
                        return new QuiescenceResult(true, $"matched:{current.Phase}", current);
                    }
                }
                else
                {
                    settleFrames = 0;
                }

                await AsyncMainThread.AwaitFramesAsync(pump, 1, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
        }

        PhaseClassification latest = await pump.InvokeAsync(PhaseClassifier.ClassifyLive, ct).ConfigureAwait(false);
        return new QuiescenceResult(false, "timeout", latest);
    }

    private static bool MatchesTarget(PhaseClassification current, HashSet<BridgePhase>? phases, string? untilMode)
    {
        if (phases != null && phases.Count > 0)
        {
            return phases.Contains(current.Phase) && (current.IsQuiescent || current.RequiresImmediateDecision);
        }

        if (string.IsNullOrWhiteSpace(untilMode))
        {
            return current.IsQuiescent || current.RequiresImmediateDecision;
        }

        return untilMode.ToLowerInvariant() switch
        {
            "player_turn" => current.Phase == BridgePhase.CombatPlayerTurn && current.IsQuiescent,
            "choice" => current.Phase == BridgePhase.CombatChoice,
            "overlay" => current.Phase == BridgePhase.Overlay,
            "modal" => current.Phase == BridgePhase.Modal,
            "map" => current.Phase == BridgePhase.RoomMap,
            "main_menu" => current.Phase == BridgePhase.MainMenu,
            "room" => current.Phase is BridgePhase.CombatPlayerTurn or BridgePhase.RoomMap or BridgePhase.RoomEvent or BridgePhase.RoomShop or BridgePhase.RoomRestSite or BridgePhase.RoomTreasure,
            "non_transitioning" => current.Phase != BridgePhase.Transitioning && current.Phase != BridgePhase.Booting,
            _ => current.IsQuiescent || current.RequiresImmediateDecision,
        };
    }
}
