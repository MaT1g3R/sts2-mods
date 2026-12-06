using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Models;

namespace Sts2McpBridge.Knowledge;

public static class ModelLookupHelper
{
    public static IEnumerable<CardModel> AllCards() =>
        ModelDb.All.OfType<CardModel>().Concat(ModelDb.AllCards).Distinct();

    public static IEnumerable<PowerModel> AllPowers() =>
        ModelDb.All.OfType<PowerModel>().Concat(ModelDb.AllPowers).Distinct();

    public static IEnumerable<RelicModel> AllRelics() =>
        ModelDb.All.OfType<RelicModel>().Concat(ModelDb.AllRelics).Distinct();

    public static IEnumerable<PotionModel> AllPotions() =>
        ModelDb.All.OfType<PotionModel>().Concat(ModelDb.AllPotions).Distinct();

    public static IEnumerable<EnchantmentModel> AllEnchantments() =>
        ModelDb.All.OfType<EnchantmentModel>().Concat(ModelDb.DebugEnchantments).Distinct();

    public static IEnumerable<AfflictionModel> AllAfflictions() =>
        ModelDb.All.OfType<AfflictionModel>().Concat(ModelDb.DebugAfflictions).Distinct();

    public static IEnumerable<OrbModel> AllOrbs() =>
        ModelDb.All.OfType<OrbModel>().Concat(ModelDb.Orbs).Distinct();

    public static IEnumerable<CharacterModel> AllCharacters() =>
        ModelDb.All.OfType<CharacterModel>().Concat(ModelDb.AllCharacters).Distinct();

    public static IEnumerable<ModifierModel> AllModifiers() =>
        ModelDb.All.OfType<ModifierModel>()
            .Concat(ModelDb.GoodModifiers)
            .Concat(ModelDb.BadModifiers)
            .Distinct();

    public static IEnumerable<EventModel> AllEvents() =>
        ModelDb.All.OfType<EventModel>()
            .Concat(ModelDb.AllEvents)
            .Where(static e => e is not AncientEventModel)
            .Distinct();

    public static IEnumerable<AncientEventModel> AllAncients() =>
        ModelDb.All.OfType<AncientEventModel>().Concat(ModelDb.AllAncients).Distinct();

    public static IEnumerable<ActModel> AllActs() =>
        ModelDb.All.OfType<ActModel>().Concat(ModelDb.Acts).Distinct();

    public static IEnumerable<EncounterModel> AllEncounters() =>
        ModelDb.All.OfType<EncounterModel>().Concat(ModelDb.AllEncounters).Distinct();

    public static IEnumerable<MonsterModel> AllMonsters() =>
        ModelDb.All.OfType<MonsterModel>().Concat(ModelDb.Monsters).Distinct();

    public static CardModel? FindCard(string idOrEntry) => FindModel(AllCards(), idOrEntry);

    public static RelicModel? FindRelic(string idOrEntry) => FindModel(AllRelics(), idOrEntry);

    public static PotionModel? FindPotion(string idOrEntry) => FindModel(AllPotions(), idOrEntry);

    public static PowerModel? FindPower(string idOrEntry) => FindModel(AllPowers(), idOrEntry);

    public static CharacterModel? FindCharacter(string idOrEntry) => FindModel(AllCharacters(), idOrEntry);

    public static ModifierModel? FindModifier(string idOrEntry) => FindModel(AllModifiers(), idOrEntry);

    public static MonsterModel? FindMonster(string idOrEntry) => FindModel(AllMonsters(), idOrEntry);

    public static T? FindModel<T>(IEnumerable<T> source, string? key) where T : AbstractModel
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        string trimmed = key.Trim();
        T? exactId = null;
        T? exactEntry = null;

        foreach (T model in source)
        {
            if (string.Equals(model.Id.ToString(), trimmed, StringComparison.OrdinalIgnoreCase))
            {
                exactId = model;
                break;
            }
            if (exactEntry == null && string.Equals(model.Id.Entry, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                exactEntry = model;
            }
        }

        return exactId ?? exactEntry;
    }

    public static bool MatchesIdOrQuery(AbstractModel model, string? idFilter, string? queryFilter, Func<string>? titleGetter = null)
    {
        if (!string.IsNullOrWhiteSpace(idFilter))
        {
            string target = idFilter.Trim();
            return string.Equals(model.Id.ToString(), target, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(model.Id.Entry, target, StringComparison.OrdinalIgnoreCase);
        }

        if (string.IsNullOrWhiteSpace(queryFilter))
        {
            return true;
        }

        string q = queryFilter.Trim();
        if (model.Id.Entry.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            model.Id.ToString().Contains(q, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (titleGetter != null)
        {
            try
            {
                string title = titleGetter();
                return title.Contains(q, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        return false;
    }
}
