using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.TestSupport;
using RunResumer.Proto;

namespace RunResumer.Storage;

internal sealed record ProfileStorageInfo(
    int ProfileId,
    bool IsCurrentProfile,
    int FileCount,
    long TotalBytes);

internal sealed record PruneResult(
    int ProfileId,
    int DeletedCount,
    long FreedBytes);

internal sealed record MigratedFileRecord(
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("size_bytes")] long SizeBytes);

internal static class RunArchiveStorage
{
    private const string LegacyArchiveDirName = "run_resumer";
    private const string ArchiveExtension = ".rrpb";
    private const string SizesFileName = "sizes.json";
    private const string MigrationLedgerFileName = "migration.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly AccessTools.FieldRef<SaveManager, ISaveStore> SaveStoreRef =
        AccessTools.FieldRefAccess<SaveManager, ISaveStore>("_saveStore");

    private sealed record ArchiveIndex(HashSet<int> Floors, bool IsImported);

    private static readonly object _sync = new();
    private static readonly IModStorageBackend DefaultBackend = new LiveModStorageBackend();
    private static readonly Dictionary<(int profileId, long startTime), ArchiveIndex> _floorIndexCache = new();
    private static readonly HashSet<int> _migratedProfiles = new();
    private static (int profileId, long startTime, RunArchive archive)? _activeArchive;

    internal static bool SuppressGameLogging { get; set; }

    public static void InvalidateCache()
    {
        lock (_sync)
        {
            _floorIndexCache.Clear();
            _migratedProfiles.Clear();
            _activeArchive = null;
        }
    }

    public static void CaptureFloor(SerializableRun run)
    {
        if (TestMode.IsOn || run.Players.Count != 1)
        {
            return;
        }

        int profileId = SaveManager.Instance.CurrentProfileId;
        string? legacyDir = TryGetLegacyArchiveDirectoryOsPath(profileId);

        lock (_sync)
        {
            EnsureProfileMigratedLocked(DefaultBackend, profileId, legacyDir);
            CaptureFloorCore(DefaultBackend, profileId, run);
        }
    }

    public static bool HasFloor(RunHistory? history, int floorNum)
    {
        if (TestMode.IsOn || history == null || history.Players.Count != 1 || floorNum <= 0)
        {
            return false;
        }

        int profileId = SaveManager.Instance.CurrentProfileId;
        string? legacyDir = TryGetLegacyArchiveDirectoryOsPath(profileId);

        lock (_sync)
        {
            EnsureProfileMigratedLocked(DefaultBackend, profileId, legacyDir);
            return GetOrLoadArchiveIndexLocked(DefaultBackend, profileId, history.StartTime).Floors.Contains(floorNum);
        }
    }

    public static bool HasAnyFloor(RunHistory? history)
    {
        if (TestMode.IsOn || history == null || history.Players.Count != 1)
        {
            return false;
        }

        int profileId = SaveManager.Instance.CurrentProfileId;
        string? legacyDir = TryGetLegacyArchiveDirectoryOsPath(profileId);

        lock (_sync)
        {
            EnsureProfileMigratedLocked(DefaultBackend, profileId, legacyDir);
            return GetOrLoadArchiveIndexLocked(DefaultBackend, profileId, history.StartTime).Floors.Count > 0;
        }
    }

    public static bool IsImported(RunHistory? history)
    {
        if (TestMode.IsOn || history == null || history.Players.Count != 1)
        {
            return false;
        }

        return IsImported(history.StartTime);
    }

    public static bool IsImported(long startTime)
    {
        if (TestMode.IsOn || startTime <= 0)
        {
            return false;
        }

        int profileId = SaveManager.Instance.CurrentProfileId;
        string? legacyDir = TryGetLegacyArchiveDirectoryOsPath(profileId);

        lock (_sync)
        {
            EnsureProfileMigratedLocked(DefaultBackend, profileId, legacyDir);
            return GetOrLoadArchiveIndexLocked(DefaultBackend, profileId, startTime).IsImported;
        }
    }

