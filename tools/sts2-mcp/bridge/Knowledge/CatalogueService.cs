using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;

namespace Sts2McpBridge.Knowledge;

public sealed record CatalogueQueryParams(
    string Category,
    string? Id = null,
    string? Query = null,
    bool IncludeUpgraded = false,
    int Limit = 100,
    string? Detail = null);

public sealed record CatalogueEntryDto
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("entry")]
    public string Entry { get; init; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; init; }

    [JsonPropertyName("type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Type { get; init; }

    [JsonPropertyName("rarity")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Rarity { get; init; }

    [JsonPropertyName("target_type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TargetType { get; init; }

    [JsonPropertyName("energy_cost")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EnergyCost { get; init; }

    [JsonPropertyName("star_cost")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? StarCost { get; init; }

    [JsonPropertyName("keywords")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Keywords { get; init; }

    [JsonPropertyName("max_hp")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxHp { get; init; }

    [JsonPropertyName("starting_gold")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? StartingGold { get; init; }

    [JsonPropertyName("starting_deck")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? StartingDeck { get; init; }

    [JsonPropertyName("starting_relics")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? StartingRelics { get; init; }

    [JsonPropertyName("upgraded")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CatalogueUpgradedCardDto? Upgraded { get; init; }
}

public sealed record CatalogueUpgradedCardDto(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("energy_cost")] string EnergyCost,
    [property: JsonPropertyName("star_cost")] int StarCost,
    [property: JsonPropertyName("keywords")] IReadOnlyList<string> Keywords,
    [property: JsonPropertyName("description")] string Description);

public sealed record CatalogueResult(
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("total_matching")] int TotalMatching,
    [property: JsonPropertyName("entries")] IReadOnlyList<CatalogueEntryDto> Entries);

public static class CatalogueService
{
    public static readonly IReadOnlyList<string> SupportedCategories = new[]
    {
        "cards",
        "powers",
        "relics",
        "potions",
        "enchantments",
        "afflictions",
        "orbs",
        "characters",
        "modifiers",
        "events",
        "ancients",
    };

    public static CatalogueResult Lookup(CatalogueQueryParams query)
    {
        if (string.IsNullOrWhiteSpace(query.Category))
        {
            throw new ArgumentException("Parameter 'category' is required.");
        }

        string category = query.Category.Trim().ToLowerInvariant();
        string detail = NormalizeDetail(query.Detail);
        int limit = query.Limit <= 0 ? 100 : Math.Min(query.Limit, 500);

        List<CatalogueEntryDto> all = category switch
        {
            "cards" => QueryCards(query),
            "powers" => QueryPowers(query),
            "relics" => QueryRelics(query),
            "potions" => QueryPotions(query),
            "enchantments" => QueryEnchantments(query),
            "afflictions" => QueryAfflictions(query),
            "orbs" => QueryOrbs(query),
            "characters" => QueryCharacters(query),
            "modifiers" => QueryModifiers(query),
            "events" => QueryEvents(query),
            "ancients" => QueryAncients(query),
            _ => throw new ArgumentException($"Unsupported catalogue category '{query.Category}'. Supported: {string.Join(", ", SupportedCategories)}."),
        };

        return new CatalogueResult(
            Category: category,
            TotalMatching: all.Count,
            Entries: all.Take(limit).Select(e => ApplyDetail(e, detail)).ToArray());
    }

    internal static string NormalizeDetail(string? rawDetail)
    {
        if (string.IsNullOrWhiteSpace(rawDetail))
        {
            return "full";
        }
        return rawDetail.Trim().ToLowerInvariant() switch
        {
            "names" => "names",
            "summary" => "summary",
            "full" => "full",
            _ => throw new ArgumentException($"Unsupported catalogue detail level '{rawDetail}'. Expected names, summary, or full.", nameof(rawDetail)),
        };
    }

    internal static CatalogueEntryDto ApplyDetail(CatalogueEntryDto entry, string detail)
    {
        return detail switch
        {
            "names" => new CatalogueEntryDto
            {
                Id = entry.Id,
                Entry = entry.Entry,
                Name = entry.Name,
            },
            "summary" => new CatalogueEntryDto
            {
                Id = entry.Id,
                Entry = entry.Entry,
                Name = entry.Name,
                Type = entry.Type,
                Rarity = entry.Rarity,
                EnergyCost = entry.EnergyCost,
                StarCost = entry.StarCost,
            },
            _ => entry,
        };
    }

    private static List<CatalogueEntryDto> QueryCards(CatalogueQueryParams query)
    {
        List<CatalogueEntryDto> list = new List<CatalogueEntryDto>();
        foreach (CardModel card in ModelLookupHelper.AllCards().OrderBy(static c => c.Id.Entry, StringComparer.Ordinal))
        {
            if (!ModelLookupHelper.MatchesIdOrQuery(card, query.Id, query.Query, () => SafeString(() => card.Title)))
            {
                continue;
            }

            CatalogueUpgradedCardDto? upgradedDto = null;
            if (query.IncludeUpgraded && card.MaxUpgradeLevel > 0)
            {
                upgradedDto = SafeUpgradeProjection(card);
            }

            list.Add(new CatalogueEntryDto
            {
                Id = card.Id.ToString(),
                Entry = card.Id.Entry,
                Name = SafeString(() => card.Title),
                Description = SafeString(() => card.GetDescriptionForPile(PileType.None)),
                Type = card.Type.ToString(),
                Rarity = card.Rarity.ToString(),
                TargetType = card.TargetType.ToString(),
                EnergyCost = card.EnergyCost.CostsX ? "X" : card.EnergyCost.GetResolved().ToString(),
                StarCost = card.CurrentStarCost,
                Keywords = card.CanonicalKeywords.Select(static k => k.ToString()).OrderBy(static k => k, StringComparer.Ordinal).ToArray(),
                Upgraded = upgradedDto,
            });
        }
        return list;
    }

    private static CatalogueUpgradedCardDto? SafeUpgradeProjection(CardModel canonical)
    {
        try
        {
            CardModel clone = canonical.ToMutable();
            clone.UpgradeInternal();
            return new CatalogueUpgradedCardDto(
                Name: SafeString(() => clone.Title),
                EnergyCost: clone.EnergyCost.CostsX ? "X" : clone.EnergyCost.GetResolved().ToString(),
                StarCost: clone.CurrentStarCost,
                Keywords: clone.Keywords.Select(static k => k.ToString()).OrderBy(static k => k, StringComparer.Ordinal).ToArray(),
                Description: SafeString(() => clone.GetDescriptionForPile(PileType.None)));
        }
        catch
        {
            return null;
        }
    }

    private static List<CatalogueEntryDto> QueryPowers(CatalogueQueryParams query)
    {
        return ModelLookupHelper.AllPowers()
            .OrderBy(static p => p.Id.Entry, StringComparer.Ordinal)
            .Where(p => ModelLookupHelper.MatchesIdOrQuery(p, query.Id, query.Query, () => SafeLoc(p.Title)))
            .Select(p => new CatalogueEntryDto
            {
                Id = p.Id.ToString(),
                Entry = p.Id.Entry,
                Name = SafeLoc(p.Title),
                Description = FormatHoverTipOrFallback(p.HoverTips, p.Description),
                Type = p.Type.ToString(),
            })
            .ToList();
    }

    private static List<CatalogueEntryDto> QueryRelics(CatalogueQueryParams query)
    {
        return ModelLookupHelper.AllRelics()
            .OrderBy(static r => r.Id.Entry, StringComparer.Ordinal)
            .Where(r => ModelLookupHelper.MatchesIdOrQuery(r, query.Id, query.Query, () => SafeLoc(r.Title)))
            .Select(r => new CatalogueEntryDto
            {
                Id = r.Id.ToString(),
                Entry = r.Id.Entry,
                Name = SafeLoc(r.Title),
                Description = SafeLoc(r.DynamicDescription),
                Rarity = r.Rarity.ToString(),
            })
            .ToList();
    }

    private static List<CatalogueEntryDto> QueryPotions(CatalogueQueryParams query)
    {
        return ModelLookupHelper.AllPotions()
            .OrderBy(static p => p.Id.Entry, StringComparer.Ordinal)
            .Where(p => ModelLookupHelper.MatchesIdOrQuery(p, query.Id, query.Query, () => SafeLoc(p.Title)))
            .Select(p => new CatalogueEntryDto
            {
                Id = p.Id.ToString(),
                Entry = p.Id.Entry,
                Name = SafeLoc(p.Title),
                Description = SafeLoc(p.DynamicDescription),
                Rarity = p.Rarity.ToString(),
                TargetType = p.TargetType.ToString(),
                Type = p.Usage.ToString(),
            })
            .ToList();
    }

    private static List<CatalogueEntryDto> QueryEnchantments(CatalogueQueryParams query)
    {
        return ModelLookupHelper.AllEnchantments()
            .OrderBy(static e => e.Id.Entry, StringComparer.Ordinal)
            .Where(e => ModelLookupHelper.MatchesIdOrQuery(e, query.Id, query.Query, () => SafeLoc(e.Title)))
            .Select(e => new CatalogueEntryDto
            {
                Id = e.Id.ToString(),
                Entry = e.Id.Entry,
                Name = SafeLoc(e.Title),
                Description = SafeLoc(e.DynamicDescription),
            })
            .ToList();
    }

    private static List<CatalogueEntryDto> QueryAfflictions(CatalogueQueryParams query)
    {
        return ModelLookupHelper.AllAfflictions()
            .OrderBy(static a => a.Id.Entry, StringComparer.Ordinal)
            .Where(a => ModelLookupHelper.MatchesIdOrQuery(a, query.Id, query.Query, () => SafeLoc(a.Title)))
            .Select(a => new CatalogueEntryDto
            {
                Id = a.Id.ToString(),
                Entry = a.Id.Entry,
                Name = SafeLoc(a.Title),
                Description = SafeLoc(a.DynamicDescription),
            })
            .ToList();
    }

    private static List<CatalogueEntryDto> QueryOrbs(CatalogueQueryParams query)
    {
        return ModelLookupHelper.AllOrbs()
            .OrderBy(static o => o.Id.Entry, StringComparer.Ordinal)
            .Where(o => ModelLookupHelper.MatchesIdOrQuery(o, query.Id, query.Query, () => SafeLoc(o.Title)))
            .Select(o => new CatalogueEntryDto
            {
                Id = o.Id.ToString(),
                Entry = o.Id.Entry,
                Name = SafeLoc(o.Title),
                Description = FormatHoverTipOrFallback(o.HoverTips, o.Description),
            })
            .ToList();
    }

    private static List<CatalogueEntryDto> QueryCharacters(CatalogueQueryParams query)
    {
        return ModelLookupHelper.AllCharacters()
            .OrderBy(static c => c.Id.Entry, StringComparer.Ordinal)
            .Where(c => ModelLookupHelper.MatchesIdOrQuery(c, query.Id, query.Query, () => SafeLoc(c.Title)))
            .Select(c => new CatalogueEntryDto
            {
                Id = c.Id.ToString(),
                Entry = c.Id.Entry,
                Name = SafeLoc(c.Title),
                Description = SafeLoc(c.ShortTitle),
                MaxHp = c.StartingHp,
                StartingGold = c.StartingGold,
                StartingDeck = c.StartingDeck.Select(static card => card.Id.ToString()).ToArray(),
                StartingRelics = c.StartingRelics.Select(static relic => relic.Id.ToString()).ToArray(),
            })
            .ToList();
    }

    private static List<CatalogueEntryDto> QueryModifiers(CatalogueQueryParams query)
    {
        return ModelLookupHelper.AllModifiers()
            .OrderBy(static m => m.Id.Entry, StringComparer.Ordinal)
            .Where(m => ModelLookupHelper.MatchesIdOrQuery(m, query.Id, query.Query, () => SafeLoc(m.Title)))
            .Select(m => new CatalogueEntryDto
            {
                Id = m.Id.ToString(),
                Entry = m.Id.Entry,
                Name = SafeLoc(m.Title),
                Description = SafeLoc(m.Description),
            })
            .ToList();
    }

    private static List<CatalogueEntryDto> QueryEvents(CatalogueQueryParams query)
    {
        return ModelLookupHelper.AllEvents()
            .OrderBy(static e => e.Id.Entry, StringComparer.Ordinal)
            .Where(e => ModelLookupHelper.MatchesIdOrQuery(e, query.Id, query.Query, () => SafeLoc(e.Title)))
            .Select(e => new CatalogueEntryDto
            {
                Id = e.Id.ToString(),
                Entry = e.Id.Entry,
                Name = SafeLoc(e.Title),
                Description = e.Description != null ? SafeLoc(e.Description) : string.Empty,
            })
            .ToList();
    }

    private static List<CatalogueEntryDto> QueryAncients(CatalogueQueryParams query)
    {
        return ModelLookupHelper.AllAncients()
            .OrderBy(static a => a.Id.Entry, StringComparer.Ordinal)
            .Where(a => ModelLookupHelper.MatchesIdOrQuery(a, query.Id, query.Query, () => SafeLoc(a.Title)))
            .Select(a => new CatalogueEntryDto
            {
                Id = a.Id.ToString(),
                Entry = a.Id.Entry,
                Name = SafeLoc(a.Title),
                Description = a.Description != null ? SafeLoc(a.Description) : string.Empty,
            })
            .ToList();
    }

    private static string FormatHoverTipOrFallback(IEnumerable<IHoverTip> tips, LocString? fallback)
    {
        return SafeString(() =>
        {
            foreach (IHoverTip tip in tips)
            {
                if (tip is HoverTip ht && !string.IsNullOrEmpty(ht.Description))
                {
                    return ht.Description;
                }
            }
            return SafeLoc(fallback);
        });
    }

    private static string SafeLoc(LocString? loc)
    {
        if (loc == null)
        {
            return string.Empty;
        }
        return SafeString(() => loc.GetFormattedText());
    }

    private static string SafeString(Func<string?> getter)
    {
        try
        {
            return getter() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
