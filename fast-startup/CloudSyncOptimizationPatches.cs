using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Platform.Steam;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using Steamworks;

namespace FastStartup;

/// <summary>
/// Optimises startup cloud save synchronisation while preserving all sync invariants:
/// 1. Replaces full-file async UTF-8 reads in <see cref="CloudSaveStore.SyncCloudToLocal(string)"/>
///    with a fast 64-byte header check and native <see cref="FileInfo"/> stat when timestamps match.
/// 2. Splits <see cref="SaveManager.SyncCloudToLocal"/> into a tiny critical pass (profile, progress,
///    active run saves, prefs, and any single history file needed by stale-run cleanup) and a
///    frame-budgeted deferred pass for the ~1,400+ run history files after the main menu loads.
/// 3. Uses a single-pass Steam Remote Storage listing and zero-DOM <see cref="Utf8JsonReader"/>
///    extraction for <c>unique_id</c>.
/// </summary>
[HarmonyPatch]
internal static class CloudSyncOptimizationPatches
{
    private const double DeferredSliceBudgetMs = 4.0;
    private const int AsyncBatchLimit = 8;

    private enum CorruptCheckResult
    {
        Valid,
        Corrupt,
        NeedsFullCheck
    }

    private readonly record struct ProfileHistoryPlan(
        int ProfileId,
        string HistoryPath,
        bool IsSameProfile,
        string MatchDescription);

    private readonly record struct DeferredHistoryJob(
        CloudSaveStore CloudStore,
        ProfileHistoryPlan[] Profiles);

    private static readonly FieldInfo? SaveStoreField =
        AccessTools.Field(typeof(SaveManager), "_saveStore");

    private static readonly MethodInfo? DeleteSettingsFromCloudMethod =
        AccessTools.DeclaredMethod(typeof(SaveManager), "DeleteSettingsFromCloud", new[] { typeof(CloudSaveStore) });

    private static readonly MethodInfo? CleanupStaleCurrentRunSavesMethod =
        AccessTools.DeclaredMethod(typeof(SaveManager), "CleanupStaleCurrentRunSaves", Type.EmptyTypes);

    private static readonly MethodInfo? ExtractStartTimeMethod =
        AccessTools.DeclaredMethod(typeof(SaveManager), "ExtractStartTimeFromRunSave", new[] { typeof(string) });

    private static readonly object JobLock = new();
    private static DeferredHistoryJob? _pendingHistoryJob;
    private static bool _deferredHistoryStarted;

    internal static void Reset()
    {
        lock (JobLock)
        {
            _pendingHistoryJob = null;
            _deferredHistoryStarted = false;
        }
    }

