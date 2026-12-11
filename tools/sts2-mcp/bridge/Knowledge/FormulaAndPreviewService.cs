using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace Sts2McpBridge.Knowledge;

public sealed record FormulaPipelineDto(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("source_hook")] string SourceHook,
    [property: JsonPropertyName("stages")] IReadOnlyList<string> Stages,
    [property: JsonPropertyName("notes")] string Notes);

public sealed record GameFormulasResult(
    [property: JsonPropertyName("damage")] FormulaPipelineDto Damage,
    [property: JsonPropertyName("block")] FormulaPipelineDto Block,
    [property: JsonPropertyName("hp_lost")] FormulaPipelineDto HpLost,
    [property: JsonPropertyName("energy_cost")] FormulaPipelineDto EnergyCost);

public sealed record PreviewCalculationParams(
    int? CardInstanceId = null,
    string? CardId = null,
    bool Upgraded = false,
    uint? TargetCombatId = null,
    uint? DealerCombatId = null,
    decimal? BaseDamage = null,
    decimal? BaseBlock = null,
    decimal? BaseHpLoss = null,
    string? ValueProp = null);

public sealed record ModifierStepDto(
    [property: JsonPropertyName("stage")] string Stage,
    [property: JsonPropertyName("model_id")] string ModelId,
    [property: JsonPropertyName("delta")] decimal Delta,
    [property: JsonPropertyName("multiplier")] decimal? Multiplier,
    [property: JsonPropertyName("value_after")] decimal ValueAfter);

public sealed record CombatCalculationPreviewResult(
    [property: JsonPropertyName("in_combat")] bool InCombat,
    [property: JsonPropertyName("card_id")] string? CardId,
    [property: JsonPropertyName("dealer_combat_id")] uint? DealerCombatId,
    [property: JsonPropertyName("target_combat_id")] uint? TargetCombatId,
    [property: JsonPropertyName("damage")] CalculationBreakdownDto? Damage,
    [property: JsonPropertyName("block")] CalculationBreakdownDto? Block,
    [property: JsonPropertyName("hp_loss")] CalculationBreakdownDto? HpLoss,
    [property: JsonPropertyName("energy_cost")] EnergyCostPreviewDto? EnergyCost);

public sealed record CalculationBreakdownDto(
    [property: JsonPropertyName("base_value")] decimal BaseValue,
    [property: JsonPropertyName("authoritative_value")] decimal AuthoritativeValue,
    [property: JsonPropertyName("truncated_int")] int TruncatedInt,
    [property: JsonPropertyName("modifiers")] IReadOnlyList<string> Modifiers,
    [property: JsonPropertyName("steps")] IReadOnlyList<ModifierStepDto> Steps);

public sealed record EnergyCostPreviewDto(
    [property: JsonPropertyName("base_cost")] int BaseCost,
    [property: JsonPropertyName("modified_cost")] int ModifiedCost,
    [property: JsonPropertyName("costs_x")] bool CostsX);

