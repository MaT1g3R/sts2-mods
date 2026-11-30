using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;

namespace RunHistoryPlus.UI;

/// <summary>
/// Wraps STS2's native settings_dropdown.tscn + dropdown_item.tscn scenes so dropdowns
/// match the game's exact visual language (fonts, colors, arrow, scrollbar, dismisser).
/// Supports lazy item instantiation so large lists (like the Run Selector) cost zero
/// scene instantiations until the user actually opens the dropdown.
/// </summary>
internal sealed class NativeDropdown
{
    private const string DropdownScenePath = "res://scenes/screens/settings_dropdown.tscn";
    private const string DropdownItemScenePath = "res://scenes/ui/dropdown_item.tscn";
    private const string KreonBoldPath = "res://themes/kreon_bold_glyph_space_one.tres";

    private static readonly Color RestBgColor = new("2C434F");
    private static readonly Color HoverBgColor = new("3C5B6B");
    private static readonly Color PressBgColor = new("20323B");
    private static readonly Color HeaderGoldColor = new("EFC851");
    private static readonly Color ItemCreamColor = new("FFF6E2");

    private static readonly AccessTools.FieldRef<NDropdownContainer, float> MaxHeightRef =
        AccessTools.FieldRefAccess<NDropdownContainer, float>("_maxHeight");

    private static readonly AccessTools.FieldRef<NDropdownContainer, float> ContentHeightRef =
        AccessTools.FieldRefAccess<NDropdownContainer, float>("_contentHeight");

    private static readonly AccessTools.FieldRef<NDropdownContainer, float> ContainerScrollLimitBottomRef =
        AccessTools.FieldRefAccess<NDropdownContainer, float>("_scrollLimitBottom");

    private static readonly AccessTools.FieldRef<NDropdownContainer, Vector2> TargetDragPosRef =
        AccessTools.FieldRefAccess<NDropdownContainer, Vector2>("_targetDragPos");

    private static readonly AccessTools.FieldRef<NDropdownScrollbar, float> ScrollbarLimitTopRef =
        AccessTools.FieldRefAccess<NDropdownScrollbar, float>("_scrollLimitTop");

    private static readonly AccessTools.FieldRef<NDropdownScrollbar, float> ScrollbarLimitBottomRef =
        AccessTools.FieldRefAccess<NDropdownScrollbar, float>("_scrollLimitBottom");

    private float _width;
    private readonly float _height;
    private readonly float _itemHeight;
    private readonly float _maxListHeight;
    private readonly int _fontSize;
    private readonly int _itemFontSize;
    private readonly bool _useRichText;
    private readonly Font? _boldFont;

    private readonly Control _root;
    private readonly Control _highlight;
    private readonly MegaLabel _currentLabel;
    private RichTextLabel? _currentRichLabel;
    private readonly NDropdownContainer _dropdownContainer;
    private readonly VBoxContainer _itemsContainer;
    private readonly NButton _dismisser;

    private sealed class VirtualSlot
    {
        public required NDropdownItem Item;
        public RichTextLabel? RichLabel;
        public MegaLabel? PlainLabel;
        public int BoundIndex = -1;
    }

    private bool _isOpen;
    private bool _isHovered;
    private int _itemCount;
    private Func<IReadOnlyList<(string Label, Action OnSelected)>>? _lazyItemsProvider;
    private bool _lazyItemsDirty;

    private bool _isVirtualMode;
    private int _virtualCount;
    private Func<int, string>? _virtualLabelProvider;
    private Action<int>? _onVirtualItemSelected;
    private Action<int, int>? _onVisibleRangeChanged;
    private readonly List<VirtualSlot> _virtualSlots = new();
    private Control? _topSpacer;
    private Control? _bottomSpacer;
    private int _poolStart = -1;
    private int _lastVisibleFirst = -1;
    private int _lastVisibleLast = -1;
    private bool _processFrameConnected;
    private SceneTree? _connectedTree;

    public Control Root => _root;
    public bool IsOpen => _isOpen;
    public float Width => _width;

    public event Action<NativeDropdown>? Opened;

