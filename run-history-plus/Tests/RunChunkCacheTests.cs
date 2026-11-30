using System.Collections.Concurrent;
using RunHistoryPlus.Core;
using Xunit;

namespace RunHistoryPlus.Tests;

public class RunChunkCacheTests
{
    private static List<string> MakeFileNames(int count) =>
        Enumerable.Range(0, count).Select(i => $"{1000 + i}.run").ToList();

    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(64)]
    public async Task SlidingWindow_KeepsAtMostThreeChunksAndEvictsDistantChunks(int chunkSize)
    {
        int totalFiles = chunkSize * 6;
        List<string> files = MakeFileNames(totalFiles);

        using var cache = new RunChunkCache<string>(
            async (file, ct) =>
            {
                await Task.Yield();
                ct.ThrowIfCancellationRequested();
                return $"data:{file}";
            },
            chunkSize: chunkSize,
            maxCachedChunks: 3);

        cache.SetFileList(files);

        // Move focus into chunk 0 -> chunks {0, 1, 2} allowed
        await cache.GetOrLoadUrgentAsync(0, CancellationToken.None);
        cache.PrefetchAround(0);

        await WaitUntilAsync(() => cache.CachedCount == chunkSize * 3);
        Assert.Equal(chunkSize * 3, cache.CachedCount);
        Assert.True(cache.TryGet(files[0], out _));
        Assert.True(cache.TryGet(files[chunkSize * 2], out _));

        // Jump to chunk 4 -> chunks {3, 4, 5} allowed; chunks 0, 1, 2 must be evicted immediately
        int targetInChunk4 = chunkSize * 4;
        string loaded = await cache.GetOrLoadUrgentAsync(targetInChunk4, CancellationToken.None);
        Assert.Equal($"data:{files[targetInChunk4]}", loaded);

        Assert.False(cache.TryGet(files[0], out _));
        Assert.False(cache.TryGet(files[chunkSize], out _));
        Assert.False(cache.TryGet(files[chunkSize * 2], out _));

        cache.PrefetchAround(targetInChunk4);
        await WaitUntilAsync(() => cache.CachedCount == chunkSize * 3);
        Assert.True(cache.TryGet(files[chunkSize * 3], out _));
        Assert.True(cache.TryGet(files[chunkSize * 4], out _));
        Assert.True(cache.TryGet(files[chunkSize * 5], out _));
    }

    [Fact]
    public async Task ConcurrentUrgentLoads_DeduplicateLoaderInvocations()
    {
        int loadCount = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var cache = new RunChunkCache<string>(async (file, ct) =>
        {
            Interlocked.Increment(ref loadCount);
            await gate.Task.WaitAsync(ct);
            return $"loaded:{file}";
        }, chunkSize: 16);

        cache.SetFileList(MakeFileNames(10));

        Task<string> t1 = cache.GetOrLoadUrgentAsync(3, CancellationToken.None);
        Task<string> t2 = cache.GetOrLoadUrgentAsync(3, CancellationToken.None);
        gate.SetResult();

        string[] results = await Task.WhenAll(t1, t2);
        Assert.Equal("loaded:1003.run", results[0]);
        Assert.Equal("loaded:1003.run", results[1]);
        Assert.Equal(1, loadCount);
    }

    [Fact]
    public async Task AppendFiles_PreservesExistingCachedEntries()
    {
        using var cache = new RunChunkCache<string>(
            (file, _) => Task.FromResult($"data:{file}"),
            chunkSize: 8);

        List<string> initial = MakeFileNames(4);
        cache.SetFileList(initial);
        await cache.GetOrLoadUrgentAsync(0, CancellationToken.None);
        Assert.True(cache.TryGet(initial[0], out _));

        cache.AppendFiles(new[] { "2000.run", "2001.run" });
        Assert.Equal(6, cache.FileCount);
        Assert.True(cache.TryGet(initial[0], out _));
    }

    [Fact]
    public async Task Clear_DiscardsAllEntriesAndCancelsPrefetch()
    {
        var started = new ConcurrentBag<string>();
        using var cache = new RunChunkCache<string>(
            async (file, ct) =>
            {
                started.Add(file);
                await Task.Delay(25, ct);
                return file;
            },
            chunkSize: 16);

        cache.SetFileList(MakeFileNames(40));
        await cache.GetOrLoadUrgentAsync(0, CancellationToken.None);
        cache.PrefetchAround(0);

        cache.Clear();

        Assert.Equal(0, cache.CachedCount);
        Assert.Equal(0, cache.FileCount);
    }

    [Fact]
    public async Task ShouldCachePredicate_PreventsFallbackSentinelsFromBeingCachedOrOverwritingValidEntries()
    {
        bool returnFallback = true;
        using var cache = new RunChunkCache<(string Value, bool Fallback)>(
            (file, _) => Task.FromResult((file, returnFallback)),
            chunkSize: 8,
            shouldCache: static item => !item.Fallback);

        cache.SetFileList(MakeFileNames(10));

        var first = await cache.GetOrLoadUrgentAsync(0, CancellationToken.None);
        Assert.True(first.Fallback);
        Assert.False(cache.TryGet("1000.run", out _));

        // Store a resolved fallback manually, then ensure prefetch never overwrites it with a fallback sentinel
        cache.StoreLoaded("1000.run", ("resolved:1000.run", false));
        Assert.True(cache.TryGet("1000.run", out var stored));
        Assert.Equal("resolved:1000.run", stored.Value);

        cache.PrefetchAround(0);
        await Task.Delay(50);
        Assert.True(cache.TryGet("1000.run", out var afterPrefetch));
        Assert.Equal("resolved:1000.run", afterPrefetch.Value);
    }

    [Fact]
    public async Task PrefetchAround_WithinSameChunkWindow_DoesNotCancelInFlightLoads()
    {
        int cancellations = 0;
        var item1Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var cache = new RunChunkCache<string>(async (file, ct) =>
        {
            using var reg = ct.Register(() => Interlocked.Increment(ref cancellations));
            if (file == "1001.run")
            {
                await item1Gate.Task.WaitAsync(ct);
            }
            return $"data:{file}";
        }, chunkSize: 8);

        cache.SetFileList(MakeFileNames(24));
        await cache.GetOrLoadUrgentAsync(0, CancellationToken.None);

        cache.PrefetchAround(0);
        await Task.Delay(25);

        // Flipping from index 0 -> 1 -> 2 stays inside chunk 0 (window [0..2]) -> must NOT cancel in-flight prefetch!
        cache.PrefetchAround(1);
        cache.PrefetchAround(2);
        item1Gate.SetResult();

        await WaitUntilAsync(() => cache.CachedCount == 24);
        Assert.Equal(0, cancellations);
    }

    [Fact]
    public async Task ChunkSizeZero_DisablesPrefetchAndEvictsPreviousRuns()
    {
        int loadCount = 0;
        using var cache = new RunChunkCache<string>((file, _) =>
        {
            Interlocked.Increment(ref loadCount);
            return Task.FromResult($"data:{file}");
        }, chunkSize: 0);

        cache.SetFileList(MakeFileNames(16));

        string r0 = await cache.GetOrLoadUrgentAsync(0, CancellationToken.None);
        Assert.Equal("data:1000.run", r0);
        cache.PrefetchAround(0);
        await Task.Delay(40);

        Assert.Equal(1, loadCount);
        Assert.Equal(1, cache.CachedCount);
        Assert.False(cache.TryGet("1001.run", out _));

        // Moving to index 1 loads on demand and evicts index 0
        string r1 = await cache.GetOrLoadUrgentAsync(1, CancellationToken.None);
        Assert.Equal("data:1001.run", r1);
        cache.PrefetchAround(1);
        await Task.Delay(40);

        Assert.Equal(2, loadCount);
        Assert.Equal(1, cache.CachedCount);
        Assert.False(cache.TryGet("1000.run", out _));
        Assert.True(cache.TryGet("1001.run", out _));

        // Toggling from positive chunk size to 0 evicts everything outside focus and stops prefetching
        cache.UpdateChunkSize(8, 1);
        await WaitUntilAsync(() => cache.CachedCount == 16);
        cache.UpdateChunkSize(0, 1);
        Assert.Equal(1, cache.CachedCount);
        Assert.True(cache.TryGet("1001.run", out _));
    }

    [Fact]
    public async Task PrefetchRestart_RequeuesOverlappingFilesThatWereInFlight()
    {
        var firstAttemptStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstAttempt = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int targetAttempts = 0;

        using var cache = new RunChunkCache<string>(async (file, ct) =>
        {
            if (file == "1008.run" && Interlocked.Increment(ref targetAttempts) == 1)
            {
                firstAttemptStarted.TrySetResult();
                await releaseFirstAttempt.Task;
                ct.ThrowIfCancellationRequested();
            }

            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            return $"data:{file}";
        }, chunkSize: 8, maxCachedChunks: 3);

        cache.SetFileList(MakeFileNames(32));
        await cache.GetOrLoadUrgentAsync(0, CancellationToken.None);
        cache.PrefetchAround(0);

        await firstAttemptStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));

        // Shift into chunk 2 (window [1..3]); chunk 1 (including 1008.run) overlaps while attempt 1 is still stuck.
        cache.PrefetchAround(16, forceRestart: true);
        releaseFirstAttempt.SetResult();

        await WaitUntilAsync(() => cache.TryGet("1008.run", out _));
        Assert.True(cache.TryGet("1008.run", out string? val));
        Assert.Equal("data:1008.run", val);
    }

    [Fact]
    public async Task UrgentLoad_CancellingFirstCallerDoesNotCancelSecondCaller()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cache = new RunChunkCache<string>(async (file, ct) =>
        {
            await gate.Task.WaitAsync(ct);
            return $"loaded:{file}";
        }, chunkSize: 8);

        cache.SetFileList(MakeFileNames(8));

        using var ctsA = new CancellationTokenSource();
        using var ctsB = new CancellationTokenSource();

        Task<string> callerA = cache.GetOrLoadUrgentAsync(2, ctsA.Token);
        Task<string> callerB = cache.GetOrLoadUrgentAsync(2, ctsB.Token);

        ctsA.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => callerA);

        gate.SetResult();
        string resultB = await callerB;
        Assert.Equal("loaded:1002.run", resultB);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 3000)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "Timed out waiting for chunk prefetch condition.");
    }
}
