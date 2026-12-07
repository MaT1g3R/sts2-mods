using System.Collections.Generic;
using System.Text.Json.Serialization;
using Sts2McpBridge.Verify;

namespace Sts2McpBridge.Ipc;

public sealed class ConsoleExecParams
{
    [JsonPropertyName("command")]
    public string Command { get; set; } = string.Empty;

    [JsonPropertyName("await_task")]
    public bool AwaitTask { get; set; } = true;

    [JsonPropertyName("timeout_ms")]
    public int TimeoutMs { get; set; } = 10000;
}

public sealed class ConsoleCompleteParams
{
    [JsonPropertyName("partial_input")]
    public string PartialInput { get; set; } = string.Empty;
}

public sealed class SetupScenarioParams
{
    [JsonPropertyName("character")]
    public string Character { get; set; } = string.Empty;

    [JsonPropertyName("mode")]
    public string? Mode { get; set; }

    [JsonPropertyName("ascension")]
    public int? Ascension { get; set; }

    [JsonPropertyName("seed")]
    public string? Seed { get; set; }

    [JsonPropertyName("modifiers")]
    public List<string>? Modifiers { get; set; }

    [JsonPropertyName("fast_mode")]
    public string? FastMode { get; set; }

    [JsonPropertyName("unlock_all")]
    public bool UnlockAll { get; set; }

    [JsonPropertyName("relics")]
    public List<string>? Relics { get; set; }

    [JsonPropertyName("deck_add")]
    public List<string>? DeckAdd { get; set; }

    [JsonPropertyName("potions")]
    public List<string>? Potions { get; set; }

    [JsonPropertyName("gold")]
    public int? Gold { get; set; }

    [JsonPropertyName("hp")]
    public int? Hp { get; set; }

    [JsonPropertyName("encounter_or_event")]
    public string? EncounterOrEvent { get; set; }

    [JsonPropertyName("wait_for_idle")]
    public bool WaitForIdle { get; set; } = true;

    [JsonPropertyName("timeout_ms")]
    public int TimeoutMs { get; set; } = 20000;

    [JsonPropertyName("include_state")]
    public bool IncludeState { get; set; } = true;
}

public sealed class ModifyPlayerParams
{
    [JsonPropertyName("gold_delta")]
    public int? GoldDelta { get; set; }

    [JsonPropertyName("set_gold")]
    public int? SetGold { get; set; }

    [JsonPropertyName("hp")]
    public int? Hp { get; set; }

    [JsonPropertyName("max_hp")]
    public int? MaxHp { get; set; }

    [JsonPropertyName("heal")]
    public int? Heal { get; set; }

    [JsonPropertyName("damage")]
    public int? Damage { get; set; }

    [JsonPropertyName("block")]
    public int? Block { get; set; }

    [JsonPropertyName("energy")]
    public int? Energy { get; set; }

    [JsonPropertyName("stars")]
    public int? Stars { get; set; }

    [JsonPropertyName("god_mode")]
    public bool? GodMode { get; set; }

    [JsonPropertyName("wait_for_idle")]
    public bool WaitForIdle { get; set; } = true;

    [JsonPropertyName("timeout_ms")]
    public int TimeoutMs { get; set; } = 10000;

    [JsonPropertyName("include_state")]
    public bool IncludeState { get; set; } = true;
}

public sealed class ModifyCardsParams
{
    [JsonPropertyName("action")]
    public string Action { get; set; } = string.Empty;

    [JsonPropertyName("card_id")]
    public string? CardId { get; set; }

    [JsonPropertyName("pile")]
    public string? Pile { get; set; }

    [JsonPropertyName("card_index")]
    public int? CardIndex { get; set; }

    [JsonPropertyName("upgraded")]
    public bool? Upgraded { get; set; }

    [JsonPropertyName("target_card_id")]
    public string? TargetCardId { get; set; }

    [JsonPropertyName("enchantment")]
    public string? Enchantment { get; set; }

    [JsonPropertyName("enchantment_amount")]
    public int? EnchantmentAmount { get; set; }

    [JsonPropertyName("affliction")]
    public string? Affliction { get; set; }

    [JsonPropertyName("affliction_amount")]
    public int? AfflictionAmount { get; set; }

    [JsonPropertyName("count")]
    public int? Count { get; set; }

    [JsonPropertyName("wait_for_idle")]
    public bool WaitForIdle { get; set; } = true;

    [JsonPropertyName("timeout_ms")]
    public int TimeoutMs { get; set; } = 10000;

    [JsonPropertyName("include_state")]
    public bool IncludeState { get; set; } = true;
}

public sealed class ModifyRelicsPotionsParams
{
    [JsonPropertyName("action")]
    public string Action { get; set; } = string.Empty;

    [JsonPropertyName("model_id")]
    public string? ModelId { get; set; }

    [JsonPropertyName("slot")]
    public int? Slot { get; set; }

    [JsonPropertyName("wait_for_idle")]
    public bool WaitForIdle { get; set; } = true;

    [JsonPropertyName("timeout_ms")]
    public int TimeoutMs { get; set; } = 10000;

    [JsonPropertyName("include_state")]
    public bool IncludeState { get; set; } = true;
}

public sealed class ModifyPowersParams
{
    [JsonPropertyName("target_creature_id")]
    public uint? TargetCreatureId { get; set; }

    [JsonPropertyName("power_id")]
    public string PowerId { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public int Amount { get; set; }

    [JsonPropertyName("action")]
    public string? Action { get; set; }

    [JsonPropertyName("wait_for_idle")]
    public bool WaitForIdle { get; set; } = true;

    [JsonPropertyName("timeout_ms")]
    public int TimeoutMs { get; set; } = 10000;

    [JsonPropertyName("include_state")]
    public bool IncludeState { get; set; } = true;
}

public sealed class JumpParams
{
    [JsonPropertyName("target_type")]
    public string TargetType { get; set; } = string.Empty;

