using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.TestSupport;

namespace FastStartup;

/// <summary>
/// Writes a Godot <c>override.cfg</c> next to the game executable to disable Sentry on subsequent launches,
/// if no <c>override.cfg</c> already exists. Dispatched to a background thread only after deferred main-menu
/// startup completes so it adds zero time to boot.
/// </summary>
internal static class SentryOverrideConfigWriter
{
    private const string OverrideFileName = "override.cfg";
    private const string OverrideContent = "[sentry]\nconfig/dsn=\"\"\noptions/auto_init=false\n";

    private static int _scheduled;

    internal static void Reset()
    {
        Interlocked.Exchange(ref _scheduled, 0);
    }

    internal static void ScheduleIfNeeded()
    {
        if (TestMode.IsOn || Godot.OS.HasFeature("editor"))
        {
            return;
        }

        if (Interlocked.Exchange(ref _scheduled, 1) != 0)
        {
            return;
        }

        string? executablePath = Godot.OS.GetExecutablePath();
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            executablePath = Environment.ProcessPath;
        }

        string? gameDir = string.IsNullOrWhiteSpace(executablePath)
            ? null
            : Path.GetDirectoryName(executablePath);

        if (string.IsNullOrWhiteSpace(gameDir))
        {
            return;
        }

        _ = Task.Run(() => EnsureOverrideConfig(gameDir));
    }

    private static void EnsureOverrideConfig(string gameDir)
    {
        string overridePath = Path.Combine(gameDir, OverrideFileName);
        if (File.Exists(overridePath))
        {
            return;
        }

        try
        {
            using FileStream stream = new(
                overridePath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None);
            byte[] utf8Bytes = Encoding.UTF8.GetBytes(OverrideContent);
            stream.Write(utf8Bytes, 0, utf8Bytes.Length);
            Log.Info($"[FastStartup] Created {overridePath} to disable Sentry on future launches");
        }
        catch (IOException) when (File.Exists(overridePath))
        {
            // Another process or concurrent run created override.cfg first; leave it untouched.
        }
        catch (Exception ex)
        {
            Log.Warn($"[FastStartup] Could not write {overridePath}: {ex.Message}");
        }
    }
}
