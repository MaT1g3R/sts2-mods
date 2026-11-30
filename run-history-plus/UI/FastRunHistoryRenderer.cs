using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Badges;
using MegaCrit.Sts2.Core.Models.Exceptions;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using MegaCrit.Sts2.addons.mega_text;

namespace RunHistoryPlus.UI;

/// <summary>
/// Session-scoped pooled renderer for <see cref="NRunHistory"/>.
/// Rebinds existing child nodes in place and hides surplus nodes instead of destroying and
/// re-instantiating hundreds of PackedScene nodes, signal connections, shader materials, and
/// dummy Players on every run flip. All pools and cached Players are cleared on close.
/// </summary>
internal sealed class FastRunHistoryRenderer
{
    private static readonly Color DefaultDeckLabelColor = new(1f, 0.964706f, 0.886275f, 1f);
    private static readonly Color DefaultMapOutlineModulate = new(0f, 0f, 0f, 0.184314f);

    // --- NRunHistory accessors ---
    private static readonly AccessTools.FieldRef<NRunHistory, NRunHistoryPlayerIcon?> SelectedPlayerIconRef =
        AccessTools.FieldRefAccess<NRunHistory, NRunHistoryPlayerIcon?>("_selectedPlayerIcon");

    private static readonly AccessTools.FieldRef<NRunHistory, Control> PlayerIconContainerRef =
        AccessTools.FieldRefAccess<NRunHistory, Control>("_playerIconContainer");

    private static readonly AccessTools.FieldRef<NRunHistory, RunHistory> HistoryRef =
        AccessTools.FieldRefAccess<NRunHistory, RunHistory>("_history");

    private static readonly AccessTools.FieldRef<NRunHistory, Control> GoldContainerRef =
        AccessTools.FieldRefAccess<NRunHistory, Control>("_goldContainer");

    private static readonly AccessTools.FieldRef<NRunHistory, MegaLabel> HpLabelRef =
        AccessTools.FieldRefAccess<NRunHistory, MegaLabel>("_hpLabel");

    private static readonly AccessTools.FieldRef<NRunHistory, MegaLabel> GoldLabelRef =
        AccessTools.FieldRefAccess<NRunHistory, MegaLabel>("_goldLabel");

    private static readonly AccessTools.FieldRef<NRunHistory, Control> PotionHolderContainerRef =
        AccessTools.FieldRefAccess<NRunHistory, Control>("_potionHolder");

    private static readonly AccessTools.FieldRef<NRunHistory, Control> BadgeContainerRef =
        AccessTools.FieldRefAccess<NRunHistory, Control>("_badgeContainer");

    private static readonly AccessTools.FieldRef<NRunHistory, NMapPointHistory> MapPointHistoryRef =
        AccessTools.FieldRefAccess<NRunHistory, NMapPointHistory>("_mapPointHistory");

    private static readonly AccessTools.FieldRef<NRunHistory, NRelicHistory> RelicHistoryRef =
        AccessTools.FieldRefAccess<NRunHistory, NRelicHistory>("_relicHistory");

    private static readonly AccessTools.FieldRef<NRunHistory, NDeckHistory> DeckHistoryRef =
        AccessTools.FieldRefAccess<NRunHistory, NDeckHistory>("_deckHistory");

    private static readonly Action<NRunHistory, RunHistory> LoadPlayerFloorDelegate =
        AccessTools.MethodDelegate<Action<NRunHistory, RunHistory>>(
            AccessTools.Method(typeof(NRunHistory), "LoadPlayerFloor", new[] { typeof(RunHistory) }));

    private static readonly Action<NRunHistory, RunHistory> LoadGameModeDetailsDelegate =
        AccessTools.MethodDelegate<Action<NRunHistory, RunHistory>>(
            AccessTools.Method(typeof(NRunHistory), "LoadGameModeDetails", new[] { typeof(RunHistory) }));

    private static readonly Action<NRunHistory, RunHistory> LoadTimeDetailsDelegate =
        AccessTools.MethodDelegate<Action<NRunHistory, RunHistory>>(
            AccessTools.Method(typeof(NRunHistory), "LoadTimeDetails", new[] { typeof(RunHistory) }));

    private static readonly Action<NRunHistory, RunHistory, ModelId> LoadDeathQuoteDelegate =
        AccessTools.MethodDelegate<Action<NRunHistory, RunHistory, ModelId>>(
            AccessTools.Method(typeof(NRunHistory), "LoadDeathQuote", new[] { typeof(RunHistory), typeof(ModelId) }));

    private static readonly Action<NRunHistory, NRunHistoryPlayerIcon> SelectPlayerDelegate =
        AccessTools.MethodDelegate<Action<NRunHistory, NRunHistoryPlayerIcon>>(
            AccessTools.Method(typeof(NRunHistory), "SelectPlayer", new[] { typeof(NRunHistoryPlayerIcon) }));

    private static readonly Func<NRunHistory, Task> ResizeScreenDelegate =
        AccessTools.MethodDelegate<Func<NRunHistory, Task>>(
            AccessTools.Method(typeof(NRunHistory), "ResizeScreen"));

    // --- NRunHistoryPlayerIcon accessors ---
    private static readonly AccessTools.FieldRef<NRunHistoryPlayerIcon, List<IHoverTip>> PlayerIconHoverTipsRef =
        AccessTools.FieldRefAccess<NRunHistoryPlayerIcon, List<IHoverTip>>("_hoverTips");

    private static readonly AccessTools.FieldRef<NRunHistoryPlayerIcon, Tween?> PlayerIconTweenRef =
        AccessTools.FieldRefAccess<NRunHistoryPlayerIcon, Tween?>("_tween");

    // --- NMapPointHistory / NActHistoryEntry / NMapPointHistoryEntry accessors ---
    private static readonly AccessTools.FieldRef<NMapPointHistory, Control> MapActContainerRef =
        AccessTools.FieldRefAccess<NMapPointHistory, Control>("_actContainer");

    private static readonly AccessTools.FieldRef<NMapPointHistory, List<NActHistoryEntry>> MapActHistoriesRef =
        AccessTools.FieldRefAccess<NMapPointHistory, List<NActHistoryEntry>>("_actHistories");

    private static readonly AccessTools.FieldRef<NActHistoryEntry, MegaLabel> ActLabelRef =
        AccessTools.FieldRefAccess<NActHistoryEntry, MegaLabel>("_actLabel");

    private static readonly AccessTools.FieldRef<NActHistoryEntry, LocString> ActNameRef =
        AccessTools.FieldRefAccess<NActHistoryEntry, LocString>("_actName");

