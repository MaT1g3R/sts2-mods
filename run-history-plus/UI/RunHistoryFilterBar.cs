using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Debug;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Migrations;
using RunHistoryPlus.Core;
using RunHistoryPlus.Patches;

namespace RunHistoryPlus.UI;

/// <summary>
/// Attaches native STS2 filter dropdowns, virtualised run selector dropdown, sort controls,
/// "More Filters" button, layout skeleton, and empty-filter state to NRunHistory.
///
/// Performance & memory design:
/// - Opening Run History returns immediately on the same frame with a layout skeleton while
///   filename enumeration and run #0 load off-thread.
/// - Default Date sort orders strictly from .run filename timestamps (zero extra .run reads).
/// - Run Selector uses a fixed ~17-row virtualised pool and parses visible metadata on demand.
/// - Date-sorted filters stream matches batch-by-batch live; non-Date sorts show scan progress
///   and populate once complete.
/// - Prev/Next flipping uses a configurable sliding chunk cache (default 16, max 3 chunks).
/// - Closing Run History cancels all work and discards all caches, pooled rows, More Filters
///   UI, and vanilla NRunHistory run data/nodes.
/// </summary>
internal sealed class RunHistoryFilterBar
{
    private const string KreonBoldPath = "res://themes/kreon_bold_glyph_space_one.tres";
    private const string KreonRegularPath = "res://themes/kreon_regular_glyph_space_one.tres";
    private const int VisibleMetadataMargin = 8;

    private static readonly Color CreamColor = new("FFF6E2");
    private static readonly Color GoldColor = new("EFC851");
    private static readonly Color MutedColor = new(0.82f, 0.87f, 0.85f, 0.85f);

    private static readonly AccessTools.FieldRef<NRunHistory, List<string>> RunNamesRef =
        AccessTools.FieldRefAccess<NRunHistory, List<string>>("_runNames");

    private static readonly AccessTools.FieldRef<NRunHistory, int> IndexRef =
        AccessTools.FieldRefAccess<NRunHistory, int>("_index");

    private static readonly AccessTools.FieldRef<NRunHistory, RunHistory> HistoryRef =
        AccessTools.FieldRefAccess<NRunHistory, RunHistory>("_history");

    private static readonly AccessTools.FieldRef<NRunHistory, NScrollableContainer> ScreenContentsRef =
        AccessTools.FieldRefAccess<NRunHistory, NScrollableContainer>("_screenContents");

    private static readonly AccessTools.FieldRef<NRunHistory, NRunHistoryArrowButton> PrevButtonRef =
        AccessTools.FieldRefAccess<NRunHistory, NRunHistoryArrowButton>("_prevButton");

    private static readonly AccessTools.FieldRef<NRunHistory, NRunHistoryArrowButton> NextButtonRef =
        AccessTools.FieldRefAccess<NRunHistory, NRunHistoryArrowButton>("_nextButton");

    private static readonly AccessTools.FieldRef<NRunHistory, Control> OutOfDateVisualRef =
        AccessTools.FieldRefAccess<NRunHistory, Control>("_outOfDateVisual");

    private static readonly AccessTools.FieldRef<NRunHistory, NRunHistoryPlayerIcon?> SelectedPlayerIconRef =
        AccessTools.FieldRefAccess<NRunHistory, NRunHistoryPlayerIcon?>("_selectedPlayerIcon");

    private static readonly AccessTools.FieldRef<NRunHistory, Tween?> ScreenTweenRef =
        AccessTools.FieldRefAccess<NRunHistory, Tween?>("_screenTween");

    private static readonly AccessTools.FieldRef<NRunHistory, Control> PlayerIconContainerRef =
        AccessTools.FieldRefAccess<NRunHistory, Control>("_playerIconContainer");

    private static readonly AccessTools.FieldRef<NRunHistory, Control> PotionHolderRef =
        AccessTools.FieldRefAccess<NRunHistory, Control>("_potionHolder");

    private static readonly AccessTools.FieldRef<NRunHistory, Control> BadgeContainerRef =
        AccessTools.FieldRefAccess<NRunHistory, Control>("_badgeContainer");

    private static readonly AccessTools.FieldRef<NRunHistory, NMapPointHistory> MapPointHistoryRef =
        AccessTools.FieldRefAccess<NRunHistory, NMapPointHistory>("_mapPointHistory");

    private static readonly AccessTools.FieldRef<NRunHistory, NRelicHistory> RelicHistoryRef =
        AccessTools.FieldRefAccess<NRunHistory, NRelicHistory>("_relicHistory");

    private static readonly AccessTools.FieldRef<NRunHistory, NDeckHistory> DeckHistoryRef =
        AccessTools.FieldRefAccess<NRunHistory, NDeckHistory>("_deckHistory");

    private static readonly AccessTools.FieldRef<NMapPointHistory, Control> MapActContainerRef =
        AccessTools.FieldRefAccess<NMapPointHistory, Control>("_actContainer");

    private static readonly AccessTools.FieldRef<NMapPointHistory, List<NActHistoryEntry>> MapActHistoriesRef =
        AccessTools.FieldRefAccess<NMapPointHistory, List<NActHistoryEntry>>("_actHistories");

    private static readonly AccessTools.FieldRef<NRelicHistory, Control> RelicContainerRef =
        AccessTools.FieldRefAccess<NRelicHistory, Control>("_relicsContainer");

    private static readonly AccessTools.FieldRef<NDeckHistory, Control> DeckCardContainerRef =
        AccessTools.FieldRefAccess<NDeckHistory, Control>("_cardContainer");

    private static readonly AccessTools.FieldRef<NDeckHistory, List<CardModel>> DeckAllCardsRef =
        AccessTools.FieldRefAccess<NDeckHistory, List<CardModel>>("_allCards");

    private static readonly Action<NRunHistory, RunHistory> DisplayRunDelegate =
        AccessTools.MethodDelegate<Action<NRunHistory, RunHistory>>(
            AccessTools.Method(typeof(NRunHistory), "DisplayRun", new[] { typeof(RunHistory) }));

    private static readonly FieldInfo? RunHistorySaveManagerField =
        AccessTools.Field(typeof(SaveManager), "_runHistorySaveManager");

    private static readonly FieldInfo? MigrationManagerField =
        AccessTools.Field(typeof(RunHistorySaveManager), "_migrationManager");

    private static readonly FieldInfo? MinimumSupportedVersionsField =
        AccessTools.Field(typeof(MigrationManager), "_minimumSupportedVersions");

    private sealed class RunHistoryLoadOutcome
    {
        public required string FileName { get; init; }
        public RunHistory? History { get; init; }
        public RunSummary? Summary { get; init; }
        public bool NeedsMainThreadFallback { get; init; }
        public bool Failed { get; init; }
        public string? ErrorMessage { get; init; }
    }

    private readonly NRunHistory _screen;
    private readonly RunFilterState _state = new();
    private readonly List<RunFileEntry> _activeEntries = new();
    private readonly Dictionary<string, RunFileEntry> _entriesByFileName = new(StringComparer.Ordinal);
    private readonly List<NativeDropdown> _dropdowns = new();
    private readonly HashSet<string> _knownCharacterIds = new(StringComparer.OrdinalIgnoreCase);

    private readonly AsyncRunQueryController _queryController;
    private readonly RunChunkCache<RunHistoryLoadOutcome> _chunkCache;
    private readonly FastRunHistoryRenderer _fastRenderer;

    private NativeDropdown? _outcomeDropdown;
    private NativeDropdown? _characterDropdown;
    private NativeDropdown? _gameTypeDropdown;
    private MarginContainer? _contentMargin;
    private bool _hadContentMarginTopOverride;
    private int _originalContentMarginTop;
    private Control? _leftFilters;
    private Control? _rightSort;
    private Control? _runSelectorHolder;
    private NativeDropdown? _runSelectorDropdown;
    private NativeDropdown? _sortFieldDropdown;
    private NativeDropdown? _sortDirectionDropdown;
    private Font? _boldFont;

    private Label? _matchCountLabel;
    private Label? _playerCountValueLabel;
    private DoubleEndedPlayerSlider? _playerCountSlider;
    private Button? _moreFiltersButton;
    private Control? _emptyStateOverlay;
    private MoreFiltersPanel? _moreFiltersPanel;
    private SeedCopyController? _seedCopyController;
    private RunHistorySkeletonOverlay? _skeletonOverlay;

    // Session snapshots captured on the main thread when the screen opens
    private string? _sessionHistoryDir;
    private ulong _sessionLocalPlayerId;
    private Dictionary<string, string> _sessionCharNames = new(StringComparer.OrdinalIgnoreCase);
    private int _sessionLatestSchemaVersion = -1;
    private int _sessionMinSupportedSchemaVersion = 8;
    private Dictionary<int, IMigration> _sessionMigrationsByFromVersion = new();

    private CancellationTokenSource? _openCts;
    private long _openGeneration;
    private ulong _openStartedFrame;
    private long _selectionGeneration;
    private long _queryGeneration;
    private bool _isEnumerating;
    private bool _isQueryScanning;
    private bool _pendingQueryAfterEnum;
    private bool _hasSessionState;
    private bool _disposed;

    public bool IsSkeletonVisible => _skeletonOverlay?.Visible == true;

    public RunHistoryFilterBar(NRunHistory screen)
    {
        _screen = screen;
        _queryController = new AsyncRunQueryController(LoadRunSummaryOnBackgroundThread);
        _chunkCache = new RunChunkCache<RunHistoryLoadOutcome>(
            LoadFullRunOnBackgroundThreadAsync,
            RunHistorySettingsStore.Instance.ChunkSize,
            RunHistorySettings.MaxCachedChunks,
            shouldCache: static outcome => !outcome.NeedsMainThreadFallback);
        _fastRenderer = new FastRunHistoryRenderer(screen);

        BuildUi();

        RunHistorySettingsStore.Instance.ChunkSizeChanged += OnChunkSizeSettingChanged;
        _screen.SubmenuClosed += OnSubmenuClosed;
        _screen.TreeExited += OnScreenTreeExited;
    }

