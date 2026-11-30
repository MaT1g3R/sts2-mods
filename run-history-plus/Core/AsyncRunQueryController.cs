using System.Collections.Concurrent;

namespace RunHistoryPlus.Core;

public sealed record QueryBatchUpdate(
    IReadOnlyList<RunFileEntry> NewMatches,
    int ScannedCount,
    int TotalCount,
    bool IsComplete,
    bool IsReset);

/// <summary>
/// Session-scoped asynchronous run query coordinator.
/// - Default Date sort operates strictly on filename timestamps (zero file reads).
/// - Date-sorted filters stream matches batch-by-batch in final sorted order.
/// - Non-Date sorts report scan progress and emit the final sorted list once complete.
/// - Visible-row metadata requests parse only currently visible/nearby uncached rows.
/// - All state lives strictly for the current screen open and is wiped on <see cref="Clear"/>.
/// </summary>
public sealed class AsyncRunQueryController : IDisposable
{
    private const int FilterBatchSize = 48;
    private const int SortBatchSize = 64;

    private readonly Func<string, CancellationToken, RunSummary> _summaryLoader;
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, RunSummary> _sessionSummaries = new(StringComparer.Ordinal);
    private List<RunFileEntry> _allFilesDesc = new();

    private CancellationTokenSource? _queryCts;
    private CancellationTokenSource? _visibleMetaCts;
    private long _queryGeneration;
    private long _visibleMetaGeneration;
    private bool _disposed;

    public AsyncRunQueryController(Func<string, CancellationToken, RunSummary> summaryLoader)
    {
        _summaryLoader = summaryLoader ?? throw new ArgumentNullException(nameof(summaryLoader));
    }

    public int TotalFileCount
    {
        get
        {
            lock (_gate)
            {
                return _allFilesDesc.Count;
            }
        }
    }

    public int CachedSummaryCount => _sessionSummaries.Count;

    public void SetAllFiles(IReadOnlyList<RunFileEntry> allFilesDateDesc)
    {
        lock (_gate)
        {
            _allFilesDesc = new List<RunFileEntry>(allFilesDateDesc);
        }
    }

    public bool TryGetSummary(string fileName, out RunSummary? summary)
    {
        return _sessionSummaries.TryGetValue(fileName, out summary);
    }

    public void RecordSummary(RunSummary summary)
    {
        if (!string.IsNullOrEmpty(summary.FileName))
        {
            _sessionSummaries[summary.FileName] = summary;
        }
    }

    public List<RunSummary> GetLoadedSummariesSnapshot()
    {
        return _sessionSummaries.Values.ToList();
    }

    public async Task RunQueryAsync(
        RunFilterState state,
        Action<QueryBatchUpdate> onBatch,
        Action<int, int> onSortProgress,
        Action<IReadOnlyList<RunFileEntry>> onSortCompleted)
    {
        RunFilterState snapshot = state.Clone();
        List<RunFileEntry> filesSnapshot;
        CancellationTokenSource cts;
        CancellationToken ct;
        long gen;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            CancelQueryLocked();
            cts = new CancellationTokenSource();
            _queryCts = cts;
            ct = cts.Token;
            gen = ++_queryGeneration;
            filesSnapshot = new List<RunFileEntry>(_allFilesDesc);
        }