public static class FormulaAndPreviewService
{
    public static GameFormulasResult GetFormulas()
    {
        return new GameFormulasResult(
            Damage: new FormulaPipelineDto(
                Name: "Damage Calculation",
                SourceHook: "Hook.ModifyDamage",
                Stages: new[]
                {
                    "1. Card Enchantment additive (EnchantmentModel.EnchantDamageAdditive(damage, props))",
                    "2. Card Enchantment multiplicative (EnchantmentModel.EnchantDamageMultiplicative(damage, props))",
                    "3. Run/Combat hook listeners ModifyDamageAdditive(target, current, props, dealer, cardSource, cardPlay)",
                    "4. Run/Combat hook listeners ModifyDamageMultiplicative(target, current, props, dealer, cardSource, cardPlay)",
                    "5. Run/Combat hook listeners ModifyDamageMultiplicativeLate(target, current, props, dealer, cardSource, cardPlay)",
                    "6. Run/Combat hook listeners ModifyDamageCap(target, props, dealer, cardSource, cardPlay) (minimum cap wins)",
                    "7. Clamp floor: Math.Max(0m, result)"
                },
                Notes: "For ValueProp.Move attacks, Strength adds in ModifyDamageAdditive; Vulnerable & Weak multiply in ModifyDamageMultiplicative."),
            Block: new FormulaPipelineDto(
                Name: "Block Calculation",
                SourceHook: "Hook.ModifyBlock",
                Stages: new[]
                {
                    "1. Card Enchantment additive (EnchantmentModel.EnchantBlockAdditive(block))",
                    "2. Card Enchantment multiplicative (EnchantmentModel.EnchantBlockMultiplicative(block))",
                    "3. Combat hook listeners ModifyBlockAdditive(target, current, props, cardSource, cardPlay)",
                    "4. Combat hook listeners ModifyBlockMultiplicative(target, current, props, cardSource, cardPlay)",
                    "5. Clamp floor: Math.Max(0m, result)"
                },
                Notes: "Dexterity modifies additive block; Frail applies multiplicative reduction (0.75) for card-sourced ValueProp.Move block."),
            HpLost: new FormulaPipelineDto(
                Name: "HP Loss Calculation",
                SourceHook: "Hook.ModifyHpLost",
                Stages: new[]
                {
                    "1. HpLossHookPhase.BeforeOsty: ModifyHpLostBeforeOsty then ModifyHpLostBeforeOstyLate",
                    "2. HpLossHookPhase.AfterOsty: ModifyHpLostAfterOsty then ModifyHpLostAfterOstyLate"
                },
                Notes: "Block absorption happens prior to AfterOsty when ValueProp does not include Unblockable."),
            EnergyCost: new FormulaPipelineDto(
                Name: "In-Combat Energy Cost",
                SourceHook: "Hook.ModifyEnergyCostInCombat",
                Stages: new[]
                {
                    "1. If originalCost < 0 (e.g. Unplayable/X), return unchanged",
                    "2. Combat hook listeners TryModifyEnergyCostInCombat(card, current, out current)",
                    "3. Combat hook listeners TryModifyEnergyCostInCombatLate(card, current, out current)"
                },
                Notes: "Reads live combat modifiers non-destructively."));
    }

    public static CombatCalculationPreviewResult PreviewCombatCalculation(PreviewCalculationParams p)
    {
        CombatState? combatState = CombatManager.Instance?.DebugOnlyGetState();
        RunState? runState = RunManager.Instance?.DebugOnlyGetState();
        Player? me = combatState != null ? LocalContext.GetMe(combatState) : null;
        if (combatState == null || runState == null || me == null || !(CombatManager.Instance?.IsInProgress ?? false))
        {
            return new CombatCalculationPreviewResult(false, p.CardId, null, null, null, null, null, null);
        }

        CardModel? card = ResolveCard(me, p);
        Creature dealer = p.DealerCombatId.HasValue
            ? combatState.GetCreature(p.DealerCombatId.Value) ?? me.Creature
            : me.Creature;
        Creature? target = p.TargetCombatId.HasValue
            ? combatState.GetCreature(p.TargetCombatId.Value)
            : combatState.HittableEnemies.FirstOrDefault();

        ValueProp props = ParseValueProp(p.ValueProp);

        decimal? rawDamage = p.BaseDamage ?? (card != null && card.DynamicVars.ContainsKey("Damage") ? card.DynamicVars["Damage"].BaseValue : null);
        decimal? rawBlock = p.BaseBlock ?? (card != null && card.DynamicVars.ContainsKey("Block") ? card.DynamicVars["Block"].BaseValue : null);

        CalculationBreakdownDto? damageBreakdown = rawDamage.HasValue
            ? ComputeDamageBreakdown(runState, combatState, target, dealer, rawDamage.Value, props, card)
            : null;

        CalculationBreakdownDto? blockBreakdown = rawBlock.HasValue
            ? ComputeBlockBreakdown(combatState, dealer, rawBlock.Value, props, card)
            : null;

        CalculationBreakdownDto? hpLossBreakdown = p.BaseHpLoss.HasValue && target != null
            ? ComputeHpLossBreakdown(runState, combatState, target, p.BaseHpLoss.Value, props, dealer, card)
            : null;

        EnergyCostPreviewDto? energyPreview = null;
        if (card != null)
        {
            int baseCost = card.EnergyCost.GetResolved();
            decimal modifiedCost = Hook.ModifyEnergyCostInCombat(combatState, card, baseCost);
            energyPreview = new EnergyCostPreviewDto(baseCost, (int)modifiedCost, card.EnergyCost.CostsX);
        }

        return new CombatCalculationPreviewResult(
            InCombat: true,
            CardId: card?.Id.ToString() ?? p.CardId,
            DealerCombatId: dealer.CombatId,
            TargetCombatId: target?.CombatId,
            Damage: damageBreakdown,
            Block: blockBreakdown,
            HpLoss: hpLossBreakdown,
            EnergyCost: energyPreview);
    }