    [JsonPropertyName("target_id")]
    public string TargetId { get; set; } = string.Empty;

    [JsonPropertyName("x")]
    public int? X { get; set; }

    [JsonPropertyName("y")]
    public int? Y { get; set; }

    [JsonPropertyName("ancient_choice")]
    public string? AncientChoice { get; set; }

    [JsonPropertyName("rng_seed")]
    public ulong? RngSeed { get; set; }

    [JsonPropertyName("wait_for_idle")]
    public bool WaitForIdle { get; set; } = true;

    [JsonPropertyName("timeout_ms")]
    public int TimeoutMs { get; set; } = 10000;

    [JsonPropertyName("include_state")]
    public bool IncludeState { get; set; } = true;
}

public sealed class CombatControlParams
{
    [JsonPropertyName("action")]
    public string Action { get; set; } = string.Empty;

    [JsonPropertyName("creature_id")]
    public uint? CreatureId { get; set; }

    [JsonPropertyName("wait_for_idle")]
    public bool WaitForIdle { get; set; } = true;

    [JsonPropertyName("timeout_ms")]
    public int TimeoutMs { get; set; } = 10000;

    [JsonPropertyName("include_state")]
    public bool IncludeState { get; set; } = true;
}

public sealed class SetSpeedParams
{
    [JsonPropertyName("fast_mode")]
    public string FastMode { get; set; } = string.Empty;
}

public sealed class UnlockProgressParams
{
    [JsonPropertyName("scope")]
    public string Scope { get; set; } = "all";
}

public sealed class SnapshotNameParams
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("wait_for_idle")]
    public bool WaitForIdle { get; set; } = true;

    [JsonPropertyName("timeout_ms")]
    public int TimeoutMs { get; set; } = 15000;

    [JsonPropertyName("include_state")]
    public bool IncludeState { get; set; } = true;
}

public sealed class InspectSceneTreeParams
{
    [JsonPropertyName("root_path")]
    public string? RootPath { get; set; }

    [JsonPropertyName("type_filter")]
    public string? TypeFilter { get; set; }

    [JsonPropertyName("name_filter")]
    public string? NameFilter { get; set; }

    [JsonPropertyName("max_depth")]
    public int? MaxDepth { get; set; }

    [JsonPropertyName("include_rects")]
    public bool? IncludeRects { get; set; }

    [JsonPropertyName("include_text")]
    public bool IncludeText { get; set; } = true;

    [JsonPropertyName("max_nodes")]
    public int? MaxNodes { get; set; }

    [JsonPropertyName("detail")]
    public string? Detail { get; set; }
}

public sealed class ReadNodePropertyParams
{
    [JsonPropertyName("node_path")]
    public string NodePath { get; set; } = string.Empty;

    [JsonPropertyName("member_names")]
    public List<string> MemberNames { get; set; } = [];
}

public sealed class UiPositionParams
{
    [JsonPropertyName("x")]
    public float X { get; set; }

    [JsonPropertyName("y")]
    public float Y { get; set; }
}

public sealed class UiInteractParams
{
    [JsonPropertyName("action")]
    public string Action { get; set; } = string.Empty;

    [JsonPropertyName("node_path")]
    public string? NodePath { get; set; }

    [JsonPropertyName("position")]
    public UiPositionParams? Position { get; set; }

    [JsonPropertyName("text")]
    public string? Text { get; set; }

    [JsonPropertyName("submit")]
    public bool? Submit { get; set; }

    [JsonPropertyName("key")]
    public string? Key { get; set; }

    [JsonPropertyName("modifiers")]
    public List<string>? Modifiers { get; set; }

    [JsonPropertyName("delta_y")]
    public int? DeltaY { get; set; }

    [JsonPropertyName("file_paths")]
    public List<string>? FilePaths { get; set; }

    [JsonPropertyName("wait_for_idle")]
    public bool WaitForIdle { get; set; } = true;

    [JsonPropertyName("timeout_ms")]
    public int TimeoutMs { get; set; } = 10000;

    [JsonPropertyName("include_state")]
    public bool IncludeState { get; set; } = true;
}

public sealed class InspectHarmonyPatchesParams
{
    [JsonPropertyName("type_filter")]
    public string? TypeFilter { get; set; }

    [JsonPropertyName("owner_filter")]
    public string? OwnerFilter { get; set; }
}

public sealed class HotReloadParams
{
    [JsonPropertyName("mod_id")]
    public string? ModId { get; set; }

    [JsonPropertyName("wait_for_generation")]
    public bool WaitForGeneration { get; set; } = true;

    [JsonPropertyName("timeout_ms")]
    public int TimeoutMs { get; set; } = 5000;
}

public sealed class EventTraceParams
{
    [JsonPropertyName("action")]
    public string Action { get; set; } = "poll";

    [JsonPropertyName("filters")]
    public List<string>? Filters { get; set; }
}

public sealed class AssertInvariantsParams
{
    [JsonPropertyName("check_screen_invariants")]
    public bool CheckScreenInvariants { get; set; } = true;

    [JsonPropertyName("since_bridge_error_seq")]
    public long? SinceBridgeErrorSeq { get; set; }
}

public sealed class ReadBridgeErrorsParams
{
    [JsonPropertyName("since_seq")]
    public long? SinceSeq { get; set; }

    [JsonPropertyName("min_level")]
    public string? MinLevel { get; set; }

    [JsonPropertyName("max_entries")]
    public int MaxEntries { get; set; } = 200;
}