    private NativeDropdown(
        Control root,
        float width,
        float height,
        float itemHeight,
        float maxListHeight,
        int fontSize,
        int itemFontSize,
        bool useRichText)
    {
        _root = root;
        _width = width;
        _height = height;
        _itemHeight = itemHeight;
        _maxListHeight = maxListHeight;
        _fontSize = fontSize;
        _itemFontSize = itemFontSize;
        _useRichText = useRichText;
        _boldFont = useRichText ? GD.Load<Font>(KreonBoldPath) : null;

        _highlight = root.GetNode<Control>("%Highlight");
        _currentLabel = root.GetNode<MegaLabel>("%Label");
        _dropdownContainer = root.GetNode<NDropdownContainer>("%DropdownContainer");
        _itemsContainer = _dropdownContainer.GetNode<VBoxContainer>("VBoxContainer");
        _dismisser = root.GetNode<NButton>("%Dismisser");

        ConfigureGeometry();
        WireEvents();
    }

    public static NativeDropdown? Create(
        string name,
        float width,
        float height = 42f,
        float itemHeight = 38f,
        float maxListHeight = 360f,
        int fontSize = 20,
        int itemFontSize = 18,
        bool useRichText = false)
    {
        PackedScene? scene = LoadScene(DropdownScenePath);
        if (scene == null)
        {
            Log.Error($"[RunHistoryPlus] Could not load native dropdown scene at {DropdownScenePath}");
            return null;
        }

        Control root = scene.Instantiate<Control>(PackedScene.GenEditState.Disabled);
        root.Name = name;
        return new NativeDropdown(root, width, height, itemHeight, maxListHeight, fontSize, itemFontSize, useRichText);
    }

    private void ConfigureGeometry()
    {
        _root.CustomMinimumSize = new Vector2(_width, _height);
        _root.Size = new Vector2(_width, _height);
        _root.MouseFilter = Control.MouseFilterEnum.Stop;

        Control? currentOption = _root.GetNodeOrNull<Control>("Container/CurrentOption");
        if (currentOption != null)
        {
            currentOption.CustomMinimumSize = new Vector2(_width, _height);
        }

        _highlight.Modulate = RestBgColor;

        // Leave room on the right for the dropdown arrow icon
        _currentLabel.OffsetLeft = 10f;
        _currentLabel.OffsetRight = -32f;
        _currentLabel.AutoSizeEnabled = false;
        _currentLabel.AddThemeFontSizeOverride("font_size", _fontSize);
        _currentLabel.HorizontalAlignment = HorizontalAlignment.Left;
        _currentLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _currentLabel.ClipText = true;

        if (_useRichText && currentOption != null)
        {
            _currentLabel.Visible = false;
            _currentRichLabel = CreateRichLabel(_fontSize, HeaderGoldColor, 10f, -32f);
            currentOption.AddChild(_currentRichLabel);
        }

        Control? arrow = _root.GetNodeOrNull<Control>("%Arrow");
        if (arrow != null)
        {
            arrow.OffsetLeft = -30f;
            arrow.OffsetRight = -10f;
            arrow.OffsetTop = -10f;
            arrow.OffsetBottom = 10f;
            arrow.PivotOffset = new Vector2(10f, 10f);
        }

        _dropdownContainer.OffsetLeft = -_width * 0.5f;
        _dropdownContainer.OffsetRight = _width * 0.5f;
        _dropdownContainer.OffsetTop = _height;
        _dropdownContainer.OffsetBottom = _height + _maxListHeight;
        _dropdownContainer.Size = new Vector2(_width, _maxListHeight);
        _dropdownContainer.Visible = false;

        ConfigureScrollbarGeometry();

        _dismisser.Visible = false;
    }

