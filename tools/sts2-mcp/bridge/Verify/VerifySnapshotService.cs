using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using Sts2McpBridge.Config;
using Sts2McpBridge.Runtime;
using Sts2McpBridge.State;

namespace Sts2McpBridge.Verify;

public sealed record SnapshotSummary(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("saved_at_utc")] string SavedAtUtc,
    [property: JsonPropertyName("act_index")] int ActIndex,
    [property: JsonPropertyName("floor")] int Floor,
    [property: JsonPropertyName("seed")] string Seed,
    [property: JsonPropertyName("file_path")] string FilePath);

public static class VerifySnapshotService
{
    private sealed record SnapshotEntry(
        string Name,
        string Json,
        string SavedAtUtc,
        int ActIndex,
        int Floor,
        string Seed,
        string FilePath);

    private static readonly MethodInfo? ShouldSaveSetter =
        AccessTools.PropertySetter(typeof(RunManager), nameof(RunManager.ShouldSave));

    private static readonly Dictionary<string, SnapshotEntry> Snapshots = new(StringComparer.Ordinal);
    private static readonly string SnapshotDir = Path.Combine(Path.GetTempPath(), "sts2-mcp-snapshots");

    public static void Clear()
    {
        Snapshots.Clear();
    }

    public static SnapshotSummary SaveSnapshot(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Parameter 'name' is required.", nameof(name));
        }

        string trimmed = name.Trim();
        RunManager runManager = RunManager.Instance ?? throw new InvalidActionException("RunManager is unavailable.");
        if (!runManager.IsInProgress)
        {
            throw new InvalidActionException("Cannot save snapshot when no run is in progress.");
        }

        SerializableRun save = runManager.ToSave(null);
        string json = JsonSerializationUtility.ToJson(save);
        string savedAt = DateTimeOffset.UtcNow.ToString("O");

        Directory.CreateDirectory(SnapshotDir);
        string safeFile = SanitizeFileName(trimmed) + ".json";
        string filePath = Path.Combine(SnapshotDir, safeFile);
        File.WriteAllText(filePath, json);

        int floor = save.MapPointHistory.Sum(static act => act.Count);
        string seed = save.SerializableRng?.Seed ?? string.Empty;

        var entry = new SnapshotEntry(trimmed, json, savedAt, save.CurrentActIndex, floor, seed, filePath);
        Snapshots[trimmed] = entry;

        return new SnapshotSummary(
            Ok: true,
            Name: trimmed,
            SavedAtUtc: savedAt,
            ActIndex: save.CurrentActIndex,
            Floor: floor,
            Seed: seed,
            FilePath: filePath);
    }

    public static async Task<object> LoadSnapshotAsync(
        MainThreadPump pump,
        string name,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Parameter 'name' is required.", nameof(name));
        }

        string trimmed = name.Trim();
        string json = await pump.InvokeAsync(() =>
        {
            if (Snapshots.TryGetValue(trimmed, out SnapshotEntry? entry))
            {
                return entry.Json;
            }

            string diskPath = Path.Combine(SnapshotDir, SanitizeFileName(trimmed) + ".json");
            if (File.Exists(diskPath))
            {
                return File.ReadAllText(diskPath);
            }

            throw new InvalidActionException($"Snapshot '{trimmed}' was not found.");
        }, ct).ConfigureAwait(false);

        ReadSaveResult<SerializableRun> parsed = JsonSerializationUtility.FromJson<SerializableRun>(json);
        if (!parsed.Success || parsed.SaveData == null)
        {
            throw new InvalidOperationException($"Failed to deserialize snapshot '{trimmed}': {parsed.ErrorMessage}");
        }

        SerializableRun savedRun = parsed.SaveData;

        await AsyncMainThread.RunAsync(pump, async () =>
        {
            NGame game = NGame.Instance ?? throw new InvalidOperationException("NGame.Instance is unavailable.");
            RunManager runManager = RunManager.Instance ?? throw new InvalidOperationException("RunManager.Instance is unavailable.");

            NModalContainer.Instance?.Clear();
            NOverlayStack.Instance?.Clear();
            if (NCapstoneContainer.Instance is { InUse: true })
            {
                NCapstoneContainer.Instance.Close();
            }

            if (runManager.IsInProgress)
            {
                runManager.CleanUp();
            }

            RunState loadedState = RunState.FromSerializable(savedRun);
            loadedState.ExtraFields.MarkDebugToolUsed();

            await runManager.SetUpSavedSingleplayer(loadedState, savedRun);
            // SetUpSavedSingleplayer forces ShouldSave = true; keep snapshots non-destructive on Profile 3.
            ShouldSaveSetter?.Invoke(runManager, new object[] { false });

            game.ReactionContainer.InitializeNetworking(new NetSingleplayerGameService());
            await game.LoadRun(loadedState, savedRun.PreFinishedRoom);
        }, ct).ConfigureAwait(false);

        QuiescenceResult quiescence = waitForIdle
            ? await QuiescenceWaiter.WaitForQuiescenceAsync(pump, timeoutMs, ct).ConfigureAwait(false)
            : new QuiescenceResult(false, "wait_skipped", await pump.InvokeAsync(PhaseClassifier.ClassifyLive, ct).ConfigureAwait(false));

        FairPlayGameState? state = includeState
            ? await pump.InvokeAsync(() => FairPlayProjector.ProjectGameState(BridgeMode.Verify), ct).ConfigureAwait(false)
            : null;

        return new
        {
            ok = true,
            name = trimmed,
            phase = quiescence.Phase.Phase.ToString(),
            subphase = quiescence.Phase.Subphase,
            settled = quiescence.Settled,
            quiescence_reason = quiescence.Reason,
            state,
        };
    }

    private static string SanitizeFileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return new string(chars);
    }
}
