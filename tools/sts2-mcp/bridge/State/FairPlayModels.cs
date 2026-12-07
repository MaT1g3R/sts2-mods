using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Sts2McpBridge.State;

public sealed record FairPlayGameState
{
    [JsonPropertyName("phase")]
    public string Phase { get; init; } = string.Empty;

    [JsonPropertyName("subphase")]
    public string Subphase { get; init; } = string.Empty;

    [JsonPropertyName("screen_name")]
    public string? ScreenName { get; init; }

    [JsonPropertyName("mode")]
    public string Mode { get; init; } = string.Empty;

    [JsonPropertyName("is_quiescent")]
    public bool IsQuiescent { get; init; }

    [JsonPropertyName("is_replay_session")]
    public bool IsReplaySession { get; init; }

    [JsonPropertyName("in_run")]
    public bool InRun { get; init; }

    [JsonPropertyName("game_mode")]
    public string? GameMode { get; init; }

    [JsonPropertyName("ascension")]
    public int? Ascension { get; init; }

    [JsonPropertyName("act_index")]
    public int? ActIndex { get; init; }

    [JsonPropertyName("act_id")]
    public string? ActId { get; init; }

    [JsonPropertyName("act_title")]
    public string? ActTitle { get; init; }

    [JsonPropertyName("act_boss_id")]
    public string? ActBossId { get; init; }

    [JsonPropertyName("act_floor")]
    public int? ActFloor { get; init; }

    [JsonPropertyName("total_floor")]
    public int? TotalFloor { get; init; }

    [JsonPropertyName("modifiers")]
    public IReadOnlyList<string>? Modifiers { get; init; }

    [JsonPropertyName("player")]
    public PlayerSnapshot? Player { get; init; }

    [JsonPropertyName("combat")]
    public CombatSnapshot? Combat { get; init; }

    [JsonPropertyName("combat_choice")]
    public CombatChoiceSnapshot? CombatChoice { get; init; }

    [JsonPropertyName("overlay")]
    public OverlaySnapshot? Overlay { get; init; }

    [JsonPropertyName("modal")]
    public ModalSnapshot? Modal { get; init; }

    [JsonPropertyName("map")]
    public MapResponse? Map { get; init; }

    [JsonPropertyName("event")]
    public EventSnapshot? Event { get; init; }

    [JsonPropertyName("shop")]
    public ShopSnapshot? Shop { get; init; }

    [JsonPropertyName("rest_site")]
    public RestSiteSnapshot? RestSite { get; init; }

    [JsonPropertyName("treasure")]
    public TreasureSnapshot? Treasure { get; init; }

    [JsonPropertyName("submenu")]
    public SubmenuSnapshot? Submenu { get; init; }

    [JsonPropertyName("capstone")]
    public CapstoneSnapshot? Capstone { get; init; }
}

public sealed record PlayerSnapshot(
    [property: JsonPropertyName("character_id")] string CharacterId,
    [property: JsonPropertyName("character_title")] string CharacterTitle,
    [property: JsonPropertyName("hp")] int Hp,
    [property: JsonPropertyName("max_hp")] int MaxHp,
    [property: JsonPropertyName("block")] int Block,
    [property: JsonPropertyName("gold")] int Gold,
    [property: JsonPropertyName("energy")] int? Energy,
    [property: JsonPropertyName("max_energy")] int? MaxEnergy,
    [property: JsonPropertyName("stars")] int? Stars,
    [property: JsonPropertyName("max_potion_slots")] int MaxPotionSlots,
    [property: JsonPropertyName("deck_count")] int DeckCount,
    [property: JsonPropertyName("relics")] IReadOnlyList<RelicSnapshot> Relics,
    [property: JsonPropertyName("potions")] IReadOnlyList<PotionSnapshot?> Potions,
    [property: JsonPropertyName("powers")] IReadOnlyList<PowerSnapshot> Powers,
    [property: JsonPropertyName("orbs")] IReadOnlyList<OrbSnapshot>? Orbs,
    [property: JsonPropertyName("orb_capacity")] int? OrbCapacity);

