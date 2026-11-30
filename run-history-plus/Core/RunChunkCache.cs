namespace RunHistoryPlus.Core;

/// <summary>
/// Bounded sliding-window chunk cache for deserialized run histories.
/// Retains at most <see cref="MaxCachedChunks"/> chunks (previous, current, next) around the
/// active index and evicts distant chunks automatically to bound memory usage.
/// </summary>
public sealed class RunChunkCache<T> : IDisposable
{
    private readonly Func<string, CancellationToken, Task<T>> _loader;
    private readonly Func<T, bool>? _shouldCache;
    private readonly object _lock = new();
    private readonly List<string> _fileNames = new();
    private readonly Dictionary<string, int> _indexByFileName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, T> _loaded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, InFlightEntry> _inFlight = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _concurrencyGate;

    private int _chunkSize;
    private int _maxCachedChunks;
    private int _currentFocusIndex = -1;
    private int _activePrefetchMinChunk = -1;
    private int _activePrefetchMaxChunk = -1;
    private bool _prefetchRunning;
    private long _prefetchGeneration;
    private long _listGeneration;
    private CancellationTokenSource? _prefetchCts;
    private CancellationTokenSource _listCts = new();
    private bool _disposed;

    private sealed class InFlightEntry
    {
        public required TaskCompletionSource<T> Completion { get; init; }
        public required bool IsPrefetch { get; init; }
        public Task<T> Task => Completion.Task;
    }

    public RunChunkCache(
        Func<string, CancellationToken, Task<T>> loader,
        int chunkSize = RunHistorySettings.DefaultChunkSize,
        int maxCachedChunks = RunHistorySettings.MaxCachedChunks,
        int maxConcurrency = 4,
        Func<T, bool>? shouldCache = null)
    {
        _loader = loader ?? throw new ArgumentNullException(nameof(loader));
        _shouldCache = shouldCache;
        _chunkSize = Math.Max(0, chunkSize);
        _maxCachedChunks = Math.Max(1, maxCachedChunks);
        _concurrencyGate = new SemaphoreSlim(Math.Max(1, maxConcurrency), Math.Max(1, maxConcurrency));
    }

    public int ChunkSize
    {
        get
        {
            lock (_lock)
            {
                return _chunkSize;
            }
        }
    }

    public int CachedCount
    {
        get
        {
            lock (_lock)
            {
                return _loaded.Count;
            }
        }
    }

    public int FileCount
    {
        get
        {
            lock (_lock)
            {
                return _fileNames.Count;
            }
        }
    }

    public bool TryGet(string fileName, out T? value)
    {
        lock (_lock)
        {
            return _loaded.TryGetValue(fileName, out value);
        }
    }

    public bool TryGetAt(int index, out T? value)
    {
        lock (_lock)
        {
            if (index < 0 || index >= _fileNames.Count)
            {
                value = default;
                return false;
            }

            return _loaded.TryGetValue(_fileNames[index], out value);
        }
    }

    public IReadOnlyCollection<string> GetCachedFileNamesSnapshot()
    {
        lock (_lock)
        {
            return _loaded.Keys.ToList();
        }
    }

    public void SetFileList(IReadOnlyList<string> fileNames, bool preserveMatchingCache = false)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            CancelPrefetchLocked();
            _currentFocusIndex = -1;

            if (!preserveMatchingCache)
            {
                RotateListCancellationLocked();
                _listGeneration++;
                _loaded.Clear();
                _inFlight.Clear();
            }

            _fileNames.Clear();
            _indexByFileName.Clear();
            for (int i = 0; i < fileNames.Count; i++)
            {
                string name = fileNames[i];
                if (!string.IsNullOrEmpty(name) && _indexByFileName.TryAdd(name, _fileNames.Count))
                {
                    _fileNames.Add(name);
                }
            }

