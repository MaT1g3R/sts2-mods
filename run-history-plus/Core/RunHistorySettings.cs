using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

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

public sealed class RunHistorySettingsStore
{
    private const string SettingsGodotPath = "user://run_history_plus_settings.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private static readonly Lazy<RunHistorySettingsStore> LazyInstance = new(() => new RunHistorySettingsStore());

    private readonly object _gate = new();
    private readonly string? _explicitFilePath;
    private bool _loaded;
    private int _chunkSize = RunHistorySettings.DefaultChunkSize;

    public static RunHistorySettingsStore Instance => LazyInstance.Value;

    public event Action<int>? ChunkSizeChanged;

    public RunHistorySettingsStore()
    {
    }

    public RunHistorySettingsStore(string filePath)
    {
        _explicitFilePath = filePath;
        EnsureLoaded();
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
        string? path;

        lock (_gate)
        {
            EnsureLoadedLocked();
            changed = _chunkSize != normalized;
            _chunkSize = normalized;
            path = ResolveSettingsFilePath();
        }

        if (!string.IsNullOrEmpty(path))
        {
            SaveToFile(path, normalized);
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
            RunHistorySettings? parsed = JsonSerializer.Deserialize<RunHistorySettings>(json, SerializerOptions);
            return parsed != null
                ? RunHistorySettings.NormalizeChunkSize(parsed.ChunkSize)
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
            string json = JsonSerializer.Serialize(new RunHistorySettings(normalized), SerializerOptions);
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
        string? path = ResolveSettingsFilePath();
        _chunkSize = !string.IsNullOrEmpty(path)
            ? LoadFromFile(path)
            : RunHistorySettings.DefaultChunkSize;
    }

    private string? ResolveSettingsFilePath()
    {
        if (!string.IsNullOrEmpty(_explicitFilePath))
        {
            return _explicitFilePath;
        }

        return ResolveDefaultGodotPath();
    }

    // Isolated and NoInlining so unit tests running without GodotSharp never JIT-load ProjectSettings.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string? ResolveDefaultGodotPath()
    {
        try
        {
            return ProjectSettings.GlobalizePath(SettingsGodotPath);
        }
        catch
        {
            return null;
        }
    }
}
