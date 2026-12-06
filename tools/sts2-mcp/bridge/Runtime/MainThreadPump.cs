using System.Threading.Channels;
using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Saves;
using Sts2McpBridge.Config;
using Sts2McpBridge.Verify;

namespace Sts2McpBridge.Runtime;

internal sealed class MainThreadPump
{
    public const string PumpNodeName = "Sts2McpBridgePump";
    private const int MaxItemsPerFrame = 64;

    private readonly record struct WorkItem(Action Execute, Action Cancel);

    private readonly BridgeMode _mode;
    private readonly Action<string>? _warnLogger;
    private readonly Action<string>? _errorLogger;
    private readonly Channel<WorkItem> _channel;

    private Node? _pumpNode;
    private SceneTree? _connectedTree;
    private Callable _processFrameCallable;
    private SaveManager? _subscribedSaveManager;
    private volatile bool _attached;
    private volatile bool _disposed;

    public bool IsAttached => _attached && !_disposed;

    public MainThreadPump(
        BridgeMode mode,
        Action<string>? warnLogger = null,
        Action<string>? errorLogger = null)
    {
        _mode = mode;
        _warnLogger = warnLogger;
        _errorLogger = errorLogger;
        _channel = Channel.CreateBounded<WorkItem>(new BoundedChannelOptions(256)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait
        });
    }

    public Task<T> InvokeAsync<T>(Func<T> func, CancellationToken ct)
    {
        if (_disposed)
        {
            return Task.FromCanceled<T>(new CancellationToken(canceled: true));
        }

        if (!_attached)
        {
            return Task.FromException<T>(new InvalidOperationException("Main-thread Godot pump is not attached yet."));
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = default;
        if (ct.CanBeCanceled)
        {
            reg = ct.Register(() => tcs.TrySetCanceled(ct));
        }

        void Execute()
        {
            try
            {
                if (_disposed || ct.IsCancellationRequested)
                {
                    tcs.TrySetCanceled(ct.IsCancellationRequested ? ct : new CancellationToken(canceled: true));
                    return;
                }

                T result = func();
                tcs.TrySetResult(result);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
            finally
            {
                reg.Dispose();
            }
        }

        void Cancel()
        {
            reg.Dispose();
            tcs.TrySetCanceled(ct.IsCancellationRequested ? ct : new CancellationToken(canceled: true));
        }

        var item = new WorkItem(Execute, Cancel);
        if (_disposed)
        {
            Cancel();
            return tcs.Task;
        }

        if (!_channel.Writer.TryWrite(item))
        {
            EnqueueSlowAsync(item, ct);
        }

        return tcs.Task;
    }

    internal Task<T> EnqueueForTest<T>(Func<T> func, CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var item = new WorkItem(
            Execute: () =>
            {
                try
                {
                    tcs.TrySetResult(func());
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            },
            Cancel: () => tcs.TrySetCanceled(ct.IsCancellationRequested ? ct : new CancellationToken(canceled: true)));

        if (_disposed || !_channel.Writer.TryWrite(item))
        {
            item.Cancel();
        }

        return tcs.Task;
    }

    private async void EnqueueSlowAsync(WorkItem item, CancellationToken ct)
    {
        try
        {
            await _channel.Writer.WriteAsync(item, ct).ConfigureAwait(false);
        }
        catch
        {
            item.Cancel();
        }
    }

    public void EnsureAttachedToGame(NGame? game)
    {
        if (_disposed || ModManager.State != ModManagerState.Initialized)
        {
            return;
        }

        NGame? target = game ?? NGame.Instance;
        if (target == null || !GodotObject.IsInstanceValid(target))
        {
            return;
        }

        if (_pumpNode == null || !GodotObject.IsInstanceValid(_pumpNode))
        {
            Node? existing = target.GetNodeOrNull<Node>(PumpNodeName);
            if (existing != null && GodotObject.IsInstanceValid(existing))
            {
                existing.GetParent()?.RemoveChild(existing);
                existing.QueueFree();
            }

            _pumpNode = new Node
            {
                Name = PumpNodeName,
                ProcessMode = Node.ProcessModeEnum.Always
            };
            target.AddChild(_pumpNode);
        }

        SceneTree? tree = target.GetTree();
        if (tree != null && GodotObject.IsInstanceValid(tree) && _connectedTree != tree)
        {
            DisconnectProcessFrame();
            _processFrameCallable = Callable.From(DrainQueue);
            tree.Connect(SceneTree.SignalName.ProcessFrame, _processFrameCallable);
            _connectedTree = tree;
        }

        _attached = _pumpNode != null && GodotObject.IsInstanceValid(_pumpNode) && _connectedTree != null;

        if (_mode == BridgeMode.Verify)
        {
            EnsureVerifyProfile3(target);
            SaveManager? saveManager = TryGetSaveManager();
            SubscribeProfileChanged(saveManager);
            VerifyHudBadge.EnsureAttached(target, saveManager);
        }
    }

    private void EnsureVerifyProfile3(NGame game)
    {
        try
        {
            SaveManager saveManager = SaveManager.Instance;
            if (saveManager.IsProfileInitialized && saveManager.CurrentProfileId != BridgeConfig.VerifyProfileId)
            {
                _warnLogger?.Invoke(
                    $"[Sts2McpBridge] Switching active profile from {saveManager.CurrentProfileId} to Profile {BridgeConfig.VerifyProfileId} for verify mode.");
                saveManager.SwitchProfileId(BridgeConfig.VerifyProfileId);
                saveManager.InitPrefsData();
                saveManager.InitProgressData();
                if (game.MainMenu != null && GodotObject.IsInstanceValid(game.MainMenu))
                {
                    game.ReloadMainMenu();
                }
            }
        }
        catch (Exception ex)
        {
            _errorLogger?.Invoke($"[Sts2McpBridge] Failed to enforce Profile 3 on attach: {ex.Message}");
        }
    }

    private void SubscribeProfileChanged(SaveManager? saveManager)
    {
        if (saveManager == null || _subscribedSaveManager == saveManager)
        {
            return;
        }

        UnsubscribeProfileChanged();
        saveManager.ProfileIdChanged += OnProfileIdChanged;
        _subscribedSaveManager = saveManager;
    }

    private void UnsubscribeProfileChanged()
    {
        if (_subscribedSaveManager != null)
        {
            _subscribedSaveManager.ProfileIdChanged -= OnProfileIdChanged;
            _subscribedSaveManager = null;
        }
    }

    private void OnProfileIdChanged(int _)
    {
        if (_disposed)
        {
            return;
        }

        if (NGame.IsMainThread())
        {
            VerifyHudBadge.UpdateBadgeText(TryGetSaveManager());
            return;
        }

        Callable.From(() =>
        {
            if (!_disposed)
            {
                VerifyHudBadge.UpdateBadgeText(TryGetSaveManager());
            }
        }).CallDeferred();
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

    internal void DrainQueue()
    {
        if (_disposed)
        {
            return;
        }

        int processed = 0;
        while (processed < MaxItemsPerFrame && _channel.Reader.TryRead(out WorkItem work))
        {
            processed++;
            try
            {
                work.Execute();
            }
            catch (Exception ex)
            {
                _errorLogger?.Invoke($"[Sts2McpBridge] Unhandled pump item error: {ex}");
            }
        }
    }

    public void Detach()
    {
        _disposed = true;
        _attached = false;
        _channel.Writer.TryComplete();

        while (_channel.Reader.TryRead(out WorkItem pending))
        {
            try
            {
                pending.Cancel();
            }
            catch
            {
                // Ignore cancellation exceptions during teardown.
            }
        }

        UnsubscribeProfileChanged();
        DisconnectProcessFrame();

        if (_pumpNode != null && GodotObject.IsInstanceValid(_pumpNode))
        {
            _pumpNode.GetParent()?.RemoveChild(_pumpNode);
            _pumpNode.QueueFree();
        }
        _pumpNode = null;

        VerifyHudBadge.Detach();
    }

    private void DisconnectProcessFrame()
    {
        if (_connectedTree != null &&
            GodotObject.IsInstanceValid(_connectedTree) &&
            _processFrameCallable.Delegate != null &&
            _connectedTree.IsConnected(SceneTree.SignalName.ProcessFrame, _processFrameCallable))
        {
            _connectedTree.Disconnect(SceneTree.SignalName.ProcessFrame, _processFrameCallable);
        }

        _connectedTree = null;
        _processFrameCallable = default;
    }
}