    private static readonly AccessTools.FieldRef<NActHistoryEntry, RunHistory> ActRunHistoryRef =
        AccessTools.FieldRefAccess<NActHistoryEntry, RunHistory>("_runHistory");

    private static readonly AccessTools.FieldRef<NActHistoryEntry, IReadOnlyList<MapPointHistoryEntry>> ActEntriesSourceRef =
        AccessTools.FieldRefAccess<NActHistoryEntry, IReadOnlyList<MapPointHistoryEntry>>("_entries");

    private static readonly AccessTools.FieldRef<NActHistoryEntry, int> ActBaseFloorNumRef =
        AccessTools.FieldRefAccess<NActHistoryEntry, int>("_baseFloorNum");

    private static readonly AccessTools.FieldRef<NMapPointHistoryEntry, RunHistory> MapEntryRunHistoryRef =
        AccessTools.FieldRefAccess<NMapPointHistoryEntry, RunHistory>("_runHistory");

    private static readonly AccessTools.FieldRef<NMapPointHistoryEntry, MapPointHistoryEntry> MapEntryDataRef =
        AccessTools.FieldRefAccess<NMapPointHistoryEntry, MapPointHistoryEntry>("_entry");

    private static readonly AccessTools.FieldRef<NMapPointHistoryEntry, int> MapEntryFloorNumRef =
        AccessTools.FieldRefAccess<NMapPointHistoryEntry, int>("<FloorNum>k__BackingField");

    private static readonly AccessTools.FieldRef<NMapPointHistoryEntry, TextureRect> MapEntryTextureRef =
        AccessTools.FieldRefAccess<NMapPointHistoryEntry, TextureRect>("_texture");

    private static readonly AccessTools.FieldRef<NMapPointHistoryEntry, TextureRect> MapEntryOutlineRef =
        AccessTools.FieldRefAccess<NMapPointHistoryEntry, TextureRect>("_outline");

    private static readonly AccessTools.FieldRef<NMapPointHistoryEntry, TextureRect> MapEntryQuestIconRef =
        AccessTools.FieldRefAccess<NMapPointHistoryEntry, TextureRect>("_questIcon");

    private static readonly AccessTools.FieldRef<NMapPointHistoryEntry, Tween?> MapEntryHoverTweenRef =
        AccessTools.FieldRefAccess<NMapPointHistoryEntry, Tween?>("_hoverTween");

    private static readonly AccessTools.FieldRef<NMapPointHistoryEntry, Vector2> MapEntryBaseScaleRef =
        AccessTools.FieldRefAccess<NMapPointHistoryEntry, Vector2>("_baseScale");

    private static readonly AccessTools.FieldRef<NMapPointHistoryEntry, float> MapEntryBaseAngleRef =
        AccessTools.FieldRefAccess<NMapPointHistoryEntry, float>("_baseAngle");

    // --- NRelicHistory / NRelicBasicHolder accessors ---
    private static readonly AccessTools.FieldRef<NRelicHistory, MegaRichTextLabel> RelicHeaderLabelRef =
        AccessTools.FieldRefAccess<NRelicHistory, MegaRichTextLabel>("_headerLabel");

    private static readonly AccessTools.FieldRef<NRelicHistory, Control> RelicContainerRef =
        AccessTools.FieldRefAccess<NRelicHistory, Control>("_relicsContainer");

    private static readonly AccessTools.FieldRef<NRelicHistory, LocString> RelicHeaderLocRef =
        AccessTools.FieldRefAccess<NRelicHistory, LocString>("_relicHeader");

    private static readonly AccessTools.FieldRef<NRelicHistory, LocString> RelicCategoriesLocRef =
        AccessTools.FieldRefAccess<NRelicHistory, LocString>("_relicCategories");

    private static readonly Action<NRelicHistory, NRelicBasicHolder> RelicHolderReleasedDelegate =
        AccessTools.MethodDelegate<Action<NRelicHistory, NRelicBasicHolder>>(
            AccessTools.Method(typeof(NRelicHistory), "OnRelicHolderReleased", new[] { typeof(NRelicBasicHolder) }));

    private static readonly AccessTools.FieldRef<NRelicBasicHolder, RelicModel> RelicHolderModelRef =
        AccessTools.FieldRefAccess<NRelicBasicHolder, RelicModel>("_model");

    private static readonly AccessTools.FieldRef<NRelicBasicHolder, Tween?> RelicHolderHoverTweenRef =
        AccessTools.FieldRefAccess<NRelicBasicHolder, Tween?>("_hoverTween");

    // --- NDeckHistory / NDeckHistoryEntry accessors ---
    private static readonly AccessTools.FieldRef<NDeckHistory, MegaRichTextLabel> DeckHeaderLabelRef =
        AccessTools.FieldRefAccess<NDeckHistory, MegaRichTextLabel>("_headerLabel");

    private static readonly AccessTools.FieldRef<NDeckHistory, Control> DeckCardContainerRef =
        AccessTools.FieldRefAccess<NDeckHistory, Control>("_cardContainer");

    private static readonly AccessTools.FieldRef<NDeckHistory, List<CardModel>> DeckAllCardsRef =
        AccessTools.FieldRefAccess<NDeckHistory, List<CardModel>>("_allCards");

    private static readonly AccessTools.FieldRef<NDeckHistory, LocString> DeckHeaderLocRef =
        AccessTools.FieldRefAccess<NDeckHistory, LocString>("_deckHeader");

    private static readonly AccessTools.FieldRef<NDeckHistory, LocString> DeckCategoriesLocRef =
        AccessTools.FieldRefAccess<NDeckHistory, LocString>("_cardCategories");

    private static readonly Action<NDeckHistory, NDeckHistoryEntry> DeckShowEntryDelegate =
        AccessTools.MethodDelegate<Action<NDeckHistory, NDeckHistoryEntry>>(
            AccessTools.Method(typeof(NDeckHistory), "ShowEntry", new[] { typeof(NDeckHistoryEntry) }));

    private static readonly Action<NDeckHistory, NDeckHistoryEntry> DeckEntryFocusedDelegate =
        AccessTools.MethodDelegate<Action<NDeckHistory, NDeckHistoryEntry>>(
            AccessTools.Method(typeof(NDeckHistory), "OnEntryFocused", new[] { typeof(NDeckHistoryEntry) }));

