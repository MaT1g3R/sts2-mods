using RunHistoryPlus.Core;
using Xunit;

namespace RunHistoryPlus.Tests;

public class AsyncRunQueryControllerTests
{
    private static RunSummary MakeSummary(
        string fileName,
        long startTime,
        bool win = false,
        int badgeCount = 1,
        float runTime = 100f)
    {
        return new RunSummary(
            fileName,
            startTime,
            runTime,
            0,
            10,
            badgeCount,
            3,
            12,
            win,
            false,
            RunGameType.Standard,
            "IRONCLAD",
            "The Ironclad",
            new[] { "IRONCLAD" },
            Array.Empty<string>(),
            1,
            "SEED",
            true);
    }

    [Fact]
    public async Task DefaultDateSort_ReadsZeroFilesAndReversesInstantly()
    {
        int readCalls = 0;
        using var controller = new AsyncRunQueryController((file, _) =>
        {
            Interlocked.Increment(ref readCalls);
            return MakeSummary(file, 0);
        });

        var filesDesc = new[]
        {
            RunHistoryFileIndex.ParseEntry("300.run"),
            RunHistoryFileIndex.ParseEntry("200.run"),
            RunHistoryFileIndex.ParseEntry("100.run")
        };
        controller.SetAllFiles(filesDesc);

        var state = new RunFilterState { SortBy = SortField.Date, SortDirection = SortDirection.Descending };
        QueryBatchUpdate? batch = null;

        await controller.RunQueryAsync(state, b => batch = b, (_, _) => { }, _ => { });
        Assert.NotNull(batch);
        Assert.True(batch!.IsComplete);
        Assert.Equal(new[] { "300.run", "200.run", "100.run" }, batch.NewMatches.Select(e => e.FileName));

        state.SortDirection = SortDirection.Ascending;
        await controller.RunQueryAsync(state, b => batch = b, (_, _) => { }, _ => { });
        Assert.Equal(new[] { "100.run", "200.run", "300.run" }, batch!.NewMatches.Select(e => e.FileName));
        Assert.Equal(0, readCalls);
    }

    [Fact]
    public async Task DateSortedFilter_StreamsOrderedBatchesAndSupportsVisibleMetadata()
    {
        var summaries = new Dictionary<string, RunSummary>();
        var filesDesc = new List<RunFileEntry>();
        for (int i = 120; i >= 1; i--)
        {
            string name = $"{1000 + i}.run";
            filesDesc.Add(RunHistoryFileIndex.ParseEntry(name));
            summaries[name] = MakeSummary(name, 1000 + i, win: i % 2 == 0, badgeCount: i);
        }

        int loadCalls = 0;
        using var controller = new AsyncRunQueryController((file, _) =>
        {
            Interlocked.Increment(ref loadCalls);
            return summaries[file];
        });
        controller.SetAllFiles(filesDesc);

        // Request only 3 visible rows first -> should parse only those 3
        bool updated = false;
        await controller.RequestVisibleSummariesAsync(
            new[] { "1120.run", "1119.run", "1118.run" },
            () => updated = true);
        Assert.True(updated);
        Assert.Equal(3, loadCalls);
        Assert.Equal(3, controller.CachedSummaryCount);

        // Now stream Wins filter under Date Desc -> arrives in multiple batches, in strict descending order
        var batches = new List<QueryBatchUpdate>();
        var streamedNames = new List<string>();
        var state = new RunFilterState
        {
            Outcome = OutcomeFilter.Wins,
            SortBy = SortField.Date,
            SortDirection = SortDirection.Descending
        };

        await controller.RunQueryAsync(
            state,
            b =>
            {
                batches.Add(b);
                streamedNames.AddRange(b.NewMatches.Select(e => e.FileName));
            },
            (_, _) => { },
            _ => { });

        Assert.True(batches.Count >= 2);
        Assert.True(batches[^1].IsComplete);
        Assert.Equal(60, streamedNames.Count);
        Assert.Equal("1120.run", streamedNames[0]);
        Assert.Equal("1002.run", streamedNames[^1]);
    }