    private static CardModel? ResolveCard(Player me, PreviewCalculationParams p)
    {
        if (p.CardInstanceId.HasValue && me.PlayerCombatState != null)
        {
            CardModel? match = me.PlayerCombatState.AllCards
                .FirstOrDefault(c => c.GetHashCode() == p.CardInstanceId.Value);
            if (match != null)
            {
                return match;
            }
        }

        if (!string.IsNullOrWhiteSpace(p.CardId))
        {
            CardModel? canonical = ModelLookupHelper.FindCard(p.CardId);
            if (canonical != null)
            {
                CardModel clone = canonical.ToMutable();
                clone.Owner = me;
                if (p.Upgraded && clone.MaxUpgradeLevel > 0)
                {
                    clone.UpgradeInternal();
                }
                return clone;
            }
        }

        return null;
    }

    private static CalculationBreakdownDto ComputeDamageBreakdown(
        IRunState runState,
        ICombatState combatState,
        Creature? target,
        Creature dealer,
        decimal baseDamage,
        ValueProp props,
        CardModel? card)
    {
        decimal authoritative = Hook.ModifyDamage(
            runState,
            combatState,
            target,
            dealer,
            baseDamage,
            props,
            card,
            null,
            ModifyDamageHookType.All,
            CardPreviewMode.None,
            out IEnumerable<AbstractModel> modifiers);

        List<ModifierStepDto> steps = new List<ModifierStepDto>();
        decimal val = baseDamage;

        if (card?.Enchantment != null)
        {
            decimal add = card.Enchantment.EnchantDamageAdditive(val, props);
            if (add != 0m)
            {
                val += add;
                steps.Add(new ModifierStepDto("enchantment_additive", card.Enchantment.Id.ToString(), add, null, val));
            }
            decimal mult = card.Enchantment.EnchantDamageMultiplicative(val, props);
            if (mult != 1m)
            {
                val *= mult;
                steps.Add(new ModifierStepDto("enchantment_multiplicative", card.Enchantment.Id.ToString(), 0m, mult, val));
            }
        }

        foreach (AbstractModel item in runState.IterateHookListeners(combatState))
        {
            decimal d = item.ModifyDamageAdditive(target, val, props, dealer, card, null);
            if (d != 0m)
            {
                val += d;
                steps.Add(new ModifierStepDto("additive", item.Id.ToString(), d, null, val));
            }
        }

        foreach (AbstractModel item in runState.IterateHookListeners(combatState))
        {
            decimal m = item.ModifyDamageMultiplicative(target, val, props, dealer, card, null);
            if (m != 1m)
            {
                val *= m;
                steps.Add(new ModifierStepDto("multiplicative", item.Id.ToString(), 0m, m, val));
            }
        }

        foreach (AbstractModel item in runState.IterateHookListeners(combatState))
        {
            decimal m = item.ModifyDamageMultiplicativeLate(target, val, props, dealer, card, null);
            if (m != 1m)
            {
                val *= m;
                steps.Add(new ModifierStepDto("multiplicative_late", item.Id.ToString(), 0m, m, val));
            }
        }

        decimal capMin = decimal.MaxValue;
        foreach (AbstractModel item in runState.IterateHookListeners(combatState))
        {
            decimal cap = item.ModifyDamageCap(target, props, dealer, card, null);
            if (cap < capMin)
            {
                capMin = cap;
                if (val > cap)
                {
                    val = cap;
                    steps.Add(new ModifierStepDto("cap", item.Id.ToString(), 0m, null, val));
                }
            }
        }

        return new CalculationBreakdownDto(
            BaseValue: baseDamage,
            AuthoritativeValue: authoritative,
            TruncatedInt: (int)authoritative,
            Modifiers: modifiers.Select(static m => m.Id.ToString()).Distinct().ToArray(),
            Steps: steps);
    }