    private void BuildUi()
    {
        Font? boldFont = GD.Load<Font>(KreonBoldPath);
        Font? regularFont = GD.Load<Font>(KreonRegularPath);
        _boldFont = boldFont;

        // Nudge main content slightly down so the centered Run Selector dropdown has clean headroom
        _contentMargin = _screen.GetNodeOrNull<MarginContainer>("ScreenContents/Content");
        if (_contentMargin != null)
        {
            _hadContentMarginTopOverride = _contentMargin.HasThemeConstantOverride("margin_top");
            if (_hadContentMarginTopOverride)
            {
                _originalContentMarginTop = _contentMargin.GetThemeConstant("margin_top");
            }
            _contentMargin.AddThemeConstantOverride("margin_top", 78);
        }

        // --- Layout Skeleton Overlay (sits behind filter controls, above ScreenContents area) ---
        _skeletonOverlay = new RunHistorySkeletonOverlay(boldFont);
        _screen.AddChild(_skeletonOverlay.Root);

        // --- Top-left: Outcome, Character, Game Type dropdowns + player count + match count ---
        Control leftFilters = new Control
        {
            Name = "RunHistoryPlusLeftFilters",
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _leftFilters = leftFilters;
        leftFilters.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        leftFilters.OffsetLeft = 20f;
        leftFilters.OffsetTop = 60f;
        leftFilters.OffsetRight = 240f;
        leftFilters.OffsetBottom = 356f;
        _screen.AddChild(leftFilters);

        Label filterLabel = CreateSectionLabel("Filter", boldFont);
        PlaceChild(filterLabel, 0f, 0f, 220f, 24f);
        leftFilters.AddChild(filterLabel);

        _outcomeDropdown = CreateDropdown("OutcomeDropdown", 220f, 40f, 36f, 240f, 19, 17);
        _characterDropdown = CreateDropdown("CharacterDropdown", 220f, 40f, 36f, 360f, 19, 17);
        _gameTypeDropdown = CreateDropdown("GameTypeDropdown", 220f, 40f, 36f, 280f, 19, 17);

        if (_outcomeDropdown != null)
        {
            PlaceChild(_outcomeDropdown.Root, 0f, 28f, 220f, 40f);
            leftFilters.AddChild(_outcomeDropdown.Root);
        }
        if (_characterDropdown != null)
        {
            PlaceChild(_characterDropdown.Root, 0f, 76f, 220f, 40f);
            leftFilters.AddChild(_characterDropdown.Root);
        }
        if (_gameTypeDropdown != null)
        {
            PlaceChild(_gameTypeDropdown.Root, 0f, 124f, 220f, 40f);
            leftFilters.AddChild(_gameTypeDropdown.Root);
        }

        Label playersLabel = CreateSectionLabel("Players", boldFont);
        PlaceChild(playersLabel, 0f, 174f, 96f, 24f);
        leftFilters.AddChild(playersLabel);

        _playerCountValueLabel = new Label
        {
            Name = "PlayerCountValueLabel",
            Text = RunFilterEngine.FormatPlayerCountRange(_state.MinPlayerCount, _state.MaxPlayerCount),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        if (regularFont != null) _playerCountValueLabel.AddThemeFontOverride("font", regularFont);
        _playerCountValueLabel.AddThemeFontSizeOverride("font_size", 17);
        _playerCountValueLabel.AddThemeColorOverride("font_color", MutedColor);
        _playerCountValueLabel.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.5f));
        _playerCountValueLabel.AddThemeConstantOverride("shadow_offset_x", 2);
        _playerCountValueLabel.AddThemeConstantOverride("shadow_offset_y", 1);
        PlaceChild(_playerCountValueLabel, 96f, 174f, 124f, 24f);
        leftFilters.AddChild(_playerCountValueLabel);

        _playerCountSlider = new DoubleEndedPlayerSlider(boldFont, OnPlayerCountPreview, OnPlayerCountCommitted);
        PlaceChild(_playerCountSlider.Root, 0f, 198f, 220f, 58f);
        leftFilters.AddChild(_playerCountSlider.Root);

        _matchCountLabel = new Label
        {
            Name = "MatchCountLabel",
            Text = "",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        if (regularFont != null) _matchCountLabel.AddThemeFontOverride("font", regularFont);
        _matchCountLabel.AddThemeFontSizeOverride("font_size", 17);
        _matchCountLabel.AddThemeColorOverride("font_color", MutedColor);
        _matchCountLabel.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.5f));
        _matchCountLabel.AddThemeConstantOverride("shadow_offset_x", 2);
        _matchCountLabel.AddThemeConstantOverride("shadow_offset_y", 1);
        PlaceChild(_matchCountLabel, 0f, 260f, 220f, 28f);
        leftFilters.AddChild(_matchCountLabel);

