using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Sts2McpBridge.Ipc;

public sealed record WaitForStateParams
{
    [JsonPropertyName("until")]
    public string? Until { get; init; }

    [JsonPropertyName("phases")]
    public IReadOnlyList<string>? Phases { get; init; }

    [JsonPropertyName("timeout_ms")]
    public int TimeoutMs { get; init; } = 15000;
}

public sealed record CombatPilesParams
{
    [JsonPropertyName("pile")]
    public string? Pile { get; init; }
}

public sealed record HoverTipsParams
{
    [JsonPropertyName("card_ids")]
    public IReadOnlyList<string>? CardIds { get; init; }

    [JsonPropertyName("relic_ids")]
    public IReadOnlyList<string>? RelicIds { get; init; }

    [JsonPropertyName("potion_ids")]
    public IReadOnlyList<string>? PotionIds { get; init; }

    [JsonPropertyName("power_ids")]
    public IReadOnlyList<string>? PowerIds { get; init; }

    [JsonPropertyName("keywords")]
    public IReadOnlyList<string>? Keywords { get; init; }
}

public sealed record ScreenshotParams
{
    [JsonPropertyName("node_path")]
    public string? NodePath { get; init; }
}

public sealed record CatalogueRequestParams
{
    [JsonPropertyName("category")]
    public string Category { get; init; } = string.Empty;

    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("query")]
    public string? Query { get; init; }

    [JsonPropertyName("include_upgraded")]
    public bool IncludeUpgraded { get; init; }

    [JsonPropertyName("limit")]
    public int Limit { get; init; } = 100;

    [JsonPropertyName("detail")]
    public string? Detail { get; init; }
}

public sealed record ActsRequestParams
{
    [JsonPropertyName("act_id")]
    public string? ActId { get; init; }

    [JsonPropertyName("encounter_id")]
    public string? EncounterId { get; init; }
}

public sealed record MonsterMovesetRequestParams
{
    [JsonPropertyName("monster_id")]
    public string MonsterId { get; init; } = string.Empty;
}

public sealed record PreviewCombatRequestParams
{
    [JsonPropertyName("card_instance_id")]
    public int? CardInstanceId { get; init; }

    [JsonPropertyName("card_id")]
    public string? CardId { get; init; }

    [JsonPropertyName("upgraded")]
    public bool Upgraded { get; init; }

    [JsonPropertyName("target_combat_id")]
    public uint? TargetCombatId { get; init; }

    [JsonPropertyName("dealer_combat_id")]
    public uint? DealerCombatId { get; init; }

    [JsonPropertyName("base_damage")]
    public decimal? BaseDamage { get; init; }

    [JsonPropertyName("base_block")]
    public decimal? BaseBlock { get; init; }

    [JsonPropertyName("base_hp_loss")]
    public decimal? BaseHpLoss { get; init; }

    [JsonPropertyName("value_prop")]
    public string? ValueProp { get; init; }
}

public record ActionWaitParams
{
    [JsonPropertyName("wait_for_idle")]
    public bool WaitForIdle { get; init; } = true;

    [JsonPropertyName("timeout_ms")]
    public int TimeoutMs { get; init; } = 15000;

    [JsonPropertyName("include_state")]
    public bool IncludeState { get; init; } = true;
}

public sealed record RespondModalParams : ActionWaitParams
{
    [JsonPropertyName("action")]
    public string Action { get; init; } = "confirm";
}

public sealed record StartRunRequestParams : ActionWaitParams
{
    [JsonPropertyName("mode")]
    public string Mode { get; init; } = "standard";

    [JsonPropertyName("character")]
    public string? Character { get; init; }

    [JsonPropertyName("rotating_character")]
    public bool? RotatingCharacter { get; init; }

    [JsonPropertyName("ascension")]
    public int? Ascension { get; init; }

    [JsonPropertyName("seed")]
    public string? Seed { get; init; }

    [JsonPropertyName("modifiers")]
    public IReadOnlyList<string>? Modifiers { get; init; }

    [JsonPropertyName("custom_base_mode")]
    public string? CustomBaseMode { get; init; }
}

