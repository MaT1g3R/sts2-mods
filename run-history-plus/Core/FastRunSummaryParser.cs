using System.Text;
using System.Text.Json;

namespace RunHistoryPlus.Core;

/// <summary>
/// Lightweight, thread-safe single-pass parser using Utf8JsonReader that extracts RunSummary
/// metadata directly from .run JSON without allocating a JsonDocument DOM, performing full
/// RunHistory object-graph deserialization, Steam Cloud IPC, or Godot calls.
/// </summary>
public static class FastRunSummaryParser
{
    public static RunSummary Parse(
        string fileName,
        ReadOnlyMemory<byte> utf8Json,
        ulong localPlayerId,
        IReadOnlyDictionary<string, string> characterDisplayNames)
    {
        try
        {
            return ParseSpan(fileName, utf8Json.Span, localPlayerId, characterDisplayNames);
        }
        catch (JsonException)
        {
            return Unreadable(fileName);
        }
    }

    public static RunSummary Parse(
        string fileName,
        string json,
        ulong localPlayerId,
        IReadOnlyDictionary<string, string> characterDisplayNames)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Unreadable(fileName);
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(json);
        return Parse(fileName, utf8, localPlayerId, characterDisplayNames);
    }

    public static bool TryReadSchemaVersion(ReadOnlySpan<byte> utf8Json, out int schemaVersion)
    {
        schemaVersion = 0;
        if (utf8Json.IsEmpty)
        {
            return false;
        }

        try
        {
            var reader = new Utf8JsonReader(utf8Json);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return false;
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    continue;
                }

                bool isSchemaVersion = reader.ValueTextEquals("schema_version"u8);
                if (!reader.Read())
                {
                    return false;
                }

                if (isSchemaVersion)
                {
                    return reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out schemaVersion);
                }

                reader.Skip();
            }

            return false;
        }
        catch (JsonException)
        {
            schemaVersion = 0;
            return false;
        }
    }

    private static RunSummary ParseSpan(
        string fileName,
        ReadOnlySpan<byte> utf8Json,
        ulong localPlayerId,
        IReadOnlyDictionary<string, string> characterDisplayNames)
    {
        var reader = new Utf8JsonReader(utf8Json);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            return Unreadable(fileName);
        }

        long startTime = 0;
        float runTime = 0f;
        int ascension = 0;
        bool win = false;
        bool wasAbandoned = false;
        bool isCustomGame = false;
        bool hasGameMode = false;
        RunGameType parsedGameMode = RunGameType.Standard;
        string seed = string.Empty;

        int playerCount = 0;
        string primaryCharId = string.Empty;
        int badgeCount = 0;
        int relicCount = 0;
        int cardCount = 0;
        bool matchedLocalPlayer = false;
        HashSet<string>? primaryRelicIds = null;

        int floorCount = 0;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                break;
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("start_time"u8))
            {
                if (!reader.Read()) break;
                if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out long v))
                {
                    startTime = v;
                }
                else
                {
                    reader.Skip();
                }
            }
            else if (reader.ValueTextEquals("run_time"u8))
            {
                if (!reader.Read()) break;
                if (reader.TokenType == JsonTokenType.Number && reader.TryGetSingle(out float v))
                {
                    runTime = v;
                }
                else
                {
                    reader.Skip();
                }
            }
            else if (reader.ValueTextEquals("ascension"u8))
            {
                if (!reader.Read()) break;
                if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int v))
                {
                    ascension = v;
                }
                else
                {
                    reader.Skip();
                }
            }
            else if (reader.ValueTextEquals("win"u8))
            {
                if (!reader.Read()) break;
                win = reader.TokenType == JsonTokenType.True;
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                {
                    reader.Skip();
                }
            }
            else if (reader.ValueTextEquals("was_abandoned"u8))
            {
                if (!reader.Read()) break;
                wasAbandoned = reader.TokenType == JsonTokenType.True;
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                {
                    reader.Skip();
                }
            }
            else if (reader.ValueTextEquals("is_custom_game"u8))
            {
                if (!reader.Read()) break;
                isCustomGame = reader.TokenType == JsonTokenType.True;
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                {
                    reader.Skip();
                }
            }
            else if (reader.ValueTextEquals("game_mode"u8))
            {
                if (!reader.Read()) break;
                hasGameMode = true;
                parsedGameMode = ParseGameModeToken(ref reader);
            }
            else if (reader.ValueTextEquals("seed"u8))
            {
                if (!reader.Read()) break;
                if (reader.TokenType == JsonTokenType.String)
                {
                    seed = reader.GetString() ?? string.Empty;
                }
                else
                {
                    reader.Skip();
                }
            }
            else if (reader.ValueTextEquals("players"u8))
            {
                if (!reader.Read()) break;
                if (reader.TokenType == JsonTokenType.StartArray)
                {
                    ParsePlayersArray(
                        ref reader,
                        localPlayerId,
                        ref playerCount,
                        ref matchedLocalPlayer,
                        ref primaryCharId,
                        ref badgeCount,
                        ref relicCount,
                        ref cardCount,
                        ref primaryRelicIds);
                }
                else
                {
                    reader.Skip();
                }
            }
            else if (reader.ValueTextEquals("map_point_history"u8))
            {
                if (!reader.Read()) break;
                if (reader.TokenType == JsonTokenType.StartArray)
                {
                    floorCount = CountMapPointFloors(ref reader);
                }
                else
                {
                    reader.Skip();
                }
            }
            else
            {
                if (!reader.Read()) break;
                reader.Skip();
            }
        }

        RunGameType gameType = isCustomGame
            ? RunGameType.Custom
            : (hasGameMode ? parsedGameMode : RunGameType.Standard);

        IReadOnlyList<string> playerCharIds = string.IsNullOrEmpty(primaryCharId)
            ? Array.Empty<string>()
            : new[] { primaryCharId };
        IReadOnlyCollection<string> playerRelicIds = primaryRelicIds ?? (IReadOnlyCollection<string>)Array.Empty<string>();
        string primaryCharName = ResolveCharacterDisplayName(primaryCharId, characterDisplayNames);

        return new RunSummary(
            fileName,
            startTime,
            runTime,
            ascension,
            floorCount,
            badgeCount,
            relicCount,
            cardCount,
            win,
            wasAbandoned,
            gameType,
            primaryCharId,
            primaryCharName,
            playerCharIds,
            playerRelicIds,
            playerCount,
            seed,
            true);
    }

    private static void ParsePlayersArray(
        ref Utf8JsonReader reader,
        ulong localPlayerId,
        ref int playerCount,
        ref bool matchedLocalPlayer,
        ref string primaryCharId,
        ref int badgeCount,
        ref int relicCount,
        ref int cardCount,
        ref HashSet<string>? primaryRelicIds)
    {
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return;
            }

            playerCount++;

            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }

            // Once we've matched the local player, we only need the remaining player count.
            if (matchedLocalPlayer)
            {
                reader.Skip();
                continue;
            }

            ulong playerId = 0;
            string charId = string.Empty;
            int thisBadgeCount = 0;
            int thisCardCount = 0;
            int thisRelicCount = 0;
            HashSet<string>? thisRelicIds = null;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    break;
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    continue;
                }

                if (reader.ValueTextEquals("id"u8))
                {
                    if (!reader.Read()) break;
                    if (reader.TokenType == JsonTokenType.Number && reader.TryGetUInt64(out ulong v))
                    {
                        playerId = v;
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
                else if (reader.ValueTextEquals("character"u8))
                {
                    if (!reader.Read()) break;
                    if (reader.TokenType == JsonTokenType.String)
                    {
                        charId = NormalizeModelEntry(reader.GetString() ?? string.Empty);
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
                else if (reader.ValueTextEquals("badges"u8))
                {
                    if (!reader.Read()) break;
                    thisBadgeCount = CountArrayElements(ref reader);
                }
                else if (reader.ValueTextEquals("deck"u8))
                {
                    if (!reader.Read()) break;
                    thisCardCount = CountArrayElements(ref reader);
                }
                else if (reader.ValueTextEquals("relics"u8))
                {
                    if (!reader.Read()) break;
                    if (reader.TokenType == JsonTokenType.StartArray)
                    {
                        thisRelicIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        thisRelicCount = ParseRelicsArray(ref reader, thisRelicIds);
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
                else
                {
                    if (!reader.Read()) break;
                    reader.Skip();
                }
            }

            bool isLocal = localPlayerId != 0 && playerId == localPlayerId;
            if (isLocal || playerCount == 1)
            {
                if (isLocal)
                {
                    matchedLocalPlayer = true;
                }

                primaryCharId = charId;
                badgeCount = thisBadgeCount;
                cardCount = thisCardCount;
                relicCount = thisRelicCount;
                primaryRelicIds = thisRelicIds;
            }
        }
    }

    private static int ParseRelicsArray(ref Utf8JsonReader reader, HashSet<string> relicIds)
    {
        int count = 0;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return count;
            }

            count++;
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    break;
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    continue;
                }

                bool isId = reader.ValueTextEquals("id"u8);
                if (!reader.Read()) break;

                if (isId && reader.TokenType == JsonTokenType.String)
                {
                    string relicId = NormalizeModelEntry(reader.GetString() ?? string.Empty);
                    if (!string.IsNullOrEmpty(relicId))
                    {
                        relicIds.Add(relicId);
                    }
                }
                else
                {
                    reader.Skip();
                }
            }
        }

        return count;
    }

    private static int CountMapPointFloors(ref Utf8JsonReader reader)
    {
        int total = 0;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return total;
            }

            if (reader.TokenType == JsonTokenType.StartArray)
            {
                total += CountArrayElements(ref reader);
            }
            else
            {
                reader.Skip();
            }
        }

        return total;
    }

    private static int CountArrayElements(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return 0;
        }

        int count = 0;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return count;
            }

            count++;
            reader.Skip();
        }

        return count;
    }

    private static RunGameType ParseGameModeToken(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int modeNum))
        {
            return modeNum switch
            {
                1 => RunGameType.Standard,
                2 => RunGameType.Daily,
                3 => RunGameType.Dread,
                4 => RunGameType.Blitz,
                _ => RunGameType.Unknown
            };
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            string? s = reader.GetString();
            if (string.Equals(s, "standard", StringComparison.OrdinalIgnoreCase)) return RunGameType.Standard;
            if (string.Equals(s, "daily", StringComparison.OrdinalIgnoreCase)) return RunGameType.Daily;
            if (string.Equals(s, "dread", StringComparison.OrdinalIgnoreCase)) return RunGameType.Dread;
            if (string.Equals(s, "blitz", StringComparison.OrdinalIgnoreCase)) return RunGameType.Blitz;
            if (string.Equals(s, "custom", StringComparison.OrdinalIgnoreCase)) return RunGameType.Custom;
        }
        else
        {
            reader.Skip();
        }

        return RunGameType.Unknown;
    }

    public static RunSummary Unreadable(string fileName) => new(
        fileName, 0, 0f, 0, 0, 0, 0, 0, false, false, RunGameType.Unknown,
        string.Empty, "Unknown", Array.Empty<string>(), Array.Empty<string>(), 0, string.Empty, false);

    private static string NormalizeModelEntry(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        int dot = raw.LastIndexOf('.');
        return dot >= 0 && dot < raw.Length - 1 ? raw[(dot + 1)..] : raw;
    }

    private static string ResolveCharacterDisplayName(string entry, IReadOnlyDictionary<string, string> displayNames)
    {
        if (string.IsNullOrEmpty(entry))
        {
            return "Unknown";
        }

        if (displayNames.TryGetValue(entry, out string? name) && !string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        return string.Join(" ", entry
            .Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()));
    }
}