    private void ConfigureScrollbarGeometry()
    {
        NDropdownScrollbar? scrollbar = _dropdownContainer.GetNodeOrNull<NDropdownScrollbar>("Scrollbar");
        if (scrollbar == null)
        {
            return;
        }

        // Fixed narrow 20px strip on the right edge instead of 12.5% of total width
        scrollbar.AnchorLeft = 1f;
        scrollbar.AnchorRight = 1f;
        scrollbar.AnchorTop = 0f;
        scrollbar.AnchorBottom = 1f;
        scrollbar.OffsetLeft = -20f;
        scrollbar.OffsetRight = -2f;
        scrollbar.OffsetTop = 0f;
        scrollbar.OffsetBottom = 0f;

        Control? track = scrollbar.GetNodeOrNull<Control>("Track");
        if (track != null)
        {
            track.Visible = false;
        }

        // Add a clean, thin full-height track background that scales to any dropdown height
        ColorRect thinTrack = new ColorRect
        {
            Name = "ThinTrack",
            Color = new Color(0f, 0f, 0f, 0.35f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        thinTrack.AnchorLeft = 0.5f;
        thinTrack.AnchorRight = 0.5f;
        thinTrack.AnchorTop = 0f;
        thinTrack.AnchorBottom = 1f;
        thinTrack.OffsetLeft = -3f;
        thinTrack.OffsetRight = 3f;
        thinTrack.OffsetTop = 6f;
        thinTrack.OffsetBottom = -6f;
        scrollbar.AddChild(thinTrack);
        scrollbar.MoveChild(thinTrack, 0);

        Control? train = scrollbar.GetNodeOrNull<Control>("Train");
        if (train != null)
        {
            train.AnchorLeft = 0.5f;
            train.AnchorRight = 0.5f;
            train.AnchorTop = 0f;
            train.AnchorBottom = 0f;
            train.OffsetLeft = -5f;
            train.OffsetRight = 5f;
            train.OffsetTop = 6f;
            train.OffsetBottom = 46f;
            train.Size = new Vector2(10f, 40f);
            train.PivotOffset = new Vector2(5f, 20f);
        }
    }

    private void WireEvents()
    {
        _root.MouseEntered += OnMouseEntered;
        _root.MouseExited += OnMouseExited;
        _root.GuiInput += OnGuiInput;

        _dismisser.Connect(
            NClickableControl.SignalName.Released,
            Callable.From<NButton>(_ => Close()));

        _root.VisibilityChanged += () =>
        {
            if (!_root.IsVisibleInTree() && _isOpen)
            {
                Close();
            }
        };
    }

    public void SetSelectedText(string text)
    {
        if (_currentRichLabel != null)
        {
            _currentRichLabel.Text = text;
        }
        else
        {
            _currentLabel.Text = text;
        }
    }

    public void SetWidth(float width)
    {
        if (Math.Abs(_width - width) < 1f)
        {
            return;
        }

        _width = width;
        _root.CustomMinimumSize = new Vector2(_width, _height);
        _root.Size = new Vector2(_width, _height);

        Control? currentOption = _root.GetNodeOrNull<Control>("Container/CurrentOption");
        if (currentOption != null)
        {
            currentOption.CustomMinimumSize = new Vector2(_width, _height);
        }

        foreach (NDropdownItem item in _itemsContainer.GetChildren().OfType<NDropdownItem>())
        {
            item.CustomMinimumSize = new Vector2(_width, _itemHeight);
            item.Size = new Vector2(_width, _itemHeight);
            item.OffsetRight = _width;
        }

        if (_topSpacer != null && GodotObject.IsInstanceValid(_topSpacer))
        {
            _topSpacer.CustomMinimumSize = new Vector2(_width, _topSpacer.CustomMinimumSize.Y);
            _topSpacer.Size = new Vector2(_width, _topSpacer.Size.Y);
        }

        if (_bottomSpacer != null && GodotObject.IsInstanceValid(_bottomSpacer))
        {
            _bottomSpacer.CustomMinimumSize = new Vector2(_width, _bottomSpacer.CustomMinimumSize.Y);
            _bottomSpacer.Size = new Vector2(_width, _bottomSpacer.Size.Y);
        }

        RefreshContainerBounds();
    }

    private RichTextLabel CreateRichLabel(int fontSize, Color defaultColor, float offsetLeft, float offsetRight)
    {
        RichTextLabel rtl = new RichTextLabel
        {
            BbcodeEnabled = true,
            ScrollActive = false,
            ClipContents = true,
            AutowrapMode = TextServer.AutowrapMode.Off,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        rtl.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        rtl.OffsetLeft = offsetLeft;
        rtl.OffsetRight = offsetRight;
        if (_boldFont != null)
        {
            rtl.AddThemeFontOverride("normal_font", _boldFont);
            rtl.AddThemeFontOverride("bold_font", _boldFont);
        }
        rtl.AddThemeFontSizeOverride("normal_font_size", fontSize);
        rtl.AddThemeFontSizeOverride("bold_font_size", fontSize);
        rtl.AddThemeColorOverride("default_color", defaultColor);
        rtl.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.25f));
        rtl.AddThemeConstantOverride("shadow_offset_x", 3);
        rtl.AddThemeConstantOverride("shadow_offset_y", 2);
        return rtl;
    }

    public void SetItems<T>(IReadOnlyList<(string Label, T Value)> options, Action<T> onSelected)
    {
        _isVirtualMode = false;
        _virtualLabelProvider = null;
        _onVirtualItemSelected = null;
        _onVisibleRangeChanged = null;
        _virtualCount = 0;
        _lazyItemsProvider = null;
        _lazyItemsDirty = false;
        var built = new List<(string Label, Action OnSelected)>(options.Count);
        for (int i = 0; i < options.Count; i++)
        {
            T captured = options[i].Value;
            built.Add((options[i].Label, () => onSelected(captured)));
        }
        BuildItemNodes(built);
    }

    public void EnableVirtualMode(
        Func<int, string> labelProvider,
        Action<int> onItemSelected,
        Action<int, int>? onVisibleRangeChanged = null)
    {
        ClearItems();
        _lazyItemsProvider = null;
        _lazyItemsDirty = false;
        _isVirtualMode = true;
        _virtualLabelProvider = labelProvider;
        _onVirtualItemSelected = onItemSelected;
        _onVisibleRangeChanged = onVisibleRangeChanged;
        _virtualCount = 0;
        _itemCount = 0;
        _itemsContainer.AddThemeConstantOverride("separation", 0);
        RefreshContainerBounds();
    }

    public void SetVirtualCount(int count, bool resetScroll = false)
    {
        if (!_isVirtualMode)
        {
            return;
        }

        _virtualCount = Math.Max(0, count);
        _itemCount = _virtualCount;

        if (!_isOpen || !GodotObject.IsInstanceValid(_itemsContainer))
        {
            return;
        }

        EnsureVirtualPool();

        if (resetScroll)
        {
            _itemsContainer.Position = Vector2.Zero;
            TargetDragPosRef(_dropdownContainer) = Vector2.Zero;
        }

        int maxPoolStart = Math.Max(0, _virtualCount - _virtualSlots.Count);
        int targetPoolStart = resetScroll ? 0 : Math.Clamp(_poolStart < 0 ? 0 : _poolStart, 0, maxPoolStart);
        BindVirtualWindow(targetPoolStart, forceRebind: true);
        RefreshContainerBounds();
        NotifyVisibleRangeIfChanged(force: true);
    }

    public void RefreshVisibleVirtualItems()
    {
        if (!_isVirtualMode || !_isOpen || _virtualLabelProvider == null)
        {
            return;
        }

        for (int i = 0; i < _virtualSlots.Count; i++)
        {
            VirtualSlot slot = _virtualSlots[i];
            if (slot.Item.Visible && slot.BoundIndex >= 0 && slot.BoundIndex < _virtualCount)
            {
                SetSlotLabel(slot, _virtualLabelProvider(slot.BoundIndex));
            }
        }
    }

    public IReadOnlyList<int> GetVisibleVirtualIndices()
    {
        if (!_isVirtualMode || !_isOpen || _virtualCount == 0)
        {
            return Array.Empty<int>();
        }

        var indices = new List<int>(_virtualSlots.Count);
        for (int i = 0; i < _virtualSlots.Count; i++)
        {
            VirtualSlot slot = _virtualSlots[i];
            if (slot.Item.Visible && slot.BoundIndex >= 0 && slot.BoundIndex < _virtualCount)
            {
                indices.Add(slot.BoundIndex);
            }
        }
        return indices;
    }

    /// <summary>
    /// Registers a provider that builds dropdown item nodes lazily when the dropdown is opened.
    /// Avoids instantiating hundreds of Godot scenes on screen open.
    /// </summary>
    public void SetLazyItems(Func<IReadOnlyList<(string Label, Action OnSelected)>> provider)
    {
        _lazyItemsProvider = provider;
        _lazyItemsDirty = true;
        if (_isOpen)
        {
            MaterializeLazyItems();
        }
    }

    public void InvalidateLazyItems()
    {
        _lazyItemsDirty = true;
        if (_isOpen)
        {
            MaterializeLazyItems();
        }
    }

    private void MaterializeLazyItems()
    {
        if (!_lazyItemsDirty || _lazyItemsProvider == null)
        {
            return;
        }

        _lazyItemsDirty = false;
        BuildItemNodes(_lazyItemsProvider());
    }

    private void BuildItemNodes(IReadOnlyList<(string Label, Action OnSelected)> options)
    {
        ClearItems();
        _itemCount = options.Count;

        if (options.Count == 0)
        {
            RefreshContainerBounds();
            return;
        }

        PackedScene? itemScene = LoadScene(DropdownItemScenePath);
        if (itemScene == null)
        {
            Log.Error($"[RunHistoryPlus] Could not load native dropdown item scene at {DropdownItemScenePath}");
            return;
        }

        for (int i = 0; i < options.Count; i++)
        {
            var (label, onSelected) = options[i];
            NDropdownItem item = itemScene.Instantiate<NDropdownItem>(PackedScene.GenEditState.Disabled);
            item.CustomMinimumSize = new Vector2(_width, _itemHeight);
            item.Size = new Vector2(_width, _itemHeight);
            item.OffsetLeft = 0f;
            item.OffsetTop = 0f;
            item.OffsetRight = _width;
            item.OffsetBottom = _itemHeight;
            item.MouseFilter = Control.MouseFilterEnum.Pass;
            _itemsContainer.AddChildSafely(item);

            MegaLabel? itemLabel = item.GetNodeOrNull<MegaLabel>("Label");
            ConfigureItemLabel(item, itemLabel, label);

            Action captured = onSelected;
            item.Connect(
                NDropdownItem.SignalName.Selected,
                Callable.From<NDropdownItem>(_ =>
                {
                    Close();
                    captured();
                }));
        }

        RefreshContainerBounds();
    }

    private (RichTextLabel? RichLabel, MegaLabel? PlainLabel) ConfigureItemLabel(
        NDropdownItem item,
        MegaLabel? itemLabel,
        string initialText)
    {
        if (_useRichText)
        {
            if (itemLabel != null)
            {
                itemLabel.Visible = false;
            }
            RichTextLabel richItemLabel = CreateRichLabel(_itemFontSize, ItemCreamColor, 10f, -26f);
            richItemLabel.Text = initialText;
            item.AddChild(richItemLabel);
            return (richItemLabel, null);
        }

        if (itemLabel != null)
        {
            itemLabel.OffsetLeft = 10f;
            itemLabel.OffsetRight = -22f;
            itemLabel.HorizontalAlignment = HorizontalAlignment.Left;
            itemLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            itemLabel.ClipText = true;
            itemLabel.AutoSizeEnabled = false;
            itemLabel.AddThemeFontSizeOverride("font_size", _itemFontSize);
            itemLabel.Text = initialText;
            return (null, itemLabel);
        }

        item.Text = initialText;
        return (null, null);
    }

    private static void SetSlotLabel(VirtualSlot slot, string text)
    {
        if (slot.RichLabel != null)
        {
            slot.RichLabel.Text = text;
        }
        else if (slot.PlainLabel != null)
        {
            slot.PlainLabel.Text = text;
        }
        else
        {
            slot.Item.Text = text;
        }
    }

    private void EnsureVirtualPool()
    {
        if (_virtualSlots.Count > 0)
        {
            return;
        }

        PackedScene? itemScene = LoadScene(DropdownItemScenePath);
        if (itemScene == null)
        {
            Log.Error($"[RunHistoryPlus] Could not load native dropdown item scene at {DropdownItemScenePath}");
            return;
        }

        _itemsContainer.AddThemeConstantOverride("separation", 0);

        _topSpacer = new Control
        {
            Name = "VirtualTopSpacer",
            CustomMinimumSize = new Vector2(_width, 0f),
            Size = new Vector2(_width, 0f),
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _itemsContainer.AddChildSafely(_topSpacer);

        int poolSize = Math.Max(8, (int)Math.Ceiling(_maxListHeight / _itemHeight) + 4);
        for (int i = 0; i < poolSize; i++)
        {
            NDropdownItem item = itemScene.Instantiate<NDropdownItem>(PackedScene.GenEditState.Disabled);
            item.CustomMinimumSize = new Vector2(_width, _itemHeight);
            item.Size = new Vector2(_width, _itemHeight);
            item.OffsetLeft = 0f;
            item.OffsetTop = 0f;
            item.OffsetRight = _width;
            item.OffsetBottom = _itemHeight;
            item.MouseFilter = Control.MouseFilterEnum.Pass;
            item.Visible = false;
            _itemsContainer.AddChildSafely(item);

            MegaLabel? itemLabel = item.GetNodeOrNull<MegaLabel>("Label");
            (RichTextLabel? richLabel, MegaLabel? plainLabel) = ConfigureItemLabel(item, itemLabel, string.Empty);

            var slot = new VirtualSlot
            {
                Item = item,
                RichLabel = richLabel,
                PlainLabel = plainLabel,
                BoundIndex = -1
            };
            _virtualSlots.Add(slot);

            item.Connect(
                NDropdownItem.SignalName.Selected,
                Callable.From<NDropdownItem>(_ =>
                {
                    int selectedIndex = slot.BoundIndex;
                    Close();
                    if (selectedIndex >= 0)
                    {
                        _onVirtualItemSelected?.Invoke(selectedIndex);
                    }
                }));
        }

        _bottomSpacer = new Control
        {
            Name = "VirtualBottomSpacer",
            CustomMinimumSize = new Vector2(_width, 0f),
            Size = new Vector2(_width, 0f),
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _itemsContainer.AddChildSafely(_bottomSpacer);
    }

    private void BindVirtualWindow(int poolStart, bool forceRebind = false)
    {
        if (!forceRebind && poolStart == _poolStart)
        {
            return;
        }

        _poolStart = poolStart;
        int activeSlots = Math.Min(_virtualSlots.Count, Math.Max(0, _virtualCount - poolStart));
        float topHeight = poolStart * _itemHeight;
        float bottomHeight = Math.Max(0f, (_virtualCount - poolStart - activeSlots) * _itemHeight);

        if (_topSpacer != null && GodotObject.IsInstanceValid(_topSpacer))
        {
            _topSpacer.Visible = topHeight > 0.5f;
            _topSpacer.CustomMinimumSize = new Vector2(_width, topHeight);
            _topSpacer.Size = new Vector2(_width, topHeight);
        }

        if (_bottomSpacer != null && GodotObject.IsInstanceValid(_bottomSpacer))
        {
            _bottomSpacer.Visible = bottomHeight > 0.5f;
            _bottomSpacer.CustomMinimumSize = new Vector2(_width, bottomHeight);
            _bottomSpacer.Size = new Vector2(_width, bottomHeight);
        }

        for (int i = 0; i < _virtualSlots.Count; i++)
        {
            VirtualSlot slot = _virtualSlots[i];
            if (i < activeSlots)
            {
                int index = poolStart + i;
                bool indexChanged = slot.BoundIndex != index;
                slot.BoundIndex = index;
                slot.Item.Visible = true;
                if (indexChanged)
                {
                    slot.Item.UnhoverSelection();
                }

                if (_virtualLabelProvider != null)
                {
                    SetSlotLabel(slot, _virtualLabelProvider(index));
                }
            }
            else
            {
                slot.BoundIndex = -1;
                slot.Item.Visible = false;
            }
        }
    }

    private void OnVirtualProcessFrame()
    {
        if (!_isOpen || !_isVirtualMode || !GodotObject.IsInstanceValid(_itemsContainer))
        {
            DisconnectProcessFrame();
            return;
        }

        if (_virtualCount == 0 || _virtualSlots.Count == 0)
        {
            return;
        }

        float scrollY = Math.Max(0f, -_itemsContainer.Position.Y);
        int firstVisible = Math.Clamp((int)Math.Floor(scrollY / _itemHeight), 0, Math.Max(0, _virtualCount - 1));
        int maxPoolStart = Math.Max(0, _virtualCount - _virtualSlots.Count);
        int targetPoolStart = Math.Clamp(firstVisible - 2, 0, maxPoolStart);

        if (targetPoolStart != _poolStart)
        {
            BindVirtualWindow(targetPoolStart);
        }

        NotifyVisibleRangeIfChanged(force: false);
    }

    private void NotifyVisibleRangeIfChanged(bool force)
    {
        if (_onVisibleRangeChanged == null || _virtualCount == 0)
        {
            return;
        }

        float scrollY = GodotObject.IsInstanceValid(_itemsContainer) ? Math.Max(0f, -_itemsContainer.Position.Y) : 0f;
        int firstVisible = Math.Clamp((int)Math.Floor(scrollY / _itemHeight), 0, _virtualCount - 1);
        int visibleRows = Math.Max(1, (int)Math.Ceiling(_maxListHeight / _itemHeight));
        int lastVisible = Math.Min(_virtualCount - 1, firstVisible + visibleRows - 1);

        if (force || firstVisible != _lastVisibleFirst || lastVisible != _lastVisibleLast)
        {
            _lastVisibleFirst = firstVisible;
            _lastVisibleLast = lastVisible;
            _onVisibleRangeChanged(firstVisible, lastVisible);
        }
    }

    private void ConnectProcessFrame()
    {
        if (_processFrameConnected || !GodotObject.IsInstanceValid(_root))
        {
            return;
        }

        SceneTree? tree = _root.GetTree();
        if (tree == null)
        {
            return;
        }

        tree.ProcessFrame += OnVirtualProcessFrame;
        _connectedTree = tree;
        _processFrameConnected = true;
    }

    private void DisconnectProcessFrame()
    {
        if (!_processFrameConnected)
        {
            return;
        }

        if (_connectedTree != null && GodotObject.IsInstanceValid(_connectedTree))
        {
            _connectedTree.ProcessFrame -= OnVirtualProcessFrame;
        }
        _connectedTree = null;
        _processFrameConnected = false;
    }

    public void ClearItems()
    {
        DisconnectProcessFrame();
        _itemCount = 0;
        _poolStart = -1;
        _lastVisibleFirst = -1;
        _lastVisibleLast = -1;
        _virtualSlots.Clear();
        _topSpacer = null;
        _bottomSpacer = null;

        if (GodotObject.IsInstanceValid(_itemsContainer))
        {
            foreach (Node child in _itemsContainer.GetChildren())
            {
                _itemsContainer.RemoveChildSafely(child);
                child.QueueFreeSafely();
            }
        }
    }

    public void Open()
    {
        if (_isOpen)
        {
            return;
        }

        Opened?.Invoke(this);

        if (_isVirtualMode)
        {
            EnsureVirtualPool();
        }
        else
        {
            MaterializeLazyItems();
        }

        // Bring this dropdown to the end of its parent so Godot GUI hit-testing prioritizes it
        // above sibling dropdowns (ZIndex alone only affects rendering, not mouse input order).
        Node? parent = _root.GetParent();
        if (parent != null)
        {
            parent.MoveChild(_root, parent.GetChildCount() - 1);
        }

        _isOpen = true;
        _root.ZIndex = 120;
        _itemsContainer.Position = Vector2.Zero;
        TargetDragPosRef(_dropdownContainer) = Vector2.Zero;

        if (_isVirtualMode)
        {
            _itemCount = _virtualCount;
            BindVirtualWindow(0, forceRebind: true);
        }

        _dismisser.Visible = true;
        _dropdownContainer.Visible = true;
        RefreshContainerBounds();

        NDropdownScrollbar? scrollbar = _dropdownContainer.GetNodeOrNull<NDropdownScrollbar>("Scrollbar");
        if (scrollbar != null && scrollbar.Visible)
        {
            scrollbar.SetTrainPositionFromPercentage(0f);
        }

        foreach (NDropdownItem item in _itemsContainer.GetChildren().OfType<NDropdownItem>())
        {
            item.UnhoverSelection();
        }

        if (_isVirtualMode)
        {
            ConnectProcessFrame();
            NotifyVisibleRangeIfChanged(force: true);
        }
    }

    public void Close()
    {
        if (!_isOpen)
        {
            return;
        }

        DisconnectProcessFrame();
        _isOpen = false;
        _lastVisibleFirst = -1;
        _lastVisibleLast = -1;
        _dismisser.Visible = false;
        _dropdownContainer.Visible = false;
        _root.ZIndex = 0;
        _highlight.Modulate = _isHovered ? HoverBgColor : RestBgColor;
    }

    public void Dispose()
    {
        Close();
        ClearItems();
    }

    private void RefreshContainerBounds()
    {
        if (!GodotObject.IsInstanceValid(_dropdownContainer))
        {
            return;
        }

        float contentHeight = _itemCount * _itemHeight;
        float actualHeight = Math.Min(contentHeight, _maxListHeight);
        bool needsScroll = contentHeight > _maxListHeight + 0.5f;
        float scrollLimitBottom = needsScroll ? actualHeight - contentHeight : 0f;

        MaxHeightRef(_dropdownContainer) = _maxListHeight;
        _dropdownContainer.OffsetLeft = -_width * 0.5f;
        _dropdownContainer.OffsetRight = _width * 0.5f;
        _dropdownContainer.OffsetTop = _height;
        _dropdownContainer.OffsetBottom = _height + actualHeight;
        _dropdownContainer.Size = new Vector2(_width, actualHeight);
        _dropdownContainer.RefreshLayout();

        // Enforce exact finite scroll bounds after RefreshLayout (overrides pre-layout 44px
        // item heights and NDropdownScrollbar's hardcoded 600px track height).
        _dropdownContainer.OffsetBottom = _height + actualHeight;
        _dropdownContainer.Size = new Vector2(_width, actualHeight);
        ContentHeightRef(_dropdownContainer) = contentHeight;
        ContainerScrollLimitBottomRef(_dropdownContainer) = scrollLimitBottom;

        Vector2 targetPos = TargetDragPosRef(_dropdownContainer);
        TargetDragPosRef(_dropdownContainer) = new Vector2(0f, Mathf.Clamp(targetPos.Y, scrollLimitBottom, 0f));

        NDropdownScrollbar? scrollbar = _dropdownContainer.GetNodeOrNull<NDropdownScrollbar>("Scrollbar");
        if (scrollbar != null)
        {
            scrollbar.Visible = needsScroll;
            scrollbar.MouseFilter = needsScroll
                ? Control.MouseFilterEnum.Stop
                : Control.MouseFilterEnum.Ignore;

            if (needsScroll)
            {
                const float pad = 6f;
                float trackHeight = Math.Max(24f, actualHeight - pad * 2f);
                float thumbHeight = Mathf.Clamp(trackHeight * (actualHeight / contentHeight), 28f, trackHeight * 0.5f);

                Control? train = scrollbar.GetNodeOrNull<Control>("Train");
                if (train != null)
                {
                    train.OffsetLeft = -5f;
                    train.OffsetRight = 5f;
                    train.Size = new Vector2(10f, thumbHeight);
                    train.PivotOffset = new Vector2(5f, thumbHeight * 0.5f);
                }

                ScrollbarLimitBottomRef(scrollbar) = pad;
                ScrollbarLimitTopRef(scrollbar) = Math.Max(pad + 1f, actualHeight - thumbHeight - pad);
            }
        }
    }

    private void OnMouseEntered()
    {
        _isHovered = true;
        _highlight.Modulate = HoverBgColor;
    }

    private void OnMouseExited()
    {
        _isHovered = false;
        if (!_isOpen)
        {
            _highlight.Modulate = RestBgColor;
        }
    }

    private void OnGuiInput(InputEvent inputEvent)
    {
        if (inputEvent is not InputEventMouseButton mouseEvent || mouseEvent.ButtonIndex != MouseButton.Left)
        {
            return;
        }

        if (mouseEvent.Pressed)
        {
            _highlight.Modulate = PressBgColor;
            _root.AcceptEvent();
            return;
        }

        _root.AcceptEvent();
        if (_isOpen)
        {
            Close();
        }
        else
        {
            Open();
        }
    }

    private static PackedScene? LoadScene(string path)
    {
        try
        {
            PackedScene? cached = PreloadManager.Cache.GetScene(path);
            if (cached != null)
            {
                return cached;
            }
        }
        catch
        {
            // Fall through to GD.Load
        }

        return GD.Load<PackedScene>(path);
    }
}