public sealed record NavigateMenuParams : ActionWaitParams
{
    [JsonPropertyName("target")]
    public string Target { get; init; } = string.Empty;
}

public sealed record PlayCardParams : ActionWaitParams
{
    [JsonPropertyName("card_instance_id")]
    public int? CardInstanceId { get; init; }

    [JsonPropertyName("hand_index")]
    public int? HandIndex { get; init; }

    [JsonPropertyName("target_combat_id")]
    public uint? TargetCombatId { get; init; }
}

public sealed record UsePotionParams : ActionWaitParams
{
    [JsonPropertyName("slot_index")]
    public int SlotIndex { get; init; }

    [JsonPropertyName("target_combat_id")]
    public uint? TargetCombatId { get; init; }
}

public sealed record DiscardPotionParams : ActionWaitParams
{
    [JsonPropertyName("slot_index")]
    public int SlotIndex { get; init; }
}

public sealed record ChooseCombatOptionParams : ActionWaitParams
{
    [JsonPropertyName("option_index")]
    public int? OptionIndex { get; init; }

    [JsonPropertyName("card_id")]
    public string? CardId { get; init; }

    [JsonPropertyName("skip")]
    public bool Skip { get; init; }
}

public sealed record MultiCardSelectParams : ActionWaitParams
{
    [JsonPropertyName("card_indices")]
    public IReadOnlyList<int>? CardIndices { get; init; }

    [JsonPropertyName("card_instance_ids")]
    public IReadOnlyList<int>? CardInstanceIds { get; init; }

    [JsonPropertyName("confirm")]
    public bool Confirm { get; init; } = true;
}

public sealed record ChooseMapNodeParams : ActionWaitParams
{
    [JsonPropertyName("row")]
    public int Row { get; init; }

    [JsonPropertyName("col")]
    public int Col { get; init; }
}

public sealed record ChooseEventOptionParams : ActionWaitParams
{
    [JsonPropertyName("action")]
    public string? Action { get; init; }

    [JsonPropertyName("option_index")]
    public int? OptionIndex { get; init; }
}

public sealed record CrystalSphereActionParams : ActionWaitParams
{
    [JsonPropertyName("action")]
    public string Action { get; init; } = "click_cell";

    [JsonPropertyName("tool")]
    public string? Tool { get; init; }

    [JsonPropertyName("x")]
    public int? X { get; init; }

    [JsonPropertyName("y")]
    public int? Y { get; init; }
}

public sealed record ShopActionParams : ActionWaitParams
{
    [JsonPropertyName("action")]
    public string Action { get; init; } = "buy";

    [JsonPropertyName("slot_index")]
    public int? SlotIndex { get; init; }
}

public sealed record RestSiteActionParams : ActionWaitParams
{
    [JsonPropertyName("action")]
    public string Action { get; init; } = "choose";

    [JsonPropertyName("option_id")]
    public string? OptionId { get; init; }

    [JsonPropertyName("option_index")]
    public int? OptionIndex { get; init; }
}

public sealed record TreasureActionParams : ActionWaitParams
{
    [JsonPropertyName("action")]
    public string Action { get; init; } = "open_chest";

    [JsonPropertyName("relic_index")]
    public int? RelicIndex { get; init; }
}

public sealed record ClaimRewardParams : ActionWaitParams
{
    [JsonPropertyName("reward_index")]
    public int? RewardIndex { get; init; }

    [JsonPropertyName("linked_option_index")]
    public int? LinkedOptionIndex { get; init; }
}

public sealed record SelectOverlayChoiceParams : ActionWaitParams
{
    [JsonPropertyName("action")]
    public string Action { get; init; } = "select";

    [JsonPropertyName("index")]
    public int? Index { get; init; }

    [JsonPropertyName("indices")]
    public IReadOnlyList<int>? Indices { get; init; }

    [JsonPropertyName("card_instance_ids")]
    public IReadOnlyList<int>? CardInstanceIds { get; init; }

    [JsonPropertyName("bundle_index")]
    public int? BundleIndex { get; init; }

    [JsonPropertyName("relic_index")]
    public int? RelicIndex { get; init; }

    [JsonPropertyName("alternative_index")]
    public int? AlternativeIndex { get; init; }
}