        // --- Top-center: Virtualised Run Selector dropdown ---
        _runSelectorHolder = new Control
        {
            Name = "RunHistoryPlusRunSelectorHolder",
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _runSelectorHolder.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _runSelectorHolder.OffsetLeft = -220f;
        _runSelectorHolder.OffsetRight = 220f;
        _runSelectorHolder.OffsetTop = 18f;
        _runSelectorHolder.OffsetBottom = 62f;
        _screen.AddChild(_runSelectorHolder);

        _runSelectorDropdown = CreateDropdown("RunSelectorDropdown", 440f, 42f, 38f, 480f, 20, 18, useRichText: true);
        if (_runSelectorDropdown != null)
        {
            PlaceChild(_runSelectorDropdown.Root, 0f, 0f, 440f, 42f);
            _runSelectorHolder.AddChild(_runSelectorDropdown.Root);
            ConfigureVirtualRunSelectorDropdown();
        }

        // --- Top-right: Sort & Sort Direction dropdowns ---
        const float rightSortWidth = 154f;
        Control rightSort = new Control
        {
            Name = "RunHistoryPlusRightSort",
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _rightSort = rightSort;
        rightSort.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        rightSort.GrowHorizontal = Control.GrowDirection.Begin;
        rightSort.OffsetLeft = -16f - rightSortWidth;
        rightSort.OffsetTop = 60f;
        rightSort.OffsetRight = -16f;
        rightSort.OffsetBottom = 232f;
        _screen.AddChild(rightSort);

        Label sortLabel = CreateSectionLabel("Sort", boldFont, HorizontalAlignment.Right);
        PlaceChild(sortLabel, 0f, 0f, rightSortWidth, 24f);
        rightSort.AddChild(sortLabel);

        _sortFieldDropdown = CreateDropdown("SortFieldDropdown", rightSortWidth, 40f, 36f, 260f, 19, 17);
        if (_sortFieldDropdown != null)
        {
            PlaceChild(_sortFieldDropdown.Root, 0f, 28f, rightSortWidth, 40f);
            rightSort.AddChild(_sortFieldDropdown.Root);
        }

        Label sortDirLabel = CreateSectionLabel("Sort Direction", boldFont, HorizontalAlignment.Right);
        PlaceChild(sortDirLabel, 0f, 78f, rightSortWidth, 24f);
        rightSort.AddChild(sortDirLabel);

        _sortDirectionDropdown = CreateDropdown("SortDirectionDropdown", rightSortWidth, 40f, 36f, 160f, 19, 17);
        if (_sortDirectionDropdown != null)
        {
            PlaceChild(_sortDirectionDropdown.Root, 0f, 106f, rightSortWidth, 40f);
            rightSort.AddChild(_sortDirectionDropdown.Root);
        }

        // --- Left-side "More Filters" button ---
        _moreFiltersPanel = new MoreFiltersPanel(_state, OnMoreFiltersChanged);

        _moreFiltersButton = MoreFiltersPanel.CreateStyledButton(
            "More Filters",
            boldFont,
            () =>
            {
                CloseAllDropdowns();
                UpdateMoreFiltersMatchSummary();
                _moreFiltersPanel.Toggle();
            },
            new Vector2(200f, 52f));
        _moreFiltersButton.Name = "MoreFiltersButton";
        _moreFiltersButton.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _moreFiltersButton.GrowVertical = Control.GrowDirection.Begin;
        _moreFiltersButton.OffsetLeft = 20f;
        _moreFiltersButton.OffsetRight = 220f;
        _moreFiltersButton.OffsetTop = -436f;
        _moreFiltersButton.OffsetBottom = -384f;
        _screen.AddChild(_moreFiltersButton);

        // --- Empty-state overlay when 0 runs match current filters ---
        _emptyStateOverlay = BuildEmptyStateOverlay(boldFont, regularFont);
        _screen.AddChild(_emptyStateOverlay);

        // Add modal last so it sits above everything else
        _screen.AddChild(_moreFiltersPanel.Root);

        // Click-to-copy seed with hover UX hint
        _seedCopyController = new SeedCopyController(_screen, () => HistoryRef(_screen)?.Seed, regularFont);

        PopulateStaticDropdowns();
    }

    private NativeDropdown? CreateDropdown(
        string name,
        float width,
        float height,
        float itemHeight,
        float maxListHeight,
        int fontSize,
        int itemFontSize,
        bool useRichText = false)
    {
        NativeDropdown? dropdown = NativeDropdown.Create(name, width, height, itemHeight, maxListHeight, fontSize, itemFontSize, useRichText);
        if (dropdown != null)
        {
            dropdown.Opened += OnDropdownOpened;
            _dropdowns.Add(dropdown);
        }
        return dropdown;
    }

    private void OnDropdownOpened(NativeDropdown opened)
    {
        foreach (NativeDropdown dd in _dropdowns)
        {
            if (dd != opened && dd.IsOpen)
            {
                dd.Close();
            }
        }
    }

    public void CloseAllDropdowns()
    {
        foreach (NativeDropdown dd in _dropdowns)
        {
            if (dd.IsOpen)
            {
                dd.Close();
            }
        }
    }

    public bool HasOpenDropdown()
    {
        foreach (NativeDropdown dd in _dropdowns)
        {
            if (dd.IsOpen)
            {
                return true;
            }
        }
        return false;
    }

    public bool HandleKeyInput(InputEvent inputEvent)
    {
        if (inputEvent is not InputEventKey { Pressed: true } keyEvent)
        {
            return false;
        }

        if (!_screen.IsVisibleInTree() || NDevConsole.IsConsoleVisible || !ActiveScreenContext.Instance.IsCurrent(_screen))
        {
            return false;
        }

        Control? focusOwner = _screen.GetViewport()?.GuiGetFocusOwner();
        if (focusOwner is TextEdit or LineEdit)
        {
            return false;
        }

        if (keyEvent.Keycode == Key.Escape)
        {
            if (keyEvent.Echo)
            {
                return false;
            }

            if (_moreFiltersPanel is { Visible: true })
            {
                _moreFiltersPanel.Hide();
                _screen.GetViewport()?.SetInputAsHandled();
                return true;
            }

            if (HasOpenDropdown())
            {
                CloseAllDropdowns();
                _screen.GetViewport()?.SetInputAsHandled();
                return true;
            }

            return false;
        }

        if (keyEvent.CtrlPressed || keyEvent.AltPressed || keyEvent.MetaPressed)
        {
            return false;
        }

        if (_moreFiltersPanel is { Visible: true } || HasOpenDropdown())
        {
            return false;
        }

        if (NControllerManager.Instance?.IsUsingDirectionalNavigation == true)
        {
            return false;
        }

        if (keyEvent.Keycode == Key.Left)
        {
            NRunHistoryArrowButton? prev = PrevButtonRef(_screen);
            if (prev != null && prev.IsEnabled && IndexRef(_screen) < RunNamesRef(_screen).Count - 1)
            {
                StepRun(1);
                _screen.GetViewport()?.SetInputAsHandled();
                return true;
            }
        }
        else if (keyEvent.Keycode == Key.Right)
        {
            NRunHistoryArrowButton? next = NextButtonRef(_screen);
            if (next != null && next.IsEnabled && IndexRef(_screen) > 0)
            {
                StepRun(-1);
                _screen.GetViewport()?.SetInputAsHandled();
                return true;
            }
        }

        return false;
    }

    public void StepRun(int delta)
    {
        if (_disposed || !GodotObject.IsInstanceValid(_screen))
        {
            return;
        }

        List<string> runNames = RunNamesRef(_screen);
        int targetIndex = IndexRef(_screen) + delta;
        if (targetIndex < 0 || targetIndex >= runNames.Count)
        {
            return;
        }

        TaskHelper.RunSafely(SelectRunAsync(targetIndex));
    }

    public void RenderRunFast(RunHistory history)
    {
        if (_disposed || !GodotObject.IsInstanceValid(_screen))
        {
            return;
        }

        _fastRenderer.DisplayRun(history);
    }

    public void SelectPlayerFast(NRunHistoryPlayerIcon playerIcon)
    {
        if (_disposed || !GodotObject.IsInstanceValid(_screen))
        {
            return;
        }

        _fastRenderer.SelectPlayer(playerIcon);
    }

    /// <summary>
    /// Enters Run History immediately on the click frame with zero synchronous disk I/O.
    /// Enumerates *.run filenames off-thread, sorts by filename timestamp, and loads run #0
    /// via the chunked preloader while showing the layout skeleton.
    /// </summary>
    public void OnSubmenuOpenedAsync()
    {
        if (_disposed)
        {
            return;
        }

        DiscardAllInMemoryState();

        _hasSessionState = true;
        long openGen = ++_openGeneration;
        _openStartedFrame = Engine.GetProcessFrames();
        _openCts = new CancellationTokenSource();
        CancellationToken openToken = _openCts.Token;

        _isEnumerating = true;
        _isQueryScanning = false;
        _pendingQueryAfterEnum = false;

        _state.ResetAll();
        _outcomeDropdown?.SetSelectedText(RunFilterEngine.GetOutcomeLabel(_state.Outcome));
        _gameTypeDropdown?.SetSelectedText(RunFilterEngine.GetGameTypeLabel(_state.GameType));
        _sortFieldDropdown?.SetSelectedText(RunFilterEngine.GetSortFieldLabel(_state.SortBy));
        _sortDirectionDropdown?.SetSelectedText(RunFilterEngine.GetSortDirectionLabel(_state.SortDirection));
        UpdatePlayerCountUi();
        PopulateCharacterDropdown(Array.Empty<RunSummary>());
        UpdateMoreFiltersButtonLabel();
        _moreFiltersPanel?.RefreshState();

        HideEmptyState();
        SetOutOfDateVisualVisible(false);
        UpdateArrowButtons(0, 0);
        SetScreenContentsVisible(false);
        _skeletonOverlay?.Show(progressText: null);

        _runSelectorDropdown?.SetVirtualCount(0, resetScroll: true);
        _runSelectorDropdown?.SetSelectedText("");
        if (_matchCountLabel != null)
        {
            _matchCountLabel.Text = "";
        }
        UpdateMoreFiltersMatchSummary();

        // Snapshot main-thread-only services before moving to thread pool
        _sessionHistoryDir = TryResolveExistingHistoryDir();
        _sessionLocalPlayerId = TryGetLocalPlayerId();
        _sessionCharNames = SnapshotCharacterDisplayNames();
        SnapshotRunHistoryMigrations(
            out _sessionLatestSchemaVersion,
            out _sessionMinSupportedSchemaVersion,
            out _sessionMigrationsByFromVersion);

        string? historyDir = _sessionHistoryDir;
        if (!string.IsNullOrEmpty(historyDir))
        {
            _ = Task.Run(async () =>
            {
                var entries = new List<RunFileEntry>();
                try
                {
                    foreach (string fullPath in Directory.EnumerateFiles(historyDir, "*.run"))
                    {
                        if (openToken.IsCancellationRequested)
                        {
                            return;
                        }

                        string fileName = Path.GetFileName(fullPath);
                        RunFileEntry entry = RunHistoryFileIndex.ParseEntry(fileName);
                        if (!entry.HasParsedTimestamp)
                        {
                            long fallbackTs = new DateTimeOffset(File.GetLastWriteTimeUtc(fullPath)).ToUnixTimeSeconds();
                            entry = RunHistoryFileIndex.ParseEntry(fileName, fallbackTs);
                        }
                        entries.Add(entry);
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn($"[RunHistoryPlus] Failed enumerating history dir '{historyDir}': {ex.Message}");
                }

                if (openToken.IsCancellationRequested)
                {
                    return;
                }

                List<RunFileEntry> sortedDesc = RunHistoryFileIndex.SortByDate(entries, SortDirection.Descending);

                // Collapse enumeration + run #0 load into a single background hop
                RunHistoryLoadOutcome? initialRun0Outcome = null;
                if (sortedDesc.Count > 0)
                {
                    try
                    {
                        initialRun0Outcome = await LoadFullRunOnBackgroundThreadAsync(
                            sortedDesc[0].FileName,
                            openToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        initialRun0Outcome = new RunHistoryLoadOutcome
                        {
                            FileName = sortedDesc[0].FileName,
                            Failed = true,
                            ErrorMessage = ex.Message
                        };
                    }
                }

                if (openToken.IsCancellationRequested)
                {
                    return;
                }

                Callable.From(() => OnEnumerationCompleted(openGen, sortedDesc, initialRun0Outcome)).CallDeferred();
            }, openToken);
        }
        else
        {
            // Fallback to SaveManager on main thread if directory could not be resolved directly
            List<string> names = SaveManager.Instance.GetAllRunHistoryNames();
            var entries = new List<RunFileEntry>(names.Count);
            for (int i = 0; i < names.Count; i++)
            {
                entries.Add(RunHistoryFileIndex.ParseEntry(names[i]));
            }
            List<RunFileEntry> sortedDesc = RunHistoryFileIndex.SortByDate(entries, SortDirection.Descending);
            Callable.From(() => OnEnumerationCompleted(openGen, sortedDesc, initialRun0Outcome: null)).CallDeferred();
        }
    }

    private void OnEnumerationCompleted(
        long openGen,
        List<RunFileEntry> sortedDesc,
        RunHistoryLoadOutcome? initialRun0Outcome)
    {
        if (_disposed || openGen != _openGeneration || !GodotObject.IsInstanceValid(_screen))
        {
            return;
        }

        // If background enumeration + run #0 load finished before the click frame rendered the
        // Run History screen and skeleton, wait until the first skeleton frame is actually drawn
        // so cold DisplayRun node instantiation never freezes the Compendium button click.
        if (Engine.GetProcessFrames() < _openStartedFrame + 2)
        {
            TaskHelper.RunSafely(FinishOpenAfterSkeletonFrameAsync(openGen, sortedDesc, initialRun0Outcome));
            return;
        }

        CompleteOpenWithEnumeratedRuns(openGen, sortedDesc, initialRun0Outcome);
    }

    private async Task FinishOpenAfterSkeletonFrameAsync(
        long openGen,
        List<RunFileEntry> sortedDesc,
        RunHistoryLoadOutcome? initialRun0Outcome)
    {
        while (!_disposed &&
               openGen == _openGeneration &&
               GodotObject.IsInstanceValid(_screen) &&
               Engine.GetProcessFrames() < _openStartedFrame + 2)
        {
            await _screen.AwaitProcessFrame();
        }

        if (_disposed || openGen != _openGeneration || !GodotObject.IsInstanceValid(_screen))
        {
            return;
        }

        CompleteOpenWithEnumeratedRuns(openGen, sortedDesc, initialRun0Outcome);
    }

    private void CompleteOpenWithEnumeratedRuns(
        long openGen,
        List<RunFileEntry> sortedDesc,
        RunHistoryLoadOutcome? initialRun0Outcome)
    {
        if (_disposed || openGen != _openGeneration || !GodotObject.IsInstanceValid(_screen))
        {
            return;
        }

        _isEnumerating = false;
        _queryController.SetAllFiles(sortedDesc);

        _entriesByFileName.Clear();
        for (int i = 0; i < sortedDesc.Count; i++)
        {
            _entriesByFileName[sortedDesc[i].FileName] = sortedDesc[i];
        }

        if (_pendingQueryAfterEnum || !_state.IsDefault)
        {
            if (initialRun0Outcome?.Summary != null)
            {
                _queryController.RecordSummary(initialRun0Outcome.Summary);
            }
            _pendingQueryAfterEnum = false;
            RequestFilterOrSortUpdate();
            return;
        }

        SetActiveEntries(sortedDesc, preserveMatchingChunkCache: false, resetScroll: true);
        UpdateMatchCountDisplay();

        if (_activeEntries.Count == 0)
        {
            _skeletonOverlay?.Hide();
            ShowEmptyState();
            _runSelectorDropdown?.SetSelectedText("No runs found");
            return;
        }

        if (initialRun0Outcome != null &&
            string.Equals(initialRun0Outcome.FileName, _activeEntries[0].FileName, StringComparison.Ordinal))
        {
            RunHistoryLoadOutcome finalOutcome = initialRun0Outcome.NeedsMainThreadFallback
                ? LoadRunOutcomeViaSaveManagerOnMainThread(initialRun0Outcome.FileName)
                : initialRun0Outcome;
            _chunkCache.StoreLoaded(finalOutcome.FileName, finalOutcome);
        }

        TaskHelper.RunSafely(SelectRunAsync(0));
    }

    public Task SelectRunAsync(int index)
    {
        if (_disposed || !GodotObject.IsInstanceValid(_screen))
        {
            return Task.CompletedTask;
        }

        List<string> runNames = RunNamesRef(_screen);
        if (runNames.Count == 0)
        {
            if (_isEnumerating || _isQueryScanning)
            {
                return Task.CompletedTask;
            }

            _skeletonOverlay?.Hide();
            ShowEmptyState();
            return Task.CompletedTask;
        }

        if (_isEnumerating && _chunkCache.FileCount == 0)
        {
            return Task.CompletedTask;
        }

        if (index < 0 || index >= runNames.Count)
        {
            Log.Error($"[RunHistoryPlus] Invalid run index {index}, valid range is 0-{runNames.Count - 1}");
            return Task.CompletedTask;
        }

        long openGen = _openGeneration;
        long selGen = ++_selectionGeneration;
        CancellationToken openToken = _openCts?.Token ?? CancellationToken.None;
        string fileName = runNames[index];

        IndexRef(_screen) = index;
        UpdateArrowButtons(index, runNames.Count);
        SetOutOfDateVisualVisible(false);
        SyncSelectedRunLabel(index);

        if (_chunkCache.TryGet(fileName, out RunHistoryLoadOutcome? cached) && cached != null && !cached.NeedsMainThreadFallback)
        {
            ApplyLoadedRunOutcome(index, cached);
            _chunkCache.PrefetchAround(index);
            return Task.CompletedTask;
        }

        // Cache miss -> keep layout skeleton visible while urgent background load runs
        SetScreenContentsVisible(false);
        if (!_isQueryScanning)
        {
            _skeletonOverlay?.Show(progressText: null);
        }

        if (index >= _chunkCache.FileCount)
        {
            _chunkCache.SetFileList(runNames, preserveMatchingCache: true);
        }

        return LoadUrgentAndApplyAsync(index, fileName, openGen, selGen, openToken);
    }

    private async Task LoadUrgentAndApplyAsync(
        int index,
        string fileName,
        long openGen,
        long selGen,
        CancellationToken openToken)
    {
        RunHistoryLoadOutcome? outcome = null;
        try
        {
            outcome = await _chunkCache.GetOrLoadUrgentAsync(index, openToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            outcome = new RunHistoryLoadOutcome
            {
                FileName = fileName,
                Failed = true,
                ErrorMessage = ex.Message
            };
        }

        Callable.From(() =>
        {
            if (_disposed || openGen != _openGeneration || selGen != _selectionGeneration ||
                !GodotObject.IsInstanceValid(_screen))
            {
                return;
            }

            RunHistoryLoadOutcome finalOutcome = outcome;
            if (finalOutcome.NeedsMainThreadFallback)
            {
                finalOutcome = LoadRunOutcomeViaSaveManagerOnMainThread(fileName);
                _chunkCache.StoreLoaded(fileName, finalOutcome);
            }

            ApplyLoadedRunOutcome(index, finalOutcome);
            _chunkCache.PrefetchAround(index);
        }).CallDeferred();
    }

    private void ApplyLoadedRunOutcome(int index, RunHistoryLoadOutcome outcome)
    {
        _skeletonOverlay?.Hide();

        if (outcome.Summary != null)
        {
            _queryController.RecordSummary(outcome.Summary);
            _runSelectorDropdown?.RefreshVisibleVirtualItems();
        }

        if (outcome.Failed || outcome.History == null)
        {
            Log.Error($"[RunHistoryPlus] Could not load run {outcome.FileName} at index {index}: {outcome.ErrorMessage}");
            SetScreenContentsVisible(false);
            SetOutOfDateVisualVisible(true);
            SyncSelectedRunLabel(index);
            return;
        }

        if (outcome.Summary == null)
        {
            RunSummary summary = BuildSummaryFromLoadedHistory(outcome.FileName, outcome.History);
            _queryController.RecordSummary(summary);
            _runSelectorDropdown?.RefreshVisibleVirtualItems();
        }

        SetOutOfDateVisualVisible(false);
        HideEmptyState();
        SetScreenContentsVisible(true);

        NScrollableContainer? contents = ScreenContentsRef(_screen);
        if (contents != null && GodotObject.IsInstanceValid(contents))
        {
            ScreenTweenRef(_screen)?.Kill();
            ScreenTweenRef(_screen) = null;
            contents.Position = Vector2.Zero;
            contents.Modulate = Colors.White;
        }

        DisplayRunDelegate(_screen, outcome.History);
        RecenterContent();
        TaskHelper.RunSafely(RecenterContentAfterResizeAsync(_openGeneration, _selectionGeneration));

        // Keep arrows and selector header synced with the displayed run.
        UpdateArrowButtons(index, RunNamesRef(_screen).Count);
        SyncSelectedRunLabel(index);
    }

    private async Task RecenterContentAfterResizeAsync(long openGen, long selGen)
    {
        if (_disposed || !GodotObject.IsInstanceValid(_screen))
        {
            return;
        }

        await _screen.AwaitProcessFrame();

        Callable.From(() =>
        {
            if (_disposed || openGen != _openGeneration || selGen != _selectionGeneration ||
                !GodotObject.IsInstanceValid(_screen))
            {
                return;
            }

            RecenterContent();
        }).CallDeferred();
    }

    private void RecenterContent()
    {
        if (_contentMargin == null || !GodotObject.IsInstanceValid(_contentMargin))
        {
            return;
        }

        float targetWidth = Math.Max(1920f, _contentMargin.GetCombinedMinimumSize().X);
        _contentMargin.AnchorLeft = 0.5f;
        _contentMargin.AnchorRight = 0.5f;
        _contentMargin.OffsetLeft = -targetWidth * 0.5f;
        _contentMargin.OffsetRight = targetWidth * 0.5f;
    }

    private void RequestFilterOrSortUpdate()
    {
        if (_disposed)
        {
            return;
        }

        if (_isEnumerating)
        {
            _pendingQueryAfterEnum = true;
            return;
        }

        long openGen = _openGeneration;
        long queryGen = ++_queryGeneration;
        _selectionGeneration++;

        // Mode 1: Date sort with no active filters -> instant filename ordering, zero file reads.
        if (!_state.HasActiveFilters && _state.SortBy == SortField.Date)
        {
            _isQueryScanning = false;
            _ = _queryController.RunQueryAsync(
                _state,
                batch =>
                {
                    if (_disposed || openGen != _openGeneration || queryGen != _queryGeneration)
                    {
                        return;
                    }

                    SetActiveEntries(batch.NewMatches, preserveMatchingChunkCache: true, resetScroll: true);
                    UpdateMatchCountDisplay();

                    if (_activeEntries.Count == 0)
                    {
                        _skeletonOverlay?.Hide();
                        ShowEmptyState();
                        _runSelectorDropdown?.SetSelectedText("No matching runs");
                    }
                    else
                    {
                        HideEmptyState();
                        TaskHelper.RunSafely(SelectRunAsync(0));
                    }
                },
                static (_, _) => { },
                static _ => { });
            return;
        }

        // Mode 2: Date sort + active filters -> stream matches batch-by-batch in final Date order.
        if (_state.SortBy == SortField.Date)
        {
            _isQueryScanning = true;
            _activeEntries.Clear();
            RunNamesRef(_screen).Clear();
            _chunkCache.SetFileList(Array.Empty<string>(), preserveMatchingCache: false);
            _runSelectorDropdown?.SetVirtualCount(0, resetScroll: true);
            _runSelectorDropdown?.SetSelectedText("Searching...");

            HideEmptyState();
            SetOutOfDateVisualVisible(false);
            UpdateArrowButtons(0, 0);
            SetScreenContentsVisible(false);
            _skeletonOverlay?.Show(progressText: null);
            UpdateMatchCountDisplay(scanned: 0, total: _queryController.TotalFileCount);

            _ = _queryController.RunQueryAsync(
                _state,
                batch =>
                {
                    Callable.From(() => OnStreamingFilterBatch(openGen, queryGen, batch)).CallDeferred();
                },
                static (_, _) => { },
                static _ => { });
            return;
        }

        // Mode 3: Non-Date sort -> show scan progress on skeleton, populate sorted list once complete.
        _isQueryScanning = true;
        _activeEntries.Clear();
        RunNamesRef(_screen).Clear();
        _chunkCache.SetFileList(Array.Empty<string>(), preserveMatchingCache: false);
        _runSelectorDropdown?.SetVirtualCount(0, resetScroll: true);
        _runSelectorDropdown?.SetSelectedText("Sorting...");

        HideEmptyState();
        SetOutOfDateVisualVisible(false);
        UpdateArrowButtons(0, 0);
        SetScreenContentsVisible(false);

        string sortLabel = RunFilterEngine.GetSortFieldLabel(_state.SortBy);
        int totalFiles = _queryController.TotalFileCount;
        _skeletonOverlay?.Show($"Sorting by {sortLabel}... 0 / {totalFiles}");
        UpdateMatchCountDisplay(scanned: 0, total: totalFiles);

        _ = _queryController.RunQueryAsync(
            _state,
            static _ => { },
            (scanned, total) =>
            {
                Callable.From(() =>
                {
                    if (_disposed || openGen != _openGeneration || queryGen != _queryGeneration ||
                        !GodotObject.IsInstanceValid(_screen))
                    {
                        return;
                    }

                    _skeletonOverlay?.UpdateProgress($"Sorting by {sortLabel}... {scanned} / {total}");
                    UpdateMatchCountDisplay(scanned, total);
                }).CallDeferred();
            },
            sortedEntries =>
            {
                Callable.From(() => OnNonDateSortCompleted(openGen, queryGen, sortedEntries)).CallDeferred();
            });
    }

    private void OnStreamingFilterBatch(long openGen, long queryGen, QueryBatchUpdate batch)
    {
        if (_disposed || openGen != _openGeneration || queryGen != _queryGeneration ||
            !GodotObject.IsInstanceValid(_screen))
        {
            return;
        }

        bool wasEmpty = _activeEntries.Count == 0;

        if (batch.IsReset)
        {
            _activeEntries.Clear();
            RunNamesRef(_screen).Clear();
            _chunkCache.SetFileList(Array.Empty<string>(), preserveMatchingCache: false);
        }

        if (batch.NewMatches.Count > 0)
        {
            var newNames = new List<string>(batch.NewMatches.Count);
            List<string> runNames = RunNamesRef(_screen);

            for (int i = 0; i < batch.NewMatches.Count; i++)
            {
                RunFileEntry entry = batch.NewMatches[i];
                _activeEntries.Add(entry);
                runNames.Add(entry.FileName);
                newNames.Add(entry.FileName);
            }

            _chunkCache.AppendFiles(newNames);
            _runSelectorDropdown?.SetVirtualCount(_activeEntries.Count, resetScroll: wasEmpty);
        }

        if (batch.IsComplete)
        {
            _isQueryScanning = false;
            PopulateCharacterDropdown(_queryController.GetLoadedSummariesSnapshot());
        }

        UpdateMatchCountDisplay(batch.ScannedCount, batch.TotalCount);

        if (wasEmpty && _activeEntries.Count > 0)
        {
            HideEmptyState();
            TaskHelper.RunSafely(SelectRunAsync(0));
        }
        else if (_activeEntries.Count > 0)
        {
            UpdateArrowButtons(IndexRef(_screen), _activeEntries.Count);
        }
        else if (batch.IsComplete)
        {
            _skeletonOverlay?.Hide();
            ShowEmptyState();
            _runSelectorDropdown?.SetSelectedText("No matching runs");
        }
    }

    private void OnNonDateSortCompleted(long openGen, long queryGen, IReadOnlyList<RunFileEntry> sortedEntries)
    {
        if (_disposed || openGen != _openGeneration || queryGen != _queryGeneration ||
            !GodotObject.IsInstanceValid(_screen))
        {
            return;
        }

        _isQueryScanning = false;
        PopulateCharacterDropdown(_queryController.GetLoadedSummariesSnapshot());

        SetActiveEntries(sortedEntries, preserveMatchingChunkCache: false, resetScroll: true);
        UpdateMatchCountDisplay();

        if (_activeEntries.Count == 0)
        {
            _skeletonOverlay?.Hide();
            ShowEmptyState();
            _runSelectorDropdown?.SetSelectedText("No matching runs");
            return;
        }

        HideEmptyState();
        TaskHelper.RunSafely(SelectRunAsync(0));
    }

    private void SetActiveEntries(
        IReadOnlyList<RunFileEntry> entries,
        bool preserveMatchingChunkCache,
        bool resetScroll)
    {
        _activeEntries.Clear();
        List<string> runNames = RunNamesRef(_screen);
        runNames.Clear();

        for (int i = 0; i < entries.Count; i++)
        {
            RunFileEntry entry = entries[i];
            _activeEntries.Add(entry);
            runNames.Add(entry.FileName);
        }

        _chunkCache.SetFileList(runNames, preserveMatchingChunkCache);
        _runSelectorDropdown?.SetVirtualCount(_activeEntries.Count, resetScroll);
    }

    private void ConfigureVirtualRunSelectorDropdown()
    {
        _runSelectorDropdown?.EnableVirtualMode(
            FormatVirtualRunRowLabel,
            selectedIndex =>
            {
                if (selectedIndex >= 0 && selectedIndex < _activeEntries.Count)
                {
                    TaskHelper.RunSafely(SelectRunAsync(selectedIndex));
                }
            },
            OnVirtualVisibleRangeChanged);
    }

    private string FormatVirtualRunRowLabel(int index)
    {
        if (index < 0 || index >= _activeEntries.Count)
        {
            return string.Empty;
        }

        RunFileEntry entry = _activeEntries[index];
        if (_queryController.TryGetSummary(entry.FileName, out RunSummary? summary) && summary != null)
        {
            return RunFilterEngine.FormatRunLabelBbcode(summary);
        }

        return RunHistoryFileIndex.FormatTimestampLabel(entry);
    }

    private void OnVirtualVisibleRangeChanged(int firstVisible, int lastVisible)
    {
        if (_disposed || _activeEntries.Count == 0 || firstVisible > lastVisible)
        {
            return;
        }

        // Resize immediately for already-cached visible rows (e.g. chunk 0 on dropdown open)
        ResizeRunSelectorToVisibleItems();

        int start = Math.Max(0, firstVisible - VisibleMetadataMargin);
        int end = Math.Min(_activeEntries.Count - 1, lastVisible + VisibleMetadataMargin);
        var windowFiles = new List<string>(end - start + 1);
        for (int i = start; i <= end; i++)
        {
            windowFiles.Add(_activeEntries[i].FileName);
        }

        long openGen = _openGeneration;
        _ = _queryController.RequestVisibleSummariesAsync(windowFiles, () =>
        {
            Callable.From(() =>
            {
                if (_disposed || openGen != _openGeneration || !GodotObject.IsInstanceValid(_screen))
                {
                    return;
                }

                _runSelectorDropdown?.RefreshVisibleVirtualItems();
                ResizeRunSelectorToVisibleItems();
            }).CallDeferred();
        });
    }

    private void ResizeRunSelectorToVisibleItems()
    {
        if (_runSelectorDropdown == null || _runSelectorHolder == null)
        {
            return;
        }

        float requiredWidth = 0f;

        int currentIndex = IndexRef(_screen);
        if (currentIndex >= 0 && currentIndex < _activeEntries.Count)
        {
            string headerPlain = FormatPlainRunLabel(_activeEntries[currentIndex]);
            requiredWidth = Math.Max(requiredWidth, MeasureTextWidth(headerPlain, 20) + 56f);
        }

        IReadOnlyList<int> visibleIndices = _runSelectorDropdown.GetVisibleVirtualIndices();
        for (int i = 0; i < visibleIndices.Count; i++)
        {
            int idx = visibleIndices[i];
            if (idx >= 0 && idx < _activeEntries.Count)
            {
                string rowPlain = FormatPlainRunLabel(_activeEntries[idx]);
                requiredWidth = Math.Max(requiredWidth, MeasureTextWidth(rowPlain, 18) + 54f);
            }
        }

        if (requiredWidth <= 1f)
        {
            return;
        }

        // Avoid jittery shrinking while the user is actively scrolling an open dropdown
        float currentWidth = _runSelectorHolder.OffsetRight - _runSelectorHolder.OffsetLeft;
        if (_runSelectorDropdown.IsOpen)
        {
            requiredWidth = Math.Max(requiredWidth, currentWidth);
        }

        float targetWidth = Mathf.Clamp(Mathf.Ceil(requiredWidth), 300f, 740f);
        ApplyRunSelectorWidth(targetWidth);
    }

    private void ResizeRunSelectorToFitText(string plainText)
    {
        if (_runSelectorDropdown == null || _runSelectorHolder == null)
        {
            return;
        }

        float textWidth = MeasureTextWidth(plainText, 20);
        float targetWidth = Mathf.Clamp(Mathf.Ceil(textWidth + 56f), 300f, 740f);
        ApplyRunSelectorWidth(targetWidth);
    }

    private string FormatPlainRunLabel(RunFileEntry entry)
    {
        if (_queryController.TryGetSummary(entry.FileName, out RunSummary? summary) && summary != null)
        {
            return RunFilterEngine.FormatRunLabel(summary);
        }

        return RunHistoryFileIndex.FormatTimestampLabel(entry);
    }

    private void ApplyRunSelectorWidth(float width)
    {
        if (_runSelectorDropdown == null || _runSelectorHolder == null)
        {
            return;
        }

        _runSelectorHolder.OffsetLeft = -width * 0.5f;
        _runSelectorHolder.OffsetRight = width * 0.5f;
        PlaceChild(_runSelectorDropdown.Root, 0f, 0f, width, 42f);
        _runSelectorDropdown.SetWidth(width);
    }

    private float MeasureTextWidth(string text, int fontSize)
    {
        if (_boldFont != null)
        {
            return _boldFont.GetStringSize(text, HorizontalAlignment.Left, -1f, fontSize).X;
        }

        return text.Length * (fontSize * 0.56f);
    }

    public void SyncSelectedRunLabel(int index)
    {
        _seedCopyController?.OnRunChanged();

        if (_runSelectorDropdown == null)
        {
            return;
        }

        if (_activeEntries.Count == 0 || index < 0 || index >= _activeEntries.Count)
        {
            if (!_isEnumerating && !_isQueryScanning)
            {
                _runSelectorDropdown.SetSelectedText("No matching runs");
            }
            return;
        }

        RunFileEntry entry = _activeEntries[index];
        if (_queryController.TryGetSummary(entry.FileName, out RunSummary? summary) && summary != null)
        {
            ResizeRunSelectorToFitText(RunFilterEngine.FormatRunLabel(summary));
            _runSelectorDropdown.SetSelectedText(RunFilterEngine.FormatRunLabelBbcode(summary));
        }
        else
        {
            string tsLabel = RunHistoryFileIndex.FormatTimestampLabel(entry);
            ResizeRunSelectorToFitText(tsLabel);
            _runSelectorDropdown.SetSelectedText(tsLabel);
        }
    }

    private void OnChunkSizeSettingChanged(int newChunkSize)
    {
        if (_disposed)
        {
            return;
        }

        int currentIdx = GodotObject.IsInstanceValid(_screen) ? IndexRef(_screen) : -1;
        _chunkCache.UpdateChunkSize(newChunkSize, currentIdx);
    }

    public void OnSubmenuShown()
    {
        if (_disposed || !GodotObject.IsInstanceValid(_screen))
        {
            return;
        }

        if (!_hasSessionState)
        {
            OnSubmenuOpenedAsync();
        }
    }

    public void OnSubmenuHidden()
    {
        CloseAllDropdowns();
        _moreFiltersPanel?.Hide();
        _seedCopyController?.OnSubmenuHidden();
    }

    private void OnSubmenuClosed()
    {
        DiscardAllInMemoryState();
    }

    private void OnScreenTreeExited()
    {
        DiscardAllInMemoryState();
    }

    /// <summary>
    /// Cancels every background task and discards all cached summaries, deserialized run chunks,
    /// dropdown rows, More Filters UI trees, and vanilla NRunHistory run data/nodes.
    /// </summary>
    public void DiscardAllInMemoryState()
    {
        if (!_hasSessionState && _activeEntries.Count == 0)
        {
            return;
        }

        _hasSessionState = false;
        _openGeneration++;
        _selectionGeneration++;
        _queryGeneration++;
        _isEnumerating = false;
        _isQueryScanning = false;
        _pendingQueryAfterEnum = false;

        if (_openCts != null)
        {
            try
            {
                _openCts.Cancel();
            }
            catch
            {
                // Ignore
            }
            // Do not dispose while background tasks still hold openToken; plain CTS has no wait handle.
            _openCts = null;
        }

        _queryController.Clear();
        _chunkCache.Clear();
        _activeEntries.Clear();
        _entriesByFileName.Clear();
        // Replace with fresh dictionaries rather than mutating in place while background workers may still read them.
        _sessionCharNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _sessionMigrationsByFromVersion = new Dictionary<int, IMigration>();

        CloseAllDropdowns();
        _runSelectorDropdown?.ClearItems();
        _moreFiltersPanel?.DiscardTransientUi();
        _skeletonOverlay?.Hide();
        _seedCopyController?.OnSubmenuHidden();

        ClearVanillaScreenState();
    }

    private void ClearVanillaScreenState()
    {
        if (!GodotObject.IsInstanceValid(_screen))
        {
            return;
        }

        try
        {
            Tween? screenTween = ScreenTweenRef(_screen);
            screenTween?.Kill();
            ScreenTweenRef(_screen) = null;

            NScrollableContainer? contents = ScreenContentsRef(_screen);
            if (contents != null && GodotObject.IsInstanceValid(contents))
            {
                contents.Position = Vector2.Zero;
            }

            RunNamesRef(_screen).Clear();
            HistoryRef(_screen) = null!;

            _fastRenderer.ClearAll();
            ClearDisplayedRunUiChildren();
            RecenterContent();
        }
        catch (Exception ex)
        {
            Log.Warn($"[RunHistoryPlus] Error clearing vanilla NRunHistory state on close: {ex.Message}");
        }
    }

    private void ClearDisplayedRunUiChildren()
    {
        if (!GodotObject.IsInstanceValid(_screen))
        {
            return;
        }

        SelectedPlayerIconRef(_screen) = null;

        FreeChildrenOf(PlayerIconContainerRef(_screen));
        FreeChildrenOf(PotionHolderRef(_screen));
        FreeChildrenOf(BadgeContainerRef(_screen));

        NMapPointHistory? mapPointHistory = MapPointHistoryRef(_screen);
        if (mapPointHistory != null && GodotObject.IsInstanceValid(mapPointHistory))
        {
            FreeChildrenOf(MapActContainerRef(mapPointHistory));
            MapActHistoriesRef(mapPointHistory).Clear();
        }

        NRelicHistory? relicHistory = RelicHistoryRef(_screen);
        if (relicHistory != null && GodotObject.IsInstanceValid(relicHistory))
        {
            FreeChildrenOf(RelicContainerRef(relicHistory));
        }

        NDeckHistory? deckHistory = DeckHistoryRef(_screen);
        if (deckHistory != null && GodotObject.IsInstanceValid(deckHistory))
        {
            FreeChildrenOf(DeckCardContainerRef(deckHistory));
            DeckAllCardsRef(deckHistory).Clear();
        }
    }

    private static void FreeChildrenOf(Control? container)
    {
        if (container == null || !GodotObject.IsInstanceValid(container))
        {
            return;
        }

        foreach (Node child in container.GetChildren())
        {
            container.RemoveChildSafely(child);
            child.QueueFreeSafely();
        }
    }

    public void ReattachToLiveScreen()
    {
        if (!GodotObject.IsInstanceValid(_screen) || !_screen.IsVisibleInTree())
        {
            return;
        }

        OnSubmenuOpenedAsync();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        RunHistorySettingsStore.Instance.ChunkSizeChanged -= OnChunkSizeSettingChanged;

        if (GodotObject.IsInstanceValid(_screen))
        {
            _screen.SubmenuClosed -= OnSubmenuClosed;
            _screen.TreeExited -= OnScreenTreeExited;
        }

        DiscardAllInMemoryState();
        _queryController.Dispose();
        _chunkCache.Dispose();

        foreach (NativeDropdown dd in _dropdowns)
        {
            dd.Dispose();
        }
        _dropdowns.Clear();

        _seedCopyController?.Dispose();
        _skeletonOverlay?.Dispose();

        FreeControl(_leftFilters);
        FreeControl(_runSelectorHolder);
        FreeControl(_rightSort);
        FreeControl(_moreFiltersButton);
        FreeControl(_emptyStateOverlay);
        FreeControl(_moreFiltersPanel?.Root);

        if (_contentMargin != null && GodotObject.IsInstanceValid(_contentMargin))
        {
            if (_hadContentMarginTopOverride)
            {
                _contentMargin.AddThemeConstantOverride("margin_top", _originalContentMarginTop);
            }
            else
            {
                _contentMargin.RemoveThemeConstantOverride("margin_top");
            }
        }
    }

    private static void FreeControl(Control? control)
    {
        if (control != null && GodotObject.IsInstanceValid(control))
        {
            control.GetParent()?.RemoveChild(control);
            control.QueueFree();
        }
    }

    private void PopulateStaticDropdowns()
    {
        var outcomes = new List<(string, OutcomeFilter)>
        {
            (RunFilterEngine.GetOutcomeLabel(OutcomeFilter.All), OutcomeFilter.All),
            (RunFilterEngine.GetOutcomeLabel(OutcomeFilter.Wins), OutcomeFilter.Wins),
            (RunFilterEngine.GetOutcomeLabel(OutcomeFilter.Losses), OutcomeFilter.Losses)
        };
        _outcomeDropdown?.SetItems(outcomes, value =>
        {
            _state.Outcome = value;
            _outcomeDropdown.SetSelectedText(RunFilterEngine.GetOutcomeLabel(value));
            RequestFilterOrSortUpdate();
        });
        _outcomeDropdown?.SetSelectedText(RunFilterEngine.GetOutcomeLabel(_state.Outcome));

        var gameTypes = new List<(string, GameTypeFilter)>
        {
            (RunFilterEngine.GetGameTypeLabel(GameTypeFilter.Any), GameTypeFilter.Any),
            (RunFilterEngine.GetGameTypeLabel(GameTypeFilter.Standard), GameTypeFilter.Standard),
            (RunFilterEngine.GetGameTypeLabel(GameTypeFilter.Daily), GameTypeFilter.Daily),
            (RunFilterEngine.GetGameTypeLabel(GameTypeFilter.Blitz), GameTypeFilter.Blitz),
            (RunFilterEngine.GetGameTypeLabel(GameTypeFilter.Dread), GameTypeFilter.Dread),
            (RunFilterEngine.GetGameTypeLabel(GameTypeFilter.Custom), GameTypeFilter.Custom)
        };
        _gameTypeDropdown?.SetItems(gameTypes, value =>
        {
            _state.GameType = value;
            _gameTypeDropdown.SetSelectedText(RunFilterEngine.GetGameTypeLabel(value));
            RequestFilterOrSortUpdate();
        });
        _gameTypeDropdown?.SetSelectedText(RunFilterEngine.GetGameTypeLabel(_state.GameType));

        var sortFields = new List<(string, SortField)>
        {
            (RunFilterEngine.GetSortFieldLabel(SortField.Date), SortField.Date),
            (RunFilterEngine.GetSortFieldLabel(SortField.BadgeCount), SortField.BadgeCount),
            (RunFilterEngine.GetSortFieldLabel(SortField.RunTime), SortField.RunTime),
            (RunFilterEngine.GetSortFieldLabel(SortField.RelicCount), SortField.RelicCount),
            (RunFilterEngine.GetSortFieldLabel(SortField.CardCount), SortField.CardCount)
        };
        _sortFieldDropdown?.SetItems(sortFields, value =>
        {
            _state.SortBy = value;
            _sortFieldDropdown.SetSelectedText(RunFilterEngine.GetSortFieldLabel(value));
            RequestFilterOrSortUpdate();
        });
        _sortFieldDropdown?.SetSelectedText(RunFilterEngine.GetSortFieldLabel(_state.SortBy));

        var sortDirections = new List<(string, SortDirection)>
        {
            (RunFilterEngine.GetSortDirectionLabel(SortDirection.Descending), SortDirection.Descending),
            (RunFilterEngine.GetSortDirectionLabel(SortDirection.Ascending), SortDirection.Ascending)
        };
        _sortDirectionDropdown?.SetItems(sortDirections, value =>
        {
            _state.SortDirection = value;
            _sortDirectionDropdown.SetSelectedText(RunFilterEngine.GetSortDirectionLabel(value));
            RequestFilterOrSortUpdate();
        });
        _sortDirectionDropdown?.SetSelectedText(RunFilterEngine.GetSortDirectionLabel(_state.SortDirection));
    }

    private void PopulateCharacterDropdown(IReadOnlyList<RunSummary> loadedSummaries)
    {
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new List<(string Label, string? Value)>
        {
            ("All Characters", null)
        };

        try
        {
            foreach (CharacterModel character in ModelDb.AllCharacters)
            {
                if (!character.IsPlayable)
                {
                    continue;
                }

                string id = character.Id.Entry;
                if (seenIds.Add(id))
                {
                    options.Add((GetCharacterTitle(character), id));
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[RunHistoryPlus] Error reading ModelDb.AllCharacters: {ex.Message}");
        }

        for (int i = 0; i < loadedSummaries.Count; i++)
        {
            RunSummary run = loadedSummaries[i];
            if (!run.LoadSucceeded)
            {
                continue;
            }

            foreach (string charId in run.PlayerCharacterIds)
            {
                if (!string.IsNullOrEmpty(charId) && seenIds.Add(charId))
                {
                    options.Add((FormatFallbackCharacterName(charId), charId));
                }
            }
        }

        if (_knownCharacterIds.Count == seenIds.Count && seenIds.SetEquals(_knownCharacterIds))
        {
            return;
        }

        _knownCharacterIds.Clear();
        foreach (string id in seenIds)
        {
            _knownCharacterIds.Add(id);
        }

        if (!string.IsNullOrEmpty(_state.CharacterId) && !seenIds.Contains(_state.CharacterId))
        {
            _state.CharacterId = null;
        }

        string selectedLabel = options.FirstOrDefault(o =>
            string.Equals(o.Value, _state.CharacterId, StringComparison.OrdinalIgnoreCase)).Label ?? "All Characters";

        _characterDropdown?.SetItems(options, charId =>
        {
            _state.CharacterId = charId;
            string label = options.FirstOrDefault(o =>
                string.Equals(o.Value, charId, StringComparison.OrdinalIgnoreCase)).Label ?? "All Characters";
            _characterDropdown.SetSelectedText(label);
            RequestFilterOrSortUpdate();
        });
        _characterDropdown?.SetSelectedText(selectedLabel);
    }

    private void OnMoreFiltersChanged()
    {
        UpdateMoreFiltersButtonLabel();
        RequestFilterOrSortUpdate();
    }

    private void UpdateMoreFiltersButtonLabel()
    {
        if (_moreFiltersButton == null)
        {
            return;
        }

        int count = _state.ActiveMoreFilterCount;
        _moreFiltersButton.Text = count > 0 ? $"More Filters ({count})" : "More Filters";
        _moreFiltersButton.AddThemeColorOverride("font_color", count > 0 ? GoldColor : CreamColor);
    }

    private void UpdateMoreFiltersMatchSummary()
    {
        if (_moreFiltersPanel == null)
        {
            return;
        }

        if (_isEnumerating)
        {
            _moreFiltersPanel.UpdateMatchSummary("Loading runs...");
            return;
        }

        int total = _queryController.TotalFileCount;
        if (_isQueryScanning)
        {
            _moreFiltersPanel.UpdateMatchSummary(
                _state.SortBy == SortField.Date
                    ? $"{_activeEntries.Count} matches (scanning...)"
                    : "Sorting runs...");
            return;
        }

        _moreFiltersPanel.UpdateMatchSummary(
            _activeEntries.Count == total
                ? $"{total} runs"
                : $"Showing {_activeEntries.Count} / {total} runs");
    }

    private void UpdateMatchCountDisplay(int scanned = 0, int total = 0)
    {
        int totalFiles = total > 0 ? total : _queryController.TotalFileCount;
        if (_matchCountLabel != null)
        {
            if (_isQueryScanning)
            {
                _matchCountLabel.Text = _state.SortBy == SortField.Date
                    ? $"{_activeEntries.Count} matches ({scanned}/{totalFiles})"
                    : $"Scanning {scanned}/{totalFiles}...";
            }
            else
            {
                _matchCountLabel.Text = _activeEntries.Count == totalFiles
                    ? (_activeEntries.Count == 1 ? "1 run" : $"{_activeEntries.Count} runs")
                    : $"Showing {_activeEntries.Count} / {totalFiles}";
            }
        }

        UpdateMoreFiltersMatchSummary();
    }

    private void OnPlayerCountPreview(int minPlayers, int maxPlayers)
    {
        UpdatePlayerCountLabel(minPlayers, maxPlayers);
    }

    private void OnPlayerCountCommitted(int minPlayers, int maxPlayers)
    {
        _state.MinPlayerCount = minPlayers;
        _state.MaxPlayerCount = maxPlayers;
        UpdatePlayerCountUi();
        RequestFilterOrSortUpdate();
    }

    private void UpdatePlayerCountUi()
    {
        _playerCountSlider?.SetValues(_state.MinPlayerCount, _state.MaxPlayerCount);
        UpdatePlayerCountLabel(_state.MinPlayerCount, _state.MaxPlayerCount);
    }

    private void UpdatePlayerCountLabel(int minPlayers, int maxPlayers)
    {
        if (_playerCountValueLabel != null)
        {
            bool isFiltered = minPlayers > RunFilterState.MinPlayerCountBound || maxPlayers < RunFilterState.MaxPlayerCountCap;
            _playerCountValueLabel.Text = RunFilterEngine.FormatPlayerCountRange(minPlayers, maxPlayers);
            _playerCountValueLabel.AddThemeColorOverride("font_color", isFiltered ? GoldColor : MutedColor);
        }
    }

    private void ResetFiltersAndRefresh()
    {
        _state.ResetFilters();
        _outcomeDropdown?.SetSelectedText(RunFilterEngine.GetOutcomeLabel(_state.Outcome));
        _characterDropdown?.SetSelectedText("All Characters");
        _gameTypeDropdown?.SetSelectedText(RunFilterEngine.GetGameTypeLabel(_state.GameType));
        UpdatePlayerCountUi();
        UpdateMoreFiltersButtonLabel();
        _moreFiltersPanel?.RefreshState();
        RequestFilterOrSortUpdate();
    }

    private void UpdateArrowButtons(int index, int total)
    {
        NRunHistoryArrowButton? prev = PrevButtonRef(_screen);
        if (prev != null && GodotObject.IsInstanceValid(prev))
        {
            bool hasPrev = total > 0 && index < total - 1;
            prev.SetEnabled(hasPrev);
            prev.Visible = hasPrev;
        }

        NRunHistoryArrowButton? next = NextButtonRef(_screen);
        if (next != null && GodotObject.IsInstanceValid(next))
        {
            bool hasNext = total > 0 && index > 0;
            next.SetEnabled(hasNext);
            next.Visible = hasNext;
        }
    }

    private void SetScreenContentsVisible(bool visible)
    {
        NScrollableContainer? screenContents = ScreenContentsRef(_screen);
        if (screenContents != null && GodotObject.IsInstanceValid(screenContents))
        {
            screenContents.Visible = visible;
        }
    }

    private void SetOutOfDateVisualVisible(bool visible)
    {
        Control? outOfDate = OutOfDateVisualRef(_screen);
        if (outOfDate != null && GodotObject.IsInstanceValid(outOfDate))
        {
            outOfDate.Visible = visible;
        }
    }

    public void ShowEmptyState()
    {
        SetScreenContentsVisible(false);
        SetOutOfDateVisualVisible(false);
        UpdateArrowButtons(0, 0);

        if (_emptyStateOverlay != null && GodotObject.IsInstanceValid(_emptyStateOverlay))
        {
            _emptyStateOverlay.Visible = true;
        }
    }

    private void HideEmptyState()
    {
        if (_emptyStateOverlay != null && GodotObject.IsInstanceValid(_emptyStateOverlay))
        {
            _emptyStateOverlay.Visible = false;
        }
    }

    private Control BuildEmptyStateOverlay(Font? boldFont, Font? regularFont)
    {
        CenterContainer container = new CenterContainer
        {
            Name = "RunHistoryPlusEmptyState",
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        container.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        container.OffsetLeft = 250f;
        container.OffsetRight = -250f;

        VBoxContainer vbox = new VBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        vbox.AddThemeConstantOverride("separation", 18);
        container.AddChild(vbox);

        Label headline = new Label
        {
            Text = "No runs match the current filters.",
            HorizontalAlignment = HorizontalAlignment.Center
        };
        if (boldFont != null) headline.AddThemeFontOverride("font", boldFont);
        headline.AddThemeFontSizeOverride("font_size", 32);
        headline.AddThemeColorOverride("font_color", CreamColor);
        headline.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.5f));
        headline.AddThemeConstantOverride("shadow_offset_x", 3);
        headline.AddThemeConstantOverride("shadow_offset_y", 2);
        vbox.AddChild(headline);

        Label hint = new Label
        {
            Text = "Adjust your filters on the left or reset them below.",
            HorizontalAlignment = HorizontalAlignment.Center
        };
        if (regularFont != null) hint.AddThemeFontOverride("font", regularFont);
        hint.AddThemeFontSizeOverride("font_size", 20);
        hint.AddThemeColorOverride("font_color", MutedColor);
        vbox.AddChild(hint);

        HBoxContainer btnRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        btnRow.AddChild(MoreFiltersPanel.CreateStyledButton("Reset Filters", boldFont, ResetFiltersAndRefresh));
        vbox.AddChild(btnRow);

        return container;
    }

    private RunSummary LoadRunSummaryOnBackgroundThread(string fileName, CancellationToken ct)
    {
        string? historyDir = _sessionHistoryDir;
        ulong localPlayerId = _sessionLocalPlayerId;
        Dictionary<string, string> charNames = _sessionCharNames;
        if (string.IsNullOrEmpty(historyDir))
        {
            return FastRunSummaryParser.Unreadable(fileName);
        }

        string fullPath = Path.Combine(historyDir, fileName);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (!File.Exists(fullPath))
            {
                return FastRunSummaryParser.Unreadable(fileName);
            }

            byte[] bytes = File.ReadAllBytes(fullPath);
            ct.ThrowIfCancellationRequested();
            return FastRunSummaryParser.Parse(fileName, bytes, localPlayerId, charNames);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return FastRunSummaryParser.Unreadable(fileName);
        }
    }

    private async Task<RunHistoryLoadOutcome> LoadFullRunOnBackgroundThreadAsync(string fileName, CancellationToken ct)
    {
        string? historyDir = _sessionHistoryDir;
        ulong localPlayerId = _sessionLocalPlayerId;
        Dictionary<string, string> charNames = _sessionCharNames;
        int latestVersion = _sessionLatestSchemaVersion;
        int minSupportedVersion = _sessionMinSupportedSchemaVersion;
        Dictionary<int, IMigration> migrations = _sessionMigrationsByFromVersion;

        if (string.IsNullOrEmpty(historyDir) || latestVersion <= 0)
        {
            return new RunHistoryLoadOutcome
            {
                FileName = fileName,
                NeedsMainThreadFallback = true
            };
        }

        string fullPath = Path.Combine(historyDir, fileName);
        if (!File.Exists(fullPath))
        {
            return new RunHistoryLoadOutcome
            {
                FileName = fileName,
                NeedsMainThreadFallback = true
            };
        }

        try
        {
            byte[] bytes = await File.ReadAllBytesAsync(fullPath, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            if (!FastRunSummaryParser.TryReadSchemaVersion(bytes, out int schemaVersion))
            {
                return new RunHistoryLoadOutcome
                {
                    FileName = fileName,
                    NeedsMainThreadFallback = true
                };
            }

            RunHistory? history = null;
            if (schemaVersion == latestVersion)
            {
                history = JsonSerializer.Deserialize(bytes, JsonSerializationUtility.GetTypeInfo<RunHistory>());
            }
            else if (schemaVersion >= minSupportedVersion && schemaVersion < latestVersion && migrations.Count > 0)
            {
                JsonNode? parsedNode = JsonNode.Parse(bytes);
                if (parsedNode is JsonObject jsonObj)
                {
                    MigratingData data = new MigratingData(jsonObj);
                    int ver = schemaVersion;
                    bool migrationOk = true;
                    SuppressMigrationInfoLogPatch.BeginSuppression();
                    try
                    {
                        while (ver < latestVersion)
                        {
                            ct.ThrowIfCancellationRequested();
                            if (!migrations.TryGetValue(ver, out IMigration? migration))
                            {
                                migrationOk = false;
                                break;
                            }

                            data = migration.Migrate(data);
                            ver = migration.ToVersion;
                        }
                    }
                    finally
                    {
                        SuppressMigrationInfoLogPatch.EndSuppression();
                    }

                    if (migrationOk)
                    {
                        history = data.GetRawNode().Deserialize(JsonSerializationUtility.GetTypeInfo<RunHistory>());
                    }
                }
            }

            if (history == null)
            {
                return new RunHistoryLoadOutcome
                {
                    FileName = fileName,
                    NeedsMainThreadFallback = true
                };
            }

            RunSummary summary = BuildSummaryFromHistoryOffThread(
                fileName,
                history,
                localPlayerId,
                charNames);
            return new RunHistoryLoadOutcome
            {
                FileName = fileName,
                History = history,
                Summary = summary
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return new RunHistoryLoadOutcome
            {
                FileName = fileName,
                NeedsMainThreadFallback = true
            };
        }
    }

    private RunHistoryLoadOutcome LoadRunOutcomeViaSaveManagerOnMainThread(string fileName)
    {
        try
        {
            ReadSaveResult<RunHistory> result = SaveManager.Instance.LoadRunHistory(fileName);
            if (!result.Success || result.SaveData == null)
            {
                return new RunHistoryLoadOutcome
                {
                    FileName = fileName,
                    Failed = true,
                    ErrorMessage = $"{result.ErrorMessage} ({result.Status})"
                };
            }

            RunSummary summary = BuildSummaryFromLoadedHistory(fileName, result.SaveData);
            return new RunHistoryLoadOutcome
            {
                FileName = fileName,
                History = result.SaveData,
                Summary = summary
            };
        }
        catch (Exception ex)
        {
            return new RunHistoryLoadOutcome
            {
                FileName = fileName,
                Failed = true,
                ErrorMessage = ex.Message
            };
        }
    }

    internal static string? TryResolveHistoryDirPath()
    {
        try
        {
            string scopedUserPath = SaveManager.Instance.GetProfileScopedPath(
                Path.Combine(UserDataPathProvider.SavesDir, "history"));
            return ProjectSettings.GlobalizePath(scopedUserPath);
        }
        catch (Exception ex)
        {
            Log.Warn($"[RunHistoryPlus] Could not resolve history dir path: {ex.Message}");
            return null;
        }
    }

    private static string? TryResolveExistingHistoryDir()
    {
        string? path = TryResolveHistoryDirPath();
        return !string.IsNullOrEmpty(path) && Directory.Exists(path) ? path : null;
    }

    private static void SnapshotRunHistoryMigrations(
        out int latestVersion,
        out int minSupportedVersion,
        out Dictionary<int, IMigration> migrationsByFromVersion)
    {
        latestVersion = -1;
        minSupportedVersion = 8;
        migrationsByFromVersion = new Dictionary<int, IMigration>();

        try
        {
            if (RunHistorySaveManagerField?.GetValue(SaveManager.Instance) is RunHistorySaveManager rhManager &&
                MigrationManagerField?.GetValue(rhManager) is MigrationManager migrationManager)
            {
                latestVersion = migrationManager.GetLatestVersion<RunHistory>();

                if (MinimumSupportedVersionsField?.GetValue(migrationManager) is Dictionary<Type, int> minMap &&
                    minMap.TryGetValue(typeof(RunHistory), out int minVer))
                {
                    minSupportedVersion = minVer;
                }

                foreach (IMigration migration in migrationManager.GetMigrationsForType(typeof(RunHistory)))
                {
                    migrationsByFromVersion[migration.FromVersion] = migration;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[RunHistoryPlus] Could not snapshot RunHistory migrations: {ex.Message}");
        }
    }

    private static void PlaceChild(Control control, float x, float y, float width, float height)
    {
        control.AnchorLeft = 0f;
        control.AnchorTop = 0f;
        control.AnchorRight = 0f;
        control.AnchorBottom = 0f;
        control.OffsetLeft = x;
        control.OffsetTop = y;
        control.OffsetRight = x + width;
        control.OffsetBottom = y + height;
    }

    private static Label CreateSectionLabel(string text, Font? font, HorizontalAlignment alignment = HorizontalAlignment.Left)
    {
        Label label = new Label
        {
            Text = text,
            HorizontalAlignment = alignment
        };
        if (font != null) label.AddThemeFontOverride("font", font);
        label.AddThemeFontSizeOverride("font_size", 18);
        label.AddThemeColorOverride("font_color", GoldColor);
        label.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.5f));
        label.AddThemeConstantOverride("shadow_offset_x", 2);
        label.AddThemeConstantOverride("shadow_offset_y", 1);
        return label;
    }

    private static Dictionary<string, string> SnapshotCharacterDisplayNames()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (CharacterModel character in ModelDb.AllCharacters)
            {
                map[character.Id.Entry] = GetCharacterTitle(character);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[RunHistoryPlus] Error snapshotting character titles: {ex.Message}");
        }
        return map;
    }

    private static ulong TryGetLocalPlayerId()
    {
        try
        {
            return PlatformUtil.GetLocalPlayerId(PlatformUtil.PrimaryPlatform);
        }
        catch
        {
            return 0UL;
        }
    }

    private static RunSummary BuildSummaryFromHistoryOffThread(
        string fileName,
        RunHistory history,
        ulong localPlayerId,
        IReadOnlyDictionary<string, string> charDisplayNames)
    {
        int floorCount = history.MapPointHistory.Sum(act => act.Count);
        RunHistoryPlayer? primaryPlayer = (localPlayerId != 0
            ? history.Players.FirstOrDefault(p => p.Id == localPlayerId)
            : null) ?? history.Players.FirstOrDefault();

        string primaryCharId = primaryPlayer?.Character.Entry ?? string.Empty;
        string primaryCharName = !string.IsNullOrEmpty(primaryCharId) &&
            charDisplayNames.TryGetValue(primaryCharId, out string? mapped) &&
            !string.IsNullOrWhiteSpace(mapped)
                ? mapped
                : FormatFallbackCharacterName(primaryCharId);

        int badgeCount = primaryPlayer?.Badges.Count() ?? 0;
        int relicCount = primaryPlayer?.Relics.Count() ?? 0;
        int cardCount = primaryPlayer?.Deck.Count() ?? 0;
        IReadOnlyList<string> playerCharIds = string.IsNullOrEmpty(primaryCharId)
            ? Array.Empty<string>()
            : new[] { primaryCharId };

        var playerRelicIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (primaryPlayer != null)
        {
            foreach (var relic in primaryPlayer.Relics)
            {
                string? entry = relic.Id?.Entry;
                if (!string.IsNullOrEmpty(entry))
                {
                    playerRelicIds.Add(entry);
                }
            }
        }

        return new RunSummary(
            fileName,
            history.StartTime,
            history.RunTime,
            history.Ascension,
            floorCount,
            badgeCount,
            relicCount,
            cardCount,
            history.Win,
            history.WasAbandoned,
            ResolveGameType(history),
            primaryCharId,
            primaryCharName,
            playerCharIds,
            playerRelicIds,
            history.Players.Count,
            history.Seed,
            true);
    }

    private static RunSummary BuildSummaryFromLoadedHistory(string fileName, RunHistory history)
    {
        int floorCount = history.MapPointHistory.Sum(act => act.Count);
        ulong localPlayerId = PlatformUtil.GetLocalPlayerId(history.PlatformType);

        RunHistoryPlayer? primaryPlayer = history.Players.FirstOrDefault(p => p.Id == localPlayerId)
            ?? history.Players.FirstOrDefault();

        string primaryCharId = primaryPlayer?.Character.Entry ?? string.Empty;
        string primaryCharName = ResolveCharacterName(primaryPlayer?.Character);
        int badgeCount = primaryPlayer?.Badges.Count() ?? 0;
        int relicCount = primaryPlayer?.Relics.Count() ?? 0;
        int cardCount = primaryPlayer?.Deck.Count() ?? 0;
        IReadOnlyList<string> playerCharIds = string.IsNullOrEmpty(primaryCharId)
            ? Array.Empty<string>()
            : new[] { primaryCharId };

        var playerRelicIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (primaryPlayer != null)
        {
            foreach (var relic in primaryPlayer.Relics)
            {
                string? entry = relic.Id?.Entry;
                if (!string.IsNullOrEmpty(entry))
                {
                    playerRelicIds.Add(entry);
                }
            }
        }

        return new RunSummary(
            fileName,
            history.StartTime,
            history.RunTime,
            history.Ascension,
            floorCount,
            badgeCount,
            relicCount,
            cardCount,
            history.Win,
            history.WasAbandoned,
            ResolveGameType(history),
            primaryCharId,
            primaryCharName,
            playerCharIds,
            playerRelicIds,
            history.Players.Count,
            history.Seed,
            true);
    }

    private static RunGameType ResolveGameType(RunHistory history)
    {
        if (history.IsCustomGame)
        {
            return RunGameType.Custom;
        }

        return history.GameMode switch
        {
            GameMode.Standard => RunGameType.Standard,
            GameMode.Daily => RunGameType.Daily,
            GameMode.Blitz => RunGameType.Blitz,
            GameMode.Dread => RunGameType.Dread,
            _ => RunGameType.Unknown
        };
    }

    private static string ResolveCharacterName(ModelId? charId)
    {
        if (charId == null || charId == ModelId.none)
        {
            return "Unknown";
        }

        try
        {
            CharacterModel model = SaveUtil.CharacterOrDeprecated(charId);
            return GetCharacterTitle(model);
        }
        catch
        {
            return FormatFallbackCharacterName(charId.Entry);
        }
    }

    private static string GetCharacterTitle(CharacterModel character)
    {
        try
        {
            string title = character.Title.GetFormattedText();
            if (!string.IsNullOrWhiteSpace(title))
            {
                return title;
            }
        }
        catch
        {
            // Fall back to entry name
        }

        return FormatFallbackCharacterName(character.Id.Entry);
    }

    private static string FormatFallbackCharacterName(string entry)
    {
        if (string.IsNullOrWhiteSpace(entry))
        {
            return "Unknown";
        }

        return string.Join(" ", entry
            .Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()));
    }
}
