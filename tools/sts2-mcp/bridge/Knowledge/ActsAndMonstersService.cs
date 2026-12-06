using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;

namespace Sts2McpBridge.Knowledge;

public sealed record EncounterKnowledgeDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("entry")] string Entry,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("room_type")] string RoomType,
    [property: JsonPropertyName("is_weak")] bool IsWeak,
    [property: JsonPropertyName("tags")] IReadOnlyList<string> Tags,
    [property: JsonPropertyName("monsters")] IReadOnlyList<string> Monsters);

public sealed record ActKnowledgeDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("entry")] string Entry,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("weak_encounters")] IReadOnlyList<EncounterKnowledgeDto> WeakEncounters,
    [property: JsonPropertyName("regular_encounters")] IReadOnlyList<EncounterKnowledgeDto> RegularEncounters,
    [property: JsonPropertyName("elite_encounters")] IReadOnlyList<EncounterKnowledgeDto> EliteEncounters,
    [property: JsonPropertyName("boss_encounters")] IReadOnlyList<EncounterKnowledgeDto> BossEncounters,
    [property: JsonPropertyName("events")] IReadOnlyList<string> Events,
    [property: JsonPropertyName("ancients")] IReadOnlyList<string> Ancients);

public sealed record ActsAndEncountersResult(
    [property: JsonPropertyName("acts")] IReadOnlyList<ActKnowledgeDto> Acts,
    [property: JsonPropertyName("event_encounters")] IReadOnlyList<EncounterKnowledgeDto> EventEncounters);

public sealed record MonsterIntentKnowledgeDto(
    [property: JsonPropertyName("intent_type")] string IntentType,
    [property: JsonPropertyName("repeats")] int? Repeats);

public sealed record MonsterBranchDto(
    [property: JsonPropertyName("target_state_id")] string TargetStateId,
    [property: JsonPropertyName("repeat_type")] string? RepeatType,
    [property: JsonPropertyName("max_times")] int? MaxTimes,
    [property: JsonPropertyName("cooldown")] int? Cooldown,
    [property: JsonPropertyName("weight")] float? Weight);

public sealed record MonsterStateKnowledgeDto(
    [property: JsonPropertyName("state_id")] string StateId,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("follow_up_state_id")] string? FollowUpStateId,
    [property: JsonPropertyName("must_perform_once")] bool? MustPerformOnce,
    [property: JsonPropertyName("intents")] IReadOnlyList<MonsterIntentKnowledgeDto>? Intents,
    [property: JsonPropertyName("branches")] IReadOnlyList<MonsterBranchDto>? Branches);

public sealed record MonsterMovesetResult(
    [property: JsonPropertyName("monster_id")] string MonsterId,
    [property: JsonPropertyName("entry")] string Entry,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("min_initial_hp")] int MinInitialHp,
    [property: JsonPropertyName("max_initial_hp")] int MaxInitialHp,
    [property: JsonPropertyName("states")] IReadOnlyList<MonsterStateKnowledgeDto> States);