public sealed record CardSnapshot(
    [property: JsonPropertyName("instance_id")] int InstanceId,
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("entry")] string Entry,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("rarity")] string Rarity,
    [property: JsonPropertyName("target_type")] string TargetType,
    [property: JsonPropertyName("energy_cost")] int EnergyCost,
    [property: JsonPropertyName("costs_x")] bool CostsX,
    [property: JsonPropertyName("star_cost")] int StarCost,
    [property: JsonPropertyName("upgrade_level")] int UpgradeLevel,
    [property: JsonPropertyName("can_play")] bool CanPlay,
    [property: JsonPropertyName("unplayable_reason")] string? UnplayableReason,
    [property: JsonPropertyName("keywords")] IReadOnlyList<string> Keywords,
    [property: JsonPropertyName("enchantment_id")] string? EnchantmentId,
    [property: JsonPropertyName("affliction_id")] string? AfflictionId,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("is_selected")] bool? IsSelected = null);

public sealed record RelicSnapshot(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("entry")] string Entry,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("rarity")] string Rarity,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("counter")] int? Counter,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("hover_tips")] IReadOnlyList<HoverTipSnapshot>? HoverTips = null);

public sealed record PotionSnapshot(
    [property: JsonPropertyName("slot_index")] int SlotIndex,
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("entry")] string Entry,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("rarity")] string Rarity,
    [property: JsonPropertyName("target_type")] string TargetType,
    [property: JsonPropertyName("usage")] string Usage,
    [property: JsonPropertyName("can_use")] bool CanUse,
    [property: JsonPropertyName("description")] string Description);

public sealed record PowerSnapshot(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("entry")] string Entry,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("amount")] int Amount,
    [property: JsonPropertyName("description")] string Description);

public sealed record OrbSnapshot(
    [property: JsonPropertyName("slot_index")] int SlotIndex,
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("entry")] string Entry,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("passive_value")] decimal PassiveValue,
    [property: JsonPropertyName("evoke_value")] decimal EvokeValue,
    [property: JsonPropertyName("description")] string Description);

public sealed record EnemyIntentSnapshot(
    [property: JsonPropertyName("intent_type")] string IntentType,
    [property: JsonPropertyName("is_hidden")] bool IsHidden,
    [property: JsonPropertyName("damage_per_hit")] int? DamagePerHit,
    [property: JsonPropertyName("repeats")] int? Repeats,
    [property: JsonPropertyName("total_damage")] int? TotalDamage,
    [property: JsonPropertyName("label")] string? Label,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("description")] string? Description);

public sealed record EnemySnapshot(
    [property: JsonPropertyName("combat_id")] uint CombatId,
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("monster_id")] string MonsterId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("hp")] int Hp,
    [property: JsonPropertyName("max_hp")] int MaxHp,
    [property: JsonPropertyName("block")] int Block,
    [property: JsonPropertyName("is_alive")] bool IsAlive,
    [property: JsonPropertyName("is_stunned")] bool IsStunned,
    [property: JsonPropertyName("powers")] IReadOnlyList<PowerSnapshot> Powers,
    [property: JsonPropertyName("intents")] IReadOnlyList<EnemyIntentSnapshot> Intents);

public sealed record CombatSnapshot(
    [property: JsonPropertyName("round_number")] int RoundNumber,
    [property: JsonPropertyName("turn_number")] int TurnNumber,
    [property: JsonPropertyName("current_side")] string CurrentSide,
    [property: JsonPropertyName("encounter_id")] string? EncounterId,
    [property: JsonPropertyName("hand")] IReadOnlyList<CardSnapshot> Hand,
    [property: JsonPropertyName("draw_pile_count")] int DrawPileCount,
    [property: JsonPropertyName("draw_pile")] IReadOnlyList<CardSnapshot> DrawPile,
    [property: JsonPropertyName("discard_pile_count")] int DiscardPileCount,
    [property: JsonPropertyName("discard_pile")] IReadOnlyList<CardSnapshot> DiscardPile,
    [property: JsonPropertyName("exhaust_pile_count")] int ExhaustPileCount,
    [property: JsonPropertyName("exhaust_pile")] IReadOnlyList<CardSnapshot> ExhaustPile,
    [property: JsonPropertyName("enemies")] IReadOnlyList<EnemySnapshot> Enemies);

public sealed record CombatChoiceSnapshot(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("prompt")] string? Prompt,
    [property: JsonPropertyName("min_select")] int MinSelect,
    [property: JsonPropertyName("max_select")] int MaxSelect,
    [property: JsonPropertyName("require_manual_confirmation")] bool RequireManualConfirmation,
    [property: JsonPropertyName("can_skip")] bool CanSkip,
    [property: JsonPropertyName("can_confirm")] bool CanConfirm,
    [property: JsonPropertyName("options")] IReadOnlyList<CardSnapshot> Options,
    [property: JsonPropertyName("selected_instance_ids")] IReadOnlyList<int> SelectedInstanceIds);