    [HarmonyPrefix]
    [HarmonyPriority(Priority.Low)]
    [HarmonyPatch(typeof(CloudSaveStore), nameof(CloudSaveStore.SyncCloudToLocal), new[] { typeof(string) })]
    private static bool FastSyncSingleFile(CloudSaveStore __instance, string path, ref Task __result)
    {
        __result = SyncCloudToLocalSingleFast(__instance, path);
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPriority(Priority.Low)]
    [HarmonyPatch(typeof(SaveManager), nameof(SaveManager.SyncCloudToLocal), new Type[0])]
    private static bool FastSyncAllCloudToLocal(SaveManager __instance, ref Task __result)
    {
        if (SaveStoreField == null)
        {
            return true;
        }

        if (SaveStoreField.GetValue(__instance) is not CloudSaveStore cloudStore)
        {
            __result = Task.CompletedTask;
            return false;
        }

        __result = SyncCloudToLocalTwoPhaseAsync(__instance, cloudStore);
        return false;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(NGame), "LoadDeferredStartupAssetsAsync", new Type[0])]
    private static void TriggerDeferredHistorySyncOnMainMenu()
    {
        StartDeferredHistorySyncIfPending();
    }

    private static bool ShouldDeferHistorySync()
    {
        NGame? game = NGame.Instance;
        if (game == null || !game.StartOnMainMenu)
        {
            return false;
        }

        if (CommandLineHelper.HasArg("bootstrap") || CommandLineHelper.HasArg("scenario"))
        {
            return false;
        }

        return true;
    }

    private static async Task SyncCloudToLocalTwoPhaseAsync(SaveManager saveManager, CloudSaveStore cloudStore)
    {
        Log.Info("Syncing cloud save files to the local save directory");
        InvokeDeleteSettingsFromCloud(cloudStore);

        var criticalTasks = new List<Task>(16);
        var historyPlans = new ProfileHistoryPlan[3];

        EnqueueTask(criticalTasks, cloudStore.SyncCloudToLocal(ProfileSaveManager.GetProfileSavePath()));

        for (int profileId = 1; profileId <= 3; profileId++)
        {
            string progressPath = ProgressSaveManager.GetProgressPathForProfile(profileId);
            var (isSameProfile, matchDesc) = EvaluateProfileMatchFast(cloudStore, progressPath);
            historyPlans[profileId - 1] = new ProfileHistoryPlan(
                profileId,
                RunHistorySaveManager.GetHistoryPath(profileId),
                isSameProfile,
                matchDesc);

            EnqueueTask(criticalTasks, cloudStore.SyncCloudToLocal(progressPath));
            EnqueueTask(criticalTasks, cloudStore.SyncCloudToLocal(RunSaveManager.GetRunSavePath(profileId, "current_run.save")));
            EnqueueTask(criticalTasks, cloudStore.SyncCloudToLocal(RunSaveManager.GetRunSavePath(profileId, "current_run_mp.save")));
            EnqueueTask(criticalTasks, cloudStore.SyncCloudToLocal(PrefsSaveManager.GetPrefsPath(profileId)));
        }

        if (criticalTasks.Count > 0)
        {
            await Task.WhenAll(criticalTasks);
            criticalTasks.Clear();
        }

        // Before CleanupStaleCurrentRunSaves runs, sync any single history file matching an active
        // current_run.save so stale-run detection remains exact even with deferred history sync.
        for (int profileId = 1; profileId <= 3; profileId++)
        {
            string historyPath = historyPlans[profileId - 1].HistoryPath;
            SyncActiveRunHistoryCandidate(cloudStore, profileId, "current_run.save", historyPath, criticalTasks);
            SyncActiveRunHistoryCandidate(cloudStore, profileId, "current_run_mp.save", historyPath, criticalTasks);
        }

        if (criticalTasks.Count > 0)
        {
            await Task.WhenAll(criticalTasks);
        }

        InvokeCleanupStaleCurrentRunSaves(saveManager);

        var job = new DeferredHistoryJob(cloudStore, historyPlans);
        if (ShouldDeferHistorySync())
        {
            lock (JobLock)
            {
                _pendingHistoryJob = job;
                _deferredHistoryStarted = false;
            }
        }
        else
        {
            await RunDeferredHistorySyncAsync(job);
        }
    }

    private static void SyncActiveRunHistoryCandidate(
        CloudSaveStore cloudStore,
        int profileId,
        string runSaveFileName,
        string historyPath,
        List<Task> tasks)
    {
        string runSavePath = RunSaveManager.GetRunSavePath(profileId, runSaveFileName);
        string backupPath = runSavePath + ".backup";
        string? existingPath = cloudStore.LocalStore.FileExists(runSavePath)
            ? runSavePath
            : cloudStore.LocalStore.FileExists(backupPath)
                ? backupPath
                : null;

        if (existingPath == null)
        {
            return;
        }

        try
        {
            string? content = cloudStore.LocalStore.ReadFile(existingPath);
            if (string.IsNullOrEmpty(content))
            {
                return;
            }

            long? startTime = ExtractStartTimeMethod != null
                ? (long?)ExtractStartTimeMethod.Invoke(null, new object[] { content })
                : null;
            if (!startTime.HasValue)
            {
                return;
            }

            string candidateHistoryPath = $"{historyPath}/{startTime.Value}.run";
            if (!cloudStore.LocalStore.FileExists(candidateHistoryPath) && cloudStore.CloudStore.FileExists(candidateHistoryPath))
            {
                EnqueueTask(tasks, SyncCloudToLocalSingleFast(cloudStore, candidateHistoryPath, knownCloudExists: true));
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[FastStartup] Error checking active run history candidate for profile {profileId}: {ex.Message}");
        }
    }

    private static void StartDeferredHistorySyncIfPending()
    {
        DeferredHistoryJob? job;
        lock (JobLock)
        {
            if (_deferredHistoryStarted || !_pendingHistoryJob.HasValue)
            {
                return;
            }

            _deferredHistoryStarted = true;
            job = _pendingHistoryJob;
            _pendingHistoryJob = null;
        }

        if (job.HasValue)
        {
            TaskHelper.RunSafely(RunDeferredHistorySyncAsync(job.Value));
        }
    }

    private static async Task RunDeferredHistorySyncAsync(DeferredHistoryJob job)
    {
        try
        {
            // Yield a frame so main menu rendering and deferred preload setup proceed first.
            await YieldFrameOrTask();

            CloudSaveStore cloudStore = job.CloudStore;
            Dictionary<string, List<(string FileName, int Size)>>? steamDirSnapshot =
                TrySnapshotSteamCloudDirectories(cloudStore.CloudStore, job.Profiles);

            var batch = new List<Task>(AsyncBatchLimit);
            long sliceStartTs = Stopwatch.GetTimestamp();

            foreach (ProfileHistoryPlan plan in job.Profiles)
            {
                if (!IsSyncEnvironmentAlive())
                {
                    return;
                }

                string historyPath = plan.HistoryPath;
                var cloudFiles = new List<(string FileName, int? Size)>();

                if (steamDirSnapshot != null && steamDirSnapshot.TryGetValue(historyPath, out var snapshotList))
                {
                    foreach (var entry in snapshotList)
                    {
                        cloudFiles.Add((entry.FileName, entry.Size));
                    }
                }
                else
                {
                    try
                    {
                        if (cloudStore.CloudStore.DirectoryExists(historyPath))
                        {
                            foreach (string fileName in cloudStore.CloudStore.GetFilesInDirectory(historyPath))
                            {
                                cloudFiles.Add((fileName, null));
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"Failed to list cloud files in {historyPath}, skipping cloud sync: {ex.Message}");
                    }
                }

                var cloudFileNames = new HashSet<string>(cloudFiles.Count, StringComparer.Ordinal);
                foreach (var entry in cloudFiles)
                {
                    cloudFileNames.Add(entry.FileName);
                }

                string[] localFiles = Array.Empty<string>();
                int? localOnlyBefore = null;
                try
                {
                    if (cloudStore.LocalStore.DirectoryExists(historyPath))
                    {
                        localFiles = cloudStore.LocalStore.GetFilesInDirectory(historyPath);
                        int count = 0;
                        foreach (string localName in localFiles)
                        {
                            if (ShouldSyncFileToCloud(localName) && !cloudFileNames.Contains(localName))
                            {
                                count++;
                            }
                        }

                        localOnlyBefore = count;
                    }
                    else
                    {
                        localOnlyBefore = 0;
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn($"Could not count local-only files in {historyPath}: {ex.Message}");
                }

                var processedRelativePaths = new HashSet<string>(cloudFiles.Count, StringComparer.Ordinal);

                foreach (var (fileName, fileSize) in cloudFiles)
                {
                    if (!IsSyncEnvironmentAlive())
                    {
                        return;
                    }

                    if (!ShouldSyncFileToCloud(fileName))
                    {
                        DeleteStaleLocalOnlyFileFromCloud(cloudStore, historyPath, fileName);
                        continue;
                    }

                    string fullRelPath = historyPath + "/" + fileName;
                    processedRelativePaths.Add(fullRelPath);

                    Task task = SyncCloudToLocalSingleFast(
                        cloudStore,
                        fullRelPath,
                        knownCloudExists: true,
                        knownCloudSize: fileSize);

                    if (!task.IsCompleted)
                    {
                        batch.Add(task);
                        if (batch.Count >= AsyncBatchLimit)
                        {
                            await Task.WhenAll(batch);
                            batch.Clear();
                            sliceStartTs = Stopwatch.GetTimestamp();
                        }
                    }
                    else if (ElapsedMs(sliceStartTs, Stopwatch.GetTimestamp()) >= DeferredSliceBudgetMs)
                    {
                        await YieldFrameOrTask();
                        sliceStartTs = Stopwatch.GetTimestamp();
                    }
                }

                if (!plan.IsSameProfile && localFiles.Length > 0)
                {
                    foreach (string localName in localFiles)
                    {
                        if (!IsSyncEnvironmentAlive())
                        {
                            return;
                        }

                        if (!ShouldSyncFileToCloud(localName))
                        {
                            continue;
                        }

                        string fullRelPath = historyPath + "/" + localName;
                        if (processedRelativePaths.Contains(fullRelPath))
                        {
                            continue;
                        }

                        Task task = SyncCloudToLocalSingleFast(
                            cloudStore,
                            fullRelPath,
                            knownCloudExists: false);

                        if (!task.IsCompleted)
                        {
                            batch.Add(task);
                            if (batch.Count >= AsyncBatchLimit)
                            {
                                await Task.WhenAll(batch);
                                batch.Clear();
                                sliceStartTs = Stopwatch.GetTimestamp();
                            }
                        }
                        else if (ElapsedMs(sliceStartTs, Stopwatch.GetTimestamp()) >= DeferredSliceBudgetMs)
                        {
                            await YieldFrameOrTask();
                            sliceStartTs = Stopwatch.GetTimestamp();
                        }
                    }
                }

                if (batch.Count > 0)
                {
                    await Task.WhenAll(batch);
                    batch.Clear();
                }

                if (localOnlyBefore.HasValue && localOnlyBefore.Value > 0)
                {
                    int localOnlyAfter = plan.IsSameProfile
                        ? localOnlyBefore.Value
                        : CountLocalOnlyWithSet(cloudStore.LocalStore, historyPath, cloudFileNames);

                    if (plan.IsSameProfile)
                    {
                        Log.Info($"Profile {plan.ProfileId} history: {plan.MatchDescription}, kept {localOnlyAfter} local-only files");
                    }
                    else
                    {
                        LogLevel level = localOnlyAfter == 0 ? LogLevel.Info : LogLevel.Warn;
                        Log.LogMessage(
                            level,
                            LogType.Generic,
                            $"Profile {plan.ProfileId} history: {plan.MatchDescription}, deleted {localOnlyBefore.Value - localOnlyAfter} of {localOnlyBefore.Value} local-only files");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[FastStartup] Deferred cloud history sync encountered an error: {ex.Message}");
        }
    }

    private static double ElapsedMs(long startTimestamp, long endTimestamp) =>
        (endTimestamp - startTimestamp) * 1000.0 / Stopwatch.Frequency;

    private static Dictionary<string, List<(string FileName, int Size)>>? TrySnapshotSteamCloudDirectories(
        ICloudSaveStore cloudStore,
        ProfileHistoryPlan[] profiles)
    {
        if (cloudStore is not SteamRemoteSaveStore steamStore)
        {
            return null;
        }

        try
        {
            var result = new Dictionary<string, List<(string, int)>>(profiles.Length, StringComparer.Ordinal);
            var prefixes = new (string HistoryPath, string CanonicalPrefix)[profiles.Length];
            for (int i = 0; i < profiles.Length; i++)
            {
                string hp = profiles[i].HistoryPath;
                result[hp] = new List<(string, int)>();
                prefixes[i] = (hp, steamStore.CanonicalizePath(hp) + "/");
            }

            int fileCount = SteamRemoteStorage.GetFileCount();
            for (int i = 0; i < fileCount; i++)
            {
                string name = SteamRemoteStorage.GetFileNameAndSize(i, out int size);
                for (int p = 0; p < prefixes.Length; p++)
                {
                    string prefix = prefixes[p].CanonicalPrefix;
                    if (name.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        string relative = name.Substring(prefix.Length);
                        if (!relative.Contains('/') && !relative.Contains('\\'))
                        {
                            result[prefixes[p].HistoryPath].Add((relative, size));
                        }
                        break;
                    }
                }
            }

            return result;
        }
        catch (Exception ex)
        {
            Log.Warn($"[FastStartup] Steam cloud directory snapshot failed, falling back per-directory: {ex.Message}");
            return null;
        }
    }

    private static int CountLocalOnlyWithSet(ISaveStore localStore, string directoryPath, HashSet<string> cloudFileNames)
    {
        try
        {
            if (!localStore.DirectoryExists(directoryPath))
            {
                return 0;
            }

            int count = 0;
            foreach (string fileName in localStore.GetFilesInDirectory(directoryPath))
            {
                if (ShouldSyncFileToCloud(fileName) && !cloudFileNames.Contains(fileName))
                {
                    count++;
                }
            }

            return count;
        }
        catch
        {
            return 0;
        }
    }

    private static Task SyncCloudToLocalSingleFast(
        CloudSaveStore cloudStore,
        string path,
        bool? knownCloudExists = null,
        int? knownCloudSize = null)
    {
        try
        {
            bool cloudHasFile = knownCloudExists ?? cloudStore.CloudStore.FileExists(path);

            bool localHasFile;
            DateTimeOffset? localSaveTime = null;
            int? localFileSize = null;
            string? localOsPath = null;

            if (cloudStore.LocalStore is GodotFileIo godotLocal)
            {
                localOsPath = ProjectSettings.GlobalizePath(godotLocal.GetFullPath(path));
                var fi = new FileInfo(localOsPath);
                localHasFile = fi.Exists;
                if (localHasFile)
                {
                    localFileSize = (int)Math.Min(fi.Length, int.MaxValue);
                    long mtimeSec = new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeSeconds();
                    localSaveTime = SaveTimestamps.FromUnixTimeSecondsOrEpoch(mtimeSec, path);
                }
            }
            else
            {
                localHasFile = cloudStore.LocalStore.FileExists(path);
                if (localHasFile)
                {
                    localSaveTime = cloudStore.LocalStore.GetLastModifiedTime(path);
                    localFileSize = cloudStore.LocalStore.GetFileSize(path);
                }
            }

            if (cloudHasFile)
            {
                DateTimeOffset cloudSaveTime = cloudStore.CloudStore.GetLastModifiedTime(path);
                int cloudFileSize = knownCloudSize ?? cloudStore.CloudStore.GetFileSize(path);
                bool needsDownload = !localHasFile || cloudSaveTime != localSaveTime;

                if (!needsDownload)
                {
                    CorruptCheckResult check = localOsPath != null
                        ? CheckLocalFileCorruptFast(localOsPath, localFileSize ?? 0)
                        : CorruptCheckResult.NeedsFullCheck;

                    if (check == CorruptCheckResult.Valid)
                    {
                        LogLevel level = !path.Contains("history", StringComparison.Ordinal)
                            ? LogLevel.Info
                            : LogLevel.Debug;
                        Log.LogMessage(
                            level,
                            LogType.Generic,
                            $"Skipping sync for {path}, last modified time matches on local and remote ({cloudSaveTime}). Cloud vs local size: {cloudFileSize} - {localFileSize}.");
                        return Task.CompletedTask;
                    }

                    if (check == CorruptCheckResult.Corrupt)
                    {
                        Log.Warn("Local file " + path + " appears corrupt (empty content) despite matching cloud timestamp, forcing re-download from cloud");
                        needsDownload = true;
                    }
                    else
                    {
                        return VerifyFullAndDownloadIfNeededAsync(
                            cloudStore,
                            path,
                            localHasFile,
                            cloudSaveTime,
                            localSaveTime,
                            cloudFileSize,
                            localFileSize);
                    }
                }

                if (needsDownload)
                {
                    return DownloadFromCloudAsync(
                        cloudStore,
                        path,
                        localHasFile,
                        cloudSaveTime,
                        localSaveTime,
                        cloudFileSize,
                        localFileSize);
                }

                return Task.CompletedTask;
            }

            if (localHasFile)
            {
                Log.Info("Deleting " + path + " because it does not exist on remote");
                cloudStore.LocalStore.DeleteFile(path);
                cloudStore.LocalStore.DeleteFile(path + ".backup");
                return Task.CompletedTask;
            }

            Log.Debug("Skipping sync for " + path + ", it doesn't exist on either local or cloud");
            return Task.CompletedTask;
        }
        catch (Exception ex)
        {
            Log.Warn("Failed to sync " + path + " from cloud, skipping: " + ex.Message);
            return Task.CompletedTask;
        }
    }

    private static CorruptCheckResult CheckLocalFileCorruptFast(string osPath, int localFileSize)
    {
        if (localFileSize <= 0)
        {
            return CorruptCheckResult.Corrupt;
        }

        try
        {
            Span<byte> buffer = stackalloc byte[64];
            int bytesRead;
            using (var fs = new FileStream(osPath, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite, bufferSize: 64))
            {
                bytesRead = fs.Read(buffer);
            }

            if (bytesRead <= 0 || buffer[0] == 0)
            {
                return CorruptCheckResult.Corrupt;
            }

            for (int i = 0; i < bytesRead; i++)
            {
                byte b = buffer[i];
                if (b == 0)
                {
                    continue;
                }

                if (b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)'\v' or (byte)'\f')
                {
                    continue;
                }

                // Any printable ASCII byte (e.g. '{' for JSON saves) guarantees !IsNullOrWhiteSpace.
                if (b is > 0x20 and < 0x7F)
                {
                    return CorruptCheckResult.Valid;
                }

                return CorruptCheckResult.NeedsFullCheck;
            }

            return bytesRead < localFileSize ? CorruptCheckResult.NeedsFullCheck : CorruptCheckResult.Corrupt;
        }
        catch
        {
            return CorruptCheckResult.NeedsFullCheck;
        }
    }

    private static async Task VerifyFullAndDownloadIfNeededAsync(
        CloudSaveStore cloudStore,
        string path,
        bool localHasFile,
        DateTimeOffset cloudSaveTime,
        DateTimeOffset? localSaveTime,
        int cloudFileSize,
        int? localFileSize)
    {
        try
        {
            string? text = await cloudStore.LocalStore.ReadFileAsync(path);
            if (string.IsNullOrWhiteSpace(text) || text[0] == '\0')
            {
                Log.Warn("Local file " + path + " appears corrupt (empty content) despite matching cloud timestamp, forcing re-download from cloud");
                await DownloadFromCloudAsync(cloudStore, path, localHasFile, cloudSaveTime, localSaveTime, cloudFileSize, localFileSize);
                return;
            }

            LogLevel level = !path.Contains("history", StringComparison.Ordinal) ? LogLevel.Info : LogLevel.Debug;
            Log.LogMessage(
                level,
                LogType.Generic,
                $"Skipping sync for {path}, last modified time matches on local and remote ({cloudSaveTime}). Cloud vs local size: {cloudFileSize} - {localFileSize}.");
        }
        catch (Exception ex)
        {
            Log.Warn("Failed to sync " + path + " from cloud, skipping: " + ex.Message);
        }
    }

    private static async Task DownloadFromCloudAsync(
        CloudSaveStore cloudStore,
        string path,
        bool localHasFile,
        DateTimeOffset cloudSaveTime,
        DateTimeOffset? localSaveTime,
        int cloudFileSize,
        int? localFileSize)
    {
        try
        {
            Log.Info($"Copying {path} from cloud to local. Local file exists: {localHasFile} Cloud vs local time: {cloudSaveTime} - {localSaveTime}. Cloud vs local size: {cloudFileSize} - {localFileSize}.");
            string? cloudContent = await cloudStore.CloudStore.ReadFileAsync(path);
            if (string.IsNullOrWhiteSpace(cloudContent) || cloudContent[0] == '\0')
            {
                Log.Warn("Cloud file " + path + " has empty content, skipping download");
                return;
            }

            await cloudStore.LocalStore.WriteFileAsync(path, cloudContent);
            SyncLocalTimestamp(cloudStore, path);
        }
        catch (Exception ex)
        {
            Log.Warn("Failed to sync " + path + " from cloud, skipping: " + ex.Message);
        }
    }

    private static (bool IsSameProfile, string Description) EvaluateProfileMatchFast(CloudSaveStore cloudStore, string progressPath)
    {
        string? cloudId = null;
        string? localId = null;

        bool sameTimestampAndSize = false;
        try
        {
            if (cloudStore.LocalStore is GodotFileIo godotLocal && cloudStore.CloudStore.FileExists(progressPath))
            {
                string osPath = ProjectSettings.GlobalizePath(godotLocal.GetFullPath(progressPath));
                var fi = new FileInfo(osPath);
                if (fi.Exists && fi.Length > 0)
                {
                    DateTimeOffset cloudTime = cloudStore.CloudStore.GetLastModifiedTime(progressPath);
                    long localSec = new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeSeconds();
                    DateTimeOffset localTime = SaveTimestamps.FromUnixTimeSecondsOrEpoch(localSec, progressPath);
                    int cloudSize = cloudStore.CloudStore.GetFileSize(progressPath);
                    if (cloudTime == localTime && cloudSize == fi.Length)
                    {
                        sameTimestampAndSize = true;
                        localId = TryReadUniqueIdFromOsFile(osPath);
                        if (localId != null)
                        {
                            cloudId = localId;
                        }
                    }
                }
            }
        }
        catch
        {
            sameTimestampAndSize = false;
        }

        if (!sameTimestampAndSize || localId == null)
        {
            cloudId = TryReadUniqueIdFromStore(cloudStore.CloudStore, progressPath);
            localId = TryReadUniqueIdFromStore(cloudStore.LocalStore, progressPath)
                ?? TryReadUniqueIdFromStore(cloudStore.LocalStore, progressPath + ".backup");
        }

        bool isSameProfile = cloudId != null && cloudId == localId;
        string description = isSameProfile
            ? "same profile in the cloud"
            : cloudId == null
                ? "no readable unique_id in the cloud progress"
                : localId == null
                    ? "no readable unique_id in the local progress"
                    : $"profile replaced in the cloud (unique_id {cloudId} vs {localId})";

        return (isSameProfile, description);
    }

    private static string? TryReadUniqueIdFromStore(ISaveStore store, string path)
    {
        try
        {
            if (store is GodotFileIo godotLocal)
            {
                string osPath = ProjectSettings.GlobalizePath(godotLocal.GetFullPath(path));
                return File.Exists(osPath) ? TryReadUniqueIdFromOsFile(osPath) : null;
            }

            if (store is SteamRemoteSaveStore steamStore)
            {
                string canonical = steamStore.CanonicalizePath(path);
                int size = SteamRemoteStorage.GetFileSize(canonical);
                if (size <= 0)
                {
                    return null;
                }

                byte[] bytes = new byte[size];
                int read = SteamRemoteStorage.FileRead(canonical, bytes, size);
                return read > 0 ? ExtractUniqueIdFromUtf8(bytes.AsSpan(0, read)) : null;
            }

            if (!store.FileExists(path))
            {
                return null;
            }

            string? text = store.ReadFile(path);
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            return ExtractUniqueIdFromUtf8(System.Text.Encoding.UTF8.GetBytes(text));
        }
        catch (Exception ex)
        {
            Log.Warn("Could not read unique_id from " + path + ": " + ex.Message);
            return null;
        }
    }

    private static string? TryReadUniqueIdFromOsFile(string osPath)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(osPath);
            return bytes.Length > 0 ? ExtractUniqueIdFromUtf8(bytes) : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? ExtractUniqueIdFromUtf8(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF)
        {
            utf8 = utf8.Slice(3);
        }

        if (utf8.IsEmpty || utf8[0] == 0)
        {
            return null;
        }

        try
        {
            var reader = new Utf8JsonReader(utf8, isFinalBlock: true, state: default);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return null;
            }

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    break;
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    continue;
                }

                bool isUniqueId = reader.ValueTextEquals("unique_id"u8);
                if (!reader.Read())
                {
                    break;
                }

                if (isUniqueId)
                {
                    if (reader.TokenType != JsonTokenType.String)
                    {
                        return null;
                    }

                    string? val = reader.GetString();
                    return string.IsNullOrEmpty(val) ? null : val;
                }

                reader.Skip();
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static void EnqueueTask(List<Task> list, Task task)
    {
        if (!task.IsCompleted)
        {
            list.Add(task);
        }
    }

    private static bool ShouldSyncFileToCloud(string fileName) =>
        !fileName.EndsWith(".backup", StringComparison.Ordinal)
        && !fileName.EndsWith(".pre-repair", StringComparison.Ordinal);

    private static void DeleteStaleLocalOnlyFileFromCloud(CloudSaveStore cloudStore, string directoryPath, string cloudPath)
    {
        string text = directoryPath + "/" + cloudPath;
        Log.Info("Removing stale local-only file from cloud: " + text);
        try
        {
            cloudStore.CloudStore.DeleteFile(text);
        }
        catch (Exception ex)
        {
            Log.Warn("Failed to remove local-only file from cloud " + text + ": " + ex.Message);
        }
    }

    private static void SyncLocalTimestamp(CloudSaveStore cloudStore, string path)
    {
        try
        {
            cloudStore.LocalStore.SetLastModifiedTime(path, cloudStore.CloudStore.GetLastModifiedTime(path));
        }
        catch (Exception ex)
        {
            Log.Warn("Failed to sync timestamp for " + path + ", will re-sync on next launch: " + ex.Message);
        }
    }

    private static void InvokeDeleteSettingsFromCloud(CloudSaveStore cloudStore)
    {
        if (DeleteSettingsFromCloudMethod != null)
        {
            DeleteSettingsFromCloudMethod.Invoke(null, new object[] { cloudStore });
            return;
        }

        try
        {
            if (cloudStore.CloudStore.FileExists("settings.save"))
            {
                Log.Info("Deleting stale settings.save from cloud storage");
                cloudStore.CloudStore.DeleteFile("settings.save");
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Failed to delete settings from cloud: " + ex.Message);
        }
    }

    private static void InvokeCleanupStaleCurrentRunSaves(SaveManager saveManager)
    {
        CleanupStaleCurrentRunSavesMethod?.Invoke(saveManager, null);
    }

    private static bool IsSyncEnvironmentAlive()
    {
        return SteamInitializer.Initialized
            && NGame.Instance != null
            && GodotObject.IsInstanceValid(NGame.Instance);
    }

    private static async Task YieldFrameOrTask()
    {
        NGame? game = NGame.Instance;
        if (game != null && GodotObject.IsInstanceValid(game) && game.GetTree() is SceneTree tree)
        {
            await game.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        else
        {
            await Task.Yield();
        }
    }
}
