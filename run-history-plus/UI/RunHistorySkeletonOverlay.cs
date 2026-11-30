using Godot;

namespace RunHistoryPlus.UI;

/// <summary>
/// Subtle layout skeleton matching NRunHistory's exact ScreenContents/Content geometry:
/// top stats row + right metadata lines, quote + badges row, 3 stacked act floor rows,
/// relics row, and 5-column mini-card deck list (no extra buttons or chrome).
/// Uses a single built-in Godot Tween (no Node subclass overrides).
/// </summary>
internal sealed class RunHistorySkeletonOverlay
{
    private const string KreonBoldPath = "res://themes/kreon_bold_glyph_space_one.tres";

    // Subtle translucent silhouettes that blend smoothly with STS2's dark run history backdrop
    private static readonly Color SilhouetteSoft = new(0.86f, 0.90f, 0.94f, 0.085f);
    private static readonly Color SilhouetteMedium = new(0.88f, 0.92f, 0.96f, 0.125f);
    private static readonly Color SilhouetteWarm = new(0.96f, 0.87f, 0.64f, 0.145f);
    private static readonly Color PotionTrayFill = new(0.08f, 0.14f, 0.18f, 0.52f);
    private static readonly Color PotionTrayBorder = new(0.50f, 0.64f, 0.72f, 0.18f);

    private static readonly Color BadgeBgColor = new(0.06f, 0.11f, 0.14f, 0.92f);
    private static readonly Color BadgeBorderColor = new("3C5B6B");
    private static readonly Color GoldColor = new("EFC851");

    private static readonly float[] ActTitleWidths = { 122f, 64f, 76f };
    private static readonly int[] ActFloorCounts = { 17, 16, 16 };
    private static readonly float[] CardNameWidths =
    {
        104f, 118f, 72f, 108f, 152f,
        122f, 84f, 96f, 134f, 92f,
        82f, 96f, 146f, 162f, 118f,
        74f, 68f, 112f, 102f, 144f,
        110f, 128f, 132f, 116f, 88f
    };

    private readonly Control _root;
    private readonly MarginContainer _contentContainer;
    private readonly PanelContainer _progressBadge;
    private readonly Label _progressLabel;

    private Tween? _pulseTween;

    public Control Root => _root;
    public bool Visible => _root.Visible;

