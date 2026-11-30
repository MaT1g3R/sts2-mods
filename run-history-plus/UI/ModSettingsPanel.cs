using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;
using RunHistoryPlus.Core;

namespace RunHistoryPlus.UI;

internal static class ModSettingsPanelHelper
{
    private const string PanelNodeName = "RunHistoryPlusSettingsPanel";
    private const string KreonBoldPath = "res://themes/kreon_bold_glyph_space_one.tres";
    private const string KreonRegularPath = "res://themes/kreon_regular_glyph_space_one.tres";

    private static readonly Color PanelBgColor = new(0.06f, 0.11f, 0.14f, 0.92f);
    private static readonly Color PanelBorderColor = new("3C5B6B");
    private static readonly Color RowBgColor = new("14232B");
    private static readonly Color RowBorderColor = new("2C434F");
    private static readonly Color GoldColor = new("EFC851");
    private static readonly Color CreamColor = new("FFF6E2");
    private static readonly Color MutedColor = new(0.74f, 0.80f, 0.78f, 0.85f);
    private static readonly Color BtnRestColor = new("243945");
    private static readonly Color BtnHoverColor = new("355464");
    private static readonly Color BtnPressColor = new("1A2A33");
    private static readonly Color ActiveBtnBgColor = new("355768");

    private sealed class SettingsPanelState
    {
        public required PanelContainer Root;
        public required Dictionary<int, Button> PresetButtons;
    }

    private static readonly ConditionalWeakTable<NModInfoContainer, SettingsPanelState> Panels = new();
    private static readonly List<WeakReference<NModInfoContainer>> TrackedContainers = new();

    private static readonly AccessTools.FieldRef<NModdingScreen, NModInfoContainer> ModInfoContainerRef =
        AccessTools.FieldRefAccess<NModdingScreen, NModInfoContainer>("_modInfoContainer");

    private static readonly AccessTools.FieldRef<NModdingScreen, Control> ModRowContainerRef =
        AccessTools.FieldRefAccess<NModdingScreen, Control>("_modRowContainer");

    private static readonly AccessTools.FieldRef<NModMenuRow, bool> RowIsSelectedRef =
        AccessTools.FieldRefAccess<NModMenuRow, bool>("_isSelected");

    public static void OnModInfoFilled(NModInfoContainer container, Mod? mod)
    {
        bool isTargetMod = string.Equals(mod?.manifest?.id, RunHistoryPlusEntry.ModId, StringComparison.OrdinalIgnoreCase);
        if (!isTargetMod)
        {
            HidePanel(container);
            return;
        }

        SettingsPanelState state = GetOrCreatePanel(container);
        state.Root.Visible = true;
        RefreshButtons(state);
    }

    public static void OnModInfoCleared(NModInfoContainer container)
    {
        HidePanel(container);
    }

    public static void ReattachToLiveModdingScreen(NModdingScreen screen)
    {
        if (!GodotObject.IsInstanceValid(screen))
        {
            return;
        }

        NModInfoContainer? info = ModInfoContainerRef(screen);
        Control? rowContainer = ModRowContainerRef(screen);
        if (info == null || rowContainer == null ||
            !GodotObject.IsInstanceValid(info) || !GodotObject.IsInstanceValid(rowContainer))
        {
            return;
        }

        foreach (NModMenuRow row in rowContainer.GetChildren().OfType<NModMenuRow>())
        {
            if (RowIsSelectedRef(row) &&
                string.Equals(row.Mod?.manifest?.id, RunHistoryPlusEntry.ModId, StringComparison.OrdinalIgnoreCase))
            {
                OnModInfoFilled(info, row.Mod);
                return;
            }
        }
    }

    public static void DetachAll()
    {
        for (int i = TrackedContainers.Count - 1; i >= 0; i--)
        {
            if (TrackedContainers[i].TryGetTarget(out NModInfoContainer? container) &&
                GodotObject.IsInstanceValid(container) &&
                Panels.TryGetValue(container, out SettingsPanelState? state))
            {
                if (GodotObject.IsInstanceValid(state.Root))
                {
                    state.Root.GetParent()?.RemoveChild(state.Root);
                    state.Root.QueueFree();
                }
                Panels.Remove(container);
            }
        }

        TrackedContainers.Clear();
    }

    private static void HidePanel(NModInfoContainer container)
    {
        if (Panels.TryGetValue(container, out SettingsPanelState? state) && GodotObject.IsInstanceValid(state.Root))
        {
            state.Root.Visible = false;
        }
    }