    public static bool TryReadArchive(long startTime, out RunArchive? archive)
    {
        archive = null;
        if (TestMode.IsOn)
        {
            return false;
        }

        int profileId = SaveManager.Instance.CurrentProfileId;
        string? legacyDir = TryGetLegacyArchiveDirectoryOsPath(profileId);

        lock (_sync)
        {
            EnsureProfileMigratedLocked(DefaultBackend, profileId, legacyDir);
            return TryReadArchiveCore(DefaultBackend, profileId, startTime, out archive);
        }
    }

    public static bool DoesArchiveExist(long startTime)
    {
        if (TestMode.IsOn)
        {
            return false;
        }

        int profileId = SaveManager.Instance.CurrentProfileId;
        string? legacyDir = TryGetLegacyArchiveDirectoryOsPath(profileId);

        lock (_sync)
        {
            EnsureProfileMigratedLocked(DefaultBackend, profileId, legacyDir);
            return DefaultBackend.Exists(GetArchiveKey(profileId, startTime));
        }
    }

    public static void WriteImportedArchive(RunArchive archive)
    {
        if (TestMode.IsOn)
        {
            return;
        }

        int profileId = SaveManager.Instance.CurrentProfileId;
        string? legacyDir = TryGetLegacyArchiveDirectoryOsPath(profileId);

        lock (_sync)
        {
            EnsureProfileMigratedLocked(DefaultBackend, profileId, legacyDir);
            WriteImportedArchiveCore(DefaultBackend, profileId, archive);
        }
    }

    public static void DeleteArchiveIfExists(long startTime)
    {
        if (TestMode.IsOn)
        {
            return;
        }

        int profileId = SaveManager.Instance.CurrentProfileId;
        string? legacyDir = TryGetLegacyArchiveDirectoryOsPath(profileId);

        lock (_sync)
        {
            EnsureProfileMigratedLocked(DefaultBackend, profileId, legacyDir);
            DeleteArchiveIfExistsCore(DefaultBackend, profileId, startTime);
        }
    }

    public static SerializableRun? LoadFloor(RunHistory history, int floorNum)
    {
        if (TestMode.IsOn || history.Players.Count != 1)
        {
            return null;
        }

        int profileId = SaveManager.Instance.CurrentProfileId;
        string? legacyDir = TryGetLegacyArchiveDirectoryOsPath(profileId);

        lock (_sync)
        {
            EnsureProfileMigratedLocked(DefaultBackend, profileId, legacyDir);
            if (!TryReadArchiveCore(DefaultBackend, profileId, history.StartTime, out RunArchive? archive) || archive == null)
            {
                return null;
            }

            return RunArchiveCodec.ReconstructRun(archive, floorNum, history);
        }
    }

