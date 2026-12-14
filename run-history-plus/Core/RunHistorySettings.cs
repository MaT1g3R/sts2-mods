using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace RunHistoryPlus.Core;

public sealed record RunHistorySettings(
    [property: JsonPropertyName("chunk_size")] int ChunkSize = RunHistorySettings.DefaultChunkSize)
{
    public const int PreloadDisabledChunkSize = 0;
    public const int DefaultChunkSize = 16;
    public const int MaxCachedChunks = 3;

    public static readonly int[] ChunkSizePresets = { 0, 8, 16, 32, 64 };

    public static string GetPresetLabel(int preset)
    {
        return preset == PreloadDisabledChunkSize ? "Off" : preset.ToString();
    }

    public static int NormalizeChunkSize(int value)
    {
        if (value == PreloadDisabledChunkSize)
        {
            return PreloadDisabledChunkSize;
        }

        if (value < 0)
        {
            return DefaultChunkSize;
        }

        for (int i = 0; i < ChunkSizePresets.Length; i++)
        {
            if (ChunkSizePresets[i] == value)
            {
                return value;
            }
        }

        int bestPreset = DefaultChunkSize;
        int bestDiff = int.MaxValue;
        for (int i = 0; i < ChunkSizePresets.Length; i++)
        {
            int preset = ChunkSizePresets[i];
            if (preset <= 0)
            {
                continue;
            }

            int diff = Math.Abs(preset - value);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestPreset = preset;
            }
        }

        return bestPreset;
    }
}

internal interface IRunHistorySettingsBackend
{
    string? ReadText(string name);
    bool WriteText(string name, string text);
}

internal sealed class ModStorageSettingsBackend : IRunHistorySettingsBackend
{
    private const string ModId = "RunHistoryPlus";
    private ModStorage? _storage;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private ModStorage? TryGetStorage()
    {
        if (_storage != null)
        {
            return _storage;
        }

        try
        {
            _storage = ModStorage.For(ModId);
            return _storage;
        }
        catch
        {
            return null;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public string? ReadText(string name) => TryGetStorage()?.ReadText(name);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool WriteText(string name, string text) => TryGetStorage()?.WriteText(name, text) == true;
}

public sealed class RunHistorySettingsStore
{
    internal const string ModStorageSettingsFileName = "settings.json";
    private const string LegacySettingsGodotPath = "user://run_history_plus_settings.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private static readonly Lazy<RunHistorySettingsStore> LazyInstance = new(() => new RunHistorySettingsStore());

    private readonly object _gate = new();
    private readonly string? _explicitFilePath;
    private readonly Func<IRunHistorySettingsBackend?>? _modStorageResolver;
    private readonly Func<string?> _legacyFilePathResolver;
    private bool _loaded;
    private int _chunkSize = RunHistorySettings.DefaultChunkSize;

    public static RunHistorySettingsStore Instance => LazyInstance.Value;

    public event Action<int>? ChunkSizeChanged;

    public RunHistorySettingsStore()
    {
        _modStorageResolver = CreateDefaultModStorageBackend;
        _legacyFilePathResolver = ResolveDefaultGodotPath;
    }

    public RunHistorySettingsStore(string filePath)
    {
        _explicitFilePath = filePath;
        _modStorageResolver = null;
        _legacyFilePathResolver = static () => null;
        EnsureLoaded();
    }

    internal RunHistorySettingsStore(
        IRunHistorySettingsBackend? modStorageBackend,
        Func<string?> legacyFilePathResolver)
    {
        _modStorageResolver = () => modStorageBackend;
        _legacyFilePathResolver = legacyFilePathResolver;
    }

    public int ChunkSize
    {
        get
        {
            lock (_gate)
            {
                EnsureLoadedLocked();
                return _chunkSize;
            }
        }
    }

    public void SetChunkSize(int value)
    {
        int normalized = RunHistorySettings.NormalizeChunkSize(value);
        bool changed;
        string? explicitPath;
        IRunHistorySettingsBackend? modStorage;
        string? legacyPath;

        lock (_gate)
        {
            EnsureLoadedLocked();
            changed = _chunkSize != normalized;
            _chunkSize = normalized;
            explicitPath = _explicitFilePath;
            modStorage = explicitPath == null ? ResolveModStorageBackend() : null;
            legacyPath = explicitPath == null && modStorage == null ? _legacyFilePathResolver() : null;
        }

        if (!string.IsNullOrEmpty(explicitPath))
        {
            SaveToFile(explicitPath, normalized);
        }
        else if (modStorage != null)
        {
            string json = SerializeChunkSize(normalized);
            if (!modStorage.WriteText(ModStorageSettingsFileName, json))
            {
                LogWarnSafe("[RunHistoryPlus] Failed to save settings.json via ModStorage.");
            }
        }
        else if (!string.IsNullOrEmpty(legacyPath))
        {
            SaveToFile(legacyPath, normalized);
        }

        if (changed)
        {
            ChunkSizeChanged?.Invoke(normalized);
        }
    }

    public static int LoadFromFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return RunHistorySettings.DefaultChunkSize;
        }

        try
        {
            string json = File.ReadAllText(filePath);
            return TryParseChunkSize(json, out int chunkSize)
                ? chunkSize
                : RunHistorySettings.DefaultChunkSize;
        }
        catch
        {
            return RunHistorySettings.DefaultChunkSize;
        }
    }

