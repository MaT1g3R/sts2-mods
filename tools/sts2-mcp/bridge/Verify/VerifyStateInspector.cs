using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using Sts2McpBridge.Config;
using Sts2McpBridge.Runtime;
using Sts2McpBridge.State;

namespace Sts2McpBridge.Verify;

public static class VerifyStateInspector
{
    private static readonly FieldInfo? CurrentStateField =
        typeof(MonsterMoveStateMachine).GetField("_currentState", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? PerformedFirstMoveField =
        typeof(MonsterMoveStateMachine).GetField("_performedFirstMove", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? CrystalEntityField =
        typeof(NCrystalSphereScreen).GetField("_entity", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? CrystalRevealedField =
        typeof(CrystalSphereMinigame).GetField("_revealed", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? ActionQueuesField =
        typeof(ActionQueueSet).GetField("_actionQueues", BindingFlags.Instance | BindingFlags.NonPublic);

    public static object InspectRng()
    {
        RunManager runManager = RunManager.Instance ?? throw new InvalidActionException("RunManager is unavailable.");
        RunState? runState = runManager.DebugOnlyGetState();
        if (!runManager.IsInProgress || runState == null)
        {
            throw new InvalidActionException("No run is currently in progress.");
        }

        return BuildRngPayload(runState);
    }

    public static object InspectStateFull()
    {
        FairPlayGameState fairPlay = FairPlayProjector.ProjectGameState(BridgeMode.Verify);
        RunManager? runManager = RunManager.Instance;
        RunState? runState = runManager?.DebugOnlyGetState();
        CombatManager? combatManager = CombatManager.Instance;
        CombatState? combatState = combatManager?.DebugOnlyGetState();
        Player? me = runState != null ? LocalContext.GetMe(runState) : null;
        bool inRun = runManager is { IsInProgress: true } && runState != null && me != null;

        CardSnapshot[]? trueDrawPile = null;
        if (inRun && combatManager is { IsInProgress: true } && me != null)
        {
            trueDrawPile = PileType.Draw.GetPile(me).Cards
                .Select((card, idx) => FairPlayProjector.ProjectCard(card, idx, PileType.Draw, null))
                .ToArray();
        }

        object? monstersInternal = null;
        if (inRun && combatManager is { IsInProgress: true } && combatState != null)
        {
            monstersInternal = combatState.Enemies
                .Where(static e => e.Monster != null)
                .Select(ProjectMonsterInternal)
                .ToArray();
        }

        object? crystalSphere = InspectCrystalSphereUnredacted();
        object? actionQueue = inRun && runManager != null ? ProjectActionQueue(runManager) : null;

        SaveManager? saveManager = TryGetSaveManager();
        object saveInfo = new
        {
            is_profile_initialized = saveManager?.IsProfileInitialized ?? false,
            current_profile_id = saveManager is { IsProfileInitialized: true } ? saveManager.CurrentProfileId : (int?)null,
            has_run_save = saveManager?.HasRunSave ?? false,
            should_save = runManager?.ShouldSave ?? false,
            fast_mode = saveManager?.PrefsSave?.FastMode.ToString(),
            is_replay_session = FairPlayRedaction.DetectReplaySessionActive(),
        };

        return new
        {
            fair_play = fairPlay,
            true_draw_pile = trueDrawPile,
            monsters_internal = monstersInternal,
            crystal_sphere_unredacted = crystalSphere,
            action_queue = actionQueue,
            extra_fields = inRun && runState != null ? runState.ExtraFields.ToSerializable() : null,
            save_manager = saveInfo,
            rng = inRun && runState != null ? BuildRngPayload(runState) : null,
        };
    }

    private static object BuildRngPayload(RunState runState)
    {
        var playerRngs = runState.Players.Select(static p => new
        {
            net_id = p.NetId,
            character_id = p.Character.Id.Entry,
            rng = p.PlayerRng.ToSerializable(),
            relic_grab_bag = p.RelicGrabBag.ToSerializable(),
            odds = new
            {
                card_rarity_offset = p.PlayerOdds.CardRarity.CurrentValue,
                potion_reward_odds = p.PlayerOdds.PotionReward.CurrentValue,
            },
        }).ToArray();

        return new
        {
            run_rng = runState.Rng.ToSerializable(),
            shared_relic_grab_bag = runState.SharedRelicGrabBag.ToSerializable(),
            run_odds = new
            {
                monster_odds = runState.Odds.UnknownMapPoint.MonsterOdds,
                elite_odds = runState.Odds.UnknownMapPoint.EliteOdds,
                treasure_odds = runState.Odds.UnknownMapPoint.TreasureOdds,
                shop_odds = runState.Odds.UnknownMapPoint.ShopOdds,
                event_odds = runState.Odds.UnknownMapPoint.EventOdds,
            },
            players = playerRngs,
        };
    }

    private static object ProjectMonsterInternal(Creature enemy)
    {
        MonsterModel monster = enemy.Monster!;
        MonsterMoveStateMachine? sm = monster.MoveStateMachine;
        MonsterState? currentState = sm != null ? CurrentStateField?.GetValue(sm) as MonsterState : null;
        bool performedFirstMove = sm != null && PerformedFirstMoveField?.GetValue(sm) is bool b && b;

        return new
        {
            combat_id = enemy.CombatId,
            monster_id = monster.Id.ToString(),
            entry = monster.Id.Entry,
            next_move_id = monster.NextMove?.Id,
            current_state_id = currentState?.Id,
            performed_first_move = performedFirstMove,
            state_log = sm?.StateLog.Select(static s => s.Id).ToArray() ?? Array.Empty<string>(),
            rng = monster.Rng.ToSerializable(),
        };
    }

    private static object? InspectCrystalSphereUnredacted()
    {
        if (NOverlayStack.Instance?.Peek() is not NCrystalSphereScreen screen)
        {
            return null;
        }

        if (CrystalEntityField?.GetValue(screen) is not CrystalSphereMinigame game)
        {
            return null;
        }

        var cells = new List<object>();
        Vector2I size = game.GridSize;
        for (int y = 0; y < size.Y; y++)
        {
            for (int x = 0; x < size.X; x++)
            {
                CrystalSphereCell cell = game.cells[x, y];
                cells.Add(new
                {
                    x,
                    y,
                    is_hidden = cell.IsHidden,
                    item_type = cell.Item?.GetType().Name,
                });
            }
        }

        var revealedSet = (CrystalRevealedField?.GetValue(game) as IEnumerable<CrystalSphereItem>)?.ToHashSet();
        var items = game.Items.Select(item => new
        {
            type = item.GetType().Name,
            x = item.Position.X,
            y = item.Position.Y,
            width = item.Size.X,
            height = item.Size.Y,
            is_good = item.IsGood,
            is_revealed = revealedSet?.Contains(item) ?? false,
        }).ToArray();

        return new
        {
            width = size.X,
            height = size.Y,
            divination_count = game.DivinationCount,
            tool = game.CrystalSphereTool.ToString(),
            cells,
            items,
        };
    }

    private static object ProjectActionQueue(RunManager runManager)
    {
        ActionExecutor? executor = runManager.ActionExecutor;
        ActionQueueSet? queueSet = runManager.ActionQueueSet;
        GameAction? current = executor?.CurrentlyRunningAction;

        var queues = new List<object>();
        if (queueSet != null && ActionQueuesField?.GetValue(queueSet) is IList rawQueues)
        {
            foreach (object? q in rawQueues)
            {
                if (q == null)
                {
                    continue;
                }
                Type qt = q.GetType();
                ulong ownerId = qt.GetField("ownerId", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(q) is ulong oid ? oid : 0;
                bool isPaused = qt.GetField("isPaused", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(q) is bool p && p;
                var actionList = new List<object>();
                if (qt.GetField("actions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(q) is IEnumerable actions)
                {
                    foreach (object? act in actions)
                    {
                        if (act is GameAction ga)
                        {
                            actionList.Add(new
                            {
                                id = ga.Id,
                                type = ga.GetType().Name,
                                state = ga.State.ToString(),
                                action_type = ga.ActionType.ToString(),
                            });
                        }
                    }
                }
                queues.Add(new
                {
                    owner_id = ownerId,
                    is_paused = isPaused,
                    actions = actionList,
                });
            }
        }

        return new
        {
            executor_is_running = executor?.IsRunning ?? false,
            executor_is_paused = executor?.IsPaused ?? false,
            currently_running_action = current == null
                ? null
                : new
                {
                    id = current.Id,
                    type = current.GetType().Name,
                    state = current.State.ToString(),
                },
            queue_is_empty = queueSet?.IsEmpty ?? true,
            was_reset = queueSet?.WasReset ?? false,
            next_action_id = queueSet?.NextActionId ?? 0,
            queues,
        };
    }

    private static SaveManager? TryGetSaveManager()
    {
        try
        {
            return SaveManager.Instance;
        }
        catch
        {
            return null;
        }
    }
}