    private static readonly Action<NDeckHistory, NDeckHistoryEntry> DeckEntryUnfocusedDelegate =
        AccessTools.MethodDelegate<Action<NDeckHistory, NDeckHistoryEntry>>(
            AccessTools.Method(typeof(NDeckHistory), "OnEntryUnfocused", new[] { typeof(NDeckHistoryEntry) }));

    private static readonly AccessTools.FieldRef<NDeckHistoryEntry, CardModel> DeckEntryCardRef =
        AccessTools.FieldRefAccess<NDeckHistoryEntry, CardModel>("<Card>k__BackingField");

    private static readonly AccessTools.FieldRef<NDeckHistoryEntry, IEnumerable<int>> DeckEntryFloorsRef =
        AccessTools.FieldRefAccess<NDeckHistoryEntry, IEnumerable<int>>("<FloorsAddedToDeck>k__BackingField");

    private static readonly AccessTools.FieldRef<NDeckHistoryEntry, int> DeckEntryAmountRef =
        AccessTools.FieldRefAccess<NDeckHistoryEntry, int>("_amount");

    private static readonly AccessTools.FieldRef<NDeckHistoryEntry, MegaLabel> DeckEntryTitleLabelRef =
        AccessTools.FieldRefAccess<NDeckHistoryEntry, MegaLabel>("_titleLabel");

    private static readonly AccessTools.FieldRef<NDeckHistoryEntry, NTinyCard> DeckEntryCardImageRef =
        AccessTools.FieldRefAccess<NDeckHistoryEntry, NTinyCard>("_cardImage");

    private static readonly AccessTools.FieldRef<NDeckHistoryEntry, TextureRect> DeckEntryEnchantmentRef =
        AccessTools.FieldRefAccess<NDeckHistoryEntry, TextureRect>("_enchantmentImage");

    private static readonly AccessTools.FieldRef<NDeckHistoryEntry, MarginContainer> DeckEntryLabelContainerRef =
        AccessTools.FieldRefAccess<NDeckHistoryEntry, MarginContainer>("_labelContainer");

    private static readonly AccessTools.FieldRef<NDeckHistoryEntry, Tween?> DeckEntryScaleTweenRef =
        AccessTools.FieldRefAccess<NDeckHistoryEntry, Tween?>("_scaleTween");

    // --- NPotionHolder accessors ---
    private static readonly AccessTools.FieldRef<NPotionHolder, NPotion?> PotionHolderPotionRef =
        AccessTools.FieldRefAccess<NPotionHolder, NPotion?>("<Potion>k__BackingField");

    private static readonly AccessTools.FieldRef<NPotionHolder, TextureRect> PotionHolderEmptyIconRef =
        AccessTools.FieldRefAccess<NPotionHolder, TextureRect>("_emptyIcon");

    private static readonly AccessTools.FieldRef<NPotionHolder, Tween?> PotionHolderEmptyTweenRef =
        AccessTools.FieldRefAccess<NPotionHolder, Tween?>("_emptyPotionTween");

    private static readonly AccessTools.FieldRef<NPotionHolder, Tween?> PotionHolderHoverTweenRef =
        AccessTools.FieldRefAccess<NPotionHolder, Tween?>("_hoverTween");

    private static readonly AccessTools.FieldRef<NPotionHolder, Vector2> PotionHolderScaleRef =
        AccessTools.FieldRefAccess<NPotionHolder, Vector2>("_potionScale");

    // --- NBadge accessors ---
    private static readonly AccessTools.FieldRef<NBadge, LocString> BadgeTitleRef =
        AccessTools.FieldRefAccess<NBadge, LocString>("_title");

    private static readonly AccessTools.FieldRef<NBadge, LocString> BadgeDescriptionRef =
        AccessTools.FieldRefAccess<NBadge, LocString>("_description");

    private static readonly AccessTools.FieldRef<NBadge, HoverTip> BadgeHoverTipRef =
        AccessTools.FieldRefAccess<NBadge, HoverTip>("_hoverTip");

    private static readonly AccessTools.FieldRef<NBadge, Tween?> BadgeTweenRef =
        AccessTools.FieldRefAccess<NBadge, Tween?>("_tween");

    private sealed class ActPoolSlot
    {
        public required NActHistoryEntry ActNode { get; init; }
        public List<NMapPointHistoryEntry> EntryPool { get; } = new();
    }

    private sealed class DeckPoolSlot
    {
        public required NDeckHistoryEntry Entry { get; init; }
        public required Vector2 DefaultLabelContainerPos { get; init; }
    }

    private sealed class BadgePoolSlot
    {
        public required NBadge Badge { get; init; }
        public required TextureRect HolderTexture { get; init; }
        public required TextureRect IconTexture { get; init; }
    }

    private sealed class PotionHolderPoolSlot
    {
        public required NPotionHolder Holder { get; init; }
        public NPotion? CachedPotionNode { get; set; }
    }

    private static readonly RelicRarity[] AllRelicRarities = Enum.GetValues<RelicRarity>();
    private static readonly CardRarity[] AllCardRarities = Enum.GetValues<CardRarity>();

    private readonly NRunHistory _screen;

    // Session-scoped dummy Player cache (cleared on close)
    private UnlockState? _sessionUnlockState;
    private readonly Dictionary<(ModelId CharacterId, ulong NetId), Player> _sessionDummyPlayers = new();

    // Session-scoped UI node pools (nodes stay in their vanilla containers and are freed on close)
    private readonly List<NRunHistoryPlayerIcon> _playerIconPool = new();
    private readonly List<ActPoolSlot> _actPool = new();
    private readonly List<NRelicBasicHolder> _relicPool = new();
    private readonly List<DeckPoolSlot> _deckPool = new();
    private readonly List<PotionHolderPoolSlot> _potionHolderPool = new();
    private readonly List<BadgePoolSlot> _badgePool = new();

    private readonly Dictionary<RelicRarity, int> _relicRarityCounts = new();
    private readonly Dictionary<CardRarity, int> _cardRarityCounts = new();

    public FastRunHistoryRenderer(NRunHistory screen)
    {
        _screen = screen;
    }