public sealed record OverlaySnapshot(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("can_proceed")] bool? CanProceed,
    [property: JsonPropertyName("can_skip")] bool? CanSkip,
    [property: JsonPropertyName("can_confirm")] bool? CanConfirm,
    [property: JsonPropertyName("preview_visible")] bool? PreviewVisible,
    [property: JsonPropertyName("min_select")] int? MinSelect,
    [property: JsonPropertyName("max_select")] int? MaxSelect,
    [property: JsonPropertyName("cards")] IReadOnlyList<CardSnapshot>? Cards,
    [property: JsonPropertyName("alternatives")] IReadOnlyList<RewardAlternativeSnapshot>? Alternatives,
    [property: JsonPropertyName("rewards")] IReadOnlyList<RewardSnapshot>? Rewards,
    [property: JsonPropertyName("bundles")] IReadOnlyList<BundleSnapshot>? Bundles,
    [property: JsonPropertyName("relics")] IReadOnlyList<RelicSnapshot>? Relics,
    [property: JsonPropertyName("crystal_sphere")] CrystalSphereSnapshot? CrystalSphere,
    [property: JsonPropertyName("prompt")] string? Prompt = null);

public sealed record RewardAlternativeSnapshot(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("title")] string Title);

public sealed record RewardSnapshot(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("reward_type")] string RewardType,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("is_enabled")] bool IsEnabled,
    [property: JsonPropertyName("linked_options")] IReadOnlyList<RewardSnapshot>? LinkedOptions);

public sealed record BundleSnapshot(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("cards")] IReadOnlyList<CardSnapshot> Cards);

public sealed record CrystalSphereCellSnapshot(
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("is_hidden")] bool IsHidden,
    [property: JsonPropertyName("is_hovered")] bool IsHovered,
    [property: JsonPropertyName("revealed_item_type")] string? RevealedItemType,
    [property: JsonPropertyName("revealed_item_title")] string? RevealedItemTitle);

public sealed record CrystalSphereSnapshot(
    [property: JsonPropertyName("divinations_left")] int DivinationsLeft,
    [property: JsonPropertyName("active_tool")] string ActiveTool,
    [property: JsonPropertyName("is_finished")] bool IsFinished,
    [property: JsonPropertyName("proceed_enabled")] bool ProceedEnabled,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height,
    [property: JsonPropertyName("cells")] IReadOnlyList<CrystalSphereCellSnapshot> Cells);

public sealed record ModalSnapshot(
    [property: JsonPropertyName("screen_name")] string ScreenName,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("body")] string? Body,
    [property: JsonPropertyName("available_actions")] IReadOnlyList<string> AvailableActions);

public sealed record MapNodeSnapshot(
    [property: JsonPropertyName("row")] int Row,
    [property: JsonPropertyName("col")] int Col,
    [property: JsonPropertyName("point_type")] string PointType,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("is_current")] bool IsCurrent,
    [property: JsonPropertyName("children")] IReadOnlyList<MapCoordDto> Children);

public sealed record MapCoordDto(
    [property: JsonPropertyName("row")] int Row,
    [property: JsonPropertyName("col")] int Col);

public sealed record MapResponse(
    [property: JsonPropertyName("is_open")] bool IsOpen,
    [property: JsonPropertyName("is_travel_enabled")] bool IsTravelEnabled,
    [property: JsonPropertyName("act_index")] int ActIndex,
    [property: JsonPropertyName("act_id")] string ActId,
    [property: JsonPropertyName("boss_id")] string? BossId,
    [property: JsonPropertyName("current_coord")] MapCoordDto? CurrentCoord,
    [property: JsonPropertyName("travelable_coords")] IReadOnlyList<MapCoordDto> TravelableCoords,
    [property: JsonPropertyName("nodes")] IReadOnlyList<MapNodeSnapshot> Nodes);

public sealed record EventOptionSnapshot(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("text_key")] string TextKey,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("is_locked")] bool IsLocked,
    [property: JsonPropertyName("is_proceed")] bool IsProceed,
    [property: JsonPropertyName("was_chosen")] bool WasChosen,
    [property: JsonPropertyName("relic_id")] string? RelicId);