    [Fact]
    public async Task NonDateSort_ReportsProgressAndReturnsFinalSortedOrder_AndClearWipesState()
    {
        var filesDesc = new List<RunFileEntry>
        {
            RunHistoryFileIndex.ParseEntry("300.run"),
            RunHistoryFileIndex.ParseEntry("200.run"),
            RunHistoryFileIndex.ParseEntry("100.run")
        };

        var badgeMap = new Dictionary<string, int>
        {
            ["300.run"] = 2,
            ["200.run"] = 10,
            ["100.run"] = 5
        };

        using var controller = new AsyncRunQueryController((file, _) =>
            MakeSummary(file, long.Parse(file[..3]), badgeCount: badgeMap[file]));
        controller.SetAllFiles(filesDesc);

        var progressReports = new List<(int Scanned, int Total)>();
        IReadOnlyList<RunFileEntry>? sorted = null;

        var state = new RunFilterState
        {
            SortBy = SortField.BadgeCount,
            SortDirection = SortDirection.Descending
        };

        await controller.RunQueryAsync(
            state,
            _ => { },
            (scanned, total) => progressReports.Add((scanned, total)),
            result => sorted = result);

        Assert.NotEmpty(progressReports);
        Assert.Equal((3, 3), progressReports[^1]);
        Assert.NotNull(sorted);
        Assert.Equal(new[] { "200.run", "100.run", "300.run" }, sorted!.Select(e => e.FileName));
        Assert.Equal(3, controller.CachedSummaryCount);

        controller.Clear();
        Assert.Equal(0, controller.CachedSummaryCount);
        Assert.Equal(0, controller.TotalFileCount);
    }

    [Fact]
    public async Task DateSortedFilter_EmitsIntermediateProgressDuringSparseMatches()
    {
        var filesDesc = new List<RunFileEntry>();
        for (int i = 150; i >= 1; i--)
        {
            filesDesc.Add(RunHistoryFileIndex.ParseEntry($"{1000 + i}.run"));
        }

        using var controller = new AsyncRunQueryController((file, _) =>
            MakeSummary(file, 1000, win: file == "1001.run"));
        controller.SetAllFiles(filesDesc);

        var batches = new List<QueryBatchUpdate>();
        var state = new RunFilterState
        {
            Outcome = OutcomeFilter.Wins,
            SortBy = SortField.Date,
            SortDirection = SortDirection.Descending
        };

        await controller.RunQueryAsync(state, b => batches.Add(b), (_, _) => { }, _ => { });

        // 150 files / 48 batch size = 4 batches; intermediate empty batches must still report progress.
        Assert.True(batches.Count >= 4);
        Assert.True(batches[^1].IsComplete);
        Assert.Single(batches.SelectMany(b => b.NewMatches));
    }

    [Fact]
    public async Task RapidQueryCancellation_DoesNotThrowObjectDisposed()
    {
        var filesDesc = Enumerable.Range(1, 100)
            .Reverse()
            .Select(i => RunHistoryFileIndex.ParseEntry($"{1000 + i}.run"))
            .ToList();

        using var controller = new AsyncRunQueryController((file, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            return MakeSummary(file, 1000, win: true);
        });
        controller.SetAllFiles(filesDesc);

        var tasks = new List<Task>();
        for (int i = 0; i < 20; i++)
        {
            var state = new RunFilterState
            {
                Outcome = i % 2 == 0 ? OutcomeFilter.Wins : OutcomeFilter.Losses,
                SortBy = i % 3 == 0 ? SortField.BadgeCount : SortField.Date
            };
            tasks.Add(controller.RunQueryAsync(state, _ => { }, (_, _) => { }, _ => { }));
        }

        await Task.WhenAll(tasks);
    }
}