    public void DisplayRun(RunHistory history)
    {
        NHoverTipSet.Clear();

        NRunHistoryPlayerIcon? previousSelected = SelectedPlayerIconRef(_screen);
        if (previousSelected != null && GodotObject.IsInstanceValid(previousSelected))
        {
            previousSelected.Deselect();
        }
        SelectedPlayerIconRef(_screen) = null;

        HistoryRef(_screen) = history;
        ulong localPlayerId = PlatformUtil.GetLocalPlayerId(history.PlatformType);

        LoadPlayerFloorDelegate(_screen, history);
        LoadGameModeDetailsDelegate(_screen, history);
        LoadTimeDetailsDelegate(_screen, history);
        BindMapPointHistory(history);

        Control playerIconContainer = PlayerIconContainerRef(_screen);
        PruneInvalidNodes(_playerIconPool);
        if (_playerIconPool.Count == 0)
        {
            ClearUnpooledChildren(playerIconContainer);
        }

        int playerCount = history.Players.Count;
        NRunHistoryPlayerIcon? firstIcon = null;
        NRunHistoryPlayerIcon? matchedLocalIcon = null;

        for (int i = 0; i < playerCount; i++)
        {
            RunHistoryPlayer player = history.Players[i];
            NRunHistoryPlayerIcon icon;

            if (i < _playerIconPool.Count)
            {
                icon = _playerIconPool[i];
                PlayerIconTweenRef(icon)?.Kill();
                PlayerIconHoverTipsRef(icon).Clear();
                icon.Visible = true;
            }
            else
            {
                icon = PreloadManager.Cache
                    .GetScene(NRunHistoryPlayerIcon.scenePath)
                    .Instantiate<NRunHistoryPlayerIcon>(PackedScene.GenEditState.Disabled);
                playerIconContainer.AddChildSafely(icon);
                icon.Connect(
                    NClickableControl.SignalName.Released,
                    Callable.From<NRunHistoryPlayerIcon>(clicked => SelectPlayerDelegate(_screen, clicked)));
                _playerIconPool.Add(icon);
            }

            if (firstIcon == null)
            {
                firstIcon = icon;
            }

            icon.LoadRun(player, history);
            icon.Deselect();

            if (player.Id == localPlayerId && matchedLocalIcon == null)
            {
                matchedLocalIcon = icon;
            }
        }

        for (int i = playerCount; i < _playerIconPool.Count; i++)
        {
            _playerIconPool[i].Visible = false;
        }

        if (playerCount > 0)
        {
            for (int i = 0; i < playerCount; i++)
            {
                Control left = _playerIconPool[i > 0 ? i - 1 : playerCount - 1];
                Control right = _playerIconPool[i < playerCount - 1 ? i + 1 : 0];
                _playerIconPool[i].FocusNeighborLeft = left.GetPath();
                _playerIconPool[i].FocusNeighborRight = right.GetPath();
            }
        }

        if (matchedLocalIcon != null)
        {
            SelectPlayerDelegate(_screen, matchedLocalIcon);
        }
        else if (firstIcon != null)
        {
            if (playerCount > 1)
            {
                Log.Warn($"Local player with ID {localPlayerId} not found in multiplayer run history file! Defaulting to first player");
            }
            SelectPlayerDelegate(_screen, firstIcon);
        }
    }

    public void SelectPlayer(NRunHistoryPlayerIcon playerIcon)
    {
        RunHistory? history = HistoryRef(_screen);
        if (history == null)
        {
            return;
        }

        NRunHistoryPlayerIcon? previousSelected = SelectedPlayerIconRef(_screen);
        if (previousSelected != null && GodotObject.IsInstanceValid(previousSelected))
        {
            previousSelected.Deselect();
        }

        SelectedPlayerIconRef(_screen) = playerIcon;
        playerIcon.Select();

        RunHistoryPlayer historyPlayer = playerIcon.Player;
        Player dummyPlayer = GetOrCreateSessionDummyPlayer(historyPlayer.Character, historyPlayer.Id);

        BindGoldHpAndPotions(history, historyPlayer, dummyPlayer);
        LoadDeathQuoteDelegate(_screen, history, historyPlayer.Character);
        BindBadges(historyPlayer.Badges);
        MapPointHistoryRef(_screen).SetPlayer(historyPlayer);
        BindRelics(dummyPlayer, historyPlayer.Relics);
        BindDeck(dummyPlayer, historyPlayer.Deck);

        TaskHelper.RunSafely(ResizeScreenDelegate(_screen));
    }

    public void ClearAll()
    {
        _sessionUnlockState = null;
        _sessionDummyPlayers.Clear();

        _playerIconPool.Clear();
        _actPool.Clear();
        _relicPool.Clear();
        _deckPool.Clear();
        _potionHolderPool.Clear();
        _badgePool.Clear();
    }

    private Player GetOrCreateSessionDummyPlayer(ModelId characterId, ulong netId)
    {
        var key = (characterId, netId);
        if (_sessionDummyPlayers.TryGetValue(key, out Player? cached))
        {
            return cached;
        }

        _sessionUnlockState ??= SaveManager.Instance.GenerateUnlockStateFromProgress();
        CharacterModel character = SaveUtil.CharacterOrDeprecated(characterId);
        Player player = Player.CreateForNewRun(character, _sessionUnlockState, netId);
        _sessionDummyPlayers[key] = player;
        return player;
    }

    private void BindMapPointHistory(RunHistory history)
    {
        NMapPointHistory mapPointHistory = MapPointHistoryRef(_screen);
        Control actContainer = MapActContainerRef(mapPointHistory);
        List<NActHistoryEntry> activeActs = MapActHistoriesRef(mapPointHistory);

        activeActs.Clear();
        PruneInvalidActSlots();
        if (_actPool.Count == 0)
        {
            ClearUnpooledChildren(actContainer);
        }

        int actCount = history.MapPointHistory.Count;
        int floorNum = 1;

        for (int actIdx = 0; actIdx < actCount; actIdx++)
        {
            List<MapPointHistoryEntry> actEntries = history.MapPointHistory[actIdx];
            LocString title = SaveUtil.ActOrDeprecated(history.Acts[actIdx]).Title;
            ActPoolSlot slot;

            if (actIdx < _actPool.Count)
            {
                slot = _actPool[actIdx];
                NActHistoryEntry actNode = slot.ActNode;
                ActNameRef(actNode) = title;
                ActRunHistoryRef(actNode) = history;
                ActEntriesSourceRef(actNode) = actEntries;
                ActBaseFloorNumRef(actNode) = floorNum;
                ActLabelRef(actNode).SetTextAutoSize(title.GetFormattedText());
                actNode.Visible = true;
            }
            else
            {
                // Pass empty list so NActHistoryEntry._Ready initializes _actLabel without duplicating entries;
                // we populate and manage pooled NMapPointHistoryEntry children below.
                NActHistoryEntry? created = NActHistoryEntry.Create(
                    title,
                    history,
                    Array.Empty<MapPointHistoryEntry>(),
                    floorNum);
                if (created == null)
                {
                    floorNum += actEntries.Count;
                    continue;
                }

                actContainer.AddChildSafely(created);
                ActEntriesSourceRef(created) = actEntries;
                slot = new ActPoolSlot { ActNode = created };
                _actPool.Add(slot);
            }

            BindActEntries(slot, history, actEntries, floorNum);
            activeActs.Add(slot.ActNode);
            floorNum += actEntries.Count;
        }

        for (int actIdx = actCount; actIdx < _actPool.Count; actIdx++)
        {
            _actPool[actIdx].ActNode.Entries.Clear();
            _actPool[actIdx].ActNode.Visible = false;
        }
    }

