using System.Globalization;

namespace RunHistoryPlus.Core;

public readonly record struct RunFileEntry(string FileName, long Timestamp, bool HasParsedTimestamp);

public static class RunHistoryFileIndex
{
    public static RunFileEntry ParseEntry(string fileName, long fallbackTimestamp = 0L)
    {
        if (string.IsNullOrEmpty(fileName))
        {
            return new RunFileEntry(string.Empty, fallbackTimestamp, false);
        }

        string stem = fileName.EndsWith(".run", StringComparison.OrdinalIgnoreCase)
            ? fileName[..^4]
            : fileName;

        if (long.TryParse(stem, NumberStyles.None, CultureInfo.InvariantCulture, out long timestamp))
        {
            return new RunFileEntry(fileName, timestamp, true);
        }

        return new RunFileEntry(fileName, fallbackTimestamp, false);
    }

    public static int CompareEntries(RunFileEntry a, RunFileEntry b, SortDirection direction)
    {
        int cmp = a.Timestamp.CompareTo(b.Timestamp);
        if (cmp == 0)
        {
            cmp = string.Compare(a.FileName, b.FileName, StringComparison.Ordinal);
        }

        return direction == SortDirection.Descending ? -cmp : cmp;
    }

    public static List<RunFileEntry> SortByDate(IReadOnlyList<RunFileEntry> entries, SortDirection direction)
    {
        var sorted = new List<RunFileEntry>(entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            sorted.Add(entries[i]);
        }

        sorted.Sort((a, b) => CompareEntries(a, b, direction));
        return sorted;
    }

    public static string FormatTimestampLabel(RunFileEntry entry)
    {
        if (!entry.HasParsedTimestamp)
        {
            return Path.GetFileNameWithoutExtension(entry.FileName);
        }

        try
        {
            DateTime localTime = DateTimeOffset.FromUnixTimeSeconds(entry.Timestamp).ToLocalTime().DateTime;
            return localTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }
        catch
        {
            return Path.GetFileNameWithoutExtension(entry.FileName);
        }
    }
}
