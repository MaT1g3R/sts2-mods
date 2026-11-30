using RunHistoryPlus.Core;
using Xunit;

namespace RunHistoryPlus.Tests;

public class RunHistorySettingsTests
{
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
}