    private static CalculationBreakdownDto ComputeBlockBreakdown(
        ICombatState combatState,
        Creature target,
        decimal baseBlock,
        ValueProp props,
        CardModel? card)
    {
        decimal authoritative = Hook.ModifyBlock(combatState, target, baseBlock, props, card, null, out IEnumerable<AbstractModel> modifiers);
        List<ModifierStepDto> steps = new List<ModifierStepDto>();
        decimal val = baseBlock;

        if (card?.Enchantment != null)
        {
            decimal add = card.Enchantment.EnchantBlockAdditive(val);
            if (add != 0m)
            {
                val += add;
                steps.Add(new ModifierStepDto("enchantment_additive", card.Enchantment.Id.ToString(), add, null, val));
            }
            decimal mult = card.Enchantment.EnchantBlockMultiplicative(val);
            if (mult != 1m)
            {
                val *= mult;
                steps.Add(new ModifierStepDto("enchantment_multiplicative", card.Enchantment.Id.ToString(), 0m, mult, val));
            }
        }

        foreach (AbstractModel item in combatState.IterateHookListeners())
        {
            decimal d = item.ModifyBlockAdditive(target, val, props, card, null);
            if (d != 0m)
            {
                val += d;
                steps.Add(new ModifierStepDto("additive", item.Id.ToString(), d, null, val));
            }
        }

        foreach (AbstractModel item in combatState.IterateHookListeners())
        {
            decimal m = item.ModifyBlockMultiplicative(target, val, props, card, null);
            if (m != 1m)
            {
                val *= m;
                steps.Add(new ModifierStepDto("multiplicative", item.Id.ToString(), 0m, m, val));
            }
        }

        return new CalculationBreakdownDto(
            BaseValue: baseBlock,
            AuthoritativeValue: authoritative,
            TruncatedInt: (int)authoritative,
            Modifiers: modifiers.Select(static m => m.Id.ToString()).Distinct().ToArray(),
            Steps: steps);
    }

    private static CalculationBreakdownDto ComputeHpLossBreakdown(
        IRunState runState,
        ICombatState combatState,
        Creature target,
        decimal baseHpLoss,
        ValueProp props,
        Creature dealer,
        CardModel? card)
    {
        decimal authoritative = Hook.ModifyHpLost(
            runState,
            combatState,
            target,
            baseHpLoss,
            props,
            dealer,
            card,
            DamagePreviewTiming.Immediate,
            HpLossHookPhase.All,
            out IEnumerable<AbstractModel> modifiers);

        List<ModifierStepDto> steps = new List<ModifierStepDto>();
        decimal val = baseHpLoss;

        void TracePhase(string stage, Func<AbstractModel, decimal, decimal> hook)
        {
            foreach (AbstractModel item in runState.IterateHookListeners(combatState))
            {
                decimal prev = val;
                val = hook(item, val);
                if (prev != val)
                {
                    steps.Add(new ModifierStepDto(stage, item.Id.ToString(), val - prev, null, val));
                }
            }
        }

        TracePhase("before_osty", (m, v) => m.ModifyHpLostBeforeOsty(target, v, props, dealer, card, DamagePreviewTiming.Immediate));
        TracePhase("before_osty_late", (m, v) => m.ModifyHpLostBeforeOstyLate(target, v, props, dealer, card, DamagePreviewTiming.Immediate));
        TracePhase("after_osty", (m, v) => m.ModifyHpLostAfterOsty(target, v, props, dealer, card, DamagePreviewTiming.Immediate));
        TracePhase("after_osty_late", (m, v) => m.ModifyHpLostAfterOstyLate(target, v, props, dealer, card, DamagePreviewTiming.Immediate));

        return new CalculationBreakdownDto(
            BaseValue: baseHpLoss,
            AuthoritativeValue: authoritative,
            TruncatedInt: (int)authoritative,
            Modifiers: modifiers.Select(static m => m.Id.ToString()).Distinct().ToArray(),
            Steps: steps);
    }

    private static ValueProp ParseValueProp(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return ValueProp.Move;
        }

        ValueProp result = default;
        foreach (string part in raw.Split(',', '|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse(part, ignoreCase: true, out ValueProp parsed))
            {
                result |= parsed;
            }
        }

        return result == default ? ValueProp.Move : result;
    }
}