public sealed record EventSnapshot(
    [property: JsonPropertyName("event_id")] string EventId,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("layout_kind")] string LayoutKind,
    [property: JsonPropertyName("dialogue_advancing")] bool DialogueAdvancing,
    [property: JsonPropertyName("can_proceed")] bool CanProceed,
    [property: JsonPropertyName("options")] IReadOnlyList<EventOptionSnapshot> Options);

public sealed record ShopItemSnapshot(
    [property: JsonPropertyName("slot_index")] int SlotIndex,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("cost")] int Cost,
    [property: JsonPropertyName("is_stocked")] bool IsStocked,
    [property: JsonPropertyName("can_afford")] bool CanAfford,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("model_id")] string? ModelId,
    [property: JsonPropertyName("card")] CardSnapshot? Card,
    [property: JsonPropertyName("relic")] RelicSnapshot? Relic,
    [property: JsonPropertyName("potion")] PotionSnapshot? Potion);

public sealed record ShopSnapshot(
    [property: JsonPropertyName("is_inventory_open")] bool IsInventoryOpen,
    [property: JsonPropertyName("is_blitz")] bool IsBlitz,
    [property: JsonPropertyName("blitz_choices_remaining")] int? BlitzChoicesRemaining,
    [property: JsonPropertyName("gold")] int Gold,
    [property: JsonPropertyName("items")] IReadOnlyList<ShopItemSnapshot> Items);

public sealed record RestSiteOptionSnapshot(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("option_id")] string OptionId,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("is_enabled")] bool IsEnabled);

public sealed record RestSiteSnapshot(
    [property: JsonPropertyName("proceed_enabled")] bool ProceedEnabled,
    [property: JsonPropertyName("options")] IReadOnlyList<RestSiteOptionSnapshot> Options);

public sealed record TreasureSnapshot(
    [property: JsonPropertyName("chest_opened")] bool ChestOpened,
    [property: JsonPropertyName("proceed_enabled")] bool ProceedEnabled,
    [property: JsonPropertyName("relics")] IReadOnlyList<RelicSnapshot> Relics);

public sealed record SubmenuSnapshot(
    [property: JsonPropertyName("screen_name")] string ScreenName,
    [property: JsonPropertyName("can_confirm")] bool CanConfirm,
    [property: JsonPropertyName("selected_character_id")] string? SelectedCharacterId,
    [property: JsonPropertyName("ascension")] int? Ascension);

public sealed record CapstoneSnapshot(
    [property: JsonPropertyName("screen_name")] string ScreenName,
    [property: JsonPropertyName("pile_type")] string? PileType,
    [property: JsonPropertyName("cards")] IReadOnlyList<CardSnapshot>? Cards);

public sealed record CombatPilesResponse(
    [property: JsonPropertyName("in_combat")] bool InCombat,
    [property: JsonPropertyName("hand")] IReadOnlyList<CardSnapshot> Hand,
    [property: JsonPropertyName("draw_pile")] IReadOnlyList<CardSnapshot> DrawPile,
    [property: JsonPropertyName("discard_pile")] IReadOnlyList<CardSnapshot> DiscardPile,
    [property: JsonPropertyName("exhaust_pile")] IReadOnlyList<CardSnapshot> ExhaustPile,
    [property: JsonPropertyName("play_pile")] IReadOnlyList<CardSnapshot> PlayPile);

public sealed record DeckResponse(
    [property: JsonPropertyName("in_run")] bool InRun,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("cards")] IReadOnlyList<CardSnapshot> Cards);

public sealed record RelicsAndPotionsResponse(
    [property: JsonPropertyName("in_run")] bool InRun,
    [property: JsonPropertyName("max_potion_slots")] int MaxPotionSlots,
    [property: JsonPropertyName("can_use_or_remove_potions")] bool CanUseOrRemovePotions,
    [property: JsonPropertyName("relics")] IReadOnlyList<RelicSnapshot> Relics,
    [property: JsonPropertyName("potions")] IReadOnlyList<PotionSnapshot?> Potions);

public sealed record HoverTipSnapshot(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("is_debuff")] bool IsDebuff,
    [property: JsonPropertyName("canonical_model_id")] string? CanonicalModelId);

public sealed record HoverTipsResponse(
    [property: JsonPropertyName("tips")] IReadOnlyList<HoverTipSnapshot> Tips);
