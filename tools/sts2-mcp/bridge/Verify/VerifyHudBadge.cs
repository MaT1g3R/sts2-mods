using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Saves;
using Sts2McpBridge.Config;

namespace Sts2McpBridge.Verify;

internal static class VerifyHudBadge
{
    public const string LayerName = "Sts2McpVerifyBadgeLayer";

    private static readonly Color BgColor = new(0.06f, 0.10f, 0.13f, 0.72f);
    private static readonly Color OkBorderColor = new(0.42f, 0.85f, 0.48f, 0.85f);
    private static readonly Color WarnBorderColor = new(0.95f, 0.35f, 0.35f, 0.90f);
    private static readonly Color TextColor = new(0.96f, 0.94f, 0.88f, 0.92f);

    private static CanvasLayer? _layer;
    private static PanelContainer? _panel;
    private static Label? _label;

    public static bool IsAttached =>
        _layer != null && GodotObject.IsInstanceValid(_layer) &&
        _panel != null && GodotObject.IsInstanceValid(_panel);

    public static void EnsureAttached(NGame game, SaveManager? saveManager)
    {
        if (!GodotObject.IsInstanceValid(game))
        {
            return;
        }

        if (_layer == null || !GodotObject.IsInstanceValid(_layer))
        {
            CanvasLayer? stale = game.GetNodeOrNull<CanvasLayer>(LayerName);
            if (stale != null && GodotObject.IsInstanceValid(stale))
            {
                stale.GetParent()?.RemoveChild(stale);
                stale.QueueFree();
            }

            _layer = new CanvasLayer
            {
                Name = LayerName,
                Layer = 115
            };
            game.AddChild(_layer);

            _panel = new PanelContainer
            {
                Name = "Sts2McpVerifyBadgePanel",
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            _panel.AnchorLeft = 0f;
            _panel.AnchorRight = 0f;
            _panel.AnchorTop = 1f;
            _panel.AnchorBottom = 1f;
            _panel.GrowHorizontal = Control.GrowDirection.End;
            _panel.GrowVertical = Control.GrowDirection.Begin;
            _panel.OffsetLeft = 12f;
            _panel.OffsetBottom = -12f;
            _panel.OffsetTop = -40f;
            _panel.OffsetRight = 180f;
            _layer.AddChild(_panel);

            _label = new Label
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            _label.AddThemeFontSizeOverride("font_size", 13);
            _label.AddThemeColorOverride("font_color", TextColor);
            _panel.AddChild(_label);
        }

        UpdateBadgeText(saveManager);
    }

    public static void UpdateBadgeText(SaveManager? saveManager)
    {
        if (_panel == null || _label == null || !GodotObject.IsInstanceValid(_panel) || !GodotObject.IsInstanceValid(_label))
        {
            return;
        }

        bool isProfile3 = false;
        string profileLabel = "P?";
        if (saveManager != null && saveManager.IsProfileInitialized)
        {
            int id = saveManager.CurrentProfileId;
            profileLabel = $"P{id}";
            isProfile3 = id == BridgeConfig.VerifyProfileId;
        }

        _label.Text = $"[MCP: VERIFY | {profileLabel}]";
        _panel.AddThemeStyleboxOverride("panel", CreateStyle(isProfile3 ? OkBorderColor : WarnBorderColor));
    }

    public static void Detach()
    {
        if (_layer != null && GodotObject.IsInstanceValid(_layer))
        {
            _layer.GetParent()?.RemoveChild(_layer);
            _layer.QueueFree();
        }

        _layer = null;
        _panel = null;
        _label = null;
    }

    private static StyleBoxFlat CreateStyle(Color borderColor) => new()
    {
        BgColor = BgColor,
        BorderColor = borderColor,
        BorderWidthLeft = 1,
        BorderWidthTop = 1,
        BorderWidthRight = 1,
        BorderWidthBottom = 1,
        CornerRadiusTopLeft = 4,
        CornerRadiusTopRight = 4,
        CornerRadiusBottomLeft = 4,
        CornerRadiusBottomRight = 4,
        ContentMarginLeft = 8,
        ContentMarginTop = 3,
        ContentMarginRight = 8,
        ContentMarginBottom = 3
    };
}
