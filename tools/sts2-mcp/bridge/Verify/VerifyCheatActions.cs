using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.AutoSlay;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.Bestiary;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.PotionLab;
using MegaCrit.Sts2.Core.Nodes.Screens.RelicCollection;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;
using MegaCrit.Sts2.Core.Nodes.Screens.StatsScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.Timeline;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using MegaCrit.Sts2.Core.Timeline;
using MegaCrit.Sts2.Core.Unlocks;
using MegaCrit.Sts2.Core.ValueProps;
using Sts2McpBridge.Actions;
using Sts2McpBridge.Config;
using Sts2McpBridge.Knowledge;
using Sts2McpBridge.Runtime;
using Sts2McpBridge.State;

namespace Sts2McpBridge.Verify;

public sealed record SetupScenarioRequest(
    string Character,
    string? Mode,
    int? Ascension,
    string? Seed,
    IReadOnlyList<string>? Modifiers,
    string? FastMode,
    bool UnlockAll,
    IReadOnlyList<string>? Relics,
    IReadOnlyList<string>? DeckAdd,
    IReadOnlyList<string>? Potions,
    int? Gold,
    int? Hp,
    string? EncounterOrEvent,
    bool WaitForIdle,
    int TimeoutMs,
    bool IncludeState);

public sealed record ModifyPlayerRequest(
    int? GoldDelta,
    int? SetGold,
    int? Hp,
    int? MaxHp,
    int? Heal,
    int? Damage,
    int? Block,
    int? Energy,
    int? Stars,
    bool? GodMode,
    bool WaitForIdle,
    int TimeoutMs,
    bool IncludeState);

public sealed record ModifyCardsRequest(
    string Action,
    string? CardId,
    string? Pile,
    int? CardIndex,
    bool? Upgraded,
    string? TargetCardId,
    string? Enchantment,
    int? EnchantmentAmount,
    string? Affliction,
    int? AfflictionAmount,
    int? Count,
    bool WaitForIdle,
    int TimeoutMs,
    bool IncludeState);

public static class VerifyCheatActions
{
    private static bool _godModeSubscribed;
    private static Player? _godModePlayer;

    public static void Shutdown()
    {
        if (_godModeSubscribed)
        {
            try
            {
                if (CombatManager.Instance != null)
                {
                    CombatManager.Instance.CombatSetUp -= OnGodModeCombatSetUp;
                }
            }
            catch
            {
                // Ignore during teardown.
            }
            _godModeSubscribed = false;
        }
        _godModePlayer = null;
    }

