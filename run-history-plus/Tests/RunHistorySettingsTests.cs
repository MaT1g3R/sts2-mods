using System.Security.Cryptography;
using RunHistoryPlus.Core;
using Xunit;

namespace RunHistoryPlus.Tests;

public class RunHistorySettingsTests
{
    private sealed class FakeSettingsBackend : IRunHistorySettingsBackend
    {
        private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);

        public int WriteCalls { get; private set; }
        public bool FailWrites { get; set; }
        public bool CorruptReadback { get; set; }

        public string? ReadText(string name)
        {
            if (!_files.TryGetValue(name, out string? value))
            {
                return null;
            }

            return CorruptReadback ? value + " " : value;
        }

        public bool WriteText(string name, string text)
        {
            WriteCalls++;
            if (FailWrites)
            {
                return false;
            }

            _files[name] = text;
            return true;
        }
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(8, 8)]
    [InlineData(16, 16)]
    [InlineData(32, 32)]
    [InlineData(64, 64)]
    [InlineData(-5, 16)]
    [InlineData(1, 8)]
    [InlineData(10, 8)]
    [InlineData(20, 16)]
    [InlineData(40, 32)]
    [InlineData(100, 64)]
    public void NormalizeChunkSize_SnapsToNearestPresetOrDefault(int input, int expected)
    {
        Assert.Equal(expected, RunHistorySettings.NormalizeChunkSize(input));
    }

    [Fact]
    public void GetPresetLabel_FormatsZeroAsOff()
    {
        Assert.Equal("Off", RunHistorySettings.GetPresetLabel(0));
        Assert.Equal("16", RunHistorySettings.GetPresetLabel(16));
    }

    [Fact]
    public void SettingsStore_PersistsRoundTripAndHandlesCorruptFile()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"rhp_settings_test_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            var store = new RunHistorySettingsStore(filePath);
            Assert.Equal(RunHistorySettings.DefaultChunkSize, store.ChunkSize);

            int? eventValue = null;
            store.ChunkSizeChanged += v => eventValue = v;

            store.SetChunkSize(32);
            Assert.Equal(32, store.ChunkSize);
            Assert.Equal(32, eventValue);

            // Re-setting same value should not re-fire change event
            eventValue = null;
            store.SetChunkSize(32);
            Assert.Null(eventValue);

            // New store instance reads persisted value from disk
            var reloaded = new RunHistorySettingsStore(filePath);
            Assert.Equal(32, reloaded.ChunkSize);

            // Corrupt JSON falls back cleanly to default
            File.WriteAllText(filePath, "{ not valid json");
            Assert.Equal(RunHistorySettings.DefaultChunkSize, RunHistorySettingsStore.LoadFromFile(filePath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(64)]
    public void Migration_CopiesEveryPresetNonDestructivelyAndIsIdempotent(int preset)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"rhp_migrate_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string legacyPath = Path.Combine(tempDir, "run_history_plus_settings.json");

        try
        {
            RunHistorySettingsStore.SaveToFile(legacyPath, preset);
            byte[] legacyBytesBefore = File.ReadAllBytes(legacyPath);
            byte[] legacyHashBefore = SHA256.HashData(legacyBytesBefore);

            var backend = new FakeSettingsBackend();
            var store1 = new RunHistorySettingsStore(backend, () => legacyPath);
            Assert.Equal(preset, store1.ChunkSize);
            Assert.Equal(1, backend.WriteCalls);
            Assert.NotNull(backend.ReadText(RunHistorySettingsStore.ModStorageSettingsFileName));

            // Legacy file must remain completely untouched
            Assert.True(File.Exists(legacyPath));
            Assert.Equal(legacyHashBefore, SHA256.HashData(File.ReadAllBytes(legacyPath)));

            // Second load reads from ModStorage with zero extra writes
            var store2 = new RunHistorySettingsStore(backend, () => legacyPath);
            Assert.Equal(preset, store2.ChunkSize);
            Assert.Equal(1, backend.WriteCalls);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void Migration_DoesNotOverwriteExistingModStorageSettings()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"rhp_migrate_existing_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string legacyPath = Path.Combine(tempDir, "run_history_plus_settings.json");

        try
        {
            RunHistorySettingsStore.SaveToFile(legacyPath, 8);
            var backend = new FakeSettingsBackend();
            backend.WriteText(RunHistorySettingsStore.ModStorageSettingsFileName, "{\"chunk_size\": 64}");
            int initialWrites = backend.WriteCalls;

            var store = new RunHistorySettingsStore(backend, () => legacyPath);
            Assert.Equal(64, store.ChunkSize);
            Assert.Equal(initialWrites, backend.WriteCalls);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void Migration_HandlesCorruptLegacyAndWriteFaultsWithoutDataLoss()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"rhp_migrate_fault_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string legacyPath = Path.Combine(tempDir, "run_history_plus_settings.json");

        try
        {
            // 1. Corrupt legacy JSON falls back to default and leaves legacy file untouched
            const string corruptContent = "{ broken";
            File.WriteAllText(legacyPath, corruptContent);
            var backend = new FakeSettingsBackend();
            var corruptStore = new RunHistorySettingsStore(backend, () => legacyPath);
            Assert.Equal(RunHistorySettings.DefaultChunkSize, corruptStore.ChunkSize);
            Assert.Equal(0, backend.WriteCalls);
            Assert.Equal(corruptContent, File.ReadAllText(legacyPath));

            // 2. Valid legacy with failing write keeps value in memory and retries on next launch
            RunHistorySettingsStore.SaveToFile(legacyPath, 32);
            backend.FailWrites = true;
            var failingWriteStore = new RunHistorySettingsStore(backend, () => legacyPath);
            Assert.Equal(32, failingWriteStore.ChunkSize);
            Assert.Null(backend.ReadText(RunHistorySettingsStore.ModStorageSettingsFileName));

            // 3. Corrupted readback still preserves legacy value in memory and legacy file
            backend.FailWrites = false;
            backend.CorruptReadback = true;
            var corruptReadbackStore = new RunHistorySettingsStore(backend, () => legacyPath);
            Assert.Equal(32, corruptReadbackStore.ChunkSize);
            Assert.True(File.Exists(legacyPath));

            // 4. Clearing fault yields clean ModStorage state
            backend.CorruptReadback = false;
            var recoveredStore = new RunHistorySettingsStore(backend, () => legacyPath);
            Assert.Equal(32, recoveredStore.ChunkSize);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
