using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using Sts2McpBridge.Config;

namespace Sts2McpBridge.Runtime;

public sealed record ScreenshotResult(
    int Width,
    int Height,
    string MimeType,
    string DataBase64);

public static class ViewportCapture
{
    public static async Task<ScreenshotResult> CaptureAsync(
        BridgeMode mode,
        MainThreadPump pump,
        string? nodePath,
        CancellationToken ct)
    {
        if (mode == BridgeMode.Play && !string.IsNullOrWhiteSpace(nodePath))
        {
            throw new ModeForbiddenException(
                "ERR_MODE_FORBIDDEN: Parameter 'node_path' for 'state/screenshot' is forbidden in 'play' mode.");
        }

        return await pump.InvokeAsync(() => CaptureOnMainThread(mode, nodePath), ct).ConfigureAwait(false);
    }

    private static ScreenshotResult CaptureOnMainThread(BridgeMode mode, string? nodePath)
    {
        NGame? game = NGame.Instance ?? throw new InvalidOperationException("NGame.Instance is not ready.");
        Viewport? viewport = game.GetViewport() ?? throw new InvalidOperationException("Game viewport is unavailable.");
        Image? image = viewport.GetTexture()?.GetImage() ?? throw new InvalidOperationException("Viewport image is unavailable.");

        try
        {
            if (mode == BridgeMode.Verify && !string.IsNullOrWhiteSpace(nodePath))
            {
                Node? targetNode = game.GetTree()?.Root?.GetNodeOrNull(nodePath);
                if (targetNode == null)
                {
                    throw new ArgumentException($"Node at path '{nodePath}' was not found.");
                }

                if (targetNode is not Control control)
                {
                    throw new ArgumentException($"Node at path '{nodePath}' is a '{targetNode.GetType().Name}'; node_path cropping requires a Control.");
                }

                Rect2 globalRect = control.GetGlobalRect();
                if (globalRect.Size.X <= 0f || globalRect.Size.Y <= 0f)
                {
                    throw new InvalidOperationException($"Control '{nodePath}' has zero-area rect {globalRect.Size}.");
                }

                int x = Math.Clamp((int)MathF.Floor(globalRect.Position.X), 0, Math.Max(0, image.GetWidth() - 1));
                int y = Math.Clamp((int)MathF.Floor(globalRect.Position.Y), 0, Math.Max(0, image.GetHeight() - 1));
                int w = Math.Clamp((int)MathF.Ceiling(globalRect.Size.X), 1, image.GetWidth() - x);
                int h = Math.Clamp((int)MathF.Ceiling(globalRect.Size.Y), 1, image.GetHeight() - y);
                Image cropped = image.GetRegion(new Rect2I(x, y, w, h));
                image.Dispose();
                image = cropped;
            }

            byte[] png = image.SavePngToBuffer();
            if (png == null || png.Length == 0)
            {
                throw new InvalidOperationException("SavePngToBuffer returned empty PNG buffer.");
            }

            return new ScreenshotResult(
                image.GetWidth(),
                image.GetHeight(),
                "image/png",
                Convert.ToBase64String(png));
        }
        finally
        {
            image.Dispose();
        }
    }
}