    public static async Task<object> SetupScenarioAsync(MainThreadPump pump, SetupScenarioRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Character))
        {
            throw new ArgumentException("Parameter 'character' is required.", nameof(req.Character));
        }

        string modeStr = (req.Mode ?? "standard").Trim().ToLowerInvariant();
        (GameMode gameMode, bool isCustom) = modeStr switch
        {
            "standard" => (GameMode.Standard, false),
            "daily" => (GameMode.Daily, false),
            "blitz" => (GameMode.Blitz, false),
            "dread" => (GameMode.Dread, false),
            "custom" => (GameMode.Standard, true),
            _ => throw new ArgumentException($"Unsupported run mode '{req.Mode}'."),
        };

        int ascension = req.Ascension ?? (gameMode == GameMode.Dread ? 10 : 0);
        string seed = string.IsNullOrWhiteSpace(req.Seed) ? SeedHelper.GetRandomSeed() : req.Seed.Trim();
        var appliedSteps = new List<string>();
        string resolvedCharacterId = string.Empty;

        await AsyncMainThread.RunAsync(pump, async () =>
        {
            NGame game = NGame.Instance ?? throw new InvalidOperationException("NGame.Instance is unavailable.");
            RunManager runManager = RunManager.Instance ?? throw new InvalidOperationException("RunManager.Instance is unavailable.");

            if (req.UnlockAll)
            {
                UnlockProgressInternal("all");
                appliedSteps.Add("unlock_all");
            }

            if (!string.IsNullOrWhiteSpace(req.FastMode))
            {
                SetSpeedInternal(req.FastMode!);
                appliedSteps.Add($"fast_mode:{req.FastMode!.Trim().ToLowerInvariant()}");
            }

            CharacterModel character = ModelLookupHelper.FindCharacter(req.Character)
                ?? throw new InvalidActionException($"Unknown character '{req.Character}'.");
            resolvedCharacterId = character.Id.Entry;

            var modifierModels = new List<ModifierModel>();
            if (req.Modifiers != null)
            {
                foreach (string rawMod in req.Modifiers)
                {
                    ModifierModel mod = ModelLookupHelper.FindModifier(rawMod)
                        ?? throw new InvalidActionException($"Unknown modifier '{rawMod}'.");
                    modifierModels.Add(mod);
                }
            }

            NModalContainer.Instance?.Clear();
            NOverlayStack.Instance?.Clear();
            if (NCapstoneContainer.Instance is { InUse: true })
            {
                NCapstoneContainer.Instance.Close();
            }
            if (runManager.IsInProgress)
            {
                runManager.CleanUp();
            }

            Player player = Player.CreateForNewRun(character, new UnlockState(SaveManager.Instance.Progress), 1uL);
            DateTimeOffset? dailyTime = gameMode == GameMode.Daily ? DateTimeOffset.UtcNow : null;
            RunState runState = await game.StartNewSingleplayerRun(
                player,
                shouldSave: false,
                ActModel.GetDefaultList(),
                modifierModels,
                seed,
                gameMode,
                isCustom,
                ascension,
                dailyTime);

            runState.ExtraFields.MarkDebugToolUsed();
            appliedSteps.Add("start_run");

            if (req.Gold.HasValue)
            {
                await PlayerCmd.SetGold(req.Gold.Value, player);
                appliedSteps.Add($"gold:{req.Gold.Value}");
            }

            if (req.Hp.HasValue)
            {
                if (req.Hp.Value > player.Creature.MaxHp)
                {
                    await CreatureCmd.SetMaxHp(player.Creature, req.Hp.Value);
                }
                await CreatureCmd.SetCurrentHp(player.Creature, req.Hp.Value);
                appliedSteps.Add($"hp:{req.Hp.Value}");
            }

            if (req.Relics != null)
            {
                foreach (string relicId in req.Relics)
                {
                    RelicModel relic = ModelLookupHelper.FindRelic(relicId)
                        ?? throw new InvalidActionException($"Unknown relic '{relicId}'.");
                    await RelicCmd.Obtain(relic.ToMutable(), player);
                    appliedSteps.Add($"relic:{relic.Id.Entry}");
                }
            }

            if (req.DeckAdd != null)
            {
                foreach (string cardId in req.DeckAdd)
                {
                    CardModel cardModel = ModelLookupHelper.FindCard(cardId)
                        ?? throw new InvalidActionException($"Unknown card '{cardId}'.");
                    CardModel card = runState.CreateCard(cardModel, player);
                    await CardPileCmd.Add(card, PileType.Deck);
                    appliedSteps.Add($"deck_add:{cardModel.Id.Entry}");
                }
            }

            if (req.Potions != null)
            {
                foreach (string potionId in req.Potions)
                {
                    PotionModel potionModel = ModelLookupHelper.FindPotion(potionId)
                        ?? throw new InvalidActionException($"Unknown potion '{potionId}'.");
                    await PotionCmd.TryToProcure(potionModel.ToMutable(), player);
                    appliedSteps.Add($"potion:{potionModel.Id.Entry}");
                }
            }

            if (!string.IsNullOrWhiteSpace(req.EncounterOrEvent))
            {
                string target = req.EncounterOrEvent.Trim();
                EncounterModel? encounter = ModelLookupHelper.FindModel(ModelLookupHelper.AllEncounters(), target);
                if (encounter != null)
                {
                    EncounterModel mutable = encounter.ToMutable();
                    mutable.DebugRandomizeRng();
                    await runManager.EnterRoomDebug(RoomType.Monster, MapPointType.Unassigned, mutable);
                    appliedSteps.Add($"enter_encounter:{encounter.Id.Entry}");
                }
                else
                {
                    EventModel? ev = ModelLookupHelper.FindModel(ModelLookupHelper.AllAncients(), target) as EventModel
                        ?? ModelLookupHelper.FindModel(ModelLookupHelper.AllEvents(), target);
                    if (ev != null)
                    {
                        MapPointType mpType = ev is AncientEventModel ? MapPointType.Ancient : MapPointType.Unknown;
                        runState.AppendToMapPointHistory(mpType, RoomType.Event, ev.Id);
                        await runManager.EnterRoom(new EventRoom(ev));
                        appliedSteps.Add($"enter_event:{ev.Id.Entry}");
                    }
                    else if (Enum.TryParse(target, ignoreCase: true, out RoomType roomType) && roomType != RoomType.Unassigned)
                    {
                        await runManager.EnterRoomDebug(roomType);
                        appliedSteps.Add($"enter_room:{roomType}");
                    }
                    else
                    {
                        throw new InvalidActionException($"Encounter, event, or room '{req.EncounterOrEvent}' not found.");
                    }
                }
            }
        }, ct).ConfigureAwait(false);

        int timeout = req.TimeoutMs <= 0 ? 20000 : req.TimeoutMs;
        QuiescenceResult quiescence = req.WaitForIdle
            ? await QuiescenceWaiter.WaitForQuiescenceAsync(pump, timeout, ct).ConfigureAwait(false)
            : new QuiescenceResult(false, "wait_skipped", await pump.InvokeAsync(PhaseClassifier.ClassifyLive, ct).ConfigureAwait(false));

        FairPlayGameState? state = req.IncludeState
            ? await pump.InvokeAsync(() => FairPlayProjector.ProjectGameState(BridgeMode.Verify), ct).ConfigureAwait(false)
            : null;

        return new
        {
            ok = true,
            seed,
            character = resolvedCharacterId,
            mode = modeStr,
            ascension,
            applied_steps = appliedSteps,
            phase = quiescence.Phase.Phase.ToString(),
            subphase = quiescence.Phase.Subphase,
            settled = quiescence.Settled,
            quiescence_reason = quiescence.Reason,
            state,
        };
    }

    public static Task<ActionOutcome> ModifyPlayerAsync(MainThreadPump pump, ModifyPlayerRequest req, CancellationToken ct)
    {
        return ActionExecutionHelper.ExecuteAsync(pump, BridgeMode.Verify, "modify_player", req.WaitForIdle, req.TimeoutMs, req.IncludeState, async () =>
        {
            (RunState runState, Player player) = RequireActiveRunPlayer();
            runState.ExtraFields.MarkDebugToolUsed();
            var ops = new List<string>();

            if (req.SetGold.HasValue)
            {
                await PlayerCmd.SetGold(req.SetGold.Value, player);
                ops.Add($"set_gold={req.SetGold.Value}");
            }
            if (req.GoldDelta.HasValue && req.GoldDelta.Value != 0)
            {
                if (req.GoldDelta.Value > 0)
                {
                    await PlayerCmd.GainGold(req.GoldDelta.Value, player);
                }
                else
                {
                    await PlayerCmd.LoseGold(-req.GoldDelta.Value, player);
                }
                ops.Add($"gold_delta={req.GoldDelta.Value}");
            }
            if (req.MaxHp.HasValue)
            {
                await CreatureCmd.SetMaxHp(player.Creature, req.MaxHp.Value);
                ops.Add($"max_hp={req.MaxHp.Value}");
            }
            if (req.Hp.HasValue)
            {
                await CreatureCmd.SetCurrentHp(player.Creature, req.Hp.Value);
                ops.Add($"hp={req.Hp.Value}");
            }
            if (req.Heal.HasValue)
            {
                await CreatureCmd.Heal(player.Creature, req.Heal.Value);
                ops.Add($"heal={req.Heal.Value}");
            }
            if (req.Damage.HasValue)
            {
                await CreatureCmd.Damage(new BlockingPlayerChoiceContext(), new[] { player.Creature }, req.Damage.Value, ValueProp.Unpowered, null, null, null);
                ops.Add($"damage={req.Damage.Value}");
            }
            if (req.Block.HasValue)
            {
                RequireCombatPlayer();
                await CreatureCmd.GainBlock(player.Creature, new BlockVar(req.Block.Value, ValueProp.Unpowered), null);
                ops.Add($"block={req.Block.Value}");
            }
            if (req.Energy.HasValue)
            {
                RequireCombatPlayer();
                await PlayerCmd.GainEnergy(req.Energy.Value, player);
                ops.Add($"energy={req.Energy.Value}");
            }
            if (req.Stars.HasValue)
            {
                RequireCombatPlayer();
                await PlayerCmd.GainStars(req.Stars.Value, player);
                ops.Add($"stars={req.Stars.Value}");
            }
            if (req.GodMode.HasValue)
            {
                if (req.GodMode.Value)
                {
                    _godModePlayer = player;
                    if (!_godModeSubscribed && CombatManager.Instance != null)
                    {
                        CombatManager.Instance.CombatSetUp += OnGodModeCombatSetUp;
                        _godModeSubscribed = true;
                    }
                    if (CombatManager.Instance is { IsInProgress: true })
                    {
                        await ApplyGodModeAsync(player);
                    }
                    ops.Add("god_mode=true");
                }
                else
                {
                    Shutdown();
                    if (CombatManager.Instance is { IsInProgress: true })
                    {
                        await RemoveGodModeAsync(player);
                    }
                    ops.Add("god_mode=false");
                }
            }

            if (ops.Count == 0)
            {
                throw new ArgumentException("At least one player modification field must be specified.");
            }

            return $"Modified player: {string.Join(", ", ops)}.";
        }, ct);
    }

    public static Task<ActionOutcome> ModifyCardsAsync(MainThreadPump pump, ModifyCardsRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Action))
        {
            throw new ArgumentException("Parameter 'action' is required.", nameof(req.Action));
        }

        string verb = req.Action.Trim().ToLowerInvariant();
        return ActionExecutionHelper.ExecuteAsync(pump, BridgeMode.Verify, $"modify_cards:{verb}", req.WaitForIdle, req.TimeoutMs, req.IncludeState, async () =>
        {
            (RunState runState, Player player) = RequireActiveRunPlayer();
            runState.ExtraFields.MarkDebugToolUsed();
            bool inCombat = CombatManager.Instance is { IsInProgress: true };
            PileType pileType = ParsePileType(req.Pile, defaultPile: inCombat ? PileType.Hand : PileType.Deck);

            switch (verb)
            {
                case "add":
                {
                    if (string.IsNullOrWhiteSpace(req.CardId))
                    {
                        throw new ArgumentException("Parameter 'card_id' is required for action 'add'.");
                    }
                    CardModel template = ModelLookupHelper.FindCard(req.CardId)
                        ?? throw new InvalidActionException($"Card '{req.CardId}' not found.");
                    int count = Math.Clamp(req.Count ?? 1, 1, 20);
                    ICardScope scope = pileType.IsCombatPile()
                        ? (CombatManager.Instance?.DebugOnlyGetState() ?? throw new InvalidActionException("Combat must be in progress for combat piles."))
                        : runState;

                    for (int i = 0; i < count; i++)
                    {
                        CardModel card = scope.CreateCard(template, player);
                        if (req.Upgraded == true && card.CurrentUpgradeLevel < card.MaxUpgradeLevel)
                        {
                            CardCmd.Upgrade(card);
                        }
                        await CardPileCmd.Add(card, pileType);
                    }
                    return $"Added {count}x '{template.Id.Entry}' to {pileType}.";
                }

                case "remove":
                {
                    CardModel card = ResolveTargetCard(player, pileType, req.CardIndex, req.CardId);
                    if (pileType == PileType.Deck)
                    {
                        await CardPileCmd.RemoveFromDeck(card);
                    }
                    else
                    {
                        RequireCombatPlayer();
                        await CardPileCmd.RemoveFromCombat(card);
                    }
                    return $"Removed '{card.Id.Entry}' from {pileType}.";
                }

                case "upgrade":
                {
                    CardModel card = ResolveTargetCard(player, pileType, req.CardIndex, req.CardId);
                    if (card.CurrentUpgradeLevel >= card.MaxUpgradeLevel)
                    {
                        throw new InvalidActionException($"Card '{card.Id.Entry}' is already at max upgrade level ({card.MaxUpgradeLevel}).");
                    }
                    CardCmd.Upgrade(card);
                    return $"Upgraded '{card.Id.Entry}' in {pileType}.";
                }

                case "transform":
                {
                    CardModel card = ResolveTargetCard(player, pileType, req.CardIndex, req.CardId);
                    if (!string.IsNullOrWhiteSpace(req.TargetCardId))
                    {
                        CardModel replacementTemplate = ModelLookupHelper.FindCard(req.TargetCardId)
                            ?? throw new InvalidActionException($"Target card '{req.TargetCardId}' not found.");
                        ICardScope scope = card.CombatState != null ? (ICardScope)card.CombatState : runState;
                        CardModel replacement = scope.CreateCard(replacementTemplate, player);
                        await CardCmd.Transform(card, replacement);
                        return $"Transformed '{card.Id.Entry}' into '{replacementTemplate.Id.Entry}'.";
                    }
                    await CardCmd.TransformToRandom(card, player.PlayerRng.Transformations);
                    return $"Transformed '{card.Id.Entry}' into a random card.";
                }

                case "enchant":
                {
                    if (string.IsNullOrWhiteSpace(req.Enchantment))
                    {
                        throw new ArgumentException("Parameter 'enchantment' is required for action 'enchant'.");
                    }
                    EnchantmentModel template = ModelLookupHelper.FindModel(ModelLookupHelper.AllEnchantments(), req.Enchantment)
                        ?? throw new InvalidActionException($"Enchantment '{req.Enchantment}' not found.");
                    CardModel card = ResolveTargetCard(player, pileType, req.CardIndex, req.CardId);
                    int amount = req.EnchantmentAmount ?? 1;
                    CardCmd.Enchant(template.ToMutable(), card, amount);
                    return $"Enchanted '{card.Id.Entry}' with {amount} {template.Id.Entry}.";
                }

                case "afflict":
                {
                    if (string.IsNullOrWhiteSpace(req.Affliction))
                    {
                        throw new ArgumentException("Parameter 'affliction' is required for action 'afflict'.");
                    }
                    AfflictionModel template = ModelLookupHelper.FindModel(ModelLookupHelper.AllAfflictions(), req.Affliction)
                        ?? throw new InvalidActionException($"Affliction '{req.Affliction}' not found.");
                    CardModel card = ResolveTargetCard(player, pileType, req.CardIndex, req.CardId);
                    int amount = req.AfflictionAmount ?? 1;
                    await CardCmd.Afflict(template.ToMutable(), card, amount);
                    return $"Afflicted '{card.Id.Entry}' with {amount} {template.Id.Entry}.";
                }

                case "draw":
                {
                    RequireCombatPlayer();
                    int count = Math.Clamp(req.Count ?? 1, 1, 20);
                    var ctx = new HookPlayerChoiceContext(player, LocalContext.NetId ?? 1uL, GameActionType.Combat);
                    Task drawTask = CardPileCmd.Draw(ctx, count, player);
                    await ctx.AssignTaskAndWaitForPauseOrCompletion(drawTask);
                    return $"Drew {count} card(s).";
                }

                default:
                    throw new ArgumentException($"Unsupported modify_cards action '{req.Action}'.");
            }
        }, ct);
    }

    public static Task<ActionOutcome> ModifyRelicsPotionsAsync(
        MainThreadPump pump,
        string action,
        string? modelId,
        int? slot,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(action))
        {
            throw new ArgumentException("Parameter 'action' is required.", nameof(action));
        }

        string verb = action.Trim().ToLowerInvariant();
        return ActionExecutionHelper.ExecuteAsync(pump, BridgeMode.Verify, $"modify_relics_potions:{verb}", waitForIdle, timeoutMs, includeState, async () =>
        {
            (RunState runState, Player player) = RequireActiveRunPlayer();
            runState.ExtraFields.MarkDebugToolUsed();

            switch (verb)
            {
                case "add_relic":
                {
                    if (string.IsNullOrWhiteSpace(modelId)) throw new ArgumentException("Parameter 'model_id' is required.");
                    RelicModel relic = ModelLookupHelper.FindRelic(modelId)
                        ?? throw new InvalidActionException($"Relic '{modelId}' not found.");
                    await RelicCmd.Obtain(relic.ToMutable(), player);
                    return $"Added relic '{relic.Id.Entry}'.";
                }
                case "remove_relic":
                {
                    if (string.IsNullOrWhiteSpace(modelId)) throw new ArgumentException("Parameter 'model_id' is required.");
                    RelicModel template = ModelLookupHelper.FindRelic(modelId)
                        ?? throw new InvalidActionException($"Relic '{modelId}' not found.");
                    RelicModel? owned = player.GetRelicById(template.Id);
                    if (owned == null) throw new InvalidActionException($"Player does not own relic '{template.Id.Entry}'.");
                    await RelicCmd.Remove(owned);
                    return $"Removed relic '{template.Id.Entry}'.";
                }
                case "add_potion":
                {
                    if (string.IsNullOrWhiteSpace(modelId)) throw new ArgumentException("Parameter 'model_id' is required.");
                    PotionModel potion = ModelLookupHelper.FindPotion(modelId)
                        ?? throw new InvalidActionException($"Potion '{modelId}' not found.");
                    await PotionCmd.TryToProcure(potion.ToMutable(), player, slot ?? -1);
                    return $"Added potion '{potion.Id.Entry}'.";
                }
                case "remove_potion":
                {
                    PotionModel? target = null;
                    if (slot.HasValue)
                    {
                        target = player.GetPotionAtSlotIndex(slot.Value);
                    }
                    else if (!string.IsNullOrWhiteSpace(modelId))
                    {
                        PotionModel template = ModelLookupHelper.FindPotion(modelId)
                            ?? throw new InvalidActionException($"Potion '{modelId}' not found.");
                        target = player.Potions.FirstOrDefault(p => p.Id == template.Id);
                    }
                    if (target == null)
                    {
                        throw new InvalidActionException("Target potion not found in player potion belt.");
                    }
                    await PotionCmd.Discard(target);
                    return $"Removed potion '{target.Id.Entry}'.";
                }
                default:
                    throw new ArgumentException($"Unsupported modify_relics_potions action '{action}'.");
            }
        }, ct);
    }

    public static Task<ActionOutcome> ModifyPowersAsync(
        MainThreadPump pump,
        uint? targetCreatureId,
        string powerId,
        int amount,
        string? action,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(powerId))
        {
            throw new ArgumentException("Parameter 'power_id' is required.", nameof(powerId));
        }

        string verb = string.IsNullOrWhiteSpace(action) ? "apply" : action.Trim().ToLowerInvariant();
        return ActionExecutionHelper.ExecuteAsync(pump, BridgeMode.Verify, $"modify_powers:{verb}", waitForIdle, timeoutMs, includeState, async () =>
        {
            (RunState runState, Player player) = RequireActiveRunPlayer();
            runState.ExtraFields.MarkDebugToolUsed();

            CombatManager combatManager = CombatManager.Instance ?? throw new InvalidActionException("CombatManager is unavailable.");
            CombatState? combatState = combatManager.DebugOnlyGetState();
            if (!combatManager.IsInProgress || combatState == null)
            {
                throw new InvalidActionException("Combat must be in progress to modify powers.");
            }

            Creature target = targetCreatureId is > 0
                ? combatState.Creatures.FirstOrDefault(c => c.CombatId == targetCreatureId.Value)
                    ?? throw new InvalidActionException($"Combat creature '{targetCreatureId}' not found.")
                : player.Creature;

            PowerModel template = FindPowerAnywhere(powerId)
                ?? throw new InvalidActionException($"Power '{powerId}' not found.");

            PowerModel? existing = target.Powers.FirstOrDefault(p => p.GetType() == template.GetType());
            var choiceCtx = new BlockingPlayerChoiceContext();

            switch (verb)
            {
                case "apply":
                    if (template.InstanceType == PowerInstanceType.None && existing != null)
                    {
                        await PowerCmd.ModifyAmount(choiceCtx, existing, amount, null, null);
                    }
                    else
                    {
                        await PowerCmd.Apply(choiceCtx, template.ToMutable(), target, amount, null, null);
                    }
                    return $"Applied {amount} {template.Id.Entry} to {(target.IsPlayer ? "PLAYER" : target.Monster?.Id.Entry)}.";

                case "set":
                    if (amount == 0)
                    {
                        if (existing != null) await PowerCmd.Remove(existing);
                    }
                    else if (existing != null && template.InstanceType == PowerInstanceType.None)
                    {
                        decimal delta = amount - existing.Amount;
                        if (delta != 0)
                        {
                            await PowerCmd.ModifyAmount(choiceCtx, existing, delta, null, null);
                        }
                    }
                    else
                    {
                        if (existing != null) await PowerCmd.Remove(existing);
                        await PowerCmd.Apply(choiceCtx, template.ToMutable(), target, amount, null, null);
                    }
                    return $"Set {template.Id.Entry} to {amount}.";

                case "remove":
                    if (existing != null)
                    {
                        await PowerCmd.Remove(existing);
                    }
                    return $"Removed {template.Id.Entry}.";

                default:
                    throw new ArgumentException($"Unsupported modify_powers action '{action}'.");
            }
        }, ct);
    }

    public static Task<ActionOutcome> JumpAsync(
        MainThreadPump pump,
        string targetType,
        string targetId,
        int? x,
        int? y,
        string? ancientChoice,
        ulong? rngSeed,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(targetType))
        {
            throw new ArgumentException("Parameter 'target_type' is required.", nameof(targetType));
        }

        string kind = targetType.Trim().ToLowerInvariant();
        return ActionExecutionHelper.ExecuteAsync(pump, BridgeMode.Verify, $"jump:{kind}", waitForIdle, timeoutMs, includeState, async () =>
        {
            switch (kind)
            {
                case "fight":
                {
                    (RunState runState, _) = RequireActiveRunPlayer();
                    runState.ExtraFields.MarkDebugToolUsed();
                    EncounterModel encounter = ModelLookupHelper.FindModel(ModelLookupHelper.AllEncounters(), targetId)
                        ?? throw new InvalidActionException($"Encounter '{targetId}' not found.");
                    EncounterModel mutable = encounter.ToMutable();
                    if (rngSeed.HasValue) mutable.DebugSetRng(rngSeed.Value);
                    else mutable.DebugRandomizeRng();
                    await RunManager.Instance.EnterRoomDebug(RoomType.Monster, MapPointType.Unassigned, mutable);
                    return $"Jumped to encounter '{encounter.Id.Entry}'.";
                }

                case "event":
                {
                    (RunState runState, _) = RequireActiveRunPlayer();
                    runState.ExtraFields.MarkDebugToolUsed();
                    EventModel ev = ModelLookupHelper.FindModel(ModelLookupHelper.AllEvents(), targetId)
                        ?? ModelLookupHelper.FindModel(ModelLookupHelper.AllAncients(), targetId)
                        ?? throw new InvalidActionException($"Event '{targetId}' not found.");
                    MapPointType mpType = ev is AncientEventModel ? MapPointType.Ancient : MapPointType.Unknown;
                    runState.AppendToMapPointHistory(mpType, RoomType.Event, ev.Id);
                    await RunManager.Instance.EnterRoom(new EventRoom(ev));
                    return $"Jumped to event '{ev.Id.Entry}'.";
                }

                case "ancient":
                {
                    (RunState runState, _) = RequireActiveRunPlayer();
                    runState.ExtraFields.MarkDebugToolUsed();
                    AncientEventModel ancient = ModelLookupHelper.FindModel(ModelLookupHelper.AllAncients(), targetId)
                        ?? throw new InvalidActionException($"Ancient '{targetId}' not found.");
                    string? choice = string.IsNullOrWhiteSpace(ancientChoice) ? null : ancientChoice.Trim().ToUpperInvariant();
                    var room = new EventRoom(ancient)
                    {
                        OnStart = e => ((AncientEventModel)e).DebugOption = choice,
                    };
                    runState.AppendToMapPointHistory(MapPointType.Ancient, RoomType.Event, ancient.Id);
                    await RunManager.Instance.EnterRoom(room);
                    return $"Jumped to ancient '{ancient.Id.Entry}' (choice={choice ?? "none"}).";
                }

                case "room":
                {
                    (RunState runState, _) = RequireActiveRunPlayer();
                    runState.ExtraFields.MarkDebugToolUsed();
                    if (!Enum.TryParse(targetId?.Trim(), ignoreCase: true, out RoomType roomType) || roomType == RoomType.Unassigned)
                    {
                        throw new InvalidActionException($"RoomType '{targetId}' not found.");
                    }
                    await RunManager.Instance.EnterRoomDebug(roomType);
                    return $"Jumped to room '{roomType}'.";
                }

                case "act":
                {
                    (RunState runState, _) = RequireActiveRunPlayer();
                    runState.ExtraFields.MarkDebugToolUsed();
                    if (int.TryParse(targetId?.Trim(), out int oneBasedAct))
                    {
                        if (oneBasedAct < 1 || oneBasedAct > runState.Acts.Count)
                        {
                            throw new InvalidActionException($"Act index {oneBasedAct} out of range (1..{runState.Acts.Count}).");
                        }
                        NMapScreen.Instance?.SetTravelEnabled(enabled: true);
                        await RunManager.Instance.EnterAct(oneBasedAct - 1);
                        return $"Jumped to act {oneBasedAct}.";
                    }

                    ActModel act = ModelLookupHelper.FindModel(ModelLookupHelper.AllActs(), targetId)
                        ?? throw new InvalidActionException($"Act '{targetId}' not found.");
                    ActModel mutableAct = act.ToMutable();
                    runState.SetActDebug(mutableAct);
                    mutableAct.GenerateRooms(runState.Rng.UpFront, runState.UnlockState, runState.Players.Count > 1);
                    await RunManager.Instance.EnterAct(runState.CurrentActIndex);
                    return $"Replaced current act with '{act.Id.Entry}'.";
                }

                case "travel":
                {
                    (RunState runState, _) = RequireActiveRunPlayer();
                    runState.ExtraFields.MarkDebugToolUsed();
                    NMapScreen mapScreen = NMapScreen.Instance ?? throw new InvalidActionException("NMapScreen is not available.");
                    mapScreen.SetDebugTravelEnabled(true);
                    if (x.HasValue && y.HasValue)
                    {
                        await RunManager.Instance.EnterMapCoord(new MapCoord(x.Value, y.Value));
                        return $"Traveled to map coord ({x.Value}, {y.Value}).";
                    }
                    return "Enabled debug map travel.";
                }

                case "submenu":
                    return JumpToMainMenuSubmenu(targetId);

                default:
                    throw new ArgumentException($"Unsupported jump target_type '{targetType}'.");
            }
        }, ct);
    }

    public static Task<ActionOutcome> CombatControlAsync(
        MainThreadPump pump,
        string action,
        uint? creatureId,
        bool waitForIdle,
        int timeoutMs,
        bool includeState,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(action))
        {
            throw new ArgumentException("Parameter 'action' is required.", nameof(action));
        }

        string verb = action.Trim().ToLowerInvariant();
        return ActionExecutionHelper.ExecuteAsync(pump, BridgeMode.Verify, $"combat_control:{verb}", waitForIdle, timeoutMs, includeState, async () =>
        {
            (RunState runState, Player player) = RequireActiveRunPlayer();
            runState.ExtraFields.MarkDebugToolUsed();

            switch (verb)
            {
                case "win_run":
                    await RunManager.Instance.WinRun();
                    return "Won the run.";

                case "die":
                    await CreatureCmd.Kill(player.Creature);
                    return "Killed local player.";

                case "kill_all_enemies":
                case "win_combat":
                {
                    CombatState combatState = RequireCombatPlayer();
                    List<Creature> enemies = combatState.Enemies.ToList();
                    foreach (Creature enemy in enemies)
                    {
                        if (verb == "win_combat")
                        {
                            enemy.RemoveAllPowersInternalExcept();
                        }
                        await CreatureCmd.Kill(enemy);
                    }
                    await CombatManager.Instance.CheckWinCondition();
                    return $"{verb}: killed {enemies.Count} enemy/enemies.";
                }

                case "kill_enemy":
                {
                    CombatState combatState = RequireCombatPlayer();
                    Creature? enemy = creatureId is > 0
                        ? combatState.Enemies.FirstOrDefault(e => e.CombatId == creatureId.Value)
                        : combatState.Enemies.FirstOrDefault(e => e.IsAlive);
                    if (enemy == null)
                    {
                        throw new InvalidActionException("No matching enemy creature found to kill.");
                    }
                    await CreatureCmd.Kill(enemy);
                    await CombatManager.Instance.CheckWinCondition();
                    return $"Killed enemy '{enemy.Monster?.Id.Entry ?? enemy.CombatId.ToString()}'.";
                }

                default:
                    throw new ArgumentException($"Unsupported combat_control action '{action}'.");
            }
        }, ct);
    }

    public static object SetSpeed(string fastMode)
    {
        FastModeType parsed = SetSpeedInternal(fastMode);
        return new
        {
            ok = true,
            fast_mode = parsed.ToString(),
        };
    }

    public static object UnlockProgress(string scope)
    {
        string normalized = UnlockProgressInternal(scope);
        return new
        {
            ok = true,
            scope = normalized,
            profile_id = SaveManager.Instance.CurrentProfileId,
        };
    }

    private static FastModeType SetSpeedInternal(string fastMode)
    {
        if (string.IsNullOrWhiteSpace(fastMode))
        {
            throw new ArgumentException("Parameter 'fast_mode' is required.", nameof(fastMode));
        }

        FastModeType parsed = fastMode.Trim().ToLowerInvariant() switch
        {
            "normal" => FastModeType.Normal,
            "fast" => FastModeType.Fast,
            "instant" => FastModeType.Instant,
            _ => throw new ArgumentException($"Unsupported fast_mode '{fastMode}'. Expected normal, fast, or instant."),
        };

        SaveManager.Instance.PrefsSave.FastMode = parsed;
        return parsed;
    }

    private static string UnlockProgressInternal(string scope)
    {
        string normalized = string.IsNullOrWhiteSpace(scope) ? "all" : scope.Trim().ToLowerInvariant();
        ProgressState progress = SaveManager.Instance.Progress;

        switch (normalized)
        {
            case "all":
                foreach (CardModel card in ModelDb.AllCards) progress.MarkCardAsSeen(card.Id);
                foreach (RelicModel relic in ModelDb.AllRelics) progress.MarkRelicAsSeen(relic.Id);
                foreach (PotionModel potion in ModelDb.AllPotions) progress.MarkPotionAsSeen(potion.Id);
                foreach (MonsterModel monster in ModelDb.Monsters)
                {
                    EnemyStats stats = progress.GetOrCreateEnemyStats(monster.Id);
                    if (stats.FightStats.Count == 0)
                    {
                        stats.FightStats.Add(new FightStats { Character = ModelDb.GetId<Ironclad>(), Wins = 1 });
                    }
                }
                foreach (ActModel act in ModelDb.Acts) progress.MarkActAsSeen(act.Id);
                foreach (EventModel ev in ModelDb.AllEvents) progress.MarkEventAsSeen(ev.Id);
                RevealAllEpochs();
                UnlockAllAscensions(progress);
                AutoSlayUnlocks.Apply(progress, AutoSlayMode.Dread, showPopups: false);
                break;

            case "epochs":
                RevealAllEpochs();
                break;

            case "characters":
                foreach (string epochId in AutoSlayUnlocks.EpochIdsFor(AutoSlayMode.Dread))
                {
                    SaveManager.Instance.ObtainEpochOverride(epochId, EpochState.Revealed);
                }
                break;

            case "ascensions":
                UnlockAllAscensions(progress);
                break;

            default:
                throw new ArgumentException($"Unsupported unlock scope '{scope}'. Expected all, epochs, characters, or ascensions.");
        }

        SaveManager.Instance.SaveProgressFile();
        return normalized;
    }

    private static void RevealAllEpochs()
    {
        HashSet<string> revealed = SaveManager.Instance.Progress.Epochs
            .Where(static e => e.State == EpochState.Revealed)
            .Select(static e => e.Id)
            .ToHashSet();

        foreach (string epochId in EpochModel.AllEpochIds)
        {
            if (!revealed.Contains(epochId))
            {
                SaveManager.Instance.ObtainEpochOverride(epochId, EpochState.Revealed);
            }
        }
    }

    private static void UnlockAllAscensions(ProgressState progress)
    {
        progress.MaxMultiplayerAscension = 10;
        progress.MaxBlitzAscension = 5;
        foreach (CharacterModel character in ModelDb.AllCharacters)
        {
            progress.GetOrCreateCharacterStats(character.Id).MaxAscension = 10;
        }
    }

    private static string JumpToMainMenuSubmenu(string targetId)
    {
        NGame game = NGame.Instance ?? throw new InvalidOperationException("NGame.Instance is unavailable.");
        if (game.CurrentRunNode != null || game.MainMenu == null)
        {
            throw new InvalidActionException("Cannot jump to a main-menu submenu while a run is active. Abandon or quit to main menu first.");
        }

        NMainMenu menu = game.MainMenu;
        NSubmenuStack stack = menu.SubmenuStack;
        while (stack.Peek() != null)
        {
            stack.Pop();
        }

        string key = (targetId ?? string.Empty).Trim();
        switch (key.ToLowerInvariant())
        {
            case "main_menu":
            case "root":
                return "Returned to main menu root.";
            case "singleplayer":
                menu.OpenSingleplayerSubmenu();
                return "Opened NSingleplayerSubmenu.";
            case "compendium":
                menu.OpenCompendiumSubmenu();
                return "Opened NCompendiumSubmenu.";
            case "nrunhistory":
            case "run_history":
                stack.PushSubmenuType<NRunHistory>();
                return "Opened NRunHistory.";
            case "nmoddingscreen":
            case "mods":
                stack.PushSubmenuType<NModdingScreen>();
                return "Opened NModdingScreen.";
            case "nsettingsscreen":
            case "settings":
                stack.PushSubmenuType<NSettingsScreen>();
                return "Opened NSettingsScreen.";
            case "ntimelinescreen":
            case "timeline":
                stack.PushSubmenuType<NTimelineScreen>();
                return "Opened NTimelineScreen.";
            case "ncardlibrary":
            case "card_library":
            {
                NCardLibrary lib = stack.GetSubmenuType<NCardLibrary>();
                lib.Initialize(RunManager.Instance?.DebugOnlyGetState()!);
                stack.Push(lib);
                return "Opened NCardLibrary.";
            }
            case "nbestiary":
            case "bestiary":
                stack.PushSubmenuType<NBestiary>();
                return "Opened NBestiary.";
            case "nreliccollection":
            case "relic_collection":
                stack.PushSubmenuType<NRelicCollection>();
                return "Opened NRelicCollection.";
            case "npotionlab":
            case "potion_lab":
                stack.PushSubmenuType<NPotionLab>();
                return "Opened NPotionLab.";
            case "nstatsscreen":
            case "stats":
                stack.PushSubmenuType<NStatsScreen>();
                return "Opened NStatsScreen.";
            case "standard":
            case "character_select":
            case "daily":
            case "blitz":
            case "dread":
            case "custom":
            {
                NSingleplayerSubmenu sp = menu.OpenSingleplayerSubmenu();
                string fieldName = key.ToLowerInvariant() switch
                {
                    "daily" => "_dailyButton",
                    "blitz" => "_blitzButton",
                    "dread" => "_dreadButton",
                    "custom" => "_customButton",
                    _ => "_standardButton",
                };
                NSubmenuButton? btn = typeof(NSingleplayerSubmenu).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(sp) as NSubmenuButton;
                if (btn == null || !btn.IsEnabled)
                {
                    throw new InvalidActionException($"Singleplayer button '{key}' is locked or unavailable.");
                }
                btn.ForceClick();
                return $"Opened singleplayer '{key}' submenu.";
            }
            default:
                throw new ArgumentException($"Unsupported submenu target '{targetId}'.");
        }
    }

    private static (RunState RunState, Player Player) RequireActiveRunPlayer()
    {
        RunManager? rm = RunManager.Instance;
        RunState? runState = rm?.DebugOnlyGetState();
        Player? me = runState != null ? LocalContext.GetMe(runState) : null;
        if (rm is not { IsInProgress: true } || runState == null || me == null)
        {
            throw new InvalidActionException("A run must be in progress.");
        }
        return (runState, me);
    }

    private static CombatState RequireCombatPlayer()
    {
        CombatManager? cm = CombatManager.Instance;
        CombatState? combatState = cm?.DebugOnlyGetState();
        if (cm is not { IsInProgress: true } || combatState == null)
        {
            throw new InvalidActionException("Combat must be in progress.");
        }
        return combatState;
    }

    private static PileType ParsePileType(string? raw, PileType defaultPile)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return defaultPile;
        }
        if (Enum.TryParse(raw.Trim(), ignoreCase: true, out PileType parsed))
        {
            return parsed;
        }
        throw new ArgumentException($"Unknown pile '{raw}'.");
    }

    private static CardModel ResolveTargetCard(Player player, PileType pileType, int? cardIndex, string? cardId)
    {
        CardPile pile = pileType.GetPile(player);
        if (cardIndex.HasValue)
        {
            if (cardIndex.Value < 0 || cardIndex.Value >= pile.Cards.Count)
            {
                throw new InvalidActionException($"Card index {cardIndex.Value} out of range (0..{pile.Cards.Count - 1}) in {pileType}.");
            }
            return pile.Cards[cardIndex.Value];
        }

        if (!string.IsNullOrWhiteSpace(cardId))
        {
            CardModel? template = ModelLookupHelper.FindCard(cardId);
            CardModel? match = pile.Cards.FirstOrDefault(c =>
                (template != null && c.Id == template.Id) ||
                string.Equals(c.Id.Entry, cardId.Trim(), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(c.Id.ToString(), cardId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                return match;
            }
            throw new InvalidActionException($"Card '{cardId}' not found in {pileType}.");
        }

        if (pile.Cards.Count == 0)
        {
            throw new InvalidActionException($"Pile {pileType} is empty.");
        }
        return pile.Cards[0];
    }

    private static PowerModel? FindPowerAnywhere(string idOrEntry)
    {
        PowerModel? direct = ModelLookupHelper.FindPower(idOrEntry);
        if (direct != null)
        {
            return direct;
        }

        IEnumerable<PowerModel> debugPowers = ModelDb.AllAbstractModelSubtypes
            .Where(static t => t.IsSubclassOf(typeof(PowerModel)))
            .Select(ModelDb.DebugPower);
        return ModelLookupHelper.FindModel(debugPowers, idOrEntry);
    }

    private static void OnGodModeCombatSetUp(CombatState state)
    {
        if (_godModePlayer != null && RunManager.Instance is { IsInProgress: true })
        {
            Player? me = LocalContext.GetMe(state.RunState);
            if (me == _godModePlayer)
            {
                TaskHelper.RunSafely(ApplyGodModeAsync(_godModePlayer));
            }
        }
    }

    private static async Task ApplyGodModeAsync(Player player)
    {
        Creature c = player.Creature;
        await PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), c, 999999999m, c, null);
        await PowerCmd.Apply<BufferPower>(new ThrowingPlayerChoiceContext(), c, 999999999m, c, null);
        await PowerCmd.Apply<RegenPower>(new ThrowingPlayerChoiceContext(), c, 999999999m, c, null);
    }

    private static async Task RemoveGodModeAsync(Player player)
    {
        Creature c = player.Creature;
        await PowerCmd.Remove<StrengthPower>(c);
        await PowerCmd.Remove<BufferPower>(c);
        await PowerCmd.Remove<RegenPower>(c);
    }
}