    private static void BindActEntries(
        ActPoolSlot slot,
        RunHistory history,
        List<MapPointHistoryEntry> entries,
        int baseFloorNum)
    {
        PruneInvalidNodes(slot.EntryPool);
        List<NMapPointHistoryEntry> activeEntries = slot.ActNode.Entries;
        activeEntries.Clear();

        for (int i = 0; i < entries.Count; i++)
        {
            MapPointHistoryEntry entryData = entries[i];
            int floorNum = baseFloorNum + i;
            NMapPointHistoryEntry entryNode;

            if (i < slot.EntryPool.Count)
            {
                entryNode = slot.EntryPool[i];
                RebindMapPointEntry(entryNode, history, entryData, floorNum);
                entryNode.Visible = true;
            }
            else
            {
                entryNode = NMapPointHistoryEntry.Create(history, entryData, floorNum);
                slot.ActNode.AddChildSafely(entryNode);
                slot.EntryPool.Add(entryNode);
            }

            activeEntries.Add(entryNode);
        }

        for (int i = entries.Count; i < slot.EntryPool.Count; i++)
        {
            slot.EntryPool[i].Visible = false;
        }
    }

    private static void RebindMapPointEntry(
        NMapPointHistoryEntry node,
        RunHistory history,
        MapPointHistoryEntry entry,
        int floorNum)
    {
        MapEntryHoverTweenRef(node)?.Kill();
        MapEntryRunHistoryRef(node) = history;
        MapEntryDataRef(node) = entry;
        MapEntryFloorNumRef(node) = floorNum;

        TextureRect texture = MapEntryTextureRef(node);
        TextureRect outline = MapEntryOutlineRef(node);
        TextureRect questIcon = MapEntryQuestIconRef(node);

        texture.Scale = MapEntryBaseScaleRef(node);
        texture.RotationDegrees = MapEntryBaseAngleRef(node);
        outline.Modulate = DefaultMapOutlineModulate;

        MapPointType mapPointType = entry.MapPointType;
        RoomType roomType = entry.Rooms[0].RoomType;
        bool useModelId = (uint)(mapPointType - 7) <= 1u;
        ModelId? modelId = useModelId ? entry.Rooms[0].ModelId : null;

        string? roomIconPath = ImageHelper.GetRoomIconPath(mapPointType, roomType, modelId);
        if (roomIconPath != null)
        {
            texture.Visible = true;
            texture.Texture = PreloadManager.Cache.GetCompressedTexture2D(roomIconPath);
        }
        else
        {
            texture.Visible = false;
        }

        string? roomIconOutlinePath = ImageHelper.GetRoomIconOutlinePath(mapPointType, roomType, modelId);
        if (roomIconOutlinePath != null)
        {
            outline.Visible = true;
            outline.Texture = PreloadManager.Cache.GetCompressedTexture2D(roomIconOutlinePath);
        }
        else
        {
            outline.Visible = false;
        }

        questIcon.Visible = false;
        Color mod = node.Modulate;
        if (mod.A < 1f)
        {
            mod.A = 1f;
            node.Modulate = mod;
        }
    }

    private void BindGoldHpAndPotions(RunHistory history, RunHistoryPlayer historyPlayer, Player owner)
    {
        GoldContainerRef(_screen).Visible = history.GameMode != GameMode.Blitz;

        if (history.MapPointHistory.Count == 0 || history.MapPointHistory[^1].Count == 0)
        {
            CharacterModel character = SaveUtil.CharacterOrDeprecated(historyPlayer.Character);
            HpLabelRef(_screen).SetTextAutoSize($"{character.StartingHp}/{character.StartingHp}");
            GoldLabelRef(_screen).SetTextAutoSize($"{character.StartingGold}");
        }
        else
        {
            MapPointHistoryEntry lastPoint = history.MapPointHistory[^1][^1];
            PlayerMapPointHistoryEntry? stats = null;
            for (int i = 0; i < lastPoint.PlayerStats.Count; i++)
            {
                if (lastPoint.PlayerStats[i].PlayerId == historyPlayer.Id)
                {
                    stats = lastPoint.PlayerStats[i];
                    break;
                }
            }

            if (stats != null)
            {
                HpLabelRef(_screen).SetTextAutoSize($"{stats.CurrentHp}/{stats.MaxHp}");
                GoldLabelRef(_screen).SetTextAutoSize($"{stats.CurrentGold}");
            }
        }

        Control potionContainer = PotionHolderContainerRef(_screen);
        PruneInvalidPotionSlots();
        if (_potionHolderPool.Count == 0)
        {
            ClearUnpooledChildren(potionContainer);
        }

        int slotCount = historyPlayer.MaxPotionSlotCount;
        IReadOnlyList<SerializablePotion> potions = AsReadOnlyList(historyPlayer.Potions);
        int potionCount = Math.Min(potions.Count, slotCount);

        for (int i = 0; i < slotCount; i++)
        {
            PotionHolderPoolSlot slot;
            if (i < _potionHolderPool.Count)
            {
                slot = _potionHolderPool[i];
                slot.Holder.Visible = true;
            }
            else
            {
                NPotionHolder holder = NPotionHolder.Create(isUsable: false);
                potionContainer.AddChildSafely(holder);
                slot = new PotionHolderPoolSlot { Holder = holder };
                _potionHolderPool.Add(slot);
            }

            PotionHolderHoverTweenRef(slot.Holder)?.Kill();
            PotionHolderEmptyTweenRef(slot.Holder)?.Kill();
            slot.Holder.Modulate = Colors.White;

            if (i < potionCount)
            {
                PotionModel potionModel = PotionModel.FromSerializable(potions[i]);
                potionModel.Owner = owner;

                NPotion? potionNode = slot.CachedPotionNode;
                if (potionNode != null && GodotObject.IsInstanceValid(potionNode))
                {
                    potionNode.Model = potionModel;
                    potionNode.Visible = true;
                    potionNode.Position = Vector2.Zero;
                    potionNode.Scale = PotionHolderScaleRef(slot.Holder);
                    PotionHolderPotionRef(slot.Holder) = potionNode;
                    PotionHolderEmptyIconRef(slot.Holder).Modulate = Colors.Transparent;
                }
                else
                {
                    NPotion? created = NPotion.Create(potionModel);
                    if (created != null)
                    {
                        PotionHolderPotionRef(slot.Holder) = null;
                        slot.Holder.AddPotion(created);
                        created.Position = Vector2.Zero;
                        slot.CachedPotionNode = created;
                    }
                }
            }
            else
            {
                PotionHolderPotionRef(slot.Holder) = null;
                if (slot.CachedPotionNode != null && GodotObject.IsInstanceValid(slot.CachedPotionNode))
                {
                    slot.CachedPotionNode.Visible = false;
                }
                TextureRect emptyIcon = PotionHolderEmptyIconRef(slot.Holder);
                emptyIcon.Modulate = Colors.White;
                emptyIcon.Scale = PotionHolderScaleRef(slot.Holder);
            }
        }

        for (int i = slotCount; i < _potionHolderPool.Count; i++)
        {
            _potionHolderPool[i].Holder.Visible = false;
        }
    }