            if (preserveMatchingCache && _loaded.Count > 0)
            {
                var toRemove = new List<string>();
                foreach (string key in _loaded.Keys)
                {
                    if (!_indexByFileName.ContainsKey(key))
                    {
                        toRemove.Add(key);
                    }
                }
                for (int i = 0; i < toRemove.Count; i++)
                {
                    _loaded.Remove(toRemove[i]);
                }
            }
        }
    }

    public void AppendFiles(IReadOnlyList<string> newFileNames)
    {
        int focusToPrefetch = -1;
        lock (_lock)
        {
            if (_disposed || newFileNames.Count == 0)
            {
                return;
            }

            bool addedInWindow = false;
            for (int i = 0; i < newFileNames.Count; i++)
            {
                string name = newFileNames[i];
                if (!string.IsNullOrEmpty(name) && _indexByFileName.TryAdd(name, _fileNames.Count))
                {
                    int newIndex = _fileNames.Count;
                    _fileNames.Add(name);
                    if (_chunkSize > 0 && _currentFocusIndex >= 0)
                    {
                        var (newMinKeep, newMaxKeep) = GetRetainedChunkRangeLocked(_currentFocusIndex);
                        int newChunk = newIndex / _chunkSize;
                        if (newChunk >= newMinKeep && newChunk <= newMaxKeep)
                        {
                            addedInWindow = true;
                        }
                    }
                }
            }

            if (addedInWindow && _chunkSize > 0 && _currentFocusIndex >= 0)
            {
                focusToPrefetch = _currentFocusIndex;
            }
        }

        if (focusToPrefetch >= 0)
        {
            PrefetchAround(focusToPrefetch, forceRestart: true);
        }
    }

    public void UpdateChunkSize(int newChunkSize, int currentFocusIndex)
    {
        int clamped = Math.Max(0, newChunkSize);
        bool shouldPrefetch = false;
        lock (_lock)
        {
            if (_disposed || _chunkSize == clamped)
            {
                return;
            }

            _chunkSize = clamped;
            if (_chunkSize == 0)
            {
                CancelPrefetchLocked();
            }

            if (currentFocusIndex >= 0 && currentFocusIndex < _fileNames.Count)
            {
                _currentFocusIndex = currentFocusIndex;
                EvictOutsideWindowLocked(currentFocusIndex);
                shouldPrefetch = _chunkSize > 0;
            }
        }

        if (shouldPrefetch)
        {
            PrefetchAround(currentFocusIndex, forceRestart: true);
        }
    }

    public void StoreLoaded(string fileName, T value)
    {
        if (_shouldCache != null && !_shouldCache(value))
        {
            return;
        }

        lock (_lock)
        {
            if (_disposed || !_indexByFileName.TryGetValue(fileName, out int index))
            {
                return;
            }

            if (_currentFocusIndex < 0 || IsIndexInWindowLocked(index, _currentFocusIndex))
            {
                _loaded[fileName] = value;
            }
        }
    }

    public async Task<T> GetOrLoadUrgentAsync(int index, CancellationToken ct)
    {
        string fileName;
        long generation;
        Task<T>? existingTask = null;
        bool existingWasPrefetch = false;

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (index < 0 || index >= _fileNames.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            _currentFocusIndex = index;
            EvictOutsideWindowLocked(index);

            fileName = _fileNames[index];
            generation = _listGeneration;

            if (_loaded.TryGetValue(fileName, out T? cached))
            {
                return cached;
            }

            if (_inFlight.TryGetValue(fileName, out InFlightEntry? existing))
            {
                existingTask = existing.Task;
                existingWasPrefetch = existing.IsPrefetch;
            }
        }

        if (existingTask != null)
        {
            try
            {
                return await existingTask.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (existingWasPrefetch && !ct.IsCancellationRequested)
            {
                // Prefetch was cancelled by a focus shift; fall through to run an urgent load.
            }
        }

        InFlightEntry? newEntry = null;
        Task<T> urgentTask;
        CancellationToken listToken = CancellationToken.None;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_loaded.TryGetValue(fileName, out T? cached))
            {
                return cached;
            }

            if (_inFlight.TryGetValue(fileName, out InFlightEntry? existing) && !existing.IsPrefetch)
            {
                urgentTask = existing.Task;
            }
            else
            {
                newEntry = new InFlightEntry
                {
                    Completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously),
                    IsPrefetch = false
                };
                _inFlight[fileName] = newEntry;
                urgentTask = newEntry.Task;
                listToken = _listCts.Token;
            }
        }

        if (newEntry != null)
        {
            _ = RunEntryLoadAsync(fileName, generation, newEntry, listToken, releaseGateOnExit: false);
        }

        return await urgentTask.WaitAsync(ct).ConfigureAwait(false);
    }

    public void PrefetchAround(int focusIndex, bool forceRestart = false)
    {
        List<string> toLoad;
        long generation;
        long prefetchGen;
        CancellationTokenSource prefetchCts;
        CancellationToken token;

        lock (_lock)
        {
            if (_disposed || focusIndex < 0 || focusIndex >= _fileNames.Count)
            {
                return;
            }

            _currentFocusIndex = focusIndex;
            EvictOutsideWindowLocked(focusIndex);

            if (_chunkSize <= 0)
            {
                CancelPrefetchLocked();
                return;
            }

            var (minKeep, maxKeep) = GetRetainedChunkRangeLocked(focusIndex);
            if (!forceRestart &&
                _prefetchRunning &&
                _prefetchCts != null &&
                !_prefetchCts.IsCancellationRequested &&
                minKeep == _activePrefetchMinChunk &&
                maxKeep == _activePrefetchMaxChunk)
            {
                return;
            }

            CancelPrefetchLocked();

            toLoad = BuildPrefetchOrderLocked(focusIndex);
            if (toLoad.Count == 0)
            {
                return;
            }

            prefetchCts = new CancellationTokenSource();
            _prefetchCts = prefetchCts;
            token = prefetchCts.Token;
            generation = _listGeneration;
            prefetchGen = ++_prefetchGeneration;
            _activePrefetchMinChunk = minKeep;
            _activePrefetchMaxChunk = maxKeep;
            _prefetchRunning = true;
        }

        _ = Task.Run(async () =>
        {
            var runningLoads = new List<Task>(toLoad.Count);
            try
            {
                foreach (string fileName in toLoad)
                {
                    if (token.IsCancellationRequested)
                    {
                        break;
                    }

                    await _concurrencyGate.WaitAsync(token).ConfigureAwait(false);
                    if (token.IsCancellationRequested)
                    {
                        ReleaseGateSafely();
                        break;
                    }

                    InFlightEntry? entry = null;
                    lock (_lock)
                    {
                        if (_disposed || generation != _listGeneration ||
                            _loaded.ContainsKey(fileName) || _inFlight.ContainsKey(fileName))
                        {
                            ReleaseGateSafely();
                            continue;
                        }

                        entry = new InFlightEntry
                        {
                            Completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously),
                            IsPrefetch = true
                        };
                        _inFlight[fileName] = entry;
                    }

                    runningLoads.Add(RunEntryLoadAsync(fileName, generation, entry, token, releaseGateOnExit: true));
                }
            }
            catch
            {
                // Individual load exceptions/cancellations are handled in RunEntryLoadAsync or ignored for prefetch
            }
            finally
            {
                if (runningLoads.Count > 0)
                {
                    try
                    {
                        await Task.WhenAll(runningLoads).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Ignore
                    }
                }

                lock (_lock)
                {
                    if (prefetchGen == _prefetchGeneration)
                    {
                        _prefetchRunning = false;
                    }
                    if (ReferenceEquals(_prefetchCts, prefetchCts))
                    {
                        _prefetchCts = null;
                    }
                }

                prefetchCts.Dispose();
            }
        });
    }

    private async Task RunEntryLoadAsync(
        string fileName,
        long generation,
        InFlightEntry entry,
        CancellationToken ct,
        bool releaseGateOnExit)
    {
        try
        {
            T result = await _loader(fileName, ct).ConfigureAwait(false);

            bool canCache = _shouldCache == null || _shouldCache(result);
            if (canCache)
            {
                lock (_lock)
                {
                    if (!_disposed &&
                        generation == _listGeneration &&
                        (!entry.IsPrefetch || !ct.IsCancellationRequested) &&
                        _indexByFileName.TryGetValue(fileName, out int index) &&
                        (_currentFocusIndex < 0 || IsIndexInWindowLocked(index, _currentFocusIndex)) &&
                        (!entry.IsPrefetch || !_loaded.ContainsKey(fileName)))
                    {
                        _loaded[fileName] = result;
                    }
                }
            }

            entry.Completion.TrySetResult(result);
        }
        catch (OperationCanceledException oce)
        {
            entry.Completion.TrySetCanceled(oce.CancellationToken);
        }
        catch (Exception ex)
        {
            entry.Completion.TrySetException(ex);
            // Prevent unobserved task exception if all callers cancelled or no urgent caller joined
            _ = entry.Task.Exception;
        }
        finally
        {
            lock (_lock)
            {
                if (_inFlight.TryGetValue(fileName, out InFlightEntry? current) &&
                    ReferenceEquals(current, entry))
                {
                    _inFlight.Remove(fileName);
                }
            }

            if (releaseGateOnExit)
            {
                ReleaseGateSafely();
            }
        }
    }

    private void ReleaseGateSafely()
    {
        try
        {
            _concurrencyGate.Release();
        }
        catch (ObjectDisposedException)
        {
            // Ignore if disposed concurrently
        }
    }

    private List<string> BuildPrefetchOrderLocked(int focusIndex)
    {
        var result = new List<string>();
        if (_chunkSize <= 0)
        {
            return result;
        }

        int total = _fileNames.Count;
        int centerChunk = focusIndex / _chunkSize;
        var (minKeepChunk, maxKeepChunk) = GetRetainedChunkRangeLocked(focusIndex);

        int chunkStart = centerChunk * _chunkSize;
        int chunkEnd = Math.Min(total, chunkStart + _chunkSize);

        // 1. Focus index itself if not loaded, then neighbours radiating inside current chunk
        TryAddPrefetchCandidateLocked(focusIndex, result);
        int maxRadius = Math.Max(focusIndex - chunkStart, chunkEnd - 1 - focusIndex);
        for (int d = 1; d <= maxRadius; d++)
        {
            if (focusIndex + d < chunkEnd)
            {
                TryAddPrefetchCandidateLocked(focusIndex + d, result);
            }
            if (focusIndex - d >= chunkStart)
            {
                TryAddPrefetchCandidateLocked(focusIndex - d, result);
            }
        }

        // 2. Adjacent retained chunks radiating outward (prefer forward direction first)
        int maxDist = Math.Max(maxKeepChunk - centerChunk, centerChunk - minKeepChunk);
        for (int dist = 1; dist <= maxDist; dist++)
        {
            int nextChunk = centerChunk + dist;
            if (nextChunk <= maxKeepChunk)
            {
                int nextStart = nextChunk * _chunkSize;
                int nextEnd = Math.Min(total, nextStart + _chunkSize);
                for (int i = nextStart; i < nextEnd; i++)
                {
                    TryAddPrefetchCandidateLocked(i, result);
                }
            }

            int prevChunk = centerChunk - dist;
            if (prevChunk >= minKeepChunk)
            {
                int prevStart = prevChunk * _chunkSize;
                int prevEnd = Math.Min(total, prevStart + _chunkSize);
                for (int i = prevEnd - 1; i >= prevStart; i--)
                {
                    TryAddPrefetchCandidateLocked(i, result);
                }
            }
        }

        return result;
    }

    private void TryAddPrefetchCandidateLocked(int index, List<string> target)
    {
        string fileName = _fileNames[index];
        if (!_loaded.ContainsKey(fileName) && !_inFlight.ContainsKey(fileName))
        {
            target.Add(fileName);
        }
    }

    private void EvictOutsideWindowLocked(int focusIndex)
    {
        if (_loaded.Count == 0 || _fileNames.Count == 0 || focusIndex < 0)
        {
            return;
        }

        var toRemove = new List<string>();
        if (_chunkSize <= 0)
        {
            foreach (string key in _loaded.Keys)
            {
                if (!_indexByFileName.TryGetValue(key, out int idx) || idx != focusIndex)
                {
                    toRemove.Add(key);
                }
            }
        }
        else
        {
            var (minKeepChunk, maxKeepChunk) = GetRetainedChunkRangeLocked(focusIndex);
            foreach (string key in _loaded.Keys)
            {
                if (!_indexByFileName.TryGetValue(key, out int idx))
                {
                    toRemove.Add(key);
                    continue;
                }

                int chunk = idx / _chunkSize;
                if (chunk < minKeepChunk || chunk > maxKeepChunk)
                {
                    toRemove.Add(key);
                }
            }
        }

        for (int i = 0; i < toRemove.Count; i++)
        {
            _loaded.Remove(toRemove[i]);
        }
    }

    private bool IsIndexInWindowLocked(int index, int focusIndex)
    {
        if (_fileNames.Count == 0 || focusIndex < 0)
        {
            return true;
        }

        if (_chunkSize <= 0)
        {
            return index == focusIndex;
        }

        var (minKeepChunk, maxKeepChunk) = GetRetainedChunkRangeLocked(focusIndex);
        int chunk = index / _chunkSize;
        return chunk >= minKeepChunk && chunk <= maxKeepChunk;
    }

    private (int MinChunk, int MaxChunk) GetRetainedChunkRangeLocked(int focusIndex)
    {
        int maxChunk = Math.Max(0, (_fileNames.Count - 1) / _chunkSize);
        int centerChunk = Math.Clamp(focusIndex / _chunkSize, 0, maxChunk);
        int radius = Math.Max(0, (_maxCachedChunks - 1) / 2);
        int minKeep = Math.Max(0, centerChunk - radius);
        int maxKeep = Math.Min(maxChunk, centerChunk + radius);

        // If clamped on one side (e.g. chunk 0), allow keeping the extra adjacent chunk up to _maxCachedChunks
        while (maxKeep - minKeep + 1 < _maxCachedChunks && (minKeep > 0 || maxKeep < maxChunk))
        {
            if (maxKeep < maxChunk)
            {
                maxKeep++;
            }
            else if (minKeep > 0)
            {
                minKeep--;
            }
        }

        return (minKeep, maxKeep);
    }

    private void CancelPrefetchLocked()
    {
        _prefetchGeneration++;
        _prefetchRunning = false;
        _activePrefetchMinChunk = -1;
        _activePrefetchMaxChunk = -1;

        if (_inFlight.Count > 0)
        {
            var prefetchKeys = new List<string>();
            foreach (KeyValuePair<string, InFlightEntry> kvp in _inFlight)
            {
                if (kvp.Value.IsPrefetch)
                {
                    prefetchKeys.Add(kvp.Key);
                }
            }
            for (int i = 0; i < prefetchKeys.Count; i++)
            {
                _inFlight.Remove(prefetchKeys[i]);
            }
        }

        if (_prefetchCts != null)
        {
            try
            {
                _prefetchCts.Cancel();
            }
            catch
            {
                // Ignore
            }
            // Detached without disposing here; the prefetch task disposes its own CTS in finally.
            _prefetchCts = null;
        }
    }

    private void RotateListCancellationLocked()
    {
        try
        {
            _listCts.Cancel();
        }
        catch
        {
            // Ignore
        }
        _listCts = new CancellationTokenSource();
    }

    public void Clear()
    {
        lock (_lock)
        {
            CancelPrefetchLocked();
            RotateListCancellationLocked();
            _listGeneration++;
            _currentFocusIndex = -1;
            _fileNames.Clear();
            _indexByFileName.Clear();
            _loaded.Clear();
            _inFlight.Clear();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CancelPrefetchLocked();
            try
            {
                _listCts.Cancel();
            }
            catch
            {
                // Ignore
            }
            _listGeneration++;
            _currentFocusIndex = -1;
            _fileNames.Clear();
            _indexByFileName.Clear();
            _loaded.Clear();
            _inFlight.Clear();
        }

        _concurrencyGate.Dispose();
    }
}