    private static SettingsPanelState GetOrCreatePanel(NModInfoContainer container)
    {
        PruneDeadContainers();

        if (Panels.TryGetValue(container, out SettingsPanelState? existing) && GodotObject.IsInstanceValid(existing.Root))
        {
            return existing;
        }

        Font? boldFont = ResourceLoader.Exists(KreonBoldPath) ? GD.Load<Font>(KreonBoldPath) : null;
        Font? regularFont = ResourceLoader.Exists(KreonRegularPath) ? GD.Load<Font>(KreonRegularPath) : null;

        Control? modImage = container.GetNodeOrNull<Control>("ModImage");
        float topOffset = modImage != null && modImage.Position.Y > 40f ? modImage.Position.Y : 108f;

        PanelContainer panel = new PanelContainer
        {
            Name = PanelNodeName,
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        panel.AnchorLeft = 0f;
        panel.AnchorRight = 1f;
        panel.AnchorTop = 0f;
        panel.AnchorBottom = 0f;
        panel.GrowHorizontal = Control.GrowDirection.Both;
        panel.GrowVertical = Control.GrowDirection.End;
        panel.OffsetLeft = 24f;
        panel.OffsetRight = -24f;
        panel.OffsetTop = topOffset;
        panel.OffsetBottom = topOffset + 132f;
        panel.AddThemeStyleboxOverride("panel", CreateBoxStyle(PanelBgColor, PanelBorderColor, 1, 6, 14, 12));
        container.AddChild(panel);

        VBoxContainer outerVbox = new VBoxContainer();
        outerVbox.AddThemeConstantOverride("separation", 10);
        panel.AddChild(outerVbox);

        Label titleLabel = new Label
        {
            Text = "Run History Plus Settings",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (boldFont != null) titleLabel.AddThemeFontOverride("font", boldFont);
        titleLabel.AddThemeFontSizeOverride("font_size", 20);
        titleLabel.AddThemeColorOverride("font_color", GoldColor);
        outerVbox.AddChild(titleLabel);

        PanelContainer rowCard = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        rowCard.AddThemeStyleboxOverride("panel", CreateBoxStyle(RowBgColor, RowBorderColor, 1, 5, 12, 9));
        outerVbox.AddChild(rowCard);

        HBoxContainer rowHbox = new HBoxContainer();
        rowHbox.AddThemeConstantOverride("separation", 12);
        rowCard.AddChild(rowHbox);

        VBoxContainer labelVbox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        labelVbox.AddThemeConstantOverride("separation", 2);
        rowHbox.AddChild(labelVbox);

        Label settingLabel = new Label
        {
            Text = "Preload Chunk Size",
            VerticalAlignment = VerticalAlignment.Center
        };
        if (boldFont != null) settingLabel.AddThemeFontOverride("font", boldFont);
        settingLabel.AddThemeFontSizeOverride("font_size", 17);
        settingLabel.AddThemeColorOverride("font_color", CreamColor);
        labelVbox.AddChild(settingLabel);

        Label descLabel = new Label
        {
            Text = "Runs preloaded per chunk for instant Prev/Next flipping (up to 3 chunks cached while open; Off disables preloading).",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        if (regularFont != null) descLabel.AddThemeFontOverride("font", regularFont);
        descLabel.AddThemeFontSizeOverride("font_size", 14);
        descLabel.AddThemeColorOverride("font_color", MutedColor);
        labelVbox.AddChild(descLabel);

        HBoxContainer presetRow = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.End
        };
        presetRow.AddThemeConstantOverride("separation", 6);
        rowHbox.AddChild(presetRow);

        var presetButtons = new Dictionary<int, Button>();
        SettingsPanelState state = new SettingsPanelState
        {
            Root = panel,
            PresetButtons = presetButtons
        };

        foreach (int preset in RunHistorySettings.ChunkSizePresets)
        {
            int captured = preset;
            Button btn = new Button
            {
                Text = RunHistorySettings.GetPresetLabel(preset),
                CustomMinimumSize = new Vector2(52f, 38f),
                FocusMode = Control.FocusModeEnum.None,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
            };
            if (boldFont != null) btn.AddThemeFontOverride("font", boldFont);
            btn.AddThemeFontSizeOverride("font_size", 16);
            btn.Pressed += () =>
            {
                RunHistorySettingsStore.Instance.SetChunkSize(captured);
                RefreshButtons(state);
            };
            presetButtons[preset] = btn;
            presetRow.AddChild(btn);
        }

        RefreshButtons(state);
        Panels.AddOrUpdate(container, state);
        TrackedContainers.Add(new WeakReference<NModInfoContainer>(container));
        return state;
    }

    private static void RefreshButtons(SettingsPanelState state)
    {
        int current = RunHistorySettingsStore.Instance.ChunkSize;
        foreach (var (preset, btn) in state.PresetButtons)
        {
            bool active = preset == current;
            Color bg = active ? ActiveBtnBgColor : BtnRestColor;
            Color border = active ? GoldColor : new Color("4A6E80");
            int borderWidth = active ? 2 : 1;

            btn.AddThemeStyleboxOverride("normal", CreateBoxStyle(bg, border, borderWidth, 4, 8, 4));
            btn.AddThemeStyleboxOverride("hover", CreateBoxStyle(BtnHoverColor, GoldColor, borderWidth, 4, 8, 4));
            btn.AddThemeStyleboxOverride("pressed", CreateBoxStyle(BtnPressColor, border, borderWidth, 4, 8, 4));
            btn.AddThemeColorOverride("font_color", active ? GoldColor : CreamColor);
            btn.AddThemeColorOverride("font_hover_color", GoldColor);
            btn.AddThemeColorOverride("font_pressed_color", GoldColor);
        }
    }

    private static void PruneDeadContainers()
    {
        for (int i = TrackedContainers.Count - 1; i >= 0; i--)
        {
            if (!TrackedContainers[i].TryGetTarget(out NModInfoContainer? container) ||
                !GodotObject.IsInstanceValid(container))
            {
                TrackedContainers.RemoveAt(i);
            }
        }
    }

    private static StyleBoxFlat CreateBoxStyle(Color bg, Color border, int borderWidth, int radius, int padX, int padY) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = borderWidth,
        BorderWidthTop = borderWidth,
        BorderWidthRight = borderWidth,
        BorderWidthBottom = borderWidth,
        CornerRadiusTopLeft = radius,
        CornerRadiusTopRight = radius,
        CornerRadiusBottomLeft = radius,
        CornerRadiusBottomRight = radius,
        ContentMarginLeft = padX,
        ContentMarginTop = padY,
        ContentMarginRight = padX,
        ContentMarginBottom = padY
    };
}
