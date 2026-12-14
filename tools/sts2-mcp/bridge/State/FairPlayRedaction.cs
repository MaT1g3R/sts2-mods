using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;

namespace Sts2McpBridge.State;

/// <summary>
/// Pure anti-cheat redaction and fair-play projection helpers.
/// Kept deterministic and side-effect free so unit tests can assert every invariant directly.
/// </summary>
public static class FairPlayRedaction
{
    private const string RunResumerAssemblyName = "RunResumer";
    private const string LegacyRunResumerAssemblyName = "RunResumer.Core";
    private const string ReplaySessionTypeName = "RunResumer.Replay.ReplaySession";

    /// <summary>
    /// Sorts draw pile cards deterministically by (Rarity, EntryId, UpgradeLevel), matching NCardPileScreen
    /// and destroying live draw order.
    /// </summary>
    public static IReadOnlyList<T> SortDrawPileFair<T>(
        IEnumerable<T> cards,
        Func<T, int> rarityOrderSelector,
        Func<T, string> entryIdSelector,
        Func<T, int> upgradeLevelSelector)
    {
        return cards
            .OrderBy(rarityOrderSelector)
            .ThenBy(entryIdSelector, StringComparer.Ordinal)
            .ThenBy(upgradeLevelSelector)
            .ToArray();
    }

    /// <summary>
    /// Redacts hidden Crystal Sphere cells so hidden item placements are never leaked.
    /// </summary>
    public static CrystalSphereCellSnapshot ProjectCrystalSphereCell(
        int x,
        int y,
        bool isHidden,
        bool isHovered,
        string? itemType,
        string? itemTitle)
    {
        if (isHidden)
        {
            return new CrystalSphereCellSnapshot(x, y, true, isHovered, null, null);
        }

        return new CrystalSphereCellSnapshot(x, y, false, isHovered, itemType, itemTitle);
    }

    /// <summary>
    /// Redacts HiddenIntent / UnknownIntent so underlying move names or damages are never exposed.
    /// </summary>
    public static EnemyIntentSnapshot ProjectEnemyIntent(
        IntentType intentType,
        int? damagePerHit,
        int? repeats,
        int? totalDamage,
        string? label,
        string? title,
        string? description)
    {
        if (intentType is IntentType.Hidden or IntentType.Unknown)
        {
            return new EnemyIntentSnapshot(
                IntentType: intentType.ToString(),
                IsHidden: true,
                DamagePerHit: null,
                Repeats: null,
                TotalDamage: null,
                Label: null,
                Title: null,
                Description: null);
        }

        return new EnemyIntentSnapshot(
            IntentType: intentType.ToString(),
            IsHidden: false,
            DamagePerHit: damagePerHit,
            Repeats: repeats,
            TotalDamage: totalDamage,
            Label: label,
            Title: title,
            Description: description);
    }

    /// <summary>
    /// Redacts map nodes to only information visible on the map screen (type stays "Unknown" for ? rooms).
    /// </summary>
    public static MapNodeSnapshot ProjectMapNode(
        int row,
        int col,
        MapPointType pointType,
        string pointState,
        IReadOnlyList<MapCoord> children,
        bool isCurrent)
    {
        MapCoordDto[] childDtos = children
            .OrderBy(static c => c.row)
            .ThenBy(static c => c.col)
            .Select(static c => new MapCoordDto(c.row, c.col))
            .ToArray();

        return new MapNodeSnapshot(
            Row: row,
            Col: col,
            PointType: pointType.ToString(),
            State: pointState,
            IsCurrent: isCurrent,
            Children: childDtos);
    }

    /// <summary>
    /// Detects RunResumer ReplaySession.IsActive via reflection without hard-linking RunResumer.
    /// </summary>
    public static bool DetectReplaySessionActive(IEnumerable<Assembly>? assemblies = null)
    {
        IEnumerable<Assembly> search = assemblies ?? AppDomain.CurrentDomain.GetAssemblies();
        foreach (Assembly assembly in search)
        {
            string? name = assembly.GetName().Name;
            if (!string.Equals(name, RunResumerAssemblyName, StringComparison.Ordinal) &&
                !string.Equals(name, LegacyRunResumerAssemblyName, StringComparison.Ordinal))
            {
                continue;
            }

            Type? type = assembly.GetType(ReplaySessionTypeName, throwOnError: false);
            PropertyInfo? prop = type?.GetProperty("IsActive", BindingFlags.Public | BindingFlags.Static);
            if (prop?.PropertyType == typeof(bool) && prop.GetValue(null) is bool active)
            {
                return active;
            }
        }

        return false;
    }
}