    private void BindBadges(IEnumerable<SerializableBadge> badgeSource)
    {
        IReadOnlyList<SerializableBadge> badges = AsReadOnlyList(badgeSource);
        Control badgeContainer = BadgeContainerRef(_screen);
        if (badges.Count == 0)
        {
            badgeContainer.Visible = false;
            return;
        }

        badgeContainer.Visible = true;
        PruneInvalidBadgeSlots();
        if (_badgePool.Count == 0)
        {
            ClearUnpooledChildren(badgeContainer);
        }

        for (int i = 0; i < badges.Count; i++)
        {
            SerializableBadge badgeData = badges[i];
            BadgePoolSlot slot;

            if (i < _badgePool.Count)
            {
                slot = _badgePool[i];
                RebindBadgeSlot(slot, badgeData);
                slot.Badge.Visible = true;
            }
            else
            {
                NBadge? created = NBadge.Create(badgeData.Id, badgeData.Rarity);
                if (created == null)
                {
                    continue;
                }

                badgeContainer.AddChildSafely(created);
                created.Modulate = Colors.White;
                slot = new BadgePoolSlot
                {
                    Badge = created,
                    HolderTexture = created.GetNode<TextureRect>("%BadgeHolder"),
                    IconTexture = created.GetNode<TextureRect>("%Icon")
                };
                _badgePool.Add(slot);
            }
        }

        for (int i = badges.Count; i < _badgePool.Count; i++)
        {
            _badgePool[i].Badge.Visible = false;
        }
    }

    private static void RebindBadgeSlot(BadgePoolSlot slot, SerializableBadge badgeData)
    {
        NBadge badge = slot.Badge;
        BadgeTweenRef(badge)?.Kill();
        badge.Modulate = Colors.White;

        slot.HolderTexture.Texture = GetBadgeBaseTexture(badgeData.Rarity);
        slot.IconTexture.Texture = PreloadManager.Cache.GetTexture2D(
            ImageHelper.GetImagePath("ui/game_over_screen/badge_" + badgeData.Id.ToLowerInvariant() + ".png"));

        string rarityPrefix = GetBadgeRarityPrefix(badgeData.Rarity);
        LocString title;
        LocString description;
        if (LocString.Exists("badges", badgeData.Id + "." + rarityPrefix + "Title"))
        {
            title = new LocString("badges", badgeData.Id + "." + rarityPrefix + "Title");
            description = new LocString("badges", badgeData.Id + "." + rarityPrefix + "Description");
        }
        else
        {
            title = new LocString("badges", badgeData.Id + ".title");
            description = new LocString("badges", badgeData.Id + ".description");
        }

        BadgeTitleRef(badge) = title;
        BadgeDescriptionRef(badge) = description;
        BadgeHoverTipRef(badge) = new HoverTip(title, description);
    }

    private static string GetBadgeRarityPrefix(BadgeRarity rarity)
    {
        return rarity switch
        {
            BadgeRarity.Bronze => "bronze",
            BadgeRarity.Silver => "silver",
            BadgeRarity.Gold => "gold",
            _ => "ERROR"
        };
    }

    private static Texture2D GetBadgeBaseTexture(BadgeRarity rarity)
    {
        return rarity switch
        {
            BadgeRarity.Bronze => PreloadManager.Cache.GetTexture2D(ImageHelper.GetImagePath("ui/game_over_screen/badge_bronze.png")),
            BadgeRarity.Silver => PreloadManager.Cache.GetTexture2D(ImageHelper.GetImagePath("ui/game_over_screen/badge_silver.png")),
            BadgeRarity.Gold => PreloadManager.Cache.GetTexture2D(ImageHelper.GetImagePath("ui/game_over_screen/badge_gold.png")),
            _ => PreloadManager.Cache.GetTexture2D(ImageHelper.GetImagePath("atlases/power_atlas.sprites/missing_power.tres"))
        };
    }