    public static void SaveToFile(string filePath, int chunkSize)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        int normalized = RunHistorySettings.NormalizeChunkSize(chunkSize);
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            string json = SerializeChunkSize(normalized);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, filePath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Best effort cleanup
            }
        }
    }

    private void EnsureLoaded()
    {
        lock (_gate)
        {
            EnsureLoadedLocked();
        }
    }

    private void EnsureLoadedLocked()
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;

        if (!string.IsNullOrEmpty(_explicitFilePath))
        {
            _chunkSize = LoadFromFile(_explicitFilePath);
            return;
        }

        IRunHistorySettingsBackend? modStorage = ResolveModStorageBackend();
        if (modStorage != null)
        {
            string? existingJson = modStorage.ReadText(ModStorageSettingsFileName);
            if (existingJson != null)
            {
                _chunkSize = TryParseChunkSize(existingJson, out int existingChunkSize)
                    ? existingChunkSize
                    : RunHistorySettings.DefaultChunkSize;
                return;
            }
        }

        string? legacyPath = _legacyFilePathResolver();
        if (string.IsNullOrWhiteSpace(legacyPath) || !File.Exists(legacyPath))
        {
            _chunkSize = RunHistorySettings.DefaultChunkSize;
            return;
        }

        string legacyJson;
        try
        {
            legacyJson = File.ReadAllText(legacyPath);
        }
        catch
        {
            _chunkSize = RunHistorySettings.DefaultChunkSize;
            return;
        }

        if (!TryParseChunkSize(legacyJson, out int legacyChunkSize))
        {
            _chunkSize = RunHistorySettings.DefaultChunkSize;
            return;
        }

        _chunkSize = legacyChunkSize;

        // Non-destructive copy-on-miss migration into ModStorage with readback verification.
        if (modStorage != null)
        {
            string migratedJson = SerializeChunkSize(legacyChunkSize);
            if (modStorage.WriteText(ModStorageSettingsFileName, migratedJson))
            {
                string? readBack = modStorage.ReadText(ModStorageSettingsFileName);
                if (!string.Equals(readBack, migratedJson, StringComparison.Ordinal))
                {
                    LogWarnSafe("[RunHistoryPlus] ModStorage settings.json readback verification failed; legacy settings remain intact.");
                }
            }
            else
            {
                LogWarnSafe("[RunHistoryPlus] Could not migrate legacy settings to ModStorage; legacy settings remain intact.");
            }
        }
    }

    private IRunHistorySettingsBackend? ResolveModStorageBackend()
    {
        try
        {
            return _modStorageResolver?.Invoke();
        }
        catch
        {
            return null;
        }
    }

    private static bool TryParseChunkSize(string? json, out int chunkSize)
    {
        chunkSize = RunHistorySettings.DefaultChunkSize;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            RunHistorySettings? parsed = JsonSerializer.Deserialize<RunHistorySettings>(json, SerializerOptions);
            if (parsed == null)
            {
                return false;
            }

            chunkSize = RunHistorySettings.NormalizeChunkSize(parsed.ChunkSize);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string SerializeChunkSize(int normalizedChunkSize) =>
        JsonSerializer.Serialize(new RunHistorySettings(normalizedChunkSize), SerializerOptions);

    // Isolated and NoInlining so unit tests running without sts2.dll/GodotSharp.dll never JIT-load them.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IRunHistorySettingsBackend CreateDefaultModStorageBackend() => new ModStorageSettingsBackend();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string? ResolveDefaultGodotPath()
    {
        try
        {
            return ProjectSettings.GlobalizePath(LegacySettingsGodotPath);
        }
        catch
        {
            return null;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void LogWarnSafe(string message)
    {
        try
        {
            LogWarnCore(message);
        }
        catch
        {
            // Ignore when sts2.dll logging is unavailable in offline unit tests
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void LogWarnCore(string message) => Log.Warn(message);
}