    public static void CleanupOrphans()
    {
        if (TestMode.IsOn || !SaveManager.Instance.IsProfileInitialized)
        {
            return;
        }

        try
        {
            int profileId = SaveManager.Instance.CurrentProfileId;
            string? legacyDir = TryGetLegacyArchiveDirectoryOsPath(profileId);

            HashSet<long> knownStartTimes = new();
            foreach (string name in ModHelper.GetRunHistoryNames())
            {
                string stem = Path.GetFileNameWithoutExtension(name);
                if (long.TryParse(stem, NumberStyles.Integer, CultureInfo.InvariantCulture, out long startTime))
                {
                    knownStartTimes.Add(startTime);
                }
            }

            if (SaveManager.Instance.HasRunSave)
            {
                ReadSaveResult<SerializableRun> current = SaveManager.Instance.LoadRunSave();
                if (current.Success && current.SaveData != null)
                {
                    knownStartTimes.Add(current.SaveData.StartTime);
                }
            }

            if (RunManager.Instance.IsInProgress && RunManager.Instance.ShouldSave)
            {
                knownStartTimes.Add(RunManager.Instance.ToSave(null).StartTime);
            }

            lock (_sync)
            {
                EnsureProfileMigratedLocked(DefaultBackend, profileId, legacyDir);
                int deleted = CleanupOrphansCore(DefaultBackend, profileId, knownStartTimes);
                if (deleted > 0)
                {
                    Log.Info($"[RunResumer] Cleaned up {deleted} orphan replay archive(s).");
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[RunResumer] Orphan cleanup skipped: {ex.Message}");
        }
    }

    public static IReadOnlyList<ProfileStorageInfo> GetAllProfileStorageStats()
    {
        var results = new List<ProfileStorageInfo>(ProfileSaveManager.maxProfileCount);
        if (TestMode.IsOn)
        {
            return results;
        }

        int currentProfileId = SaveManager.Instance.IsProfileInitialized
            ? SaveManager.Instance.CurrentProfileId
            : -1;

        lock (_sync)
        {
            for (int profileId = 1; profileId <= ProfileSaveManager.maxProfileCount; profileId++)
            {
                string? legacyDir = TryGetLegacyArchiveDirectoryOsPath(profileId);
                EnsureProfileMigratedLocked(DefaultBackend, profileId, legacyDir);
                (int fileCount, long totalBytes) = MeasureProfileStorageCore(DefaultBackend, profileId);
                results.Add(new ProfileStorageInfo(
                    profileId,
                    profileId == currentProfileId,
                    fileCount,
                    totalBytes));
            }
        }

        return results;
    }

    public static PruneResult DeleteOldestArchives(int profileId, int count)
    {
        if (TestMode.IsOn || count <= 0 || profileId < 1 || profileId > ProfileSaveManager.maxProfileCount)
        {
            return new PruneResult(profileId, 0, 0L);
        }

        long? protectedStartTime = null;
        if (SaveManager.Instance.IsProfileInitialized &&
            profileId == SaveManager.Instance.CurrentProfileId &&
            RunManager.Instance.IsInProgress &&
            RunManager.Instance.ShouldSave)
        {
            try
            {
                protectedStartTime = RunManager.Instance.ToSave(null).StartTime;
            }
            catch
            {
                // Ignore if run state is not serializable at this moment
            }
        }

        string? legacyDir = TryGetLegacyArchiveDirectoryOsPath(profileId);
        lock (_sync)
        {
            EnsureProfileMigratedLocked(DefaultBackend, profileId, legacyDir);
            (int deletedCount, long freedBytes, List<long> deletedStartTimes) =
                DeleteOldestArchivesCore(DefaultBackend, profileId, count, protectedStartTime);

            foreach (long startTime in deletedStartTimes)
            {
                _floorIndexCache.Remove((profileId, startTime));
                if (_activeArchive is { profileId: var activeProfile, startTime: var activeStart } &&
                    activeProfile == profileId && activeStart == startTime)
                {
                    _activeArchive = null;
                }
            }

            if (deletedCount > 0)
            {
                Log.Info($"[RunResumer] Pruned {deletedCount} oldest archive(s) from Profile {profileId} (freed {FormatBytes(freedBytes)}).");
            }

            return new PruneResult(profileId, deletedCount, freedBytes);
        }
    }

    internal static bool MigrateLegacyDirectory(IModStorageBackend storage, int profileId, string? legacyDir)
    {
        if (string.IsNullOrEmpty(legacyDir) || !Directory.Exists(legacyDir))
        {
            return true;
        }

        string ledgerKey = GetProfileFileKey(profileId, MigrationLedgerFileName);
        string sizesKey = GetProfileFileKey(profileId, SizesFileName);

        Dictionary<string, MigratedFileRecord> ledger = LoadJsonDictionary<MigratedFileRecord>(storage, ledgerKey);
        Dictionary<string, long> sizes = LoadJsonDictionary<long>(storage, sizesKey);

        bool ledgerChanged = false;
        bool sizesChanged = false;
        bool allSucceeded = true;

        List<string> legacyFiles;
        try
        {
            legacyFiles = Directory.EnumerateFiles(legacyDir, "*" + ArchiveExtension)
                .OrderBy(static p => p, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex)
        {
            LogWarnSafe($"[RunResumer] Could not enumerate legacy archives in {legacyDir}: {ex.Message}");
            return false;
        }

        foreach (string legacyPath in legacyFiles)
        {
            string fileName = Path.GetFileName(legacyPath);
            if (ledger.ContainsKey(fileName))
            {
                continue;
            }

            string key = GetProfileFileKey(profileId, fileName);
            if (!ModStorageNameValidator.IsValidDataName(key))
            {
                LogWarnSafe($"[RunResumer] Skipping legacy archive with invalid ModStorage name '{fileName}'.");
                continue;
            }

            byte[] srcBytes;
            try
            {
                srcBytes = File.ReadAllBytes(legacyPath);
            }
            catch (Exception ex)
            {
                LogWarnSafe($"[RunResumer] Could not read legacy archive '{legacyPath}': {ex.Message}");
                allSucceeded = false;
                continue;
            }

            string srcSha256 = Convert.ToHexStringLower(SHA256.HashData(srcBytes));

            if (!storage.Exists(key))
            {
                if (!WriteAndVerifyBytes(storage, key, srcBytes))
                {
                    allSucceeded = false;
                    continue;
                }

                sizes[fileName] = srcBytes.Length;
                sizesChanged = true;
                ledger[fileName] = new MigratedFileRecord(srcSha256, srcBytes.Length);
                ledgerChanged = true;
                continue;
            }

            byte[]? existingBytes = storage.ReadBytes(key);
            if (existingBytes != null && existingBytes.AsSpan().SequenceEqual(srcBytes))
            {
                if (!sizes.TryGetValue(fileName, out long recordedSize) || recordedSize != existingBytes.Length)
                {
                    sizes[fileName] = existingBytes.Length;
                    sizesChanged = true;
                }

                ledger[fileName] = new MigratedFileRecord(srcSha256, existingBytes.Length);
                ledgerChanged = true;
                continue;
            }

            RunArchive? legacyArchive = TryDeserializeArchive(srcBytes);
            RunArchive? existingArchive = existingBytes != null ? TryDeserializeArchive(existingBytes) : null;

            bool legacyWins = legacyArchive != null &&
                              (existingArchive == null || legacyArchive.Floors.Count > existingArchive.Floors.Count);

            if (legacyWins)
            {
                if (!WriteAndVerifyBytes(storage, key, srcBytes))
                {
                    allSucceeded = false;
                    continue;
                }

                sizes[fileName] = srcBytes.Length;
                sizesChanged = true;
                ledger[fileName] = new MigratedFileRecord(srcSha256, srcBytes.Length);
                ledgerChanged = true;
            }
            else if (existingBytes != null)
            {
                if (!sizes.TryGetValue(fileName, out long recordedSize) || recordedSize != existingBytes.Length)
                {
                    sizes[fileName] = existingBytes.Length;
                    sizesChanged = true;
                }

                string existingSha = Convert.ToHexStringLower(SHA256.HashData(existingBytes));
                ledger[fileName] = new MigratedFileRecord(existingSha, existingBytes.Length);
                ledgerChanged = true;
            }
            else
            {
                allSucceeded = false;
            }
        }

        if (sizesChanged)
        {
            WriteJsonDictionary(storage, sizesKey, sizes);
        }

        if (ledgerChanged)
        {
            if (!WriteJsonDictionary(storage, ledgerKey, ledger))
            {
                allSucceeded = false;
            }
        }

        return allSucceeded;
    }

    internal static (int FileCount, long TotalBytes) MeasureProfileStorageCore(IModStorageBackend storage, int profileId)
    {
        string folder = GetProfileFolder(profileId);
        IReadOnlyList<string> keys = storage.List(folder);

        string sizesKey = GetProfileFileKey(profileId, SizesFileName);
        Dictionary<string, long> sizes = LoadJsonDictionary<long>(storage, sizesKey);
        bool sizesChanged = false;

        int fileCount = 0;
        long totalBytes = 0L;
        HashSet<string> presentFileNames = new(StringComparer.Ordinal);

        foreach (string key in keys)
        {
            if (!key.EndsWith(ArchiveExtension, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string fileName = Path.GetFileName(key);
            presentFileNames.Add(fileName);

            if (!sizes.TryGetValue(fileName, out long fileSize) || fileSize < 0)
            {
                byte[]? data = storage.ReadBytes(key);
                if (data == null)
                {
                    continue;
                }

                fileSize = data.Length;
                sizes[fileName] = fileSize;
                sizesChanged = true;
            }

            fileCount++;
            totalBytes += fileSize;
        }

        List<string>? staleKeys = null;
        foreach (string recordedName in sizes.Keys)
        {
            if (!presentFileNames.Contains(recordedName))
            {
                staleKeys ??= new List<string>();
                staleKeys.Add(recordedName);
            }
        }

        if (staleKeys != null)
        {
            foreach (string stale in staleKeys)
            {
                sizes.Remove(stale);
            }
            sizesChanged = true;
        }

        if (sizesChanged)
        {
            WriteJsonDictionary(storage, sizesKey, sizes);
        }

        return (fileCount, totalBytes);
    }

    internal static (int DeletedCount, long FreedBytes, List<long> DeletedStartTimes) DeleteOldestArchivesCore(
        IModStorageBackend storage,
        int profileId,
        int count,
        long? protectedStartTime = null)
    {
        var deletedStartTimes = new List<long>();
        if (count <= 0)
        {
            return (0, 0L, deletedStartTimes);
        }

        string folder = GetProfileFolder(profileId);
        IReadOnlyList<string> keys = storage.List(folder);
        if (keys.Count == 0)
        {
            return (0, 0L, deletedStartTimes);
        }

        string sizesKey = GetProfileFileKey(profileId, SizesFileName);
        Dictionary<string, long> sizes = LoadJsonDictionary<long>(storage, sizesKey);
        bool sizesChanged = false;

        var entries = new List<(string Key, string FileName, long SortKey, long? StartTime, long SizeBytes)>();
        foreach (string key in keys)
        {
            if (!key.EndsWith(ArchiveExtension, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string fileName = Path.GetFileName(key);
            string stem = Path.GetFileNameWithoutExtension(fileName);
            long? parsedStartTime = long.TryParse(stem, NumberStyles.Integer, CultureInfo.InvariantCulture, out long st)
                ? st
                : null;

            if (protectedStartTime.HasValue && parsedStartTime == protectedStartTime.Value)
            {
                continue;
            }

            if (!sizes.TryGetValue(fileName, out long sizeBytes) || sizeBytes < 0)
            {
                byte[]? data = storage.ReadBytes(key);
                sizeBytes = data?.Length ?? 0L;
                if (data != null)
                {
                    sizes[fileName] = sizeBytes;
                    sizesChanged = true;
                }
            }

            long sortKey = parsedStartTime ?? 0L;
            entries.Add((key, fileName, sortKey, parsedStartTime, sizeBytes));
        }

        entries.Sort((a, b) =>
        {
            int cmp = a.SortKey.CompareTo(b.SortKey);
            return cmp != 0 ? cmp : string.Compare(a.FileName, b.FileName, StringComparison.Ordinal);
        });

        int deletedCount = 0;
        long freedBytes = 0L;
        int toDelete = Math.Min(count, entries.Count);

        for (int i = 0; i < toDelete; i++)
        {
            var entry = entries[i];
            if (storage.Delete(entry.Key))
            {
                deletedCount++;
                freedBytes += entry.SizeBytes;
                if (sizes.Remove(entry.FileName))
                {
                    sizesChanged = true;
                }
                if (entry.StartTime.HasValue)
                {
                    deletedStartTimes.Add(entry.StartTime.Value);
                }
            }
            else
            {
                LogWarnSafe($"[RunResumer] Could not delete archive {entry.Key}");
            }
        }

        if (sizesChanged)
        {
            WriteJsonDictionary(storage, sizesKey, sizes);
        }

        return (deletedCount, freedBytes, deletedStartTimes);
    }

    internal static int CleanupOrphansCore(IModStorageBackend storage, int profileId, IReadOnlySet<long> knownStartTimes)
    {
        string folder = GetProfileFolder(profileId);
        IReadOnlyList<string> keys = storage.List(folder);
        if (keys.Count == 0)
        {
            return 0;
        }

        string sizesKey = GetProfileFileKey(profileId, SizesFileName);
        Dictionary<string, long> sizes = LoadJsonDictionary<long>(storage, sizesKey);
        bool sizesChanged = false;
        int deleted = 0;

        foreach (string key in keys)
        {
            if (!key.EndsWith(ArchiveExtension, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string fileName = Path.GetFileName(key);
            string stem = Path.GetFileNameWithoutExtension(fileName);
            if (long.TryParse(stem, NumberStyles.Integer, CultureInfo.InvariantCulture, out long startTime) &&
                !knownStartTimes.Contains(startTime))
            {
                if (storage.Delete(key))
                {
                    _floorIndexCache.Remove((profileId, startTime));
                    if (_activeArchive is { profileId: var activeProfile, startTime: var activeStart } &&
                        activeProfile == profileId && activeStart == startTime)
                    {
                        _activeArchive = null;
                    }
                    if (sizes.Remove(fileName))
                    {
                        sizesChanged = true;
                    }
                    deleted++;
                }
                else
                {
                    LogWarnSafe($"[RunResumer] Could not delete orphan archive {key}");
                }
            }
        }

        if (sizesChanged)
        {
            WriteJsonDictionary(storage, sizesKey, sizes);
        }

        return deleted;
    }

    internal static void CaptureFloorCore(IModStorageBackend storage, int profileId, SerializableRun run)
    {
        int floorNum = run.FloorReached + 1;
        string key = GetArchiveKey(profileId, run.StartTime);

        try
        {
            RunArchive archive = GetOrLoadArchiveForWrite(storage, profileId, run, key);
            RunArchiveCodec.UpsertFloor(archive, run, floorNum);

            byte[] compressed = RunArchiveCodec.SerializeCompressed(archive);
            if (!storage.WriteBytes(key, compressed))
            {
                LogErrorSafe($"[RunResumer] Failed to write floor {floorNum} for run {run.StartTime} to ModStorage.");
                return;
            }

            RecordArchiveSize(storage, profileId, GetArchiveFileName(run.StartTime), compressed.Length);
            UpdateFloorIndexCacheLocked(profileId, archive);
        }
        catch (Exception ex)
        {
            LogErrorSafe($"[RunResumer] Failed to capture floor {floorNum} for run {run.StartTime}: {ex}");
        }
    }

    internal static bool TryReadArchiveCore(IModStorageBackend storage, int profileId, long startTime, out RunArchive? archive)
    {
        archive = null;
        string key = GetArchiveKey(profileId, startTime);
        byte[]? bytes = storage.ReadBytes(key);
        if (bytes == null)
        {
            return false;
        }

        try
        {
            archive = RunArchiveCodec.DeserializeCompressed(bytes);
            return true;
        }
        catch (Exception ex)
        {
            LogWarnSafe($"[RunResumer] Failed to read archive {key}: {ex.Message}");
            return false;
        }
    }

    internal static void WriteImportedArchiveCore(IModStorageBackend storage, int profileId, RunArchive archive)
    {
        string key = GetArchiveKey(profileId, archive.StartTime);
        byte[] compressed = RunArchiveCodec.SerializeCompressed(archive);
        if (!storage.WriteBytes(key, compressed))
        {
            throw new IOException($"Failed to write imported archive '{key}' to ModStorage.");
        }

        RecordArchiveSize(storage, profileId, GetArchiveFileName(archive.StartTime), compressed.Length);
        UpdateFloorIndexCacheLocked(profileId, archive);
    }

    internal static void DeleteArchiveIfExistsCore(IModStorageBackend storage, int profileId, long startTime)
    {
        string key = GetArchiveKey(profileId, startTime);
        if (storage.Exists(key))
        {
            storage.Delete(key);
        }

        RemoveArchiveSize(storage, profileId, GetArchiveFileName(startTime));
        _floorIndexCache.Remove((profileId, startTime));
        if (_activeArchive is { profileId: var activeProfile, startTime: var activeStart } &&
            activeProfile == profileId && activeStart == startTime)
        {
            _activeArchive = null;
        }
    }

    internal static string FormatBytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024L)
        {
            return $"{bytes} B";
        }

        double kb = bytes / 1024.0;
        if (kb < 1024.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{kb:0.#} KB");
        }

        double mb = kb / 1024.0;
        if (mb < 1024.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{mb:0.##} MB");
        }

        double gb = mb / 1024.0;
        return string.Create(CultureInfo.InvariantCulture, $"{gb:0.##} GB");
    }

    private static void EnsureProfileMigratedLocked(IModStorageBackend storage, int profileId, string? legacyDir)
    {
        if (_migratedProfiles.Contains(profileId))
        {
            return;
        }

        if (MigrateLegacyDirectory(storage, profileId, legacyDir))
        {
            _migratedProfiles.Add(profileId);
        }
    }

    private static ArchiveIndex GetOrLoadArchiveIndexLocked(IModStorageBackend storage, int profileId, long startTime)
    {
        if (_floorIndexCache.TryGetValue((profileId, startTime), out ArchiveIndex? cached))
        {
            return cached;
        }

        string key = GetArchiveKey(profileId, startTime);
        byte[]? bytes = storage.ReadBytes(key);
        if (bytes == null)
        {
            ArchiveIndex empty = new(new HashSet<int>(), IsImported: false);
            _floorIndexCache[(profileId, startTime)] = empty;
            return empty;
        }

        try
        {
            RunArchive archive = RunArchiveCodec.DeserializeCompressed(bytes);
            return UpdateFloorIndexCacheLocked(profileId, archive);
        }
        catch (Exception ex)
        {
            LogWarnSafe($"[RunResumer] Failed to index archive {key}: {ex.Message}");
            ArchiveIndex empty = new(new HashSet<int>(), IsImported: false);
            _floorIndexCache[(profileId, startTime)] = empty;
            return empty;
        }
    }

    private static RunArchive GetOrLoadArchiveForWrite(IModStorageBackend storage, int profileId, SerializableRun run, string key)
    {
        if (_activeArchive is { } cached && cached.profileId == profileId && cached.startTime == run.StartTime)
        {
            return cached.archive;
        }

        RunArchive archive;
        byte[]? existingBytes = storage.ReadBytes(key);
        if (existingBytes != null)
        {
            try
            {
                archive = RunArchiveCodec.DeserializeCompressed(existingBytes);
                if (archive.ArchiveFormatVersion != RunArchiveCodec.CurrentArchiveVersion)
                {
                    archive = RunArchiveCodec.CreateNewArchive(run);
                }
            }
            catch (Exception ex)
            {
                LogWarnSafe($"[RunResumer] Existing archive {key} unreadable, recreating: {ex.Message}");
                archive = RunArchiveCodec.CreateNewArchive(run);
            }
        }
        else
        {
            archive = RunArchiveCodec.CreateNewArchive(run);
        }

        _activeArchive = (profileId, run.StartTime, archive);
        return archive;
    }

    private static ArchiveIndex UpdateFloorIndexCacheLocked(int profileId, RunArchive archive)
    {
        HashSet<int> floors = new(archive.Floors.Count);
        foreach (PbFloorSnapshot floor in archive.Floors)
        {
            floors.Add(floor.FloorNum);
        }

        ArchiveIndex index = new(floors, archive.IsImported);
        _floorIndexCache[(profileId, archive.StartTime)] = index;
        return index;
    }

    private static bool WriteAndVerifyBytes(IModStorageBackend storage, string key, byte[] srcBytes)
    {
        if (!storage.WriteBytes(key, srcBytes))
        {
            LogWarnSafe($"[RunResumer] ModStorage.WriteBytes returned false for '{key}'; legacy copy remains intact.");
            return false;
        }

        byte[]? readBack = storage.ReadBytes(key);
        if (readBack == null || !readBack.AsSpan().SequenceEqual(srcBytes))
        {
            LogErrorSafe($"[RunResumer] Readback verification failed for migrated archive '{key}'; legacy copy remains intact.");
            return false;
        }

        return true;
    }

    private static RunArchive? TryDeserializeArchive(byte[] bytes)
    {
        try
        {
            return RunArchiveCodec.DeserializeCompressed(bytes);
        }
        catch
        {
            return null;
        }
    }

    private static Dictionary<string, TValue> LoadJsonDictionary<TValue>(IModStorageBackend storage, string key)
    {
        string? json = storage.ReadText(key);
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, TValue>(StringComparer.Ordinal);
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, TValue>>(json, JsonOptions)
                   ?? new Dictionary<string, TValue>(StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, TValue>(StringComparer.Ordinal);
        }
    }

    private static bool WriteJsonDictionary<TValue>(IModStorageBackend storage, string key, Dictionary<string, TValue> dict)
    {
        string json = JsonSerializer.Serialize(dict, JsonOptions);
        return storage.WriteText(key, json);
    }

    private static void RecordArchiveSize(IModStorageBackend storage, int profileId, string fileName, long byteLength)
    {
        string sizesKey = GetProfileFileKey(profileId, SizesFileName);
        Dictionary<string, long> sizes = LoadJsonDictionary<long>(storage, sizesKey);
        sizes[fileName] = byteLength;
        WriteJsonDictionary(storage, sizesKey, sizes);
    }

    private static void RemoveArchiveSize(IModStorageBackend storage, int profileId, string fileName)
    {
        string sizesKey = GetProfileFileKey(profileId, SizesFileName);
        Dictionary<string, long> sizes = LoadJsonDictionary<long>(storage, sizesKey);
        if (sizes.Remove(fileName))
        {
            WriteJsonDictionary(storage, sizesKey, sizes);
        }
    }

    private static string GetProfileFolder(int profileId) => $"profile{profileId}";

    private static string GetArchiveFileName(long startTime) => $"{startTime}{ArchiveExtension}";

    private static string GetProfileFileKey(int profileId, string fileName) => $"profile{profileId}/{fileName}";

    private static string GetArchiveKey(int profileId, long startTime) => $"profile{profileId}/{startTime}{ArchiveExtension}";

    private static string? TryGetLegacyArchiveDirectoryOsPath(int profileId)
    {
        try
        {
            ISaveStore saveStore = SaveStoreRef(SaveManager.Instance);
            string userPath = saveStore.GetFullPath(Path.Combine(UserDataPathProvider.GetProfileDir(profileId), LegacyArchiveDirName));
            return ProjectSettings.GlobalizePath(userPath);
        }
        catch
        {
            return null;
        }
    }

    private static void LogWarnSafe(string message)
    {
        if (SuppressGameLogging)
        {
            return;
        }

        try
        {
            LogWarnCore(message);
        }
        catch
        {
            // Ignore when sts2.dll logging is unavailable
        }
    }

    private static void LogErrorSafe(string message)
    {
        if (SuppressGameLogging)
        {
            return;
        }

        try
        {
            LogErrorCore(message);
        }
        catch
        {
            // Ignore when sts2.dll logging is unavailable
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void LogWarnCore(string message) => Log.Warn(message);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void LogErrorCore(string message) => Log.Error(message);
}