    private void BindRelics(Player player, IEnumerable<SerializableRelic> relicSource)
    {
        IReadOnlyList<SerializableRelic> relics = AsReadOnlyList(relicSource);
        NRelicHistory relicHistory = RelicHistoryRef(_screen);
        Control relicsContainer = RelicContainerRef(relicHistory);
        PruneInvalidNodes(_relicPool);
        if (_relicPool.Count == 0)
        {
            ClearUnpooledChildren(relicsContainer);
        }

        _relicRarityCounts.Clear();
        for (int i = 0; i < AllRelicRarities.Length; i++)
        {
            _relicRarityCounts[AllRelicRarities[i]] = 0;
        }

        for (int i = 0; i < relics.Count; i++)
        {
            SerializableRelic item = relics[i];
            RelicModel relicModel;
            try
            {
                relicModel = RelicModel.FromSerializable(item);
            }
            catch (ModelNotFoundException)
            {
                relicModel = ModelDb.Relic<DeprecatedRelic>().ToMutable();
            }

            relicModel.Owner = player;
            _relicRarityCounts[relicModel.Rarity]++;

            if (i < _relicPool.Count)
            {
                NRelicBasicHolder holder = _relicPool[i];
                RelicHolderHoverTweenRef(holder)?.Kill();
                RelicHolderModelRef(holder) = relicModel;

                NRelic relicNode = holder.Relic;
                // RelicModel.UpdateTexture sets DarkRed when IsMelted without resetting when not melted
                relicNode.Icon.SelfModulate = Colors.White;
                relicNode.Icon.Scale = Vector2.One;
                relicNode.Model = relicModel;
                holder.Visible = true;
            }
            else
            {
                NRelicBasicHolder? holder = NRelicBasicHolder.Create(relicModel);
                if (holder == null)
                {
                    continue;
                }

                holder.MouseDefaultCursorShape = Control.CursorShape.Help;
                relicsContainer.AddChildSafely(holder);

                NRelicBasicHolder captured = holder;
                holder.Connect(Control.SignalName.FocusEntered, Callable.From(() =>
                    relicHistory.EmitSignal(NRelicHistory.SignalName.Hovered, captured)));
                holder.Connect(Control.SignalName.FocusExited, Callable.From(() =>
                    relicHistory.EmitSignal(NRelicHistory.SignalName.Unhovered, captured)));
                holder.Connect(Control.SignalName.MouseEntered, Callable.From(() =>
                    relicHistory.EmitSignal(NRelicHistory.SignalName.Hovered, captured)));
                holder.Connect(Control.SignalName.MouseExited, Callable.From(() =>
                    relicHistory.EmitSignal(NRelicHistory.SignalName.Unhovered, captured)));
                holder.Connect(
                    NClickableControl.SignalName.Released,
                    Callable.From<NRelicBasicHolder>(h => RelicHolderReleasedDelegate(relicHistory, h)));

                _relicPool.Add(holder);
            }
        }

        for (int i = relics.Count; i < _relicPool.Count; i++)
        {
            _relicPool[i].Visible = false;
        }

        LocString relicHeader = RelicHeaderLocRef(relicHistory);
        LocString relicCategories = RelicCategoriesLocRef(relicHistory);
        relicHeader.Add("totalRelics", relics.Count);
        foreach (KeyValuePair<RelicRarity, int> kvp in _relicRarityCounts)
        {
            relicCategories.Add(kvp.Key + "Relics", kvp.Value);
        }

        var sb = new StringBuilder(128);
        sb.Append("[gold][b]");
        sb.Append(relicHeader.GetFormattedText());
        sb.Append("[/b][/gold]");
        sb.Append(relicCategories.GetFormattedText().Trim(','));
        RelicHeaderLabelRef(relicHistory).Text = sb.ToString();
    }

    private void BindDeck(Player player, IEnumerable<SerializableCard> cardSource)
    {
        IReadOnlyList<SerializableCard> cards = AsReadOnlyList(cardSource);
        NDeckHistory deckHistory = DeckHistoryRef(_screen);
        Control cardContainer = DeckCardContainerRef(deckHistory);
        List<CardModel> allCards = DeckAllCardsRef(deckHistory);

        allCards.Clear();
        PruneInvalidDeckSlots();
        if (_deckPool.Count == 0)
        {
            ClearUnpooledChildren(cardContainer);
        }

        _cardRarityCounts.Clear();
        for (int i = 0; i < AllCardRarities.Length; i++)
        {
            _cardRarityCounts[AllCardRarities[i]] = 0;
        }

        for (int i = 0; i < cards.Count; i++)
        {
            ModelId? cardId = cards[i].Id;
            if (cardId != null)
            {
                CardModel canonical = SaveUtil.CardOrDeprecated(cardId);
                _cardRarityCounts[canonical.Rarity]++;
            }
        }

        LocString deckHeader = DeckHeaderLocRef(deckHistory);
        LocString cardCategories = DeckCategoriesLocRef(deckHistory);
        deckHeader.Add("totalCards", cards.Count);
        foreach (KeyValuePair<CardRarity, int> kvp in _cardRarityCounts)
        {
            cardCategories.Add(kvp.Key + "Cards", kvp.Value);
        }

        var sb = new StringBuilder(128);
        sb.Append("[gold][b]");
        sb.Append(deckHeader.GetFormattedText());
        sb.Append("[/b][/gold]");
        sb.Append(cardCategories.GetFormattedText().Trim(','));
        DeckHeaderLabelRef(deckHistory).Text = sb.ToString();

        int slotIndex = 0;
        foreach (IGrouping<SerializableCard, SerializableCard> group in cards.GroupBy(static c => c))
        {
            CardModel cardModel = CardModel.FromSerializable(group.Key);
            cardModel.Owner = player;
            allCards.Add(cardModel);

            int amount = 0;
            var floorsAdded = new List<int>();
            foreach (SerializableCard entryCard in group)
            {
                amount++;
                if (entryCard.FloorAddedToDeck.HasValue)
                {
                    floorsAdded.Add(entryCard.FloorAddedToDeck.Value);
                }
            }

            if (slotIndex < _deckPool.Count)
            {
                RebindDeckEntrySlot(_deckPool[slotIndex], cardModel, amount, floorsAdded);
                _deckPool[slotIndex].Entry.Visible = true;
            }
            else
            {
                NDeckHistoryEntry created = NDeckHistoryEntry.Create(cardModel, amount, floorsAdded);

                // deck_history_entry.tscn uses ellipsis_char="⋯" (U+22EF), which is missing from Kreon and
                // triggers a ~18ms/shape (~36ms/card across _Ready + Reload) Linux Fontconfig fallback scan
                // while Label.Size is (0, 0) before layout. Switching to U+2026 ("…"), clearing placeholder text,
                // and pre-sizing to MarginContainer's 196x50 rect cuts AddChild from ~36.4ms/card to ~0.21ms/card.
                MegaLabel? preLabel = created.GetNodeOrNull<MegaLabel>("%Label");
                if (preLabel != null)
                {
                    preLabel.Text = string.Empty;
                    preLabel.EllipsisChar = "\u2026";
                    preLabel.Size = new Vector2(196f, 50f);
                }

                created.Connect(
                    NDeckHistoryEntry.SignalName.Clicked,
                    Callable.From<NDeckHistoryEntry>(e => DeckShowEntryDelegate(deckHistory, e)));
                created.Connect(
                    NClickableControl.SignalName.Focused,
                    Callable.From<NDeckHistoryEntry>(e => DeckEntryFocusedDelegate(deckHistory, e)));
                created.Connect(
                    NClickableControl.SignalName.Unfocused,
                    Callable.From<NDeckHistoryEntry>(e => DeckEntryUnfocusedDelegate(deckHistory, e)));
                cardContainer.AddChildSafely(created);

                _deckPool.Add(new DeckPoolSlot
                {
                    Entry = created,
                    DefaultLabelContainerPos = DeckEntryLabelContainerRef(created).Position
                });
            }

            slotIndex++;
        }

        for (int i = slotIndex; i < _deckPool.Count; i++)
        {
            _deckPool[i].Entry.Visible = false;
        }
    }

