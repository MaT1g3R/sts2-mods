using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Logging;

namespace Sts2McpBridge.Verify;

public sealed record VerifyErrorEntry(
    long Seq,
    string TimestampUtc,
    string Level,
    string Message);

public sealed record VerifyErrorReadResult(
    long LatestSeq,
    IReadOnlyList<VerifyErrorEntry> Entries);

public static class VerifyErrorBuffer
{
    public const int Capacity = 500;

    private static readonly object Gate = new();
    private static readonly Queue<VerifyErrorEntry> Entries = new(Capacity);
    private static long _nextSeq = 1;
    private static bool _started;

    public static long LatestSeq
    {
        get
        {
            lock (Gate)
            {
                return _nextSeq - 1;
            }
        }
    }

    public static void Start()
    {
        lock (Gate)
        {
            if (_started)
            {
                return;
            }
            Log.LogCallback += OnLogCallback;
            _started = true;
        }
    }

    public static void Stop()
    {
        lock (Gate)
        {
            if (_started)
            {
                Log.LogCallback -= OnLogCallback;
                _started = false;
            }
            Entries.Clear();
            _nextSeq = 1;
        }
    }

    internal static void RecordForTest(LogLevel level, string message) => OnLogCallback(level, message, 0);

    public static VerifyErrorReadResult Read(long? sinceSeq = null, string? minLevel = null, int maxEntries = 200)
    {
        int clampedMax = Math.Clamp(maxEntries <= 0 ? 200 : maxEntries, 1, Capacity);
        bool errorsOnly = string.Equals(minLevel?.Trim(), "ERROR", StringComparison.OrdinalIgnoreCase);

        lock (Gate)
        {
            var matched = new List<VerifyErrorEntry>();
            foreach (VerifyErrorEntry entry in Entries)
            {
                if (sinceSeq.HasValue && entry.Seq <= sinceSeq.Value)
                {
                    continue;
                }
                if (errorsOnly && !string.Equals(entry.Level, "ERROR", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                matched.Add(entry);
            }

            if (matched.Count > clampedMax)
            {
                matched.RemoveRange(0, matched.Count - clampedMax);
            }

            return new VerifyErrorReadResult(_nextSeq - 1, matched);
        }
    }

    private static void OnLogCallback(LogLevel logLevel, string text, int _)
    {
        if (logLevel != LogLevel.Error && logLevel != LogLevel.Warn)
        {
            return;
        }

        string levelName = logLevel == LogLevel.Error ? "ERROR" : "WARN";
        lock (Gate)
        {
            if (Entries.Count >= Capacity)
            {
                Entries.Dequeue();
            }

            Entries.Enqueue(new VerifyErrorEntry(
                Seq: _nextSeq++,
                TimestampUtc: DateTimeOffset.UtcNow.ToString("O"),
                Level: levelName,
                Message: text ?? string.Empty));
        }
    }
}