public static class ActsAndMonstersService
{
    private static readonly MethodInfo? GenerateMoveStateMachineMethod =
        typeof(MonsterModel).GetMethod("GenerateMoveStateMachine", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    public static ActsAndEncountersResult LookupActsAndEncounters(string? actId = null, string? encounterId = null)
    {
        List<ActKnowledgeDto> acts = new List<ActKnowledgeDto>();
        foreach (ActModel act in ModelLookupHelper.AllActs())
        {
            if (!string.IsNullOrWhiteSpace(actId) &&
                !string.Equals(act.Id.ToString(), actId.Trim(), StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(act.Id.Entry, actId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            IEnumerable<EncounterKnowledgeDto> FilterEncounters(IEnumerable<EncounterModel> src) =>
                src.Where(e => MatchesEncounter(e, encounterId)).Select(ProjectEncounter);

            acts.Add(new ActKnowledgeDto(
                Id: act.Id.ToString(),
                Entry: act.Id.Entry,
                Title: SafeLoc(act.Title),
                WeakEncounters: FilterEncounters(act.AllWeakEncounters).ToArray(),
                RegularEncounters: FilterEncounters(act.AllRegularEncounters).ToArray(),
                EliteEncounters: FilterEncounters(act.AllEliteEncounters).ToArray(),
                BossEncounters: FilterEncounters(act.BossDiscoveryOrder).ToArray(),
                Events: act.AllEvents.Select(static e => e.Id.ToString()).OrderBy(static x => x, StringComparer.Ordinal).ToArray(),
                Ancients: act.AllAncients.Select(static a => a.Id.ToString()).OrderBy(static x => x, StringComparer.Ordinal).ToArray()));
        }

        EncounterKnowledgeDto[] eventEncounters = ModelDb.EventEncounters
            .Where(e => MatchesEncounter(e, encounterId))
            .Select(ProjectEncounter)
            .ToArray();

        return new ActsAndEncountersResult(acts, eventEncounters);
    }

    public static MonsterMovesetResult LookupMonsterMoveset(string monsterId)
    {
        if (string.IsNullOrWhiteSpace(monsterId))
        {
            throw new ArgumentException("Parameter 'monster_id' is required.");
        }

        MonsterModel canonical = ModelLookupHelper.FindMonster(monsterId)
            ?? throw new ArgumentException($"Monster '{monsterId}' was not found in ModelDb.");

        // Always operate on a fresh canonical/mutable instance without reading live combat RNG.
        MonsterModel sample = canonical.ToMutable();
        MonsterMoveStateMachine machine = GenerateMoveStateMachineMethod?.Invoke(sample, null) as MonsterMoveStateMachine
            ?? throw new InvalidOperationException($"Failed to invoke GenerateMoveStateMachine for '{canonical.Id}'.");

        List<MonsterStateKnowledgeDto> states = new List<MonsterStateKnowledgeDto>(machine.States.Count);
        foreach (KeyValuePair<string, MonsterState> kvp in machine.States.OrderBy(static p => p.Key, StringComparer.Ordinal))
        {
            MonsterState st = kvp.Value;
            if (st is MoveState move)
            {
                states.Add(new MonsterStateKnowledgeDto(
                    StateId: move.StateId,
                    Kind: "MoveState",
                    FollowUpStateId: move.FollowUpState?.Id ?? move.FollowUpStateId,
                    MustPerformOnce: move.MustPerformOnceBeforeTransitioning,
                    Intents: move.Intents.Select(static i => new MonsterIntentKnowledgeDto(
                        IntentType: i.IntentType.ToString(),
                        Repeats: i is AttackIntent atk ? atk.Repeats : null)).ToArray(),
                    Branches: null));
            }
            else if (st is RandomBranchState randomBranch)
            {
                states.Add(new MonsterStateKnowledgeDto(
                    StateId: randomBranch.StateId,
                    Kind: "RandomBranchState",
                    FollowUpStateId: null,
                    MustPerformOnce: null,
                    Intents: null,
                    Branches: randomBranch.States.Select(static b => new MonsterBranchDto(
                        TargetStateId: b.stateId,
                        RepeatType: b.repeatType.ToString(),
                        MaxTimes: b.maxTimes,
                        Cooldown: b.cooldown,
                        Weight: TryEvalWeight(b))).ToArray()));
            }
            else if (st is ConditionalBranchState condBranch)
            {
                IEnumerable<object>? rawBranches = typeof(ConditionalBranchState)
                    .GetProperty("States", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.GetValue(condBranch) as System.Collections.IEnumerable is { } enumerable
                    ? enumerable.Cast<object>()
                    : Array.Empty<object>();

                FieldInfo? idField = null;
                List<MonsterBranchDto> branchDtos = new List<MonsterBranchDto>();
                foreach (object item in rawBranches)
                {
                    idField ??= item.GetType().GetField("id", BindingFlags.Instance | BindingFlags.Public);
                    string targetId = idField?.GetValue(item) as string ?? string.Empty;
                    branchDtos.Add(new MonsterBranchDto(targetId, "Conditional", null, null, null));
                }

                states.Add(new MonsterStateKnowledgeDto(
                    StateId: condBranch.BranchId,
                    Kind: "ConditionalBranchState",
                    FollowUpStateId: null,
                    MustPerformOnce: null,
                    Intents: null,
                    Branches: branchDtos));
            }
            else
            {
                states.Add(new MonsterStateKnowledgeDto(
                    StateId: st.Id,
                    Kind: st.GetType().Name,
                    FollowUpStateId: null,
                    MustPerformOnce: null,
                    Intents: null,
                    Branches: null));
            }
        }

        return new MonsterMovesetResult(
            MonsterId: canonical.Id.ToString(),
            Entry: canonical.Id.Entry,
            Name: SafeLoc(canonical.Title),
            MinInitialHp: canonical.MinInitialHp,
            MaxInitialHp: canonical.MaxInitialHp,
            States: states);
    }

    private static float? TryEvalWeight(RandomBranchState.StateWeight weight)
    {
        try
        {
            return weight.GetWeight();
        }
        catch
        {
            return null;
        }
    }

    private static bool MatchesEncounter(EncounterModel encounter, string? encounterId)
    {
        if (string.IsNullOrWhiteSpace(encounterId))
        {
            return true;
        }

        string target = encounterId.Trim();
        return string.Equals(encounter.Id.ToString(), target, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(encounter.Id.Entry, target, StringComparison.OrdinalIgnoreCase);
    }

    private static EncounterKnowledgeDto ProjectEncounter(EncounterModel encounter)
    {
        return new EncounterKnowledgeDto(
            Id: encounter.Id.ToString(),
            Entry: encounter.Id.Entry,
            Name: SafeLoc(encounter.Title),
            RoomType: encounter.RoomType.ToString(),
            IsWeak: encounter.IsWeak,
            Tags: encounter.Tags.Select(static t => t.ToString()).ToArray(),
            Monsters: encounter.AllPossibleMonsters.Select(static m => m.Id.ToString()).Distinct().ToArray());
    }

    private static string SafeLoc(LocString? loc)
    {
        if (loc == null)
        {
            return string.Empty;
        }
        try
        {
            return loc.GetFormattedText() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
