using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.AutoSlay.Helpers;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using Sts2McpBridge.Runtime;

namespace Sts2McpBridge.Verify;

public sealed record EventTraceEntry(
    [property: JsonPropertyName("seq")] long Seq,
    [property: JsonPropertyName("timestamp_utc")] string TimestampUtc,
    [property: JsonPropertyName("event_name")] string EventName,
    [property: JsonPropertyName("detail")] string Detail);

public static class VerifyDiagnosticsService
{
    private const string DevToolsAssemblyName = "Sts2DevTools";
    private const string HotReloadHostTypeName = "Sts2DevTools.HotReload.HotReloadHost";
    private const int EventBufferCapacity = 1000;

    private static readonly object TraceGate = new();
    private static readonly Queue<EventTraceEntry> TraceBuffer = new(EventBufferCapacity);
    private static string[] _traceFilters = Array.Empty<string>();
    private static long _nextTraceSeq = 1;
    private static bool _traceActive;

    private static CombatManager? _hookedCombatManager;
    private static RunManager? _hookedRunManager;
    private static ActionExecutor? _hookedExecutor;
    private static ActionQueueSet? _hookedQueueSet;

    public static void Shutdown()
    {
        StopTraceInternal(drain: false);
    }

    public static object InspectMods()
    {
        var vanillaMods = new List<object>();
        try
        {
            foreach (Mod mod in ModManager.Mods)
            {
                vanillaMods.Add(new
                {
                    id = mod.manifest?.id ?? Path.GetFileName(mod.path),
                    name = mod.manifest?.name,
                    version = mod.version?.ToString() ?? mod.manifest?.version,
                    author = mod.manifest?.author,
                    state = mod.state.ToString(),
                    affects_gameplay = mod.manifest?.affectsGameplay ?? true,
                    source = mod.modSource.ToString(),
                    path = mod.path,
                    assembly_count = mod.assemblies?.Count ?? 0,
                });
            }
        }
        catch
        {
            // ModManager may be unavailable outside STS2 process.
        }

        Type? hostType = FindHotReloadHostType();
        if (hostType == null)
        {
            return new
            {
                mod_manager_state = TryGetModManagerState(),
                mods = vanillaMods,
                dev_tools_loaded = false,
                dev_mods_root = (string?)null,
                dev_mods = Array.Empty<object>(),
                pending_gc_checks = Array.Empty<object>(),
            };
        }

        string? devModsRoot = hostType.GetField("_devModsRoot", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) as string;
        var devMods = ReadDevMods(hostType);
        var gcChecks = ReadPendingGcChecks(hostType);

        return new
        {
            mod_manager_state = TryGetModManagerState(),
            mods = vanillaMods,
            dev_tools_loaded = true,
            dev_mods_root = devModsRoot,
            dev_mods = devMods,
            pending_gc_checks = gcChecks,
        };
    }

    public static object InspectHarmonyPatches(string? typeFilter = null, string? ownerFilter = null)
    {
        string? tf = string.IsNullOrWhiteSpace(typeFilter) ? null : typeFilter.Trim();
        string? of = string.IsNullOrWhiteSpace(ownerFilter) ? null : ownerFilter.Trim();