        try
        {
            // Mode 1: Date sort with no active filters -> zero file reads, instant filename ordering.
            if (!snapshot.HasActiveFilters && snapshot.SortBy == SortField.Date)
            {
                List<RunFileEntry> ordered = snapshot.SortDirection == SortDirection.Descending
                    ? filesSnapshot
                    : ReverseCopy(filesSnapshot);

                if (!ct.IsCancellationRequested && IsCurrentQueryGeneration(gen))
                {
                    onBatch(new QueryBatchUpdate(ordered, ordered.Count, ordered.Count, IsComplete: true, IsReset: true));
                }
                return;
            }

            if (filesSnapshot.Count == 0)
            {
                if (!ct.IsCancellationRequested && IsCurrentQueryGeneration(gen))
                {
                    if (snapshot.SortBy == SortField.Date)
                    {
                        onBatch(new QueryBatchUpdate(Array.Empty<RunFileEntry>(), 0, 0, IsComplete: true, IsReset: true));
                    }
                    else
                    {
                        onSortCompleted(Array.Empty<RunFileEntry>());
                    }
                }
                return;
            }

            if (snapshot.SortBy == SortField.Date)
            {
                await RunStreamingDateFilterAsync(filesSnapshot, snapshot, gen, ct, onBatch).ConfigureAwait(false);
            }
            else
            {
                await RunNonDateSortAsync(filesSnapshot, snapshot, gen, ct, onSortProgress, onSortCompleted).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled by a newer filter/sort or screen close
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_queryCts, cts))
                {
                    _queryCts = null;
                }
            }
            cts.Dispose();
        }
    }

    private async Task RunStreamingDateFilterAsync(
        List<RunFileEntry> filesDesc,
        RunFilterState snapshot,
        long gen,
        CancellationToken ct,
        Action<QueryBatchUpdate> onBatch)
    {
        List<RunFileEntry> orderedFiles = snapshot.SortDirection == SortDirection.Descending
            ? filesDesc
            : ReverseCopy(filesDesc);

        int total = orderedFiles.Count;
        int maxParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8);
        var parallelOpts = new ParallelOptions
        {
            MaxDegreeOfParallelism = maxParallelism,
            CancellationToken = ct
        };

        await Task.Run(() =>
        {
            int scanned = 0;
            bool isFirstBatch = true;

            for (int offset = 0; offset < total; offset += FilterBatchSize)
            {
                ct.ThrowIfCancellationRequested();

                int count = Math.Min(FilterBatchSize, total - offset);
                var missing = new List<string>();
                for (int i = 0; i < count; i++)
                {
                    string fileName = orderedFiles[offset + i].FileName;
                    if (!_sessionSummaries.ContainsKey(fileName))
                    {
                        missing.Add(fileName);
                    }
                }

                if (missing.Count > 0)
                {
                    Parallel.ForEach(missing, parallelOpts, fileName =>
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!_sessionSummaries.ContainsKey(fileName))
                        {
                            RunSummary summary = _summaryLoader(fileName, ct);
                            _sessionSummaries.TryAdd(fileName, summary);
                        }
                    });
                }

                ct.ThrowIfCancellationRequested();

                var batchMatches = new List<RunFileEntry>();
                for (int i = 0; i < count; i++)
                {
                    RunFileEntry entry = orderedFiles[offset + i];
                    if (_sessionSummaries.TryGetValue(entry.FileName, out RunSummary? summary) &&
                        RunFilterEngine.Matches(summary, snapshot))
                    {
                        batchMatches.Add(entry);
                    }
                }

                scanned += count;
                bool isComplete = scanned >= total;

                if (!ct.IsCancellationRequested && IsCurrentQueryGeneration(gen))
                {
                    onBatch(new QueryBatchUpdate(batchMatches, scanned, total, isComplete, isFirstBatch));
                    isFirstBatch = false;
                }
            }
        }, ct).ConfigureAwait(false);
    }

    private async Task RunNonDateSortAsync(
        List<RunFileEntry> filesDesc,
        RunFilterState snapshot,
        long gen,
        CancellationToken ct,
        Action<int, int> onSortProgress,
        Action<IReadOnlyList<RunFileEntry>> onSortCompleted)
    {
        int total = filesDesc.Count;
        int maxParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8);
        var parallelOpts = new ParallelOptions
        {
            MaxDegreeOfParallelism = maxParallelism,
            CancellationToken = ct
        };

        var entryByName = new Dictionary<string, RunFileEntry>(total, StringComparer.Ordinal);
        for (int i = 0; i < total; i++)
        {
            entryByName[filesDesc[i].FileName] = filesDesc[i];
        }

        List<RunFileEntry> sortedEntries = await Task.Run(() =>
        {
            int scanned = 0;
            for (int offset = 0; offset < total; offset += SortBatchSize)
            {
                ct.ThrowIfCancellationRequested();

                int count = Math.Min(SortBatchSize, total - offset);
                var missing = new List<string>();
                for (int i = 0; i < count; i++)
                {
                    string fileName = filesDesc[offset + i].FileName;
                    if (!_sessionSummaries.ContainsKey(fileName))
                    {
                        missing.Add(fileName);
                    }
                }

                if (missing.Count > 0)
                {
                    Parallel.ForEach(missing, parallelOpts, fileName =>
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!_sessionSummaries.ContainsKey(fileName))
                        {
                            RunSummary summary = _summaryLoader(fileName, ct);
                            _sessionSummaries.TryAdd(fileName, summary);
                        }
                    });
                }

                scanned += count;
                if (!ct.IsCancellationRequested && IsCurrentQueryGeneration(gen))
                {
                    onSortProgress(scanned, total);
                }
            }

            ct.ThrowIfCancellationRequested();

            var allSummaries = new List<RunSummary>(total);
            for (int i = 0; i < total; i++)
            {
                string fileName = filesDesc[i].FileName;
                if (_sessionSummaries.TryGetValue(fileName, out RunSummary? summary))
                {
                    allSummaries.Add(summary);
                }
            }

            List<RunSummary> filteredSorted = RunFilterEngine.Apply(allSummaries, snapshot);
            var entries = new List<RunFileEntry>(filteredSorted.Count);
            for (int i = 0; i < filteredSorted.Count; i++)
            {
                RunSummary summary = filteredSorted[i];
                if (entryByName.TryGetValue(summary.FileName, out RunFileEntry existing))
                {
                    entries.Add(existing);
                }
                else
                {
                    entries.Add(RunHistoryFileIndex.ParseEntry(summary.FileName, summary.StartTime));
                }
            }

            return entries;
        }, ct).ConfigureAwait(false);

        if (!ct.IsCancellationRequested && IsCurrentQueryGeneration(gen))
        {
            onSortCompleted(sortedEntries);
        }
    }

    public async Task RequestVisibleSummariesAsync(IReadOnlyList<string> fileNames, Action onUpdated)
    {
        var missing = new List<string>();
        for (int i = 0; i < fileNames.Count; i++)
        {
            string name = fileNames[i];
            if (!string.IsNullOrEmpty(name) && !_sessionSummaries.ContainsKey(name))
            {
                missing.Add(name);
            }
        }

        if (missing.Count == 0)
        {
            return;
        }

        CancellationTokenSource cts;
        CancellationToken ct;
        long gen;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            CancelVisibleMetaLocked();
            cts = new CancellationTokenSource();
            _visibleMetaCts = cts;
            ct = cts.Token;
            gen = ++_visibleMetaGeneration;
        }

        try
        {
            int maxParallelism = Math.Clamp(Environment.ProcessorCount, 2, 6);
            var parallelOpts = new ParallelOptions
            {
                MaxDegreeOfParallelism = maxParallelism,
                CancellationToken = ct
            };

            await Task.Run(() =>
            {
                Parallel.ForEach(missing, parallelOpts, fileName =>
                {
                    ct.ThrowIfCancellationRequested();
                    if (!_sessionSummaries.ContainsKey(fileName))
                    {
                        RunSummary summary = _summaryLoader(fileName, ct);
                        _sessionSummaries.TryAdd(fileName, summary);
                    }
                });
            }, ct).ConfigureAwait(false);

            if (!ct.IsCancellationRequested && IsCurrentVisibleMetaGeneration(gen))
            {
                onUpdated();
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled by newer scroll position or screen close
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_visibleMetaCts, cts))
                {
                    _visibleMetaCts = null;
                }
            }
            cts.Dispose();
        }
    }

    private bool IsCurrentQueryGeneration(long gen)
    {
        lock (_gate)
        {
            return !_disposed && gen == _queryGeneration;
        }
    }

    private bool IsCurrentVisibleMetaGeneration(long gen)
    {
        lock (_gate)
        {
            return !_disposed && gen == _visibleMetaGeneration;
        }
    }

    private static List<RunFileEntry> ReverseCopy(List<RunFileEntry> source)
    {
        var reversed = new List<RunFileEntry>(source.Count);
        for (int i = source.Count - 1; i >= 0; i--)
        {
            reversed.Add(source[i]);
        }
        return reversed;
    }

    private void CancelQueryLocked()
    {
        if (_queryCts != null)
        {
            try
            {
                _queryCts.Cancel();
            }
            catch
            {
                // Ignore
            }
            // Detached without disposing here; RunQueryAsync disposes its own CTS in finally.
            _queryCts = null;
        }
    }

    private void CancelVisibleMetaLocked()
    {
        if (_visibleMetaCts != null)
        {
            try
            {
                _visibleMetaCts.Cancel();
            }
            catch
            {
                // Ignore
            }
            // Detached without disposing here; RequestVisibleSummariesAsync disposes its own CTS in finally.
            _visibleMetaCts = null;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _queryGeneration++;
            _visibleMetaGeneration++;
            CancelQueryLocked();
            CancelVisibleMetaLocked();
            _allFilesDesc.Clear();
        }

        _sessionSummaries.Clear();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _queryGeneration++;
            _visibleMetaGeneration++;
            CancelQueryLocked();
            CancelVisibleMetaLocked();
            _allFilesDesc.Clear();
        }

        _sessionSummaries.Clear();
    }
}
