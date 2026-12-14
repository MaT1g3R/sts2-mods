using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace RunResumer.Storage;

internal interface IModStorageBackend
{
    bool Exists(string name);
    byte[]? ReadBytes(string name);
    bool WriteBytes(string name, byte[] data);
    string? ReadText(string name);
    bool WriteText(string name, string text);
    bool Delete(string name);
    IReadOnlyList<string> List(string folder);
}

internal sealed class LiveModStorageBackend : IModStorageBackend
{
    private const string ModId = "RunResumer";
    private readonly object _lock = new();
    private ModStorage? _storage;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private ModStorage? TryGetStorage()
    {
        if (_storage != null)
        {
            return _storage;
        }

        lock (_lock)
        {
            if (_storage != null)
            {
                return _storage;
            }

            try
            {
                _storage = ModStorage.For(ModId);
                return _storage;
            }
            catch (Exception ex)
            {
                Log.Warn($"[RunResumer] ModStorage.For(\"{ModId}\") unavailable: {ex.Message}");
                return null;
            }
        }
    }

    public bool Exists(string name) => TryGetStorage()?.Exists(name) == true;

    public byte[]? ReadBytes(string name) => TryGetStorage()?.ReadBytes(name);

    public bool WriteBytes(string name, byte[] data) => TryGetStorage()?.WriteBytes(name, data) == true;

    public string? ReadText(string name) => TryGetStorage()?.ReadText(name);

    public bool WriteText(string name, string text) => TryGetStorage()?.WriteText(name, text) == true;

    public bool Delete(string name) => TryGetStorage()?.Delete(name) == true;

    public IReadOnlyList<string> List(string folder) =>
        TryGetStorage()?.List(folder) ?? Array.Empty<string>();
}

internal static class ModStorageNameValidator
{
    private const int MaxDataNameLength = 72;
    private static readonly char[] InvalidNameChars = { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };
    private static readonly string[] ReservedDeviceNames =
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³"
    };

    public static bool IsValidDataName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxDataNameLength)
        {
            return false;
        }

        string[] segments = name.Split('/');
        foreach (string segment in segments)
        {
            if (segment.Length == 0 || segment == "." || segment == "..")
            {
                return false;
            }
            if (segment.StartsWith('.'))
            {
                return false;
            }
            if (segment.EndsWith('.') || segment.EndsWith(' '))
            {
                return false;
            }
            if (segment.Any(char.IsControl) || segment.IndexOfAny(InvalidNameChars) >= 0)
            {
                return false;
            }

            int dotIdx = segment.IndexOf('.');
            string stem = (dotIdx < 0 ? segment : segment.Substring(0, dotIdx)).TrimEnd(' ');
            if (ReservedDeviceNames.Any(d => d.Equals(stem, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
        }

        return true;
    }
}