        var results = new List<object>();
        foreach (MethodBase method in Harmony.GetAllPatchedMethods())
        {
            string declaringType = method.DeclaringType?.FullName ?? method.DeclaringType?.Name ?? string.Empty;
            string methodName = method.Name;

            if (tf != null &&
                !declaringType.Contains(tf, StringComparison.OrdinalIgnoreCase) &&
                !methodName.Contains(tf, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Patches? info = Harmony.GetPatchInfo(method);
            if (info == null)
            {
                continue;
            }

            if (of != null && !info.Owners.Any(o => o.Contains(of, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            static object FormatPatch(Patch p) => new
            {
                owner = p.owner,
                priority = p.priority,
                patch_method = $"{p.PatchMethod?.DeclaringType?.FullName}.{p.PatchMethod?.Name}",
            };

            results.Add(new
            {
                declaring_type = declaringType,
                method = methodName,
                signature = method.ToString(),
                owners = info.Owners.ToArray(),
                prefixes = info.Prefixes.Select(FormatPatch).ToArray(),
                postfixes = info.Postfixes.Select(FormatPatch).ToArray(),
                transpilers = info.Transpilers.Select(FormatPatch).ToArray(),
                finalizers = info.Finalizers.Select(FormatPatch).ToArray(),
            });
        }

        return new
        {
            count = results.Count,
            methods = results,
        };
    }

    public static async Task<object> HotReloadAsync(
        MainThreadPump pump,
        string? modId,
        bool waitForGeneration,
        int timeoutMs,
        CancellationToken ct)
    {
        Type hostType = FindHotReloadHostType()
            ?? throw new InvalidOperationException("Sts2DevTools (HotReloadHost) is not loaded in this STS2 instance.");

        string? devModsRoot = hostType.GetField("_devModsRoot", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) as string;
        long beforeErrorSeq = VerifyErrorBuffer.LatestSeq;

        if (string.IsNullOrWhiteSpace(modId))
        {
            MethodInfo reloadAll = hostType.GetMethod("ReloadAllModsNow", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(hostType.FullName, "ReloadAllModsNow");

            await pump.InvokeAsync(() =>
            {
                reloadAll.Invoke(null, null);
                return true;
            }, ct).ConfigureAwait(false);

            object modsSummary = await pump.InvokeAsync(InspectMods, ct).ConfigureAwait(false);
            VerifyErrorReadResult errors = VerifyErrorBuffer.Read(sinceSeq: beforeErrorSeq, minLevel: "ERROR");
            return new
            {
                ok = true,
                mod_id = (string?)null,
                reloaded_all = true,
                mods = modsSummary,
                new_errors = errors.Entries,
            };
        }

        string trimmedModId = modId.Trim();
        if (string.IsNullOrEmpty(devModsRoot) || !Directory.Exists(devModsRoot))
        {
            throw new InvalidOperationException("Sts2DevTools dev-mods directory is not available.");
        }

        string modDir = Path.Combine(devModsRoot, trimmedModId);
        if (!Directory.Exists(modDir))
        {
            throw new InvalidActionException($"Dev mod directory '{modDir}' was not found.");
        }

        // Self-reload of Sts2McpBridge must flush the IPC response before Shutdown() tears down the server.
        if (string.Equals(trimmedModId, Sts2McpBridgeEntry.ModId, StringComparison.OrdinalIgnoreCase))
        {
            string stampPath = Path.Combine(modDir, "reload.stamp");
            File.WriteAllText(stampPath, DateTimeOffset.UtcNow.ToString("O"));
            return new
            {
                ok = true,
                mod_id = trimmedModId,
                self_reload_scheduled = true,
            };
        }

        int? prevGen = await pump.InvokeAsync(() => TryGetDevModGeneration(hostType, trimmedModId), ct).ConfigureAwait(false);

        MethodInfo? reloadOne = hostType.GetMethod("ReloadModInternal", BindingFlags.Static | BindingFlags.NonPublic);
        bool? directOk = null;
        if (reloadOne != null)
        {
            directOk = await pump.InvokeAsync(() =>
                reloadOne.Invoke(null, new object[] { trimmedModId, modDir, true }) is bool b && b, ct).ConfigureAwait(false);
        }
        else
        {
            string stampPath = Path.Combine(modDir, "reload.stamp");
            File.WriteAllText(stampPath, DateTimeOffset.UtcNow.ToString("O"));
        }

        int? currentGen = await pump.InvokeAsync(() => TryGetDevModGeneration(hostType, trimmedModId), ct).ConfigureAwait(false);
        if (waitForGeneration && reloadOne == null)
        {
            int clamped = Math.Clamp(timeoutMs <= 0 ? 5000 : timeoutMs, 200, 30000);
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(clamped);
            while (DateTime.UtcNow < deadline && (!currentGen.HasValue || (prevGen.HasValue && currentGen.Value <= prevGen.Value)))
            {
                await AsyncMainThread.AwaitFramesAsync(pump, 2, ct).ConfigureAwait(false);
                currentGen = await pump.InvokeAsync(() => TryGetDevModGeneration(hostType, trimmedModId), ct).ConfigureAwait(false);
            }
        }

        VerifyErrorReadResult newErrors = VerifyErrorBuffer.Read(sinceSeq: beforeErrorSeq, minLevel: "ERROR");
        return new
        {
            ok = directOk ?? true,
            mod_id = trimmedModId,
            previous_generation = prevGen,
            current_generation = currentGen,
            new_errors = newErrors.Entries,
        };
    }

    public static object EventTrace(string action, IReadOnlyList<string>? filters)
    {
        string verb = (action ?? "poll").Trim().ToLowerInvariant();
        return verb switch
        {
            "start" => StartTrace(filters),
            "poll" => PollTrace(),
            "stop" => StopTrace(),
            _ => throw new ArgumentException($"Unsupported event_trace action '{action}'. Expected start, poll, or stop."),
        };
    }

    public static object AssertInvariants(bool checkScreenInvariants, long? sinceBridgeErrorSeq)
    {
        string[] screenViolations = Array.Empty<string>();
        string? monitorViolation = null;

        if (checkScreenInvariants)
        {
            try
            {
                screenViolations = ScreenInvariants.FindViolations().ToArray();
            }
            catch (Exception ex)
            {
                screenViolations = new[] { $"ScreenInvariants check failed: {ex.Message}" };
            }

            try
            {
                monitorViolation = ScreenInvariantMonitor.Current?.Violation;
            }
            catch
            {
                // Monitor unavailable outside game tree.
            }
        }

        VerifyErrorReadResult errorRead = VerifyErrorBuffer.Read(
            sinceSeq: sinceBridgeErrorSeq,
            minLevel: "ERROR",
            maxEntries: 200);

        bool hasErrors = sinceBridgeErrorSeq.HasValue && errorRead.Entries.Count > 0;
        bool passed = screenViolations.Length == 0 && string.IsNullOrEmpty(monitorViolation) && !hasErrors;

        return new
        {
            passed,
            screen_violations = screenViolations,
            monitor_violation = monitorViolation,
            latest_bridge_error_seq = errorRead.LatestSeq,
            bridge_errors = errorRead.Entries,
        };
    }

    internal static void OnSaveRunObserved(SerializableRun save, bool isMultiplayer)
    {
        if (!_traceActive)
        {
            return;
        }

        int floor = save.MapPointHistory?.Sum(static a => a.Count) ?? 0;
        RecordTrace("SaveRun", $"act={save.CurrentActIndex} floor={floor} multiplayer={isMultiplayer} used_debug={save.ExtraFields?.UsedDebugCommand}");
    }

    private static object StartTrace(IReadOnlyList<string>? filters)
    {
        StopTraceInternal(drain: false);

        lock (TraceGate)
        {
            TraceBuffer.Clear();
            _traceFilters = filters?.Where(static f => !string.IsNullOrWhiteSpace(f)).Select(static f => f.Trim()).ToArray()
                ?? Array.Empty<string>();
            _traceActive = true;
        }

        AttachTraceListeners();

        return new
        {
            ok = true,
            active = true,
            filters = _traceFilters,
            count = 0,
            events = Array.Empty<EventTraceEntry>(),
        };
    }

    private static object PollTrace()
    {
        bool active;
        EventTraceEntry[] events;
        lock (TraceGate)
        {
            active = _traceActive;
            events = DrainBufferLocked();
        }

        return new
        {
            ok = true,
            active,
            count = events.Length,
            events,
        };
    }

    private static object StopTrace()
    {
        EventTraceEntry[] events = StopTraceInternal(drain: true);
        return new
        {
            ok = true,
            active = false,
            count = events.Length,
            events,
        };
    }

    private static EventTraceEntry[] StopTraceInternal(bool drain)
    {
        DetachTraceListeners();
        lock (TraceGate)
        {
            _traceActive = false;
            _traceFilters = Array.Empty<string>();
            if (drain)
            {
                return DrainBufferLocked();
            }
            TraceBuffer.Clear();
            return Array.Empty<EventTraceEntry>();
        }
    }

    private static EventTraceEntry[] DrainBufferLocked()
    {
        if (TraceBuffer.Count == 0)
        {
            return Array.Empty<EventTraceEntry>();
        }
        EventTraceEntry[] drained = TraceBuffer.ToArray();
        TraceBuffer.Clear();
        return drained;
    }

    private static void AttachTraceListeners()
    {
        try
        {
            CombatManager? cm = CombatManager.Instance;
            if (cm != null && _hookedCombatManager != cm)
            {
                _hookedCombatManager = cm;
                cm.CombatSetUp += OnCombatSetUp;
                cm.CombatBegan += OnCombatBegan;
                cm.CombatEnded += OnCombatEnded;
                cm.CombatWon += OnCombatWon;
                cm.TurnStarted += OnTurnStarted;
                cm.TurnEnded += OnTurnEnded;
                cm.PlayerEndedTurn += OnPlayerEndedTurn;
                cm.AboutToSwitchToEnemyTurn += OnAboutToSwitchToEnemyTurn;
            }
        }
        catch
        {
            // Ignore when CombatManager is uninitialized.
        }

        try
        {
            RunManager? rm = RunManager.Instance;
            if (rm != null && _hookedRunManager != rm)
            {
                _hookedRunManager = rm;
                rm.RunStarted += OnRunStarted;
                rm.RoomEntered += OnRoomEntered;
                rm.RoomExited += OnRoomExited;
                rm.ActEntered += OnActEntered;
                rm.MapChanged += OnMapChanged;
            }
            RebindActionListeners(rm);
        }
        catch
        {
            // Ignore when RunManager is uninitialized.
        }
    }

    private static void RebindActionListeners(RunManager? rm)
    {
        DetachActionListeners();
        if (rm == null)
        {
            return;
        }

        try
        {
            ActionExecutor? exec = rm.ActionExecutor;
            if (exec != null)
            {
                _hookedExecutor = exec;
                exec.BeforeActionExecuted += OnBeforeActionExecuted;
                exec.JustBeforeActionFinishedExecuting += OnJustBeforeActionFinished;
                exec.AfterActionExecuted += OnAfterActionExecuted;
            }
        }
        catch
        {
            // ActionExecutor may be null outside an active run.
        }

        try
        {
            ActionQueueSet? qs = rm.ActionQueueSet;
            if (qs != null)
            {
                _hookedQueueSet = qs;
                qs.ActionEnqueued += OnActionEnqueued;
                qs.ActionResumed += OnActionResumed;
            }
        }
        catch
        {
            // ActionQueueSet may be null outside an active run.
        }
    }

    private static void DetachActionListeners()
    {
        if (_hookedExecutor != null)
        {
            _hookedExecutor.BeforeActionExecuted -= OnBeforeActionExecuted;
            _hookedExecutor.JustBeforeActionFinishedExecuting -= OnJustBeforeActionFinished;
            _hookedExecutor.AfterActionExecuted -= OnAfterActionExecuted;
            _hookedExecutor = null;
        }
        if (_hookedQueueSet != null)
        {
            _hookedQueueSet.ActionEnqueued -= OnActionEnqueued;
            _hookedQueueSet.ActionResumed -= OnActionResumed;
            _hookedQueueSet = null;
        }
    }

    private static void DetachTraceListeners()
    {
        DetachActionListeners();

        if (_hookedCombatManager != null)
        {
            _hookedCombatManager.CombatSetUp -= OnCombatSetUp;
            _hookedCombatManager.CombatBegan -= OnCombatBegan;
            _hookedCombatManager.CombatEnded -= OnCombatEnded;
            _hookedCombatManager.CombatWon -= OnCombatWon;
            _hookedCombatManager.TurnStarted -= OnTurnStarted;
            _hookedCombatManager.TurnEnded -= OnTurnEnded;
            _hookedCombatManager.PlayerEndedTurn -= OnPlayerEndedTurn;
            _hookedCombatManager.AboutToSwitchToEnemyTurn -= OnAboutToSwitchToEnemyTurn;
            _hookedCombatManager = null;
        }

        if (_hookedRunManager != null)
        {
            _hookedRunManager.RunStarted -= OnRunStarted;
            _hookedRunManager.RoomEntered -= OnRoomEntered;
            _hookedRunManager.RoomExited -= OnRoomExited;
            _hookedRunManager.ActEntered -= OnActEntered;
            _hookedRunManager.MapChanged -= OnMapChanged;
            _hookedRunManager = null;
        }
    }

    private static void OnCombatSetUp(CombatState state) => RecordTrace("CombatSetUp", $"round={state.RoundNumber} enemies={state.Enemies.Count}");
    private static void OnCombatBegan(CombatState state) => RecordTrace("CombatBegan", $"round={state.RoundNumber}");
    private static void OnCombatEnded(CombatRoom room) => RecordTrace("CombatEnded", $"room={room.RoomType}");
    private static void OnCombatWon(CombatRoom room) => RecordTrace("CombatWon", $"room={room.RoomType}");
    private static void OnTurnStarted(CombatState state) => RecordTrace("TurnStarted", $"side={state.CurrentSide} round={state.RoundNumber}");
    private static void OnTurnEnded(CombatState state) => RecordTrace("TurnEnded", $"side={state.CurrentSide} round={state.RoundNumber}");
    private static void OnPlayerEndedTurn(Player player, bool canBackOut) => RecordTrace("PlayerEndedTurn", $"net_id={player.NetId} can_back_out={canBackOut}");
    private static void OnAboutToSwitchToEnemyTurn(CombatState state) => RecordTrace("AboutToSwitchToEnemyTurn", $"round={state.RoundNumber}");

    private static void OnRunStarted(RunState state)
    {
        RebindActionListeners(RunManager.Instance);
        RecordTrace("RunStarted", $"mode={state.GameMode} asc={state.AscensionLevel} seed={state.Rng.StringSeed}");
    }

    private static void OnRoomEntered()
    {
        RunState? rs = RunManager.Instance?.DebugOnlyGetState();
        RecordTrace("RoomEntered", $"type={rs?.CurrentRoom?.RoomType} floor={rs?.TotalFloor}");
    }

    private static void OnRoomExited() => RecordTrace("RoomExited", "room_exited");
    private static void OnActEntered() => RecordTrace("ActEntered", $"act_index={RunManager.Instance?.DebugOnlyGetState()?.CurrentActIndex}");
    private static void OnMapChanged(bool _) => RecordTrace("MapChanged", "map_changed");
    private static void OnBeforeActionExecuted(GameAction a) => RecordTrace("BeforeActionExecuted", $"{a.GetType().Name} id={a.Id}");
    private static void OnJustBeforeActionFinished(GameAction a) => RecordTrace("JustBeforeActionFinished", $"{a.GetType().Name} id={a.Id}");
    private static void OnAfterActionExecuted(GameAction a) => RecordTrace("AfterActionExecuted", $"{a.GetType().Name} id={a.Id} state={a.State}");
    private static void OnActionEnqueued(GameAction a) => RecordTrace("ActionEnqueued", $"{a.GetType().Name} id={a.Id}");
    private static void OnActionResumed(uint id) => RecordTrace("ActionResumed", $"id={id}");

    private static void RecordTrace(string eventName, string detail)
    {
        lock (TraceGate)
        {
            if (!_traceActive)
            {
                return;
            }
            if (_traceFilters.Length > 0 &&
                !_traceFilters.Any(f =>
                    eventName.Contains(f, StringComparison.OrdinalIgnoreCase) ||
                    detail.Contains(f, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }
            if (TraceBuffer.Count >= EventBufferCapacity)
            {
                TraceBuffer.Dequeue();
            }
            TraceBuffer.Enqueue(new EventTraceEntry(
                Seq: _nextTraceSeq++,
                TimestampUtc: DateTimeOffset.UtcNow.ToString("O"),
                EventName: eventName,
                Detail: detail));
        }
    }

    private static Type? FindHotReloadHostType()
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (string.Equals(assembly.GetName().Name, DevToolsAssemblyName, StringComparison.Ordinal))
            {
                Type? t = assembly.GetType(HotReloadHostTypeName, throwOnError: false);
                if (t != null)
                {
                    return t;
                }
            }
        }
        return null;
    }

    private static IReadOnlyList<object> ReadDevMods(Type hostType)
    {
        var list = new List<object>();
        if (hostType.GetField("LoadedMods", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) is not IDictionary dict)
        {
            return list;
        }

        foreach (DictionaryEntry entry in dict)
        {
            object? mod = entry.Value;
            if (mod == null)
            {
                continue;
            }
            Type t = mod.GetType();
            string id = t.GetField("Id")?.GetValue(mod) as string ?? entry.Key?.ToString() ?? string.Empty;
            string modDir = t.GetField("ModDir")?.GetValue(mod) as string ?? string.Empty;
            int generation = t.GetField("Generation")?.GetValue(mod) is int g ? g : 0;
            string sig = t.GetField("LastSignature")?.GetValue(mod) as string ?? string.Empty;
            bool loaded = t.GetField("LoadContext")?.GetValue(mod) != null;
            list.Add(new
            {
                id,
                mod_dir = modDir,
                generation,
                last_signature = sig,
                loaded,
            });
        }

        return list;
    }

    private static IReadOnlyList<object> ReadPendingGcChecks(Type hostType)
    {
        var list = new List<object>();
        if (hostType.GetField("PendingGcChecks", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) is not IEnumerable raw)
        {
            return list;
        }

        foreach (object? item in raw)
        {
            if (item == null)
            {
                continue;
            }
            Type t = item.GetType();
            string modId = t.GetField("Item1")?.GetValue(item) as string ?? string.Empty;
            int gen = t.GetField("Item2")?.GetValue(item) is int g ? g : 0;
            WeakReference? weak = t.GetField("Item3")?.GetValue(item) as WeakReference;
            list.Add(new
            {
                mod_id = modId,
                generation = gen,
                alc_alive = weak?.IsAlive ?? false,
            });
        }

        return list;
    }

    private static int? TryGetDevModGeneration(Type hostType, string modId)
    {
        if (hostType.GetField("LoadedMods", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) is not IDictionary dict)
        {
            return null;
        }

        foreach (DictionaryEntry entry in dict)
        {
            if (string.Equals(entry.Key?.ToString(), modId, StringComparison.OrdinalIgnoreCase) && entry.Value != null)
            {
                if (entry.Value.GetType().GetField("Generation")?.GetValue(entry.Value) is int gen)
                {
                    return gen;
                }
            }
        }
        return null;
    }

    private static string TryGetModManagerState()
    {
        try
        {
            return ModManager.State.ToString();
        }
        catch
        {
            return "Unknown";
        }
    }
}