    public RunHistorySkeletonOverlay(Font? boldFont = null)
    {
        Font? resolvedBoldFont = boldFont ?? (ResourceLoader.Exists(KreonBoldPath) ? GD.Load<Font>(KreonBoldPath) : null);

        _root = new Control
        {
            Name = "RunHistoryPlusSkeleton",
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);

        _contentContainer = new MarginContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _contentContainer.AnchorLeft = 0.5f;
        _contentContainer.AnchorRight = 0.5f;
        _contentContainer.AnchorTop = 0f;
        _contentContainer.AnchorBottom = 1f;
        _contentContainer.OffsetLeft = -960f;
        _contentContainer.OffsetRight = 960f;
        _contentContainer.GrowHorizontal = Control.GrowDirection.Both;
        _contentContainer.AddThemeConstantOverride("margin_left", 250);
        _contentContainer.AddThemeConstantOverride("margin_right", 250);
        _contentContainer.AddThemeConstantOverride("margin_top", 78);
        _root.AddChild(_contentContainer);

        VBoxContainer mainVbox = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(1420f, 0f),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        mainVbox.AddThemeConstantOverride("separation", 24);
        _contentContainer.AddChild(mainVbox);

        BuildTopSection(mainVbox);
        BuildQuoteAndBadgesRow(mainVbox);
        BuildMapPointHistory(mainVbox);

        Control mapSpacer = new Control
        {
            CustomMinimumSize = new Vector2(0f, 12f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        mainVbox.AddChild(mapSpacer);

        BuildRelicsSection(mainVbox);
        BuildDeckSection(mainVbox);

        // Optional status badge shown only during non-Date sort scanning
        CenterContainer badgeCenter = new CenterContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        badgeCenter.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(badgeCenter);

        _progressBadge = new PanelContainer
        {
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _progressBadge.AddThemeStyleboxOverride("panel", CreateRoundedBox(BadgeBgColor, 10, BadgeBorderColor, 2, 22, 12));
        badgeCenter.AddChild(_progressBadge);

        _progressLabel = new Label
        {
            Text = "",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        if (resolvedBoldFont != null)
        {
            _progressLabel.AddThemeFontOverride("font", resolvedBoldFont);
        }
        _progressLabel.AddThemeFontSizeOverride("font_size", 24);
        _progressLabel.AddThemeColorOverride("font_color", GoldColor);
        _progressLabel.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.6f));
        _progressLabel.AddThemeConstantOverride("shadow_offset_x", 2);
        _progressLabel.AddThemeConstantOverride("shadow_offset_y", 2);
        _progressBadge.AddChild(_progressLabel);
    }

    public void Show(string? progressText = null)
    {
        UpdateProgress(progressText);
        if (_root.Visible)
        {
            return;
        }

        _root.Visible = true;
        _contentContainer.Modulate = new Color(1f, 1f, 1f, 0.95f);

        _pulseTween?.Kill();
        _pulseTween = _root.CreateTween().SetLoops();
        _pulseTween.TweenProperty(_contentContainer, "modulate:a", 0.45f, 0.85)
            .SetTrans(Tween.TransitionType.Sine)
            .SetEase(Tween.EaseType.InOut);
        _pulseTween.TweenProperty(_contentContainer, "modulate:a", 0.95f, 0.85)
            .SetTrans(Tween.TransitionType.Sine)
            .SetEase(Tween.EaseType.InOut);
    }

    public void UpdateProgress(string? progressText)
    {
        bool hasText = !string.IsNullOrWhiteSpace(progressText);
        _progressBadge.Visible = hasText;
        if (hasText)
        {
            _progressLabel.Text = progressText!;
        }
    }

    public void Hide()
    {
        _pulseTween?.Kill();
        _pulseTween = null;
        _progressBadge.Visible = false;
        _progressLabel.Text = string.Empty;
        if (GodotObject.IsInstanceValid(_root))
        {
            _root.Visible = false;
        }
    }

    public void Dispose()
    {
        Hide();
        if (GodotObject.IsInstanceValid(_root))
        {
            _root.GetParent()?.RemoveChild(_root);
            _root.QueueFree();
        }
    }

    private static void BuildTopSection(VBoxContainer parent)
    {
        Control topSection = new Control
        {
            CustomMinimumSize = new Vector2(1420f, 92f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        parent.AddChild(topSection);

        // Left-aligned single horizontal row matching run_history.tscn LeftAlignedStuff
        HBoxContainer leftRow = new HBoxContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        leftRow.OffsetLeft = 8f;
        leftRow.OffsetTop = 0f;
        leftRow.OffsetRight = 1080f;
        leftRow.OffsetBottom = 80f;
        leftRow.AddThemeConstantOverride("separation", 24);
        topSection.AddChild(leftRow);

        // Character portrait
        leftRow.AddChild(CreateCenteredSlot(64f, 80f, CreatePill(64f, 64f, 32, SilhouetteMedium)));

        // HP icon + value
        HBoxContainer hpGroup = CreateStatGroup(6);
        hpGroup.AddChild(CreateCenteredSlot(40f, 80f, CreatePill(34f, 32f, 12, SilhouetteMedium)));
        hpGroup.AddChild(CreateCenteredSlot(116f, 80f, CreatePill(108f, 26f, 7, SilhouetteMedium)));
        leftRow.AddChild(hpGroup);

        // Gold icon + value
        HBoxContainer goldGroup = CreateStatGroup(6);
        goldGroup.AddChild(CreateCenteredSlot(38f, 80f, CreatePill(34f, 34f, 17, SilhouetteWarm)));
        goldGroup.AddChild(CreateCenteredSlot(72f, 80f, CreatePill(64f, 26f, 7, SilhouetteWarm)));
        leftRow.AddChild(goldGroup);

        // Potion tray capsule matching PotionContainer
        PanelContainer potionTray = new PanelContainer
        {
            CustomMinimumSize = new Vector2(268f, 64f),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        potionTray.AddThemeStyleboxOverride("panel", CreateRoundedBox(PotionTrayFill, 14, PotionTrayBorder, 1, 20, 8));
        HBoxContainer potionSlots = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        potionSlots.AddThemeConstantOverride("separation", 18);
        for (int i = 0; i < 4; i++)
        {
            potionSlots.AddChild(CreateCenteredSlot(40f, 44f, CreatePill(30f, 36f, 11, SilhouetteSoft)));
        }
        potionTray.AddChild(potionSlots);
        leftRow.AddChild(potionTray);

        // Floor icon + number
        MarginContainer floorOffset = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        floorOffset.AddThemeConstantOverride("margin_left", 12);
        HBoxContainer floorGroup = CreateStatGroup(8);
        floorGroup.AddChild(CreateCenteredSlot(36f, 80f, CreatePill(32f, 30f, 6, SilhouetteMedium)));
        floorGroup.AddChild(CreateCenteredSlot(52f, 80f, CreatePill(44f, 26f, 7, SilhouetteMedium)));
        floorOffset.AddChild(floorGroup);
        leftRow.AddChild(floorOffset);

        // Spacer matching run_history.tscn
        leftRow.AddChild(new Control
        {
            CustomMinimumSize = new Vector2(24f, 0f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        });

        // Timer icon + duration
        HBoxContainer timeGroup = CreateStatGroup(8);
        timeGroup.AddChild(CreateCenteredSlot(42f, 80f, CreatePill(36f, 36f, 18, SilhouetteWarm)));
        timeGroup.AddChild(CreateCenteredSlot(90f, 80f, CreatePill(84f, 26f, 7, SilhouetteWarm)));
        leftRow.AddChild(timeGroup);

        // Right-aligned metadata stack matching RightAlignedStuff (Date, Seed, GameMode, BuildId)
        VBoxContainer rightStack = new VBoxContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        rightStack.AnchorLeft = 1f;
        rightStack.AnchorRight = 1f;
        rightStack.AnchorTop = 0f;
        rightStack.AnchorBottom = 0f;
        rightStack.OffsetLeft = -320f;
        rightStack.OffsetRight = 0f;
        rightStack.OffsetTop = 2f;
        rightStack.OffsetBottom = 136f;
        rightStack.AddThemeConstantOverride("separation", 8);
        topSection.AddChild(rightStack);

        rightStack.AddChild(CreateRightAlignedPill(292f, 20f, 6, SilhouetteMedium));
        rightStack.AddChild(CreateRightAlignedPill(224f, 20f, 6, SilhouetteSoft));
        rightStack.AddChild(CreateRightAlignedPill(208f, 20f, 6, SilhouetteSoft));
        rightStack.AddChild(CreateRightAlignedPill(88f, 18f, 5, SilhouetteSoft));
    }

    private static void BuildQuoteAndBadgesRow(VBoxContainer parent)
    {
        MarginContainer wrapper = new MarginContainer
        {
            CustomMinimumSize = new Vector2(0f, 48f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        wrapper.AddThemeConstantOverride("margin_top", 10);
        wrapper.AddThemeConstantOverride("margin_bottom", 6);
        parent.AddChild(wrapper);

        HBoxContainer row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 0);
        wrapper.AddChild(row);

        // Quote centered in the left expanding region (leaves right 400px for badges, matching run_history.tscn)
        CenterContainer quoteCenter = new CenterContainer
        {
            CustomMinimumSize = new Vector2(0f, 64f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        quoteCenter.AddChild(CreatePill(440f, 20f, 6, SilhouetteSoft));
        row.AddChild(quoteCenter);

        // Badges cluster on the right (400px wide, centered)
        HBoxContainer badges = new HBoxContainer
        {
            CustomMinimumSize = new Vector2(400f, 64f),
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        badges.AddThemeConstantOverride("separation", 14);
        for (int i = 0; i < 3; i++)
        {
            badges.AddChild(CreateCenteredSlot(52f, 64f, CreatePill(48f, 48f, 14, SilhouetteMedium)));
        }
        row.AddChild(badges);
    }

    private static void BuildMapPointHistory(VBoxContainer parent)
    {
        CenterContainer outerCenter = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        parent.AddChild(outerCenter);

        MarginContainer mapMargin = new MarginContainer
        {
            CustomMinimumSize = new Vector2(1280f, 174f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        mapMargin.AddThemeConstantOverride("margin_left", 24);
        mapMargin.AddThemeConstantOverride("margin_right", 24);
        outerCenter.AddChild(mapMargin);

        VBoxContainer actsVbox = new VBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        actsVbox.AddThemeConstantOverride("separation", 0);
        mapMargin.AddChild(actsVbox);

        for (int act = 0; act < ActFloorCounts.Length; act++)
        {
            HBoxContainer actRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            actRow.AddThemeConstantOverride("separation", 4);
            actsVbox.AddChild(actRow);

            // Right-aligned act title matching act_history_entry.tscn (140px min width)
            HBoxContainer titleBox = new HBoxContainer
            {
                CustomMinimumSize = new Vector2(140f, 60f),
                Alignment = BoxContainer.AlignmentMode.End,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            titleBox.AddChild(CreateCenteredSlot(ActTitleWidths[act], 60f, CreatePill(ActTitleWidths[act], 22f, 6, SilhouetteMedium)));
            actRow.AddChild(titleBox);

            // Floor icons matching map_point_history_entry.tscn (60x60 cell with ~36px icon)
            int count = ActFloorCounts[act];
            for (int f = 0; f < count; f++)
            {
                bool isAnchor = f == 0 || f == count - 1;
                float iconSize = isAnchor ? 38f : 32f;
                int radius = isAnchor ? 12 : 16;
                Color tint = isAnchor ? SilhouetteMedium : SilhouetteSoft;
                actRow.AddChild(CreateCenteredSlot(60f, 60f, CreatePill(iconSize, iconSize, radius, tint)));
            }
        }
    }

    private static void BuildRelicsSection(VBoxContainer parent)
    {
        VBoxContainer section = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(0f, 100f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        section.AddThemeConstantOverride("separation", 4);
        parent.AddChild(section);

        // Header line matching RelicHistory/Header
        HBoxContainer headerRow = CreateStatGroup(10);
        headerRow.CustomMinimumSize = new Vector2(0f, 36f);
        headerRow.AddChild(CreateCenteredSlot(136f, 36f, CreatePill(136f, 20f, 6, SilhouetteWarm)));
        headerRow.AddChild(CreateCenteredSlot(480f, 36f, CreatePill(480f, 18f, 6, SilhouetteSoft)));
        section.AddChild(headerRow);

        // Relics HFlowContainer matching run_history.tscn (margin_left = 64, 68x68 cells)
        MarginContainer gridMargin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        gridMargin.AddThemeConstantOverride("margin_left", 64);
        gridMargin.AddThemeConstantOverride("margin_right", 24);
        gridMargin.AddThemeConstantOverride("margin_bottom", 8);
        section.AddChild(gridMargin);

        HFlowContainer relicsFlow = new HFlowContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        relicsFlow.AddThemeConstantOverride("h_separation", 0);
        relicsFlow.AddThemeConstantOverride("v_separation", 0);
        gridMargin.AddChild(relicsFlow);

        for (int i = 0; i < 21; i++)
        {
            relicsFlow.AddChild(CreateCenteredSlot(68f, 68f, CreatePill(46f, 46f, 14, SilhouetteSoft)));
        }
    }

    private static void BuildDeckSection(VBoxContainer parent)
    {
        VBoxContainer section = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(0f, 100f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        section.AddThemeConstantOverride("separation", 4);
        parent.AddChild(section);

        // Header line matching DeckHistory/Header
        HBoxContainer headerRow = CreateStatGroup(10);
        headerRow.CustomMinimumSize = new Vector2(0f, 36f);
        headerRow.AddChild(CreateCenteredSlot(124f, 36f, CreatePill(124f, 20f, 6, SilhouetteWarm)));
        headerRow.AddChild(CreateCenteredSlot(420f, 36f, CreatePill(420f, 18f, 6, SilhouetteSoft)));
        section.AddChild(headerRow);

        // Deck HFlowContainer matching run_history.tscn (margin_left = 64, 240x32 entries -> 5 columns)
        MarginContainer gridMargin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        gridMargin.AddThemeConstantOverride("margin_left", 64);
        gridMargin.AddThemeConstantOverride("margin_top", 4);
        gridMargin.AddThemeConstantOverride("margin_right", 24);
        section.AddChild(gridMargin);

        HFlowContainer cardsFlow = new HFlowContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        gridMargin.AddChild(cardsFlow);

        for (int i = 0; i < CardNameWidths.Length; i++)
        {
            HBoxContainer entry = new HBoxContainer
            {
                CustomMinimumSize = new Vector2(240f, 34f),
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            entry.AddThemeConstantOverride("separation", 12);

            // Mini card silhouette + card title pill matching deck_history_entry.tscn
            entry.AddChild(CreateCenteredSlot(26f, 34f, CreatePill(24f, 28f, 4, SilhouetteMedium)));
            entry.AddChild(CreateCenteredSlot(CardNameWidths[i], 34f, CreatePill(CardNameWidths[i], 16f, 5, SilhouetteSoft)));
            cardsFlow.AddChild(entry);
        }
    }

    private static HBoxContainer CreateStatGroup(int separation)
    {
        HBoxContainer row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", separation);
        return row;
    }

    private static CenterContainer CreateCenteredSlot(float width, float height, Control child)
    {
        CenterContainer center = new CenterContainer
        {
            CustomMinimumSize = new Vector2(width, height),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        center.AddChild(child);
        return center;
    }

    private static Control CreateRightAlignedPill(float width, float height, int radius, Color color)
    {
        HBoxContainer wrapper = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.End,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        wrapper.AddChild(CreatePill(width, height, radius, color));
        return wrapper;
    }

    private static PanelContainer CreatePill(float width, float height, int radius, Color color)
    {
        PanelContainer block = new PanelContainer
        {
            CustomMinimumSize = new Vector2(width, height),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        block.AddThemeStyleboxOverride("panel", CreateRoundedBox(color, radius));
        return block;
    }

    private static StyleBoxFlat CreateRoundedBox(
        Color bgColor,
        int radius,
        Color? borderColor = null,
        int borderWidth = 0,
        int padH = 0,
        int padV = 0)
    {
        StyleBoxFlat style = new StyleBoxFlat
        {
            BgColor = bgColor,
            CornerRadiusTopLeft = radius,
            CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius,
            CornerRadiusBottomRight = radius,
            ContentMarginLeft = padH,
            ContentMarginRight = padH,
            ContentMarginTop = padV,
            ContentMarginBottom = padV
        };

        if (borderWidth > 0 && borderColor.HasValue)
        {
            style.BorderColor = borderColor.Value;
            style.BorderWidthLeft = borderWidth;
            style.BorderWidthRight = borderWidth;
            style.BorderWidthTop = borderWidth;
            style.BorderWidthBottom = borderWidth;
        }

        return style;
    }
}
