using System;
using Sts2McpBridge.Knowledge;
using Xunit;

namespace Sts2McpBridge.Tests;

public sealed class KnowledgeServiceTests
{
    [Fact]
    public void FormulasDescribeExactSts2HookPipelines()
    {
        GameFormulasResult formulas = FormulaAndPreviewService.GetFormulas();

        Assert.Equal("Hook.ModifyDamage", formulas.Damage.SourceHook);
        Assert.Contains(formulas.Damage.Stages, static s => s.Contains("ModifyDamageAdditive"));
        Assert.Contains(formulas.Damage.Stages, static s => s.Contains("ModifyDamageMultiplicativeLate"));
        Assert.Contains(formulas.Damage.Stages, static s => s.Contains("ModifyDamageCap"));

        Assert.Equal("Hook.ModifyBlock", formulas.Block.SourceHook);
        Assert.Contains(formulas.Block.Stages, static s => s.Contains("ModifyBlockAdditive"));
        Assert.Contains(formulas.Block.Stages, static s => s.Contains("ModifyBlockMultiplicative"));

        Assert.Equal("Hook.ModifyHpLost", formulas.HpLost.SourceHook);
        Assert.Contains(formulas.HpLost.Stages, static s => s.Contains("BeforeOsty"));
        Assert.Contains(formulas.HpLost.Stages, static s => s.Contains("AfterOsty"));

        Assert.Equal("Hook.ModifyEnergyCostInCombat", formulas.EnergyCost.SourceHook);
    }

    [Fact]
    public void CatalogueSupportsAllElevenModelDbCategories()
    {
        string[] expected =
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

        Assert.Equal(expected.Length, CatalogueService.SupportedCategories.Count);
        foreach (string cat in expected)
        {
            Assert.Contains(cat, CatalogueService.SupportedCategories);
        }

        Assert.Throws<ArgumentException>(() => CatalogueService.Lookup(new CatalogueQueryParams("unknown_category")));
    }

    [Fact]
    public void MonsterMovesetRequiresNonEmptyMonsterId()
    {
        Assert.Throws<ArgumentException>(() => ActsAndMonstersService.LookupMonsterMoveset(""));
    }
}