    private static void RebindDeckEntrySlot(
        DeckPoolSlot slot,
        CardModel card,
        int amount,
        List<int> floorsAdded)
    {
        NDeckHistoryEntry entry = slot.Entry;

        Tween? scaleTween = DeckEntryScaleTweenRef(entry);
        if (scaleTween != null)
        {
            scaleTween.Kill();
            DeckEntryScaleTweenRef(entry) = null;
        }

        NTinyCard cardImage = DeckEntryCardImageRef(entry);
        MarginContainer labelContainer = DeckEntryLabelContainerRef(entry);
        cardImage.Scale = Vector2.One;
        labelContainer.Position = slot.DefaultLabelContainerPos;

        DeckEntryCardRef(entry) = card;
        DeckEntryAmountRef(entry) = amount;
        DeckEntryFloorsRef(entry) = floorsAdded;

        MegaLabel titleLabel = DeckEntryTitleLabelRef(entry);
        string titleText = amount > 1 ? $"{amount}x {card.Title}" : card.Title;
        titleLabel.SetTextAutoSize(titleText);

        if (card.Enchantment != null)
        {
            titleLabel.AddThemeColorOverride(ThemeConstants.Label.FontColor, StsColors.purple);
        }
        else if (card.CurrentUpgradeLevel >= 1)
        {
            titleLabel.AddThemeColorOverride(ThemeConstants.Label.FontColor, StsColors.green);
        }
        else
        {
            titleLabel.AddThemeColorOverride(ThemeConstants.Label.FontColor, DefaultDeckLabelColor);
        }

        cardImage.SetCard(card);

        TextureRect enchantmentImage = DeckEntryEnchantmentRef(entry);
        if (card.Enchantment != null)
        {
            enchantmentImage.Texture = card.Enchantment.Icon;
            enchantmentImage.Visible = true;
        }
        else
        {
            enchantmentImage.Visible = false;
        }

        entry.Size = new Vector2(cardImage.Size.X + titleLabel.Size.X + 10f, entry.Size.Y);
    }

    /// <summary>
    /// Single-pass replacement for <see cref="NDeckHistoryEntry.Reload"/> so even first-time pool
    /// instantiation calls <see cref="MegaLabel.SetTextAutoSize"/> once instead of twice.
    /// </summary>
    public static void ReloadDeckEntrySinglePass(NDeckHistoryEntry entry)
    {
        CardModel card = entry.Card;
        int amount = DeckEntryAmountRef(entry);
        MegaLabel titleLabel = DeckEntryTitleLabelRef(entry);
        NTinyCard cardImage = DeckEntryCardImageRef(entry);
        TextureRect enchantmentImage = DeckEntryEnchantmentRef(entry);

        string titleText = amount > 1 ? $"{amount}x {card.Title}" : card.Title;
        titleLabel.SetTextAutoSize(titleText);

        if (card.Enchantment != null)
        {
            titleLabel.AddThemeColorOverride(ThemeConstants.Label.FontColor, StsColors.purple);
        }
        else if (card.CurrentUpgradeLevel >= 1)
        {
            titleLabel.AddThemeColorOverride(ThemeConstants.Label.FontColor, StsColors.green);
        }
        else
        {
            titleLabel.AddThemeColorOverride(ThemeConstants.Label.FontColor, DefaultDeckLabelColor);
        }

        cardImage.SetCard(card);
        if (card.Enchantment != null)
        {
            enchantmentImage.Texture = card.Enchantment.Icon;
            enchantmentImage.Visible = true;
        }
        else
        {
            enchantmentImage.Visible = false;
        }

        entry.Size = new Vector2(cardImage.Size.X + titleLabel.Size.X + 10f, entry.Size.Y);
    }

    /// <summary>
    /// Handles <see cref="NRelicHistory.OnRelicClicked"/> while skipping hidden pooled holders so
    /// the Inspect Relic screen only paginates through relics from the currently displayed run.
    /// </summary>
    public static void OpenInspectRelicForVisibleHolders(NRelicHistory relicHistory, NRelic clickedRelic)
    {
        Control container = RelicContainerRef(relicHistory);
        var visibleModels = new List<RelicModel>();
        foreach (Node child in container.GetChildren())
        {
            if (child is NRelicBasicHolder holder && holder.Visible)
            {
                visibleModels.Add(holder.Relic.Model);
            }
        }

        if (visibleModels.Count > 0)
        {
            NGame.Instance?.GetInspectRelicScreen().Open(visibleModels, clickedRelic.Model);
        }
    }

    private static void ClearUnpooledChildren(Control container)
    {
        if (container.GetChildCount() == 0)
        {
            return;
        }

        foreach (Node child in container.GetChildren())
        {
            container.RemoveChildSafely(child);
            child.QueueFreeSafely();
        }
    }

    private static IReadOnlyList<T> AsReadOnlyList<T>(IEnumerable<T> source)
    {
        return source as IReadOnlyList<T> ?? source.ToList();
    }

    private static void PruneInvalidNodes<T>(List<T> list) where T : GodotObject
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (!GodotObject.IsInstanceValid(list[i]))
            {
                list.RemoveAt(i);
            }
        }
    }

    private void PruneInvalidActSlots()
    {
        for (int i = _actPool.Count - 1; i >= 0; i--)
        {
            if (!GodotObject.IsInstanceValid(_actPool[i].ActNode))
            {
                _actPool.RemoveAt(i);
            }
        }
    }

    private void PruneInvalidDeckSlots()
    {
        for (int i = _deckPool.Count - 1; i >= 0; i--)
        {
            if (!GodotObject.IsInstanceValid(_deckPool[i].Entry))
            {
                _deckPool.RemoveAt(i);
            }
        }
    }

    private void PruneInvalidBadgeSlots()
    {
        for (int i = _badgePool.Count - 1; i >= 0; i--)
        {
            if (!GodotObject.IsInstanceValid(_badgePool[i].Badge))
            {
                _badgePool.RemoveAt(i);
            }
        }
    }

    private void PruneInvalidPotionSlots()
    {
        for (int i = _potionHolderPool.Count - 1; i >= 0; i--)
        {
            if (!GodotObject.IsInstanceValid(_potionHolderPool[i].Holder))
            {
                _potionHolderPool.RemoveAt(i);
            }
        }
    }
}
