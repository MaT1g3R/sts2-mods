using System.Globalization;
using RunHistoryPlus.Core;
using Xunit;

namespace RunHistoryPlus.Tests;

public class RunHistoryFileIndexTests
{
    [Fact]
    public void ParseEntry_ParsesNumericTimestampAndFallsBackForNonNumeric()
    {
        RunFileEntry numeric = RunHistoryFileIndex.ParseEntry("1700000123.run");
        Assert.True(numeric.HasParsedTimestamp);
        Assert.Equal(1700000123L, numeric.Timestamp);
        Assert.Equal("1700000123.run", numeric.FileName);

        RunFileEntry nonNumeric = RunHistoryFileIndex.ParseEntry("custom_import.run", fallbackTimestamp: 1700000999L);
        Assert.False(nonNumeric.HasParsedTimestamp);
        Assert.Equal(1700000999L, nonNumeric.Timestamp);
        Assert.Equal("custom_import", RunHistoryFileIndex.FormatTimestampLabel(nonNumeric));
    }

    [Fact]
    public void SortByDate_OrdersDescendingAndAscendingWithOrdinalTieBreak()
    {
        var entries = new[]
        {
            RunHistoryFileIndex.ParseEntry("100.run"),
            RunHistoryFileIndex.ParseEntry("300.run"),
            RunHistoryFileIndex.ParseEntry("200.run"),
            RunHistoryFileIndex.ParseEntry("a.run", fallbackTimestamp: 200),
            RunHistoryFileIndex.ParseEntry("b.run", fallbackTimestamp: 200)
        };

        List<RunFileEntry> desc = RunHistoryFileIndex.SortByDate(entries, SortDirection.Descending);
        Assert.Equal(new[] { "300.run", "b.run", "a.run", "200.run", "100.run" }, desc.Select(e => e.FileName));

        List<RunFileEntry> asc = RunHistoryFileIndex.SortByDate(entries, SortDirection.Ascending);
        Assert.Equal(new[] { "100.run", "200.run", "a.run", "b.run", "300.run" }, asc.Select(e => e.FileName));
    }

    [Fact]
    public void FormatTimestampLabel_FormatsUnixSecondsInLocal24HourFormat()
    {
        RunFileEntry entry = RunHistoryFileIndex.ParseEntry("1700000000.run");
        string expected = DateTimeOffset.FromUnixTimeSeconds(1700000000).ToLocalTime().DateTime
            .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        Assert.Equal(expected, RunHistoryFileIndex.FormatTimestampLabel(entry));
    }
}
