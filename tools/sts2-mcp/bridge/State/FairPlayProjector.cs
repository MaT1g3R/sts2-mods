using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Entities.Rewards;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Events.Custom;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using Sts2McpBridge.Config;
using Sts2McpBridge.Runtime;

namespace Sts2McpBridge.State;

public static class FairPlayProjector
{
    private static readonly FieldInfo? ChooseACardCardsField =
        typeof(NChooseACardSelectionScreen).GetField("_cards", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? ChooseACardCanSkipField =
        typeof(NChooseACardSelectionScreen).GetField("_canSkip", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? CombatPilePrefsField =
        typeof(NCombatPileCardSelectScreen).GetField("_prefs", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? CombatPileSelectedField =
        typeof(NCombatPileCardSelectScreen).GetField("_selectedCards", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? CombatPileGridField =
        typeof(NCombatPileCardSelectScreen).GetField("_grid", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);

    private static readonly FieldInfo? SimpleSelectPrefsField =
        typeof(NSimpleCardSelectScreen).GetField("_prefs", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? SimpleSelectSelectedField =
        typeof(NSimpleCardSelectScreen).GetField("_selectedCards", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? SimpleSelectGridField =
        typeof(NSimpleCardSelectScreen).GetField("_grid", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);

    private static readonly FieldInfo? HandPrefsField =
        typeof(NPlayerHand).GetField("_prefs", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? HandSelectedField =
        typeof(NPlayerHand).GetField("_selectedCards", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? CardRewardOptionsField =
        typeof(NCardRewardSelectionScreen).GetField("_options", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? CardRewardExtrasField =
        typeof(NCardRewardSelectionScreen).GetField("_extraOptions", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? RewardsButtonsField =
        typeof(NRewardsScreen).GetField("_rewardButtons", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? RewardsProceedField =
        typeof(NRewardsScreen).GetField("_proceedButton", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? BundleListField =
        typeof(NChooseABundleSelectionScreen).GetField("_bundles", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? BundleCanSkipField =
        typeof(NChooseABundleSelectionScreen).GetField("_canSkip", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? RelicSelectionListField =
        typeof(NChooseARelicSelection).GetField("_relics", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? CrystalEntityField =
        typeof(NCrystalSphereScreen).GetField("_entity", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? CrystalProceedField =
        typeof(NCrystalSphereScreen).GetField("_proceedButton", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly PropertyInfo? CrystalHoveredField =
        typeof(CrystalSphereMinigame).GetProperty("HoveredCell", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private static readonly FieldInfo? TreasureChestButtonField =
        typeof(NTreasureRoom).GetField("_chestButton", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? TreasureRelicCollectionField =
        typeof(NTreasureRoom).GetField("_relicCollection", BindingFlags.Instance | BindingFlags.NonPublic);

    public static FairPlayGameState ProjectGameState(BridgeMode mode)
    {
        PhaseSignals signals = PhaseClassifier.CollectLiveSignals();
        PhaseClassification phase = PhaseClassifier.Classify(signals);

        NGame? game = NGame.Instance;
        RunManager? runManager = RunManager.Instance;
        CombatManager? combatManager = CombatManager.Instance;
        RunState? runState = runManager?.DebugOnlyGetState();
        CombatState? combatState = combatManager?.DebugOnlyGetState();
        Player? me = runState != null ? LocalContext.GetMe(runState) : null;

        bool inRun = signals.InRun && runState != null && me != null;

        PlayerSnapshot? playerSnap = inRun && me != null ? ProjectPlayer(me) : null;
        CombatSnapshot? combatSnap = inRun && me != null && combatState != null && signals.CombatInProgress
            ? ProjectCombat(combatState, me)
            : null;
        CombatChoiceSnapshot? choiceSnap = phase.Phase == BridgePhase.CombatChoice
            ? ProjectCombatChoice(phase.Subphase, me, combatState)
            : null;
        OverlaySnapshot? overlaySnap = phase.Phase == BridgePhase.Overlay
            ? ProjectOverlay(me)
            : null;
        ModalSnapshot? modalSnap = phase.Phase == BridgePhase.Modal
            ? ProjectModal(game)
            : null;
        MapResponse? mapSnap = inRun && runState != null && (phase.Phase == BridgePhase.RoomMap || NMapScreen.Instance != null)
            ? ProjectMap(runState)
            : null;

        EventSnapshot? eventSnap = inRun && phase.Phase == BridgePhase.RoomEvent
            ? ProjectEvent(runState)
            : null;
        ShopSnapshot? shopSnap = inRun && me != null && (phase.Phase == BridgePhase.RoomShop || (phase.Phase == BridgePhase.RoomEvent && phase.Subphase == "FakeMerchant"))
            ? ProjectShop(me)
            : null;
        RestSiteSnapshot? restSnap = inRun && phase.Phase == BridgePhase.RoomRestSite
            ? ProjectRestSite()
            : null;
        TreasureSnapshot? treasureSnap = inRun && phase.Phase == BridgePhase.RoomTreasure
            ? ProjectTreasure()
            : null;
        SubmenuSnapshot? submenuSnap = phase.Phase == BridgePhase.Submenu
            ? ProjectSubmenu(game)
            : null;
        CapstoneSnapshot? capstoneSnap = phase.Phase == BridgePhase.Capstone
            ? ProjectCapstone(me)
            : null;

        return new FairPlayGameState
        {
            Phase = phase.Phase.ToString(),
            Subphase = phase.Subphase,
            ScreenName = phase.ScreenName,
            Mode = mode.ToWireString(),
            IsQuiescent = phase.IsQuiescent,
            IsReplaySession = FairPlayRedaction.DetectReplaySessionActive(),
            InRun = inRun,
            GameMode = inRun && runState != null ? runState.GameMode.ToString().ToLowerInvariant() : null,
            Ascension = inRun && runState != null ? runState.AscensionLevel : null,
            ActIndex = inRun && runState != null ? runState.CurrentActIndex : null,
            ActId = inRun && runState != null ? runState.Act.Id.ToString() : null,
            ActTitle = inRun && runState != null ? SafeLocText(runState.Act.Title) : null,
            ActBossId = inRun && runState != null ? runState.Act.BossEncounter?.Id.ToString() : null,
            ActFloor = inRun && runState != null ? runState.ActFloor : null,
            TotalFloor = inRun && runState != null ? runState.TotalFloor : null,
            Modifiers = inRun && runState != null ? runState.Modifiers.Select(static m => m.Id.Entry).ToArray() : null,
            Player = playerSnap,
            Combat = combatSnap,
            CombatChoice = choiceSnap,
            Overlay = overlaySnap,
            Modal = modalSnap,
            Map = mapSnap,
            Event = eventSnap,
            Shop = shopSnap,
            RestSite = restSnap,
            Treasure = treasureSnap,
            Submenu = submenuSnap,
            Capstone = capstoneSnap,
        };
    }

    public static DeckResponse ProjectDeck()
    {
        RunState? runState = RunManager.Instance?.DebugOnlyGetState();
        Player? me = runState != null ? LocalContext.GetMe(runState) : null;
        if (runState == null || me == null)
        {
            return new DeckResponse(false, 0, Array.Empty<CardSnapshot>());
        }

        CardSnapshot[] cards = me.Deck.Cards
            .Select((card, idx) => ProjectCard(card, idx, PileType.Deck, null))
            .ToArray();

        return new DeckResponse(true, cards.Length, cards);
    }

    public static CombatPilesResponse ProjectCombatPiles(string? pileFilter = null)
    {
        CombatState? combatState = CombatManager.Instance?.DebugOnlyGetState();
        Player? me = combatState != null ? LocalContext.GetMe(combatState) : null;
        PlayerCombatState? pcs = me?.PlayerCombatState;
        if (combatState == null || me == null || pcs == null || !(CombatManager.Instance?.IsInProgress ?? false))
        {
            return new CombatPilesResponse(
                false,
                Array.Empty<CardSnapshot>(),
                Array.Empty<CardSnapshot>(),
                Array.Empty<CardSnapshot>(),
                Array.Empty<CardSnapshot>(),
                Array.Empty<CardSnapshot>());
        }

        string filter = pileFilter?.ToLowerInvariant() ?? "all";
        bool Want(string name) => filter == "all" || filter == name;

        CardSnapshot[] hand = Want("hand") ? ProjectPile(pcs.Hand, PileType.Hand) : Array.Empty<CardSnapshot>();
        CardSnapshot[] draw = Want("draw") ? ProjectDrawPileFair(pcs.DrawPile) : Array.Empty<CardSnapshot>();
        CardSnapshot[] discard = Want("discard") ? ProjectPile(pcs.DiscardPile, PileType.Discard) : Array.Empty<CardSnapshot>();
        CardSnapshot[] exhaust = Want("exhaust") ? ProjectPile(pcs.ExhaustPile, PileType.Exhaust) : Array.Empty<CardSnapshot>();
        CardSnapshot[] play = Want("play") ? ProjectPile(pcs.PlayPile, PileType.Play) : Array.Empty<CardSnapshot>();

        return new CombatPilesResponse(true, hand, draw, discard, exhaust, play);
    }

    public static MapResponse ProjectMap(RunState? runState = null)
    {
        runState ??= RunManager.Instance?.DebugOnlyGetState();
        if (runState == null || runState.Map == null)
        {
            return new MapResponse(
                false,
                false,
                0,
                string.Empty,
                null,
                null,
                Array.Empty<MapCoordDto>(),
                Array.Empty<MapNodeSnapshot>());
        }

        NMapScreen? mapScreen = NMapScreen.Instance;
        MapCoord? current = runState.CurrentMapCoord;
        List<MapNodeSnapshot> nodes = new List<MapNodeSnapshot>();
        List<MapCoordDto> travelable = new List<MapCoordDto>();

        Dictionary<MapCoord, NMapPoint>? uiPoints = typeof(NMapScreen)
            .GetField("_mapPointDictionary", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(mapScreen) as Dictionary<MapCoord, NMapPoint>;

        foreach (MapPoint pt in runState.Map.GetAllMapPoints())
        {
            string stateName = "Untraveled";
            if (uiPoints != null && uiPoints.TryGetValue(pt.coord, out NMapPoint? uiPt))
            {
                stateName = uiPt.State.ToString();
                if (uiPt.State == MapPointState.Travelable)
                {
                    travelable.Add(new MapCoordDto(pt.coord.row, pt.coord.col));
                }
            }
            else if (runState.VisitedMapCoords.Contains(pt.coord))
            {
                stateName = "Traveled";
            }

            nodes.Add(FairPlayRedaction.ProjectMapNode(
                pt.coord.row,
                pt.coord.col,
                pt.PointType,
                stateName,
                pt.Children.Select(static c => c.coord).ToArray(),
                current.HasValue && current.Value.Equals(pt.coord)));
        }

        return new MapResponse(
            IsOpen: mapScreen?.IsOpen ?? false,
            IsTravelEnabled: mapScreen?.IsTravelEnabled ?? false,
            ActIndex: runState.CurrentActIndex,
            ActId: runState.Act.Id.ToString(),
            BossId: runState.Act.BossEncounter?.Id.ToString(),
            CurrentCoord: current.HasValue ? new MapCoordDto(current.Value.row, current.Value.col) : null,
            TravelableCoords: travelable.OrderBy(static c => c.Row).ThenBy(static c => c.Col).ToArray(),
            Nodes: nodes.OrderBy(static n => n.Row).ThenBy(static n => n.Col).ToArray());
    }

    public static RelicsAndPotionsResponse ProjectRelicsAndPotions()
    {
        RunState? runState = RunManager.Instance?.DebugOnlyGetState();
        Player? me = runState != null ? LocalContext.GetMe(runState) : null;
        if (runState == null || me == null)
        {
            return new RelicsAndPotionsResponse(false, 0, false, Array.Empty<RelicSnapshot>(), Array.Empty<PotionSnapshot?>());
        }

        RelicSnapshot[] relics = me.Relics.Select(ProjectRelic).ToArray();
        PotionSnapshot?[] potions = ProjectPotions(me);

        return new RelicsAndPotionsResponse(
            InRun: true,
            MaxPotionSlots: me.MaxPotionCount,
            CanUseOrRemovePotions: me.CanUseOrRemovePotions,
            Relics: relics,
            Potions: potions);
    }

    public static HoverTipsResponse ProjectHoverTips(
        IReadOnlyList<string>? cardIds,
        IReadOnlyList<string>? relicIds,
        IReadOnlyList<string>? potionIds,
        IReadOnlyList<string>? powerIds,
        IReadOnlyList<string>? keywords)
    {
        Dictionary<string, HoverTipSnapshot> seen = new Dictionary<string, HoverTipSnapshot>(StringComparer.Ordinal);
        void AddTip(IHoverTip tip)
        {
            HoverTipSnapshot snap = ConvertHoverTip(tip);
            seen.TryAdd(snap.Id, snap);
        }

        if (cardIds != null)
        {
            foreach (string rawId in cardIds)
            {
                CardModel? card = Knowledge.ModelLookupHelper.FindCard(rawId);
                if (card == null)
                {
                    continue;
                }
                foreach (IHoverTip tip in card.HoverTips)
                {
                    AddTip(tip);
                }
            }
        }

        if (relicIds != null)
        {
            RunState? runState = RunManager.Instance?.DebugOnlyGetState();
            Player? me = runState != null ? LocalContext.GetMe(runState) : null;
            foreach (string rawId in relicIds)
            {
                RelicModel? relic = me?.Relics.FirstOrDefault(r =>
                    string.Equals(r.Id.ToString(), rawId.Trim(), StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(r.Id.Entry, rawId.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? Knowledge.ModelLookupHelper.FindRelic(rawId);
                if (relic == null)
                {
                    continue;
                }
                foreach (IHoverTip tip in relic.HoverTips)
                {
                    AddTip(tip);
                }
            }
        }

        if (potionIds != null)
        {
            foreach (string rawId in potionIds)
            {
                PotionModel? potion = Knowledge.ModelLookupHelper.FindPotion(rawId);
                if (potion == null)
                {
                    continue;
                }
                foreach (IHoverTip tip in potion.HoverTips)
                {
                    AddTip(tip);
                }
            }
        }

        if (powerIds != null)
        {
            foreach (string rawId in powerIds)
            {
                PowerModel? power = Knowledge.ModelLookupHelper.FindPower(rawId);
                if (power == null)
                {
                    continue;
                }
                AddTip(HoverTipFactory.FromPower(power));
                foreach (IHoverTip tip in power.GetExtraHoverTips())
                {
                    AddTip(tip);
                }
            }
        }

        if (keywords != null)
        {
            foreach (string kwName in keywords)
            {
                if (Enum.TryParse(kwName, ignoreCase: true, out CardKeyword kw) && kw != CardKeyword.None)
                {
                    AddTip(HoverTipFactory.FromKeyword(kw));
                }
            }
        }

        return new HoverTipsResponse(seen.Values.ToArray());
    }

    private static HoverTipSnapshot ConvertHoverTip(IHoverTip tip)
    {
        if (tip is CardHoverTip cardTip)
        {
            return new HoverTipSnapshot(
                Id: cardTip.Id,
                Title: SafeString(() => cardTip.Card.Title),
                Description: SafeString(() => cardTip.Card.Description.GetFormattedText()),
                IsDebuff: cardTip.IsDebuff,
                CanonicalModelId: cardTip.CanonicalModel.Id.ToString());
        }

        if (tip is HoverTip ht)
        {
            return new HoverTipSnapshot(
                Id: ht.Id,
                Title: ht.Title,
                Description: ht.Description,
                IsDebuff: ht.IsDebuff,
                CanonicalModelId: ht.CanonicalModel?.Id.ToString());
        }

        return new HoverTipSnapshot(tip.Id, null, tip.Id, tip.IsDebuff, tip.CanonicalModel?.Id.ToString());
    }

    private static PlayerSnapshot ProjectPlayer(Player me)
    {
        PlayerCombatState? pcs = me.PlayerCombatState;
        OrbSnapshot[]? orbs = null;
        int? orbCap = null;
        if (pcs?.OrbQueue != null && pcs.OrbQueue.Capacity > 0)
        {
            orbCap = pcs.OrbQueue.Capacity;
            orbs = pcs.OrbQueue.Orbs
                .Select((orb, idx) => new OrbSnapshot(
                    SlotIndex: idx,
                    Id: orb.Id.ToString(),
                    Entry: orb.Id.Entry,
                    Title: SafeLocText(orb.Title),
                    PassiveValue: orb.PassiveVal,
                    EvokeValue: orb.EvokeVal,
                    Description: FormatOrbDescription(orb)))
                .ToArray();
        }

        return new PlayerSnapshot(
            CharacterId: me.Character.Id.ToString(),
            CharacterTitle: SafeLocText(me.Character.Title),
            Hp: me.Creature.CurrentHp,
            MaxHp: me.Creature.MaxHp,
            Block: me.Creature.Block,
            Gold: me.Gold,
            Energy: pcs?.Energy,
            MaxEnergy: pcs?.MaxEnergy,
            Stars: pcs?.Stars,
            MaxPotionSlots: me.MaxPotionCount,
            DeckCount: me.Deck.Cards.Count,
            Relics: me.Relics.Select(ProjectRelic).ToArray(),
            Potions: ProjectPotions(me),
            Powers: me.Creature.Powers.Select(ProjectPower).ToArray(),
            Orbs: orbs,
            OrbCapacity: orbCap);
    }

    private static CombatSnapshot ProjectCombat(CombatState combatState, Player me)
    {
        PlayerCombatState pcs = me.PlayerCombatState!;
        CardSnapshot[] hand = ProjectPile(pcs.Hand, PileType.Hand);
        CardSnapshot[] draw = ProjectDrawPileFair(pcs.DrawPile);
        CardSnapshot[] discard = ProjectPile(pcs.DiscardPile, PileType.Discard);
        CardSnapshot[] exhaust = ProjectPile(pcs.ExhaustPile, PileType.Exhaust);

        Creature[] combatCreatures = combatState.Creatures.ToArray();
        List<EnemySnapshot> enemies = new List<EnemySnapshot>();
        foreach (Creature enemy in combatState.Enemies)
        {
            MonsterModel? monster = enemy.Monster;
            if (monster == null)
            {
                continue;
            }

            List<EnemyIntentSnapshot> intents = new List<EnemyIntentSnapshot>();
            Creature[] targets = combatState.PlayerCreatures.ToArray();
            foreach (AbstractIntent intent in monster.NextMove.Intents)
            {
                int? dmgPerHit = null;
                int? repeats = null;
                int? totalDmg = null;
                if (intent is AttackIntent atk)
                {
                    dmgPerHit = atk.GetSingleDamage(targets, enemy);
                    repeats = atk.Repeats;
                    totalDmg = atk.GetTotalDamage(targets, enemy);
                }

                string? label = intent.IntentType is IntentType.Hidden or IntentType.Unknown
                    ? null
                    : SafeLocText(intent.GetIntentLabel(targets, enemy));

                string? title = null;
                string? desc = null;
                if (intent.IntentType is not (IntentType.Hidden or IntentType.Unknown) && intent.HasIntentTip)
                {
                    HoverTip tip = SafeStruct(() => intent.GetHoverTip(targets, enemy));
                    title = tip.Title;
                    desc = tip.Description;
                }

                intents.Add(FairPlayRedaction.ProjectEnemyIntent(
                    intent.IntentType,
                    dmgPerHit,
                    repeats,
                    totalDmg,
                    label,
                    title,
                    desc));
            }

            enemies.Add(new EnemySnapshot(
                CombatId: enemy.CombatId ?? 0,
                Index: Array.IndexOf(combatCreatures, enemy),
                MonsterId: monster.Id.ToString(),
                Name: SafeLocText(monster.Title),
                Hp: enemy.CurrentHp,
                MaxHp: enemy.MaxHp,
                Block: enemy.Block,
                IsAlive: enemy.IsAlive,
                IsStunned: enemy.IsStunned,
                Powers: enemy.Powers.Select(ProjectPower).ToArray(),
                Intents: intents));
        }

        return new CombatSnapshot(
            RoundNumber: combatState.RoundNumber,
            TurnNumber: pcs.TurnNumber,
            CurrentSide: combatState.CurrentSide.ToString(),
            EncounterId: combatState.Encounter?.Id.ToString(),
            Hand: hand,
            DrawPileCount: pcs.DrawPile.Cards.Count,
            DrawPile: draw,
            DiscardPileCount: pcs.DiscardPile.Cards.Count,
            DiscardPile: discard,
            ExhaustPileCount: pcs.ExhaustPile.Cards.Count,
            ExhaustPile: exhaust,
            Enemies: enemies);
    }

    private static CardSnapshot[] ProjectDrawPileFair(CardPile drawPile)
    {
        IReadOnlyList<CardModel> sorted = FairPlayRedaction.SortDrawPileFair(
            drawPile.Cards,
            static c => (int)c.Rarity,
            static c => c.Id.Entry,
            static c => c.CurrentUpgradeLevel);

        return sorted.Select((card, idx) => ProjectCard(card, idx, PileType.Draw, null)).ToArray();
    }

    private static CardSnapshot[] ProjectPile(CardPile pile, PileType pileType)
    {
        return pile.Cards.Select((card, idx) => ProjectCard(card, idx, pileType, null)).ToArray();
    }

    public static CardSnapshot ProjectCard(CardModel card, int index, PileType pileType, bool? isSelected)
    {
        bool canPlay = false;
        string? unplayableReason = null;
        if (pileType == PileType.Hand)
        {
            canPlay = card.CanPlay(out UnplayableReason reason, out _);
            if (!canPlay && reason != UnplayableReason.None)
            {
                unplayableReason = reason.ToString();
            }
        }

        return new CardSnapshot(
            InstanceId: card.GetHashCode(),
            Index: index,
            Id: card.Id.ToString(),
            Entry: card.Id.Entry,
            Title: SafeString(() => card.Title),
            Type: card.Type.ToString(),
            Rarity: card.Rarity.ToString(),
            TargetType: card.TargetType.ToString(),
            EnergyCost: card.EnergyCost.GetResolved(),
            CostsX: card.EnergyCost.CostsX,
            StarCost: card.CurrentStarCost,
            UpgradeLevel: card.CurrentUpgradeLevel,
            CanPlay: canPlay,
            UnplayableReason: unplayableReason,
            Keywords: card.Keywords.Select(static k => k.ToString()).OrderBy(static k => k, StringComparer.Ordinal).ToArray(),
            EnchantmentId: card.Enchantment?.Id.ToString(),
            AfflictionId: card.Affliction?.Id.ToString(),
            Description: DescribeCard(card, pileType),
            IsSelected: isSelected);
    }

    // Mirrors NCard.UpdateVisuals: preview values are display-only and otherwise keep the values computed for
    // whichever pile the card was last shown in, so cards in draw/discard can show stale Slow/Vulnerable damage.
    private static string DescribeCard(CardModel card, PileType pileType)
    {
        return SafeString(() =>
        {
            Creature? target = card.CurrentTarget;
            card.DynamicVars.ClearPreview();
            card.UpdateDynamicVarPreview(CardPreviewMode.Normal, target, card.DynamicVars);
            if (card.Enchantment != null)
            {
                card.Enchantment.DynamicVars.ClearPreview();
                card.UpdateDynamicVarPreview(CardPreviewMode.Normal, target, card.Enchantment.DynamicVars);
            }
            return card.GetDescriptionForPile(pileType, target);
        });
    }

    private static RelicSnapshot ProjectRelic(RelicModel relic)
    {
        HoverTipSnapshot[]? hoverTips = null;
        try
        {
            hoverTips = relic.HoverTips.Select(ConvertHoverTip).ToArray();
            if (hoverTips.Length == 0)
            {
                hoverTips = null;
            }
        }
        catch
        {
            hoverTips = null;
        }

        return new RelicSnapshot(
            Id: relic.Id.ToString(),
            Entry: relic.Id.Entry,
            Title: SafeLocText(relic.Title),
            Rarity: relic.Rarity.ToString(),
            Status: relic.Status.ToString(),
            Counter: relic.ShowCounter ? relic.DisplayAmount : null,
            Description: SafeLocText(relic.DynamicDescription),
            HoverTips: hoverTips);
    }

    private static PotionSnapshot?[] ProjectPotions(Player me)
    {
        List<PotionSnapshot?> list = new List<PotionSnapshot?>(me.PotionSlots.Count);
        for (int i = 0; i < me.PotionSlots.Count; i++)
        {
            PotionModel? potion = me.PotionSlots[i];
            if (potion == null)
            {
                list.Add(null);
                continue;
            }

            bool combatInProgress = CombatManager.Instance?.IsInProgress ?? false;
            bool canUse = me.CanUseOrRemovePotions &&
                          (potion.Usage == PotionUsage.AnyTime ||
                           (potion.Usage == PotionUsage.CombatOnly && combatInProgress));

            list.Add(new PotionSnapshot(
                SlotIndex: i,
                Id: potion.Id.ToString(),
                Entry: potion.Id.Entry,
                Title: SafeLocText(potion.Title),
                Rarity: potion.Rarity.ToString(),
                TargetType: potion.TargetType.ToString(),
                Usage: potion.Usage.ToString(),
                CanUse: canUse,
                Description: SafeLocText(potion.DynamicDescription)));
        }
        return list.ToArray();
    }

    private static PowerSnapshot ProjectPower(PowerModel power)
    {
        return new PowerSnapshot(
            Id: power.Id.ToString(),
            Entry: power.Id.Entry,
            Title: SafeLocText(power.Title),
            Type: power.Type.ToString(),
            Amount: power.Amount,
            Description: FormatPowerDescription(power));
    }

    private static string FormatPowerDescription(PowerModel power)
    {
        return SafeString(() =>
        {
            foreach (IHoverTip tip in power.HoverTips)
            {
                if (tip is HoverTip ht && !string.IsNullOrEmpty(ht.Description))
                {
                    return ht.Description;
                }
            }
            return SafeLocText(power.Description);
        });
    }

    private static string FormatOrbDescription(OrbModel orb)
    {
        return SafeString(() =>
        {
            foreach (IHoverTip tip in orb.HoverTips)
            {
                if (tip is HoverTip ht && !string.IsNullOrEmpty(ht.Description))
                {
                    return ht.Description;
                }
            }
            return SafeLocText(orb.Description);
        });
    }

    private static CombatChoiceSnapshot? ProjectCombatChoice(string subphase, Player? me, CombatState? combatState)
    {
        IOverlayScreen? top = NOverlayStack.Instance?.Peek();
        switch (subphase)
        {
            case "choose_card_option" when top is NChooseACardSelectionScreen chooseScreen:
            {
                IReadOnlyList<CardModel> cards = ChooseACardCardsField?.GetValue(chooseScreen) as IReadOnlyList<CardModel> ?? Array.Empty<CardModel>();
                bool canSkip = ChooseACardCanSkipField?.GetValue(chooseScreen) is bool b && b;
                return new CombatChoiceSnapshot(
                    Kind: "choose_card_option",
                    Prompt: null,
                    MinSelect: 1,
                    MaxSelect: 1,
                    RequireManualConfirmation: false,
                    CanSkip: canSkip,
                    CanConfirm: false,
                    Options: cards.Select((c, i) => ProjectCard(c, i, PileType.None, null)).ToArray(),
                    SelectedInstanceIds: Array.Empty<int>());
            }
            case "hand_selection" when NCombatRoom.Instance?.Ui?.Hand is { } hand:
            {
                IList<CardModel> selected = HandSelectedField?.GetValue(hand) as IList<CardModel> ?? Array.Empty<CardModel>();
                CardSelectorPrefs prefs = HandPrefsField?.GetValue(hand) is CardSelectorPrefs p ? p : default;
                HashSet<CardModel> selectedSet = new HashSet<CardModel>(selected);
                List<CardModel> handCards = me?.PlayerCombatState?.Hand.Cards.ToList() ?? new List<CardModel>();
                return new CombatChoiceSnapshot(
                    Kind: "hand_selection",
                    Prompt: SafeLocText(prefs.Prompt),
                    MinSelect: prefs.MinSelect,
                    MaxSelect: prefs.MaxSelect,
                    RequireManualConfirmation: prefs.RequireManualConfirmation,
                    CanSkip: prefs.MinSelect == 0,
                    CanConfirm: selected.Count >= prefs.MinSelect,
                    Options: handCards.Select((c, i) => ProjectCard(c, i, PileType.Hand, selectedSet.Contains(c))).ToArray(),
                    SelectedInstanceIds: selected.Select(static c => c.GetHashCode()).ToArray());
            }
            case "combat_pile_selection" when top is NCombatPileCardSelectScreen pileScreen:
            {
                CardSelectorPrefs prefs = CombatPilePrefsField?.GetValue(pileScreen) is CardSelectorPrefs p ? p : default;
                HashSet<CardModel> selected = CombatPileSelectedField?.GetValue(pileScreen) as HashSet<CardModel> ?? new HashSet<CardModel>();
                NCardGrid? grid = CombatPileGridField?.GetValue(pileScreen) as NCardGrid;
                IReadOnlyList<CardModel> displayed = grid?.CurrentlyDisplayedCards?.ToArray() ?? Array.Empty<CardModel>();
                return new CombatChoiceSnapshot(
                    Kind: "combat_pile_selection",
                    Prompt: SafeLocText(prefs.Prompt),
                    MinSelect: prefs.MinSelect,
                    MaxSelect: prefs.MaxSelect,
                    RequireManualConfirmation: prefs.RequireManualConfirmation,
                    CanSkip: prefs.MinSelect == 0,
                    CanConfirm: selected.Count >= Math.Min(prefs.MinSelect, displayed.Count),
                    Options: displayed.Select((c, i) => ProjectCard(c, i, PileType.None, selected.Contains(c))).ToArray(),
                    SelectedInstanceIds: selected.Select(static c => c.GetHashCode()).ToArray());
            }
            case "simple_grid_selection" when top is NSimpleCardSelectScreen simpleScreen:
                return ProjectSimpleGridChoice(simpleScreen);
            default:
                return null;
        }
    }

    private static CombatChoiceSnapshot ProjectSimpleGridChoice(NSimpleCardSelectScreen screen)
    {
        CardSelectorPrefs prefs = SimpleSelectPrefsField?.GetValue(screen) is CardSelectorPrefs p ? p : default;
        HashSet<CardModel> selected = SimpleSelectSelectedField?.GetValue(screen) as HashSet<CardModel> ?? new HashSet<CardModel>();
        NCardGrid? grid = SimpleSelectGridField?.GetValue(screen) as NCardGrid;
        IReadOnlyList<CardModel> displayed = grid?.CurrentlyDisplayedCards?.ToArray() ?? Array.Empty<CardModel>();
        return new CombatChoiceSnapshot(
            Kind: "simple_grid_selection",
            Prompt: SafeLocText(prefs.Prompt),
            MinSelect: prefs.MinSelect,
            MaxSelect: prefs.MaxSelect,
            RequireManualConfirmation: prefs.RequireManualConfirmation,
            CanSkip: prefs.MinSelect == 0,
            CanConfirm: selected.Count >= Math.Min(prefs.MinSelect, displayed.Count),
            Options: displayed.Select((c, i) => ProjectCard(c, i, PileType.None, selected.Contains(c))).ToArray(),
            SelectedInstanceIds: selected.Select(static c => c.GetHashCode()).ToArray());
    }

    private static OverlaySnapshot? ProjectOverlay(Player? me)
    {
        IOverlayScreen? top = NOverlayStack.Instance?.Peek();
        if (top == null)
        {
            return null;
        }

        if (top is NRewardsScreen rewardsScreen)
        {
            NProceedButton? proceed = RewardsProceedField?.GetValue(rewardsScreen) as NProceedButton;
            List<Control> buttons = RewardsButtonsField?.GetValue(rewardsScreen) as List<Control> ?? new List<Control>();
            List<RewardSnapshot> rewards = new List<RewardSnapshot>();
            for (int i = 0; i < buttons.Count; i++)
            {
                if (buttons[i] is NRewardButton rb && rb.Reward != null)
                {
                    rewards.Add(new RewardSnapshot(
                        Index: i,
                        RewardType: rb.Reward.GetType().Name,
                        Description: SafeLocText(rb.Reward.Description),
                        IsEnabled: rb.IsEnabled,
                        LinkedOptions: null));
                }
                else if (buttons[i] is NLinkedRewardSet linked)
                {
                    List<NRewardButton> children = new List<NRewardButton>();
                    AsyncMainThread.FindAll(linked, children);
                    rewards.Add(new RewardSnapshot(
                        Index: i,
                        RewardType: nameof(NLinkedRewardSet),
                        Description: "LinkedRewardSet",
                        IsEnabled: children.Any(static c => c.IsEnabled),
                        LinkedOptions: children.Select((c, li) => new RewardSnapshot(
                            Index: li,
                            RewardType: c.Reward?.GetType().Name ?? "Reward",
                            Description: c.Reward != null ? SafeLocText(c.Reward.Description) : string.Empty,
                            IsEnabled: c.IsEnabled,
                            LinkedOptions: null)).ToArray()));
                }
            }

            return new OverlaySnapshot(
                Kind: nameof(NRewardsScreen),
                CanProceed: proceed?.IsEnabled ?? false,
                CanSkip: proceed?.IsSkip ?? false,
                CanConfirm: null,
                PreviewVisible: null,
                MinSelect: null,
                MaxSelect: null,
                Cards: null,
                Alternatives: null,
                Rewards: rewards,
                Bundles: null,
                Relics: null,
                CrystalSphere: null);
        }

        if (top is NCardRewardSelectionScreen cardRewardScreen)
        {
            IReadOnlyList<CardCreationResult> options = CardRewardOptionsField?.GetValue(cardRewardScreen) as IReadOnlyList<CardCreationResult> ?? Array.Empty<CardCreationResult>();
            IReadOnlyList<CardRewardAlternative> extras = CardRewardExtrasField?.GetValue(cardRewardScreen) as IReadOnlyList<CardRewardAlternative> ?? Array.Empty<CardRewardAlternative>();
            return new OverlaySnapshot(
                Kind: nameof(NCardRewardSelectionScreen),
                CanProceed: null,
                CanSkip: extras.Count > 0,
                CanConfirm: null,
                PreviewVisible: null,
                MinSelect: 1,
                MaxSelect: 1,
                Cards: options.Select((o, i) => ProjectCard(o.Card, i, PileType.None, null)).ToArray(),
                Alternatives: extras.Select((a, i) => new RewardAlternativeSnapshot(i, SafeLocText(a.Title))).ToArray(),
                Rewards: null,
                Bundles: null,
                Relics: null,
                CrystalSphere: null);
        }

        if (top is NChooseABundleSelectionScreen bundleScreen)
        {
            IReadOnlyList<IReadOnlyList<CardModel>> bundles = BundleListField?.GetValue(bundleScreen) as IReadOnlyList<IReadOnlyList<CardModel>> ?? Array.Empty<IReadOnlyList<CardModel>>();
            bool canSkip = BundleCanSkipField?.GetValue(bundleScreen) is bool b && b;
            bool previewVisible = bundleScreen.GetNodeOrNull<Control>("%BundlePreviewContainer")?.Visible ?? false;
            return new OverlaySnapshot(
                Kind: nameof(NChooseABundleSelectionScreen),
                CanProceed: null,
                CanSkip: canSkip,
                CanConfirm: previewVisible,
                PreviewVisible: previewVisible,
                MinSelect: 1,
                MaxSelect: 1,
                Cards: null,
                Alternatives: null,
                Rewards: null,
                Bundles: bundles.Select((list, bi) => new BundleSnapshot(bi, list.Select((c, ci) => ProjectCard(c, ci, PileType.None, null)).ToArray())).ToArray(),
                Relics: null,
                CrystalSphere: null);
        }

        if (top is NChooseARelicSelection relicScreen)
        {
            IReadOnlyList<RelicModel> relics = RelicSelectionListField?.GetValue(relicScreen) as IReadOnlyList<RelicModel> ?? Array.Empty<RelicModel>();
            bool canSkip = relicScreen.GetNodeOrNull<NChoiceSelectionSkipButton>("SkipButton")?.IsEnabled ?? false;
            return new OverlaySnapshot(
                Kind: nameof(NChooseARelicSelection),
                CanProceed: null,
                CanSkip: canSkip,
                CanConfirm: null,
                PreviewVisible: null,
                MinSelect: 1,
                MaxSelect: 1,
                Cards: null,
                Alternatives: null,
                Rewards: null,
                Bundles: null,
                Relics: relics.Select(ProjectRelic).ToArray(),
                CrystalSphere: null);
        }

        if (top is NCrystalSphereScreen crystalScreen)
        {
            CrystalSphereMinigame? entity = CrystalEntityField?.GetValue(crystalScreen) as CrystalSphereMinigame;
            NProceedButton? proceed = CrystalProceedField?.GetValue(crystalScreen) as NProceedButton;
            CrystalSphereSnapshot? csSnap = null;
            if (entity != null)
            {
                CrystalSphereCell? hovered = CrystalHoveredField?.GetValue(entity) as CrystalSphereCell;
                HashSet<CrystalSphereItem> revealedSet = new();
                if (typeof(CrystalSphereMinigame).GetField("_revealed", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(entity) is IEnumerable<CrystalSphereItem> revList)
                {
                    foreach (CrystalSphereItem rev in revList)
                    {
                        revealedSet.Add(rev);
                    }
                }

                int w = entity.GridSize.X;
                int h = entity.GridSize.Y;
                List<CrystalSphereCellSnapshot> cells = new List<CrystalSphereCellSnapshot>(w * h);
                for (int x = 0; x < w; x++)
                {
                    for (int y = 0; y < h; y++)
                    {
                        CrystalSphereCell cell = entity.cells[x, y];
                        bool isHovered = hovered != null && hovered.X == x && hovered.Y == y;
                        string? itemType = null;
                        string? itemTitle = null;
                        if (!cell.IsHidden && cell.Item != null && revealedSet.Contains(cell.Item))
                        {
                            itemType = cell.Item.GetType().Name;
                            itemTitle = itemType;
                        }
                        cells.Add(FairPlayRedaction.ProjectCrystalSphereCell(x, y, cell.IsHidden, isHovered, itemType, itemTitle));
                    }
                }
                csSnap = new CrystalSphereSnapshot(
                    DivinationsLeft: entity.DivinationCount,
                    ActiveTool: entity.CrystalSphereTool.ToString(),
                    IsFinished: entity.IsFinished,
                    ProceedEnabled: proceed?.IsEnabled ?? false,
                    Width: w,
                    Height: h,
                    Cells: cells);
            }

            return new OverlaySnapshot(
                Kind: nameof(NCrystalSphereScreen),
                CanProceed: proceed?.IsEnabled ?? false,
                CanSkip: false,
                CanConfirm: null,
                PreviewVisible: null,
                MinSelect: null,
                MaxSelect: null,
                Cards: null,
                Alternatives: null,
                Rewards: null,
                Bundles: null,
                Relics: null,
                CrystalSphere: csSnap);
        }

        if (top is NSimpleCardSelectScreen simpleScreen)
        {
            CombatChoiceSnapshot choice = ProjectSimpleGridChoice(simpleScreen);
            return new OverlaySnapshot(
                Kind: nameof(NSimpleCardSelectScreen),
                CanProceed: null,
                CanSkip: choice.CanSkip,
                CanConfirm: choice.CanConfirm,
                PreviewVisible: null,
                MinSelect: choice.MinSelect,
                MaxSelect: choice.MaxSelect,
                Cards: choice.Options,
                Alternatives: null,
                Rewards: null,
                Bundles: null,
                Relics: null,
                CrystalSphere: null,
                Prompt: choice.Prompt);
        }

        if (top is NDeckCardSelectScreen or NDeckUpgradeSelectScreen or NDeckTransformSelectScreen or NDeckEnchantSelectScreen)
        {
            Node screenNode = (Node)top;
            List<NGridCardHolder> holders = new List<NGridCardHolder>();
            AsyncMainThread.FindAll(screenNode, holders);
            CardSelectorPrefs prefs = top.GetType().GetField("_prefs", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(top) is CardSelectorPrefs p ? p : default;
            HashSet<CardModel> selected = top.GetType().GetField("_selectedCards", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(top) as HashSet<CardModel> ?? new HashSet<CardModel>();
            bool previewVisible =
                (screenNode.GetNodeOrNull<Control>("%PreviewContainer")?.Visible ?? false) ||
                (screenNode.GetNodeOrNull<Control>("%UpgradeSinglePreviewContainer")?.Visible ?? false) ||
                (screenNode.GetNodeOrNull<Control>("%UpgradeMultiPreviewContainer")?.Visible ?? false) ||
                (screenNode.GetNodeOrNull<Control>("%EnchantSinglePreviewContainer")?.Visible ?? false) ||
                (screenNode.GetNodeOrNull<Control>("%EnchantMultiPreviewContainer")?.Visible ?? false);
            bool canClose = screenNode.GetNodeOrNull<NBackButton>("%Close")?.IsEnabled ?? false;

            CardSnapshot[] cards = holders
                .Where(static h => h.CardModel != null)
                .Select((h, i) => ProjectCard(h.CardModel!, i, PileType.Deck, selected.Contains(h.CardModel!)))
                .ToArray();

            return new OverlaySnapshot(
                Kind: top.GetType().Name,
                CanProceed: null,
                CanSkip: canClose,
                CanConfirm: previewVisible || (screenNode.GetNodeOrNull<NConfirmButton>("%Confirm")?.IsEnabled ?? false) || (screenNode.GetNodeOrNull<NConfirmButton>("Confirm")?.IsEnabled ?? false),
                PreviewVisible: previewVisible,
                MinSelect: prefs.MinSelect,
                MaxSelect: prefs.MaxSelect,
                Cards: cards,
                Alternatives: null,
                Rewards: null,
                Bundles: null,
                Relics: null,
                CrystalSphere: null);
        }

        return new OverlaySnapshot(
            Kind: top.GetType().Name,
            CanProceed: null,
            CanSkip: null,
            CanConfirm: null,
            PreviewVisible: null,
            MinSelect: null,
            MaxSelect: null,
            Cards: null,
            Alternatives: null,
            Rewards: null,
            Bundles: null,
            Relics: null,
            CrystalSphere: null);
    }

    private static ModalSnapshot? ProjectModal(NGame? game)
    {
        Node? modalNode = PhaseClassifier.FindActiveModalNode(game, out string? name);
        if (modalNode == null)
        {
            return null;
        }

        List<NClickableControl> buttons = new List<NClickableControl>();
        AsyncMainThread.FindAll(modalNode, buttons);
        List<string> actions = new List<string>();
        foreach (NClickableControl btn in buttons)
        {
            if (btn.IsVisibleInTree() && btn.IsEnabled)
            {
                actions.Add(btn.Name.ToString());
            }
        }

        return new ModalSnapshot(
            ScreenName: name ?? modalNode.GetType().Name,
            Title: null,
            Body: null,
            AvailableActions: actions.Distinct(StringComparer.Ordinal).ToArray());
    }

    private static EventSnapshot? ProjectEvent(RunState? runState)
    {
        NEventRoom? room = NEventRoom.Instance;
        if (room == null)
        {
            return null;
        }

        EventModel? evt = (runState?.CurrentRoom as EventRoom)?.LocalMutableEvent ??
                          typeof(NEventRoom).GetField("_event", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(room) as EventModel;
        string layoutKind = PhaseClassifier.ClassifyEventLayout(room);
        List<EventOptionSnapshot> options = new List<EventOptionSnapshot>();
        int idx = 0;
        if (room.Layout != null)
        {
            foreach (NEventOptionButton btn in room.Layout.OptionButtons)
            {
                EventOption opt = btn.Option;
                options.Add(new EventOptionSnapshot(
                    Index: idx++,
                    TextKey: opt.TextKey,
                    Title: SafeLocText(opt.Title),
                    Description: SafeLocText(opt.Description),
                    IsLocked: opt.IsLocked,
                    IsProceed: opt.IsProceed,
                    WasChosen: opt.WasChosen,
                    RelicId: opt.Relic?.Id.ToString()));
            }
        }

        return new EventSnapshot(
            EventId: evt?.Id.ToString() ?? string.Empty,
            Title: evt != null ? SafeLocText(evt.Title) : string.Empty,
            Description: evt?.Description != null ? SafeLocText(evt.Description) : string.Empty,
            LayoutKind: layoutKind,
            DialogueAdvancing: layoutKind == "AncientDialogue",
            CanProceed: options.Any(static o => !o.IsLocked && o.IsProceed),
            Options: options);
    }

    private static ShopSnapshot? ProjectShop(Player me)
    {
        NMerchantRoom? room = NMerchantRoom.Instance;
        NFakeMerchant? fakeMerchant = room == null ? FindActiveFakeMerchant() : null;
        if (room == null && fakeMerchant == null)
        {
            return null;
        }

        NMerchantInventory? uiInv = room?.Inventory ?? fakeMerchant?.Inventory;
        MerchantInventory? inv = uiInv?.Inventory ?? RunManager.Instance?.MerchantSynchronizer?.GetLocalInventory();
        if (inv == null)
        {
            return null;
        }

        List<ShopItemSnapshot> items = new List<ShopItemSnapshot>();
        int slotIdx = 0;

        foreach (MerchantCardEntry entry in inv.CharacterCardEntries)
        {
            items.Add(ProjectMerchantCardEntry(slotIdx++, "character_card", entry));
        }
        foreach (MerchantCardEntry entry in inv.ColorlessCardEntries)
        {
            items.Add(ProjectMerchantCardEntry(slotIdx++, "colorless_card", entry));
        }
        foreach (MerchantRelicEntry entry in inv.RelicEntries)
        {
            items.Add(new ShopItemSnapshot(
                SlotIndex: slotIdx++,
                Category: "relic",
                Cost: entry.Cost,
                IsStocked: entry.IsStocked,
                CanAfford: entry.EnoughGold,
                Title: entry.Model != null ? SafeLocText(entry.Model.Title) : "Sold",
                Description: entry.Model != null ? SafeLocText(entry.Model.DynamicDescription) : null,
                ModelId: entry.Model?.Id.ToString(),
                Card: null,
                Relic: entry.Model != null ? ProjectRelic(entry.Model) : null,
                Potion: null));
        }
        foreach (MerchantPotionEntry entry in inv.PotionEntries)
        {
            items.Add(new ShopItemSnapshot(
                SlotIndex: slotIdx++,
                Category: "potion",
                Cost: entry.Cost,
                IsStocked: entry.IsStocked,
                CanAfford: entry.EnoughGold,
                Title: entry.Model != null ? SafeLocText(entry.Model.Title) : "Sold",
                Description: entry.Model != null ? SafeLocText(entry.Model.DynamicDescription) : null,
                ModelId: entry.Model?.Id.ToString(),
                Card: null,
                Relic: null,
                Potion: entry.Model != null
                    ? new PotionSnapshot(-1, entry.Model.Id.ToString(), entry.Model.Id.Entry, SafeLocText(entry.Model.Title), entry.Model.Rarity.ToString(), entry.Model.TargetType.ToString(), entry.Model.Usage.ToString(), false, SafeLocText(entry.Model.DynamicDescription))
                    : null));
        }
        if (inv.CardRemovalEntry != null)
        {
            items.Add(new ShopItemSnapshot(
                SlotIndex: slotIdx++,
                Category: "card_removal",
                Cost: inv.CardRemovalEntry.Cost,
                IsStocked: inv.CardRemovalEntry.IsStocked,
                CanAfford: inv.CardRemovalEntry.EnoughGold,
                Title: "Card Removal Service",
                Description: null,
                ModelId: null,
                Card: null,
                Relic: null,
                Potion: null));
        }
        foreach (BlitzMerchantEntry entry in inv.BlitzEntries)
        {
            string entryTypeName = entry.GetType().Name;
            string title = SafeLocText(entry.Title);
            if (string.IsNullOrEmpty(title))
            {
                title = entryTypeName;
            }

            items.Add(new ShopItemSnapshot(
                SlotIndex: slotIdx++,
                Category: $"blitz:{entryTypeName}",
                Cost: entry.Cost,
                IsStocked: entry.IsStocked,
                CanAfford: entry.EnoughGold,
                Title: title,
                Description: SafeLocText(entry.Description),
                ModelId: null,
                Card: null,
                Relic: null,
                Potion: null));
        }

        return new ShopSnapshot(
            IsInventoryOpen: uiInv?.IsOpen ?? false,
            IsBlitz: inv.BlitzEntries.Count > 0,
            BlitzChoicesRemaining: inv.BlitzEntries.Count > 0 ? inv.BlitzChoicesRemaining : null,
            Gold: me.Gold,
            Items: items);
    }

    private static NFakeMerchant? FindActiveFakeMerchant()
    {
        if (NEventRoom.Instance == null)
        {
            return null;
        }
        List<NFakeMerchant> found = new List<NFakeMerchant>();
        AsyncMainThread.FindAll(NEventRoom.Instance, found);
        return found.FirstOrDefault();
    }

    private static ShopItemSnapshot ProjectMerchantCardEntry(int slotIdx, string category, MerchantCardEntry entry)
    {
        CardModel? card = entry.CreationResult?.Card;
        return new ShopItemSnapshot(
            SlotIndex: slotIdx,
            Category: category,
            Cost: entry.Cost,
            IsStocked: entry.IsStocked,
            CanAfford: entry.EnoughGold,
            Title: card != null ? SafeString(() => card.Title) : "Sold",
            Description: null,
            ModelId: card?.Id.ToString(),
            Card: card != null ? ProjectCard(card, slotIdx, PileType.None, null) : null,
            Relic: null,
            Potion: null);
    }

    private static RestSiteSnapshot? ProjectRestSite()
    {
        NRestSiteRoom? room = NRestSiteRoom.Instance;
        if (room == null)
        {
            return null;
        }

        List<RestSiteOptionSnapshot> opts = new List<RestSiteOptionSnapshot>();
        for (int i = 0; i < room.Options.Count; i++)
        {
            RestSiteOption opt = room.Options[i];
            opts.Add(new RestSiteOptionSnapshot(
                Index: i,
                OptionId: opt.OptionId,
                Title: SafeLocText(opt.Title),
                Description: SafeLocText(opt.Description),
                IsEnabled: opt.IsEnabled));
        }

        return new RestSiteSnapshot(
            ProceedEnabled: room.ProceedButton?.IsEnabled ?? false,
            Options: opts);
    }

    private static TreasureSnapshot? ProjectTreasure()
    {
        NTreasureRoom? room = NRun.Instance?.TreasureRoom;
        if (room == null)
        {
            return null;
        }

        Control? chest = TreasureChestButtonField?.GetValue(room) as Control ?? room.GetNodeOrNull<Control>("%Chest");
        bool chestOpened = chest == null || !chest.Visible || !(chest is NClickableControl cc && cc.IsEnabled);

        List<RelicSnapshot> visibleRelics = new List<RelicSnapshot>();
        if (chestOpened)
        {
            Node searchRoot = TreasureRelicCollectionField?.GetValue(room) as Node ?? room;
            List<NTreasureRoomRelicHolder> holders = new List<NTreasureRoomRelicHolder>();
            AsyncMainThread.FindAll(searchRoot, holders);
            foreach (NTreasureRoomRelicHolder holder in holders)
            {
                if (holder.IsVisibleInTree() && holder.Relic?.Model != null)
                {
                    visibleRelics.Add(ProjectRelic(holder.Relic.Model));
                }
            }
        }

        return new TreasureSnapshot(
            ChestOpened: chestOpened,
            ProceedEnabled: room.ProceedButton?.IsEnabled ?? false,
            Relics: visibleRelics);
    }

    private static SubmenuSnapshot? ProjectSubmenu(NGame? game)
    {
        NSubmenu? submenu = game?.MainMenu?.SubmenuStack?.Peek();
        if (submenu == null)
        {
            return null;
        }

        string? selectedChar = null;
        int? ascension = null;
        bool canConfirm = false;

        FieldInfo? selectedBtnField = submenu.GetType().GetField("_selectedButton", BindingFlags.Instance | BindingFlags.NonPublic);
        if (selectedBtnField?.GetValue(submenu) is NCharacterSelectButton charBtn)
        {
            selectedChar = charBtn.Character?.Id.ToString();
        }

        FieldInfo? ascField = submenu.GetType().GetField("_ascensionPanel", BindingFlags.Instance | BindingFlags.NonPublic);
        if (ascField?.GetValue(submenu) is NAscensionPanel panel)
        {
            ascension = panel.Ascension;
        }

        NConfirmButton? confirmBtn = submenu.GetNodeOrNull<NConfirmButton>("ConfirmButton")
            ?? submenu.GetNodeOrNull<NConfirmButton>("%ConfirmButton");
        if (confirmBtn != null)
        {
            canConfirm = confirmBtn.IsEnabled;
        }

        return new SubmenuSnapshot(
            ScreenName: submenu.GetType().Name,
            CanConfirm: canConfirm,
            SelectedCharacterId: selectedChar,
            Ascension: ascension);
    }

    private static CapstoneSnapshot? ProjectCapstone(Player? me)
    {
        ICapstoneScreen? cap = NCapstoneContainer.Instance?.CurrentCapstoneScreen;
        if (cap == null)
        {
            return null;
        }

        if (cap is NCardPileScreen pileScreen)
        {
            CardPile pile = pileScreen.Pile;
            CardSnapshot[] cards = pile.Type == PileType.Draw
                ? ProjectDrawPileFair(pile)
                : ProjectPile(pile, pile.Type);

            return new CapstoneSnapshot(
                ScreenName: nameof(NCardPileScreen),
                PileType: pile.Type.ToString(),
                Cards: cards);
        }

        if (cap is NDeckViewScreen && me != null)
        {
            CardSnapshot[] cards = me.Deck.Cards.Select((c, i) => ProjectCard(c, i, PileType.Deck, null)).ToArray();
            return new CapstoneSnapshot(nameof(NDeckViewScreen), nameof(PileType.Deck), cards);
        }

        return new CapstoneSnapshot(cap.GetType().Name, null, null);
    }

    private static string SafeLocText(LocString? loc)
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

    private static T SafeStruct<T>(Func<T> getter) where T : struct
    {
        try
        {
            return getter();
        }
        catch
        {
            return default;
        }
    }
}
